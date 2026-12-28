using System.Text.Json;
using System.Text.RegularExpressions;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.Extensions.Options;
using OpenAI.Chat;

namespace MaiImageGenerator.Api.Services;

public sealed record StudioModelResult(string Envelope, int? InputTokens, int? OutputTokens);
public interface IStudioTurnModel
{
    Task<StudioModelResult> CompleteAsync(string material, CancellationToken token);
}

public sealed class StudioTurnModel(ChatClient client, IOptions<StudioOptions> options) : IStudioTurnModel
{
    public async Task<StudioModelResult> CompleteAsync(string material, CancellationToken token)
    {
        // Direct non-streaming client: no FoundryChatTraceClient or AiGenerationTrace retains chat bodies.
        // UTF-8 bytes bound tokens conservatively (at most one token per input byte), including instructions.
        if (System.Text.Encoding.UTF8.GetByteCount(material + StudioIntentRegistry.Instructions) >
            options.Value.MaxInputTokens - 512)
            throw new StudioConflictException("input_limit");
        var completion = await client.CompleteChatAsync(
            [new SystemChatMessage(StudioIntentRegistry.Instructions), new UserChatMessage(material)],
            new ChatCompletionOptions { MaxOutputTokenCount = options.Value.MaxOutputTokens }, token);
        if (completion.Value.FinishReason != ChatFinishReason.Stop || completion.Value.Content.Count != 1 ||
            completion.Value.ToolCalls.Count != 0)
            throw new StudioProtocolException();
        return new(completion.Value.Content[0].Text, completion.Value.Usage?.InputTokenCount,
            completion.Value.Usage?.OutputTokenCount);
    }
}

public sealed record StudioChapterText(string Id, int Number, int Revision, string? Prose, int ProseLength, bool Truncated);

public static class StudioProjectContext
{
    public static IReadOnlyList<StudioChapterText> ChapterText(
        StudioSessionContext context, ProjectDocument project, string message, IReadOnlyList<string> selections)
    {
        context.EnsureProject(project);
        if (project.Type != ProjectType.Book || project.BookPlan is not { } plan) return [];
        var numbers = Regex.Matches(message, @"\b(?:chapitre|chapter)\s+([1-9][0-9]?)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)
            .Select(match => int.Parse(match.Groups[1].Value)).ToHashSet();
        var chapters = plan.Chapters.Where(chapter => numbers.Contains(chapter.Number) || selections.Contains(chapter.Id))
            .OrderBy(chapter => chapter.Number).ToArray();
        if (chapters.Length > 2)
            throw new StudioConflictException("chapter_context_limit");
        return chapters.Select(chapter => new StudioChapterText(chapter.Id, chapter.Number, plan.Revision,
            Clip(chapter.Prose, 1200), chapter.Prose?.Length ?? 0, chapter.Prose?.Length > 1200)).ToArray();
    }

    public static object Overview(StudioSessionContext context, ProjectDocument project)
    {
        context.EnsureProject(project);
        var script = ComicScriptStorage.Read(project);
        var bible = VisualBibleStorage.Read(project);
        var book = project.Type == ProjectType.Book ? project.BookPlan : null;
        return new
        {
            title = Clip(project.Title, 200), language = "fr", projectType = project.Type.ToString(), canSeeImages = false,
            capabilities = StudioIntentRegistry.All.Where(item => SupportsIntent(project.Type, item.Name)).Select(item => item.Name),
            scriptRevision = script?.Revision,
            bookPlan = book is null ? null : new
            {
                revision = book.Revision, status = book.Status.ToString(),
                chapters = book.Chapters.OrderBy(chapter => chapter.Number).Take(30).Select(chapter => new
                {
                    id = chapter.Id, number = chapter.Number, title = Clip(chapter.Title, 200),
                    summary = Clip(chapter.Summary, 240), characterEvents = Clip(chapter.CharacterEvents, 160),
                    continuity = Clip(chapter.Continuity, 160), proseStatus = chapter.ProseStatus.ToString(),
                    hasProse = !string.IsNullOrWhiteSpace(chapter.Prose), hasIllustration = chapter.ImageBlobName is not null,
                    characters = chapter.CharacterIds.Select(id => project.Characters.SingleOrDefault(character => character.Id == id))
                        .Where(character => character is not null)
                        .Select(character => new { id = character!.Id, name = Clip(character.Name, 120), missingPhoto = character.References.Count == 0 })
                })
            },
            characters = project.Characters.Take(32).Select(character => new
            {
                id = character.Id, name = Clip(character.Name, 200), missingPhoto = character.References.Count == 0,
                guidance = bible.Entries.SingleOrDefault(entry =>
                    entry.Kind == VisualBibleKind.Character && entry.CharacterId == character.Id)?.Guidance,
                outfit = bible.Entries.SingleOrDefault(entry =>
                    entry.Kind == VisualBibleKind.Character && entry.CharacterId == character.Id)?.Outfit,
                expression = bible.Entries.SingleOrDefault(entry =>
                    entry.Kind == VisualBibleKind.Character && entry.CharacterId == character.Id)?.Expression
            }),
            ending = Clip(script?.Ending, 600),
            availableLayouts = AvailableLayouts(project, script),
            scenes = script?.Scenes.Take(8).Select(scene => new
            {
                id = scene.Id, number = scene.Order, goal = Clip(scene.Goal, 200),
                panels = scene.Panels.Take(8).Select(panel => new
                {
                    id = panel.Id, number = panel.Order, moment = Clip(panel.DepictedInstant, 600),
                    action = Clip(panel.VisibleAction, 600), framing = Clip(panel.Framing, 600),
                    caption = Clip(panel.ReaderTakeaway, 600),
                    visualSourceField = ComicStoryboardService.GetVisualSource(panel).Field,
                    dialogue = panel.Dialogue?.Select((line, index) => new
                    {
                        lineIndex = index, line.Order, line.SpeakerId, text = Clip(line.Text, 600)
                    })
                })
            })
        };
    }

    // An incomplete saved draft (for example one left by the retired script form) must stay readable by the Studio;
    // layout previews need a complete script, so none are offered until the author completes it.
    private static string[] AvailableLayouts(ProjectDocument project, ComicScriptDraft? script) =>
        script is null || ComicScriptValidator.FindError(script, project.Characters.Select(character => character.Id)) is not null
            ? []
            : ComicPacingService.Derive(project, script.Revision, ComicStoryboardService.Read(project)?.Draft?.Revision ?? 0)
                .Options.Select(option => option.Template.ToString()).Distinct().ToArray();

    public static object Read(StudioSessionContext context, ProjectDocument project, StudioEnvelope envelope)
    {
        context.EnsureProject(project);
        var script = ComicScriptStorage.Read(project);
        var argument = StudioIntentRegistry.All.Single(item => item.Name == envelope.Name).Argument;
        var id = argument is null ? null : envelope.Arguments.GetProperty(argument).GetString();
        return envelope.Name switch
        {
            "get_overview" => Overview(context, project),
            "get_panel" => script?.Scenes.SelectMany(scene => scene.Panels).SingleOrDefault(panel => panel.Id.ToString("D") == id)
                ?? throw new StudioNotFoundException(),
            "get_scene" => script?.Scenes.SingleOrDefault(scene => scene.Id.ToString("D") == id)
                ?? throw new StudioNotFoundException(),
            "get_character" => Character(project, id),
            "get_book_chapter" => ReadBookChapter(project, id),
            "check_continuity" => Continuity(project),
            "open_narration" when script?.Scenes.SelectMany(scene => scene.Panels).Any(panel => panel.Id.ToString("D") == id) == true =>
                new { action = "open_narration", targetId = id },
            "open_narration" when project.Type == ProjectType.Book &&
                project.BookPlan?.Chapters.Any(chapter => chapter.Id == id && !string.IsNullOrWhiteSpace(chapter.Prose)) == true =>
                new { action = "open_narration", targetId = id },
            "export" when Text(envelope.Arguments, "format") is "png" or "epub" =>
                new { action = "export", format = Text(envelope.Arguments, "format") },
            _ => throw new StudioNotFoundException()
        };
    }

    private static object ReadBookChapter(ProjectDocument project, string? id)
    {
        var chapter = project.Type == ProjectType.Book
            ? project.BookPlan?.Chapters.SingleOrDefault(item => item.Id == id)
            : null;
        if (chapter is null) throw new StudioNotFoundException();
        return new
        {
            id = chapter.Id, chapter.Number, chapter.Title, chapter.Summary, chapter.CharacterEvents,
            chapter.Continuity, chapter.Prose, proseStatus = chapter.ProseStatus.ToString(),
            chapter.ProseError, chapter.ImagePrompt, chapter.ImageStatus,
            imageUri = chapter.ImageBlobName is null ? null : $"api/projects/{project.Id}/book/chapters/{chapter.Id}/image",
            characters = chapter.CharacterIds.Select(characterId => project.Characters.SingleOrDefault(character => character.Id == characterId))
                .Where(character => character is not null)
                .Select(character => new { id = character!.Id, name = character.Name, missingPhoto = character.References.Count == 0 })
        };
    }

    private static string Text(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String
            ? item.GetString() ?? "" : "";

    public static bool SupportsIntent(ProjectType type, string name) => type == ProjectType.Comic
        ? name is not ("prepare_book" or "get_book_chapter" or "propose_chapter_edit" or "propose_chapter_plan" or "propose_chapter_cast")
        : name is "get_overview" or "get_character" or "prepare_book" or "get_book_chapter" or "open_narration" or "export" or
            "propose_chapter_edit" or "propose_chapter_plan" or "propose_chapter_cast" or "propose_character_change" or
            "attach_reference" or "request_generation";

    private static object Continuity(ProjectDocument project)
    {
        var script = ComicScriptStorage.Read(project) ?? throw new StudioNotFoundException();
        var scenes = script.Scenes.Select(scene => ComicEditorialService.CheckContinuity(project, script.Revision, scene.Id)).ToArray();
        return new
        {
            requiresReview = scenes.Any(scene => scene.RequiresReview),
            hasSavedStates = scenes.Any(scene => scene.States.Count > 0),
            warnings = scenes.SelectMany(scene => scene.Warnings).ToArray()
        };
    }

    public static bool HasTarget(StudioSessionContext context, ProjectDocument project, string id)
    {
        context.EnsureProject(project);
        return project.Characters.Any(character => character.Id == id) ||
            project.Type == ProjectType.Book && project.BookPlan?.Chapters.Any(chapter => chapter.Id == id) == true ||
            ComicScriptStorage.Read(project)?.Scenes.Any(scene => scene.Id.ToString("D") == id ||
                scene.Panels.Any(panel => panel.Id.ToString("D") == id)) == true;
    }

    private static object Character(ProjectDocument project, string? id)
    {
        var character = project.Characters.SingleOrDefault(item => item.Id == id) ?? throw new StudioNotFoundException();
        return new
        {
            character.Id, character.Name, missingPhoto = character.References.Count == 0,
            guidance = VisualBibleStorage.Read(project)?.Entries.Where(item => item.CharacterId == id).Select(item => item.Guidance),
            panels = ComicScriptStorage.Read(project)?.Scenes.SelectMany(scene => scene.Panels)
                .Where(panel => panel.Characters.Any(item => item.CharacterId == id)).Select(panel => panel.Id)
        };
    }

    private static string? Clip(string? value, int max) => value is null ? null : value[..Math.Min(max, value.Length)];
}
