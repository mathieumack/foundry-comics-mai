using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Comics;

public sealed record ComicScriptReview(
    int SchemaVersion,
    Guid Id,
    int ScriptRevision,
    int Revision,
    string PromptVersion,
    string? IntentionalExceptions,
    IReadOnlyList<ComicScriptFinding> Findings,
    AiGenerationTrace Trace)
{
    public const int CurrentSchemaVersion = 1;
}

public sealed record ComicScriptFinding(
    Guid Id,
    Guid SceneId,
    Guid? PanelId,
    string Category,
    string Severity,
    string Rationale,
    string ProposedEdit,
    string Confidence,
    ComicScriptReviewDecision? Decision = null);

public sealed record ComicScriptReviewDecision(string Disposition, DateTimeOffset DecidedAt);
