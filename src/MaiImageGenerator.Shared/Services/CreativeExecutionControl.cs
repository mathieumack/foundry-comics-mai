using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Services;

/// <summary>Deterministic control policy; callers must checkpoint mutations before side effects.</summary>
public static class CreativeExecutionControl
{
    public static CreativeExecution GetOrCreate(GenerationDocument document, string id, string operation,
        DateTimeOffset now)
    {
        var contextVersion = document.InputSnapshot is { } snapshot ? BoardContextBuilder.GetVersion(snapshot) : "legacy-live/1";
        var existing = document.Executions.SingleOrDefault(item => item.Id == id);
        if (existing is not null)
        {
            if (existing.Version != 1 || (contextVersion is BoardContextBuilder.VisualBibleVersion or BoardContextBuilder.ContinuityVersion
                    ? existing.ContextVersion != contextVersion
                    : existing.ContextVersion is not (BoardContextBuilder.Version or "legacy-live/1")) ||
                existing.Operation != operation || existing.MaxAttempts is < 1 or > 5 ||
                existing.MaxInvocations < 0 || existing.MaxInvocations > InvocationLimit(operation) ||
                existing.ReservedInvocations < 0 || existing.ReservedInvocations > existing.MaxInvocations ||
                existing.StartedAttempts < 0 || existing.StartedAttempts > existing.MaxAttempts ||
                !Enum.IsDefined(existing.State))
                throw new InvalidDataException("The creative execution policy is unsupported or invalid.");
            return existing;
        }
        var execution = new CreativeExecution
        {
            Id = id, Operation = operation, ContextVersion = contextVersion, MaxInvocations = InvocationLimit(operation),
            CreatedAt = now, UpdatedAt = now
        };
        document.Executions.Add(execution);
        return execution;
    }

    public static void Start(CreativeExecution execution, DateTimeOffset now)
    {
        if (execution.State is not (CreativeExecutionState.Ready or CreativeExecutionState.Running or CreativeExecutionState.Suspended))
            throw new CreativeExecutionLimitException("execution-closed");
        if (execution.StartedAttempts >= execution.MaxAttempts)
        {
            execution.State = CreativeExecutionState.NeedsIntervention;
            execution.StopReason = "attempt-limit";
            execution.UpdatedAt = now;
            throw new CreativeExecutionLimitException("attempt-limit");
        }
        execution.StartedAttempts++;
        execution.State = CreativeExecutionState.Running;
        execution.StopReason = null;
        execution.UpdatedAt = now;
    }

    public static void ReserveInvocation(CreativeExecution execution, DateTimeOffset now)
    {
        if (execution.State != CreativeExecutionState.Running)
            throw new InvalidOperationException("Only a running creative execution can invoke a model.");
        if (execution.ReservedInvocations >= execution.MaxInvocations)
        {
            execution.StopReason = "invocation-limit";
            throw new CreativeExecutionLimitException("invocation-limit");
        }
        execution.ReservedInvocations++;
        execution.UpdatedAt = now;
    }

    public static void Finish(CreativeExecution execution, CreativeExecutionState state, DateTimeOffset now,
        string? reason = null)
    {
        if (execution.State != CreativeExecutionState.Running ||
            state is not (CreativeExecutionState.Suspended or CreativeExecutionState.AwaitingReview or
                CreativeExecutionState.Completed or CreativeExecutionState.NeedsIntervention))
            throw new InvalidOperationException("The creative execution transition is invalid.");
        execution.State = state;
        execution.StopReason = reason;
        execution.UpdatedAt = now;
    }

    public static void Accept(GenerationDocument document, string versionId, DateTimeOffset now)
    {
        var execution = document.Executions.SingleOrDefault(item => item.Id == versionId);
        // Historical artifacts have no fabricated approval history.
        if (execution is null) return;
        if (execution.State == CreativeExecutionState.Accepted) return;
        if (execution.State != CreativeExecutionState.AwaitingReview)
            throw new InvalidOperationException("Only a reviewed candidate can be accepted.");
        execution.State = CreativeExecutionState.Accepted;
        execution.UpdatedAt = now;
    }

    public static void RequireIntervention(CreativeExecution execution, DateTimeOffset now, string reason)
    {
        // An enclosing run can stop before start or after cancellation suspended this execution.
        // Never invent an attempt/call or revoke an already reviewed/accepted artifact.
        if (execution.State is not (CreativeExecutionState.Ready or CreativeExecutionState.Running or CreativeExecutionState.Suspended))
            throw new InvalidOperationException("Only an unfinished creative execution can be stopped.");
        execution.State = CreativeExecutionState.NeedsIntervention;
        execution.StopReason = reason;
        execution.UpdatedAt = now;
    }

    private static int InvocationLimit(string operation) => operation switch
    {
        "board" => 64,
        "panel" => 8,
        "compose" => 0,
        _ => throw new InvalidDataException("The creative execution operation is unsupported.")
    };
}

public sealed class CreativeExecutionLimitException(string reason)
    : Exception("The creative execution limit was reached; human intervention is required.")
{
    public string Reason { get; } = reason;
}
