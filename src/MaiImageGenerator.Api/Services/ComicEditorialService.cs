using System.Security.Cryptography;
using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed class ComicEditorialService(MaiImageGeneratorDbContext db)
{
    private const int BoardLimit = 25;
    private const int MaxLineEdits = 32;
    private const int MaxReplacementLength = 1600;

    public async Task<ComicEditorialProposal> ProposeAsync(ProjectDocument project, ComicEditorialScope scope,
        ComicEditorialProposer proposer, CancellationToken token)
    {
        var (script, scene, targets) = Resolve(project, scope);
        var speakers = targets.Select(target => target.SpeakerId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var input = JsonSerializer.Serialize(new
        {
            Action = scope.Action.ToString(),
            script.Brief.GenreTone, script.StoryPromise,
            Scene = new { scene.Goal, scene.Obstacle, scene.Change },
            Targets = targets,
            Speakers = project.Characters.Where(character => speakers.Contains(character.Id))
                .Select(character => new { character.Id, character.Name })
        }, JsonSerializerOptions.Web);

        var proposal = new ComicEditorialProposal(scope, await proposer.ProposeAsync(input, token));
        try
        {
            _ = Validate(project, proposal);
        }
        catch (ArgumentException error)
        {
            throw new FoundryGenerationException("The model did not return a usable edit for the selected scope.", error);
        }

        // The text call can outlive concurrent saves. Do not return an edit for a superseded project read.
        var current = await db.Projects.AsNoTracking().WithPartitionKey(project.OwnerId)
            .SingleOrDefaultAsync(item => item.OwnerId == project.OwnerId && item.Id == project.Id, token);
        if (current is null || current.DeletionRequestedAt is not null || !ComicScriptStorage.Matches(current, scope.ScriptRevision))
            throw Stale();
        return proposal;
    }

    public async Task<ComicEditorialPreview> PreviewAsync(ProjectDocument project, ComicEditorialProposal proposal,
        CancellationToken token)
    {
        var (_, changes) = Validate(project, proposal);
        return await DescribeAsync(project, proposal, changes, token);
    }

    public async Task<ComicScriptDraft> ApplyAsync(ProjectDocument project, ApplyComicEditorialRequest request,
        CancellationToken token)
    {
        var (draft, changes) = Validate(project, request.Proposal);
        var impact = await DescribeAsync(project, request.Proposal, changes, token);
        if (!string.Equals(request.PreviewVersion, impact.Version, StringComparison.Ordinal))
            throw new ComicEditorialConflictException("The preview is no longer current. Review the impact again before applying.");

        var saved = draft with { Revision = checked(draft.Revision + 1) };
        var savedJson = ComicScriptStorage.Serialize(saved);
        project.ComicEditorialUndoJson = JsonSerializer.Serialize(
            new UndoCheckpoint(1, saved.Revision, project.ComicScriptJson!), JsonSerializerOptions.Web);
        project.ComicScriptJson = savedJson;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return saved;
    }

    public async Task<ComicScriptDraft> UndoAsync(ProjectDocument project, int scriptRevision, CancellationToken token)
    {
        var current = ReadScript(project, scriptRevision);
        var undo = project.ComicEditorialUndoJson is { } json
            ? JsonSerializer.Deserialize<UndoCheckpoint>(json, JsonSerializerOptions.Web) : null;
        if (undo is not { SchemaVersion: 1 } || undo.AppliedRevision != current.Revision)
            throw new ComicEditorialConflictException("There is no editorial action to undo on this saved revision.");
        var previous = JsonSerializer.Deserialize<ComicScriptDraft>(undo.PreviousScript, JsonSerializerOptions.Web);
        if (previous is null || previous.Revision != current.Revision - 1 ||
            ComicScriptValidator.FindError(previous, project.Characters.Select(character => character.Id)) is not null)
            throw new InvalidDataException("The saved editorial undo cannot be restored.");

        var restored = previous with { Revision = checked(current.Revision + 1) };
        project.ComicScriptJson = ComicScriptStorage.Serialize(restored);
        project.ComicEditorialUndoJson = null;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return restored;
    }

    public static ComicContinuityWorkspace CheckContinuity(ProjectDocument project, int scriptRevision, Guid sceneId)
    {
        var script = ReadScript(project, scriptRevision);
        if (!script.Scenes.Any(scene => scene.Id == sceneId))
            throw new ArgumentException("Select a scene from the saved script.");
        var workspace = ComicContinuityService.Read(project)!;
        return workspace with
        {
            Panels = workspace.Panels.Where(panel => panel.SceneId == sceneId).ToArray(),
            States = workspace.States.Where(state => state.SceneId == sceneId).ToArray(),
            Warnings = workspace.Warnings.Where(warning => warning.Key.SceneId == sceneId).ToArray()
        };
    }

    internal static (ComicScriptDraft Draft, ComicEditorialDiff[] Changes) Validate(
        ProjectDocument project, ComicEditorialProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var (draft, scene, targets) = Resolve(project, proposal.Scope);
        if (proposal.Suggestion is not { Rationale: { Length: <= 480 } rationale, Edits: { Count: > 0 } edits } ||
            string.IsNullOrWhiteSpace(rationale) || edits.Count > targets.Length)
            throw new ArgumentException("A short rationale and at least one scoped change are required.");

        var changes = new Dictionary<(Guid?, int?), string>();
        var allowed = targets.ToDictionary(target => (target.PanelId, target.LineOrder));
        foreach (var edit in edits)
        {
            if (edit is null || edit.Text is not { Length: <= MaxReplacementLength } ||
                !allowed.TryGetValue((edit.PanelId, edit.LineOrder), out var target))
                throw new ArgumentException("The proposal changes text outside the selected scope or exceeds the text limit.");
            var text = edit.Text.Trim();
            if (text.Length == 0 || text == target.Before?.Trim() ||
                (target.LineOrder is not null && text.Length >= target.Before!.Trim().Length) ||
                !changes.TryAdd((edit.PanelId, edit.LineOrder), text))
                throw new ArgumentException("The proposal must make distinct, nonempty changes and shorten any edited dialogue.");
        }

        var diff = new List<ComicEditorialDiff>();
        foreach (var target in targets)
        {
            if (!changes.TryGetValue((target.PanelId, target.LineOrder), out var text))
                continue;
            diff.Add(target with { After = text });
            if (target.PanelId is not { } id)
            {
                draft.Ending = text;
                continue;
            }
            var panel = scene.Panels.Single(panel => panel.Id == id);
            switch (target.Field)
            {
                case "dialogue": panel.Dialogue![target.LineOrder!.Value - 1].Text = text; break;
                case "imagePrompt": panel.ImagePrompt = text; break;
                case "visibleAction": panel.VisibleAction = text; break;
                case "depictedInstant": panel.DepictedInstant = text; break;
                default: throw new InvalidOperationException("Unhandled editorial target.");
            }
        }

        if (ComicScriptValidator.FindError(draft, project.Characters.Select(character => character.Id)) is { } error)
            throw new ArgumentException(error);
        _ = ComicScriptStorage.Serialize(draft);
        return (draft, [.. diff]);
    }

    private static (ComicScriptDraft Script, ComicScriptScene Scene, ComicEditorialDiff[] Targets) Resolve(
        ProjectDocument project, ComicEditorialScope scope)
    {
        if (scope is null || scope.SchemaVersion != ComicEditorialScope.CurrentSchemaVersion ||
            scope.ProjectId == Guid.Empty || scope.ProjectId.ToString("D") != project.Id)
            throw new ArgumentException("The editorial scope does not match this project or schema.");
        var script = ReadScript(project, scope.ScriptRevision);
        var scene = script.Scenes.SingleOrDefault(scene => scene.Id == scope.SceneId)
            ?? throw new ArgumentException("Select a scene from the saved script.");
        var panel = scene.Panels.SingleOrDefault(panel => panel.Id == scope.PanelId);
        var targets = scope.Action switch
        {
            ComicEditorialAction.MakeSceneVisual when scope.PanelId is null => scene.Panels.Select(VisualTarget).ToArray(),
            ComicEditorialAction.ShortenDialogue when panel?.Dialogue is { Count: > 0 } dialogue =>
                dialogue.Where(line => line.Text.Trim().Length > 1).Take(MaxLineEdits)
                    .Select(line => new ComicEditorialDiff(panel.Id, panel.Order, line.Order, line.SpeakerId,
                        "dialogue", line.Text, "")).ToArray(),
            ComicEditorialAction.StrengthenEnding when panel is not null && scene == script.Scenes[^1] && panel == scene.Panels[^1] =>
                [new(null, null, null, null, "ending", script.Ending, ""), VisualTarget(panel)],
            _ => throw new ArgumentException("This action is unavailable for the selected scene or panel.")
        };
        if (targets.Length == 0)
            throw new ArgumentException("There is no eligible text in the selected scope.");
        return (script, scene, targets);

        static ComicEditorialDiff VisualTarget(ComicScriptPanel panel)
        {
            var (field, text) = ComicStoryboardService.GetVisualSource(panel);
            return new(panel.Id, panel.Order, null, null, field, text, "");
        }
    }

    private async Task<ComicEditorialPreview> DescribeAsync(ProjectDocument project, ComicEditorialProposal proposal,
        ComicEditorialDiff[] changes, CancellationToken token)
    {
        var scriptRevision = proposal.Scope.ScriptRevision;
        var storyboard = ComicStoryboardService.Read(project)?.Draft;
        var approval = storyboard?.Approval;
        var approvalImpact = approval is null ? "none" :
            approval.ScriptRevision != scriptRevision || storyboard!.ScriptRevision != scriptRevision ||
                approval.StoryboardRevision != storyboard.Revision ? "alreadyStale" :
            storyboard.SubmittedApprovalId == approval.ApprovalId ? "consumed" : "willInvalidate";
        var visualIds = changes.Where(change => change.Field is not ("dialogue" or "ending"))
            .Select(change => (proposal.Scope.SceneId, change.PanelId!.Value)).ToHashSet();
        if (visualIds.Count > 0 && BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow))
            throw new ComicEditorialConflictException("A board is being submitted. Review the artwork impact again when submission finishes.");
        GenerationDocument[] boards = visualIds.Count == 0 ? [] : await db.Generations.AsNoTracking()
            .WithPartitionKey(project.OwnerId).Where(board => board.OwnerId == project.OwnerId && board.ProjectId == project.Id)
            .OrderByDescending(board => board.CreatedAt).Take(BoardLimit + 1).ToArrayAsync(token);
        var artwork = boards.Take(BoardLimit)
            .Select(board => DescribeBoard(board, scriptRevision, visualIds))
            .OfType<ComicEditorialArtwork>().OrderBy(board => board.BoardId).ToArray();
        var limited = boards.Length > BoardLimit;
        var rationale = proposal.Suggestion.Rationale.Trim();
        // A comparison token, not authorization: apply revalidates the submitted edit and the current data.
        var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { project.Id, project.OwnerId, project.ETag, proposal.Scope, rationale, changes, approvalImpact, artwork, limited })));
        return new(version, rationale, changes, approvalImpact, artwork, limited);
    }

    internal static ComicEditorialArtwork? DescribeBoard(GenerationDocument board, int scriptRevision,
        HashSet<(Guid SceneId, Guid PanelId)> changedPanels)
    {
        var available = board.Panels.Where(panel => !string.IsNullOrWhiteSpace(panel.ImageBlobName))
            .ToArray();
        if (available.Length == 0 || !Guid.TryParse(board.Id, out var boardId))
            return null;

        var snapshot = board.InputSnapshot;
        if (snapshot?.StoryboardApproval is not { } approval || approval.ScriptRevision != scriptRevision ||
            snapshot.RunId != board.Id || !BoardInputVersions.HasSupportedPrompt(snapshot) ||
            !snapshot.Panels.Select(panel => panel.Number).SequenceEqual(Enumerable.Range(1, board.Panels.Count)) ||
            !board.Panels.Select(panel => panel.Number).Order().SequenceEqual(Enumerable.Range(1, board.Panels.Count)))
            return new(boardId, board.Title, [], Unknown: true);
        try
        {
            _ = BoardInputVersions.ResolveLayout(snapshot, board.Panels.Count);
        }
        catch (InvalidDataException)
        {
            return new(boardId, board.Title, [], Unknown: true);
        }
        var affected = available.OrderBy(panel => panel.Number)
            .Where(panel => approval.Placements[panel.Number - 1] is { } source &&
                changedPanels.Contains((source.SceneId, source.PanelId)))
            .Select(panel => new ComicEditorialArtworkPanel(panel.Number, panel.SelectedVersionId)).ToArray();
        return affected.Length > 0 ? new(boardId, board.Title, affected, Unknown: false) : null;
    }

    private static ComicScriptDraft ReadScript(ProjectDocument project, int revision)
    {
        if (project.Type != ProjectType.Comic || project.DeletionRequestedAt is not null ||
            ComicScriptStorage.Read(project) is not { SchemaVersion: ComicScriptDraft.CurrentSchemaVersion } script ||
            revision is <= 0 or int.MaxValue || script.Revision != revision)
            throw Stale();
        return script;
    }

    private static ComicEditorialConflictException Stale() =>
        new("The saved script changed or does not support this action. Reload the current script.");

    private sealed record UndoCheckpoint(int SchemaVersion, int AppliedRevision, string PreviousScript);
}

public sealed class ComicEditorialConflictException(string message) : Exception(message);
