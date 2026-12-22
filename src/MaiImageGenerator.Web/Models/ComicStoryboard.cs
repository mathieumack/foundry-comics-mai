using System.Text.Json.Serialization;

namespace MaiImageGenerator.Web.Models;

public sealed record ComicStoryboardWorkspace(
    int ScriptRevision,
    ComicReadingDirection ReadingDirection,
    BoardTemplate DefaultTemplate,
    IReadOnlyList<ComicStoryboardSourcePanel> SourcePanels,
    IReadOnlyDictionary<BoardTemplate, BoardTemplateDefinition> Layouts,
    IReadOnlyList<Guid> RetainedPanelIds,
    ComicStoryboardDraft? Draft,
    string? PacingVersion = null,
    bool CanUndoPacing = false);

public sealed record ComicStoryboardSourcePanel(
    Guid SceneId, Guid PanelId, int SceneOrder, int PanelOrder, string? Framing, IReadOnlyList<ComicScriptLine>? Dialogue,
    string? VisualDescription = null, IReadOnlyList<string>? CharacterIds = null);

public sealed record ComicStoryboardApproval(Guid ApprovalId, int ScriptRevision, int StoryboardRevision,
    BoardTemplate Template, ComicReadingDirection ReadingDirection, int Columns, int Rows,
    IReadOnlyList<ApprovedComicPanel> Placements);

public sealed record ApprovedComicPanel(Guid SceneId, Guid PanelId, int Slot, int Row, int Column, int ColumnSpan, int RowSpan);

public sealed record GuidedBoardRequest(int ScriptRevision, int StoryboardRevision, Guid ApprovalId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VisualBibleSelection? VisualBible = null);

public sealed record ComicStoryboardDraft(
    int SchemaVersion,
    int Revision,
    int ScriptRevision,
    BoardTemplate Template,
    IReadOnlyList<ComicStoryboardPlacement> Placements,
    IReadOnlyList<Guid> OmittedPanelIds,
    ComicStoryboardApproval? Approval = null,
    Guid? SubmittedApprovalId = null)
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxFramingLength = 800;
}

public sealed record ComicStoryboardPlacement(
    Guid SceneId, Guid PanelId, int Slot, string? FramingNotes = null, ComicStoryboardTextArea? TextSafeArea = null);

public sealed record ComicStoryboardTextArea(int X, int Y, int Width, int Height)
{
    public bool FitsPanel() =>
        X is >= 0 and < 100 && Y is >= 0 and < 100 &&
        Width > 0 && Width <= 100 - X && Height > 0 && Height <= 100 - Y;
}

public sealed record ComicStoryboardMapping(ComicStoryboardDraft Draft, IReadOnlyList<Guid> DiscardedPanelIds)
{
    public static ComicStoryboardMapping Propose(
        ComicStoryboardWorkspace workspace, ComicStoryboardDraft? current, BoardTemplate template)
    {
        var layout = workspace.Layouts[template];
        var existing = (current?.Placements ?? []).OrderBy(panel => panel.Slot).ToArray();
        var sources = workspace.SourcePanels.ToDictionary(panel => panel.PanelId);
        var ordered = existing.Where(panel => sources.ContainsKey(panel.PanelId))
            .Select(panel => panel with { SceneId = sources[panel.PanelId].SceneId }).ToList();
        if (current?.ScriptRevision != workspace.ScriptRevision)
        {
            var known = existing.Select(panel => panel.PanelId).Concat(current?.OmittedPanelIds ?? []).ToHashSet();
            ordered.AddRange(workspace.SourcePanels.Where(panel => !known.Contains(panel.PanelId))
                .Select(panel => new ComicStoryboardPlacement(panel.SceneId, panel.PanelId, 0)));
        }

        var mapped = ordered.Take(layout.Slots.Count)
            .Select((panel, index) => panel with { Slot = index + 1 }).ToArray();
        var assigned = mapped.Select(panel => panel.PanelId).ToHashSet();
        var discarded = existing.Select(panel => panel.PanelId).Union(ordered.Select(panel => panel.PanelId))
            .Where(id => !assigned.Contains(id)).ToArray();
        var omitted = workspace.SourcePanels.Where(panel => !assigned.Contains(panel.PanelId)).Select(panel => panel.PanelId).ToArray();
        return new(new(ComicStoryboardDraft.CurrentSchemaVersion, current?.Revision ?? 0, workspace.ScriptRevision,
            template, mapped, omitted), discarded);
    }

    public static ComicStoryboardDraft Restore(ComicStoryboardDraft draft, ComicStoryboardSourcePanel panel, int slot) =>
        draft with
        {
            Placements = [.. draft.Placements, new(panel.SceneId, panel.PanelId, slot)],
            OmittedPanelIds = draft.OmittedPanelIds.Where(id => id != panel.PanelId).ToArray()
        };
}
