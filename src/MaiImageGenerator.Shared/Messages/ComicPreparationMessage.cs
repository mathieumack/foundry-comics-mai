using System.Text.Json.Serialization;

namespace MaiImageGenerator.Shared.Messages;

public sealed record ComicPreparationMessage(
    [property: JsonRequired] int SchemaVersion,
    [property: JsonRequired] Guid ProjectId,
    [property: JsonRequired] Guid StageId,
    [property: JsonRequired] string OwnerId,
    [property: JsonRequired] int DispatchAttempt,
    string? TraceParent)
{
    public const int CurrentSchemaVersion = 1;
    public const string QueueName = "comic-preparation-jobs";
}
