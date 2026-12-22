using System.Security.Cryptography;
using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;

namespace MaiImageGenerator.Api.Services;

public sealed class ComicPacingService(MaiImageGeneratorDbContext db)
{
    public static ComicPacingOptions Derive(ProjectDocument project, int scriptRevision, int storyboardRevision)
    {
        _ = ReadScript(project, scriptRevision);
        var workspace = ComicStoryboardService.Read(project)!;
        if ((workspace.Draft?.Revision ?? 0) != storyboardRevision)
            throw new ComicEditorialConflictException("Reload the saved storyboard before requesting pacing options.");
        return Derive(project, workspace);
    }

    private static ComicPacingOptions Derive(ProjectDocument project, ComicStoryboardWorkspace workspace)
    {
        var draft = workspace.Draft;
        var sourceIds = workspace.SourcePanels.Select(panel => panel.PanelId).ToArray();
        if (draft is not null)
        {
            ValidateSavedStoryboard(workspace, draft);
            if (draft.ScriptRevision == workspace.ScriptRevision)
                sourceIds = draft.Placements.OrderBy(panel => panel.Slot).Select(panel => panel.PanelId).ToArray();
        }

        ComicPacingOption Option(ComicPacingKind kind, BoardTemplate template)
        {
            var count = Math.Min(sourceIds.Length, workspace.Layouts[template].Slots.Count);
            // Sample in reading order, retaining the opening and closing beats when reducing the count.
            var ids = count == 1 ? [sourceIds[0]] : Enumerable.Range(0, count)
                .Select(index => sourceIds[index * (sourceIds.Length - 1) / (count - 1)]).ToArray();
            return new(kind, template, ids);
        }

        return new(Guid.Parse(project.Id), workspace.ScriptRevision, draft?.Revision ?? 0, workspace.ReadingDirection,
        [
            Option(ComicPacingKind.Fast, BoardTemplate.Storyline),
            Option(ComicPacingKind.Suspense, BoardTemplate.Dynamic1),
            Option(ComicPacingKind.Emotion,
                sourceIds.Length > workspace.Layouts[BoardTemplate.Dynamic2].Slots.Count ? BoardTemplate.Standard : BoardTemplate.Dynamic2)
        ], workspace.PacingVersion!);
    }

    public async Task<ComicStoryboardWorkspace> ApplyAsync(ProjectDocument project, ApplyComicPacingRequest request,
        CancellationToken token)
    {
        var (script, source) = ResolveWrite(project, request.Revision);
        var variants = Derive(project, source);
        if (request.Option is not { } expected ||
            variants.Options.SingleOrDefault(option => option.Kind == expected.Kind) is not { } option ||
            option.Template != expected.Template || expected.PanelIds is null || !option.PanelIds.SequenceEqual(expected.PanelIds))
            throw new ArgumentException("Apply exactly one of the previewed pacing options.");

        var layout = source.Layouts[option.Template];
        var panels = source.SourcePanels.ToDictionary(panel => panel.PanelId);
        var prior = (source.Draft?.Placements ?? []).ToDictionary(panel => panel.PanelId);
        var mapping = option.PanelIds.Select((id, index) => (Slot: index + 1, Id: id)).ToDictionary(x => x.Slot, x => x.Id);
        var proposed = option.PanelIds.ToHashSet();
        HashSet<int> slots = [];
        HashSet<Guid> remapped = [];
        if (request.Remaps is not { } remaps || remaps.Count > layout.Slots.Count)
            throw new ArgumentException("Provide the explicit remaps for this pacing option.");
        foreach (var remap in remaps)
        {
            if (remap is null || remap.Slot < 1 || remap.Slot > layout.Slots.Count || !slots.Add(remap.Slot) ||
                !panels.ContainsKey(remap.PanelId) || proposed.Contains(remap.PanelId) || !remapped.Add(remap.PanelId))
                throw new ArgumentException("Each remap must place a distinct unassigned script panel in a distinct supported slot.");
            mapping[remap.Slot] = remap.PanelId;
        }

        var placements = mapping.OrderBy(item => item.Key).Select(item =>
        {
            var old = prior.GetValueOrDefault(item.Value);
            return new ComicStoryboardPlacement(panels[item.Value].SceneId, item.Value, item.Key, old?.FramingNotes, old?.TextSafeArea);
        }).ToArray();
        var assigned = ComicStoryboardService.ValidatePlacements(source, layout, placements);
        var omitted = panels.Keys.Where(id => !assigned.Contains(id)).ToArray();
        ComicStoryboardService.ConfirmDiscards(omitted.Concat(prior.Keys.Where(id => !assigned.Contains(id))).ToHashSet(),
            request.ConfirmedDiscardedPanelIds);

        var savedScript = script with { Revision = checked(script.Revision + 1) };
        var savedDraft = new ComicStoryboardDraft(ComicStoryboardDraft.CurrentSchemaVersion,
            checked(variants.StoryboardRevision + 1), savedScript.Revision, option.Template, placements, omitted);
        var undo = new UndoCheckpoint(1, savedScript.Revision, savedDraft.Revision,
            source.Draft is { } previous ? previous with { Approval = null, SubmittedApprovalId = null } : null);
        return await SaveAsync(project, savedScript, savedDraft, undo, token);
    }

    public async Task<ComicStoryboardWorkspace> UndoAsync(ProjectDocument project, ComicPacingRevision revision,
        CancellationToken token)
    {
        var (script, source) = ResolveWrite(project, revision);
        var undo = ReadUndo(project);
        if (source.Draft is not { } current || undo is null || !Matches(undo, script.Revision, current))
            throw new ComicEditorialConflictException("There is no pacing change to undo on these saved revisions.");

        var restoredScript = script with { Revision = checked(script.Revision + 1) };
        ComicStoryboardDraft? restored = null;
        if (undo.PreviousStoryboard is { } previous)
        {
            ValidateSavedStoryboard(source with { ScriptRevision = script.Revision - 1 }, previous);
            restored = previous with
            {
                Revision = checked(current.Revision + 1),
                ScriptRevision = previous.ScriptRevision == script.Revision - 1 ? restoredScript.Revision : previous.ScriptRevision,
                Approval = null,
                SubmittedApprovalId = null
            };
        }
        return await SaveAsync(project, restoredScript, restored, null, token);
    }

    internal static string Version(ProjectDocument project, int scriptRevision, ComicStoryboardDraft? draft) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { project.Id, project.OwnerId, project.ETag, scriptRevision, StoryboardRevision = draft?.Revision,
                Approval = draft?.Approval?.ApprovalId, Submitted = draft?.SubmittedApprovalId })));

    internal static bool CanUndo(ProjectDocument project, int scriptRevision, ComicStoryboardDraft? draft) =>
        Matches(ReadUndo(project), scriptRevision, draft);

    private static UndoCheckpoint? ReadUndo(ProjectDocument project) => project.ComicPacingUndoJson is { } json
        ? JsonSerializer.Deserialize<UndoCheckpoint>(json, JsonSerializerOptions.Web) : null;

    private static bool Matches(UndoCheckpoint? checkpoint, int scriptRevision, ComicStoryboardDraft? draft) =>
        checkpoint is { SchemaVersion: 1 } && draft is not null && checkpoint.ScriptRevision == scriptRevision &&
        draft.ScriptRevision == scriptRevision && checkpoint.StoryboardRevision == draft.Revision;

    private static ComicScriptDraft ReadScript(ProjectDocument project, int revision)
    {
        var script = ProjectService.ReadComicScript(project);
        if (script is null || revision < 1 || script.Revision != revision)
            throw new ComicEditorialConflictException("Reload the saved script before requesting pacing options.");
        if (ComicScriptValidator.FindError(script, project.Characters.Select(character => character.Id)) is not null)
            throw new InvalidDataException("The saved script is not valid for pacing.");
        return script;
    }

    private static (ComicScriptDraft Script, ComicStoryboardWorkspace Workspace) ResolveWrite(
        ProjectDocument project, ComicPacingRevision revision)
    {
        ArgumentNullException.ThrowIfNull(revision);
        var script = ReadScript(project, revision.ScriptRevision);
        var source = ComicStoryboardService.Read(project)!;
        if (project.Type != ProjectType.Comic || project.DeletionRequestedAt is not null ||
            BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow) ||
            (source.Draft?.Revision ?? 0) != revision.StoryboardRevision ||
            !string.Equals(source.PacingVersion, revision.PreviewVersion, StringComparison.Ordinal))
            throw new ComicEditorialConflictException("Reload the saved script and storyboard before changing pacing.");
        if (revision.ScriptRevision == int.MaxValue || revision.StoryboardRevision == int.MaxValue)
            throw new InvalidDataException("The saved pacing revisions cannot be advanced.");
        return (script, source);
    }

    private static void ValidateSavedStoryboard(ComicStoryboardWorkspace workspace, ComicStoryboardDraft draft)
    {
        if (draft.SchemaVersion != ComicStoryboardDraft.CurrentSchemaVersion || !Enum.IsDefined(draft.Template) ||
            draft.OmittedPanelIds is null || draft.Revision < 1 || draft.ScriptRevision < 1 ||
            draft.ScriptRevision > workspace.ScriptRevision)
            throw new InvalidDataException("The saved storyboard has an unsupported revision or template.");

        // A stale storyboard may still refer to panels or Standard slots from an earlier script.
        var current = draft.ScriptRevision == workspace.ScriptRevision;
        var slots = current ? workspace.Layouts[draft.Template].Slots.Count :
            ComicStoryboardLayouts.Resolve(draft.Template, 8, workspace.ReadingDirection).Slots.Count;
        if (draft.Placements is not { Count: > 0 } placements || placements.Count > slots ||
            placements.Any(panel => panel is null || panel.PanelId == Guid.Empty || panel.SceneId == Guid.Empty ||
                panel.Slot < 1 || panel.Slot > slots || panel.FramingNotes?.Length > ComicStoryboardDraft.MaxFramingLength ||
                panel.TextSafeArea?.FitsPanel() == false) ||
            placements.Select(panel => panel.Slot).Distinct().Count() != placements.Count ||
            placements.Select(panel => panel.PanelId).Distinct().Count() != placements.Count)
            throw new InvalidDataException("The saved storyboard has invalid panel placements.");
        if (current)
        {
            var sources = workspace.SourcePanels.ToDictionary(panel => panel.PanelId, panel => panel.SceneId);
            if (placements.Any(panel => !sources.TryGetValue(panel.PanelId, out var scene) || scene != panel.SceneId))
                throw new InvalidDataException("The saved storyboard has invalid panel placements.");
        }
    }

    private async Task<ComicStoryboardWorkspace> SaveAsync(ProjectDocument project, ComicScriptDraft script,
        ComicStoryboardDraft? draft, UndoCheckpoint? undo, CancellationToken token)
    {
        var scriptJson = ComicScriptStorage.Serialize(script);
        var draftJson = draft is null ? null : JsonSerializer.Serialize(draft, JsonSerializerOptions.Web);
        var undoJson = undo is null ? null : JsonSerializer.Serialize(undo, JsonSerializerOptions.Web);
        // One ETag-conditional Cosmos document write commits both revisions and the undo checkpoint.
        project.ComicScriptJson = scriptJson;
        project.ComicStoryboardJson = draftJson;
        project.ComicPacingUndoJson = undoJson;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return ComicStoryboardService.Read(project)!;
    }

    private sealed record UndoCheckpoint(int SchemaVersion, int ScriptRevision, int StoryboardRevision,
        ComicStoryboardDraft? PreviousStoryboard);
}
