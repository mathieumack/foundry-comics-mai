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
    int SchemaVersion, ComicPreparationStageStatus? Creator, ComicPreparationStageStatus? Review,
    ComicPreparationStageStatus? Kickoff = null);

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
    public Task<ComicPreparationStatus?> ReadAsync(StudioSessionContext context, CancellationToken token) =>
        ReadScopedAsync(context, token);

    private async Task<ComicPreparationStatus?> ReadScopedAsync(StudioSessionContext context, CancellationToken token)
    {
        if (await FindScopedAsync(context, token) is not { } project)
            return null;
        return ReadStatus(project);
    }

    public async Task<ComicPreparationStatus?> ReadAsync(string ownerId, Guid projectId, CancellationToken token)
    {
        if (await store.FindAsync(ownerId, projectId, token) is not { DeletionRequestedAt: null } project)
            return null;
        return ReadStatus(project);
    }

    private ComicPreparationStatus ReadStatus(ProjectDocument project)
    {
        var checkpoint = ComicPreparationCheckpoint.Read(project);
        var now = clock.GetUtcNow();
        return new(ComicPreparationCheckpoint.CurrentSchemaVersion,
            checkpoint.Creator is { } creator ? ComicPreparationStageStatus.From(project, creator, now) : null,
            checkpoint.Review is { } review ? ComicPreparationStageStatus.From(project, review, now) : null,
            checkpoint.Kickoff is { } kickoff ? ComicPreparationStageStatus.From(project, kickoff, now) : null);
    }

    public async Task<ComicPreparationStageStatus?> StartKickoffAsync(
        StudioSessionContext context, ComicKickoffRequest request, CancellationToken token)
        => await StartKickoffCoreAsync(context.OwnerId, context.ProjectId, request, token, context);

    internal Task<ComicPreparationStageStatus?> StartStudioKickoffAsync(
        StudioSessionContext context, ComicKickoffRequest request, Guid reservedStageId, CancellationToken token)
        => StartKickoffCoreAsync(context.OwnerId, context.ProjectId, request, token, context, reservedStageId);

    public async Task<ComicPreparationStageStatus?> StartKickoffAsync(
        string ownerId, Guid projectId, ComicKickoffRequest request, CancellationToken token)
        => await StartKickoffCoreAsync(ownerId, projectId, request, token, null);

    private async Task<ComicPreparationStageStatus?> StartKickoffCoreAsync(
        string ownerId, Guid projectId, ComicKickoffRequest request, CancellationToken token, StudioSessionContext? context,
        Guid? reservedStageId = null)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (await FindAsync(ownerId, projectId, context, token) is not { DeletionRequestedAt: null, Type: ProjectType.Comic } project)
                return null;
            if (!ComicPreparationCheckpoint.IsPristine(project))
                throw new ComicPreparationConflictException("Preparation requires a project without a saved script or storyboard.");
            var input = ComicScriptCreator.ValidateKickoffRequest(project, request);
            var checkpoint = ComicPreparationCheckpoint.Read(project);
            var now = clock.GetUtcNow();
            if (checkpoint.Kickoff is { } existing)
            {
                var status = ComicPreparationStageStatus.From(project, existing, now);
                // Studio may recover only its pre-reserved stage, never adopt another caller's work.
                if (reservedStageId is { } expected)
                {
                    if (existing.Id != expected)
                        throw new ComicPreparationConflictException("The reserved preparation stage does not match.");
                    return status;
                }
                // Only an explicit start after a terminal, unapplied attempt grants a new stage and budget.
                if (existing.AppliedAt is not null || status.State is not (ComicPreparationState.Failed or
                    ComicPreparationState.Expired or ComicPreparationState.Unknown or ComicPreparationState.Stale))
                    return status;
            }
            var stage = new ComicPreparationStage(reservedStageId ?? Guid.NewGuid(), ComicPreparationKind.Kickoff, 0,
                now + ComicPreparationCheckpoint.StageDuration) { KickoffInput = input }.BeginDispatch(now);
            if (await SaveAsync(project, checkpoint.With(stage), context, token))
                return await DispatchAsync(ownerId, projectId, stage, token, context);
        }
        throw new ComicPreparationConflictException("The project changed while submitting preparation.");
    }

    public async Task<ComicKickoffApplied?> ApplyKickoffAsync(
        string ownerId, Guid projectId, Guid stageId, CancellationToken token)
        => await ApplyKickoffCoreAsync(ownerId, projectId, stageId, token, null);

    private async Task<ComicKickoffApplied?> ApplyKickoffCoreAsync(
        string ownerId, Guid projectId, Guid stageId, CancellationToken token, StudioSessionContext? context)
    {
        if (await FindAsync(ownerId, projectId, context, token) is not { DeletionRequestedAt: null, Type: ProjectType.Comic } project)
            return null;
        var checkpoint = ComicPreparationCheckpoint.Read(project);
        if (checkpoint.Kickoff is not { } stage || stage.Id != stageId)
            return null;
        if (stage.AppliedAt is not null)
            return stage.AppliedResult ?? throw new ComicPreparationConflictException("The applied result is unavailable.");
        if (stage.State != ComicPreparationState.Completed || stage.Proposal is not { Revision: 0 } proposal ||
            stage.Cast is not { } cast || stage.KickoffInput is not { } input ||
            !ComicPreparationCheckpoint.IsCurrent(project, stage))
            throw new ComicPreparationConflictException("This preparation can no longer be applied to the project.");

        var additions = cast.Where(member => member.IsNew)
            .Select(member => new ProjectCharacter { Id = member.Id, Name = member.Name }).ToArray();
        var characters = project.Characters.Concat(additions).ToArray();
        if (additions.Length > 6 || characters.Select(character => character.Id).Distinct(StringComparer.Ordinal).Count() != characters.Length ||
            cast.Any(member => !member.IsNew && !project.Characters.Any(character => character.Id == member.Id && character.Name == member.Name)))
            throw new ComicPreparationConflictException("The prepared cast no longer matches the project.");
        var script = proposal with { Revision = 1 };
        if (ComicScriptValidator.FindError(script, characters.Select(character => character.Id)) is { } error)
            throw new ComicPreparationConflictException(error);
        var scriptJson = ComicScriptStorage.Serialize(script);
        var storyboard = ComicStoryboardInitializer.Create(script, input.Request.Template);
        var workspace = ComicStoryboardService.Read(new ProjectDocument { ComicScriptJson = scriptJson })!;
        ComicStoryboardService.ValidatePlacements(workspace, workspace.Layouts[storyboard.Template], storyboard.Placements);
        var storyboardJson = JsonSerializer.Serialize(storyboard, JsonSerializerOptions.Web);
        var applied = new ComicKickoffApplied(script.Revision, storyboard.Revision,
            cast.Select(member => new ComicKickoffAppliedCharacter(member.Id, member.Name)).ToArray());
        var now = clock.GetUtcNow();

        project.Characters.AddRange(additions);
        project.ComicScriptJson = scriptJson;
        project.ComicEditorialUndoJson = null;
        project.ComicStoryboardJson = storyboardJson;
        project.UpdatedAt = now;
        if (await SaveAsync(project, checkpoint.With(stage with { AppliedAt = now, AppliedResult = applied }), context, token))
            return applied;

        // Do not rebase an application over a concurrent edit. Only an identical committed apply may replay.
        if (await FindAsync(ownerId, projectId, context, token) is { DeletionRequestedAt: null } latest &&
            ComicPreparationCheckpoint.Read(latest).Kickoff is { AppliedAt: not null, AppliedResult: { } replay } committed &&
            committed.Id == stageId)
            return replay;
        throw new ComicPreparationConflictException("The project changed while applying the preparation.");
    }

    public async Task<ComicKickoffApplied?> ApplyKickoffAsync(
        StudioSessionContext context, Guid stageId, CancellationToken token)
        => await ApplyKickoffCoreAsync(context.OwnerId, context.ProjectId, stageId, token, context);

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
            var existing = kind switch
            {
                ComicPreparationKind.Creator => checkpoint.Creator,
                ComicPreparationKind.Review => checkpoint.Review,
                ComicPreparationKind.Kickoff => checkpoint.Kickoff,
                _ => throw new ArgumentException("Unsupported preparation kind.")
            };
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
        string ownerId, Guid projectId, ComicPreparationStage stage, CancellationToken token,
        StudioSessionContext? context = null)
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
            if (await FindAsync(ownerId, projectId, context, checkpointTimeout.Token) is not { DeletionRequestedAt: null } project)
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
            if (await SaveAsync(project, checkpoint.With(current), context, checkpointTimeout.Token))
                return ComicPreparationStageStatus.From(project, current, clock.GetUtcNow());
        }
        throw new ComicPreparationConflictException("Dispatch status could not be confirmed. Read the persisted stage before retrying.");
    }

    private Task<ProjectDocument?> FindScopedAsync(StudioSessionContext context, CancellationToken token) =>
        FindAsync(context.OwnerId, context.ProjectId, context, token);

    private async Task<ProjectDocument?> FindAsync(
        string ownerId, Guid projectId, StudioSessionContext? context, CancellationToken token)
    {
        if (context is not null &&
            (!string.Equals(ownerId, context.OwnerId, StringComparison.Ordinal) || projectId != context.ProjectId))
            throw new StudioScopeViolationException();
        var project = await store.FindAsync(ownerId, projectId, token);
        if (project is not null)
            context?.EnsureProject(project);
        return project;
    }

    private Task<bool> SaveAsync(
        ProjectDocument project, ComicPreparationCheckpoint checkpoint, StudioSessionContext? context, CancellationToken token)
    {
        context?.EnsureProject(project);
        return store.TrySaveAsync(project, checkpoint, token);
    }
}

public sealed class ComicPreparationConflictException(string message) : Exception(message);
