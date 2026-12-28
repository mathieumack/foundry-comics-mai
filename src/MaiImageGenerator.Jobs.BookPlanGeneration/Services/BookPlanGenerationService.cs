using System.Text.Json;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Services;
using MaiImageGenerator.Shared.Telemetry;
using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;
using System.ClientModel;

namespace MaiImageGenerator.Jobs.BookPlanGeneration.Services;

public sealed class BookPlanGenerationService
{
    private const int MaximumChapterCount = 30;
    private const string Instructions = """
        You are a professional book editor and fiction writer. Follow the requested output format exactly,
        preserve the supplied plot and character continuity, and do not add Markdown or commentary unless asked.
        """;
    private readonly ChatClient _client;
    private readonly string _model;
    private readonly ILogger<BookPlanGenerationService> _logger;
    private readonly IBookPlanGenerationStore _kickoffStore;
    private readonly ChatClient _kickoffClient;

    public BookPlanGenerationService(
        OpenAIClient client,
        IOptions<FoundryOptions> options,
        MaiImageGeneratorDbContext dbContext,
        ILogger<BookPlanGenerationService> logger,
        IBookPlanGenerationStore? kickoffStore = null,
        [FromKeyedServices("book-kickoff")] OpenAIClient? kickoffClient = null)
    {
        _client = client.GetChatClient(options.Value.PromptModel);
        _model = options.Value.PromptModel;
        _logger = logger;
        _kickoffStore = kickoffStore ?? new BookPlanGenerationStore(dbContext);
        _kickoffClient = (kickoffClient ?? client).GetChatClient(options.Value.PromptModel);
    }

    public async Task ProcessAsync(
        BookPlanGenerationRequestMessage request,
        CancellationToken cancellationToken)
    {
        Validate(request);
        if (request.Kickoff)
        {
            await ProcessKickoffAsync(request, cancellationToken);
            return;
        }
        var project = await OperationTelemetry.TrackAsync(_logger, "GenerateBookPlan", "LoadProject", "Database",
            () => _kickoffStore.FindAsync(request.OwnerId, request.ProjectId, cancellationToken), cancellationToken)
            ?? throw new InvalidOperationException($"Project '{request.ProjectId}' was not found.");

        if (project.DeletionRequestedAt is not null)
        {
            return;
        }

        if (project.Type != ProjectType.Book)
        {
            throw new InvalidOperationException($"Project '{request.ProjectId}' is not a book.");
        }

        var plan = project.BookPlan
            ?? throw new InvalidOperationException($"Project '{request.ProjectId}' has no queued book plan.");
        if (BookImageGenerationLease.IsActive(project, DateTimeOffset.UtcNow))
        {
            throw new InvalidOperationException(
                $"Project '{request.ProjectId}' has an active chapter image batch.");
        }

        if (!string.Equals(plan.GenerationRequestId, request.RequestId, StringComparison.Ordinal) ||
            plan.Status == GenerationStatus.Completed)
        {
            return;
        }

        plan.Status = GenerationStatus.Processing;
        plan.Prompt = BuildPlanPrompt(project, request.ChapterCount);
        plan.Error = null;
        plan.ErrorCode = null;
        project.SchemaVersion = 3;
        var trace = new AiGenerationTrace
        {
            Operation = "book-plan", Model = _model, StartedAt = DateTimeOffset.UtcNow
        };
        plan.Traces.Add(trace);
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await OperationTelemetry.TrackAsync(_logger, "GenerateBookPlan", "PersistProcessing", "Database",
            () => SavePlanAsync(project, cancellationToken), cancellationToken);

        using var provider = _logger.BeginScope("Provider:{Provider} Model:{Model}",
            "AzureFoundry", OperationTelemetry.Token(_model));
        var operation = new OperationTelemetry(_logger, "GenerateBookPlan", "WritePlan", "AI");
        try
        {
            using (var capture = AiTraceCapture.Begin(trace, "book-plan", _model))
            {
                try
                {
                    var agent = new FoundryChatTraceClient(_client, trace).AsAIAgent(
                        instructions: Instructions, name: "BookPlanGenerationJob");
                    var response = await agent.RunAsync(plan.Prompt, cancellationToken: cancellationToken);
                    var generatedChapters = ParsePlan(response.ToString(), request.ChapterCount);
                    for (var index = 0; index < Math.Min(generatedChapters.Count, plan.Chapters.Count); index++)
                    {
                        PreserveChapterWork(generatedChapters[index], plan.Chapters[index]);
                    }

                    plan.Chapters = generatedChapters;
                    capture.Complete();
                    operation.Complete();
                }
                catch (Exception exception)
                {
                    if (exception is OperationCanceledException)
                        capture.Cancel();
                    operation.Fail(exception, cancellationToken, status: (exception as ClientResultException)?.Status,
                        requestId: trace.RequestId);
                    throw;
                }
            }

            plan.Status = GenerationStatus.Completed;
            plan.Error = null;
            plan.ErrorCode = null;
            plan.Revision = checked(plan.Revision + 1);
            project.UpdatedAt = DateTimeOffset.UtcNow;
            await OperationTelemetry.TrackAsync(_logger, "GenerateBookPlan", "PersistResult", "Database",
                () => SavePlanAsync(project, CancellationToken.None), CancellationToken.None);
        }
        catch (Exception exception)
        {
            plan.Status = GenerationStatus.Failed;
            plan.Error = "The book plan could not be generated. Retry planning to try again.";
            plan.ErrorCode = FailureCode(exception);
            project.UpdatedAt = DateTimeOffset.UtcNow;
            await OperationTelemetry.TrackAsync(_logger, "GenerateBookPlan", "PersistFailure", "Database",
                () => SavePlanAsync(project, CancellationToken.None), CancellationToken.None);
            throw;
        }
    }

    private async Task SavePlanAsync(ProjectDocument project, CancellationToken token)
    {
        if (!await _kickoffStore.TrySaveAsync(project, token))
            throw new DbUpdateConcurrencyException("The book plan changed during generation.");
    }

    private async Task ProcessKickoffAsync(BookPlanGenerationRequestMessage request, CancellationToken token)
    {
        var project = await _kickoffStore.FindAsync(request.OwnerId, request.ProjectId, token)
            ?? throw new InvalidOperationException("The queued book was not found.");
        var plan = project.BookPlan ?? throw new InvalidOperationException("The book has no queued plan.");
        if (project.Type != ProjectType.Book)
            throw new InvalidOperationException("The queued project is not a book.");
        if (project.DeletionRequestedAt is not null || plan.GenerationRequestId != request.RequestId ||
            plan.Status is GenerationStatus.Completed or GenerationStatus.Failed ||
            plan.KickoffAppliedAt is not null)
            return;
        // A persisted call reservation must not be billed again after redelivery or process loss.
        if (plan.Traces.Any(trace => trace.Operation == "book-kickoff" && trace.RunId == request.RequestId))
            return;
        if (plan.Chapters.Count != 0 || BookImageGenerationLease.IsActive(project, DateTimeOffset.UtcNow))
        {
            await FailKickoffAsync(request, "inputs-changed", null, plan.KickoffDispatchId);
            return;
        }

        var prompt = BuildKickoffPrompt(project, request.ChapterCount);
        var trace = new AiGenerationTrace
        {
            Operation = "book-kickoff", Model = _model, RunId = request.RequestId, StartedAt = DateTimeOffset.UtcNow,
            Status = "reserved"
        };
        plan.Status = GenerationStatus.Processing;
        plan.Error = null;
        plan.ErrorCode = null;
        plan.Prompt = null;
        plan.Traces.Add(trace);
        project.UpdatedAt = DateTimeOffset.UtcNow;
        if (!await _kickoffStore.TrySaveAsync(project, token))
        {
            await FailKickoffAsync(request, "inputs-changed", null, plan.KickoffDispatchId);
            return;
        }

        try
        {
            using (var capture = AiTraceCapture.Begin(trace, "book-kickoff", _model))
            {
                try
                {
                    ChatCompletion completion = await new FoundryChatTraceClient(_kickoffClient, trace).CompleteChatAsync(
                        [new SystemChatMessage(Instructions), new UserChatMessage(prompt)],
                        new ChatCompletionOptions(), token);
                    if (completion.FinishReason == ChatFinishReason.ContentFilter || !string.IsNullOrWhiteSpace(completion.Refusal))
                        throw new FoundryGenerationException("The book kickoff was refused.")
                        { FailureKind = FoundryGenerationFailureKind.ContentSafetyRejected };
                    if (completion.FinishReason != ChatFinishReason.Stop)
                        throw new FormatException("The book kickoff response is incomplete.");
                    var content = string.Concat(completion.Content.Select(part => part.Text));
                    var result = ParseKickoff(content, project, request);
                    token.ThrowIfCancellationRequested();
                    if (plan.GenerationRequestId != request.RequestId || plan.Chapters.Count != 0 ||
                        project.DeletionRequestedAt is not null || BookImageGenerationLease.IsActive(project, DateTimeOffset.UtcNow))
                        throw new DbUpdateConcurrencyException("Book kickoff inputs changed.");
                    plan.Chapters = result.Chapters.ToList();
                    project.Characters.AddRange(result.NewCharacters);
                    plan.KickoffAppliedAt = DateTimeOffset.UtcNow;
                    plan.Status = GenerationStatus.Completed;
                    plan.Error = null;
                    plan.ErrorCode = null;
                    plan.Revision = checked(plan.Revision + 1);
                    capture.Complete();
                }
                catch (OperationCanceledException)
                {
                    capture.Cancel();
                    throw;
                }
            }

            project.UpdatedAt = DateTimeOffset.UtcNow;
            if (!await _kickoffStore.TrySaveAsync(project, CancellationToken.None))
                await FailKickoffAsync(request, "inputs-changed", trace, plan.KickoffDispatchId);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ClientResultException or
            FoundryGenerationException or HttpRequestException or IOException or OperationCanceledException or
            TimeoutException or DbUpdateConcurrencyException)
        {
            await FailKickoffAsync(request, FailureCode(exception), trace, plan.KickoffDispatchId);
        }
    }

    private async Task FailKickoffAsync(
        BookPlanGenerationRequestMessage request, string code, AiGenerationTrace? trace, string? dispatchId)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var current = await _kickoffStore.FindAsync(request.OwnerId, request.ProjectId, CancellationToken.None);
            if (current?.BookPlan is not { } plan || current.DeletionRequestedAt is not null ||
                plan.GenerationRequestId != request.RequestId || plan.KickoffDispatchId != dispatchId ||
                plan.KickoffAppliedAt is not null ||
                plan.Status == GenerationStatus.Completed)
                return;
            if (trace is null && plan.Status == GenerationStatus.Processing &&
                plan.Traces.Any(item => item.Operation == "book-kickoff" && item.RunId == request.RequestId))
                return;
            plan.Status = GenerationStatus.Failed;
            plan.ErrorCode = code;
            plan.Error = "The book preparation failed. Retry preparation or create a plan without characters.";
            if (trace is not null)
            {
                var index = plan.Traces.FindIndex(item => item.Operation == "book-kickoff" && item.RunId == request.RequestId);
                if (index >= 0)
                    plan.Traces[index] = AiTraceCapture.Clone(trace);
            }
            current.UpdatedAt = DateTimeOffset.UtcNow;
            if (await _kickoffStore.TrySaveAsync(current, CancellationToken.None))
            {
                _logger.LogWarning("Book kickoff {RequestId} stopped: {Reason}.", request.RequestId, code);
                return;
            }
        }
        throw new DbUpdateConcurrencyException("The book kickoff failure checkpoint could not be saved.");
    }

    private static string FailureCode(Exception error) => error switch
    {
        DbUpdateConcurrencyException => "inputs-changed",
        JsonException or FormatException => "invalid-output",
        OperationCanceledException or TimeoutException => "provider-timeout",
        ClientResultException { Status: 408 or 504 } => "provider-timeout",
        FoundryGenerationException { FailureKind: FoundryGenerationFailureKind.ContentSafetyRejected } => "content-safety-rejected",
        FoundryGenerationException { FailureKind: FoundryGenerationFailureKind.InvalidOutput } => "invalid-output",
        ClientResultException { Status: 400 } client when
            client.Message.Contains("content_filter", StringComparison.OrdinalIgnoreCase) ||
            client.Message.Contains("content_safety_violation", StringComparison.OrdinalIgnoreCase) => "content-safety-rejected",
        _ => "provider-failed"
    };

    private static string BuildKickoffPrompt(ProjectDocument project, int chapterCount) => $$"""
        Create a complete structured plan with exactly {{chapterCount}} chapters for this book, and its cast.
        Source idea: {{project.SourceIdea}}
        Creative context: {{project.Context}}
        Existing characters (ids and names only; reuse them by id, never list them again):
        {{JsonSerializer.Serialize(project.Characters.OrderBy(character => character.Id, StringComparer.Ordinal).Take(32)
            .Select(character => new { id = character.Id, name = character.Name }), JsonSerializerOptions.Web)}}
        Return only JSON:
        {"cast":[{"key":"visitor","name":"..."}],"chapters":[{"title":"...","summary":"...","characterEvents":"...",
        "continuity":"...","illustrationScene":"...","characters":["visitor"]}]}
        Cast: zero to six new named characters. Keys: 1-24 lowercase letters a-z; names: 1-40 characters.
        Use exact names from the idea; invent names only when none are supplied. Do not duplicate existing names or keys.
        Every new cast member must appear in at least one chapter. Chapter characters are cast keys or existing IDs,
        possibly an empty list. All four old chapter fields must be non-empty detailed strings.
        illustrationScene: one concrete visual moment (who, where, doing what), one to three sentences in the idea's
        language, at most 1500 characters, no text, captions or speech bubbles. If none is suitable, use an empty string.
        Do not write chapter prose or generate images.
        """;

    private static BookKickoffResult ParseKickoff(
        string content, ProjectDocument project, BookPlanGenerationRequestMessage request)
    {
        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        if (start < 0 || end < start)
            throw new JsonException("The kickoff response did not contain JSON.");
        var output = JsonSerializer.Deserialize<KickoffOutput>(content[start..(end + 1)], JsonSerializerOptions.Web);
        if (output?.Cast is null || output.Chapters is null)
            throw new JsonException("The kickoff response is incomplete.");
        var chapters = output.Chapters.Select(chapter => chapter is null ? null : new BookKickoffChapter(
            chapter.Title, ReadPlanText(chapter.Summary), ReadPlanText(chapter.CharacterEvents),
            ReadPlanText(chapter.Continuity), chapter.IllustrationScene, chapter.Characters)).ToArray();
        return BookKickoffResolver.Resolve(output.Cast, chapters, project.Characters, request.RequestId, request.ChapterCount);
    }

    private static void Validate(BookPlanGenerationRequestMessage request)
    {
        if (request.SchemaVersion != 1 ||
            !string.Equals(request.JobType, BookPlanGenerationRequestMessage.MessageType, StringComparison.Ordinal) ||
            !Guid.TryParse(request.ProjectId, out _) ||
            string.IsNullOrWhiteSpace(request.OwnerId) ||
            !Guid.TryParseExact(request.RequestId, "N", out _) ||
            request.ChapterCount is < 1 or > MaximumChapterCount)
        {
            throw new InvalidDataException("The book plan generation message is invalid.");
        }
    }

    private static string BuildPlanPrompt(ProjectDocument project, int chapterCount) => $$"""
        Create a complete structured plan with exactly {{chapterCount}} chapters for this book.
        Source idea: {{project.SourceIdea}}
        Creative context: {{project.Context}}
        Return only JSON with this shape:
        {"chapters":[{"title":"...","summary":"...","characterEvents":"...","continuity":"..."}]}
        All four chapter fields must be non-empty strings. Put detailed notes inside those strings;
        do not use nested objects or arrays for summary, characterEvents, or continuity.
        Every field must be detailed enough to guide later prose and illustration generation. Continuity must include
        relevant settings, plot points, character state, unresolved threads, and context needed to avoid contradictions.
        """;

    private static List<BookChapter> ParsePlan(string content, int chapterCount)
    {
        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            throw new JsonException("The response did not contain a JSON object.");
        }

        var result = JsonSerializer.Deserialize<PlanResult>(
            content[start..(end + 1)],
            JsonSerializerOptions.Web);
        if (result?.Chapters is null ||
            result.Chapters.Count != chapterCount ||
            result.Chapters.Any(chapter =>
                chapter is null || string.IsNullOrWhiteSpace(chapter.Title)))
        {
            throw new JsonException("The response did not contain a complete book plan.");
        }

        return result.Chapters.Select((chapter, index) => new BookChapter
        {
            Id = Guid.NewGuid().ToString("N"),
            Number = index + 1,
            Title = chapter.Title.Trim(),
            Summary = ReadPlanText(chapter.Summary),
            CharacterEvents = ReadPlanText(chapter.CharacterEvents),
            Continuity = ReadPlanText(chapter.Continuity),
            ProseStatus = GenerationStatus.Pending,
            ImageStatus = GenerationStatus.Pending
        }).ToList();
    }

    private static string ReadPlanText(JsonElement value)
    {
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim(),
            JsonValueKind.Object => string.Join(
                Environment.NewLine,
                value.EnumerateObject().Select(property => $"{property.Name}: {ReadPlanText(property.Value)}")),
            JsonValueKind.Array => string.Join(
                Environment.NewLine,
                value.EnumerateArray().Select(ReadPlanText)),
            _ => throw new JsonException("A book plan field must contain text, an object of notes, or a list of notes.")
        };

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new JsonException("A book plan field must not be empty.");
        }

        return text;
    }

    private static void PreserveChapterWork(BookChapter generated, BookChapter saved)
    {
        generated.Id = saved.Id;
        generated.CharacterIds = saved.CharacterIds.ToList();
        generated.ProsePrompt = saved.ProsePrompt;
        generated.Prose = saved.Prose;
        generated.ProseStatus = saved.ProseStatus;
        generated.ProseError = saved.ProseError;
        generated.ImagePrompt = saved.ImagePrompt;
        generated.ImageBlobName = saved.ImageBlobName;
        generated.ImageStatus = saved.ImageStatus;
        generated.ImageError = saved.ImageError;
        generated.ProseTraces = saved.ProseTraces.Select(AiTraceCapture.Clone).ToList();
        generated.ImageTraces = saved.ImageTraces.Select(AiTraceCapture.Clone).ToList();
    }

    private sealed record PlanResult(IReadOnlyList<PlanChapter>? Chapters);
    private sealed record KickoffOutput(IReadOnlyList<CastOutput?>? Cast, IReadOnlyList<KickoffChapter?>? Chapters);
    private sealed record KickoffChapter(string? Title, JsonElement Summary, JsonElement CharacterEvents,
        JsonElement Continuity, string? IllustrationScene, string[]? Characters);
    private sealed record PlanChapter(string Title, JsonElement Summary, JsonElement CharacterEvents, JsonElement Continuity);
}
