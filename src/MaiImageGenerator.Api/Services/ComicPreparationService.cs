using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed record ComicPreparationStatus(
    int SchemaVersion, ComicPreparationStageStatus? Creator, ComicPreparationStageStatus? Review);

public interface IComicPreparationQueue
{
    Task EnqueueAsync(ComicPreparationMessage request, CancellationToken token);
}

public sealed class ComicPreparationQueue(ServiceBusSender sender) : IComicPreparationQueue
{
    public Task EnqueueAsync(ComicPreparationMessage request, CancellationToken token) =>
        sender.SendMessageAsync(new ServiceBusMessage(BinaryData.FromObjectAsJson(request))
        {
            MessageId = $"{request.StageId:N}:{request.DispatchAttempt}",
            ContentType = "application/json"
        }, token);
}

public sealed class ComicPreparationService(
    IComicPreparationStore store, IComicPreparationQueue queue, TimeProvider clock, ILogger<ComicPreparationService> logger)
{
    public async Task<ComicPreparationStatus?> ReadAsync(string ownerId, Guid projectId, CancellationToken token)
    {
        if (await store.FindAsync(ownerId, projectId, token) is not { DeletionRequestedAt: null } project)
            return null;
        var checkpoint = ComicPreparationCheckpoint.Read(project);
        var now = clock.GetUtcNow();
        return new(ComicPreparationCheckpoint.CurrentSchemaVersion,
            checkpoint.Creator is { } creator ? ComicPreparationStageStatus.From(project, creator, now) : null,
            checkpoint.Review is { } review ? ComicPreparationStageStatus.From(project, review, now) : null);
    }

    public Task<ComicPreparationStageStatus?> StartCreatorAsync(
        string ownerId, Guid projectId, ComicScriptProposalRequest request, CancellationToken token) =>
        StartAsync(ownerId, projectId, ComicPreparationKind.Creator, request.Revision, project =>
        {
            if (request.AlternativeTo is not null || request.CharacterIds is not { Count: <= 32 })
                throw new ArgumentException("Preparation accepts one proposal and up to 32 selected characters.");
            ComicScriptCreator.ValidateRequest(project, request);
            var input = new ComicPreparationCreatorInput(
                request with { CharacterIds = request.CharacterIds.Order(StringComparer.Ordinal).ToArray() },
                project.Context, ComicPreparationCheckpoint.SnapshotCharacters(project.Characters, request.CharacterIds));
            if (Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(input, JsonSerializerOptions.Web)) > 32 * 1024)
                throw new ArgumentException("The preparation brief and selected project context are too long.");
            return (input, null);
        }, token);

    public Task<ComicPreparationStageStatus?> StartReviewAsync(
        string ownerId, Guid projectId, int schemaVersion, int scriptRevision, string? intentionalExceptions,
        CancellationToken token) =>
        StartAsync(ownerId, projectId, ComicPreparationKind.Review, scriptRevision, project =>
        {
            if (schemaVersion != ComicScriptReview.CurrentSchemaVersion || scriptRevision <= 0 ||
                intentionalExceptions?.Length > 800)
                throw new ArgumentException("Provide a supported review schema, a saved revision, and up to 800 characters of notes.");
            var script = ComicScriptStorage.Read(project)
                ?? throw new ComicPreparationConflictException("Save a script before requesting a review.");
            if (ComicScriptValidator.FindError(script, project.Characters.Select(character => character.Id)) is { } error)
                throw new ArgumentException(error);
            return (null, string.IsNullOrWhiteSpace(intentionalExceptions) ? null : intentionalExceptions.Trim());
        }, token);

    private async Task<ComicPreparationStageStatus?> StartAsync(
        string ownerId, Guid projectId, ComicPreparationKind kind, int revision,
        Func<ProjectDocument, (ComicPreparationCreatorInput? Input, string? Notes)> validate, CancellationToken token)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (await store.FindAsync(ownerId, projectId, token) is not { DeletionRequestedAt: null } project)
                return null;
            if (revision is < 0 or int.MaxValue)
                throw new ArgumentException("Provide a valid script revision.");
            if (!ComicScriptStorage.Matches(project, revision))
                throw new ComicPreparationConflictException("Reload the current saved script before preparing it.");
            var (input, notes) = validate(project);
            var checkpoint = ComicPreparationCheckpoint.Read(project);
            var existing = kind == ComicPreparationKind.Creator ? checkpoint.Creator : checkpoint.Review;
            var now = clock.GetUtcNow();
            if (existing?.ScriptRevision == revision)
            {
                if (existing.IntentionalExceptions != notes ||
                    !JsonSerializer.SerializeToUtf8Bytes(existing.CreatorInput, JsonSerializerOptions.Web).AsSpan()
                        .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(input, JsonSerializerOptions.Web)))
                    throw new ComicPreparationConflictException("A stage already exists for this script revision with different inputs.");
                return ComicPreparationStageStatus.From(project, existing, now);
            }
            var stage = new ComicPreparationStage(Guid.NewGuid(), kind, revision, now + ComicPreparationCheckpoint.StageDuration,
                input, notes).BeginDispatch(now);
            if (await store.TrySaveAsync(project, checkpoint.With(stage), token))
                return await DispatchAsync(ownerId, projectId, stage, token);
        }
        throw new ComicPreparationConflictException("The project changed while submitting preparation.");
    }

    public async Task<ComicPreparationStageStatus?> RetryDispatchAsync(
        string ownerId, Guid projectId, Guid stageId, CancellationToken token)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (await store.FindAsync(ownerId, projectId, token) is not { DeletionRequestedAt: null } project)
                return null;
            var checkpoint = ComicPreparationCheckpoint.Read(project);
            if (checkpoint.Find(stageId) is not { } stage)
                return null;
            var now = clock.GetUtcNow();
            if (!ComicPreparationCheckpoint.IsCurrent(project, stage) || !stage.CanDispatch(now))
                throw new ComicPreparationConflictException("This preparation stage cannot be dispatched now.");
            stage = stage.BeginDispatch(now);
            if (await store.TrySaveAsync(project, checkpoint.With(stage), token))
                return await DispatchAsync(ownerId, projectId, stage, token);
        }
        throw new ComicPreparationConflictException("The preparation stage changed while dispatching.");
    }

    private async Task<ComicPreparationStageStatus?> DispatchAsync(
        string ownerId, Guid projectId, ComicPreparationStage stage, CancellationToken token)
    {
        var result = ComicPreparationState.Queued;
        var remaining = stage.Deadline - clock.GetUtcNow();
        if (remaining > TimeSpan.Zero)
        {
            using var timeout = new CancellationTokenSource(remaining < TimeSpan.FromSeconds(15)
                ? remaining : TimeSpan.FromSeconds(15), clock);
            using var sendToken = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
            try
            {
                await queue.EnqueueAsync(new(ComicPreparationMessage.CurrentSchemaVersion, projectId,
                    stage.Id, ownerId, stage.DispatchAttempts, Activity.Current?.Id), sendToken.Token);
            }
            catch (Exception error) when (error is ServiceBusException or OperationCanceledException or TimeoutException)
            {
                result = ComicPreparationState.DispatchUnconfirmed;
                logger.LogWarning("Dispatch not confirmed for comic preparation {StageId}, attempt {Attempt}: {ErrorCode}.",
                    stage.Id, stage.DispatchAttempts, error.GetType().Name);
            }
        }
        else
            result = ComicPreparationState.Expired;

        using var checkpointTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15), clock);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (await store.FindAsync(ownerId, projectId, checkpointTimeout.Token) is not { DeletionRequestedAt: null } project)
                return null;
            var checkpoint = ComicPreparationCheckpoint.Read(project);
            if (checkpoint.Find(stage.Id) is not { } current)
                return null;
            if (current.DispatchAttempts != stage.DispatchAttempts || current.State != ComicPreparationState.Dispatching)
                return ComicPreparationStageStatus.From(project, current, clock.GetUtcNow());
            current = current with
            {
                State = result,
                Reason = result == ComicPreparationState.DispatchUnconfirmed ? "send-unconfirmed" :
                    result == ComicPreparationState.Expired ? "deadline" : null
            };
            if (await store.TrySaveAsync(project, checkpoint.With(current), checkpointTimeout.Token))
                return ComicPreparationStageStatus.From(project, current, clock.GetUtcNow());
        }
        throw new ComicPreparationConflictException("Dispatch status could not be confirmed. Read the persisted stage before retrying.");
    }
}

public sealed class ComicPreparationConflictException(string message) : Exception(message);
