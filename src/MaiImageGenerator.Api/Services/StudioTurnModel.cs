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
        return new
        {
            title = Clip(project.Title, 200), language = "fr", canSeeImages = false,
            capabilities = StudioIntentRegistry.All.Select(item => item.Name),
            scriptRevision = script?.Revision,
            characters = project.Characters.Take(32).Select(character => new
            {
                id = character.Id, name = Clip(character.Name, 200), missingPhoto = character.References.Count == 0
            }),
            scenes = script?.Scenes.Take(8).Select(scene => new
            {
                id = scene.Id, goal = Clip(scene.Goal, 200),
                panels = scene.Panels.Take(8).Select(panel => new
                {
                    id = panel.Id, moment = Clip(panel.DepictedInstant, 200), action = Clip(panel.VisibleAction, 200)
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
            "open_narration" when script?.Scenes.SelectMany(scene => scene.Panels).Any(panel => panel.Id.ToString("D") == id) == true =>
                new { action = "open_narration", targetId = id },
            "export" => new { action = "export", format = "png" },
            _ => throw new StudioNotFoundException()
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
