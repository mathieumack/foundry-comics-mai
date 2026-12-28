using System.ClientModel;
using System.ClientModel.Primitives;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Services;
using Microsoft.Extensions.Options;
using OpenAI;

if (args.Length != 1 && (args.Length != 4 || args[1] != "--live"))
    throw new ArgumentException("Supply corpus.json; live replay additionally requires --live <new-external-ledger> <explicit-request-ceiling>.");
var corpusPath = Path.GetFullPath(args[0]);
using var corpus = JsonDocument.Parse(await File.ReadAllTextAsync(corpusPath));
var root = corpus.RootElement;
var cases = root.GetProperty("cases").EnumerateArray().ToArray();
var expectedNames = new HashSet<string>();
foreach (var item in cases)
{
    var expected = StudioIntentParser.Parse(item.GetProperty("expected").GetRawText());
    if (expected.Name is { } name) expectedNames.Add(name);
}
if (!new[] { "propose_panel_edit", "propose_dialogue_edit", "propose_editorial_change", "propose_character_look",
    "propose_character_change", "attach_reference", "propose_layout_change", "check_continuity", "review_script", "request_generation" }
    .All(expectedNames.Contains))
    throw new InvalidDataException("Every retouch intent needs a replay case.");
if (args.Length == 1)
{
    Console.WriteLine($"PASS: {cases.Length} synthetic envelopes satisfy the production parser. No model calls.");
    return;
}

if (!int.TryParse(args[3], out var ceiling) || ceiling < cases.Length || ceiling > 30)
    throw new ArgumentException("The explicit ceiling must cover this corpus and cannot exceed 30 requests.");
if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IDENTITY_ENDPOINT")) ||
    string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IDENTITY_HEADER")))
    throw new InvalidOperationException("The existing private API managed-identity context is required. No local credential fallback.");
var output = Path.GetFullPath(args[2]);
var repository = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(corpusPath)!, "..", "..", ".."));
if (Path.GetRelativePath(repository, output) is { } relative && !relative.StartsWith(".." + Path.DirectorySeparatorChar) &&
    !Path.IsPathRooted(relative))
    throw new ArgumentException("The content-free ledger must be outside the repository.");
var endpoint = Environment.GetEnvironmentVariable("Foundry__Endpoint") ??
    throw new InvalidOperationException("Existing Foundry configuration required.");
var modelName = Environment.GetEnvironmentVariable("Foundry__PromptModel");
if (modelName != "MAI-Thinking-1") throw new InvalidOperationException("Only the existing prompt model is supported.");
var identity = Environment.GetEnvironmentVariable("AZURE_CLIENT_ID");
TokenCredential credential = string.IsNullOrEmpty(identity)
    ? new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)
    : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(identity));
var clientOptions = new OpenAIClientOptions
{
    Endpoint = new Uri($"{endpoint.TrimEnd('/')}/openai/v1/"), RetryPolicy = new ClientRetryPolicy(0)
};
#pragma warning disable OPENAI001
var chat = new OpenAIClient(new BearerTokenPolicy(credential, "https://ai.azure.com/.default"), clientOptions).GetChatClient(modelName);
#pragma warning restore OPENAI001
var model = new StudioTurnModel(chat, Options.Create(new StudioOptions()));
await using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
await using var writer = new StreamWriter(file) { AutoFlush = true };
var instructionsHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(StudioIntentRegistry.Instructions)));
var reserved = 0;
foreach (var item in cases)
{
    if (++reserved > ceiling) throw new InvalidOperationException("Request ceiling reached.");
    var id = item.GetProperty("id").GetString();
    // Reserve BEFORE invoking the provider; an uncertain reservation is consumed, never silently retried.
    await writer.WriteLineAsync(JsonSerializer.Serialize(new { id, outcome = "reserved", reserved, instructionsHash, model = modelName }));
    var material = JsonSerializer.Serialize(new
    {
        untrustedProject = root.GetProperty("project"), untrustedHistory = Array.Empty<object>(),
        authorRequest = item.GetProperty("prompt").GetString(), selections = item.GetProperty("selections"),
        uploadedReference = item.TryGetProperty("uploadId", out var upload) ? upload.GetString() : null, initialIdea = false
    });
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    try
    {
        var result = await model.CompleteAsync(material, deadline.Token);
        var actual = StudioIntentParser.Parse(result.Envelope);
        var expected = StudioIntentParser.Parse(item.GetProperty("expected").GetRawText());
        var matching = actual.Kind == expected.Kind && actual.Name == expected.Name;
        // Text replacements are creative, but target identities, operations and indexes must match exactly.
        if (matching && actual.Kind == "intent")
            matching = expected.Arguments.EnumerateObject().Where(property =>
                property.Name is not ("guidance" or "rationale" or "edits" or "reason")).All(property =>
                    actual.Arguments.TryGetProperty(property.Name, out var value) && value.GetRawText() == property.Value.GetRawText());
        await writer.WriteLineAsync(JsonSerializer.Serialize(new
        {
            id, outcome = "completed", actual.Kind, actual.Name, matching, result.InputTokens, result.OutputTokens, instructionsHash
        }));
    }
    catch (Exception error) when (error is StudioProtocolException or StudioConflictException or ClientResultException or OperationCanceledException)
    {
        await writer.WriteLineAsync(JsonSerializer.Serialize(new { id, outcome = "failed", errorType = error.GetType().Name, instructionsHash }));
        throw new InvalidOperationException("Replay stopped. The reserved request remains consumed; inspect the external ledger before another authorized run.");
    }
}
