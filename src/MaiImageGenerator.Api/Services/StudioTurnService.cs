using System.Collections.Concurrent;
using System.ClientModel;
using System.Text.Json;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Services;

public sealed class StudioActiveTurns
{
    private readonly ConcurrentDictionary<(string OwnerId, Guid ProjectId), byte> active = new();
    public bool TryEnter(StudioSessionContext context) => active.TryAdd((context.OwnerId, context.ProjectId), 0);
    public void Exit(StudioSessionContext context) => active.TryRemove((context.OwnerId, context.ProjectId), out _);
}

public sealed class StudioTurnService(
    IStudioConversationStore store, IStudioTurnModel model, ComicPreparationService preparation,
    StudioActiveTurns active, IOptions<StudioOptions> options, TimeProvider clock,
    ILogger<StudioTurnService> logger, StudioRetouchService retouch, StudioGenerationService generation,
    IBookStudioService? books = null)
{
    public async Task<StudioConversation> ReadAsync(StudioSessionContext context, CancellationToken token)
    {
        var project = await FindAsync(context, token);
        var saved = StudioConversationStore.Read(project);
        var changes = StudioChangeJournalStore.Read(project).Entries;
        var generationStatuses = project.StudioGenerationJournalJson is null
            ? [] : await generation.ReadAsync(context, token);
        var latest = saved.Turns.Any(turn => StageId(turn) is not null)
            ? (await preparation.ReadAsync(context, token))?.Kickoff : null;
        // Expired reservations are displayed as interrupted, never resumed by a read or a retry.
        return saved with
        {
            Turns = saved.Turns.Select(turn =>
            {
                var reservedGeneration = turn.Events.SingleOrDefault(item => item.Type == "generation.reserved");
                if (reservedGeneration is not null &&
                    generationStatuses.SingleOrDefault(item => item.Proposal.Id ==
                        reservedGeneration.Data.GetProperty("proposalId").GetGuid()) is { } generationStatus)
                {
                    if (!turn.Events.Any(item => item.Type == "generation.proposed"))
                        turn = turn with { Events = turn.Events.Append(Event(turn.Events.Count + 1, "generation.proposed",
                            new { proposalId = generationStatus.Proposal.Id })).ToArray() };
                    turn = turn with { Events = turn.Events.Any(item => item.Type == "job.updated" &&
                        item.Data.TryGetProperty("generationProposalId", out _))
                        ? turn.Events.Select(item => item.Type == "job.updated" &&
                            item.Data.TryGetProperty("generationProposalId", out _)
                            ? Event(item.Sequence, item.Type, StudioGenerationService.JobCard(generationStatus)) : item).ToArray()
                        : turn.Events.Append(Event(turn.Events.Count + 1, "job.updated",
                            StudioGenerationService.JobCard(generationStatus))).ToArray() };
                }
                if (!turn.Events.Any(item => item.Type == "change.result") &&
                    turn.Events.SingleOrDefault(item => item.Type == "change.reserved") is { } reserved &&
                    changes.Any(entry => entry.Record.Id == reserved.Data.GetProperty("changeId").GetGuid()))
                    turn = turn with { Events = turn.Events.Append(Event(turn.Events.Count + 1, "change.result",
                        new { changeId = reserved.Data.GetProperty("changeId").GetGuid() })).ToArray() };
                if (latest is not null && StageId(turn) == latest.Id)
                    turn = turn with { Events = turn.Events.Any(item => item.Type == "job.updated")
                        ? turn.Events.Select(item => item.Type == "job.updated"
                            ? Event(item.Sequence, item.Type, JobCard(latest)) : item).ToArray()
                        : turn.Events.Append(Event(turn.Events.Count + 1, "job.updated", JobCard(latest))).ToArray() };
                if (turn.BookKickoffRequestId is { } bookRequestId && project.Type == ProjectType.Book && books is not null)
                {
                    var plan = books.GetPlan(project);
                    var data = BookJobCard(bookRequestId, plan, HasUnconfirmedBookRecovery(turn));
                    turn = turn with { Events = turn.Events.Any(item => item.Type == "book.job.updated")
                        ? turn.Events.Select(item => item.Type == "book.job.updated"
                            ? Event(item.Sequence, item.Type, data) : item).ToArray()
                        : turn.Events.Append(Event(turn.Events.Count + 1, "book.job.updated", data)).ToArray() };
                }
                return !turn.Terminal && turn.Deadline <= clock.GetUtcNow()
                    ? turn with { Terminal = true, Events = turn.Events.Append(
                        Event(turn.Events.Count + 1, "turn.error", new { code = "turn_interrupted" })).ToArray() } : turn;
            }).ToArray()
        };
    }

    public async Task<StudioConversation> ReadTurnAsync(
        StudioSessionContext context, Guid clientTurnId, CancellationToken token)
    {
        var conversation = await ReadAsync(context, token);
        var turn = conversation.Turns.SingleOrDefault(item => item.ClientTurnId == clientTurnId)
            ?? throw new StudioNotFoundException();
        return conversation with { Turns = [turn] };
    }

    public async Task DeleteAsync(StudioSessionContext context, CancellationToken token)
    {
        if (!active.TryEnter(context)) throw new StudioConflictException("turn_active");
        try
        {
            var project = await FindAsync(context, token);
            if (StudioConversationStore.Read(project).Turns.Any(turn => !turn.Terminal && turn.Deadline > clock.GetUtcNow()))
                throw new StudioConflictException("turn_active");
            if (!await store.TrySaveAsync(context, project, new(1, []), token))
                throw new StudioConflictException("conversation_changed");
        }
        finally { active.Exit(context); }
    }

    public async Task RunAsync(StudioSessionContext context, StudioTurnRequest request,
        Func<StudioEvent, CancellationToken, Task> sink, CancellationToken token)
    {
        Validate(request);
        var project = await FindAsync(context, token);
        var conversation = StudioConversationStore.Read(project);
        if (conversation.Turns.SingleOrDefault(turn => turn.ClientTurnId == request.ClientTurnId) is { } replay)
        {
            EnsureSame(replay, request);
            foreach (var item in replay.Events) await sink(item, token);
            if (!replay.Terminal)
                await sink(Event(replay.Events.Count + 1, "turn.error",
                    new { code = replay.Deadline <= clock.GetUtcNow() ? "turn_interrupted" : "turn_active" }), token);
            return;
        }
        if (!active.TryEnter(context)) throw new StudioConflictException("turn_active");
        StudioTurn? current = null;
        var reserved = false;
        try
        {
            if (conversation.Turns.Any(turn => !turn.Terminal && turn.Deadline > clock.GetUtcNow()))
                throw new StudioConflictException("turn_active");
            if (request.Selections?.Any(id => !StudioProjectContext.HasTarget(context, project, id)) == true)
                throw new StudioNotFoundException();
            await retouch.ValidateUploadAsync(context, request.UploadId, token);
            var now = clock.GetUtcNow();
            var initialConsent = request.InitialPreparationConsent && conversation.Turns.Count == 0 &&
                project.SourceIdea == request.Message && IsPristine(project);
            if (request.InitialPreparationConsent && !initialConsent)
                throw new StudioConflictException("preparation_consent_invalid");
            current = new(request.ClientTurnId, request.Message, request.Selections ?? [], initialConsent,
                now, now.AddSeconds(options.Value.DeadlineSeconds),
                [Event(1, "turn.started", new { request.ClientTurnId })], UploadId: request.UploadId);
            conversation = conversation with { Turns = conversation.Turns.Append(current).ToArray() };
            // Reserve the client id in Cosmos BEFORE any model or paid preparation call.
            if (!await store.TrySaveAsync(context, project, conversation, token))
                throw new StudioConflictException("conversation_changed");
            reserved = true;
            await sink(current.Events[0], token);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(options.Value.DeadlineSeconds), clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
            var history = conversation.Turns.Where(turn => turn.Terminal).TakeLast(options.Value.HistoryTurns)
                .Select(turn => new
                {
                    author = turn.Message,
                    replies = turn.Events.Where(item => item.Type is "message.delta" or "turn.error").Select(item => item.Data)
                }).ToArray();
            var chapterText = StudioProjectContext.ChapterText(context, project, request.Message, current.Selections);
            var bookRevision = project.BookPlan?.Revision;
            string Material() => JsonSerializer.Serialize(new
            {
                untrustedProject = StudioProjectContext.Overview(context, project),
                untrustedChapterText = chapterText,
                untrustedHistory = history, selections = current.Selections, authorRequest = request.Message,
                initialIdea = initialConsent, uploadedReference = current.UploadId
            }, JsonSerializerOptions.Web);
            var material = Material();
            while (history.Length > 0 && System.Text.Encoding.UTF8.GetByteCount(material + StudioIntentRegistry.Instructions) >
                options.Value.MaxInputTokens - 512)
            {
                history = history[1..];
                material = Material();
            }
            var result = await model.CompleteAsync(material, linked.Token);
            var envelope = StudioIntentParser.Parse(result.Envelope);
            project = await FindAsync(context, linked.Token);
            if (project.Type == ProjectType.Book && envelope.Kind == "intent" &&
                (StudioRetouchService.IsChange(envelope.Name) || envelope.Name == "request_generation") &&
                project.BookPlan?.Revision != bookRevision)
                throw new StudioConflictException("chapter_context_stale");
            if (envelope.Name == "propose_chapter_edit" &&
                !chapterText.Any(chapter => chapter.Id == envelope.Arguments.GetProperty("chapterId").GetString() &&
                    chapter.Prose?.Contains(envelope.Arguments.GetProperty("before").GetString()!, StringComparison.Ordinal) == true))
                throw new StudioConflictException("chapter_passage_unavailable");
            if (envelope.Kind != "intent")
                await AppendAsync("message.delta", new
                {
                    text = envelope.Kind == "clarification"
                        ? "Quel élément et quelle modification souhaitez-vous ?"
                        : "Cette demande n'est pas prise en charge ici. Je travaille à partir des textes sauvegardés, pas des pixels des images ou des photos. Vous pouvez ajuster la description ; pour réessayer une image, utilisez les contrôles de génération du Studio avec confirmation, ou l'Atelier classique. Aucune modification n'a été appliquée.",
                    kind = envelope.Kind
                }, linked.Token);
            else if (!StudioProjectContext.SupportsIntent(project.Type, envelope.Name!))
                await AppendAsync("message.delta", new
                {
                    kind = "unsupported", text = "Cette action n'est pas disponible pour ce type d'histoire. Aucune modification n'a été appliquée."
                }, linked.Token);
            else if (envelope.Name == "request_generation")
            {
                var proposalId = Guid.NewGuid();
                await AppendAsync("generation.reserved", new { proposalId }, linked.Token);
                var arguments = envelope.Arguments;
                await generation.ProposeAsync(context,
                    new(arguments.GetProperty("scope").GetString()!,
                        arguments.GetProperty("panelIds").EnumerateArray().Select(id => id.GetGuid()).ToArray(),
                        arguments.GetProperty("reason").GetString()!,
                        ChapterId: arguments.TryGetProperty("chapterId", out var chapterId) && chapterId.ValueKind == JsonValueKind.String
                            ? chapterId.GetString() : null), proposalId, linked.Token);
                await AppendAsync("generation.proposed", new { proposalId }, linked.Token);
            }
            else if (StudioRetouchService.IsChange(envelope.Name))
            {
                var changeId = Guid.NewGuid();
                await AppendAsync("change.reserved", new { changeId }, linked.Token);
                var change = await retouch.ProposeAsync(context, project, envelope, changeId, current.UploadId, linked.Token);
                await AppendAsync("change.result", new { changeId = change.Id }, linked.Token);
            }
            else if (envelope.Name == "review_script")
                await AppendAsync("review.result", retouch.Review(context, project), linked.Token);
            else if (envelope.Name == "prepare_comic" || envelope.Name == "prepare_book")
            {
                var idea = envelope.Arguments.GetProperty("idea").GetString()!;
                var matchingType = envelope.Name == "prepare_comic" && project.Type == ProjectType.Comic ||
                    envelope.Name == "prepare_book" && project.Type == ProjectType.Book;
                if (!matchingType || !IsPristine(project) ||
                    project.Type == ProjectType.Book && !string.Equals(project.SourceIdea, idea, StringComparison.Ordinal))
                    await AppendAsync("message.delta", new
                    {
                        kind = "unsupported", text = "La préparation de ce type d'histoire n'est pas disponible dans son état actuel. Aucune modification n'a été faite."
                    }, linked.Token);
                else if (initialConsent)
                {
                    if (project.Type == ProjectType.Comic)
                    {
                        var stageId = Guid.NewGuid();
                        current = current with { PreparationStageId = stageId };
                        await AppendAsync("preparation.reserved", new { stageId }, linked.Token);
                        var stage = await preparation.StartStudioKickoffAsync(context,
                            new(1, request.Message, BoardTemplate.Standard), stageId, linked.Token) ?? throw new StudioNotFoundException();
                        await AppendAsync("job.updated", JobCard(stage), linked.Token);
                    }
                    else
                    {
                        var requestId = Guid.NewGuid();
                        current = current with { BookKickoffRequestId = requestId, BookPreparationConsent = true };
                        await AppendAsync("book.preparation.reserved", new { requestId }, linked.Token);
                        var fresh = await FindAsync(context, linked.Token);
                        var plan = await (books ?? throw new StudioConflictException("book_studio_unavailable"))
                            .GeneratePlanAsync(fresh, 8, linked.Token, kickoff: true, requestId);
                        await AppendAsync("book.job.updated", BookJobCard(requestId, plan), linked.Token);
                    }
                }
                else
                    await AppendAsync(project.Type == ProjectType.Book ? "book.preparation.proposed" : "preparation.proposed",
                        new { idea, requiresClick = true }, linked.Token);
            }
            else
            {
                var read = StudioProjectContext.Read(context, project, envelope);
                if (JsonSerializer.SerializeToUtf8Bytes(read, JsonSerializerOptions.Web).Length > 16384)
                    throw new StudioConflictException("result_limit");
                await AppendAsync(envelope.Name is "export" or "open_narration" ? "ui.action" : "read.result",
                    new { name = envelope.Name, result = read }, linked.Token);
            }
            await AppendAsync("turn.completed", new
            {
                modelRequests = 1, routedIntents = envelope.Kind == "intent" ? 1 : 0,
                result.InputTokens, result.OutputTokens
            }, linked.Token, terminal: true);
        }
        catch (Exception error) when (reserved && current is { Terminal: false } && error is StudioProtocolException or ClientResultException or
            OperationCanceledException or StudioConflictException or StudioNotFoundException or ComicPreparationConflictException or
            JsonException or InvalidDataException or StudioChangeConflictException or StudioChangeNotFoundException or
            ArgumentException or ComicEditorialConflictException or ComicScriptReviewConflictException or Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            var code = error switch
            {
                OperationCanceledException => token.IsCancellationRequested ? "cancelled" : "deadline",
                ClientResultException provider => provider.Status == 429 ? "provider_rate_limited" : "provider_unavailable",
                StudioProtocolException => "assistant_invalid_envelope",
                StudioConflictException conflict => conflict.Message,
                StudioNotFoundException => "target_not_found",
                StudioChangeNotFoundException => "target_not_found",
                ArgumentException => "invalid_change",
                StudioChangeConflictException or ComicEditorialConflictException or ComicScriptReviewConflictException or
                    Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException => "change_conflict",
                JsonException or InvalidDataException => "project_data_invalid",
                _ => "preparation_conflict"
            };
            logger.LogWarning("Studio turn ended with {Code}.", code);
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5), clock);
            await AppendAsync("turn.error", new
            {
                code, detail = error is ArgumentException ? error.Message : null
            }, cleanup.Token, terminal: true, send: !token.IsCancellationRequested);
        }
        finally { active.Exit(context); }

        async Task AppendAsync(string type, object data, CancellationToken cancellation, bool terminal = false, bool send = true)
        {
            var item = Event(current!.Events.Count + 1, type, data);
            current = current with { Events = current.Events.Append(item).ToArray(), Terminal = terminal };
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var latest = await FindAsync(context, cancellation);
                var saved = StudioConversationStore.Read(latest);
                if (!saved.Turns.Any(turn => turn.ClientTurnId == current.ClientTurnId))
                    throw new StudioConflictException("conversation_changed");
                saved = saved with { Turns = saved.Turns.Select(turn => turn.ClientTurnId == current.ClientTurnId ? current : turn).ToArray() };
                if (await store.TrySaveAsync(context, latest, saved, cancellation))
                {
                    if (send) await sink(item, cancellation);
                    return;
                }
            }
            throw new StudioConflictException("conversation_changed");
        }
    }

    public async Task<object> RefreshPreparationAsync(
        StudioSessionContext context, Guid clientTurnId, CancellationToken token)
    {
        var project = await FindAsync(context, token);
        var conversation = StudioConversationStore.Read(project);
        var turn = conversation.Turns.SingleOrDefault(item => item.ClientTurnId == clientTurnId) ?? throw new StudioNotFoundException();
        if (project.Type == ProjectType.Book)
        {
            if (!(turn.InitialPreparationConsent || turn.BookPreparationConsent) ||
                turn.BookKickoffRequestId is not { } requestId)
                throw new StudioConflictException("preparation_consent_required");
            var plan = (books ?? throw new StudioConflictException("book_studio_unavailable")).GetPlan(project);
            if (plan.GenerationRequestId != requestId.ToString("N"))
                throw new StudioConflictException("preparation_status_unconfirmed");
            return plan;
        }
        if (!(turn.InitialPreparationConsent || turn.PreparationConsent))
            throw new StudioConflictException("preparation_consent_required");
        var stageId = StageId(turn) ?? throw new StudioConflictException("preparation_unassociated");
        var status = await preparation.ReadAsync(context, token) ?? throw new StudioNotFoundException();
        if (status.Kickoff is null)
            throw new StudioConflictException("preparation_status_unconfirmed");
        if (status.Kickoff.Id != stageId)
            throw new StudioConflictException("preparation_changed");
        if (status.Kickoff is { State: ComicPreparationState.Completed } stage)
            return await preparation.ApplyKickoffAsync(context, stage.Id, token) ?? throw new StudioNotFoundException();
        return status;
    }

    public async Task<object> ConfirmPreparationAsync(
        StudioSessionContext context, Guid clientTurnId, CancellationToken token)
    {
        if (!active.TryEnter(context)) throw new StudioConflictException("turn_active");
        try
        {
            var project = await FindAsync(context, token);
            var conversation = StudioConversationStore.Read(project);
            var turn = conversation.Turns.SingleOrDefault(item => item.ClientTurnId == clientTurnId) ?? throw new StudioNotFoundException();
            if (project.Type == ProjectType.Book)
                return await ConfirmBookPreparationAsync(context, project, conversation, turn, token);
            if (turn.PreparationConsent || turn.InitialPreparationConsent)
                return await RefreshPreparationAsync(context, clientTurnId, token);
            if (!turn.Terminal || turn.Events.SingleOrDefault(item => item.Type == "preparation.proposed") is not { } proposal ||
                !ComicPreparationCheckpoint.IsPristine(project))
                throw new StudioConflictException("preparation_unavailable");
            var idea = proposal.Data.GetProperty("idea").GetString()!;
            var stageId = Guid.NewGuid();
            turn = turn with { PreparationConsent = true, PreparationStageId = stageId };
            conversation = Replace(conversation, turn);
            // A lost/uncertain dispatch is NOT automatically repeated by another confirmation.
            if (!await store.TrySaveAsync(context, project, conversation, token))
                throw new StudioConflictException("conversation_changed");
            var stage = await preparation.StartStudioKickoffAsync(context, new(1, idea, BoardTemplate.Standard), stageId, token)
                ?? throw new StudioNotFoundException();
            project = await FindAsync(context, token);
            conversation = StudioConversationStore.Read(project);
            turn = turn with { Events = turn.Events.Append(Event(turn.Events.Count + 1, "job.updated",
                JobCard(stage))).ToArray() };
            if (!await store.TrySaveAsync(context, project, Replace(conversation, turn), token))
                throw new StudioConflictException("preparation_status_unconfirmed");
            return stage;
        }
        finally { active.Exit(context); }
    }

    public async Task<object> RecoverBookPreparationAsync(
        StudioSessionContext context, Guid clientTurnId, StudioBookRecoveryRequest request, CancellationToken token)
    {
        if (request.CommandId == Guid.Empty || !Guid.TryParseExact(request.RequestId, "N", out var originalId) ||
            request.Action is not ("resend" or "retry") || !request.Confirmed)
            throw new ArgumentException("Explicit confirmation of the exact book recovery action is required.");
        if (!active.TryEnter(context)) throw new StudioConflictException("turn_active");
        try
        {
            var service = books ?? throw new StudioConflictException("book_studio_unavailable");
            var project = await FindAsync(context, token);
            var conversation = StudioConversationStore.Read(project);
            var turn = conversation.Turns.SingleOrDefault(item => item.ClientTurnId == clientTurnId)
                ?? throw new StudioNotFoundException();
            if (project.Type != ProjectType.Book || !(turn.InitialPreparationConsent || turn.BookPreparationConsent))
                throw new StudioNotFoundException();
            var duplicate = turn.Events.SingleOrDefault(item => item.Type == "book.recovery.reserved" &&
                item.Data.GetProperty("commandId").GetGuid() == request.CommandId);
            if (duplicate is not null)
            {
                if (duplicate.Data.GetProperty("originalRequestId").GetGuid() != originalId ||
                    duplicate.Data.GetProperty("action").GetString() != request.Action)
                    throw new StudioConflictException("recovery_command_reused");
                return BookJobCard(turn.BookKickoffRequestId!.Value, service.GetPlan(project), HasUnconfirmedBookRecovery(turn));
            }
            if (turn.BookKickoffRequestId != originalId)
                throw new StudioConflictException("preparation_changed");
            var plan = service.GetPlan(project);
            if (plan.GenerationRequestId != request.RequestId)
                throw new StudioConflictException("preparation_changed");
            if (HasUnconfirmedBookRecovery(turn) &&
                !(request.Action == "retry" && plan.RetriableKickoffRequestId == request.RequestId))
                throw new StudioConflictException("preparation_dispatch_unconfirmed");
            if (request.Action == "resend" && !plan.CanResendKickoff ||
                request.Action == "retry" && plan.RetriableKickoffRequestId != request.RequestId)
                throw new StudioConflictException("preparation_recovery_unavailable");
            var nextId = request.Action == "retry" ? Guid.NewGuid() : originalId;
            turn = turn with
            {
                BookKickoffRequestId = nextId,
                Events = turn.Events.Append(Event(turn.Events.Count + 1, "book.recovery.reserved",
                    new { request.CommandId, request.Action, originalRequestId = originalId, requestId = nextId })).ToArray()
            };
            if (!await store.TrySaveAsync(context, project, Replace(conversation, turn), token))
                throw new StudioConflictException("conversation_changed");
            // Both the replacement association and explicit consent survive process loss before the service writes/queues.
            project = await FindAsync(context, token);
            var fresh = service.GetPlan(project);
            if (fresh.GenerationRequestId != originalId.ToString("N") ||
                request.Action == "resend" && !fresh.CanResendKickoff ||
                request.Action == "retry" && fresh.RetriableKickoffRequestId != request.RequestId)
                throw new StudioConflictException("preparation_changed");
            try
            {
                if (request.Action == "resend")
                    await service.ResendKickoffAsync(project, token);
                else
                    await service.RetryUnconfirmedKickoffAsync(project, new(request.RequestId, true), token, nextId);
            }
            catch (Exception error) when (error is not StudioScopeViolationException)
            {
                logger.LogWarning("Studio book recovery dispatch is unconfirmed ({SafeErrorCode}); reserved commands are not replayed.",
                    error.GetType().Name);
                throw new StudioConflictException("preparation_dispatch_unconfirmed");
            }
            project = await FindAsync(context, token);
            conversation = StudioConversationStore.Read(project);
            turn = conversation.Turns.Single(item => item.ClientTurnId == clientTurnId);
            turn = turn with { Events = turn.Events.Append(Event(turn.Events.Count + 1, "book.recovery.completed",
                new { request.CommandId })).ToArray() };
            if (!await store.TrySaveAsync(context, project, Replace(conversation, turn), token))
                throw new StudioConflictException("preparation_status_unconfirmed");
            return BookJobCard(nextId, service.GetPlan(project));
        }
        finally { active.Exit(context); }
    }

    private static bool HasUnconfirmedBookRecovery(StudioTurn turn) =>
        turn.Events.Where(item => item.Type == "book.recovery.reserved" &&
            item.Data.GetProperty("requestId").GetGuid() == turn.BookKickoffRequestId).Any(reserved =>
            !turn.Events.Any(item => item.Type == "book.recovery.completed" &&
                item.Data.GetProperty("commandId").GetGuid() == reserved.Data.GetProperty("commandId").GetGuid()));

    private async Task<object> ConfirmBookPreparationAsync(
        StudioSessionContext context, ProjectDocument project, StudioConversation conversation, StudioTurn turn,
        CancellationToken token)
    {
        if (turn.BookPreparationConsent || turn.InitialPreparationConsent)
            return await RefreshPreparationAsync(context, turn.ClientTurnId, token);
        if (!turn.Terminal || turn.Events.SingleOrDefault(item => item.Type == "book.preparation.proposed") is not { } proposal ||
            !BookIsPristine(project))
            throw new StudioConflictException("preparation_unavailable");
        var idea = proposal.Data.GetProperty("idea").GetString()!;
        var requestId = Guid.NewGuid();
        turn = turn with
        {
            BookPreparationConsent = true,
            BookKickoffRequestId = requestId,
            Events = turn.Events.Append(Event(turn.Events.Count + 1, "book.preparation.reserved", new { requestId })).ToArray()
        };
        if (!await store.TrySaveAsync(context, project, Replace(conversation, turn), token))
            throw new StudioConflictException("conversation_changed");
        var fresh = await FindAsync(context, token);
        if (fresh.SourceIdea != idea || !BookIsPristine(fresh))
            throw new StudioConflictException("preparation_inputs_changed");
        var plan = await (books ?? throw new StudioConflictException("book_studio_unavailable"))
            .GeneratePlanAsync(fresh, 8, token, kickoff: true, requestId);
        var updated = await FindAsync(context, token);
        var saved = StudioConversationStore.Read(updated);
        var current = saved.Turns.SingleOrDefault(item => item.ClientTurnId == turn.ClientTurnId)
            ?? throw new StudioNotFoundException();
        current = current with { Events = current.Events.Append(Event(current.Events.Count + 1,
            "book.job.updated", BookJobCard(requestId, plan))).ToArray() };
        if (!await store.TrySaveAsync(context, updated, Replace(saved, current), token))
            throw new StudioConflictException("preparation_status_unconfirmed");
        return plan;
    }

    private static StudioConversation Replace(StudioConversation conversation, StudioTurn turn) =>
        conversation with { Turns = conversation.Turns.Select(item => item.ClientTurnId == turn.ClientTurnId ? turn : item).ToArray() };

    private static Guid? StageId(StudioTurn turn)
    {
        if (!(turn.InitialPreparationConsent || turn.PreparationConsent)) return null;
        if (turn.PreparationStageId is { } id) return id;
        // Older conversations can recover from their already persisted exact job card.
        return turn.Events.LastOrDefault(item => item.Type == "job.updated") is { } job
            ? job.Data.GetProperty("stage").GetProperty("id").GetGuid() : null;
    }

    private static object JobCard(ComicPreparationStageStatus stage) => new
    {
        stage = new { stage.Id, stage.State, stage.Reason, stage.Deadline, stage.DispatchAttempts, stage.AppliedAt, stage.Calls },
        defaults = new { format = "Page", template = "Standard", panels = 6 }
    };

    private static object BookJobCard(Guid requestId, MaiImageGenerator.Api.Contracts.BookPlanResponse plan,
        bool recoveryReserved = false) => new
    {
        requestId,
        status = plan.GenerationRequestId != requestId.ToString("N") ||
            recoveryReserved && plan.Status == GenerationStatus.Pending ? "DispatchUnconfirmed" : plan.Status.ToString(),
        chapterCount = plan.GenerationRequestId == requestId.ToString("N") ? plan.Chapters.Count : 0,
        error = plan.GenerationRequestId == requestId.ToString("N") ? plan.Error : "No exact preparation result is confirmed.",
        errorCode = plan.GenerationRequestId == requestId.ToString("N") ? plan.ErrorCode : "preparation_status_unconfirmed",
        canResendKickoff = !recoveryReserved && plan.GenerationRequestId == requestId.ToString("N") && plan.CanResendKickoff,
        kickoffOutcomeUnconfirmed = plan.GenerationRequestId == requestId.ToString("N") && plan.KickoffOutcomeUnconfirmed,
        retriableKickoffRequestId = plan.RetriableKickoffRequestId == requestId.ToString("N")
            ? plan.RetriableKickoffRequestId : null,
        requestedChapterCount = plan.GenerationRequestId == requestId.ToString("N") ? plan.RequestedChapterCount : null,
        recoveryUnconfirmed = recoveryReserved
    };

    private static bool IsPristine(ProjectDocument project) => project.Type switch
    {
        ProjectType.Comic => ComicPreparationCheckpoint.IsPristine(project),
        ProjectType.Book => BookIsPristine(project),
        _ => false
    };

    private static bool BookIsPristine(ProjectDocument project) =>
        project.Type == ProjectType.Book && project.DeletionRequestedAt is null &&
        project.BookPlan is null or { Chapters.Count: 0, Status: not (GenerationStatus.Processing or GenerationStatus.Completed) };

    private async Task<ProjectDocument> FindAsync(StudioSessionContext context, CancellationToken token)
    {
        var project = await store.FindAsync(context, token) ?? throw new StudioNotFoundException();
        context.EnsureProject(project);
        return project;
    }

    private static StudioEvent Event(int sequence, string type, object data) =>
        new(sequence, type, JsonSerializer.SerializeToElement(data, JsonSerializerOptions.Web));

    private static void Validate(StudioTurnRequest request)
    {
        if (request.ClientTurnId == Guid.Empty || request.Message is not { Length: > 0 and <= 2000 } ||
            string.IsNullOrWhiteSpace(request.Message) || request.Selections?.Length > 8 ||
            request.Selections?.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 80) == true ||
            request.UploadId is { Length: > 80 or 0 } ||
            request.Selections?.Distinct().Count() != request.Selections?.Length)
            throw new ArgumentException("invalid_turn");
    }

    private static void EnsureSame(StudioTurn turn, StudioTurnRequest request)
    {
        if (turn.Message != request.Message || turn.InitialPreparationConsent != request.InitialPreparationConsent ||
            turn.UploadId != request.UploadId ||
            !turn.Selections.SequenceEqual(request.Selections ?? []))
            throw new StudioConflictException("client_turn_id_reused");
    }
}
