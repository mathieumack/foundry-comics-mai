using System.Text.Json;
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

public static class StudioProjectContext
{
    public static object Overview(StudioSessionContext context, ProjectDocument project)
    {
        context.EnsureProject(project);
        var script = ComicScriptStorage.Read(project);
        var bible = VisualBibleStorage.Read(project);
        return new
        {
            title = Clip(project.Title, 200), language = "fr", canSeeImages = false,
            capabilities = StudioIntentRegistry.All.Select(item => item.Name),
            scriptRevision = script?.Revision,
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
            availableLayouts = script is null ? [] : ComicPacingService.Derive(project, script.Revision,
                ComicStoryboardService.Read(project)?.Draft?.Revision ?? 0).Options.Select(option => option.Template.ToString()).Distinct().ToArray(),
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
            "check_continuity" => Continuity(project),
            "open_narration" when script?.Scenes.SelectMany(scene => scene.Panels).Any(panel => panel.Id.ToString("D") == id) == true =>
                new { action = "open_narration", targetId = id },
            "export" => new { action = "export", format = "png" },
            _ => throw new StudioNotFoundException()
        };
    }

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
