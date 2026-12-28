using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;

namespace MaiImageGenerator.Api.Services;

// Deterministic, owner-scoped selection of the visual-bible entries a whole-board proposal sends to each panel.
// A panel with at most four applicable entries uses all of them. A panel with more needs an explicit author pick,
// validated here before consent is recorded, so that a confirmed proposal can never be stranded by the 4-entry limit.
internal static class StudioVisualSelection
{
    private sealed record PanelCandidates(Guid PanelId, int Number, IReadOnlyList<VisualBibleEntry> Entries, IReadOnlyList<string> CharacterIds);

    public static VisualBibleSelection? Resolve(ProjectDocument project, ComicStoryboardDraft draft, VisualBibleSelection? saved)
    {
        var bible = VisualBibleStorage.Read(project);
        if (bible.Entries.Count == 0) return null;
        var linked = project.Characters.SelectMany(character => character.References).Select(reference => reference.Id)
            .ToHashSet(StringComparer.Ordinal);
        var picks = new List<VisualBiblePanelSelection>();
        foreach (var candidate in Candidates(project, draft, bible))
        {
            if (candidate.Entries.Count == 0) continue;
            IReadOnlyList<Guid> ids = candidate.Entries.Select(entry => entry.Id).ToArray();
            if (ids.Count > VisualBible.MaxEntriesPerPanel)
            {
                var pick = saved is not null && saved.Revision == bible.Revision
                    ? saved.Panels.SingleOrDefault(item => item.PanelId == candidate.PanelId) : null;
                if (pick is null) throw new StudioConflictException("visual_selection_required");
                if (!ValidPick(pick, ids)) throw new StudioConflictException("visual_selection_invalid");
                ids = pick.EntryIds.Order().ToArray();
            }
            var chosen = candidate.Entries.Where(entry => ids.Contains(entry.Id)).ToArray();
            if (chosen.Any(entry => entry.References.Any(reference => !linked.Contains(reference.Id))))
                throw new StudioConflictException("visual_reference_unavailable");
            var total = project.Characters.Where(character => candidate.CharacterIds.Contains(character.Id))
                .SelectMany(character => character.References).Select(reference => reference.Id)
                .Union(chosen.SelectMany(entry => entry.References).Select(reference => reference.Id), StringComparer.Ordinal)
                .Count();
            if (total > BoardContextBuilder.MaxSelectedReferences)
                throw new StudioConflictException("visual_reference_limit_exceeded");
            picks.Add(new(candidate.PanelId, ids));
        }
        return picks.Count == 0 ? null : new(bible.Revision, picks);
    }

    public static StudioVisualSelectionNeed? Describe(ProjectDocument project, ComicStoryboardDraft draft, VisualBibleSelection? saved)
    {
        var bible = VisualBibleStorage.Read(project);
        var over = Candidates(project, draft, bible).Where(item => item.Entries.Count > VisualBible.MaxEntriesPerPanel).ToArray();
        if (over.Length == 0) return null;
        var current = saved is not null && saved.Revision == bible.Revision ? saved : null;
        return new(bible.Revision, VisualBible.MaxEntriesPerPanel, over.Select(item => new StudioVisualSelectionPanel(
            item.PanelId, item.Number,
            item.Entries.Select(entry => new StudioVisualEntryOption(entry.Id, entry.Kind, Label(project, entry))).ToArray(),
            current?.Panels.SingleOrDefault(pick => pick.PanelId == item.PanelId)?.EntryIds ?? [])).ToArray());
    }

    // Every panel above the limit must be answered at once; a panel at or below the limit is never overridden.
    public static VisualBibleSelection Validate(ProjectDocument project, ComicStoryboardDraft draft, StudioVisualSelectionRequest request)
    {
        var bible = VisualBibleStorage.Read(project);
        if (request.BibleRevision != bible.Revision) throw new StudioConflictException("generation_proposal_stale");
        var over = Candidates(project, draft, bible).Where(item => item.Entries.Count > VisualBible.MaxEntriesPerPanel).ToArray();
        if (over.Length == 0) throw new StudioConflictException("visual_selection_not_required");
        if (request.Panels is null || request.Panels.Count != over.Length ||
            request.Panels.Any(pick => pick is null || over.All(item => item.PanelId != pick.PanelId)) ||
            request.Panels.Select(pick => pick.PanelId).Distinct().Count() != over.Length)
            throw new ArgumentException("Choose entries for exactly the panels that exceed the four-entry limit.");
        foreach (var pick in request.Panels)
            if (!ValidPick(pick, over.Single(item => item.PanelId == pick.PanelId).Entries.Select(entry => entry.Id).ToArray()))
                throw new ArgumentException("Select one to four distinct entries that apply to each panel.");
        var selection = new VisualBibleSelection(bible.Revision,
            request.Panels.Select(pick => new VisualBiblePanelSelection(pick.PanelId, pick.EntryIds.Order().ToArray())).ToArray());
        // The same rules as dispatch, so the author learns about a reference problem before consent.
        try { Resolve(project, draft, selection); }
        catch (StudioConflictException error) { throw new ArgumentException(error.Message); }
        return selection;
    }

    public static bool WellFormed(VisualBibleSelection? selection, Guid[] panelIds) =>
        selection is null || selection.Revision >= 1 && selection.Panels is { Count: > 0 and <= 8 } panels &&
        panels.All(pick => pick is not null && panelIds.Contains(pick.PanelId) &&
            pick.EntryIds is { Count: > 0 and <= VisualBible.MaxEntriesPerPanel } ids &&
            ids.Distinct().Count() == ids.Count && ids.All(id => id != Guid.Empty)) &&
        panels.Select(pick => pick.PanelId).Distinct().Count() == panels.Count;

    private static bool ValidPick(VisualBiblePanelSelection pick, IReadOnlyList<Guid> applicable) =>
        pick.EntryIds is { Count: > 0 and <= VisualBible.MaxEntriesPerPanel } ids &&
        ids.Distinct().Count() == ids.Count && ids.All(applicable.Contains);

    private static IReadOnlyList<PanelCandidates> Candidates(ProjectDocument project, ComicStoryboardDraft draft, VisualBible bible)
    {
        var script = ComicScriptStorage.Read(project) ?? throw new StudioConflictException("storyboard_required");
        var panels = script.Scenes.SelectMany(scene => scene.Panels).ToArray();
        return draft.Placements.OrderBy(placement => placement.Slot).Select((placement, index) =>
        {
            var panel = panels.Single(item => item.Id == placement.PanelId);
            var characterIds = panel.Characters.Select(character => character.CharacterId).ToArray();
            var entries = bible.Entries.Where(entry => entry.CharacterId is null ||
                characterIds.Contains(entry.CharacterId)).ToArray();
            return new PanelCandidates(panel.Id, index + 1, entries, characterIds);
        }).ToArray();
    }

    private static string Label(ProjectDocument project, VisualBibleEntry entry) =>
        !string.IsNullOrWhiteSpace(entry.Name) ? entry.Name :
        project.Characters.FirstOrDefault(character => character.Id == entry.CharacterId)?.Name ?? entry.Kind.ToString();
}
