using System.Text.Json.Serialization;

namespace MaiImageGenerator.Web.Models;

[JsonConverter(typeof(JsonStringEnumConverter<ComicPreparationState>))]
internal enum ComicPreparationState
{
    Dispatching, DispatchUnconfirmed, Queued, Running, Completed, Failed, Unknown, Expired, Stale
}

internal sealed record ComicPreparationStatus(int SchemaVersion, ComicPreparationStageStatus? Creator);

internal sealed record ComicPreparationStageStatus(
    Guid Id, int ScriptRevision, [property: JsonRequired] ComicPreparationState State,
    DateTimeOffset Deadline, DateTimeOffset? RetryDispatchAt, ComicScriptDraft? Proposal)
{
    public bool IsPending => State is ComicPreparationState.Dispatching or ComicPreparationState.DispatchUnconfirmed
        or ComicPreparationState.Queued or ComicPreparationState.Running;
}
