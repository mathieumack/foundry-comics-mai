using System.Text.Json.Serialization;

namespace MaiImageGenerator.Web.Models;

[JsonConverter(typeof(JsonStringEnumConverter<ComicPreparationState>))]
internal enum ComicPreparationState
{
    Dispatching, DispatchUnconfirmed, Queued, Running, Completed, Failed, Unknown, Expired, Stale
}

internal sealed record ComicPreparationStatus(
    int SchemaVersion, ComicPreparationStageStatus? Creator, ComicPreparationStageStatus? Kickoff = null);

internal sealed record ComicKickoffRequest(int SchemaVersion, string Idea, BoardTemplate Template);

internal sealed record ComicKickoffApplied(
    int ScriptRevision, int StoryboardRevision, IReadOnlyList<ComicKickoffCharacter> Characters);

internal sealed record ComicKickoffCharacter(string CharacterId, string Name);

internal sealed record ComicPreparationStageStatus(
    Guid Id, int ScriptRevision, [property: JsonRequired] ComicPreparationState State,
    DateTimeOffset Deadline, DateTimeOffset? RetryDispatchAt, ComicScriptDraft? Proposal,
    string? Reason = null, DateTimeOffset? AppliedAt = null, BoardTemplate? Template = null)
{
    public bool IsPending => State is ComicPreparationState.Dispatching or ComicPreparationState.DispatchUnconfirmed
        or ComicPreparationState.Queued or ComicPreparationState.Running;
}
