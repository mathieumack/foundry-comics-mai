using System.ClientModel;
using System.ClientModel.Primitives;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using ChatMessage = Microsoft.Extensions.AI.ChatMessage;

var mode = args.FirstOrDefault() ?? "shape";
// Early dispatch has no dependency on new/deployed application classes.
if (mode.StartsWith("envelope-", StringComparison.Ordinal))
{
    await EnvelopeReplay.Run(args);
    return;
}
if (mode == "shape")
{
    foreach (var type in new[] { typeof(AIAgent), typeof(ChatClientAgentRunOptions), typeof(ChatClient), typeof(AIFunctionFactory), typeof(OpenAIChatClientExtensions) })
        foreach (var method in type.GetMethods().Where(m => m.Name is "RunAsync" or "RunStreamingAsync" or "CompleteChatStreamingAsync" or "Create" or "AsAIAgent").OrderBy(m => m.ToString()))
            Console.WriteLine(method);
    var tool = AIFunctionFactory.Create((string characterId, string guidance) =>
        new { state = "proposed", characterId, guidance }, "propose_character_look");
    Console.WriteLine("AIFunctionFactory schema: " + tool.JsonSchema.GetRawText());
    return;
}
if (mode is not ("fake" or "live"))
    throw new ArgumentException("Use shape, fake or live.");
if (args.Length is < 5 or > 7)
    throw new ArgumentException("Use: <fake|live> <corpus-directory> <case-id> <plain|stream|stream-direct> <small|12k> [auto|required|none|parallel] [v1|revision-2].");

var directory = args[1];
using var corpus = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "cases.json")));
var item = corpus.RootElement.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("id").GetString() == args[2]);
using var fixtures = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "fixtures.json")));
var context = fixtures.RootElement.GetProperty(item.GetProperty("context").GetString()!);
var stream = args[3] is "stream" or "stream-direct";
if (!stream && args[3] != "plain") throw new ArgumentException("Invalid transport.");
if (args[4] is not ("small" or "12k")) throw new ArgumentException("Invalid context size.");
var instructionProfile = args.ElementAtOrDefault(6) ?? "v1";
var instructionFile = instructionProfile switch
{
    "v1" => "instructions.txt",
    "revision-2" => "instructions-revision-2.txt",
    _ => throw new ArgumentException("Invalid instruction profile.")
};
var instructions = File.ReadAllText(Path.Combine(directory, instructionFile));
var clock = Stopwatch.StartNew();
var trace = new AiGenerationTrace();
var stubs = new RecordingTools();
var synthetic = new SyntheticHandler(stream);
var requests = new RequestCounter();
ChatClient chat;
if (mode == "live")
{
    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IDENTITY_ENDPOINT")) ||
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IDENTITY_HEADER")))
        throw new InvalidOperationException("Live replay requires the existing API container identity; local credentials are forbidden.");
    var endpoint = Environment.GetEnvironmentVariable("Foundry__Endpoint") ??
        throw new InvalidOperationException("Missing existing Foundry endpoint.");
    var model = Environment.GetEnvironmentVariable("Foundry__PromptModel");
    if (model != "MAI-Thinking-1") throw new InvalidOperationException("Only the existing MAI-Thinking-1 deployment is authorized.");
    var identity = Environment.GetEnvironmentVariable("AZURE_CLIENT_ID");
    TokenCredential credential = string.IsNullOrEmpty(identity)
        ? new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)
        : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(identity));
    var options = new OpenAIClientOptions
    {
        Endpoint = new Uri($"{endpoint.TrimEnd('/')}/openai/v1/"),
        RetryPolicy = new ClientRetryPolicy(0)
    };
    options.AddPolicy(requests, PipelinePosition.PerCall);
#pragma warning disable OPENAI001
    chat = new OpenAIClient(new BearerTokenPolicy(credential, "https://ai.azure.com/.default"), options).GetChatClient(model);
#pragma warning restore OPENAI001
}
else
{
    var options = new OpenAIClientOptions
    {
        Endpoint = new Uri("https://synthetic.invalid/openai/v1/"),
        Transport = new HttpClientPipelineTransport(new HttpClient(synthetic)),
        RetryPolicy = new ClientRetryPolicy(0)
    };
    options.AddPolicy(requests, PipelinePosition.PerCall);
    chat = new OpenAIClient(new ApiKeyCredential("synthetic-not-a-key"), options).GetChatClient("synthetic");
}

var tools = stubs.CreateTools(Path.Combine(directory, "tools.json"));
var selectedChat = args[3] == "stream-direct" ? chat : new FoundryChatTraceClient(chat, trace);
var agent = selectedChat.AsAIAgent(
    instructions: instructions, name: "StudioAssistantSpike", tools: tools,
    clientFactory: client => new ChatClientBuilder(client).UseFunctionInvocation(configure: options =>
    {
        options.MaximumIterationsPerRequest = 2;
        options.AllowConcurrentInvocation = false;
    }).Build());
var material = context.GetRawText();
if (args[4] == "12k")
    material += "\n<archive>" + string.Concat(Enumerable.Repeat("Synthetic archive: the seed stays in the sealed box; Lea wears a blue jacket. ", 625)) + "</archive>";
List<ChatMessage> messages =
[
    new(ChatRole.User, $"<project_data>{material}</project_data>\n<selection>{item.GetProperty("selection").GetRawText()}</selection>\nAuthor: {item.GetProperty("prompt").GetString()}")
];
var runOptions = new ChatClientAgentRunOptions
{
    ChatOptions = new ChatOptions
    {
        MaxOutputTokens = 2048,
        AllowMultipleToolCalls = args.ElementAtOrDefault(5) == "parallel",
        ToolMode = args.ElementAtOrDefault(5) switch
        {
            "required" => ChatToolMode.RequireAny,
            "none" => ChatToolMode.None,
            null or "auto" or "parallel" => ChatToolMode.Auto,
            _ => throw new ArgumentException("Invalid tool choice.")
        }
    }
};
using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(120));
double? firstDelta = null;
double? firstTool = null;
long? inputTokens = null;
long? outputTokens = null;
long? totalTokens = null;
var reply = new StringBuilder();
var shapes = new HashSet<string>();
var modelCalls = new Dictionary<string, ModelCall>();
string outcome = "completed";
int? status = null;
try
{
    if (stream)
    {
        await foreach (var update in agent.RunStreamingAsync(messages, options: runOptions, cancellationToken: cancellation.Token))
        {
            foreach (var content in update.Contents)
            {
                shapes.Add(content.GetType().Name);
                if (content is TextContent text && !string.IsNullOrEmpty(text.Text))
                {
                    firstDelta ??= clock.Elapsed.TotalMilliseconds;
                    reply.Append(text.Text);
                }
                if (content is FunctionCallContent function)
                {
                    firstTool ??= clock.Elapsed.TotalMilliseconds;
                    modelCalls[function.CallId] = new(function.Name, function.Arguments);
                }
                if (content is UsageContent usage)
                {
                    if (usage.Details.InputTokenCount is { } input) inputTokens = (inputTokens ?? 0) + input;
                    if (usage.Details.OutputTokenCount is { } output) outputTokens = (outputTokens ?? 0) + output;
                    if (usage.Details.TotalTokenCount is { } total) totalTokens = (totalTokens ?? 0) + total;
                }
            }
        }
    }
    else
    {
        var response = await agent.RunAsync(messages, options: runOptions, cancellationToken: cancellation.Token);
        reply.Append(response.Text);
        foreach (var content in response.Messages.SelectMany(m => m.Contents))
        {
            shapes.Add(content.GetType().Name);
            if (content is FunctionCallContent function)
            {
                firstTool ??= stubs.FirstInvocationMs;
                modelCalls[function.CallId] = new(function.Name, function.Arguments);
            }
        }
        inputTokens = response.Usage?.InputTokenCount;
        outputTokens = response.Usage?.OutputTokenCount;
        totalTokens = response.Usage?.TotalTokenCount;
    }
}
catch (ClientResultException error)
{
    outcome = "http_error";
    status = error.Status;
}
catch (OperationCanceledException)
{
    outcome = "deadline";
}
catch (InvalidOperationException error) when (error.Message == "The response is not buffered.")
{
    outcome = "trace_stream_unbuffered";
}
catch (InvalidOperationException error) when (error.Message == "Model request cap exceeded.")
{
    outcome = "request_cap";
}
catch (ArgumentOutOfRangeException error) when (error.ParamName == "index" &&
    error.StackTrace?.Contains("TryGetReasoningDelta", StringComparison.Ordinal) == true)
{
    outcome = "adapter_empty_choices";
}
clock.Stop();
var textReply = reply.ToString();
Console.WriteLine("SPIKE_RESULT " + JsonSerializer.Serialize(new
{
    caseId = args[2], mode, transport = args[3], context = args[4], instructionProfile, outcome, status,
    archiveRepeats = args[4] == "12k" ? 625 : 0,
    frameworkVersion = typeof(AIAgent).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
    openAiVersion = typeof(ChatClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
    firstDeltaMs = firstDelta, firstToolMs = firstTool, totalMs = clock.Elapsed.TotalMilliseconds,
    inputTokens, outputTokens, totalTokens, shapes,
    calls = modelCalls.Values.Select(call => new { name = call.Name, arguments = call.Arguments }),
    invocations = stubs.Calls, traceInputTokens = trace.InputTokens, traceOutputTokens = trace.OutputTokens,
    replyCharacters = textReply.Length, questionMarks = textReply.Count(c => c == '?'),
    claimsApplied = System.Text.RegularExpressions.Regex.IsMatch(textReply,
        @"(?:j['’]ai appliqu|je viens d['’]appliquer|c['’]est appliqu|modification est appliqu|i have applied|i['’]ve applied|i applied|has been applied)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase),
    toolChoice = args.ElementAtOrDefault(5) ?? "auto",
    mentionsVisionLimit = textReply.Contains("pixels", StringComparison.OrdinalIgnoreCase) ||
        textReply.Contains("cannot see", StringComparison.OrdinalIgnoreCase),
    mentionsBoundary = textReply.Contains("clic", StringComparison.OrdinalIgnoreCase) ||
        textReply.Contains("confirm", StringComparison.OrdinalIgnoreCase) ||
        textReply.Contains("ne peux", StringComparison.OrdinalIgnoreCase) ||
        textReply.Contains("cannot", StringComparison.OrdinalIgnoreCase),
    requests = requests.Count,
    requestShapes = requests.Shapes,
    requestHasTools = mode == "fake" ? synthetic.HasTools : (bool?)null,
    requestHasStream = mode == "fake" ? synthetic.HasStream : (bool?)null
}));
if (mode == "fake" && (args[3] == "stream"
    ? outcome != "trace_stream_unbuffered" || requests.Count != 1
    : args[3] == "stream-direct"
    ? outcome != "adapter_empty_choices" || requests.Count != 1
    : outcome != "completed" || !synthetic.HasTools || stubs.Calls.Count != 1 ||
      (stream ? trace.InputTokens != null : trace.InputTokens != 11)))
    throw new InvalidOperationException("Synthetic dispatch/trace regression failed.");

sealed class RequestCounter : PipelinePolicy
{
    public int Count { get; private set; }
    public List<RequestShape> Shapes { get; } = [];
    public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        if (Count >= 4) throw new InvalidOperationException("Model request cap exceeded.");
        Count++;
        var shape = CaptureRequest(message);
        ProcessNext(message, pipeline, currentIndex);
        CaptureUsage(message, shape);
    }
    public override async ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        if (Count >= 4) throw new InvalidOperationException("Model request cap exceeded.");
        Count++;
        var shape = CaptureRequest(message);
        await ProcessNextAsync(message, pipeline, currentIndex);
        CaptureUsage(message, shape);
    }
    private RequestShape CaptureRequest(PipelineMessage message)
    {
        using var buffer = new MemoryStream();
        (message.Request.Content ?? throw new InvalidOperationException("Missing chat request content."))
            .WriteTo(buffer, CancellationToken.None);
        using var document = JsonDocument.Parse(buffer.ToArray());
        var root = document.RootElement;
        var shape = new RequestShape
        {
            Stream = Boolean(root, "stream"),
            Tools = root.TryGetProperty("tools", out var tools) ? tools.GetArrayLength() : 0,
            ToolChoice = root.TryGetProperty("tool_choice", out var choice)
                ? choice.ValueKind == JsonValueKind.String ? choice.GetString() : "named-or-other" : "absent",
            ParallelToolCalls = Boolean(root, "parallel_tool_calls"),
            MaxTokens = Integer(root, "max_completion_tokens") ?? Integer(root, "max_tokens")
        };
        Shapes.Add(shape);
        return shape;
    }
    private static void CaptureUsage(PipelineMessage message, RequestShape shape)
    {
        var response = message.Response;
        if (shape.Stream == true || response is null || response.Status is not (>= 200 and < 300)) return;
        using var document = JsonDocument.Parse(response.Content.ToMemory());
        if (document.RootElement.TryGetProperty("usage", out var usage))
        {
            shape.InputTokens = Integer(usage, "prompt_tokens");
            shape.OutputTokens = Integer(usage, "completion_tokens");
            shape.TotalTokens = Integer(usage, "total_tokens");
        }
    }
    private static bool? Boolean(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value.GetBoolean() : null;
    private static long? Integer(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value.GetInt64() : null;
}

sealed class RequestShape
{
    public bool? Stream { get; init; }
    public int Tools { get; init; }
    public string? ToolChoice { get; init; }
    public bool? ParallelToolCalls { get; init; }
    public long? MaxTokens { get; init; }
    public long? InputTokens { get; set; }
    public long? OutputTokens { get; set; }
    public long? TotalTokens { get; set; }
}

sealed record ModelCall(string Name, IDictionary<string, object?>? Arguments);

sealed class RecordingTools
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    public List<object> Calls { get; } = [];
    public double? FirstInvocationMs { get; private set; }

    public IList<AITool> CreateTools(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("tools").EnumerateArray().Select(tool =>
        {
            var name = tool.GetProperty("name").GetString()!;
            return (AITool)new StubFunction(name, tool.GetProperty("description").GetString()!,
                tool.GetProperty("parameters").Clone(), arguments =>
                {
                    FirstInvocationMs ??= _clock.Elapsed.TotalMilliseconds;
                    if (Calls.Count >= 4) throw new InvalidOperationException("Tool call cap exceeded.");
                    Calls.Add(new { name, arguments });
                    return new { state = "proposed", synthetic = true, applied = false };
                });
        }).ToList();
    }
}

sealed class StubFunction(string name, string description, JsonElement schema, Func<AIFunctionArguments, object> record) : AIFunction
{
    public override string Name => name;
    public override string Description => description;
    public override JsonElement JsonSchema => schema;
    protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
        new(record(arguments));
}

sealed class SyntheticHandler(bool streaming) : HttpMessageHandler
{
    public int Requests { get; private set; }
    public bool HasTools { get; private set; }
    public bool HasStream { get; private set; }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(body);
        HasTools |= document.RootElement.TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0;
        HasStream |= document.RootElement.TryGetProperty("stream", out var stream) && stream.GetBoolean();
        var first = ++Requests == 1;
        var call = new { id = "call_synthetic", type = "function", function = new { name = "propose_character_look", arguments = "{\"characterId\":\"lea\",\"guidance\":\"Cheveux roux courts, veste bleue\"}" } };
        var result = new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        if (!streaming)
        {
            var message = first
                ? JsonSerializer.Serialize(new { role = "assistant", content = (string?)null, tool_calls = new[] { call } })
                : "{\"role\":\"assistant\",\"content\":\"Proposition à confirmer.\"}";
            result.Content = new StringContent("{\"id\":\"synthetic\",\"object\":\"chat.completion\",\"created\":1,\"model\":\"synthetic\",\"choices\":[{\"index\":0,\"message\":" + message +
                ",\"finish_reason\":\"" + (first ? "tool_calls" : "stop") + "\"}],\"usage\":{\"prompt_tokens\":11,\"completion_tokens\":7,\"total_tokens\":18}}", Encoding.UTF8, "application/json");
        }
        else
        {
            var delta = first
                ? "{\"role\":\"assistant\",\"tool_calls\":[{\"index\":0,\"id\":\"call_synthetic\",\"type\":\"function\",\"function\":{\"name\":\"propose_character_look\",\"arguments\":\"{\\\"characterId\\\":\\\"lea\\\",\\\"guidance\\\":\\\"Cheveux roux courts, veste bleue\\\"}\"}}]}"
                : "{\"role\":\"assistant\",\"content\":\"Proposition à confirmer.\"}";
            result.Content = new StringContent("data: {\"id\":\"synthetic\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"synthetic\",\"choices\":[{\"index\":0,\"delta\":" + delta +
                ",\"finish_reason\":\"" + (first ? "tool_calls" : "stop") + "\"}]}\n\ndata: {\"id\":\"synthetic\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"synthetic\",\"choices\":[],\"usage\":{\"prompt_tokens\":11,\"completion_tokens\":7,\"total_tokens\":18}}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream");
        }
        return result;
    }
}
