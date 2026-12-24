using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MaiImageGenerator.Jobs.BookPlanGeneration.Services;

public sealed class ComicPreparationWorker(
    IComicPreparationStore store, ComicScriptCreator creator, ComicScriptReviewer reviewer,
    TimeProvider clock, ILogger<ComicPreparationWorker> logger)
{
    public async Task ProcessAsync(ComicPreparationMessage request, CancellationToken token)
    {
        if (request.SchemaVersion != ComicPreparationMessage.CurrentSchemaVersion || request.ProjectId == Guid.Empty ||
            request.StageId == Guid.Empty || string.IsNullOrWhiteSpace(request.OwnerId) ||
            request.DispatchAttempt is < 1 or > ComicPreparationCheckpoint.DispatchLimit)
            throw new InvalidDataException("Unsupported comic preparation delivery.");

        var (project, _, stage) = await ReadAsync(request, token);
        if (project is null || stage is null)
            return;

        var lease = Guid.NewGuid();
        var traces = new List<AiGenerationTrace>();
        var remaining = stage.Deadline - clock.GetUtcNow();
        if (!ComicPreparationCheckpoint.IsCurrent(project, stage) || remaining <= TimeSpan.Zero)
        {
            await FinishAsync(request, lease: null, [], null, null, null, null, token);
            return;
        }
        if (!CanStart(stage))
            return;

        using var timeout = new CancellationTokenSource(remaining, clock);
        using var processing = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        ComicScriptDraft? proposal = null;
        ComicScriptReview? review = null;
        IReadOnlyList<ComicKickoffCastMember>? cast = null;
        string? failure = null;
        try
        {
            if (stage.Kind == ComicPreparationKind.Kickoff && stage.KickoffInput is { } kickoff)
            {
                var result = await creator.CreateKickoffAsync(project, kickoff, stage.Id, processing.Token, ReserveAsync);
                proposal = result.Script;
                cast = result.Cast;
            }
            else if (stage.Kind == ComicPreparationKind.Creator && stage.CreatorInput is { } input)
                proposal = (await creator.CreateAsync(project, input.Request, processing.Token, ReserveAsync)).Single();
            else if (stage.Kind == ComicPreparationKind.Review && ComicScriptStorage.Read(project) is { } script)
                review = await reviewer.ReviewAsync(script, stage.IntentionalExceptions, processing.Token, ReserveAsync);
            else
                throw new InvalidDataException("The preparation stage has no supported input.");
            processing.Token.ThrowIfCancellationRequested();
        }
        catch (ReservationUnavailableException)
        {
            failure = "reservation-unavailable";
        }
        catch (OperationCanceledException) when (processing.IsCancellationRequested)
        {
            failure = timeout.IsCancellationRequested ? "deadline" : "worker-cancelled";
        }
        catch (FoundryGenerationException error)
        {
            failure = error.FailureKind switch
            {
                FoundryGenerationFailureKind.ContentSafetyRejected => "content-safety-rejected",
                FoundryGenerationFailureKind.InvalidOutput => "invalid-output",
                _ => error.InnerException is OperationCanceledException ? "provider-timeout" : "provider-failed"
            };
            logger.LogWarning("Comic preparation {StageId} stopped: {Reason} ({UpstreamStatusCode}).",
                request.StageId, failure, error.UpstreamStatusCode);
        }

        using var completionTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15), clock);
        await FinishAsync(request, traces.Count == 0 ? null : lease, traces,
            failure is null ? proposal : null, failure is null ? review : null, failure is null ? cast : null,
            failure, completionTimeout.Token);
        // A delivery interrupted before its first reservation remains safe to retry.
        if (traces.Count == 0)
            token.ThrowIfCancellationRequested();

        async Task ReserveAsync(AiGenerationTrace trace, CancellationToken callToken)
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var (snapshot, checkpoint, current) = await ReadAsync(request, callToken);
                var now = clock.GetUtcNow();
                if (snapshot is null || checkpoint is null || current is null || now >= current.Deadline ||
                    !ComicPreparationCheckpoint.IsCurrent(snapshot, current) ||
                    (traces.Count == 0 ? !CanStart(current) : current.LeaseId != lease || current.State != ComicPreparationState.Running) ||
                    current.Calls.Length != traces.Count || traces.Count >= current.CallLimit)
                    throw new ReservationUnavailableException();

                trace.RunId = stage.Id.ToString("D");
                trace.StageId = stage.Kind.ToString();
                trace.AttemptId = lease.ToString("D");
                trace.InputVersion = stage.ScriptRevision;
                var reservation = AiTraceCapture.Clone(trace);
                reservation.StartedAt = now;
                reservation.Status = "reserved";
                var reserved = current with
                {
                    State = ComicPreparationState.Running, Reason = null, LeaseId = lease,
                    Calls = [.. traces, reservation]
                };
                if (!await store.TrySaveAsync(snapshot, checkpoint.With(reserved), callToken))
                    continue;

                traces.Add(trace);
                if (clock.GetUtcNow() >= current.Deadline)
                    throw new ReservationUnavailableException();
                return;
            }
            throw new DbUpdateConcurrencyException("Could not reserve a comic preparation call.");
        }
    }

    private async Task FinishAsync(
        ComicPreparationMessage request, Guid? lease, IReadOnlyList<AiGenerationTrace> traces,
        ComicScriptDraft? proposal, ComicScriptReview? review, IReadOnlyList<ComicKickoffCastMember>? cast,
        string? failure, CancellationToken token)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var (project, checkpoint, stage) = await ReadAsync(request, token);
            if (project is null || checkpoint is null || stage is null)
                return;
            var now = clock.GetUtcNow();
            var current = ComicPreparationCheckpoint.IsCurrent(project, stage);
            ComicPreparationStage final;
            if (lease is null)
            {
                if (CanStart(stage) && (!current || now >= stage.Deadline))
                    final = stage with { State = current ? ComicPreparationState.Expired : ComicPreparationState.Stale,
                        Reason = current ? "deadline" : "inputs-changed" };
                else if (stage.State == ComicPreparationState.Running && now >= stage.Deadline)
                    final = stage with { State = ComicPreparationState.Unknown, Reason = "lease-expired", LeaseId = null };
                else
                    return;
            }
            else
            {
                if (stage.LeaseId != lease || stage.State != ComicPreparationState.Running || stage.Calls.Length != traces.Count)
                    return;
                var reason = !current ? "inputs-changed" : now >= stage.Deadline ? "deadline" : failure;
                var state = !current ? ComicPreparationState.Stale :
                    reason is null ? ComicPreparationState.Completed :
                    traces.Any(trace => trace.ProviderOutcome == "unknown") ? ComicPreparationState.Unknown :
                    reason == "deadline" ? ComicPreparationState.Expired : ComicPreparationState.Failed;
                final = stage with
                {
                    State = state, Reason = reason, LeaseId = null, Calls = [.. traces],
                    Proposal = state == ComicPreparationState.Completed ? proposal : null,
                    Review = state == ComicPreparationState.Completed ? review : null,
                    Cast = state == ComicPreparationState.Completed ? cast : null
                };
            }
            if (await store.TrySaveAsync(project, checkpoint.With(final), token))
            {
                logger.LogInformation("Comic preparation {StageId} checkpointed {State}: {Reason}; reserved calls {Calls}.",
                    stage.Id, final.State, final.Reason, final.Calls.Length);
                return;
            }
        }
        throw new DbUpdateConcurrencyException("Could not checkpoint the comic preparation result.");
    }

    private async Task<(ProjectDocument?, ComicPreparationCheckpoint?, ComicPreparationStage?)> ReadAsync(
        ComicPreparationMessage request, CancellationToken token)
    {
        var project = await store.FindAsync(request.OwnerId, request.ProjectId, token);
        if (project is null)
            return (null, null, null);
        var checkpoint = ComicPreparationCheckpoint.Read(project);
        var stage = checkpoint.Find(request.StageId);
        return (project, checkpoint, stage is not null && stage.DispatchAttempts >= request.DispatchAttempt ? stage : null);
    }

    private static bool CanStart(ComicPreparationStage stage) =>
        (stage.State is ComicPreparationState.Dispatching or ComicPreparationState.DispatchUnconfirmed or ComicPreparationState.Queued) &&
        stage.LeaseId is null && stage.Calls.Length == 0;

    private sealed class ReservationUnavailableException : Exception;
}
