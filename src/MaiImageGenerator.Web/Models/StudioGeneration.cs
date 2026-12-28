using System.Text.Json.Serialization;

namespace MaiImageGenerator.Web.Models;

// Display contracts. The API owns consent, revision checks, dispatch and budget enforcement.
public sealed record StudioGenerationRequest(
    string Scope, Guid[] PanelIds, string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? GenerationId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Retry = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Prompt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? SourceVersionId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ChapterId = null);

public sealed record StudioGenerationCommand(
    Guid Id, int PanelNumber, long ExpectedRevision, bool Retry, string? Prompt,
    Guid? SourceVersionId, DateTimeOffset? ReservedAt = null);

public sealed record StudioGenerationProposal(
    Guid Id, Guid ProjectId, StudioChangeRisk Risk, string Scope, Guid[] PanelIds, int Images,
    string Reason, StudioChangeExpected Expected, string InputVersion, string State,
    Guid GenerationId, long? BoardRevision, IReadOnlyList<StudioGenerationCommand> Commands,
    GenerationRunBudget? Budget, DateTimeOffset CreatedAt, DateTimeOffset? ConfirmedAt = null,
    string? ChapterId = null, string[]? ChapterIds = null, VisualBibleSelection? VisualSelection = null);

public sealed record StudioVisualEntryOption(Guid Id, VisualBibleKind Kind, string Name);

public sealed record StudioVisualSelectionPanel(
    Guid PanelId, int Number, IReadOnlyList<StudioVisualEntryOption> Options, IReadOnlyList<Guid> Selected);

public sealed record StudioVisualSelectionNeed(
    int BibleRevision, int MaxEntriesPerPanel, IReadOnlyList<StudioVisualSelectionPanel> Panels);

public sealed record StudioVisualSelectionRequest(int BibleRevision, IReadOnlyList<VisualBiblePanelSelection> Panels);

public sealed record StudioGenerationStatus(
    StudioGenerationProposal Proposal, string Status, GenerationResponse? Generation, string? Detail = null,
    int Completed = 0, int Failed = 0, StudioVisualSelectionNeed? VisualSelection = null);

public sealed record StudioPanelIntent(int PanelNumber, bool Retry, string? Prompt = null, Guid? SourceVersionId = null);
