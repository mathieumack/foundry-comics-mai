namespace MaiImageGenerator.Api.Contracts;

public sealed record ComicScriptReviewRequest(int SchemaVersion, int ScriptRevision, string? IntentionalExceptions);

public sealed record ComicScriptReviewDecisionRequest(
    int SchemaVersion, int ScriptRevision, int ReviewRevision, string Disposition);
