using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Pages;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Radzen;
using Xunit;

namespace MaiImageGenerator.Tests;

public sealed class StudioGenerationRenderingTests
{
    private static readonly Guid ProjectId = Guid.Parse("a1111111-1111-1111-1111-111111111111");
    private static readonly Guid BoardId = Guid.Parse("a2222222-2222-2222-2222-222222222222");
    private static readonly Guid SceneId = Guid.Parse("a3333333-3333-3333-3333-333333333333");
    private static readonly Guid PanelId = Guid.Parse("a4444444-4444-4444-4444-444444444444");
    private static readonly Guid SecondId = Guid.Parse("a5555555-5555-5555-5555-555555555555");
    private static readonly Guid CandidateId = Guid.Parse("a6666666-6666-6666-6666-666666666666");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-28T08:00:00Z");
    private static GenerationRunBudget Budget => new(1, 10, 12, 1, Now.AddDays(1), 3, 4, null, []);

    [Theory]
    [InlineData("board", "Confirmer approuve le storyboard", "2 image(s)")]
    [InlineData("panels", "Votre sélection actuelle est conservée", "Cases : 1, 2")]
    [InlineData("book_prose", "remplace le texte enregistré", "chapter-one")]
    [InlineData("book_chapter", "remplace l’illustration enregistrée", "chapter-one")]
    [InlineData("book_remaining", "chapitres enregistrés dans ce lot", "chapter-two")]
    public async Task GenerationConsent_ExplainsOperationSpecificApprovalReplacementAndTargets(string scope, string consent, string target)
    {
        await using var fixture = new Fixture();
        var status = Status(panels: scope == "panels");
        status = status with { Proposal = status.Proposal with
        {
            Scope = scope, ChapterId = scope == "book_remaining" ? null : "chapter-one",
            ChapterIds = scope == "book_remaining" ? ["chapter-one", "chapter-two"] : ["chapter-one"],
            Expected = status.Proposal.Expected with { BookPlan = 7 }
        } };
        var root = await fixture.RenderCard(status);
        var html = await fixture.Html(root);
        Assert.Contains(consent, html);
        Assert.Contains(target, html);
        Assert.Contains("ne vaut pas approbation éditoriale", html);
        Assert.Contains("ne sont pas une facture", html);
        if (scope.StartsWith("book_", StringComparison.Ordinal))
        {
            Assert.DoesNotContain("une image candidate n'est pas sélectionnée", html);
            Assert.DoesNotContain("Confirmer approuve le storyboard", html);
            Assert.Contains("aucune restauration de version", html);
        }
        else Assert.Contains("une image candidate n'est pas sélectionnée", html);
    }

    [Theory]
    [InlineData("book_prose", "réécriture(s)")]
    [InlineData("book_remaining", "image(s)")]
    public async Task BookGenerationCard_DisplaysAuthoritativeCountsAndRewriteGuidance(string scope, string unit)
    {
        await using var fixture = new Fixture();
        var status = Status("PartiallyFailed") with { Generation = null, Completed = 1, Failed = 1 };
        status = status with { Proposal = status.Proposal with { Scope = scope, ChapterIds = ["chapter-one", "chapter-two"],
            Reason = "Keep the ending; use shorter sentences.", Budget = null } };
        var root = await fixture.RenderCard(status);
        var html = await fixture.Html(root);
        Assert.Contains($"1 terminée(s) · 1 échec(s) / 2 {unit} demandée(s)", html);
        Assert.Contains("Keep the ending; use shorter sentences.", html);
        if (scope == "book_prose")
        {
            Assert.Contains("Consigne de réécriture enregistrée", html);
            Assert.Contains("transmise à la réécriture après votre confirmation", html);
        }
        Assert.DoesNotContain("une image candidate n'est pas sélectionnée", html);
    }

    [Fact]
    public async Task OverLimitVisualEntries_AreChosenAndSavedByTheAuthor_BeforeConfirmationCanStartAnything()
    {
        await using var fixture = new Fixture();
        var need = OverLimitNeed();
        fixture.Api.Statuses.Add(Status() with { VisualSelection = need });
        var root = await fixture.Render();
        var html = await fixture.Html(root);
        Assert.Contains("Choisir les entrées visuelles (1 case(s) concernée(s))", html);
        Assert.Contains("Plus de 4 entrées de la bible visuelle", html);
        Assert.Equal(6, Count(html, "type=\"checkbox\""));
        Assert.Matches(@"disabled[^>]*>Confirmer et lancer</button>", html);
        Assert.Matches(@"disabled[^>]*>Enregistrer le choix des entrées visuelles</button>", html);
        Assert.Empty(fixture.Api.Writes);

        foreach (var option in need.Panels[0].Options)
            await fixture.OnUi(() => fixture.ToggleVisualEntry(need.Panels[0], option.Id));
        html = await fixture.Html(root);
        Assert.Contains("Case 1 · 4 / 4 entrée(s) choisie(s)", html);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, @"<input type=""checkbox""[^>]*disabled").Count); // The two unchosen entries lock at four.
        Assert.Matches(@"disabled[^>]*>Confirmer et lancer</button>", html);
        Assert.Empty(fixture.Api.Writes);

        await fixture.OnUi(() => fixture.SaveVisualSelection(need));
        var write = Assert.Single(fixture.Api.Writes);
        Assert.Equal(HttpMethod.Put, write.Method);
        Assert.EndsWith("/visual-selection", write.Path);
        Assert.Equal(3, write.Body!.Value.GetProperty("bibleRevision").GetInt32());
        var saved = write.Body.Value.GetProperty("panels")[0].GetProperty("entryIds").EnumerateArray().Select(id => id.GetGuid()).ToArray();
        Assert.Equal(need.Panels[0].Options.Take(4).Select(option => option.Id), saved);
        html = await fixture.Html(root);
        Assert.Contains("Choix enregistré : vous pouvez confirmer.", html);
        Assert.DoesNotMatch(@"disabled[^>]*>Confirmer et lancer</button>", html);
        Assert.DoesNotContain(fixture.Api.Writes, item => item.Path.EndsWith("/confirm-generation"));

        await fixture.OnUi(() => fixture.Card.Confirm.InvokeAsync());
        Assert.EndsWith("/confirm-generation", fixture.Api.Writes[^1].Path);
        Assert.Equal(2, fixture.Api.Writes.Count);
    }

    [Fact]
    public async Task RejectedVisualSelection_ShowsAnHonestErrorAndStillBlocksConfirmation()
    {
        await using var fixture = new Fixture { Api = { SelectionRejected = true } };
        var need = OverLimitNeed();
        fixture.Api.Statuses.Add(Status() with { VisualSelection = need });
        var root = await fixture.Render();
        foreach (var option in need.Panels[0].Options.Take(2))
            await fixture.OnUi(() => fixture.ToggleVisualEntry(need.Panels[0], option.Id));
        await fixture.OnUi(() => fixture.SaveVisualSelection(need));

        var html = await fixture.Html(root);
        Assert.Contains("Choix non enregistré. Aucune opération n'a démarré.", html);
        Assert.Contains("choisissez et enregistrez les entrées visuelles", html);
        Assert.Matches(@"disabled[^>]*>Confirmer et lancer</button>", html);
        Assert.DoesNotContain(fixture.Api.Writes, item => item.Path.EndsWith("/confirm-generation"));
    }

    [Fact]
    public async Task PanelsWithinTheLimit_ShowNoVisualSelectionAndConfirmDirectly()
    {
        await using var fixture = new Fixture();
        fixture.Api.Statuses.Add(Status());
        var html = await fixture.Html(await fixture.Render());
        Assert.DoesNotContain("Choisir les entrées visuelles", html);
        Assert.DoesNotMatch(@"disabled[^>]*>Confirmer et lancer</button>", html);
    }

    private static StudioVisualSelectionNeed OverLimitNeed() => new(3, 4,
        [new(PanelId, 1, Enumerable.Range(1, 6).Select(number => new StudioVisualEntryOption(
            Guid.Parse($"b0000000-0000-0000-0000-00000000000{number}"), number % 2 == 0 ? VisualBibleKind.Location : VisualBibleKind.Prop,
            $"Entry {number}")).ToArray(), [])]);

    [Fact]
    public async Task PersistedProposal_IsOnlyIntent_UntilNativeAuthorConfirmation()
    {
        await using var fixture = new Fixture();
        fixture.Api.Statuses.Add(Status());
        var root = await fixture.Render();
        var html = await fixture.Html(root);
        Assert.Contains("Confirmer et lancer", html);
        Assert.Contains("Payant · Proposed", html);
        Assert.Contains("3 / 10 appels réservés", html);
        Assert.Contains("4 / 12 tentatives réservées", html);
        Assert.Contains("ne sont pas une facture", html);
        Assert.Empty(fixture.Api.Writes);
        Assert.Equal(1, Count(html, "aria-live=\"polite\""));
        Assert.DoesNotContain("phase 4", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Préparation</strong>", html); // Generation job.updated has no preparation stage.
        await fixture.OnUi(() => fixture.Card.Confirm.InvokeAsync());
        Assert.Single(fixture.Api.Writes);
        Assert.EndsWith("/confirm-generation", fixture.Api.Writes[0].Path);
        Assert.Null(fixture.Api.Writes[0].Body);
        Assert.Contains("Completed", await fixture.Html(root));
        Assert.Contains("ne vaut pas approbation éditoriale", await fixture.Html(root));
        await fixture.OnUi(() => fixture.Card.Confirm.InvokeAsync()); // Double click / stale handler.
        Assert.Single(fixture.Api.Writes);
    }

    [Theory]
    [InlineData("Queued")]
    [InlineData("Running")]
    [InlineData("PartiallyFailed")]
    [InlineData("Completed")]
    [InlineData("Canceled")]
    public async Task ConversationJobCard_RestoresAndRefreshesCorrelatedGenerationStatusWithoutDispatch(string state)
    {
        await using var fixture = new Fixture();
        fixture.Api.Statuses.Add(Status(state));
        var root = await fixture.Render();
        var html = await fixture.Html(root);
        Assert.Contains(">Illustrations</strong>", html);
        Assert.Contains($"{state} · 2 image(s) demandée(s).", html);
        Assert.DoesNotContain("Préparation</strong>", html);
        Assert.Equal(1, Count(html, "aria-live=\"polite\""));
        fixture.Api.Statuses[0] = fixture.Api.Statuses[0] with { Status = "Completed" };

        await fixture.Call("VerifyGenerationAsync");

        Assert.Contains("Completed · 2 image(s) demandée(s).", await fixture.Html(root));
        Assert.Empty(fixture.Api.Writes);
    }

    [Fact]
    public async Task ConversationReservation_IsNotAConfirmedProposal_AndDoesNotDuplicateItsResult()
    {
        await using var fixture = new Fixture();
        var status = Status();
        var events = new StudioConversationEvent[]
        {
            new(1, "generation.reserved", JsonSerializer.SerializeToElement(new { proposalId = status.Proposal.Id })),
            new(2, "generation.proposed", JsonSerializer.SerializeToElement(new { proposalId = status.Proposal.Id }))
        };
        fixture.Api.Conversation = new(1, [new(Guid.NewGuid(), "Draw this", [], false, Now, Now, events.Take(1).ToArray(), true, false)]);
        var root = await fixture.Render();
        Assert.Contains("aucun résultat de proposition associé n'est confirmé", await fixture.Html(root));
        fixture.Api.Statuses.Add(status);
        fixture.Api.Conversation = fixture.Api.Conversation with
        { Turns = [fixture.Api.Conversation.Turns[0] with { Events = events }] };

        await fixture.Call("RefreshAsync");

        var html = await fixture.Html(root);
        Assert.DoesNotContain("aucun résultat de proposition associé n'est confirmé", html);
        Assert.Equal(1, Count(html, ">Illustrations</strong>"));
        Assert.Contains("Proposed · 2 image(s) demandée(s).", html);
        Assert.Empty(fixture.Api.Writes);
    }

    [Fact]
    public async Task DirectBoardAction_PostsProposalOnly_WithHonestWholeBoardCount()
    {
        await using var fixture = new Fixture();
        var root = await fixture.Render();
        await fixture.Call("ProposeBoardAsync");
        var write = Assert.Single(fixture.Api.Writes);
        Assert.EndsWith("/generation-proposals", write.Path);
        Assert.Equal("board", write.Body!.Value.GetProperty("scope").GetString());
        Assert.Empty(write.Body.Value.GetProperty("panelIds").EnumerateArray());
        Assert.Equal(3, write.Body.Value.EnumerateObject().Count()); // No panel-only inputs on board requests.
        Assert.Contains("Nouvelle planche entière · 2 image(s)", await fixture.Html(root));
        Assert.DoesNotContain(fixture.Api.Writes, item => item.Path.EndsWith("confirm-generation"));
        // A direct author-only proposal is restored without a turn attachment.
        await fixture.Call("RefreshAsync");
        Assert.Single(fixture.Api.Statuses);
        Assert.Single(fixture.Api.Writes);
    }

    [Theory]
    [InlineData("Stale", "Proposition obsolète")]
    [InlineData("DispatchUnconfirmed", "Envoi incertain")]
    public async Task StaleOrUncertainDispatch_OffersVerificationNeverResend(string state, string expected)
    {
        await using var fixture = new Fixture();
        fixture.Api.Statuses.Add(Status(state));
        var root = await fixture.Render();
        Assert.Contains(expected, await fixture.Html(root));
        Assert.DoesNotContain("Confirmer et lancer", await fixture.Html(root));
        await fixture.Call("GenerationCommandAsync", fixture.Api.Statuses[0].Proposal.Id, false);
        await fixture.OnUi(() => fixture.Card.Verify.InvokeAsync());
        Assert.Empty(fixture.Api.Writes);
    }

    [Fact]
    public async Task LostConfirmationResponse_PreservesVerifyOnlyEvenIfReadStillSaysProposed()
    {
        await using var fixture = new Fixture();
        fixture.Api.Statuses.Add(Status());
        fixture.Api.CommandFails = true;
        var root = await fixture.Render();
        await fixture.OnUi(() => fixture.Card.Confirm.InvokeAsync());
        await fixture.OnUi(() => fixture.Card.Confirm.InvokeAsync());
        await fixture.Call("RefreshAsync");
        await fixture.Call("GenerationCommandAsync", fixture.Api.Statuses[0].Proposal.Id, false);
        Assert.Single(fixture.Api.Writes);
        var html = await fixture.Html(root);
        Assert.Contains("Vérification uniquement", html);
        Assert.DoesNotContain("Confirmer et lancer", html);
    }

    [Fact]
    public async Task MultiPanelReloadAndRefresh_NeverAdvanceUntilExplicitContinue()
    {
        await using var fixture = new Fixture();
        var status = Status("AwaitingNextPanel", panels: true);
        fixture.Api.Statuses.Add(status);
        var root = await fixture.Render();
        await fixture.Call("RefreshAsync");
        Assert.Empty(fixture.Api.Writes);
        Assert.Contains("Continuer le lot déjà consenti", await fixture.Html(root));
        await fixture.OnUi(() => fixture.Card.Continue.InvokeAsync());
        var write = Assert.Single(fixture.Api.Writes);
        Assert.EndsWith("/advance-generation", write.Path);
        Assert.Null(write.Body);
        Assert.DoesNotContain("Continuer le lot déjà consenti", await fixture.Html(root));
        Assert.Contains("réussites partielles restent disponibles", await fixture.Html(root));
        await fixture.OnUi(() => fixture.Card.Continue.InvokeAsync());
        Assert.Single(fixture.Api.Writes);
    }

    [Fact]
    public async Task UncertainContinuation_NeverRedispatchesSameReservedCommand()
    {
        await using var fixture = new Fixture();
        fixture.Api.Statuses.Add(Status("AwaitingNextPanel", panels: true));
        fixture.Api.CommandFails = true;
        var root = await fixture.Render();
        await fixture.OnUi(() => fixture.Card.Continue.InvokeAsync());
        await fixture.Call("RefreshAsync");
        await fixture.OnUi(() => fixture.Card.Continue.InvokeAsync());
        Assert.Single(fixture.Api.Writes);
        Assert.Contains("Vérification uniquement", await fixture.Html(root));
    }

    [Fact]
    public async Task KeepThenRestore_UsesAuthorSelectionEndpoint_NotPaidAttempt()
    {
        await using var fixture = new Fixture();
        var root = await fixture.Render();
        Assert.Empty(fixture.Api.Writes);
        Assert.Contains("candidate non sélectionnée", await fixture.Html(root));
        await fixture.OnUi(() => fixture.Panel.Select.InvokeAsync(CandidateId));
        var keep = Assert.Single(fixture.Api.Writes);
        Assert.Equal(HttpMethod.Put, keep.Method);
        Assert.EndsWith("/panels/1/selection", keep.Path);
        Assert.Equal(CandidateId, keep.Body!.Value.GetProperty("versionId").GetGuid());
        Assert.Equal(7, keep.Body.Value.GetProperty("expectedRevision").GetInt64());
        Assert.Equal(CandidateId.ToString("D"), fixture.Api.Board.Panels[0].SelectedVersionId);
        await fixture.Html(root); // Update child parameters after the command.
        Assert.Contains("Restaurer cette version", await fixture.Html(root));
        await fixture.OnUi(() => fixture.Panel.Select.InvokeAsync(Guid.Empty));
        Assert.Equal(2, fixture.Api.Writes.Count);
        Assert.Equal(Guid.Empty, fixture.Api.Writes[1].Body!.Value.GetProperty("versionId").GetGuid());
        Assert.NotEqual(keep.Body.Value.GetProperty("commandId").GetGuid(),
            fixture.Api.Writes[1].Body!.Value.GetProperty("commandId").GetGuid());
        Assert.DoesNotContain(fixture.Api.Writes, write => write.Path.Contains("attempts") || write.Path.Contains("confirm-generation"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectionResponseLost_VerifiesWithGet_AndNeverResendsOrCreatesNewId(bool committed)
    {
        await using var fixture = new Fixture();
        fixture.Api.SelectionFails = true;
        fixture.Api.CommitLostSelection = committed;
        var root = await fixture.Render();
        await fixture.OnUi(() => fixture.Panel.Select.InvokeAsync(CandidateId));
        await fixture.Call("VerifySelectionAsync");
        if (!committed) await fixture.OnUi(() => fixture.Panel.Select.InvokeAsync(CandidateId));
        Assert.Single(fixture.Api.Writes);
        Assert.True(fixture.Api.Reads.Count(path => path == $"/api/generations/{BoardId:D}") >= 3);
        var html = await fixture.Html(root);
        Assert.Contains(committed ? "vérifiée dans l'état sauvegardé" : "Sélection non confirmée", html);
        Assert.DoesNotContain(fixture.Api.Writes, write => write.Path.Contains("attempts"));
    }

    [Fact]
    public async Task ReformulationAndFailedVersionRetry_RequireSeparatePaidConfirmation()
    {
        await using var fixture = new Fixture();
        var root = await fixture.Render();
        await fixture.OnUi(() => fixture.Panel.Propose.InvokeAsync(new(1, false, "New saved scene prompt")));
        var reformulate = Assert.Single(fixture.Api.Writes);
        Assert.Equal("panels", reformulate.Body!.Value.GetProperty("scope").GetString());
        Assert.Equal(PanelId, reformulate.Body.Value.GetProperty("panelIds")[0].GetGuid());
        Assert.Equal("New saved scene prompt", reformulate.Body.Value.GetProperty("prompt").GetString());
        Assert.Contains("Confirmer et lancer", await fixture.Html(root));
        Assert.Equal(Guid.Empty.ToString("D"), fixture.Api.Board.Panels[0].SelectedVersionId);
        await fixture.OnUi(() => fixture.Panel.Propose.InvokeAsync(new(1, true, SourceVersionId: CandidateId)));
        Assert.Equal(2, fixture.Api.Writes.Count);
        Assert.Equal(CandidateId, fixture.Api.Writes[1].Body!.Value.GetProperty("sourceVersionId").GetGuid());
        Assert.DoesNotContain(fixture.Api.Writes, write => write.Path.Contains("attempts") || write.Path.Contains("confirm-generation"));
    }

    [Fact]
    public async Task ApplyAndRegenerate_VerifiesAppliedChange_ThenProposesFullBoardForVisualEdits()
    {
        await using var fixture = new Fixture();
        var change = new StudioChange(Guid.NewGuid(), ProjectId, "visual_bible.update", StudioChangeRisk.Large,
            new("project", ProjectId.ToString("D"), "Look"), [new("style", "old", "new")],
            new([1, 2], 2), StudioChangeState.Proposed, Now);
        fixture.Api.Changes.Add(change);
        var root = await fixture.Render();
        await fixture.OnUi(() => fixture.ChangeCard.ApplyAndRegenerate.InvokeAsync());
        Assert.Equal(2, fixture.Api.Writes.Count);
        Assert.EndsWith("/apply", fixture.Api.Writes[0].Path);
        Assert.EndsWith("/generation-proposals", fixture.Api.Writes[1].Path);
        Assert.Equal("board", fixture.Api.Writes[1].Body!.Value.GetProperty("scope").GetString());
        Assert.Contains("Confirmer et lancer", await fixture.Html(root));
        Assert.DoesNotContain(fixture.Api.Writes, write => write.Path.Contains("confirm-generation"));
    }

    [Fact]
    public async Task FailedApply_DoesNotProposePaidWork_AndConflictIsExplicit()
    {
        await using var fixture = new Fixture();
        fixture.Api.Changes.Add(new(Guid.NewGuid(), ProjectId, "script.panel.update", StudioChangeRisk.Large,
            new("panel", PanelId.ToString("D"), "Panel"), [], new([1], 1), StudioChangeState.Proposed, Now));
        fixture.Api.ApplyFails = true;
        var root = await fixture.Render();
        await fixture.OnUi(() => fixture.ChangeCard.ApplyAndRegenerate.InvokeAsync());
        Assert.Single(fixture.Api.Writes);
        Assert.Contains("HTTP 409", await fixture.Html(root));
        Assert.Empty(fixture.Api.Statuses);
    }

    [Fact]
    public async Task ProgressiveImagesAndCandidateThumbnails_LoadIndependently_AndAnnounceOnce()
    {
        await using var fixture = new Fixture();
        fixture.Api.BlockOriginal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var root = await fixture.BeginRender();
        try
        {
            await fixture.Until(async () => (await fixture.Html(root)).Contains("data:image/png;base64,Ag=="));
            var html = await fixture.Html(root);
            Assert.Contains("data:image/png;base64,Ag==", html); // Second saved panel while first is blocked.
            Assert.Contains("data:image/png;base64,Aw==", html); // Independent candidate download.
            Assert.Contains("Illustration sauvegardée de la case 2", html);
            Assert.Equal(1, Count(html, "aria-live=\"polite\""));
            var seen = ((HashSet<string>)fixture.Field("announcedImages")!).Count;
            await fixture.Call("ImageAvailableAsync", "/api/artifact/candidate");
            Assert.Equal(seen, ((HashSet<string>)fixture.Field("announcedImages")!).Count);
            Assert.Empty(fixture.Api.Writes);
        }
        finally { fixture.Api.BlockOriginal.TrySetResult(); }
        await root.QuiescenceTask;
    }

    [Fact]
    public async Task GenerationJournalFailure_IsExplicitWithoutHidingSavedImages()
    {
        await using var fixture = new Fixture();
        fixture.Api.JournalFails = true;
        var root = await fixture.Render();
        Assert.Contains("journal de génération n'a pas pu être vérifié", await fixture.Html(root));
        Assert.Contains("data:image/png;base64,Ag==", await fixture.Html(root));
        await fixture.Call("ProposeBoardAsync");
        Assert.Empty(fixture.Api.Writes);
    }

    [Fact]
    public async Task BoardConfirmation_TracksExactCorrelatedBoard_NotOldOrNewest_AndCancelsOldArtwork()
    {
        await using var fixture = new Fixture();
        var fresh = FreshBoard();
        var proposed = Status();
        fixture.Api.Statuses.Add(proposed with { Proposal = proposed.Proposal with { GenerationId = fresh.GenerationId } });
        fixture.Api.ConfirmationBoard = fresh;
        fixture.Api.BlockOriginal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var root = await fixture.BeginRender();
        try
        {
            await fixture.Until(() => Task.FromResult(fixture.Field("artworkCancellation") is CancellationTokenSource));
            var oldRefresh = ((CancellationTokenSource)fixture.Field("artworkCancellation")!).Token;
            await fixture.Set("boardImage", "data:image/png;base64,OLD");
            await fixture.Until(async () => (await fixture.Html(root)).Contains("Confirmer et lancer"));
            // An unrelated board is newer than both the old board and this proposal's result.
            var newest = CreateBoard() with { GenerationId = Guid.NewGuid(), Title = "Unrelated newest board", CreatedAt = Now.AddDays(1) };
            fixture.Api.OtherBoards.Add(newest);
            Assert.Equal(BoardId, fixture.Field("selectedBoard"));
            await fixture.OnUi(() => fixture.Card.Confirm.InvokeAsync());
            await fixture.Until(async () => (await fixture.Html(root)).Contains("data:image/png;base64,BA=="));
            Assert.True(oldRefresh.IsCancellationRequested);
            Assert.Equal(fresh.GenerationId, fixture.Field("selectedBoard"));
            Assert.Equal(fresh.GenerationId, ((GenerationResponse)fixture.Field("board")!).GenerationId);
            Assert.Null(fixture.Field("boardImage"));
            var html = await fixture.Html(root);
            Assert.DoesNotContain("data:image/png;base64,Ag==", html); // The old panel cache was cleared.
            Assert.DoesNotContain("data:image/png;base64,OLD", html);
            Assert.Contains("data:image/png;base64,BA==", html); // Partial new artwork, before composition.
            Assert.Contains($"/api/generations/{fresh.GenerationId:D}", fixture.Api.Reads);
            Assert.DoesNotContain($"/api/generations/{newest.GenerationId:D}", fixture.Api.Reads);
            await fixture.Call("VerifyGenerationAsync");
            Assert.Equal(fresh.GenerationId, fixture.Field("selectedBoard"));
            Assert.Single(fixture.Api.Writes);
        }
        finally { fixture.Api.BlockOriginal.TrySetResult(); }
        await root.QuiescenceTask;
    }

    [Fact]
    public async Task LostBoardConfirmation_FollowsOnlyWhenReadObservesExactConfirmedCorrelation()
    {
        await using var fixture = new Fixture();
        var fresh = FreshBoard() with { Status = GenerationStatus.Completed };
        var proposed = Status();
        fixture.Api.Statuses.Add(proposed with { Proposal = proposed.Proposal with { GenerationId = fresh.GenerationId } });
        fixture.Api.CommandFails = true;
        var root = await fixture.Render();
        await fixture.OnUi(() => fixture.Card.Confirm.InvokeAsync());
        Assert.Equal(BoardId, fixture.Field("selectedBoard"));
        var confirmed = fixture.Api.Statuses[0].Proposal with { State = "Confirmed", ConfirmedAt = Now };
        // Even a confirmed proposal cannot select another board from a mismatched response.
        fixture.Api.Statuses[0] = new(confirmed, "Completed", fixture.Api.Board);
        await fixture.Call("VerifyGenerationAsync");
        Assert.Equal(BoardId, fixture.Field("selectedBoard"));
        fixture.Api.Statuses[0] = new(confirmed, "DispatchUnconfirmed", fresh);
        await fixture.Call("VerifyGenerationAsync");
        Assert.Equal(BoardId, fixture.Field("selectedBoard"));
        fixture.Api.OtherBoards.Add(fresh);
        fixture.Api.HideOtherBoardSummaries = true; // Correlation may be observed before the board list catches up.
        fixture.Api.Statuses[0] = new(confirmed, "Completed", fresh);
        await fixture.Call("VerifyGenerationAsync");
        Assert.Equal(fresh.GenerationId, fixture.Field("selectedBoard"));
        Assert.Contains("New correlated board", await fixture.Html(root));
        Assert.Contains("Vérifier l'état sans relancer", await fixture.Html(root));
        Assert.Single(fixture.Api.Writes); // The uncertain confirmation was never resent.
    }

    [Fact]
    public async Task ReformulationDrafts_AreScopedToBoardAndPanel_AndSurviveSwitchRefreshAndProposal()
    {
        await using var fixture = new Fixture();
        var root = await fixture.Render();
        await fixture.OnUi(() => fixture.PanelFor(1).PromptChanged.InvokeAsync("First board, first case draft"));
        await fixture.OnUi(() => fixture.PanelFor(2).PromptChanged.InvokeAsync("Unrelated second case draft"));
        Assert.True((bool)fixture.Property("HasUnsavedWork")!);
        var other = CreateBoard() with { GenerationId = Guid.NewGuid(), Title = "Other saved board" };
        fixture.Api.OtherBoards.Add(other);
        await fixture.Call("RefreshAsync");
        await fixture.Call("SelectBoardAsync", new ChangeEventArgs { Value = other.GenerationId.ToString("D") });
        Assert.Equal("", fixture.PanelFor(1).Prompt);
        Assert.Equal("", fixture.PanelFor(2).Prompt);
        await fixture.OnUi(() => fixture.PanelFor(1).PromptChanged.InvokeAsync("Other board draft"));
        await fixture.Call("SelectBoardAsync", new ChangeEventArgs { Value = BoardId.ToString("D") });
        Assert.Equal("First board, first case draft", fixture.PanelFor(1).Prompt);
        Assert.Equal("Unrelated second case draft", fixture.PanelFor(2).Prompt);
        await fixture.OnUi(() => fixture.PanelFor(1).Propose.InvokeAsync(new(1, false, fixture.PanelFor(1).Prompt)));
        await fixture.Call("RefreshAsync");
        Assert.Equal("First board, first case draft", fixture.PanelFor(1).Prompt);
        Assert.Equal("Unrelated second case draft", fixture.PanelFor(2).Prompt);
        Assert.Contains("Unrelated second case draft", await fixture.Html(root));
        await fixture.Call("SelectBoardAsync", new ChangeEventArgs { Value = other.GenerationId.ToString("D") });
        Assert.Equal("Other board draft", fixture.PanelFor(1).Prompt);
        Assert.True((bool)fixture.Property("HasUnsavedWork")!);
        Assert.EndsWith("/generation-proposals", Assert.Single(fixture.Api.Writes).Path);
    }

    [Fact]
    public async Task BoardConfirmation_PreservesUnrelatedDraftsOnPreviousBoard()
    {
        await using var fixture = new Fixture();
        var fresh = CreateBoard() with { GenerationId = Guid.NewGuid(), Title = "New board", CreatedAt = Now.AddMinutes(1) };
        var proposed = Status();
        fixture.Api.Statuses.Add(proposed with { Proposal = proposed.Proposal with { GenerationId = fresh.GenerationId } });
        fixture.Api.ConfirmationBoard = fresh;
        await fixture.Render();
        await fixture.OnUi(() => fixture.PanelFor(2).PromptChanged.InvokeAsync("Do not discard this unrelated draft"));
        await fixture.OnUi(() => fixture.Card.Confirm.InvokeAsync());
        Assert.Equal(fresh.GenerationId, fixture.Field("selectedBoard"));
        Assert.Equal("", fixture.PanelFor(2).Prompt);
        Assert.True((bool)fixture.Property("HasUnsavedWork")!); // The old board's draft is still tracked.
        await fixture.Call("SelectBoardAsync", new ChangeEventArgs { Value = BoardId.ToString("D") });
        Assert.Equal("Do not discard this unrelated draft", fixture.PanelFor(2).Prompt);
        await fixture.Call("VerifyGenerationAsync");
        Assert.Equal(BoardId, fixture.Field("selectedBoard")); // Explicit board choice is not overridden on later GET.
    }

    [Fact]
    public async Task ReformulationDraft_UsesExistingNavigationGuard_OnlyDiscardsAfterAcceptedRouteChange()
    {
        await using var fixture = new Fixture();
        await fixture.Render();
        await fixture.OnUi(() => fixture.Panel.PromptChanged.InvokeAsync("Unsaved reformulation only"));
        Assert.True((bool)fixture.Property("HasUnsavedWork")!);
        var blocked = NavigationContext();
        var navigation = fixture.Call("BeforeNavigationAsync", blocked);
        await fixture.CloseDialog(false);
        await navigation;
        Assert.True(NavigationPrevented(blocked));
        Assert.Equal("Unsaved reformulation only", fixture.Panel.Prompt);
        var allowed = NavigationContext();
        navigation = fixture.Call("BeforeNavigationAsync", allowed);
        await fixture.CloseDialog(true);
        await navigation;
        Assert.False(NavigationPrevented(allowed));
        Assert.Equal("Unsaved reformulation only", fixture.Panel.Prompt); // Accepting alone does not erase the draft.
        await fixture.ChangeProject(Guid.NewGuid());
        Assert.Equal("", fixture.Panel.Prompt);
        Assert.False((bool)fixture.Property("HasUnsavedWork")!);
        Assert.Empty(fixture.Api.Writes);
    }

    [Fact]
    public async Task AuthorTools_AreMountedUnderTheConversation_AndTheirDraftsUseTheNavigationGuard()
    {
        await using var fixture = new Fixture();
        var root = await fixture.Render();
        var html = await fixture.Html(root);
        Assert.Contains("Outils de l'auteur", html);
        foreach (var label in new[] { "Scénario", "Brouillon du storyboard", "Continuité", "Bible visuelle", "Planche libre", "Détails et traces IA" })
            Assert.Contains($">{label}</button>", html);
        Assert.False((bool)fixture.Property("HasUnsavedWork")!);

        await fixture.Call("ToolsDirtyChanged", true);
        Assert.True((bool)fixture.Property("HasUnsavedWork")!);
        var blocked = NavigationContext();
        var navigation = fixture.Call("BeforeNavigationAsync", blocked);
        await fixture.CloseDialog(false);
        await navigation;
        Assert.True(NavigationPrevented(blocked));

        await fixture.ChangeProject(Guid.NewGuid());
        Assert.False((bool)fixture.Property("HasUnsavedWork")!);
        Assert.Empty(fixture.Api.Writes);
    }

    [Fact]
    public async Task BoardSubmittedFromAFocusedTool_IsTrackedOnlyForItsOwnProject()
    {
        await using var fixture = new Fixture();
        await fixture.Render();
        var fresh = FreshBoard() with { ProjectId = ProjectId };
        fixture.Api.OtherBoards.Add(fresh);
        await fixture.Call("ToolBoardSubmittedAsync", fresh);
        Assert.Equal(fresh.GenerationId, ((GenerationResponse)fixture.Field("board")!).GenerationId);

        var foreign = FreshBoard() with { ProjectId = Guid.NewGuid() };
        await fixture.Call("ToolBoardSubmittedAsync", foreign);
        Assert.Equal(fresh.GenerationId, ((GenerationResponse)fixture.Field("board")!).GenerationId);
        Assert.DoesNotContain(fixture.Api.Reads, path => path.Contains(foreign.GenerationId.ToString("D")));
        Assert.Empty(fixture.Api.Writes);
    }

    private static LocationChangingContext NavigationContext() => new()
    {
        TargetLocation = "https://studio.test/projects", HistoryEntryState = null,
        IsNavigationIntercepted = false, CancellationToken = default
    };
    private static bool NavigationPrevented(LocationChangingContext context) => (bool)typeof(LocationChangingContext)
        .GetProperty("DidPreventNavigation", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(context)!;

    private static GenerationResponse FreshBoard()
    {
        var original = CreateBoard();
        return original with
        {
            GenerationId = Guid.NewGuid(), Title = "New correlated board", CreatedAt = Now.AddMinutes(1),
            Status = GenerationStatus.Processing, CompletedPanelCount = 1, CanEditPanels = false,
            Panels =
            [
                original.Panels[0] with { ImageUri = new("/api/artifact/fresh", UriKind.Relative), Versions = null, SelectedVersionId = null },
                original.Panels[1] with { ImageUri = null, Status = PanelGenerationStatus.Pending }
            ]
        };
    }

    private static int Count(string text, string value) => text.Split(value, StringSplitOptions.None).Length - 1;
    private static StudioGenerationStatus Status(string state = "Proposed", bool panels = false)
    {
        var commands = new StudioGenerationCommand[]
        {
            new(Guid.NewGuid(), 1, 7, false, "Scene one", null, Now),
            new(Guid.NewGuid(), 2, 8, false, "Scene two", null)
        };
        var proposed = state is "Proposed" or "Stale";
        return new(new(Guid.NewGuid(), ProjectId, StudioChangeRisk.Paid, panels ? "panels" : "board",
            [PanelId, SecondId], 2, "Author request", new(1, 1, 1), "v1", proposed ? "Proposed" : "Confirmed",
            BoardId, panels ? 7 : null, panels ? commands : [], Budget, Now, proposed ? null : Now),
            state, proposed ? null : CreateBoard());
    }

    private static GenerationResponse CreateBoard()
    {
        var original = new PanelVersionResponse(Guid.Empty.ToString("D"), "Scene one", null,
            PanelGenerationStatus.Completed, new("/api/artifact/original", UriKind.Relative), null, [], Now);
        var candidate = original with { Id = CandidateId.ToString("D"), ImageUri = new("/api/artifact/candidate", UriKind.Relative) };
        return new(BoardId, "Saved board", null, null, Now, false, BoardTemplate.Standard, [],
            GenerationStatus.Completed, 2, 2,
            [new(1, "Scene one", [], PanelGenerationStatus.Completed, null, original.ImageUri, null,
                SelectedVersionId: original.Id, Versions: [original, candidate]),
             new(2, "Scene two", [], PanelGenerationStatus.Completed, null, new("/api/artifact/second", UriKind.Relative), null)],
            null, null, Revision: 7, CanEditPanels: true, Budget: Budget,
            Run: new(new(Guid.NewGuid(), 1, 1, BoardTemplate.Standard, ComicReadingDirection.LeftToRight, 2, 1,
                [new(SceneId, PanelId, 1, 0, 0, 1, 1), new(SceneId, SecondId, 2, 0, 1, 1, 1)])));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public readonly FakeApi Api = new();
        private readonly ServiceProvider services;
        private readonly HtmlRenderer renderer;
        private readonly CaptureActivator activator = new();
        private AssistantStudio Component => activator.Items.OfType<AssistantStudio>().Single();
        public StudioGenerationCard Card => activator.Items.OfType<StudioGenerationCard>().Last();
        public StudioPanelVersions Panel => PanelFor(1);
        public StudioPanelVersions PanelFor(int number) => activator.Items.OfType<StudioPanelVersions>().Last(item => item.Panel.Number == number);
        public StudioChangeCard ChangeCard => activator.Items.OfType<StudioChangeCard>().Last();
        public Fixture()
        {
            var http = new HttpClient(Api) { BaseAddress = new("https://studio.test/") };
            services = new ServiceCollection().AddLogging()
                .AddSingleton<IJSRuntime>(new FakeJs()).AddSingleton<NavigationManager>(new TestNavigation())
                .AddSingleton<IAccessTokenProvider>(new Tokens())
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["ApiBaseUrl"] = "https://studio.test/", ["AzureAd:DefaultAccessTokenScopes:0"] = "synthetic" }).Build())
                .AddSingleton(new StudioApiClient(http)).AddSingleton(new GenerationApiClient(http))
                .AddSingleton(new StudioInitialTurn()).AddSingleton<DialogService>().AddSingleton<NotificationService>()
                .AddSingleton<IComponentActivator>(activator).BuildServiceProvider();
            renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        }
        private static ParameterView Parameters => ParameterView.FromDictionary(new Dictionary<string, object?>
        { [nameof(AssistantStudio.ProjectId)] = ProjectId });
        public Task<HtmlRootComponent> Render() => renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<AssistantStudio>(Parameters));
        public Task<HtmlRootComponent> RenderCard(StudioGenerationStatus status) => renderer.Dispatcher.InvokeAsync(() =>
            renderer.RenderComponentAsync<StudioGenerationCard>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { [nameof(StudioGenerationCard.Status)] = status })));
        public Task<HtmlRootComponent> BeginRender() => renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent<AssistantStudio>(Parameters));
        public Task OnUi(Func<Task> action) => renderer.Dispatcher.InvokeAsync(action);
        public Task ToggleVisualEntry(StudioVisualSelectionPanel panel, Guid entryId)
        {
            typeof(StudioGenerationCard).GetMethod("Toggle", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Card, [panel, entryId, true]);
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Card, null);
            return Task.CompletedTask;
        }
        public Task SaveVisualSelection(StudioVisualSelectionNeed need) =>
            (Task)typeof(StudioGenerationCard).GetMethod("SaveSelection", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Card, [need])!;
        public Task CloseDialog(bool value) => renderer.Dispatcher.InvokeAsync(() => services.GetRequiredService<DialogService>().Close(value));
        public Task ChangeProject(Guid id) => renderer.Dispatcher.InvokeAsync(() =>
            ((IComponent)Component).SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
            { [nameof(AssistantStudio.ProjectId)] = id })));
        public Task Set(string name, object value) => renderer.Dispatcher.InvokeAsync(() =>
            typeof(AssistantStudio).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Component, value));
        public Task<string> Html(HtmlRootComponent root) => renderer.Dispatcher.InvokeAsync(() =>
        {
            if (activator.Items.OfType<AssistantStudio>().FirstOrDefault() is { } studio)
                typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(studio, null);
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
        public object? Field(string name) => typeof(AssistantStudio).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Component);
        public object? Property(string name) => typeof(AssistantStudio).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Component);
        public Task Call(string name, params object?[] args) => renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(AssistantStudio).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Component, args);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Component, null);
        });
        public async Task Until(Func<Task<bool>> condition)
        {
            for (var index = 0; index < 100; index++) { if (await condition()) return; await Task.Delay(10); }
            Assert.True(await condition(), "Expected independent image progress.");
        }
        public async ValueTask DisposeAsync() { Api.BlockOriginal?.TrySetResult(); await renderer.DisposeAsync(); await services.DisposeAsync(); }
    }

    private sealed class CaptureActivator : IComponentActivator
    {
        public List<IComponent> Items { get; } = [];
        public IComponent CreateInstance(Type type)
        {
            var component = (IComponent)Activator.CreateInstance(type)!;
            Items.Add(component);
            return component;
        }
    }

    private sealed record Write(HttpMethod Method, string Path, JsonElement? Body);
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Reads { get; } = [];
        public List<Write> Writes { get; } = [];
        public List<StudioGenerationStatus> Statuses { get; } = [];
        public List<StudioChange> Changes { get; } = [];
        public GenerationResponse Board = CreateBoard();
        public GenerationResponse? ConfirmationBoard;
        public List<GenerationResponse> OtherBoards { get; } = [];
        public bool HideOtherBoardSummaries;
        public bool CommandFails, SelectionFails, CommitLostSelection, JournalFails, ApplyFails, SelectionRejected;
        public StudioConversation? Conversation;
        public TaskCompletionSource? BlockOriginal;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            JsonElement? body = request.Content is null ? null : await request.Content.ReadFromJsonAsync<JsonElement>(token);
            if (request.Method == HttpMethod.Get) Reads.Add(path);
            else Writes.Add(new(request.Method, path, body));
            if (path == "/api/assistant/capabilities") return Json(new StudioCapabilities(true, false));
            if (path.EndsWith("/generation-proposals"))
            {
                if (request.Method == HttpMethod.Get) return JournalFails ? new(HttpStatusCode.ServiceUnavailable) : Json(Statuses);
                var panels = body!.Value.GetProperty("scope").GetString() == "panels";
                var status = Status(panels: panels);
                if (panels) status = status with { Proposal = status.Proposal with { Images = 1, PanelIds = [PanelId], Commands = status.Proposal.Commands.Take(1).ToArray() } };
                Statuses.Add(status);
                return Json(status.Proposal);
            }
            if (path.EndsWith("/visual-selection"))
            {
                if (SelectionRejected) return new(HttpStatusCode.Conflict) { Content = JsonContent.Create(new { code = "visual_selection_invalid" }) };
                var proposalId = Guid.Parse(path.Split('/')[^2]);
                var at = Statuses.FindIndex(item => item.Proposal.Id == proposalId);
                var picks = body!.Value.GetProperty("panels").EnumerateArray().ToDictionary(
                    panel => panel.GetProperty("panelId").GetGuid(),
                    panel => panel.GetProperty("entryIds").EnumerateArray().Select(id => id.GetGuid()).ToArray());
                var need = Statuses[at].VisualSelection!;
                Statuses[at] = Statuses[at] with { VisualSelection = need with { Panels = need.Panels
                    .Select(panel => panel with { Selected = picks[panel.PanelId] }).ToArray() } };
                return Json(Statuses[at]);
            }
            if (path.EndsWith("/confirm-generation") || path.EndsWith("/advance-generation"))
            {
                if (CommandFails) return new(HttpStatusCode.Conflict);
                var id = Guid.Parse(path.Split('/')[^2]);
                var index = Statuses.FindIndex(item => item.Proposal.Id == id);
                var old = Statuses[index];
                var result = ConfirmationBoard ?? Board;
                if (ConfirmationBoard is not null && OtherBoards.All(item => item.GenerationId != result.GenerationId)) OtherBoards.Add(result);
                Statuses[index] = old with { Status = result.Status == GenerationStatus.Processing ? "Running" : "Completed", Generation = result,
                    Proposal = old.Proposal with { State = "Confirmed", ConfirmedAt = Now,
                        Commands = old.Proposal.Commands.Select(command => command with { ReservedAt = Now }).ToArray() } };
                return Json(Statuses[index]);
            }
            if (path.EndsWith("/assistant/changes")) return Json(Changes);
            if (path.EndsWith("/apply"))
            {
                if (ApplyFails) return new(HttpStatusCode.Conflict);
                Changes[0] = Changes[0] with { State = StudioChangeState.Applied };
                return Json(Changes[0]);
            }
            if (path.EndsWith("/conversation"))
                return Json(Conversation ?? new StudioConversation(1, [new(Guid.NewGuid(), "Draw this", [], false, Now, Now, [
                    new(1, "job.updated", JsonSerializer.SerializeToElement(new { generationProposalId = Statuses.FirstOrDefault()?.Proposal.Id ?? Guid.NewGuid(), status = "Completed", images = 2 }))
                ], true, false)]));
            if (path.StartsWith("/api/projects/") && path.Count(character => character == '/') == 3)
                return Json(new ProjectResponse(Guid.Parse(path.Split('/')[^1]), "Synthetic comic", "Ligne claire", ProjectType.Comic, "Idea", Now, Now, []));
            if (path.EndsWith("/comic-script"))
                return Json(new ComicScriptDraft { Revision = 1, Scenes = [new() { Id = SceneId, Order = 1,
                    Panels = [new() { Id = PanelId, Order = 1, DepictedInstant = "First scene" }, new() { Id = SecondId, Order = 2 }] }] });
            if (path.EndsWith("/comic-storyboard"))
                return Json(new ComicStoryboardWorkspace(1, ComicReadingDirection.LeftToRight, BoardTemplate.Standard, [], new Dictionary<BoardTemplate, BoardTemplateDefinition>(), [],
                    new(1, 1, 1, BoardTemplate.Standard, [new(SceneId, PanelId, 1), new(SceneId, SecondId, 2)], [])));
            if (path.EndsWith("/boards"))
                return Json(new[] { Board }.Concat(HideOtherBoardSummaries ? [] : OtherBoards).Select(item =>
                    new GenerationSummaryResponse(item.GenerationId, item.Title, item.CreatedAt, item.Status, item.BoardUri, item.PanelCount, item.CompletedPanelCount)));
            if (path == $"/api/generations/{BoardId:D}") return Json(Board);
            if (OtherBoards.SingleOrDefault(item => path == $"/api/generations/{item.GenerationId:D}") is { } saved) return Json(saved);
            if (path.EndsWith("/panels/1/selection"))
            {
                if (!SelectionFails || CommitLostSelection)
                {
                    var target = body!.Value.GetProperty("versionId").GetGuid().ToString("D");
                    Board = Board with { Revision = Board.Revision + 1, Panels = Board.Panels.Select(panel =>
                        panel.Number == 1 ? panel with { SelectedVersionId = target,
                            ImageUri = panel.Versions!.Single(version => version.Id == target).ImageUri } : panel).ToArray() };
                }
                return SelectionFails ? new(HttpStatusCode.ServiceUnavailable) : Json(Board);
            }
            if (path.StartsWith("/api/artifact/"))
            {
                if (path.EndsWith("/original") && BlockOriginal is { } gate) await gate.Task.WaitAsync(token);
                var value = path.EndsWith("/original") ? (byte)1 : path.EndsWith("/second") ? (byte)2 : path.EndsWith("/fresh") ? (byte)4 : (byte)3;
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent([value]) { Headers = { ContentType = new("image/png") } } };
            }
            throw new InvalidOperationException($"Unexpected mocked route {request.Method} {path}");
        }
        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }

    private sealed class FakeJs : IJSRuntime, IJSObjectReference
    {
        public ValueTask<T> InvokeAsync<T>(string name, object?[]? args) => InvokeAsync<T>(name, default, args);
        public ValueTask<T> InvokeAsync<T>(string name, CancellationToken token, object?[]? args) =>
            ValueTask.FromResult(name == "import" ? (T)(object)this : default!);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation() => Initialize("https://studio.test/", $"https://studio.test/studio/{ProjectId:D}");
        protected override void NavigateToCore(string uri, bool forceLoad) { }
    }
    private sealed class Tokens : IAccessTokenProvider
    {
        public ValueTask<AccessTokenResult> RequestAccessToken() => RequestAccessToken(new());
        public ValueTask<AccessTokenResult> RequestAccessToken(AccessTokenRequestOptions options) =>
            ValueTask.FromResult(new AccessTokenResult(AccessTokenResultStatus.Success,
                new AccessToken { Value = "synthetic-token", Expires = DateTimeOffset.UtcNow.AddHours(1), GrantedScopes = ["synthetic"] },
                null, new InteractiveRequestOptions { Interaction = InteractionType.SignIn, ReturnUrl = "https://studio.test/" }));
    }
}
