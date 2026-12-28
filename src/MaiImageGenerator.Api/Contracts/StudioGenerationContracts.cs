using System.Text.Json.Serialization;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StudioGenerationRequest(
    string Scope, Guid[] PanelIds, string Reason, Guid? GenerationId = null,
    bool Retry = false, string? Prompt = null, Guid? SourceVersionId = null, string? ChapterId = null);

public sealed record StudioGenerationCommand(
    Guid Id, int PanelNumber, long ExpectedRevision, bool Retry, string? Prompt,
    Guid? SourceVersionId, DateTimeOffset? ReservedAt = null);

public sealed record StudioGenerationProposal(
    Guid Id, Guid ProjectId, ChangeRisk Risk, string Scope, Guid[] PanelIds, int Images,
    string Reason, ExpectedRevisions Expected, string InputVersion, string State,
    Guid GenerationId, long? BoardRevision, IReadOnlyList<StudioGenerationCommand> Commands,
    GenerationRunBudget? Budget, DateTimeOffset CreatedAt, DateTimeOffset? ConfirmedAt = null,
    string? ChapterId = null, string[]? ChapterIds = null);

public sealed record StudioGenerationStatus(
    StudioGenerationProposal Proposal, string Status, GenerationResponse? Generation, string? Detail = null,
    int Completed = 0, int Failed = 0);
