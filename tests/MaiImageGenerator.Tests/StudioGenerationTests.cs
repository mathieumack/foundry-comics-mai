using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Tests;

public sealed class StudioGenerationTests
{
    [Theory]
    [InlineData("approve_storyboard")]
    [InlineData("select_panel_version")]
    [InlineData("confirm_generation")]
    [InlineData("generate_board")]
    public void ModelHasNoApprovalSelectionOrExecutionIntent(string name)
    {
        Assert.DoesNotContain(StudioIntentRegistry.All, item => item.Name == name);
        Assert.Throws<StudioProtocolException>(() => StudioIntentParser.Parse(
            JsonSerializer.Serialize(new { kind = "intent", name, arguments = new { } })));
    }

    [Theory]
    [InlineData("""{"scope":"board","panelIds":[],"reason":"Now","confirmed":true}""")]
    [InlineData("""{"scope":"board","panelIds":[],"reason":"Now","ownerId":"other"}""")]
    [InlineData("""{"scope":"board","panelIds":[],"reason":"Now","expectedRevision":1}""")]
    [InlineData("""{"scope":"panels","panelIds":[],"reason":"Now"}""")]
    [InlineData("""{"scope":"panels","panelIds":["other"],"reason":"Now"}""")]
    [InlineData("""{"scope":"board","panelIds":[],"reason":"Now","reason":"Duplicate"}""")]
    public void GenerationIntentRejectsAuthorityAndInvalidScopes(string arguments) =>
        Assert.Throws<StudioProtocolException>(() => StudioIntentParser.Parse(
            "{\"kind\":\"intent\",\"name\":\"request_generation\",\"arguments\":" + arguments + "}"));

    [Fact]
    public async Task GenerateItNowOnlyProposesAndRestoresExactReservationAfterLostTurnResult()
    {
        var memory = new Memory();
        var model = new Model();
        var request = new StudioTurnRequest(Guid.NewGuid(), "Generate it now");
        memory.LoseProposalResult = true;
        var turns = Turns(memory, model);
        await Assert.ThrowsAsync<StudioConflictException>(() =>
            turns.RunAsync(memory.Context, request, (_, _) => Task.CompletedTask, default));
        Assert.Equal(1, model.Calls);
        Assert.Equal(0, memory.Gateway.Starts);
        var proposal = Assert.Single(StudioGenerationService.ReadJournal(memory.Project));
        Assert.Equal(ChangeRisk.Paid, proposal.Risk);
        Assert.Null(proposal.ConfirmedAt);
        Assert.Null(ComicStoryboardService.Read(memory.Project)!.Draft!.Approval);
        memory.LoseProposalResult = false;
        var writes = memory.Writes;
        var restored = await Turns(memory, model).ReadAsync(memory.Context, default);
        var result = restored.Turns.Single().Events.Single(item => item.Type == "generation.proposed");
        Assert.Equal(proposal.Id, result.Data.GetProperty("proposalId").GetGuid());
        var job = restored.Turns.Single().Events.Single(item => item.Type == "job.updated");
        Assert.Equal("Proposed", job.Data.GetProperty("status").GetString());
        Assert.Equal(writes, memory.Writes);
        Assert.Equal(0, memory.Gateway.Starts);
        await Turns(memory, model).RunAsync(memory.Context, request, (_, _) => Task.CompletedTask, default);
        Assert.Equal(1, model.Calls);
        Assert.Equal(0, memory.Gateway.Starts);
    }

    [Fact]
    public async Task ConfirmationPersistsExactJobBeforeSideEffectsAndRetriesObserveOnly()
    {
        var memory = new Memory();
        var proposal = await ProposeBoard(memory);
        Assert.Equal(2, proposal.Images);
        Assert.Equal(0, memory.Gateway.Starts);
        await Task.WhenAll(memory.Service().ConfirmAsync(memory.Context, proposal.Id, default),
            memory.Service().ConfirmAsync(memory.Context, proposal.Id, default));
        var response = await memory.Service().ConfirmAsync(memory.Context, proposal.Id, default);
        Assert.Equal("Queued", response.Status);
        Assert.Equal(proposal.GenerationId, response.Generation!.GenerationId);
        Assert.Equal(1, memory.Gateway.Starts);
        var writes = memory.Writes;
        await memory.Service().ReadAsync(memory.Context, default);
        Assert.Equal(writes, memory.Writes);
    }

    [Theory]
    [InlineData("book_prose", "chapter-1")]
    [InlineData("book_chapter", "chapter-2")]
    [InlineData("book_remaining", null)]
    public async Task BookGenerationProposalsUseExactSavedScopeAndConfirmedBookServiceCorrelation(
        string scope, string? chapterId)
    {
        var memory = new Memory();
        memory.UseBook();
        var service = memory.Service();
        var proposal = await service.ProposeAsync(memory.Context,
            new(scope, [], "The author requested this book operation.", ChapterId: chapterId), Guid.NewGuid(), default);
        var expectedChapterIds = scope == "book_remaining" ? new[] { "chapter-1", "chapter-2" } : [chapterId!];

        Assert.Equal(ChangeRisk.Paid, proposal.Risk);
        Assert.Equal(5, proposal.Expected.BookPlan);
        Assert.Equal(expectedChapterIds, proposal.ChapterIds);
        Assert.Equal(chapterId, proposal.ChapterId);
        Assert.Empty(memory.BookService.Calls);

        var status = await service.ConfirmAsync(memory.Context, proposal.Id, default);
        Assert.Equal("Completed", status.Status);
        var call = Assert.Single(memory.BookService.Calls);
        Assert.Equal(scope, call.Scope);
        Assert.Equal(expectedChapterIds, call.ChapterIds);
        Assert.Equal(proposal.Id, call.RequestId);

        var writes = memory.Writes;
        Assert.Equal("Completed", (await service.ConfirmAsync(memory.Context, proposal.Id, default)).Status);
        Assert.Equal("Completed", Assert.Single(await service.ReadAsync(memory.Context, default)).Status);
        Assert.Single(memory.BookService.Calls);
        Assert.Equal(writes, memory.Writes);
    }

    [Fact]
    public async Task BookOperationOutcomeCannotFollowLaterWorkOnTheSameChapter()
    {
        var memory = new Memory();
        memory.UseBook();
        var service = memory.Service();
        var proposal = await service.ProposeAsync(memory.Context,
            new("book_prose", [], "Rewrite chapter one more darkly.", ChapterId: "chapter-1"), Guid.NewGuid(), default);
        await service.ConfirmAsync(memory.Context, proposal.Id, default);
        memory.Edit(project =>
        {
            var chapter = project.BookPlan!.Chapters[0];
            var trace = chapter.ProseTraces.Single();
            trace.RunId = proposal.Id.ToString("N");
            trace.RequestId = "provider-request-id";
            trace.Status = "completed";
            chapter.ProseStatus = GenerationStatus.Processing;
            chapter.ProseTraces.Add(new() { Operation = "chapter-prose", RunId = Guid.NewGuid().ToString("N"), Status = "started" });
        });
        var first = Assert.Single(await service.ReadAsync(memory.Context, default));
        Assert.Equal("Completed", first.Status);
        memory.Edit(project => project.BookPlan!.Chapters[0].ProseStatus = GenerationStatus.Failed);
        Assert.Equal("Completed", (await service.ConfirmAsync(memory.Context, proposal.Id, default)).Status);
        Assert.Single(memory.BookService.Calls);
    }

    [Theory]
    [InlineData("completed", "Completed")]
    [InlineData("failed", "Failed")]
    [InlineData("canceled", "Canceled")]
    [InlineData("started", "Running")]
    [InlineData("unknown", "DispatchUnconfirmed")]
    public async Task BookImageStatusUsesOnlyTheCorrelatedTraceOutcome(string outcome, string expected)
    {
        var memory = new Memory();
        memory.UseBook();
        var service = memory.Service();
        var proposal = await service.ProposeAsync(memory.Context,
            new("book_chapter", [], "Illustrate chapter one.", ChapterId: "chapter-1"), Guid.NewGuid(), default);
        await service.ConfirmAsync(memory.Context, proposal.Id, default);
        memory.Edit(project =>
        {
            var chapter = project.BookPlan!.Chapters[0];
            var trace = chapter.ImageTraces.Single();
            trace.RunId = proposal.Id.ToString("N");
            trace.RequestId = "provider-image-id";
            trace.Status = outcome;
            chapter.ImageStatus = GenerationStatus.Failed;
            chapter.ImageTraces.Add(new() { RunId = Guid.NewGuid().ToString("N"), Status = "failed" });
        });
        Assert.Equal(expected, Assert.Single(await service.ReadAsync(memory.Context, default)).Status);
        Assert.Single(memory.BookService.Calls);
    }

    [Theory]
    [InlineData("book_prose")]
    [InlineData("book_chapter")]
    [InlineData("book_remaining")]
    public async Task BookConfirmationRechecksExecutionEligibilityBeforePersistingConsent(string scope)
    {
        var memory = new Memory();
        memory.UseBook();
        var service = memory.Service();
        var proposal = await service.ProposeAsync(memory.Context,
            new(scope, [], "Author request.", ChapterId: scope == "book_remaining" ? null : "chapter-1"), Guid.NewGuid(), default);
        memory.Edit(project => project.BookPlan!.Chapters[0].ProseStatus = GenerationStatus.Processing);
        await Assert.ThrowsAsync<StudioConflictException>(() => service.ConfirmAsync(memory.Context, proposal.Id, default));
        Assert.Null(Assert.Single(StudioGenerationService.ReadJournal(memory.Project)).ConfirmedAt);
        Assert.Empty(memory.BookService.Calls);
    }

    [Fact]
    public async Task BookGenerationProposal_BlocksWhenSavedChapterInputsChangeBeforeConfirmation()
    {
        var memory = new Memory();
        memory.UseBook();
        var service = memory.Service();
        var proposal = await service.ProposeAsync(memory.Context,
            new("book_chapter", [], "Illustrate the saved chapter.", ChapterId: "chapter-1"), Guid.NewGuid(), default);
        memory.Edit(project => project.BookPlan!.Chapters[0].Summary = "A changed chapter.");

        var error = await Assert.ThrowsAsync<StudioConflictException>(() =>
            service.ConfirmAsync(memory.Context, proposal.Id, default));

        Assert.Equal("generation_proposal_stale", error.Message);
        Assert.Empty(memory.BookService.Calls);
        Assert.Equal("Stale", Assert.Single(StudioGenerationService.ReadJournal(memory.Project)).State);
    }

    [Theory]
    [InlineData("script")]
    [InlineData("bible")]
    [InlineData("storyboard")]
    [InlineData("character")]
    [InlineData("continuity")]
    public async Task StaleBoundInputsBlockWithoutApprovalOrGeneration(string changed)
    {
        var memory = new Memory();
        var proposal = await ProposeBoard(memory);
        memory.Edit(project =>
        {
            switch (changed)
            {
                case "script": project.ComicScriptJson = project.ComicScriptJson!.Replace("A seed glows.", "A seed fades."); break;
                case "bible": project.VisualBibleJson = JsonSerializer.Serialize(new VisualBible(1, 1, []), JsonSerializerOptions.Web); break;
                case "storyboard":
                    var draft = ComicStoryboardService.Read(project)!.Draft!;
                    project.ComicStoryboardJson = JsonSerializer.Serialize(draft with { Revision = 2 }, JsonSerializerOptions.Web); break;
                case "character": project.Characters.Add(new() { Id = "eli", Name = "Eli" }); break;
                default: project.ComicContinuityJson = "{}"; break;
            }
        });
        var conflict = await Assert.ThrowsAsync<StudioConflictException>(() =>
            memory.Service().ConfirmAsync(memory.Context, proposal.Id, default));
        Assert.Equal("generation_proposal_stale", conflict.Message);
        Assert.Equal(0, memory.Gateway.Starts);
        Assert.Null(ComicStoryboardService.Read(memory.Project)!.Draft!.Approval);
        Assert.Equal("Stale", Assert.Single(await memory.Service().ReadAsync(memory.Context, default)).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UncertainDispatchNeverReplaysAndReadsOnlyKnownCorrelation(bool boardPersisted)
    {
        var memory = new Memory();
        var proposal = await ProposeBoard(memory);
        memory.Gateway.FailDispatch = true;
        memory.Gateway.PersistBeforeFailure = boardPersisted;
        await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().ConfirmAsync(memory.Context, proposal.Id, default));
        for (var index = 0; index < 3; index++)
        {
            var status = await memory.Service().ConfirmAsync(memory.Context, proposal.Id, default);
            Assert.Equal(boardPersisted ? "Queued" : "DispatchUnconfirmed", status.Status);
            await memory.Service().AdvanceAsync(memory.Context, proposal.Id, default);
            await memory.Service().ReadAsync(memory.Context, default);
        }
        Assert.Equal(1, memory.Gateway.Starts);
        Assert.NotNull(Assert.Single(StudioGenerationService.ReadJournal(memory.Project)).ConfirmedAt);
    }

    [Fact]
    public async Task ReservationEtagConflictPreventsEverySideEffect()
    {
        var memory = new Memory();
        var proposal = await ProposeBoard(memory);
        memory.FailSave = true;
        await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().ConfirmAsync(memory.Context, proposal.Id, default));
        Assert.Equal(0, memory.Gateway.Starts);
        Assert.Null(Assert.Single(StudioGenerationService.ReadJournal(memory.Project)).ConfirmedAt);
    }

    [Theory]
    [InlineData("schema")]
    [InlineData("correlation")]
    [InlineData("command")]
    public async Task InvalidDurableJournalCannotDispatchOrBeRepairedByReads(string invalid)
    {
        var memory = new Memory();
        memory.Gateway.AddBoard();
        var proposal = await memory.Service().ProposeAsync(memory.Context,
            new("panels", [memory.PanelIds[0]], "New candidate"), Guid.NewGuid(), default);
        memory.Edit(project =>
        {
            var journal = JsonNode.Parse(project.StudioGenerationJournalJson!)!;
            if (invalid == "schema") journal["schemaVersion"] = 2;
            else if (invalid == "correlation") journal["proposals"]![0]!["commands"]![0]!["id"] = Guid.Empty;
            else journal["proposals"]![0]!["commands"]![0] = null;
            project.StudioGenerationJournalJson = journal.ToJsonString();
        });
        var writes = memory.Writes;

        await Assert.ThrowsAsync<InvalidDataException>(() => memory.Service().ReadAsync(memory.Context, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => memory.Service().ConfirmAsync(memory.Context, proposal.Id, default));

        Assert.Equal(writes, memory.Writes);
        Assert.Equal(0, memory.Gateway.Starts);
    }

    [Fact]
    public async Task PanelBatchIsConsentBoundSequentialAndPreservesSuccessesWithoutSelection()
    {
        var memory = new Memory();
        memory.Gateway.AddBoard();
        var ids = memory.PanelIds;
        var proposal = await memory.Service().ProposeAsync(memory.Context, new("panels", ids, "New candidates"),
            Guid.NewGuid(), default);
        Assert.Equal(0, memory.Gateway.Starts);
        await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().AdvanceAsync(memory.Context, proposal.Id, default));
        await memory.Service().ConfirmAsync(memory.Context, proposal.Id, default);
        Assert.Equal(1, memory.Gateway.Starts);
        Assert.All(proposal.Commands, command => Assert.NotEqual(Guid.Empty, command.Id));
        await memory.Service().AdvanceAsync(memory.Context, proposal.Id, default);
        Assert.Equal(1, memory.Gateway.Starts);
        memory.Gateway.Finish(proposal.Commands[0], success: true);
        var writes = memory.Writes;
        var observed = Assert.Single(await memory.Service().ReadAsync(memory.Context, default));
        Assert.Equal("AwaitingNextPanel", observed.Status);
        Assert.Equal(writes, memory.Writes);
        await memory.Service().ConfirmAsync(memory.Context, proposal.Id, default);
        Assert.Equal(1, memory.Gateway.Starts);
        await Task.WhenAll(memory.Service().AdvanceAsync(memory.Context, proposal.Id, default),
            memory.Service().AdvanceAsync(memory.Context, proposal.Id, default));
        Assert.Equal(2, memory.Gateway.Starts);
        memory.Gateway.Finish(proposal.Commands[1], success: false);
        var completed = Assert.Single(await memory.Service().ReadAsync(memory.Context, default));
        Assert.Equal("PartiallyFailed", completed.Status);
        Assert.Contains(completed.Generation!.Panels[0].Versions!, version => version.Status == PanelGenerationStatus.Completed);
        Assert.All(completed.Generation.Panels, panel => Assert.Null(panel.SelectedVersionId));
        await memory.Service().AdvanceAsync(memory.Context, proposal.Id, default);
        Assert.Equal(2, memory.Gateway.Starts);
    }

    [Fact]
    public async Task BoardRevisionChangeBetweenBatchStepsBlocksRatherThanRebases()
    {
        var memory = new Memory();
        memory.Gateway.AddBoard();
        var proposal = await memory.Service().ProposeAsync(memory.Context,
            new("panels", memory.PanelIds, "New candidates"), Guid.NewGuid(), default);
        await memory.Service().ConfirmAsync(memory.Context, proposal.Id, default);
        memory.Gateway.Finish(proposal.Commands[0], true);
        memory.Gateway.Board = memory.Gateway.Board! with { Revision = 100 };
        var conflict = await Assert.ThrowsAsync<StudioConflictException>(() =>
            memory.Service().AdvanceAsync(memory.Context, proposal.Id, default));
        Assert.Equal("generation_board_changed", conflict.Message);
        Assert.Equal(1, memory.Gateway.Starts);
    }

    [Fact]
    public async Task MissingReservedPanelAttemptCannotBeRedispatchedOrSkipped()
    {
        var memory = new Memory();
        memory.Gateway.AddBoard();
        var proposal = await memory.Service().ProposeAsync(memory.Context,
            new("panels", memory.PanelIds, "New candidates"), Guid.NewGuid(), default);
        memory.Gateway.FailDispatch = true;
        await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().ConfirmAsync(memory.Context, proposal.Id, default));
        Assert.Equal("DispatchUnconfirmed", (await memory.Service().AdvanceAsync(memory.Context, proposal.Id, default)).Status);
        Assert.Equal(1, memory.Gateway.Starts);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("calls")]
    [InlineData("attempts")]
    [InlineData("stop")]
    [InlineData("unknown")]
    public async Task ExistingBudgetIsNeverResetOrBypassed(string reason)
    {
        var memory = new Memory();
        memory.Gateway.AddBoard();
        var budget = memory.Gateway.Board!.Budget!;
        switch (reason)
        {
            case "expired": budget.Deadline = DateTimeOffset.UtcNow.AddSeconds(-1); break;
            case "calls": budget.ReservedModelCalls = budget.MaxModelCalls; break;
            case "attempts": budget.ReservedAttempts = budget.MaxAttempts; break;
            case "stop": budget.StopReason = "author-cancel"; break;
            default: memory.Gateway.Board = memory.Gateway.Board with { Budget = null }; break;
        }
        await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().ProposeAsync(memory.Context,
            new("panels", [memory.PanelIds[0]], "Retry"), Guid.NewGuid(), default));
        Assert.Equal(0, memory.Gateway.Starts);
    }

    [Fact]
    public async Task FreshBudgetCheckAtConfirmationAndChangedVisualInputsBlock()
    {
        var memory = new Memory();
        memory.Gateway.AddBoard();
        var proposal = await memory.Service().ProposeAsync(memory.Context,
            new("panels", [memory.PanelIds[0]], "New candidate"), Guid.NewGuid(), default);
        memory.Gateway.Board!.Budget!.ReservedAttempts = memory.Gateway.Board.Budget.MaxAttempts;
        await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().ConfirmAsync(memory.Context, proposal.Id, default));
        Assert.Equal(0, memory.Gateway.Starts);
        memory.Edit(project => project.VisualBibleJson = JsonSerializer.Serialize(new VisualBible(1, 1, []), JsonSerializerOptions.Web));
        var error = await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().ProposeAsync(memory.Context,
            new("panels", [memory.PanelIds[0]], "New look"), Guid.NewGuid(), default));
        Assert.Equal("generation_visual_inputs_changed_create_board", error.Message);
    }

    private static readonly Guid[] EntryIds = Enumerable.Range(1, 7)
        .Select(index => new Guid(index, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0])).ToArray();

    // Panel 1 has "eli": three global entries plus three "eli" entries apply (6 > 4). Panel 2 has only the three global ones.
    private static void UseOverLimitBible(Memory memory, int revision = 1) => memory.Edit(project =>
    {
        var script = ComicScriptStorage.Read(project)!;
        if (script.Scenes[0].Panels[0].Characters.Count == 0)
            script.Scenes[0].Panels[0].Characters.Add(new() { CharacterId = "eli" });
        project.ComicScriptJson = JsonSerializer.Serialize(script, JsonSerializerOptions.Web);
        VisualBibleEntry Entry(int number, VisualBibleKind kind, string? character) =>
            new(EntryIds[number - 1], 1, kind, character, $"Entry {number}", "Saved guidance.", null, null, []);
        project.VisualBibleJson = JsonSerializer.Serialize(new VisualBible(1, revision,
        [
            Entry(1, VisualBibleKind.Palette, null), Entry(2, VisualBibleKind.Location, null), Entry(3, VisualBibleKind.Style, null),
            Entry(4, VisualBibleKind.Character, "eli"), Entry(5, VisualBibleKind.Prop, "eli"), Entry(6, VisualBibleKind.Character, "eli"),
            Entry(7, VisualBibleKind.Character, "zed")
        ]), JsonSerializerOptions.Web);
    });

    private static StudioVisualSelectionRequest Pick(Memory memory, int revision, params Guid[] entries) =>
        new(revision, [new(memory.PanelIds[0], entries)]);

    [Fact]
    public async Task MoreThanFourApplicableEntries_AreResolvableByTheAuthorBeforeAnyConsent()
    {
        var memory = new Memory();
        UseOverLimitBible(memory);
        var proposal = await ProposeBoard(memory);
        var pending = Assert.Single(await memory.Service().ReadAsync(memory.Context, default));
        var need = pending.VisualSelection!;
        Assert.Equal(1, need.BibleRevision);
        Assert.Equal(4, need.MaxEntriesPerPanel);
        var panel = Assert.Single(need.Panels);
        Assert.Equal((memory.PanelIds[0], 1), (panel.PanelId, panel.Number));
        Assert.Equal(EntryIds.Take(6).Order(), panel.Options.Select(option => option.Id).Order());
        Assert.Empty(panel.Selected);

        var writes = memory.Writes;
        var error = await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().ConfirmAsync(memory.Context, proposal.Id, default));
        Assert.Equal("visual_selection_required", error.Message);
        Assert.Equal(writes, memory.Writes);
        Assert.Null(StudioGenerationService.ReadJournal(memory.Project).Single().ConfirmedAt);
        Assert.Equal(0, memory.Gateway.Starts);

        var chosen = new[] { EntryIds[0], EntryIds[3], EntryIds[4], EntryIds[5] };
        var saved = await memory.Service().SelectVisualEntriesAsync(memory.Context, proposal.Id, Pick(memory, 1, chosen), default);
        Assert.Equal("Proposed", saved.Status);
        Assert.Equal(chosen.Order(), saved.VisualSelection!.Panels.Single().Selected.Order());
        Assert.Equal(0, memory.Gateway.Starts);
        Assert.Null(StudioGenerationService.ReadJournal(memory.Project).Single().ConfirmedAt);

        var confirmed = await memory.Service().ConfirmAsync(memory.Context, proposal.Id, default);
        Assert.Equal("Queued", confirmed.Status);
        Assert.Equal(1, memory.Gateway.Starts);
        var sent = memory.Gateway.Selections.Single()!;
        Assert.Equal(1, sent.Revision);
        Assert.Equal(chosen.Order(), sent.Panels.Single(item => item.PanelId == memory.PanelIds[0]).EntryIds.Order());
        // The panel under the limit keeps every applicable entry without a choice.
        Assert.Equal(EntryIds.Take(3).Order(), sent.Panels.Single(item => item.PanelId == memory.PanelIds[1]).EntryIds.Order());

        // Consent is final: a late or duplicate save can no longer change the confirmed entries.
        var late = await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().SelectVisualEntriesAsync(
            memory.Context, proposal.Id, Pick(memory, 1, EntryIds[0]), default));
        Assert.Equal("generation_consent_already_recorded", late.Message);
        Assert.Equal(chosen.Order(), StudioGenerationService.ReadJournal(memory.Project).Single().VisualSelection!.Panels.Single().EntryIds.Order());
        await memory.Service().ConfirmAsync(memory.Context, proposal.Id, default);
        Assert.Equal(1, memory.Gateway.Starts);
    }

    [Fact]
    public async Task PanelsWithinTheLimitNeedNoChoiceAndKeepEveryApplicableEntry()
    {
        var memory = new Memory();
        UseOverLimitBible(memory);
        memory.Edit(project =>
        {
            var script = ComicScriptStorage.Read(project)!;
            script.Scenes[0].Panels[0].Characters.Clear();
            project.ComicScriptJson = JsonSerializer.Serialize(script, JsonSerializerOptions.Web);
        });
        var proposal = await ProposeBoard(memory);
        Assert.Null(Assert.Single(await memory.Service().ReadAsync(memory.Context, default)).VisualSelection);
        await memory.Service().ConfirmAsync(memory.Context, proposal.Id, default);
        Assert.All(memory.Gateway.Selections.Single()!.Panels, panel => Assert.Equal(3, panel.EntryIds.Count));
    }

    [Theory]
    [InlineData("too-many")]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("unavailable-for-panel")]
    [InlineData("unknown-entry")]
    [InlineData("panel-within-limit")]
    [InlineData("unknown-panel")]
    [InlineData("missing-panel")]
    [InlineData("repeated-panel")]
    public async Task InvalidVisualSelectionsAreRejectedWithoutChangingTheProposal(string invalid)
    {
        var memory = new Memory();
        UseOverLimitBible(memory);
        var proposal = await ProposeBoard(memory);
        var panel = memory.PanelIds[0];
        var request = invalid switch
        {
            "too-many" => Pick(memory, 1, EntryIds.Take(5).ToArray()),
            "empty" => Pick(memory, 1),
            "duplicate" => Pick(memory, 1, EntryIds[0], EntryIds[0]),
            "unavailable-for-panel" => Pick(memory, 1, EntryIds[0], EntryIds[6]),
            "unknown-entry" => Pick(memory, 1, EntryIds[0], Guid.NewGuid()),
            "panel-within-limit" => new(1, [new(panel, [EntryIds[0]]), new(memory.PanelIds[1], [EntryIds[0]])]),
            "unknown-panel" => new(1, [new(Guid.NewGuid(), [EntryIds[0]])]),
            "missing-panel" => new(1, []),
            _ => new(1, [new(panel, [EntryIds[0]]), new(panel, [EntryIds[1]])])
        };
        var before = memory.Writes;
        await Assert.ThrowsAsync<ArgumentException>(() => memory.Service().SelectVisualEntriesAsync(memory.Context, proposal.Id, request, default));
        Assert.Equal(before, memory.Writes);
        Assert.Null(StudioGenerationService.ReadJournal(memory.Project).Single().VisualSelection);
        Assert.Equal(0, memory.Gateway.Starts);
    }

    [Fact]
    public async Task VisualSelectionIsOwnerScopedBoundToTheBibleRevisionAndBoardOnly()
    {
        var memory = new Memory();
        UseOverLimitBible(memory);
        var proposal = await ProposeBoard(memory);
        var request = Pick(memory, 1, EntryIds[0], EntryIds[3]);
        await Assert.ThrowsAsync<StudioNotFoundException>(() => memory.Service().SelectVisualEntriesAsync(
            StudioSessionContext.FromAuthenticatedRequest("foreign", memory.Context.ProjectId), proposal.Id, request, default));
        await Assert.ThrowsAsync<StudioNotFoundException>(() => memory.Service().SelectVisualEntriesAsync(
            StudioSessionContext.FromAuthenticatedRequest("owner", Guid.NewGuid()), proposal.Id, request, default));
        await Assert.ThrowsAsync<StudioNotFoundException>(() => memory.Service().SelectVisualEntriesAsync(
            memory.Context, Guid.NewGuid(), request, default));
        var stale = await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().SelectVisualEntriesAsync(
            memory.Context, proposal.Id, Pick(memory, 9, EntryIds[0]), default));
        Assert.Equal("generation_proposal_stale", stale.Message);
        Assert.Null(StudioGenerationService.ReadJournal(memory.Project).Single().VisualSelection);

        // Changing the bible after the choice invalidates the whole proposal; it can neither be confirmed nor dispatched.
        await memory.Service().SelectVisualEntriesAsync(memory.Context, proposal.Id, request, default);
        UseOverLimitBible(memory, 2);
        Assert.Equal("Stale", Assert.Single(await memory.Service().ReadAsync(memory.Context, default)).Status);
        var changed = await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().ConfirmAsync(memory.Context, proposal.Id, default));
        Assert.Equal("generation_proposal_stale", changed.Message);
        Assert.Equal(0, memory.Gateway.Starts);
    }

    [Fact]
    public async Task VisualSelectionIsNotAvailableForPanelAttemptsOrBooks()
    {
        var memory = new Memory();
        memory.Gateway.AddBoard();
        var panels = await memory.Service().ProposeAsync(memory.Context, new("panels", [memory.PanelIds[0]], "Again"), Guid.NewGuid(), default);
        var error = await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().SelectVisualEntriesAsync(
            memory.Context, panels.Id, Pick(memory, 1, EntryIds[0]), default));
        Assert.Equal("visual_selection_not_applicable", error.Message);

        var book = new Memory();
        book.UseBook();
        var chapter = await book.Service().ProposeAsync(book.Context, new("book_chapter", [], "Illustrate", ChapterId: "chapter-1"), Guid.NewGuid(), default);
        await Assert.ThrowsAsync<StudioConflictException>(() => book.Service().SelectVisualEntriesAsync(
            book.Context, chapter.Id, new(1, []), default));
    }

    [Fact]
    public async Task UnavailableVisualReferencesBlockBeforeConsentInsteadOfStrandingTheProposal()
    {
        var memory = new Memory();
        memory.Edit(project =>
        {
            project.ComicScriptJson = JsonSerializer.Serialize(ComicScriptStorage.Read(project)!, JsonSerializerOptions.Web);
            project.VisualBibleJson = JsonSerializer.Serialize(new VisualBible(1, 1,
                [new(EntryIds[0], 1, VisualBibleKind.Prop, null, "Lantern", "Saved guidance.", null, null, [new("unlinked-upload", "etag")])]),
                JsonSerializerOptions.Web);
        });
        var proposal = await ProposeBoard(memory);
        var error = await Assert.ThrowsAsync<StudioConflictException>(() => memory.Service().ConfirmAsync(memory.Context, proposal.Id, default));
        Assert.Equal("visual_reference_unavailable", error.Message);
        Assert.Null(StudioGenerationService.ReadJournal(memory.Project).Single().ConfirmedAt);
        Assert.Equal(0, memory.Gateway.Starts);
    }

    [Fact]
    public async Task JournalsSavedBeforeVisualSelectionExistedStillLoadAndConfirm()
    {
        var memory = new Memory();
        var proposal = await ProposeBoard(memory);
        memory.Edit(project =>
        {
            var journal = JsonNode.Parse(project.StudioGenerationJournalJson!)!;
            foreach (var item in journal["proposals"]!.AsArray()) item!.AsObject().Remove("visualSelection");
            project.StudioGenerationJournalJson = journal.ToJsonString();
        });
        Assert.Null(Assert.Single(await memory.Service().ReadAsync(memory.Context, default)).Proposal.VisualSelection);
        Assert.Equal("Queued", (await memory.Service().ConfirmAsync(memory.Context, proposal.Id, default)).Status);
    }

    [Fact]
    public async Task VisualSelectionHttpBoundaryRequiresAuthenticationAndRejectsUnknownFields()
    {
        var memory = new Memory();
        UseOverLimitBible(memory);
        var proposal = await ProposeBoard(memory);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(StudioGenerationController).Assembly);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped(_ => memory.Service());
        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new(app.Urls.Single()) };
            var path = $"/api/projects/{memory.Context.ProjectId}/assistant/generation-proposals/{proposal.Id}/visual-selection";
            var request = Pick(memory, 1, EntryIds[0], EntryIds[3]);
            using var anonymous = await http.PutAsJsonAsync(path, request);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            http.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", "owner");
            using var forged = await http.PutAsJsonAsync(path, new { bibleRevision = 1, panels = request.Panels, ownerId = "foreign" });
            Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
            using var invalid = await http.PutAsJsonAsync(path, Pick(memory, 1, EntryIds.Take(5).ToArray()));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            using var saved = await http.PutAsJsonAsync(path, request);
            saved.EnsureSuccessStatusCode();
            Assert.Contains("no-store", saved.Headers.CacheControl!.ToString());
            var status = (await saved.Content.ReadFromJsonAsync<StudioGenerationStatus>())!;
            Assert.Equal([EntryIds[0], EntryIds[3]], status.VisualSelection!.Panels.Single().Selected.Order());
            http.DefaultRequestHeaders.Remove("X-MS-CLIENT-PRINCIPAL-ID");
            http.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", "foreign");
            using var foreign = await http.PutAsJsonAsync(path, request);
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
            Assert.Equal(0, memory.Gateway.Starts);
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task RetryAndReformulationKeepExactAttemptContracts()
    {
        foreach (var retry in new[] { true, false })
        {
            var memory = new Memory();
            memory.Gateway.AddBoard();
            var source = Guid.NewGuid();
            var proposal = await memory.Service().ProposeAsync(memory.Context,
                new("panels", [memory.PanelIds[0]], "Author request", Retry: retry,
                    Prompt: retry ? null : "A safer, revised scene", SourceVersionId: retry ? source : null),
                Guid.NewGuid(), default);
            await memory.Service().ConfirmAsync(memory.Context, proposal.Id, default);
            var command = Assert.Single(memory.Gateway.Dispatched);
            Assert.Equal(retry, command.Retry);
            Assert.Equal(retry ? source : null, command.SourceVersionId);
            Assert.Equal(retry ? null : "A safer, revised scene", command.Prompt);
            Assert.Equal(proposal.Commands[0].Id, command.Id);
            Assert.Equal(proposal.BoardRevision, command.ExpectedRevision);
        }
    }

    [Fact]
    public async Task OwnerProjectAndPanelIsolationBeforePaidWork()
    {
        var memory = new Memory();
        var proposal = await ProposeBoard(memory);
        await Assert.ThrowsAsync<StudioNotFoundException>(() => memory.Service().ConfirmAsync(
            StudioSessionContext.FromAuthenticatedRequest("foreign", memory.Context.ProjectId), proposal.Id, default));
        await Assert.ThrowsAsync<StudioNotFoundException>(() => memory.Service().ConfirmAsync(
            StudioSessionContext.FromAuthenticatedRequest("owner", Guid.NewGuid()), proposal.Id, default));
        await Assert.ThrowsAsync<StudioNotFoundException>(() => memory.Service().ProposeAsync(memory.Context,
            new("panels", [Guid.NewGuid()], "Foreign panel"), Guid.NewGuid(), default));
        Assert.Equal(0, memory.Gateway.Starts);
    }

    [Fact]
    public async Task HttpBoundaryRequiresAuthorAndUsesTheSameIdForRepeatedConfirmation()
    {
        var memory = new Memory();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(StudioGenerationController).Assembly);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped(_ => memory.Service());
        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new(app.Urls.Single()) };
            var path = $"/api/projects/{memory.Context.ProjectId}/assistant";
            using var anonymous = await http.GetAsync(path + "/generation-proposals");
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            http.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", "owner");
            using var forged = await http.PostAsJsonAsync(path + "/generation-proposals",
                new { scope = "board", panelIds = Array.Empty<Guid>(), reason = "Now", ownerId = "foreign" });
            Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
            using var proposed = await http.PostAsJsonAsync(path + "/generation-proposals", new StudioGenerationRequest("board", [], "Create"));
            proposed.EnsureSuccessStatusCode();
            var proposal = (await proposed.Content.ReadFromJsonAsync<StudioGenerationProposal>())!;
            Assert.Equal(0, memory.Gateway.Starts);
            for (var index = 0; index < 2; index++)
            {
                using var confirmed = await http.PostAsync($"{path}/changes/{proposal.Id}/confirm-generation", null);
                confirmed.EnsureSuccessStatusCode();
                Assert.Contains("no-store", confirmed.Headers.CacheControl!.ToString());
            }
            Assert.Equal(1, memory.Gateway.Starts);
            http.DefaultRequestHeaders.Remove("X-MS-CLIENT-PRINCIPAL-ID");
            http.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", "foreign");
            using var foreign = await http.PostAsync($"{path}/changes/{proposal.Id}/confirm-generation", null);
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        }
        finally { await app.StopAsync(); }
    }

    private static Task<StudioGenerationProposal> ProposeBoard(Memory memory) =>
        memory.Service().ProposeAsync(memory.Context, new("board", [], "Create the saved board"), Guid.NewGuid(), default);

    private static StudioTurnService Turns(Memory memory, Model model) =>
        new(memory, model, null!, new(), Options.Create(new StudioOptions()), TimeProvider.System,
            NullLogger<StudioTurnService>.Instance, new(null!, null!, null!), memory.Service());

    private sealed class Model : IStudioTurnModel
    {
        public int Calls;
        public Task<StudioModelResult> CompleteAsync(string material, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new StudioModelResult(
                """{"kind":"intent","name":"request_generation","arguments":{"scope":"board","panelIds":[],"reason":"Author requested images"}}""", 1, 1));
        }
    }

    private sealed class Memory : IStudioChangeJournalStore, IStudioConversationStore
    {
        private readonly object gate = new();
        private ProjectDocument saved;
        private int revision;
        public int Writes;
        public bool FailSave, LoseProposalResult;
        public StudioSessionContext Context { get; }
        public Gateway Gateway { get; }
        public FakeBookOperations BookService { get; private set; } = null!;
        public ProjectDocument Project => Clone(saved);
        public Guid[] PanelIds => ComicScriptStorage.Read(saved)!.Scenes.SelectMany(scene => scene.Panels).Select(panel => panel.Id).ToArray();

        public Memory()
        {
            Context = StudioSessionContext.FromAuthenticatedRequest("owner", Guid.NewGuid());
            var script = new ComicScriptDraft
            {
                Revision = 1, Brief = new() { Format = ComicScriptFormat.Custom, TargetPanelCount = 2 },
                Scenes = [new() { Id = Guid.NewGuid(), Order = 1, Panels =
                [
                    new() { Id = Guid.NewGuid(), Order = 1, VisibleAction = "A seed glows." },
                    new() { Id = Guid.NewGuid(), Order = 2, VisibleAction = "A garden grows." }
                ] }]
            };
            saved = new()
            {
                Id = Context.ProjectId.ToString("D"), OwnerId = Context.OwnerId, Type = ProjectType.Comic, ETag = "0",
                Title = "Synthetic comic", ComicScriptJson = JsonSerializer.Serialize(script, JsonSerializerOptions.Web),
                ComicStoryboardJson = JsonSerializer.Serialize(ComicStoryboardInitializer.Create(script, BoardTemplate.Storyline), JsonSerializerOptions.Web)
            };
            Gateway = new(this);
        }

        public StudioGenerationService Service()
        {
            BookService ??= new(this);
            return new(this, Gateway, Options.Create(new GenerationBudgetOptions()),
                TimeProvider.System, NullLogger<StudioGenerationService>.Instance, BookService);
        }

        public void Edit(Action<ProjectDocument> edit) { var project = Project; edit(project); SaveAsync(project, default).GetAwaiter().GetResult(); }
        public void UseBook() => Edit(project =>
        {
            project.Type = ProjectType.Book;
            project.BookPlan = new()
            {
                Revision = 5,
                Status = GenerationStatus.Completed,
                Chapters = new[] { 1, 2 }.Select(number => new BookChapter
                {
                    Id = $"chapter-{number}", Number = number, Title = $"Chapter {number}",
                    Summary = "Saved summary.", CharacterEvents = "The cast meets.", Continuity = "The story continues.",
                    Prose = $"Saved prose for chapter {number}.", ProseStatus = GenerationStatus.Completed,
                    ImageStatus = GenerationStatus.Pending, CharacterIds = ["eli"]
                }).ToList()
            };
        });
        public Task<ProjectDocument?> FindAsync(string ownerId, Guid projectId, CancellationToken token)
        {
            lock (gate) return Task.FromResult<ProjectDocument?>(ownerId == Context.OwnerId && projectId == Context.ProjectId ? Project : null);
        }
        public Task<ProjectDocument?> FindAsync(StudioSessionContext context, CancellationToken token) =>
            FindAsync(context.OwnerId, context.ProjectId, token);
        public Task SaveAsync(ProjectDocument project, CancellationToken token)
        {
            lock (gate)
            {
                if (FailSave || project.ETag != saved.ETag) throw new DbUpdateConcurrencyException();
                project.ETag = (++revision).ToString();
                saved = Clone(project);
                Writes++;
            }
            return Task.CompletedTask;
        }
        public async Task<bool> TrySaveAsync(StudioSessionContext context, ProjectDocument project, StudioConversation conversation, CancellationToken token)
        {
            context.EnsureProject(project);
            if (LoseProposalResult && conversation.Turns.SelectMany(turn => turn.Events).Any(item => item.Type == "generation.proposed"))
                return false;
            project.StudioConversationJson = JsonSerializer.Serialize(conversation, JsonSerializerOptions.Web);
            await SaveAsync(project, token);
            return true;
        }
        public Task CommitMutationAsync(ProjectDocument project, Func<Task> mutation, Action finalizeJournal) =>
            throw new InvalidOperationException("Paid work must not enter the change engine mutation callback.");
        public void Discard() { }
        private static ProjectDocument Clone(ProjectDocument project) =>
            JsonSerializer.Deserialize<ProjectDocument>(JsonSerializer.Serialize(project, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;

        public sealed class FakeBookOperations(Memory memory) : IBookStudioService
        {
            public sealed record Call(string Scope, string[] ChapterIds, Guid? RequestId);
            public List<Call> Calls { get; } = [];

            public Task<BookPlanResponse> GeneratePlanAsync(ProjectDocument project, int chapterCount, CancellationToken token,
                bool kickoff = false, Guid? requestId = null) => throw new NotSupportedException();
            public Task<BookPlanResponse> UpdatePlanAsync(ProjectDocument project, UpdateBookPlanRequest request,
                CancellationToken token) => throw new NotSupportedException();
            public BookPlanResponse GetPlan(ProjectDocument project) => throw new NotSupportedException();
            public Task<BookPlanResponse> ResendKickoffAsync(ProjectDocument project, CancellationToken token) => throw new NotSupportedException();
            public Task<BookPlanResponse> RetryUnconfirmedKickoffAsync(ProjectDocument project, RetryUnconfirmedBookKickoffRequest request,
                CancellationToken token, Guid? reservedRequestId = null) => throw new NotSupportedException();
            public Task<BookPlanResponse> GenerateProseAsync(ProjectDocument project, string chapterId, CancellationToken token,
                Guid? requestId = null, string? rewriteGuidance = null) => CompleteAsync(project, "book_prose", [chapterId], requestId, token);
            public Task<BookPlanResponse> GenerateImageAsync(ProjectDocument project, string chapterId, CancellationToken token,
                Guid? requestId = null) => CompleteAsync(project, "book_chapter", [chapterId], requestId, token);
            public Task<BookPlanResponse> GenerateRemainingImagesAsync(ProjectDocument project, IReadOnlyList<string> chapterIds,
                CancellationToken token, Guid? requestId = null) =>
                CompleteAsync(project, "book_remaining", chapterIds.ToArray(), requestId, token);
            public IReadOnlyList<string> GetRemainingImageChapterIds(ProjectDocument project) =>
                project.BookPlan!.Chapters.Where(chapter => chapter.ImageBlobName is null &&
                    chapter.ImageStatus != GenerationStatus.Processing).Select(chapter => chapter.Id).ToArray();

            private async Task<BookPlanResponse> CompleteAsync(ProjectDocument project, string scope, string[] chapterIds,
                Guid? requestId, CancellationToken token)
            {
                Calls.Add(new(scope, chapterIds, requestId));
                foreach (var id in chapterIds)
                {
                    var chapter = project.BookPlan!.Chapters.Single(item => item.Id == id);
                    if (scope == "book_prose")
                    {
                        chapter.Prose = "Generated chapter prose.";
                        chapter.ProseStatus = GenerationStatus.Completed;
                        chapter.ProseTraces.Add(new() { Operation = "chapter-prose", RunId = requestId?.ToString("N"), Status = "completed" });
                    }
                    else
                    {
                        chapter.ImageBlobName = $"owners/{project.OwnerId}/books/{project.Id}/{id}.png";
                        chapter.ImageStatus = GenerationStatus.Completed;
                        chapter.ImageTraces.Add(new() { Operation = "chapter-image", RunId = requestId?.ToString("N"), Status = "completed" });
                    }
                }
                await memory.SaveAsync(project, token);
                return new(project.BookPlan!.Status, false, null, []);
            }
        }
    }

    private sealed class Gateway(Memory memory) : IStudioGenerationGateway
    {
        public int Starts;
        public bool FailDispatch, PersistBeforeFailure;
        public GenerationResponse? Board;
        public List<StudioGenerationCommand> Dispatched = [];
        public List<VisualBibleSelection?> Selections = [];
        public Task<GenerationResponse?> ReadAsync(StudioSessionContext context, Guid id, CancellationToken token) =>
            Task.FromResult(Board?.GenerationId == id ? Board : null);
        public Task<IReadOnlyList<GenerationSummaryResponse>> ListAsync(StudioSessionContext context, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<GenerationSummaryResponse>>(Board is null ? [] :
                [new(Board.GenerationId, Board.Title, Board.CreatedAt, Board.Status, null)]);
        public Task StartBoardAsync(StudioSessionContext context, ProjectDocument project, StudioGenerationProposal proposal, CancellationToken token)
        {
            AssertReserved(proposal);
            Starts++;
            Selections.Add(StudioVisualSelection.Resolve(project, ComicStoryboardService.Read(project)!.Draft!, proposal.VisualSelection));
            if (!FailDispatch || PersistBeforeFailure) AddBoard(proposal.GenerationId, GenerationStatus.Pending);
            if (FailDispatch) throw new HttpRequestException("Synthetic lost dispatch acknowledgement");
            return Task.CompletedTask;
        }
        public Task StartPanelAsync(StudioSessionContext context, StudioGenerationProposal proposal, StudioGenerationCommand command, CancellationToken token)
        {
            var saved = AssertReserved(proposal);
            Assert.NotNull(saved.Commands.Single(item => item.Id == command.Id).ReservedAt);
            Starts++;
            Dispatched.Add(command);
            if (FailDispatch) throw new HttpRequestException("Synthetic lost dispatch acknowledgement");
            Board = Board! with
            {
                Revision = Board!.Revision + 1, Status = GenerationStatus.Pending,
                Panels = Board.Panels.Select(panel => panel.Number == command.PanelNumber ? panel with
                {
                    Versions = (panel.Versions ?? []).Append(new(command.Id.ToString("D"), command.Prompt ?? panel.Prompt, null,
                        PanelGenerationStatus.Pending, null, null, [], DateTimeOffset.UtcNow)).ToArray()
                } : panel).ToArray()
            };
            return Task.CompletedTask;
        }
        private StudioGenerationProposal AssertReserved(StudioGenerationProposal proposal)
        {
            var saved = StudioGenerationService.ReadJournal(memory.Project).Single(item => item.Id == proposal.Id);
            Assert.NotNull(saved.ConfirmedAt);
            Assert.Equal(proposal.GenerationId, saved.GenerationId);
            return saved;
        }
        public void Finish(StudioGenerationCommand command, bool success)
        {
            Board = Board! with { Status = GenerationStatus.Completed,
                Panels = Board!.Panels.Select(panel => panel with { Versions = panel.Versions!.Select(version =>
                    version.Id == command.Id.ToString("D") ? version with
                    { Status = success ? PanelGenerationStatus.Completed : PanelGenerationStatus.Failed,
                        ImageUri = success ? new Uri("api/synthetic/image", UriKind.Relative) : null } : version).ToArray() }).ToArray() };
        }
        public void AddBoard(Guid? id = null, GenerationStatus status = GenerationStatus.Completed)
        {
            var project = memory.Project;
            var draft = ComicStoryboardService.Read(project)!.Draft!;
            var approval = new ApprovedComicStoryboard { ApprovalId = Guid.NewGuid(), ScriptRevision = 1, StoryboardRevision = 1,
                Placements = draft.Placements.Select(item => new ApprovedComicPanel(item.SceneId, item.PanelId, item.Slot, 0, 0, 1, 1)).ToList() };
            Board = new(id ?? Guid.NewGuid(), project.Title, null, null, DateTimeOffset.UtcNow, false,
                draft.Template, [], status, 2, 2, [new(1, "One", [], PanelGenerationStatus.Completed, null, null, null, Versions: []),
                    new(2, "Two", [], PanelGenerationStatus.Completed, null, null, null, Versions: [])], null, null,
                Run: new("synthetic", 1, DateTimeOffset.UtcNow, "v1", "v1", new(), [], [], approval),
                CanEditPanels: true, Budget: new GenerationBudgetOptions().Create(DateTimeOffset.UtcNow));
        }
    }
}
