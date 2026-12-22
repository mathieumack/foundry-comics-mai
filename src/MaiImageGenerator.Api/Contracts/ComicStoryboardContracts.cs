using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Contracts;

public sealed record ComicStoryboardSaveRequest(
    int SchemaVersion,
    int Revision,
    int ScriptRevision,
    BoardTemplate Template,
    IReadOnlyList<ComicStoryboardPlacement> Placements,
    IReadOnlyList<Guid> ConfirmedDiscardedPanelIds);

public sealed record ComicStoryboardWorkspace(
    int ScriptRevision,
    ComicReadingDirection ReadingDirection,
    BoardTemplate DefaultTemplate,
    IReadOnlyList<ComicStoryboardSourcePanel> SourcePanels,
    IReadOnlyDictionary<BoardTemplate, BoardTemplateDefinition> Layouts,
    IReadOnlyList<Guid> RetainedPanelIds,
    ComicStoryboardDraft? Draft);

public sealed record ComicStoryboardSourcePanel(
    Guid SceneId, Guid PanelId, int SceneOrder, int PanelOrder, string? Framing, IReadOnlyList<ComicScriptLine>? Dialogue);
