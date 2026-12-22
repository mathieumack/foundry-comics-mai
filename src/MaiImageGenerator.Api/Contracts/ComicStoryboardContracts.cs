using System.Text.Json.Serialization;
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

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApproveComicStoryboardRequest(int ScriptRevision, int StoryboardRevision, Guid? PreviousApprovalId);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateGuidedBoardRequest(int ScriptRevision, int StoryboardRevision, Guid ApprovalId,
    VisualBibleSelection? VisualBible = null);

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
