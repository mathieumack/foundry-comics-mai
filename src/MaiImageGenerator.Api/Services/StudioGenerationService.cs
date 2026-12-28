using System.Text;
using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Services;

internal sealed record StudioGenerationJournal(int SchemaVersion, IReadOnlyList<StudioGenerationProposal> Proposals);

public sealed class StudioGenerationService(
    IStudioChangeJournalStore store, IStudioGenerationGateway gateway,
    IOptions<GenerationBudgetOptions> budgets, TimeProvider clock, ILogger<StudioGenerationService> logger,
    IBookStudioService? books = null)
{
    public async Task<StudioGenerationProposal> ProposeAsync(StudioSessionContext context,
        StudioGenerationRequest request, Guid proposalId, CancellationToken token)
    {
        Validate(request);
        var project = await FindAsync(context, token);
        var journal = ReadJournal(project);
        if (journal.SingleOrDefault(item => item.Id == proposalId) is { } existing) return existing;
        if (project.Type == ProjectType.Book)
            return await ProposeBookAsync(context, project, request, proposalId, journal, token);
        if (project.Type != ProjectType.Comic || request.Scope is not ("board" or "panels") || request.ChapterId is not null)
            throw new StudioNotFoundException();
        var workspace = ComicStoryboardService.Read(project);
        var draft = workspace?.Draft ?? throw new StudioConflictException("storyboard_required");
        var script = ComicScriptStorage.Read(project)!;
        var mapped = draft.Placements.OrderBy(item => item.Slot).ToArray();
        ComicStoryboardService.ValidatePlacements(workspace!, workspace!.Layouts[draft.Template], mapped);
        var ids = request.Scope == "board" ? mapped.Select(item => item.PanelId).ToArray() : request.PanelIds;
        if (ids.Any(id => !mapped.Any(item => item.PanelId == id))) throw new StudioNotFoundException();
        var expected = new ExpectedRevisions(script.Revision, VisualBibleStorage.Read(project).Revision, draft.Revision, null);
        Guid generationId;
        long? revision = null;
        IReadOnlyList<StudioGenerationCommand> commands = [];
        GenerationRunBudget? budget;
        if (request.Scope == "board")
        {
            generationId = Guid.NewGuid();
            budget = budgets.Value.Create(clock.GetUtcNow());
        }
        else
        {
            generationId = request.GenerationId ??
                (await gateway.ListAsync(context, token)).OrderByDescending(item => item.CreatedAt)
                    .FirstOrDefault()?.GenerationId ?? throw new StudioConflictException("board_required");
            var board = await gateway.ReadAsync(context, generationId, token) ?? throw new StudioNotFoundException();
            EnsureBoardInputs(project, board, ids);
            EnsureEditable(board);
            revision = board.Revision;
            budget = board.Budget;
            CheckBudget(budget, ids.Length);
            commands = ids.Select((id, index) =>
            {
                var number = board.Run!.StoryboardApproval!.Placements.OrderBy(item => item.Slot)
                    .Select((item, i) => (item.PanelId, Number: i + 1)).Single(item => item.PanelId == id).Number;
                var panel = script.Scenes.SelectMany(scene => scene.Panels).Single(item => item.Id == id);
                var prompt = request.Retry ? null : request.Prompt ?? Prompt(panel, draft.Placements.Single(item => item.PanelId == id));
                return new StudioGenerationCommand(Guid.NewGuid(), number, board.Revision + index,
                    request.Retry, prompt, request.SourceVersionId);
            }).ToArray();
        }
        var proposal = new StudioGenerationProposal(proposalId, context.ProjectId, ChangeRisk.Paid,
            request.Scope, ids, ids.Length, request.Reason.Trim(), expected, InputVersion(project),
            "Proposed", generationId, revision, commands, budget, clock.GetUtcNow());
        Stage(project, journal.Append(proposal).ToArray());
        await SaveAsync(project, token);
        return proposal;
    }

    public async Task<IReadOnlyList<StudioGenerationStatus>> ReadAsync(StudioSessionContext context, CancellationToken token)
    {
        var project = await FindAsync(context, token);
        var results = new List<StudioGenerationStatus>();
        foreach (var proposal in ReadJournal(project))
            results.Add(await StatusAsync(context, project, proposal, token));
        return results;
    }

    public async Task<StudioGenerationStatus> ConfirmAsync(StudioSessionContext context, Guid id, CancellationToken token)
    {
        var project = await FindAsync(context, token);
        var proposal = Find(project, id);
        // A retry is strictly observational, including after a lost dispatch/response.
        if (proposal.ConfirmedAt is not null) return await StatusAsync(context, project, proposal, token);
        await EnsureCurrentAsync(project, proposal, token);
        if (proposal.State != "Proposed") throw new StudioConflictException("generation_proposal_stale");
        if (BoardSubmissionLease.IsActive(project, clock.GetUtcNow()))
            throw new StudioConflictException("submission_active");
        if (project.Type == ProjectType.Book)
            EnsureBookEligible(project, proposal.Scope, proposal.ChapterIds ?? []);
        if (proposal.Scope == "board")
            // The same deterministic resolution as dispatch, so no consent is stored for a selection that cannot be sent.
            StudioVisualSelection.Resolve(project, ComicStoryboardService.Read(project)?.Draft ??
                throw new StudioConflictException("storyboard_required"), proposal.VisualSelection);
        if (proposal.Scope == "panels")
        {
            var board = await gateway.ReadAsync(context, proposal.GenerationId, token) ?? throw new StudioNotFoundException();
            if (board.Revision != proposal.BoardRevision) throw new StudioConflictException("generation_board_changed");
            EnsureBoardInputs(project, board, proposal.PanelIds);
            EnsureEditable(board);
            CheckBudget(board.Budget, proposal.Images);
        }
        proposal = proposal with { State = "Confirmed", ConfirmedAt = clock.GetUtcNow(),
            Commands = proposal.Commands.Select((command, index) => index == 0
                ? command with { ReservedAt = clock.GetUtcNow() } : command).ToArray() };
        Replace(project, proposal);
        await SaveAsync(project, token);
        if (project.Type == ProjectType.Book)
        {
            await DispatchBookAsync(context, project, proposal, token);
            return await StatusAsync(context, await FindAsync(context, token), proposal, token);
        }
        await DispatchAsync(context, project, proposal, proposal.Commands.FirstOrDefault(), token);
        return await StatusAsync(context, project, proposal, token);
    }

    public async Task<StudioGenerationStatus> SelectVisualEntriesAsync(
        StudioSessionContext context, Guid id, StudioVisualSelectionRequest request, CancellationToken token)
    {
        var project = await FindAsync(context, token);
        var proposal = Find(project, id);
        if (project.Type != ProjectType.Comic || proposal.Scope != "board")
            throw new StudioConflictException("visual_selection_not_applicable");
        // Consent is final: the entries sent with a confirmed proposal are never edited afterwards.
        if (proposal.ConfirmedAt is not null) throw new StudioConflictException("generation_consent_already_recorded");
        await EnsureCurrentAsync(project, proposal, token);
        if (proposal.State != "Proposed") throw new StudioConflictException("generation_proposal_stale");
        var draft = ComicStoryboardService.Read(project)?.Draft ?? throw new StudioConflictException("storyboard_required");
        proposal = proposal with { VisualSelection = StudioVisualSelection.Validate(project, draft, request) };
        Replace(project, proposal);
        await SaveAsync(project, token);
        return await StatusAsync(context, project, proposal, token);
    }

    public async Task<StudioGenerationStatus> AdvanceAsync(StudioSessionContext context, Guid id, CancellationToken token)
    {
        var project = await FindAsync(context, token);
        var proposal = Find(project, id);
        if (proposal.ConfirmedAt is null) throw new StudioConflictException("generation_consent_required");
        var status = await StatusAsync(context, project, proposal, token);
        if (status.Status == "Stale") throw new StudioConflictException(status.Detail ?? "generation_proposal_stale");
        if (proposal.Scope != "panels" || status.Status != "AwaitingNextPanel") return status;
        await EnsureCurrentAsync(project, proposal, token);
        var next = proposal.Commands.First(command => command.ReservedAt is null);
        var board = status.Generation!;
        if (board.Revision != next.ExpectedRevision) throw new StudioConflictException("generation_board_changed");
        EnsureEditable(board);
        CheckBudget(board.Budget, 1);
        proposal = proposal with { Commands = proposal.Commands.Select(command => command.Id == next.Id
            ? command with { ReservedAt = clock.GetUtcNow() } : command).ToArray() };
        Replace(project, proposal);
        // The project ETag arbitrates concurrent progress calls before this one attempt is invoked.
        await SaveAsync(project, token);
        await DispatchAsync(context, project, proposal, next, token);
        return await StatusAsync(context, project, proposal, token);
    }

    private async Task DispatchAsync(StudioSessionContext context, ProjectDocument project,
        StudioGenerationProposal proposal, StudioGenerationCommand? command, CancellationToken token)
    {
        try
        {
            if (command is null) await gateway.StartBoardAsync(context, project, proposal, token);
            else await gateway.StartPanelAsync(context, proposal, command, token);
        }
        catch (Exception error) when (error is not StudioScopeViolationException)
        {
            logger.LogWarning("Studio generation dispatch is unconfirmed ({SafeErrorCode}); reserved operations are never replayed.",
                error.GetType().Name);
            throw new StudioConflictException("generation_dispatch_unconfirmed");
        }
    }

    private async Task<StudioGenerationProposal> ProposeBookAsync(
        StudioSessionContext context, ProjectDocument project, StudioGenerationRequest request, Guid proposalId,
        IReadOnlyList<StudioGenerationProposal> journal, CancellationToken token)
    {
        var service = books ?? throw new StudioConflictException("book_studio_unavailable");
        if (project.BookPlan is not { Status: GenerationStatus.Completed } plan ||
            BookImageGenerationLease.IsActive(project, clock.GetUtcNow()))
            throw new StudioConflictException("book_not_ready");
        var chapterIds = request.Scope switch
        {
            "book_chapter" or "book_prose" when request.ChapterId is { Length: > 0 and <= 80 } id =>
                [plan.Chapters.SingleOrDefault(chapter => chapter.Id == id)?.Id ?? throw new StudioNotFoundException()],
            "book_remaining" when request.ChapterId is null => service.GetRemainingImageChapterIds(project).ToArray(),
            _ => throw new ArgumentException("Choose a supported saved book operation.")
        };
        if (request.Scope == "book_remaining" && chapterIds.Length == 0)
            throw new StudioConflictException("book_no_remaining_images");
        EnsureBookEligible(project, request.Scope, chapterIds);

        var proposal = new StudioGenerationProposal(proposalId, context.ProjectId, ChangeRisk.Paid,
            request.Scope, [], chapterIds.Length, request.Reason.Trim(),
            new(null, null, null, plan.Revision), BookInputVersion(project), "Proposed",
            Guid.Empty, null, [], null, clock.GetUtcNow(), ChapterId: request.ChapterId,
            ChapterIds: chapterIds);
        Stage(project, journal.Append(proposal).ToArray());
        await SaveAsync(project, token);
        return proposal;
    }

    private async Task DispatchBookAsync(
        StudioSessionContext context, ProjectDocument project, StudioGenerationProposal proposal, CancellationToken token)
    {
        var service = books ?? throw new StudioConflictException("book_studio_unavailable");
        if (proposal.ChapterIds is not { Length: > 0 } chapterIds)
            throw new StudioConflictException("generation_proposal_invalid");
        try
        {
            if (proposal.Scope == "book_prose")
                await service.GenerateProseAsync(project, chapterIds[0], token, proposal.Id, proposal.Reason);
            else if (proposal.Scope == "book_chapter")
                await service.GenerateImageAsync(project, chapterIds[0], token, proposal.Id);
            else if (proposal.Scope == "book_remaining")
                await service.GenerateRemainingImagesAsync(project, chapterIds, token, proposal.Id);
            else
                throw new StudioConflictException("generation_proposal_invalid");
        }
        catch (Exception error) when (error is not StudioScopeViolationException)
        {
            logger.LogWarning("Studio book operation is unconfirmed ({SafeErrorCode}); reserved operations are never replayed.",
                error.GetType().Name);
            throw new StudioConflictException("generation_dispatch_unconfirmed");
        }
    }

    private async Task<StudioGenerationStatus> StatusAsync(StudioSessionContext context, ProjectDocument project,
        StudioGenerationProposal proposal, CancellationToken token)
    {
        if (project.Type == ProjectType.Book)
            return BookStatus(project, proposal);
        if (proposal.ConfirmedAt is null)
        {
            var existing = proposal.Scope == "panels" ? await gateway.ReadAsync(context, proposal.GenerationId, token) : null;
            var current = proposal.InputVersion == InputVersion(project) &&
                (proposal.Scope != "panels" || existing?.Revision == proposal.BoardRevision);
            var need = current && proposal.Scope == "board" && proposal.State == "Proposed" &&
                ComicStoryboardService.Read(project)?.Draft is { } draft
                ? StudioVisualSelection.Describe(project, draft, proposal.VisualSelection) : null;
            return new(proposal, current ? proposal.State : "Stale", existing, VisualSelection: need);
        }

        var board = await gateway.ReadAsync(context, proposal.GenerationId, token);
        if (board is null) return new(proposal, "DispatchUnconfirmed", null, "No correlated board is confirmed. No operation will be replayed.");
        if (proposal.Scope == "board")
            return new(proposal, BoardStatus(board), board);
        var reserved = proposal.Commands.Where(command => command.ReservedAt is not null).ToArray();
        var versions = reserved.Select(command => board.Panels.SingleOrDefault(panel => panel.Number == command.PanelNumber)?
            .Versions?.SingleOrDefault(version => version.Id == command.Id.ToString("D"))).ToArray();
        if (versions.Any(version => version is null))
            return new(proposal, "DispatchUnconfirmed", board, "A reserved attempt has no confirmed result. No resend is allowed.");
        if (versions.Any(version => version!.Status is PanelGenerationStatus.Pending or PanelGenerationStatus.Processing))
            return new(proposal, board.Status == GenerationStatus.Processing ? "Running" : "Queued", board);
        if (proposal.Commands.Any(command => command.ReservedAt is null))
        {
            if (proposal.InputVersion != InputVersion(project))
                return new(proposal, "Stale", board, "generation_proposal_stale");
            if (board.Revision != proposal.Commands.First(command => command.ReservedAt is null).ExpectedRevision)
                return new(proposal, "Stale", board, "generation_board_changed");
            return new(proposal, "AwaitingNextPanel", board);
        }
        var failed = versions.Count(version => version!.Status == PanelGenerationStatus.Failed);
        return new(proposal, failed == 0 ? "Completed" : failed == versions.Length ? "Failed" : "PartiallyFailed", board);
    }

    private static StudioGenerationStatus BookStatus(ProjectDocument project, StudioGenerationProposal proposal)
    {
        var current = proposal.InputVersion == BookInputVersion(project);
        if (proposal.ConfirmedAt is null)
            return new(proposal, current ? proposal.State : "Stale", null);
        if (proposal.ChapterIds is not { Length: > 0 } ids || project.BookPlan is not { } plan)
            return new(proposal, "DispatchUnconfirmed", null, "No correlated book operation is confirmed. No operation will be replayed.");
        var chapters = ids.Select(id => plan.Chapters.SingleOrDefault(chapter => chapter.Id == id)).ToArray();
        if (chapters.Any(chapter => chapter is null))
            return new(proposal, "Stale", null, "book_chapter_changed");
        var traces = chapters.Select(chapter => (proposal.Scope == "book_prose" ? chapter!.ProseTraces : chapter!.ImageTraces)
            .Where(item => item.RunId == proposal.Id.ToString("N") ||
                item.RunId is null && item.RequestId == proposal.Id.ToString("N")).ToArray()).ToArray();
        if (traces.Any(items => items.Length != 1 || items[0].Status is not ("started" or "completed" or "failed" or "canceled")))
            return new(proposal, "DispatchUnconfirmed", null, "No exact book attempt outcome is confirmed. No operation will be replayed.");
        var outcomes = traces.Select(items => items[0].Status).ToArray();
        var completed = outcomes.Count(status => status == "completed");
        var failed = outcomes.Count(status => status == "failed");
        var state = outcomes.Contains("started") ? "Running" : completed == outcomes.Length ? "Completed" :
            completed > 0 ? "PartiallyFailed" : failed > 0 ? "Failed" : "Canceled";
        return new(proposal, state, null, Completed: completed, Failed: failed);
    }

    private void EnsureBookEligible(ProjectDocument project, string scope, string[] ids)
    {
        if (project.BookPlan is not { Status: GenerationStatus.Completed } plan ||
            BookImageGenerationLease.IsActive(project, clock.GetUtcNow()))
            throw new StudioConflictException("book_not_ready");
        if (plan.Chapters.Any(chapter => chapter.ProseStatus == GenerationStatus.Processing))
            throw new StudioConflictException("chapter_prose_active");
        if (ids.Length == 0 || ids.Any(id => plan.Chapters.All(chapter => chapter.Id != id)))
            throw new StudioConflictException("book_chapter_changed");
        var selected = plan.Chapters.Where(chapter => ids.Contains(chapter.Id, StringComparer.Ordinal)).ToArray();
        if (selected.Any(chapter => chapter.ImageStatus == GenerationStatus.Processing))
            throw new StudioConflictException("chapter_image_active");
        if (scope == "book_remaining" && selected.Any(chapter => chapter.ImageStatus == GenerationStatus.Completed))
            throw new StudioConflictException("book_remaining_changed");
    }

    public static object JobCard(StudioGenerationStatus status) => new
    {
        generationProposalId = status.Proposal.Id, generationId = status.Proposal.GenerationId,
        status = status.Status, images = status.Proposal.Images,
        completed = status.Proposal.Scope.StartsWith("book_", StringComparison.Ordinal) ? status.Completed :
            status.Proposal.Scope == "board" ? status.Generation?.CompletedPanelCount ?? 0 :
            status.Proposal.Commands.Count(command => status.Generation?.Panels.SelectMany(panel => panel.Versions ?? [])
                .Any(version => version.Id == command.Id.ToString("D") && version.Status == PanelGenerationStatus.Completed) == true),
        failed = status.Proposal.Scope.StartsWith("book_", StringComparison.Ordinal) ? status.Failed :
            status.Proposal.Scope == "board" ? status.Generation?.FailedPanelCount ?? 0 :
            status.Proposal.Commands.Count(command => status.Generation?.Panels.SelectMany(panel => panel.Versions ?? [])
                .Any(version => version.Id == command.Id.ToString("D") && version.Status == PanelGenerationStatus.Failed) == true),
        budget = status.Generation?.Budget ?? status.Proposal.Budget
    };

    private static string BoardStatus(GenerationResponse board) => board.Status switch
    {
        GenerationStatus.Pending => "Queued", GenerationStatus.Processing => "Running",
        GenerationStatus.Canceled => "Canceled",
        _ when board.FailedPanelCount > 0 && board.CompletedPanelCount > 0 => "PartiallyFailed",
        GenerationStatus.Completed => "Completed", _ => "Failed"
    };

    private static void Validate(StudioGenerationRequest request)
    {
        if (request.Scope is not ("board" or "panels" or "book_chapter" or "book_remaining" or "book_prose") ||
            request.PanelIds is not { Length: <= 8 } ||
            request.PanelIds.Any(id => id == Guid.Empty) || request.PanelIds.Distinct().Count() != request.PanelIds.Length ||
            string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 480 ||
            request.Scope == "board" && (request.PanelIds.Length != 0 || request.GenerationId is not null ||
                request.Retry || request.Prompt is not null || request.SourceVersionId is not null) ||
            request.Scope == "panels" && request.PanelIds.Length == 0 ||
            (request.Retry || request.Prompt is not null || request.SourceVersionId is not null) && request.PanelIds.Length != 1 ||
            request.Retry && request.Prompt is not null ||
            request.Prompt is not null && (string.IsNullOrWhiteSpace(request.Prompt) || request.Prompt.Trim().Length > 4000) ||
            !request.Retry && request.SourceVersionId is not null)
            throw new ArgumentException("Choose a whole board or one to eight distinct saved panels with a reason.");
        if (request.Scope is "book_chapter" or "book_prose" &&
                (request.PanelIds.Length != 0 || request.ChapterId is not { Length: > 0 and <= 80 } ||
                    request.GenerationId is not null || request.Retry || request.Prompt is not null || request.SourceVersionId is not null) ||
            request.Scope == "book_remaining" && (request.PanelIds.Length != 0 || request.ChapterId is not null ||
                request.GenerationId is not null || request.Retry || request.Prompt is not null || request.SourceVersionId is not null))
            throw new ArgumentException("Choose one saved chapter or the exact remaining illustrations.");
    }

    private static void EnsureEditable(GenerationResponse board)
    {
        if (!board.CanEditPanels || board.Status is GenerationStatus.Pending or GenerationStatus.Processing or GenerationStatus.Canceled)
            throw new StudioConflictException("generation_board_not_editable");
    }

    private void CheckBudget(GenerationRunBudget? budget, int count)
    {
        if (budget is null) throw new StudioConflictException("generation_budget_unknown");
        if (budget.StopReason is not null || budget.Deadline <= clock.GetUtcNow() ||
            budget.ReservedAttempts + count > budget.MaxAttempts || budget.ReservedModelCalls + count > budget.MaxModelCalls)
            throw new StudioConflictException("generation_budget_exhausted");
    }

    private static void EnsureBoardInputs(ProjectDocument project, GenerationResponse board, Guid[] ids)
    {
        if (board.Run?.StoryboardApproval is not { } approval ||
            ids.Any(id => !approval.Placements.Any(item => item.PanelId == id)))
            throw new StudioConflictException("generation_provenance_unknown");
        var bible = VisualBibleStorage.Read(project);
        // Panel attempts retain the board's visual references. Never imply that a changed look/cast was refreshed.
        if ((board.Run.VisualBible?.Revision ?? 0) != bible.Revision ||
            board.Characters.Any(character => !project.Characters.Any(current => current.Id == character.Id &&
                current.Name == character.Name && current.References.Select(item => item.Id).Order()
                    .SequenceEqual(character.References.Select(item => item.ReferenceId).Order()))))
            throw new StudioConflictException("generation_visual_inputs_changed_create_board");
        var panels = ComicScriptStorage.Read(project)!.Scenes.SelectMany(scene => scene.Panels).ToArray();
        foreach (var id in ids)
        {
            var number = approval.Placements.OrderBy(item => item.Slot).Select((item, index) => (item.PanelId, Number: index + 1))
                .Single(item => item.PanelId == id).Number;
            var panel = panels.Single(item => item.Id == id);
            if (!panel.Characters.Select(item => item.CharacterId).Order()
                .SequenceEqual(board.Panels.Single(item => item.Number == number).CharacterIds.Order()))
                throw new StudioConflictException("generation_visual_inputs_changed_create_board");
        }
    }

    private static string Prompt(ComicScriptPanel panel, ComicStoryboardPlacement placement)
    {
        var visual = ComicStoryboardService.GetVisualSource(panel).Text;
        if (string.IsNullOrWhiteSpace(visual)) throw new ArgumentException("Each panel needs a saved visual description.");
        var prompt = string.Join("\n", new[] { visual, panel.Framing, placement.FramingNotes,
            "Create artwork only. Do not draw dialogue, lettering, captions, speech bubbles, or other text." }
            .Where(text => !string.IsNullOrWhiteSpace(text)));
        return prompt.Length <= 4000 ? prompt : throw new ArgumentException("The saved panel prompt exceeds 4000 characters.");
    }

    private static string InputVersion(ProjectDocument project)
    {
        var draft = ComicStoryboardService.Read(project)?.Draft;
        return StudioChangeData.Hash(new { project.Title, project.Context, project.ComicScriptJson,
            project.VisualBibleJson, project.ComicContinuityJson, project.Characters,
            Storyboard = draft is null ? null : draft with { Approval = null, SubmittedApprovalId = null } });
    }

    private static string BookInputVersion(ProjectDocument project) => StudioChangeData.Hash(new
    {
        project.Title, project.Context, project.SourceIdea,
        Plan = project.BookPlan is null ? null : new
        {
            project.BookPlan.Revision,
            Chapters = project.BookPlan.Chapters.Select(chapter => new
            {
                chapter.Id, chapter.Number, chapter.Title, chapter.Summary, chapter.CharacterEvents, chapter.Continuity,
                chapter.Prose, chapter.ImagePrompt, chapter.CharacterIds, chapter.ImageBlobName
            })
        },
        Characters = project.Characters.Select(character => new
        {
            character.Id, character.Name, References = character.References.Select(reference => reference.Id)
        })
    });

    private async Task EnsureCurrentAsync(ProjectDocument project, StudioGenerationProposal proposal, CancellationToken token)
    {
        if (proposal.InputVersion == CurrentInputVersion(project)) return;
        Replace(project, proposal with { State = "Stale" });
        await SaveAsync(project, token);
        throw new StudioConflictException("generation_proposal_stale");
    }

    private static string CurrentInputVersion(ProjectDocument project) =>
        project.Type == ProjectType.Book ? BookInputVersion(project) : InputVersion(project);

    private async Task<ProjectDocument> FindAsync(StudioSessionContext context, CancellationToken token)
    {
        var project = await store.FindAsync(context.OwnerId, context.ProjectId, token) ?? throw new StudioNotFoundException();
        context.EnsureProject(project);
        return project;
    }

    private async Task SaveAsync(ProjectDocument project, CancellationToken token)
    {
        try { await store.SaveAsync(project, token); }
        catch (DbUpdateConcurrencyException) { store.Discard(); throw new StudioConflictException("generation_changed"); }
    }

    private static StudioGenerationProposal Find(ProjectDocument project, Guid id) =>
        ReadJournal(project).SingleOrDefault(item => item.Id == id) ?? throw new StudioNotFoundException();

    private static void Replace(ProjectDocument project, StudioGenerationProposal proposal) =>
        Stage(project, ReadJournal(project).Select(item => item.Id == proposal.Id ? proposal : item).ToArray());

    internal static IReadOnlyList<StudioGenerationProposal> ReadJournal(ProjectDocument project)
    {
        if (project.StudioGenerationJournalJson is not { } json) return [];
        if (Encoding.UTF8.GetByteCount(json) > 256 * 1024) throw new InvalidDataException("Generation journal exceeds its limit.");
        var saved = JsonSerializer.Deserialize<StudioGenerationJournal>(json, JsonSerializerOptions.Web);
        if (saved is not { SchemaVersion: 1, Proposals.Count: <= 64 } ||
            saved.Proposals.Any(item => !Valid(item, project.Id)) ||
            saved.Proposals.Select(item => item.Id).Distinct().Count() != saved.Proposals.Count)
            throw new InvalidDataException("Generation journal is invalid.");
        return saved.Proposals;
    }

    private static void Stage(ProjectDocument project, IReadOnlyList<StudioGenerationProposal> journal)
    {
        if (journal.Any(item => !Valid(item, project.Id))) throw new ArgumentException("The generation proposal is invalid.");
        var json = JsonSerializer.Serialize(new StudioGenerationJournal(1, journal), JsonSerializerOptions.Web);
        // Leave space for every consent/dispatch timestamp; never evict a recovery association.
        if (journal.Count > 64 || Encoding.UTF8.GetByteCount(json) + journal.Count * 1024 > 256 * 1024)
            throw new StudioConflictException("generation_journal_full");
        project.StudioGenerationJournalJson = json;
    }

    private static bool Valid(StudioGenerationProposal? item, string projectId)
    {
        if (item is null || item.Id == Guid.Empty || item.ProjectId.ToString("D") != projectId ||
            item.Risk != ChangeRisk.Paid || item.InputVersion is not { Length: 64 } ||
            item.Reason is not { Length: > 0 and <= 480 } ||
            item.Scope is not ("board" or "panels" or "book_chapter" or "book_remaining" or "book_prose") ||
            item.PanelIds is not { Length: <= 8 } || item.PanelIds.Any(id => id == Guid.Empty) ||
            item.PanelIds.Distinct().Count() != item.PanelIds.Length ||
            item.Commands is not { Count: <= 8 } || item.Commands.Any(command => command is null) ||
            item.State is not ("Proposed" or "Confirmed" or "Stale") ||
            item.State == "Proposed" && item.ConfirmedAt is not null ||
            item.State == "Confirmed" && item.ConfirmedAt is null)
            return false;
        if (item.Scope is "book_chapter" or "book_remaining" or "book_prose")
            return item.GenerationId == Guid.Empty && item.PanelIds.Length == 0 && item.VisualSelection is null &&
                item.Expected is { Script: null, VisualBible: null, Storyboard: null, BookPlan: >= 0 } &&
                item.BoardRevision is null && item.Commands.Count == 0 && item.Budget is null &&
                item.ChapterIds is { Length: > 0 and <= 30 } &&
                item.ChapterIds.Distinct(StringComparer.Ordinal).Count() == item.ChapterIds.Length &&
                item.Images == item.ChapterIds.Length &&
                (item.Scope == "book_remaining"
                    ? item.ChapterId is null
                    : item.ChapterId is { Length: > 0 and <= 80 } && item.ChapterIds.Length == 1 &&
                        item.ChapterIds[0] == item.ChapterId);
        if (item.GenerationId == Guid.Empty || item.ChapterId is not null || item.ChapterIds is not null ||
            item.PanelIds.Length is < 1 or > 8 || item.Images != item.PanelIds.Length ||
            item.Expected is not { Script: > 0, VisualBible: >= 0, Storyboard: > 0, BookPlan: null })
            return false;
        if (item.Scope == "board") return item.Commands.Count == 0 && item.BoardRevision is null &&
            StudioVisualSelection.WellFormed(item.VisualSelection, item.PanelIds);
        if (item.VisualSelection is not null) return false;
        return item.BoardRevision is >= 0 && item.Commands.Count == item.Images &&
            item.Commands.Select(command => command.Id).Distinct().Count() == item.Commands.Count &&
            item.Commands.Select(command => command.PanelNumber).Distinct().Count() == item.Commands.Count &&
            !item.Commands.SkipWhile(command => command.ReservedAt is not null).Any(command => command.ReservedAt is not null) &&
            item.Commands.Select((command, index) => command is not null && command.Id != Guid.Empty &&
                command.PanelNumber is >= 1 and <= 8 && command.ExpectedRevision == item.BoardRevision + index &&
                (item.ConfirmedAt is not null || command.ReservedAt is null) &&
                (command.Retry ? command.Prompt is null :
                    !string.IsNullOrWhiteSpace(command.Prompt) && command.Prompt.Length <= 4000 && command.SourceVersionId is null))
                .All(valid => valid);
    }
}
