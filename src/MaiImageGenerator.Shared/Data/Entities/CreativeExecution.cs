namespace MaiImageGenerator.Shared.Data.Entities;

public sealed class CreativeExecution
{
    public string Id { get; set; } = string.Empty;
    public int Version { get; set; } = 1;
    public string Operation { get; set; } = string.Empty;
    public string ContextVersion { get; set; } = "board-context/1";
    public CreativeExecutionState State { get; set; } = CreativeExecutionState.Ready;
    public int MaxInvocations { get; set; }
    public int MaxAttempts { get; set; } = 5;
    public int ReservedInvocations { get; set; }
    public int StartedAttempts { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? StopReason { get; set; }
}

public enum CreativeExecutionState
{
    Ready,
    Running,
    Suspended,
    AwaitingReview,
    Accepted,
    Completed,
    NeedsIntervention
}
