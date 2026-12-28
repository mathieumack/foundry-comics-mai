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

public sealed record ComicStoryboardTextArea(int X, int Y, int Width, int Height);
