using System.Net;
using System.Text;
using System.Text.Json;
using MaiImageGenerator.Web.Models;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;

namespace MaiImageGenerator.Tests;

public sealed partial class StudioRenderingTests
{
    private static StudioChange Change(StudioChangeState state = StudioChangeState.Proposed,
        StudioChangeRisk risk = StudioChangeRisk.Large, string kind = "script.panel.update") =>
        new(Guid.NewGuid(), ProjectId, kind, risk, new("panel", PanelId.ToString("D"), "Case ciblée"),
            [new("VisibleAction", "Avant synthétique", "Après synthétique")],
            new([1], 1), state, DateTimeOffset.Parse("2026-12-28T08:00:00Z"), new(1));

    [Fact]
    public async Task RetouchJournal_RestoresAllStatesAndDiffs_WithoutDisplayingInverseOrAutomaticallyApplying()
    {
        var api = new FakeApi
        {
            Changes = Enum.GetValues<StudioChangeState>().Select(state => Change(state)).ToList()
        };
        api.Changes[2] = api.Changes[2] with { Impact = null, Diff = [new("Description", null, "<script>not executable</script>")] };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("Historique des retouches · 5 / 64", html);
        foreach (var state in new[] { "Proposée", "Appliquée", "Refusée", "Obsolète", "Annulée" }) Assert.Contains(state, html);
        Assert.Contains("Avant synthétique", html);
        Assert.Contains("Après synthétique", html);
        Assert.Contains("Non renseigné", html);
        Assert.Contains("Impact sur les illustrations inconnu", html);
        Assert.Contains("Images à régénérer selon cette comparaison : 1", html);
        Assert.Contains(">Appliquer et régénérer</button>", html);
        Assert.DoesNotMatch("disabled[^>]*>Appliquer et régénérer", html);
        Assert.Contains("proposition payante distincte", html);
        Assert.Contains("aucune génération automatique", html);
        Assert.DoesNotContain("PRIVATE_INVERSE_NEVER_RENDER", html);
        Assert.DoesNotContain("inversePayload", html);
        Assert.Contains($"id=\"studio-change-{api.Changes[0].Id:N}\" tabindex=\"-1\"", html);
        Assert.DoesNotContain("Illustration à vérifier", html);
        Assert.All(api.Calls, call => Assert.StartsWith("GET ", call));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "aria-live=\"polite\""));
    }

    [Theory]
    [InlineData("script.panel.update", StudioChangeRisk.Light)]
    [InlineData("script.dialogue.update", StudioChangeRisk.Light)]
    [InlineData("script.editorial", StudioChangeRisk.Large)]
    [InlineData("visual-guidance.update", StudioChangeRisk.Large)]
    [InlineData("character.add", StudioChangeRisk.Large)]
    [InlineData("character.remove", StudioChangeRisk.Destructive)]
    [InlineData("character.reference.add", StudioChangeRisk.Large)]
    [InlineData("storyboard.layout", StudioChangeRisk.Large)]
    public async Task RetouchKinds_UseExplicitJournalCommands_NotClientSidePolicy(string kind, StudioChangeRisk risk)
    {
        var change = Change(risk: risk, kind: kind);
        await using var fixture = new Fixture(new FakeApi { Changes = [change] });
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains(kind, html);
        Assert.Contains(">Appliquer</button>", html);
        Assert.Empty(fixture.Api.CommandBodies);
        await fixture.Call("ChangeAsync", change.Id, StudioChangeAction.Apply);
        html = await fixture.Html(root);
        Assert.Contains("Appliquée", html);
        Assert.DoesNotContain(">Appliquer</button>", html);
        Assert.Contains("Annuler la retouche", html);
        Assert.Equal(change.Id, fixture.Field("focusChange"));
        Assert.Equal("<no body>", Assert.Single(fixture.Api.CommandBodies));
        Assert.Contains($"POST /api/projects/{ProjectId:D}/assistant/changes/{change.Id:D}/apply", fixture.Api.Calls);
        Assert.Contains("After retouch", html);
        Assert.Empty(fixture.Js.Requests);
    }

    [Fact]
    public async Task RetouchApplyUndoReject_RefreshAuthoritativeJournal_AndPreserveBoardAndContext()
    {
        var first = Change();
        var rejected = Change();
        var api = new FakeApi { HasBoard = true, Changes = [first, rejected] };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.Call("ToggleSelection", "ada");
        await fixture.Call("ToggleSelection", SceneId.ToString("D"));
        await fixture.Call("ChangeAsync", first.Id, StudioChangeAction.Apply);
        await fixture.Call("ChangeAsync", first.Id, StudioChangeAction.Undo);
        Assert.Equal(first.Id, fixture.Field("focusChange"));
        Assert.Contains("Annulée", await fixture.Html(root));
        await fixture.Call("ChangeAsync", rejected.Id, StudioChangeAction.Reject);
        var html = await fixture.Html(root);
        Assert.Contains("Refusée", html);
        Assert.DoesNotContain(">Appliquer</button>", html);
        Assert.Contains("Retirer Ada", html);
        Assert.Contains("Retirer Scène 1", html);
        Assert.Equal(BoardId, fixture.Field("selectedBoard"));
        Assert.Equal(3, api.CommandBodies.Count);
        Assert.All(api.CommandBodies, body => Assert.Equal("<no body>", body));
        Assert.Equal(4, api.Calls.Count(call => call.EndsWith("/assistant/changes", StringComparison.Ordinal)));
        Assert.DoesNotContain(api.Calls, call => call.Contains("generate", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "Conflit de retouche", "Obsolète")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "HTTP 503", "Proposée")]
    public async Task RetouchFailure_RefreshesStateWithoutRetry_AndKeepsDraftAndAttachment(HttpStatusCode status, string error, string state)
    {
        var change = Change();
        var api = new FakeApi { Changes = [change], CommandFailure = status };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.Set("uploadId", "owner-upload-id");
        await fixture.Set("message", "Unsent author text");
        await fixture.Call("ToggleSelection", "ada");
        await fixture.Call("ChangeAsync", change.Id, StudioChangeAction.Apply);
        var html = await fixture.Html(root);
        Assert.Contains(error, html);
        Assert.Contains(state, html);
        Assert.Equal("Unsent author text", fixture.Field("message"));
        Assert.Equal("owner-upload-id", fixture.Field("uploadId"));
        Assert.Contains("Retirer Ada", html);
        Assert.Null(fixture.Field("focusChange"));
        Assert.Single(api.CommandBodies);
        Assert.False((bool)fixture.Field("busy")!);
    }

    [Fact]
    public async Task JournalReadFailure_IsIndependentAndBlocksCommands_UntilExplicitRefresh()
    {
        var change = Change();
        var api = new FakeApi { JournalFails = true, Changes = [change] };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        Assert.Contains("Le journal n'a pas pu être actualisé", await fixture.Html(root));
        Assert.Contains("Synthetic moment", await fixture.Html(root));
        await fixture.Call("ChangeAsync", change.Id, StudioChangeAction.Apply);
        Assert.Empty(api.CommandBodies);
        api.JournalFails = false;
        await fixture.Call("RefreshAsync");
        Assert.Contains("Après synthétique", await fixture.Html(root));
        Assert.Null(fixture.Field("journalError"));
        Assert.All(api.Calls, call => Assert.StartsWith("GET ", call));
    }

    [Fact]
    public async Task ChangeResult_IsOnlyANotification_JournalIsFetchedAfterTurnAndManualRefresh()
    {
        var api = new FakeApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var change = Change(StudioChangeState.Applied);
        fixture.Js.OnSend = request =>
        {
            api.Changes.Add(change);
            api.Conversation = new(1, [Turn(request.Message, "Saved") with
            {
                ClientTurnId = request.ClientTurnId,
                Events = [new(1, "change.result", JsonSerializer.SerializeToElement(new { changeId = change.Id }))]
            }]);
        };
        await fixture.Set("message", "Retouche ma case");
        await fixture.Call("SendAsync");
        var html = await fixture.Html(root);
        Assert.Contains("Appliquée", html);
        Assert.DoesNotContain(">Appliquer</button>", html);
        Assert.Equal(2, api.Calls.Count(call => call.EndsWith("/assistant/changes", StringComparison.Ordinal)));
        var turn = api.Conversation.Turns[0];
        await fixture.Set("pendingTurn", new StudioTurnRequest(turn.ClientTurnId, turn.Message, [], false));
        var calls = api.Calls.Count;
        await fixture.Component!.OnStudioEvent($"{turn.ClientTurnId:D}:2", "change.result",
            JsonSerializer.Serialize(new { changeId = Guid.NewGuid(), state = "Applied", after = "UNTRUSTED_DIFF" }));
        Assert.Equal(calls, api.Calls.Count);
        Assert.DoesNotContain("UNTRUSTED_DIFF", await fixture.Html(root));
        await fixture.Call("RefreshAsync");
        Assert.Equal(3, api.Calls.Count(call => call.EndsWith("/assistant/changes", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task OutdatedArtwork_IsConservative_AndDoesNotTreatUndoneOrProposedAsApplied()
    {
        var api = new FakeApi { HasBoard = true, Changes = [Change(), Change(StudioChangeState.Undone)] };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        Assert.DoesNotContain("Illustration à vérifier", await fixture.Html(root));
        api.Changes = [Change(StudioChangeState.Applied, kind: "visual-guidance.update") with
        { Target = new("character", "ada", "Ada"), Impact = new([1], 1) }];
        await fixture.Call("RefreshAsync");
        Assert.Contains("Illustration à vérifier", await fixture.Html(root));
        api.Changes = [];
        api.HasBoard = true;
        api.ScriptRevision = 2;
        await fixture.Call("RefreshAsync");
        Assert.Contains("Illustration à vérifier", await fixture.Html(root));
        Assert.Contains("data:image/png;base64", await fixture.Html(root));
        Assert.DoesNotContain(api.Calls, call => call.StartsWith("POST ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppliedChange_WithoutSavedPanelImage_DoesNotMarkArtworkOutdated(bool hasBoard)
    {
        var api = new FakeApi { HasBoard = hasBoard, HasPanelImage = false, ScriptRevision = 2,
            Changes = [Change(StudioChangeState.Applied)] };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("Appliquée", html);
        Assert.DoesNotContain("class=\"assistant-outdated\"", html);
        Assert.DoesNotContain("Provenance des illustrations inconnue", html);
        Assert.DoesNotContain(api.Calls, call => call == "GET /api/artifact/panel");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RefreshedCurrentArtwork_DoesNotInheritHistoricalScriptImpact(bool hasExpectedRevision)
    {
        var change = Change(StudioChangeState.Applied) with { Expected = hasExpectedRevision ? new(1) : null };
        var api = new FakeApi { HasBoard = true, ScriptRevision = 2, Changes = [change] };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        Assert.Contains("Illustration à vérifier", await fixture.Html(root));
        api.BoardScriptRevision = 2;
        api.BoardCreatedAt = DateTimeOffset.Parse("2026-12-28T09:00:00Z");
        await fixture.Call("RefreshAsync");
        var html = await fixture.Html(root);
        Assert.Contains("Appliquée", html);
        Assert.Contains("data:image/png;base64", html);
        Assert.DoesNotContain("class=\"assistant-outdated\"", html);
        Assert.Equal(BoardId, fixture.Field("selectedBoard"));
        Assert.All(api.Calls, call => Assert.StartsWith("GET ", call));
    }

    [Theory]
    [InlineData(2, 1, "révision du scénario différente")]
    [InlineData(1, 2, "données modifiées")]
    public async Task ArtworkComparison_UsesRecordedExpectedScript_NotJustTheHistoricalImpactList(
        int sourceRevision, int expectedRevision, string expectedLabel)
    {
        var api = new FakeApi { HasBoard = true, ScriptRevision = 3, BoardScriptRevision = sourceRevision,
            Changes = [Change(StudioChangeState.Applied) with { Expected = new(expectedRevision) }] };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("Illustration à vérifier · " + expectedLabel, html);
        if (sourceRevision > expectedRevision) Assert.DoesNotContain("Illustration à vérifier · données modifiées", html);
        var recorded = Assert.Single((IReadOnlyList<StudioChange>)fixture.Field("changes")!);
        Assert.Equal(expectedRevision, recorded.Expected?.Script);
    }

    [Theory]
    [InlineData(7, "Illustration à vérifier · données modifiées")]
    [InlineData(9, "Illustration · provenance incertaine, impact à vérifier")]
    public async Task NonScriptArtworkImpact_UsesBoardTimestamp_WithoutTreatingProposalTimeAsApplicationTime(int boardHour, string warning)
    {
        var api = new FakeApi { HasBoard = true, BoardCreatedAt = new(2026, 12, 28, boardHour, 0, 0, TimeSpan.Zero),
            Changes = [Change(StudioChangeState.Applied, kind: "visual-guidance.update")] };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains(warning, html);
        if (boardHour > 8) Assert.DoesNotContain("Illustration à vérifier · données modifiées", html);
    }

    [Fact]
    public async Task SavedArtworkWithoutStoryboardProvenance_ShowsUncertainty_NotAnImpactClaim()
    {
        await using var fixture = new Fixture(new FakeApi { HasBoard = true, BoardScriptRevision = null,
            Changes = [Change(StudioChangeState.Applied)] });
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("Provenance des illustrations inconnue", html);
        Assert.Contains("aucune absence d'impact n'est garantie", html);
        Assert.DoesNotContain("Illustration à vérifier · données modifiées", html);
    }

    [Fact]
    public async Task PaidProposal_ExplicitlyRequiresAuthorConfirmation_WithoutAutomaticCommand()
    {
        await using var fixture = new Fixture(new FakeApi { Changes = [Change(risk: StudioChangeRisk.Paid)] });
        var root = await fixture.Render(ProjectId);
        Assert.Contains("Modification importante, payante ou destructive : votre confirmation par le bouton Appliquer est requise.",
            await fixture.Html(root));
        Assert.Empty(fixture.Api.CommandBodies);
        Assert.Empty(fixture.Js.Requests);
    }

    [Fact]
    public async Task Upload_UsesAuthenticatedExistingClient_AndOnlyUploadIdTravelsWithTheTurn()
    {
        var api = new FakeApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.Call("UploadAsync", new InputFileChangeEventArgs([new SyntheticFile()]));
        Assert.Contains("POST /api/references", api.Calls);
        Assert.Equal("owner-upload-id", fixture.Field("uploadId"));
        Assert.Contains("Je ne vois pas les photos : vérifiez que la référence ne contredit pas votre description.", await fixture.Html(root));
        await fixture.Call("SuggestReference");
        Assert.Equal("", fixture.Field("message"));
        await fixture.Call("ToggleSelection", "ada");
        await fixture.Call("SuggestReference");
        Assert.Contains("@Ada", (string)fixture.Field("message")!);
        Assert.Empty(fixture.Js.Requests);
        fixture.Js.FailNext = true;
        await fixture.Call("SendAsync");
        var request = Assert.Single(fixture.Js.Requests);
        Assert.Equal("owner-upload-id", request.UploadId);
        Assert.Equal(["ada"], request.Selections);
        var json = JsonSerializer.Serialize(request, JsonSerializerOptions.Web);
        Assert.DoesNotContain("private-photo", json);
        Assert.DoesNotContain("SYNTHETIC_PHOTO_BYTES", json);
        Assert.Equal("owner-upload-id", fixture.Field("uploadId"));
        Assert.Equal(request.Message, fixture.Field("message"));
        api.UploadFails = true;
        await fixture.Call("UploadAsync", new InputFileChangeEventArgs([new SyntheticFile()]));
        Assert.Equal("owner-upload-id", fixture.Field("uploadId"));
        Assert.Contains("n'a pas pu être téléversée", await fixture.Html(root));
        fixture.Js.OnSend = sent => api.Conversation = new(1, [Turn(sent.Message, "Recorded success") with
        { ClientTurnId = sent.ClientTurnId, UploadId = sent.UploadId }]);
        await fixture.Call("SendAsync");
        Assert.Null(fixture.Field("uploadId"));
        Assert.Equal("", fixture.Field("message"));
        Assert.Contains("Retirer Ada", await fixture.Html(root));
    }

    [Fact]
    public async Task RecordedTurnError_DoesNotDiscardAttachmentOrNewComposerEdits()
    {
        var api = new FakeApi();
        await using var fixture = new Fixture(api);
        await fixture.Render(ProjectId);
        await fixture.Set("uploadId", "owner-upload-id");
        await fixture.Set("message", "Author draft");
        fixture.Js.OnSend = sent => api.Conversation = new(1, [Turn(sent.Message, "Saved") with
        {
            ClientTurnId = sent.ClientTurnId, UploadId = sent.UploadId,
            Events = [new(1, "turn.error", JsonSerializer.SerializeToElement(new { code = "invalid_intent" }))]
        }]);
        await fixture.Call("SendAsync");
        Assert.Equal("owner-upload-id", fixture.Field("uploadId"));
        Assert.Equal("Author draft", fixture.Field("message"));
        Assert.True((bool)fixture.Property("HasUnsavedWork")!);
    }

    [Fact]
    public async Task MissingReview_DoesNotCallPaidApiUntilClick_ThenUsesCurrentRevisionAndExplicitDecisions()
    {
        var review = SavedReview();
        var api = new FakeApi { Review = review, Conversation = ReviewConversation(null) };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("Lancer une revue du scénario (appel payant)", html);
        Assert.DoesNotContain("Synthetic finding", html);
        Assert.All(api.Calls, call => Assert.StartsWith("GET ", call));
        await fixture.CallReview("ReviewAsync");
        html = await fixture.Html(root);
        Assert.Contains("Synthetic finding", html);
        Assert.DoesNotContain("Aucune revue enregistrée disponible", html);
        Assert.Contains($"id=\"comic-script-{PanelId:N}\"", html);
        Assert.Equal(1, api.ReviewRequest.GetProperty("scriptRevision").GetInt32());
        Assert.Contains("POST /api/projects/" + ProjectId.ToString("D") + "/comic-script/review", api.Calls);
        Assert.DoesNotContain(api.Calls, call => call.StartsWith("PUT ", StringComparison.Ordinal));
        await fixture.CallReview("DecideAsync", review.Findings[0].Id, "accepted");
        html = await fixture.Html(root);
        Assert.Contains("Conseil accepté", html);
        Assert.Contains("Synthetic moment", html);
        Assert.Single(api.Calls, call => call.StartsWith("PUT ", StringComparison.Ordinal));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "aria-live=\"polite\""));
    }

    [Fact]
    public async Task SavedReviewAndContinuity_RenderReadResultsWithoutPaidCalls_AndRejectStaleReview()
    {
        var review = SavedReview();
        var api = new FakeApi { Conversation = ReviewConversation(review) };
        var turn = api.Conversation.Turns[0];
        api.Conversation = new(1, [turn with { Events = turn.Events.Append(new(2, "read.result",
            JsonSerializer.SerializeToElement(new
            {
                name = "check_continuity", result = new
                { requiresReview = true, stale = true, warnings = new[] { new { message = "Synthetic continuity warning" } } }
            }))).ToArray() }]);
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("Synthetic finding", html);
        Assert.Contains("Synthetic continuity warning", html);
        Assert.Contains("Une revue à jour est nécessaire", html);
        Assert.Contains("Ces données sont obsolètes", html);
        Assert.DoesNotContain("Lancer une revue du scénario (appel payant)", html);
        api.ScriptRevision = 2;
        await fixture.Call("RefreshAsync");
        html = await fixture.Html(root);
        Assert.DoesNotContain("Synthetic finding", html);
        Assert.Contains("La relecture enregistrée est obsolète", html);
        Assert.Contains("Actualiser la relecture", html);
        Assert.All(api.Calls, call => Assert.StartsWith("GET ", call));
    }

    [Fact]
    public async Task OlderConversationReviewSnapshot_DoesNotEraseNewerConfirmedFindingDecision()
    {
        var review = SavedReview();
        var api = new FakeApi { Review = review, Conversation = ReviewConversation(review) };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.CallReview("DecideAsync", review.Findings[0].Id, "accepted");
        Assert.Contains("Conseil accepté", await fixture.Html(root));
        await fixture.Call("RefreshAsync");
        Assert.Contains("Conseil accepté", await fixture.Html(root));
        Assert.Single(api.Calls, call => call.StartsWith("PUT ", StringComparison.Ordinal));
        Assert.DoesNotContain(api.Calls, call => call.StartsWith("POST ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReviewSse_PublishesSavedFindingsImmediately_WithoutAdditionalHttpOrPaidCall()
    {
        await using var fixture = new Fixture(new FakeApi());
        var root = await fixture.Render(ProjectId);
        var request = new StudioTurnRequest(Guid.NewGuid(), "Lis la revue", [], false);
        await fixture.Set("pendingTurn", request);
        await fixture.Component!.OnStudioEvent($"{request.ClientTurnId:D}:1", "turn.started", "{}");
        var calls = fixture.Api.Calls.Count;
        await fixture.Component.OnStudioEvent($"{request.ClientTurnId:D}:2", "review.result",
            JsonSerializer.Serialize(new { review = SavedReview(), requiresAuthorAction = false }, JsonSerializerOptions.Web));
        Assert.Contains("Synthetic finding", await fixture.Html(root));
        Assert.Equal(calls, fixture.Api.Calls.Count);
        Assert.Empty(fixture.Js.Requests);
    }

    [Fact]
    public async Task ContinuityWithoutSavedStates_DoesNotClaimSuccessfulReview()
    {
        var api = new FakeApi { Conversation = new(1, [Turn("Lis la continuité", "") with { Events =
            [new(1, "read.result", JsonSerializer.SerializeToElement(new
            { name = "check_continuity", result = new { requiresReview = false, hasSavedStates = false, warnings = Array.Empty<object>() } }))] }]) };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("Aucun état de continuité enregistré", html);
        Assert.Contains("Cela ne garantit pas l'absence de problème", html);
        Assert.Contains("sans actualisation automatique", html);
        Assert.All(api.Calls, call => Assert.StartsWith("GET ", call));
    }

    [Fact]
    public async Task PendingCommand_BlocksOverlap_AndLateCompletionDoesNotUpdateAnotherRoute()
    {
        var change = Change();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new FakeApi { Changes = [change], CommandGate = gate };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var command = fixture.Call("ChangeAsync", change.Id, StudioChangeAction.Apply);
        Assert.True((bool)fixture.Field("busy")!);
        Assert.True((bool)fixture.Property("HasUnsavedWork")!);
        await fixture.Call("ChangeAsync", change.Id, StudioChangeAction.Apply);
        Assert.Single(api.CommandBodies);
        Assert.Matches("disabled[^>]*>Appliquer</button>", await fixture.Html(root));
        await fixture.ChangeProject(Guid.NewGuid());
        gate.SetResult();
        await command;
        Assert.Null(fixture.Field("focusChange"));
        Assert.Empty((IReadOnlyList<StudioChange>)fixture.Field("changes")!);
        Assert.DoesNotContain("After retouch", await fixture.Html(root));
        Assert.False((bool)fixture.Field("busy")!);
    }

    [Fact]
    public async Task Disposal_CancelsPendingCommand_WithoutRefetchOrAutomaticRetry()
    {
        var change = Change();
        var api = new FakeApi { Changes = [change],
            CommandGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var fixture = new Fixture(api);
        await fixture.Render(ProjectId);
        var command = fixture.Call("ChangeAsync", change.Id, StudioChangeAction.Apply);
        var calls = api.Calls.Count;
        await fixture.DisposeAsync();
        await command.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(calls, api.Calls.Count);
        Assert.Single(api.CommandBodies);
        Assert.Equal(StudioChangeState.Proposed, api.Changes[0].State);
    }

    [Fact]
    public async Task DraftNavigationGuard_RequiresExplicitChoice()
    {
        await using var fixture = new Fixture(new FakeApi());
        await fixture.Render(ProjectId);
        await fixture.Set("message", "Unsent draft");
        var context = new LocationChangingContext
        {
            TargetLocation = "https://studio.test/projects", HistoryEntryState = null,
            IsNavigationIntercepted = false, CancellationToken = default
        };
        var navigation = fixture.Call("BeforeNavigationAsync", context);
        await fixture.CloseDialog(false);
        await navigation;
        Assert.True((bool)typeof(LocationChangingContext).GetProperty("DidPreventNavigation",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(context)!);
        Assert.Equal("Unsent draft", fixture.Field("message"));
    }

    [Fact]
    public async Task ClarificationQuickReplies_PrepareComposerAndSavedContext_WithoutSending()
    {
        var api = new FakeApi { Conversation = new(1, [Turn("Retouche ceci", "") with { Events =
            [new(1, "message.delta", JsonSerializer.SerializeToElement(new
            { kind = "clarification", text = "Quel élément et quelle modification souhaitez-vous ?" }))] }]) };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("Réponses rapides de clarification", html);
        Assert.Contains(">Utiliser la case 1</button>", html);
        Assert.Contains(">Utiliser Ada</button>", html);
        var calls = api.Calls.Count;
        await fixture.Call("QuickReply", "Concernant la case 1 : ", PanelId.ToString("D"));
        await fixture.Call("QuickReply", "Concernant @Ada : ", "ada");
        html = await fixture.Html(root);
        Assert.Contains("Retirer Case 1", html);
        Assert.Contains("Retirer Ada", html);
        Assert.Contains("Concernant @Ada", (string)fixture.Field("message")!);
        Assert.Equal("composer", fixture.Field("focusSection"));
        Assert.Equal(calls, api.Calls.Count);
        Assert.Empty(fixture.Js.Requests);
        var draft = fixture.Field("message");
        await fixture.Call("QuickReply", "Unknown target", Guid.NewGuid().ToString("D"));
        Assert.Equal(draft, fixture.Field("message"));
    }

    [Fact]
    public async Task UnsupportedMessage_DisplaysServerLimitation_WithoutInventingMutationOrQuickReplies()
    {
        const string limitation = "Je travaille à partir des textes sauvegardés, pas des pixels. Aucune modification n'a été appliquée.";
        var api = new FakeApi { Conversation = new(1, [Turn("Analyse la photo", "") with { Events =
            [new(1, "message.delta", JsonSerializer.SerializeToElement(new { kind = "unsupported", text = limitation }))] }]) };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains(limitation, html);
        Assert.DoesNotContain("Réponses rapides de clarification", html);
        Assert.All(api.Calls, call => Assert.StartsWith("GET ", call));
    }

    private static ComicScriptReview SavedReview() =>
        new(1, Guid.NewGuid(), 1, 1, null,
            [new(Guid.NewGuid(), SceneId, PanelId, "skipped-action", "minor", "Synthetic finding",
                "Synthetic suggestion", "medium", null)]);

    private static StudioConversation ReviewConversation(ComicScriptReview? review) =>
        new(1, [Turn("Lis la revue", "") with { Events =
            [new(1, "review.result", JsonSerializer.SerializeToElement(new { review, requiresAuthorAction = review is null }))] }]);

    private sealed class SyntheticFile : IBrowserFile
    {
        public string Name => "private-photo.jpg";
        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
        public long Size => 21;
        public string ContentType => "image/jpeg";
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default)
        {
            Assert.Equal(10 * 1024 * 1024, maxAllowedSize);
            return new MemoryStream(Encoding.UTF8.GetBytes("SYNTHETIC_PHOTO_BYTES"));
        }
    }
}
