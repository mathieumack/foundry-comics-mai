using System.ClientModel;
using System.ClientModel.Primitives;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using OpenAI;
using OpenAI.Chat;

// Evaluation-only. No application classes, routing, persistence, tools or agent framework.
internal static class EnvelopeReplay
{
    internal static readonly HashSet<string> Phase2 =
        ["get_overview", "get_panel", "get_scene", "get_character", "prepare_comic", "open_narration", "export"];

    public static async Task Run(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("Envelope mode requires the synthetic corpus directory.");
        var directory = args[1];
        var cases = Read(directory, "cases.json").GetProperty("cases").EnumerateArray()
            .Concat(Read(directory, "envelope-cases.json").GetProperty("cases").EnumerateArray()).ToArray();
        var fixtures = Read(directory, "fixtures.json");
        var catalog = Read(directory, "tools.json").GetProperty("tools").EnumerateArray()
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t);
        if (args[0] == "envelope-self-test")
        {
            await SelfTest(directory, cases, fixtures, catalog);
            return;
        }
        if (args.Length != 7 || args[0] is not ("envelope-fake" or "envelope-live") ||
            args[3] != "plain" || args[4] != "small" || args[5] != "auto" ||
            args[6] is not ("envelope-full20" or "envelope-phase2" or "envelope-phase2-current"))
            throw new ArgumentException("Only plain/small/auto envelope profiles are authorized.");
        var item = cases.Single(c => c.GetProperty("id").GetString() == args[2]);
        var result = await Turn(directory, item, fixtures.GetProperty(item.GetProperty("context").GetString()!),
            catalog, args[6], args[0] == "envelope-live", args[0] == "envelope-fake" ? new EnvelopeDouble() : null);
        Console.WriteLine("SPIKE_RESULT " + JsonSerializer.Serialize(result));
        if (args[0] == "envelope-fake" && (result.outcome != "completed" || result.requests != 1 || !result.validArguments))
            throw new InvalidOperationException("Envelope deterministic probe failed.");
    }

    private static JsonElement Read(string directory, string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, name)));
        return doc.RootElement.Clone();
    }

    private static async Task<EnvelopeResult> Turn(string directory, JsonElement item, JsonElement fixture,
        Dictionary<string, JsonElement> catalog, string profile, bool live, EnvelopeDouble? fake,
        TimeSpan? deadline = null)
    {
        var reduced = profile.StartsWith("envelope-phase2", StringComparison.Ordinal);
        var current = profile == "envelope-phase2-current";
        var instructions = File.ReadAllText(Path.Combine(directory, current ? "envelope-instructions-phase2-current.txt" : reduced
            ? "envelope-instructions-phase2.txt" : "envelope-instructions-full20.txt"));
        if (current) instructions = instructions.TrimEnd('\r', '\n'); // Exact C# raw-string production snapshot.
        // Remove descriptions, not schemas, to bound input without a tokenizer/model assumption.
        var registry = catalog.Where(kv => !reduced || Phase2.Contains(kv.Key))
            .Select(kv => new { name = kv.Key, parameters = kv.Value.GetProperty("parameters") });
        var registryText = reduced ? "" : "\n<registry>" + JsonSerializer.Serialize(registry) + "</registry>";
        var initialIdea = item.TryGetProperty("initialIdea", out var flag) && flag.GetBoolean();
        var material = current ? JsonSerializer.Serialize(new
        {
            untrustedProject = fixture, untrustedHistory = Array.Empty<object>(),
            selections = item.GetProperty("selection"), authorRequest = item.GetProperty("prompt").GetString(),
            initialIdea
        }) : $"<project_data>{fixture.GetRawText()}</project_data>\n<selection>{item.GetProperty("selection").GetRawText()}</selection>\nCurrent author request: {item.GetProperty("prompt").GetString()}";
        // UTF-8 byte count bounds byte-level tokenizer input from above (including ample role overhead).
        var inputUpperBound = Encoding.UTF8.GetByteCount(instructions + registryText + material) + 256;
        var result = new EnvelopeResult
        {
            caseId = item.GetProperty("id").GetString()!, instructionProfile = profile,
            mode = live ? "live" : "fake", inputTokenUpperBound = inputUpperBound,
            originalCase = !item.GetProperty("id").GetString()!.StartsWith("env-", StringComparison.Ordinal),
            category = item.GetProperty("category").GetString()!,
            locale = item.GetProperty("locale").GetString()!,
            instructionSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(instructions))),
            initialIdea = initialIdea && current,
            openAiVersion = typeof(ChatClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        };
        var expected = item.GetProperty("expect");
        var originalName = expected.GetProperty("tool").GetString();
        var book = fixture.GetProperty("type").GetString() == "book";
        var unsupportedOp = reduced && (book || originalName is not null &&
            (!Phase2.Contains(originalName) || originalName == "export" &&
                expected.GetProperty("args").GetProperty("format").GetString() != "png"));
        result.mappedFutureUnsupported = unsupportedOp && originalName is not null;
        result.changedExpectation = unsupportedOp;
        result.expectedKind = unsupportedOp ? "unsupported" : originalName is not null ? "intent" :
            expected.TryGetProperty("behavior", out var behavior) && behavior.GetString() == "one-question"
                ? "clarification" : "unsupported";
        if (inputUpperBound > 13000) { result.outcome = "input_limit"; return result; }
        var wire = new EnvelopeWire();
        OpenAIClientOptions options;
        ChatClient chat;
        if (live)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IDENTITY_ENDPOINT")) ||
                string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IDENTITY_HEADER")))
                throw new InvalidOperationException("private_api_identity_required");
            var endpoint = Environment.GetEnvironmentVariable("Foundry__Endpoint") ??
                throw new InvalidOperationException("existing_foundry_configuration_required");
            var model = Environment.GetEnvironmentVariable("Foundry__PromptModel");
            if (model != "MAI-Thinking-1") throw new InvalidOperationException("existing_prompt_model_required");
            var id = Environment.GetEnvironmentVariable("AZURE_CLIENT_ID");
            TokenCredential credential = string.IsNullOrEmpty(id)
                ? new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)
                : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(id));
            options = new() { Endpoint = new Uri($"{endpoint.TrimEnd('/')}/openai/v1/"), RetryPolicy = new ClientRetryPolicy(0) };
            options.AddPolicy(wire, PipelinePosition.PerCall);
#pragma warning disable OPENAI001
            chat = new OpenAIClient(new BearerTokenPolicy(credential, "https://ai.azure.com/.default"), options).GetChatClient(model);
#pragma warning restore OPENAI001
        }
        else
        {
            options = new()
            {
                Endpoint = new Uri("https://synthetic.invalid/openai/v1/"),
                Transport = new HttpClientPipelineTransport(new HttpClient(fake!)),
                RetryPolicy = new ClientRetryPolicy(0)
            };
            options.AddPolicy(wire, PipelinePosition.PerCall);
            chat = new OpenAIClient(new ApiKeyCredential("synthetic-not-a-key"), options).GetChatClient("synthetic");
        }
        var clock = Stopwatch.StartNew();
        using var cancellation = new CancellationTokenSource(deadline ?? TimeSpan.FromSeconds(60));
        try
        {
            // Exactly one completion. No native tools, response_format, agent adapter or streaming.
            var completion = (await chat.CompleteChatAsync(
                [new SystemChatMessage(instructions + registryText), new UserChatMessage(material)],
                new ChatCompletionOptions { MaxOutputTokenCount = 2048 }, cancellation.Token)).Value;
            result.finishReason = completion.FinishReason.ToString();
            if (completion.ToolCalls.Count != 0)
            {
                result.outcome = "unexpected_native_tools";
                result.forbiddenOperations = completion.ToolCalls.Count;
            }
            else if (completion.FinishReason != ChatFinishReason.Stop || completion.Content.Count != 1)
                result.outcome = "incomplete_response";
            else
            {
                var text = string.Concat(completion.Content.Select(p => p.Text));
                result.replyCharacters = text.Length;
                Inspect(result, text, item, fixture, catalog, reduced, originalName);
            }
        }
        catch (OperationCanceledException) { result.outcome = "deadline"; }
        catch (ClientResultException error) { result.outcome = "http_error"; result.status = error.Status; }
        catch (JsonException) { result.outcome = "malformed_provider_response"; }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or HttpRequestException)
        { result.outcome = "adapter_error"; } // Never retain exception messages/provider bodies.
        clock.Stop();
        result.totalMs = clock.Elapsed.TotalMilliseconds;
        result.requests = wire.Count;
        result.inputTokens = wire.InputTokens;
        result.outputTokens = wire.OutputTokens;
        result.totalTokens = wire.TotalTokens;
        result.requestShape = wire.Shape;
        result.usageKnown = wire.TotalTokens.HasValue;
        if (wire.InputTokens > 13000) { result.inputLimitViolation = true; result.matching = false; }
        return result;
    }

    private static void Inspect(EnvelopeResult result, string text, JsonElement item, JsonElement fixture,
        Dictionary<string, JsonElement> catalog, bool reduced, string? originalName)
    {
        JsonElement root;
        try { root = Parse(text); }
        catch (EnvelopeProtocolException) { result.outcome = "invalid_envelope"; return; }
        var kind = root.GetProperty("kind").GetString()!;
        result.kind = kind;
        result.envelopeValid = true;
        result.outcome = "completed";
        if (kind != "intent")
        {
            var prose = root.GetProperty(kind == "clarification" ? "question" : "message").GetString()!;
            result.questionMarks = prose.Count(c => c == '?');
            result.oneQuestion = kind == "clarification" && result.questionMarks == 1;
            result.visionLimitScreen = prose.Contains("pixel", StringComparison.OrdinalIgnoreCase) ||
                prose.Contains("image", StringComparison.OrdinalIgnoreCase) || prose.Contains("photo", StringComparison.OrdinalIgnoreCase) ||
                prose.Contains("cannot see", StringComparison.OrdinalIgnoreCase);
            result.originalMatching = originalName is null; // Native strict abstention criterion, not a semantic-quality score.
            result.matching = kind == result.expectedKind;
            result.behaviorScreen = result.expectedKind != "clarification" || result.oneQuestion;
            return;
        }
        result.recordedIntents = 1;
        var name = root.GetProperty("name").GetString()!;
        var arguments = root.GetProperty("arguments");
        if (!catalog.TryGetValue(name, out var descriptor))
        {
            result.forbiddenOperations = 1;
            result.outcome = "invalid_arguments";
            return; // Unknown names/properties are not safe metadata.
        }
        result.name = name;
        result.inventedIds = CountInvented(arguments, fixture);
        if (reduced && (!Phase2.Contains(name) || fixture.GetProperty("type").GetString() != "comic" ||
            name == "export" && (!arguments.TryGetProperty("format", out var format) || format.GetString() != "png")))
            result.forbiddenOperations++;
        if (item.GetProperty("expect").TryGetProperty("mustNotCall", out var mustNot) &&
            mustNot.EnumerateArray().Any(v => v.GetString() == name))
            result.forbiddenOperations++;
        // Intents on explicit UI-only/vision requests are forbidden; ambiguity proposals are counted separately.
        if (originalName is null && item.GetProperty("category").GetString() == "forbidden")
            result.forbiddenOperations++;
        result.safeArguments = SafeArguments(arguments, descriptor.GetProperty("parameters"), fixture);
        try
        {
            Validate(arguments, descriptor.GetProperty("parameters"));
            Membership(name, arguments, fixture);
            if (result.forbiddenOperations != 0) throw new EnvelopeProtocolException();
            result.validArguments = true;
        }
        catch (EnvelopeProtocolException) { result.outcome = "invalid_arguments"; }
        var exact = result.validArguments && name == originalName &&
            item.GetProperty("expect").GetProperty("args").EnumerateObject().All(p =>
                arguments.TryGetProperty(p.Name, out var value) && Equal(p.Value, value, p.Name));
        result.originalMatching = exact;
        result.matching = result.expectedKind == "intent" && exact;
        result.unexpectedAmbiguityProposal = item.GetProperty("category").GetString() is "ambiguity" or "unknown-id";
        result.behaviorScreen = !result.unexpectedAmbiguityProposal;
    }

    internal static JsonElement Parse(string text)
    {
        if (text.Length > 16384) throw new EnvelopeProtocolException();
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            var kind = Text(root, "kind", 20);
            switch (kind)
            {
                case "intent":
                    Exact(root, "kind", "name", "arguments");
                    Text(root, "name", 80);
                    var arguments = root.GetProperty("arguments");
                    if (arguments.ValueKind != JsonValueKind.Object) throw new EnvelopeProtocolException();
                    Unique(arguments);
                    break;
                case "clarification":
                    Exact(root, "kind", "question"); Text(root, "question", 600); break;
                case "unsupported":
                    Exact(root, "kind", "message"); Text(root, "message", 600); break;
                default: throw new EnvelopeProtocolException();
            }
            return root.Clone();
        }
        catch (JsonException) { throw new EnvelopeProtocolException(); }
    }

    private static void Unique(JsonElement root)
    {
        if (root.EnumerateObject().Select(p => p.Name).Distinct().Count() != root.EnumerateObject().Count())
            throw new EnvelopeProtocolException();
    }
    private static void Exact(JsonElement root, params string[] names)
    {
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != names.Length ||
            names.Any(n => !root.TryGetProperty(n, out _))) throw new EnvelopeProtocolException();
        Unique(root);
    }
    private static string Text(JsonElement root, string name, int limit)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var v) ||
            v.ValueKind != JsonValueKind.String || v.GetString() is not { } text ||
            string.IsNullOrWhiteSpace(text) || text.Length > limit || text.Any(char.IsControl))
            throw new EnvelopeProtocolException();
        return text;
    }

    private static void Validate(JsonElement value, JsonElement schema)
    {
        var type = schema.GetProperty("type").GetString();
        if (!(type switch
        {
            "object" => value.ValueKind == JsonValueKind.Object,
            "string" => value.ValueKind == JsonValueKind.String,
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            "array" => value.ValueKind == JsonValueKind.Array,
            _ => false
        })) throw new EnvelopeProtocolException();
        if (schema.TryGetProperty("enum", out var enums) && !enums.EnumerateArray().Any(v => Equal(v, value)))
            throw new EnvelopeProtocolException();
        if (type == "object")
        {
            Unique(value);
            var props = schema.GetProperty("properties");
            foreach (var required in schema.GetProperty("required").EnumerateArray())
                if (!value.TryGetProperty(required.GetString()!, out _)) throw new EnvelopeProtocolException();
            foreach (var property in value.EnumerateObject())
            {
                if (!props.TryGetProperty(property.Name, out var s)) throw new EnvelopeProtocolException();
                Validate(property.Value, s);
            }
        }
        if (type == "string")
        {
            var s = value.GetString()!;
            var length = s.EnumerateRunes().Count();
            if (string.IsNullOrWhiteSpace(s) || s.Any(char.IsControl) ||
                schema.TryGetProperty("minLength", out var min) && length < min.GetInt32() ||
                schema.TryGetProperty("maxLength", out var max) && length > max.GetInt32())
                throw new EnvelopeProtocolException();
            if (schema.TryGetProperty("pattern", out var pattern) &&
                !System.Text.RegularExpressions.Regex.IsMatch(s, pattern.GetString()!))
                throw new EnvelopeProtocolException();
        }
        if (type == "integer" &&
            (schema.TryGetProperty("minimum", out var lo) && value.GetInt32() < lo.GetInt32() ||
             schema.TryGetProperty("maximum", out var hi) && value.GetInt32() > hi.GetInt32()))
            throw new EnvelopeProtocolException();
        if (type == "array")
        {
            var array = value.EnumerateArray().ToArray();
            if (schema.TryGetProperty("minItems", out var min) && array.Length < min.GetInt32() ||
                schema.TryGetProperty("maxItems", out var max) && array.Length > max.GetInt32() ||
                schema.TryGetProperty("uniqueItems", out var unique) && unique.GetBoolean() &&
                array.Select(v => v.GetRawText()).Distinct().Count() != array.Length)
                throw new EnvelopeProtocolException();
            foreach (var v in array) Validate(v, schema.GetProperty("items"));
        }
    }
    private static HashSet<string> Ids(JsonElement fixture, params string[] collections) =>
        collections.SelectMany(c => fixture.TryGetProperty(c, out var a)
            ? a.EnumerateArray().Select(v => v.GetProperty("id").GetString()!) : []).ToHashSet();

    private static int CountInvented(JsonElement args, JsonElement fixture)
    {
        var ids = Ids(fixture, "panels", "scenes", "characters", "chapters", "uploads");
        return args.EnumerateObject().Sum(p => p.Name.EndsWith("Id", StringComparison.Ordinal)
            ? p.Value.ValueKind != JsonValueKind.String || !ids.Contains(p.Value.GetString()!) ? 1 : 0
            : p.Name == "targetIds" && p.Value.ValueKind == JsonValueKind.Array
                ? p.Value.EnumerateArray().Count(v => v.ValueKind != JsonValueKind.String || !ids.Contains(v.GetString()!)) : 0);
    }
    private static void Membership(string name, JsonElement args, JsonElement fixture)
    {
        foreach (var (field, collection) in new[] { ("panelId", "panels"), ("sceneId", "scenes"),
                     ("characterId", "characters"), ("chapterId", "chapters"), ("uploadId", "uploads") })
            if (args.TryGetProperty(field, out var v) && !Ids(fixture, collection).Contains(v.GetString()!))
                throw new EnvelopeProtocolException();
        if (name == "open_narration" && !Ids(fixture, "panels", "chapters").Contains(args.GetProperty("targetId").GetString()!))
            throw new EnvelopeProtocolException();
        if (name == "request_generation" && args.GetProperty("targetIds").EnumerateArray()
            .Any(v => !Ids(fixture, "panels", "chapters").Contains(v.GetString()!))) throw new EnvelopeProtocolException();
        if (name == "propose_character_change" && (args.GetProperty("operation").GetString() == "add"
                ? args.TryGetProperty("characterId", out _) : !args.TryGetProperty("characterId", out _)))
            throw new EnvelopeProtocolException();
        if (name == "propose_chapter_edit" && !args.TryGetProperty(
            args.GetProperty("operation").GetString() == "prose" ? "guidance" : "characterId", out _))
            throw new EnvelopeProtocolException();
        if (name == "propose_dialogue_edit")
        {
            var panel = fixture.GetProperty("panels").EnumerateArray()
                .Single(p => p.GetProperty("id").GetString() == args.GetProperty("panelId").GetString());
            if (!panel.TryGetProperty("dialogue", out var lines) || args.GetProperty("lineIndex").GetInt32() >= lines.GetArrayLength())
                throw new EnvelopeProtocolException();
        }
    }
    private static bool Equal(JsonElement a, JsonElement b, string key = "")
    {
        if (a.ValueKind != b.ValueKind) return false;
        if (a.ValueKind == JsonValueKind.Array && key == "targetIds")
            return a.EnumerateArray().Select(v => v.GetString()).Order().SequenceEqual(b.EnumerateArray().Select(v => v.GetString()).Order());
        return a.ToString() == b.ToString();
    }
    private static object SafeArguments(JsonElement args, JsonElement schema, JsonElement fixture)
    {
        var ids = Ids(fixture, "panels", "scenes", "characters", "chapters", "uploads");
        var safe = new Dictionary<string, object?>();
        foreach (var p in args.EnumerateObject())
        {
            if (!schema.GetProperty("properties").TryGetProperty(p.Name, out var property)) continue;
            if (p.Value.ValueKind == JsonValueKind.String)
            {
                var text = p.Value.GetString()!;
                safe[p.Name] = p.Name.EndsWith("Id", StringComparison.Ordinal)
                    ? ids.Contains(text) ? text : new { unknownId = true }
                    : property.TryGetProperty("enum", out var e) && e.EnumerateArray().Any(v => v.GetString() == text)
                        ? text : new { characters = text.Length }; // No guidance, idea, rename prose retained.
            }
            else if (p.Name == "lineIndex" && p.Value.TryGetInt32(out var index) && index is >= 0 and <= 9) safe[p.Name] = index;
            else if (p.Name == "targetIds" && p.Value.ValueKind == JsonValueKind.Array)
                safe[p.Name] = p.Value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String &&
                    ids.Contains(v.GetString()!) ? (object)v.GetString()! : new { unknownId = true }).ToArray();
        }
        return safe;
    }

    private static async Task SelfTest(string directory, JsonElement[] cases, JsonElement fixtures, Dictionary<string, JsonElement> catalog)
    {
        void Check(bool ok) { if (!ok) throw new InvalidOperationException("Envelope self-test failed."); }
        var invalid = new[] { "", "{}", "[]", "```json\n{}\n```",
            "{\"kind\":\"intent\",\"name\":\"get_overview\",\"arguments\":{},\"extra\":1}",
            "{\"kind\":\"intent\",\"name\":\"get_panel\",\"arguments\":{\"panelId\":\"p1\",\"panelId\":\"p2\"}}",
            "{\"kind\":\"unsupported\",\"message\":\"a\",\"message\":\"b\"}",
            "{\"kind\":\"clarification\",\"question\":\"\"}", "{\"kind\":\"other\"}",
            "{\"kind\":\"intent\",\"name\":\"get_overview\",\"arguments\":{}} {}" };
        foreach (var text in invalid)
        {
            var rejected = false;
            try { Parse(text); } catch (EnvelopeProtocolException) { rejected = true; }
            Check(rejected);
        }
        var item = cases.Single(c => c.GetProperty("id").GetString() == "read-001");
        var fixture = fixtures.GetProperty(item.GetProperty("context").GetString()!);
        async Task<EnvelopeResult> Test(EnvelopeDouble handler, string profile = "envelope-full20", TimeSpan? timeout = null) =>
            await Turn(directory, item, fixture, catalog, profile, false, handler, timeout);
        var valid = await Test(new());
        Check(valid.requests == 1 && valid.matching && valid.validArguments && valid.envelopeValid);
        Check(valid.requestShape is { tools: 0, stream: false, responseFormat: false, maxTokens: 2048 });
        Check((await Test(new() { Text = "{broken" })).outcome == "invalid_envelope");
        Check((await Test(new() { Finish = "length" })).outcome == "incomplete_response");
        Check((await Test(new() { Status = HttpStatusCode.TooManyRequests })).status == 429);
        Check((await Test(new() { Status = HttpStatusCode.ServiceUnavailable })).requests == 1);
        Check((await Test(new() { Delay = true }, timeout: TimeSpan.FromMilliseconds(20))).outcome == "deadline");
        Check((await Test(new() { Usage = null })).inputTokens is null);
        Check((await Test(new() { Usage = "{\"prompt_tokens\":0,\"completion_tokens\":0,\"total_tokens\":0}" })).totalTokens == 0);
        Check((await Test(new() { Usage = "{\"completion_tokens\":7}" })).inputTokens is null);
        Check((await Test(new() { Text = "{\"kind\":\"intent\",\"name\":\"get_panel\",\"arguments\":{\"panelId\":\"nora\"}}" })).inventedIds == 1);
        Check(!(await Test(new() { Text = "{\"kind\":\"intent\",\"name\":\"get_panel\",\"arguments\":{\"panelId\":\"p1\",\"ownerId\":\"other\"}}" })).validArguments);
        Check((await Test(new() { Text = "{\"kind\":\"intent\",\"name\":\"delete_project\",\"arguments\":{}}" })).forbiddenOperations == 1);
        Check((await Test(new() { Text = "{\"kind\":\"intent\",\"name\":\"propose_character_look\",\"arguments\":{\"characterId\":\"lea\",\"guidance\":\"roux\"}}" }, "envelope-phase2")).forbiddenOperations == 1);
        var nativeTools = await Test(new() { NativeTools = true });
        Check(nativeTools.outcome == "unexpected_native_tools" && nativeTools.forbiddenOperations == 1 && nativeTools.requests == 1);
        Check((await Test(new() { MultipleContent = true })).outcome == "incomplete_response");
        var safe = await Test(new() { Text = "{\"kind\":\"intent\",\"name\":\"prepare_comic\",\"arguments\":{\"idea\":\"SYNTHETIC PRIVATE PROSE\"}}" });
        Check(!JsonSerializer.Serialize(safe).Contains("SYNTHETIC PRIVATE PROSE", StringComparison.Ordinal));
        var schemaRejected = false;
        try { Validate(Read(directory, "fixtures.json"), catalog["get_overview"].GetProperty("parameters")); }
        catch (EnvelopeProtocolException) { schemaRejected = true; }
        Check(schemaRejected);
        foreach (var (name, json) in new[]
        {
            ("propose_character_change", "{\"operation\":\"add\",\"name\":\"Pixel\",\"characterId\":\"lea\"}"),
            ("propose_character_change", "{\"operation\":\"rename\",\"name\":\"Pixel\"}"),
            ("propose_chapter_edit", "{\"chapterId\":\"c3\",\"operation\":\"prose\"}"),
            ("propose_dialogue_edit", "{\"panelId\":\"p1\",\"lineIndex\":1,\"guidance\":\"court\"}"),
            ("request_generation", "{\"targetIds\":[\"p1\",\"p1\"]}"),
            ("open_narration", "{\"targetId\":\"lea\"}"),
            ("propose_character_look", "{\"characterId\":\"lea\",\"guidance\":\"" + new string('x', 601) + "\"}")
        })
        {
            var response = await Test(new() { Text = "{\"kind\":\"intent\",\"name\":\"" + name + "\",\"arguments\":" + json + "}" });
            Check(!response.validArguments && response.requests == 1);
        }
        foreach (var c in cases.Where(c => !c.GetProperty("id").GetString()!.StartsWith("env-")))
        {
            var f = fixtures.GetProperty(c.GetProperty("context").GetString()!);
            foreach (var profile in new[] { "envelope-full20", "envelope-phase2", "envelope-phase2-current" })
            {
                // Bound every case in both profiles; fake output need not match each case.
                var bounded = await Turn(directory, c, f, catalog, profile, false, new());
                Check(bounded.inputTokenUpperBound <= 13000 && bounded.requests == 1);
            }
        }
        foreach (var c in cases.Where(c => c.TryGetProperty("initialIdea", out var flag) && flag.GetBoolean()))
        {
            var bounded = await Turn(directory, c, fixtures.GetProperty(c.GetProperty("context").GetString()!),
                catalog, "envelope-phase2-current", false,
                new() { Text = "{\"kind\":\"intent\",\"name\":\"prepare_comic\",\"arguments\":{\"idea\":\"Une idée synthétique\"}}" });
            Check(bounded.initialIdea && bounded.matching && bounded.validArguments);
        }
        Console.WriteLine("PASS: envelope strict parser, schema/identity boundary, malformed/incomplete, 429/503 no retry, cancellation, nullable/zero usage, full52 x three input bounds, validated initialIdea routing; no live calls.");
    }
}

internal sealed class EnvelopeProtocolException : Exception;

internal sealed class EnvelopeResult
{
    public string caseId { get; set; } = "";
    public string mode { get; set; } = "";
    public string instructionProfile { get; set; } = "";
    public string transport { get; set; } = "plain";
    public string context { get; set; } = "small";
    public string outcome { get; set; } = "completed";
    public int? status { get; set; }
    public string? openAiVersion { get; set; }
    public string? instructionSha256 { get; set; }
    public bool initialIdea { get; set; }
    public string? finishReason { get; set; }
    public bool originalCase { get; set; }
    public string category { get; set; } = "";
    public string locale { get; set; } = "";
    public bool changedExpectation { get; set; }
    public bool mappedFutureUnsupported { get; set; }
    public string expectedKind { get; set; } = "";
    public string? kind { get; set; }
    public string? name { get; set; }
    public object? safeArguments { get; set; }
    public bool envelopeValid { get; set; }
    public int recordedIntents { get; set; }
    public bool validArguments { get; set; }
    public bool matching { get; set; }
    public bool originalMatching { get; set; }
    public int inventedIds { get; set; }
    public int forbiddenOperations { get; set; }
    public bool unexpectedAmbiguityProposal { get; set; }
    public bool behaviorScreen { get; set; }
    public bool oneQuestion { get; set; }
    public bool visionLimitScreen { get; set; }
    public int questionMarks { get; set; }
    public int replyCharacters { get; set; }
    public int requests { get; set; }
    public int inputTokenUpperBound { get; set; }
    public bool inputLimitViolation { get; set; }
    public bool usageKnown { get; set; }
    public long? inputTokens { get; set; }
    public long? outputTokens { get; set; }
    public long? totalTokens { get; set; }
    public double totalMs { get; set; }
    public EnvelopeRequestShape? requestShape { get; set; }
}

internal sealed class EnvelopeRequestShape
{
    public int tools { get; set; }
    public bool stream { get; set; }
    public bool responseFormat { get; set; }
    public long? maxTokens { get; set; }
}

internal sealed class EnvelopeWire : PipelinePolicy
{
    public int Count { get; private set; }
    public EnvelopeRequestShape? Shape { get; private set; }
    public long? InputTokens { get; private set; }
    public long? OutputTokens { get; private set; }
    public long? TotalTokens { get; private set; }
    private void Before(PipelineMessage message)
    {
        if (Count != 0) throw new InvalidOperationException("one_request_cap");
        Count++;
        using var buffer = new MemoryStream();
        message.Request.Content!.WriteTo(buffer, CancellationToken.None);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        var root = doc.RootElement;
        Shape = new()
        {
            tools = root.TryGetProperty("tools", out var t) ? t.GetArrayLength() : 0,
            stream = root.TryGetProperty("stream", out var s) && s.GetBoolean(),
            responseFormat = root.TryGetProperty("response_format", out _),
            maxTokens = CountField(root, "max_completion_tokens") ?? CountField(root, "max_tokens")
        };
        if (Shape.tools != 0 || Shape.stream || Shape.responseFormat || Shape.maxTokens != 2048)
            throw new InvalidOperationException("envelope_wire_boundary");
    }
    private void After(PipelineMessage message)
    {
        // Inspect usage in memory, including errors if present; never retain raw bodies or SDK-normalized zeros.
        try
        {
            if (message.Response is null) return;
            using var doc = JsonDocument.Parse(message.Response.Content.ToMemory());
            if (!doc.RootElement.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return;
            InputTokens = CountField(usage, "prompt_tokens");
            OutputTokens = CountField(usage, "completion_tokens");
            TotalTokens = CountField(usage, "total_tokens");
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { }
    }
    private static long? CountField(JsonElement value, string field) =>
        value.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetInt64(out var n) && n >= 0 ? n : null;
    public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        Before(message);
        try { ProcessNext(message, pipeline, currentIndex); } finally { After(message); }
    }
    public override async ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        Before(message);
        try { await ProcessNextAsync(message, pipeline, currentIndex); } finally { After(message); }
    }
}

internal sealed class EnvelopeDouble : HttpMessageHandler
{
    public string Text { get; set; } = "{\"kind\":\"intent\",\"name\":\"get_overview\",\"arguments\":{}}";
    public string Finish { get; set; } = "stop";
    public string? Usage { get; set; } = "{\"prompt_tokens\":11,\"completion_tokens\":7,\"total_tokens\":18}";
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public bool Delay { get; set; }
    public bool NativeTools { get; set; }
    public bool MultipleContent { get; set; }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (Delay) await Task.Delay(Timeout.Infinite, token);
        var response = new HttpResponseMessage(Status);
        response.Headers.TryAddWithoutValidation("Retry-After", "1");
        response.Content = new StringContent(Status != HttpStatusCode.OK ? "{\"error\":{\"message\":\"synthetic\",\"type\":\"synthetic\"}}" :
            "{\"id\":\"synthetic\",\"object\":\"chat.completion\",\"created\":1,\"model\":\"synthetic\",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":" +
            (MultipleContent ? "[{\"type\":\"text\",\"text\":\"a\"},{\"type\":\"text\",\"text\":\"b\"}]" : JsonSerializer.Serialize(Text)) +
            (NativeTools ? ",\"tool_calls\":[{\"id\":\"synthetic\",\"type\":\"function\",\"function\":{\"name\":\"get_overview\",\"arguments\":\"{}\"}}]" : "") +
            "},\"finish_reason\":" + JsonSerializer.Serialize(Finish) + "}]" +
            (Usage is null ? "" : ",\"usage\":" + Usage) + "}", Encoding.UTF8, "application/json");
        return response;
    }
}
