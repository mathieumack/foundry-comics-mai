namespace MaiImageGenerator.Web.Models;

public sealed record ComicScriptReview(
    int SchemaVersion, Guid Id, int ScriptRevision, int Revision, string? IntentionalExceptions,
    IReadOnlyList<ComicScriptFinding> Findings)
{
    public const int CurrentSchemaVersion = 1;
}

public sealed record ComicScriptFinding(
    Guid Id, Guid SceneId, Guid? PanelId, string Category, string Severity, string Rationale,
    string ProposedEdit, string Confidence, ComicScriptReviewDecision? Decision);

public sealed record ComicScriptReviewDecision(string Disposition, DateTimeOffset DecidedAt);
