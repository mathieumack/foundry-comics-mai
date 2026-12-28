using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Pages;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Radzen;
using Xunit;

namespace MaiImageGenerator.Tests;

public sealed partial class StudioRenderingTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid PanelId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid BoardId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid SceneId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid SecondPanelId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid BookId = Guid.Parse("77777777-7777-7777-7777-777777777777");

    [Fact]
    public async Task UnavailableStudio_DoesNotReadProjectOrOpenStream_AndOffersNoClassicEditor()
    {
        await using var fixture = new Fixture(new FakeApi { CapabilitiesFail = true });
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("Studio indisponible", html);
        Assert.Contains("Aucun éditeur de secours n'est proposé", html);
        Assert.Matches("href=\"/projects\"[^>]*>Retour à mes histoires", html);
        Assert.DoesNotContain("Atelier classique", html);
        Assert.DoesNotContain("href=\"/new", html);
        Assert.DoesNotContain($"href=\"/projects/{ProjectId:D}", html);
        Assert.Single(fixture.Api.Calls);
        Assert.Empty(fixture.Js.Requests);
    }

    [Fact]
    public async Task FailedCapability_KeepsLibraryAndStudioCreationLinks_WithoutClassicEntries()
    {
        await using var fixture = new Fixture(new FakeApi { CapabilitiesFail = true });
        var root = await fixture.RenderProjects();
        var html = await fixture.Html(root);
        Assert.Contains("Synthetic story", html);
        Assert.Contains($"class=\"project-card-link\" href=\"/studio/{ProjectId:D}\"", html);
        Assert.Contains("href=\"/studio\"", html);
        Assert.Contains("href=\"/studio?type=book\"", html);
        Assert.DoesNotContain("href=\"/new", html);
        Assert.DoesNotContain("Atelier classique", html);
        Assert.DoesNotContain("role=\"alert\"", html);
        Assert.All(fixture.Api.Calls, c => Assert.StartsWith("GET ", c));
        Assert.DoesNotContain(fixture.Api.Calls, call => call.Contains("/assistant/capabilities", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/", false)]
    [InlineData("/projects", false)]
    [InlineData("/", true)]
    [InlineData("/projects", true)]
    public async Task Library_OpensEveryComicAndBookInStudio_AndOffersStudioCreationOnly(string route, bool empty)
    {
        await using var fixture = new Fixture(new FakeApi { EmptyLibrary = empty, IncludeBook = true });
        var root = await fixture.RenderProjects(route);
        var html = await fixture.Html(root);
        Assert.Contains("href=\"/studio\"", html);
        Assert.Contains("href=\"/studio?type=book\"", html);
        Assert.Contains("href=\"/studio?inspire=true\"", html);
        Assert.DoesNotContain("href=\"/new", html);
        Assert.DoesNotContain("href=\"/boards/new", html);
        Assert.DoesNotContain("Atelier classique", html);
        if (!empty)
        {
            Assert.Contains($"class=\"project-card-link\" href=\"/studio/{ProjectId:D}\"", html);
            Assert.Contains($"class=\"project-card-link\" href=\"/studio/{BookId:D}\"", html);
            Assert.DoesNotContain($"/projects/{BookId:D}/book", html);
        }
        Assert.All(fixture.Api.Calls, c => Assert.StartsWith("GET ", c));
        Assert.Empty(fixture.Js.Requests);
    }

    [Fact]
    public async Task CapabilityFailureAfterProjectSwitch_ShowsUnavailableWithoutFallbackEditor()
    {
        var api = new FakeApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        api.CapabilitiesFail = true;
        var next = Guid.Parse("66666666-6666-6666-6666-666666666666");
        await fixture.ChangeProject(next);
        var html = await fixture.Html(root);
        Assert.Contains("Studio indisponible", html);
        Assert.Matches("href=\"/projects\"[^>]*>Retour à mes histoires", html);
        Assert.DoesNotContain("Atelier classique", html);
        Assert.DoesNotContain($"href=\"/projects/{next:D}", html);
        Assert.DoesNotContain("Synthetic moment", html);
        Assert.Empty(fixture.Js.Requests);
    }

    [Fact]
    public async Task IdeaBox_HasNoWizard_AndAnnouncesInferredChoices()
    {
        await using var fixture = new Fixture(new FakeApi());
        var root = await fixture.Render(null);
        await fixture.Set("idea", "Une aventure manga. Un chat entre dans un jardin.");
        var html = await fixture.Html(root);
        Assert.Contains("page de six cases · Manga · Une aventure manga", html);
        Assert.Contains("Démarrer et préparer", html);
        Assert.Contains("<select id=\"assistant-story-type\"", html);
        Assert.Contains("BD illustrée", html);
        Assert.Contains("Livre illustré", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "role=\"log\""));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "aria-live=\"polite\""));
        await fixture.Call("CreateAsync");
        Assert.Equal("Une aventure manga", fixture.Api.Created!.Title);
        Assert.Equal("Manga", fixture.Api.Created.Context);
        Assert.Equal("Une aventure manga. Un chat entre dans un jardin.", fixture.Initial.Idea);
        Assert.EndsWith($"/studio/{ProjectId:D}", fixture.Navigation.Uri);
    }

    [Fact]
    public async Task Reload_RestoresConversation_AndNeverAutomaticallyReissuesInitialIdea()
    {
        var api = new FakeApi();
        api.Conversation = new(1, [Turn("Persisted author request", "Persisted assistant reply")]);
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.WaitForArtwork();
        var html = await fixture.Html(root);
        Assert.Contains("Persisted author request", html);
        Assert.Contains("Persisted assistant reply", html);
        Assert.Contains("Photo manquante", html);
        Assert.Contains("Aucune illustration générée", html);
        Assert.DoesNotContain("Préparer mon idée sauvegardée", html);
        Assert.Empty(fixture.Js.Requests);
        Assert.All(api.Calls, c => Assert.StartsWith("GET ", c));
    }

    [Fact]
    public async Task BookStudio_RendersSavedChapterContextProseAndAuthenticatedIllustration()
    {
        var api = new FakeApi
        {
            ProjectType = ProjectType.Book,
            BookPlan = new(GenerationStatus.Completed, false, null,
            [
                new("chapter-one", 1, "The moon garden", "A seed wakes.", "Ada finds it.",
                    "The garden remembers.", "Write prose.", "Saved chapter prose.",
                    GenerationStatus.Completed, null, "Moonlit garden", new(
                        $"api/projects/{ProjectId:D}/book/chapters/chapter-one/image", UriKind.Relative),
                    GenerationStatus.Completed, null, CharacterIds: ["ada"])
            ], Revision: 7)
        };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);

        Assert.Contains("Chapitres du livre", html);
        Assert.Contains("Chapitre 1 · The moon garden", html);
        Assert.Contains("Saved chapter prose.", html);
        Assert.Contains("Ada", html);
        Assert.Contains("Photo manquante", html);
        Assert.Contains("data:image/png;base64,", html);
        Assert.Contains($"GET /api/projects/{ProjectId:D}/book/chapters/chapter-one/image", api.Calls);
        Assert.DoesNotContain("Aucune illustration générée", html);
    }

    [Fact]
    public async Task BookImage_VerifyDownloadsChangedBytesAtSameUri_AndRetainsSuccessOnFailure()
    {
        var api = BookApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var oldData = Convert.ToBase64String(api.BookImageBytes);
        Assert.Contains(oldData, await fixture.Html(root));

        api.BookImageBytes = [4, 5, 6];
        await fixture.Call("VerifyGenerationAsync");

        var html = await fixture.Html(root);
        Assert.Contains("data:image/png;base64,BAUG", html);
        Assert.DoesNotContain(oldData, html);
        Assert.Equal(2, api.BookImageRequests.Count);
        Assert.Equal(2, api.BookImageRequests.Distinct().Count()); // The browser cache must not reuse stable-URI bytes.
        Assert.All(api.BookImageAuthorizations, value => Assert.Equal("Bearer synthetic-download-token", value));

        api.BookImageFails = true;
        await fixture.Call("VerifyGenerationAsync");
        html = await fixture.Html(root);
        Assert.Contains("data:image/png;base64,BAUG", html);
        Assert.Contains("L’illustration du chapitre n’a pas pu être chargée", html);
        Assert.Contains("Saved chapter prose.", html);
        Assert.All(api.Calls, call => Assert.StartsWith("GET ", call));
    }

    [Fact]
    public async Task BookImage_InitialFailureKeepsText_AndExplicitVerifyRetriesDownload()
    {
        var api = BookApi();
        api.BookImageFails = true;
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        Assert.Contains("L’illustration du chapitre n’a pas pu être chargée", await fixture.Html(root));
        Assert.Contains("Saved chapter prose.", await fixture.Html(root));
        api.BookImageFails = false;
        await fixture.Call("VerifyGenerationAsync");
        Assert.Contains("data:image/png;base64,", await fixture.Html(root));
        Assert.DoesNotContain("n’a pas pu être chargée", await fixture.Html(root));
        Assert.Equal("chapter-one", fixture.Field("selectedChapterId"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BookImage_LateChapterDownloadCannotInstallBytesOrErrors(bool fails)
    {
        var api = BookApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var gate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        api.BookImageGate = gate;
        AdvanceBookImageUri(api, 2);
        var refresh = fixture.Call("VerifyGenerationAsync");
        await fixture.Until(() => api.BookImageRequests.Count == 2);
        await fixture.Call("SelectBookChapterAsync", "chapter-two");
        var before = await fixture.Html(root);
        gate.SetResult(fails ? new(HttpStatusCode.ServiceUnavailable) : ImageResponse([9, 9, 9]));
        await refresh;

        var html = await fixture.Html(root);
        Assert.Equal(before, html);
        Assert.DoesNotContain("CQkJ", html);
        Assert.DoesNotContain("n’a pas pu être chargée", html);
        await fixture.Call("SelectBookChapterAsync", "chapter-one");
        Assert.DoesNotContain("CQkJ", await fixture.Html(root));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BookImage_LateProjectLoadCannotInstallBytesOrErrors_EvenWithSameChapterId(bool fails, bool returnToOriginal)
    {
        var api = BookApi();
        api.RespondWithRoutedProjectId = true;
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var gate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        api.BookImageGate = gate;
        AdvanceBookImageUri(api, 2);
        var refresh = fixture.Call("VerifyGenerationAsync");
        await fixture.Until(() => api.BookImageRequests.Count == 2);
        await fixture.ChangeProject(BookId);
        if (returnToOriginal) await fixture.ChangeProject(ProjectId);
        var before = await fixture.Html(root);
        gate.SetResult(fails ? new(HttpStatusCode.ServiceUnavailable) : ImageResponse([9, 9, 9]));
        await refresh;

        Assert.Equal(before, await fixture.Html(root));
        Assert.DoesNotContain("CQkJ", await fixture.Html(root));
        Assert.DoesNotContain("n’a pas pu être chargée", await fixture.Html(root));
    }

    [Fact]
    public async Task BookImage_NewerRefreshWinsWhenEarlierDownloadFinishesLast()
    {
        var api = BookApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var gate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        api.BookImageGate = gate;
        AdvanceBookImageUri(api, 2);
        var earlier = fixture.Call("VerifyGenerationAsync");
        await fixture.Until(() => api.BookImageRequests.Count == 2);
        api.BookImageBytes = [4, 5, 6];
        AdvanceBookImageUri(api, 3);
        await fixture.Call("VerifyGenerationAsync");
        gate.SetResult(ImageResponse([9, 9, 9]));
        await earlier;
        Assert.Contains("data:image/png;base64,BAUG", await fixture.Html(root));
        Assert.DoesNotContain("CQkJ", await fixture.Html(root));
    }

    private static void AdvanceBookImageUri(FakeApi api, int version) =>
        api.BookPlan = api.BookPlan! with { Chapters = api.BookPlan!.Chapters.Select(chapter =>
            chapter.ImageUri is null ? chapter : chapter with
            { ImageUri = new($"api/projects/{ProjectId:D}/book/chapters/{chapter.Id}/image?v={version}", UriKind.Relative) }).ToArray() };

    private static FakeApi BookApi() => new()
    {
        ProjectType = ProjectType.Book,
        BookPlan = new(GenerationStatus.Completed, false, null,
        [
            new("chapter-two", 2, "The return", "Back home.", "", "", null, "Second chapter prose.",
                GenerationStatus.Completed, null, null, null, GenerationStatus.Pending, null, CharacterIds: ["ada"]),
            new("chapter-one", 1, "The moon garden", "A seed wakes.", "", "", null, "Saved chapter prose.",
                GenerationStatus.Completed, null, null,
                new($"api/projects/{ProjectId:D}/book/chapters/chapter-one/image", UriKind.Relative),
                GenerationStatus.Completed, null, CharacterIds: ["ada"])
        ], Revision: 7)
    };

    private static HttpResponseMessage ImageResponse(byte[] bytes) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(bytes) { Headers = { ContentType = new("image/png") } }
    };

    [Fact]
    public async Task BookChapterRail_ContextNarrationDictationAndExport_KeepExactTargetsWithoutAutoplay()
    {
        var api = BookApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.True(html.IndexOf("Chapitre 1 · The moon garden", StringComparison.Ordinal) <
            html.IndexOf("Chapitre 2 · The return", StringComparison.Ordinal));
        await fixture.Call("SelectBookChapterAsync", "chapter-two");
        await fixture.Call("ToggleSelection", "ada");
        html = await fixture.Html(root);
        Assert.Contains("Retirer Chapitre 2 · The return", html);
        Assert.Contains("Retirer Ada", html);
        Assert.Contains("Second chapter prose.", html);
        Assert.DoesNotContain("Saved chapter prose.", html);
        Assert.Contains("aria-current=\"page\"", html);
        await fixture.Call("MessageChanged", new ChangeEventArgs { Value = "Résume ce chapitre." });
        await fixture.Call("SendAsync");
        Assert.Equal(["chapter-two", "ada"], Assert.Single(fixture.Js.Requests).Selections);

        await fixture.Call("OpenNarrationAsync", "chapter-two");
        Assert.Equal(new NarrationSource(ProjectId, ChapterId: "chapter-two"), fixture.Child<NarrationBar>().Source);
        Assert.Contains($"GET /api/projects/{ProjectId:D}/book/chapters/chapter-two/narration", api.Calls);
        Assert.Contains("Synthetic saved transcript", await fixture.Html(root));
        Assert.False(fixture.Child<NarrationBar>().AnnounceStatus);
        Assert.Equal("narration", fixture.Field("focusSection"));
        Assert.DoesNotContain("maiNarration.play", fixture.Js.Calls);
        Assert.DoesNotContain(api.Calls, call => call.EndsWith("/audio", StringComparison.Ordinal));
        await fixture.Call("SelectBookChapterAsync", "chapter-one");
        Assert.False((bool)fixture.Field("narrationOpen")!);
        Assert.Equal("chapter-one", fixture.Field("selectedChapterId"));

        var dictation = fixture.Child<DictationButton>();
        Assert.Equal(ProjectId, dictation.ProjectId);
        Assert.Equal("assistant-message", dictation.TargetId);
        Assert.False(dictation.AnnounceStatus);
        await fixture.CallChild(dictation, "OnAfterRenderAsync", true);
        html = await fixture.Html(root);
        Assert.Contains(">Dicter", html);
        Assert.DoesNotContain("maiDictation.start", fixture.Js.Calls);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "aria-live=\"polite\""));

        await fixture.Call("OpenExportsAsync");
        Assert.Equal("exports", fixture.Field("focusSection"));
        var export = fixture.Child<EpubExportButton>();
        Assert.False(export.Disabled);
        Assert.Equal(ProjectId, export.ProjectId);
        await fixture.CallChild(export, "ExportAsync");
        Assert.Contains($"GET /api/projects/{ProjectId:D}/export/epub", api.Calls);
        Assert.Equal("synthetic-book.epub", fixture.Js.DownloadName);
        Assert.Equal(new byte[] { 80, 75, 3, 4 }, fixture.Js.DownloadBytes);
    }

    [Fact]
    public async Task BookExport_FailureIsExplicit_AndActiveOrMissingProsePreventsDownload()
    {
        var api = BookApi();
        api.EpubFails = true;
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.CallChild(fixture.Child<EpubExportButton>(), "ExportAsync");
        Assert.Contains("Export EPUB impossible", await fixture.Html(root));
        Assert.DoesNotContain("maiStudio.downloadFile", fixture.Js.Calls);
        var downloads = api.Calls.Count(call => call.EndsWith("/export/epub", StringComparison.Ordinal));
        api.BookPlan = api.BookPlan! with { Chapters = api.BookPlan.Chapters.Select(chapter =>
            chapter with { ImageStatus = GenerationStatus.Processing }).ToArray() };
        await fixture.Call("RefreshAsync");
        await fixture.Html(root);
        Assert.True(fixture.Child<EpubExportButton>().Disabled);
        await fixture.CallChild(fixture.Child<EpubExportButton>(), "ExportAsync");
        Assert.Equal(downloads, api.Calls.Count(call => call.EndsWith("/export/epub", StringComparison.Ordinal)));
        api.BookPlan = api.BookPlan with { Chapters = api.BookPlan.Chapters.Select(chapter =>
            chapter with { Prose = "", ImageStatus = GenerationStatus.Pending }).ToArray() };
        await fixture.Call("RefreshAsync");
        await fixture.Html(root);
        Assert.True(fixture.Child<EpubExportButton>().Disabled);
    }

    [Fact]
    public async Task BookDictation_ExplicitCaptureUploadsForRoutedProjectAndInsertsOnlyIntoComposer()
    {
        var api = BookApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var dictation = fixture.Child<DictationButton>();
        await fixture.CallChild(dictation, "OnAfterRenderAsync", true);
        Assert.DoesNotContain("maiDictation.start", fixture.Js.Calls);
        await fixture.CallChild(dictation, "ToggleAsync");
        Assert.Empty(fixture.Js.Requests);
        await fixture.CallChild(dictation, "ToggleAsync");
        Assert.Equal(ProjectId.ToString("D"), api.TranscriptionProjectId);
        Assert.Equal("assistant-message", fixture.Js.InsertionTarget);
        Assert.Equal("Synthetic dictated book request", fixture.Js.InsertedText);
        Assert.Empty(fixture.Js.Requests); // Insertion is not an assistant send or generation consent.
        Assert.Contains("Saved chapter prose.", await fixture.Html(root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BookNarration_AudioDownloadRequiresExplicitPlay_UsesExactChapterAndRetainsTranscriptOnFailure(bool fails)
    {
        var api = BookApi();
        api.NarrationAudioFails = fails;
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.Call("OpenNarrationAsync", "chapter-two");
        var narration = fixture.Child<NarrationBar>();
        await fixture.CallChild(narration, "OnAfterRenderAsync", true);
        Assert.Equal(0, api.NarrationAudioRequests);
        Assert.DoesNotContain("maiNarration.play", fixture.Js.Calls);
        await fixture.CallChild(narration, "ToggleAsync");
        await fixture.Until(() => api.NarrationAudioRequests == 1);
        Assert.Contains($"POST /api/projects/{ProjectId:D}/book/chapters/chapter-two/narration/audio", api.Calls);
        Assert.Equal("Bearer synthetic-download-token", api.NarrationAudioAuthorization);
        Assert.Equal("synthetic-plan", api.NarrationAudioBody.GetProperty("planHash").GetString());
        var html = await fixture.Html(root);
        Assert.Contains("Synthetic saved transcript", html);
        if (fails)
        {
            Assert.Contains("La narration est momentanément indisponible", html);
            Assert.Null(fixture.Js.NarrationBytes);
        }
        else
        {
            await fixture.Until(() => fixture.Js.NarrationBytes is not null);
            Assert.Equal(new byte[] { 1, 2, 3 }, fixture.Js.NarrationBytes);
            await fixture.OnUi(narration.StopAsync);
        }
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "aria-live=\"polite\""));
    }

    [Fact]
    public async Task BookProseProposalAndConfirmation_AnnounceRewriteCountTargetAndReplacement_NotCandidateSelection()
    {
        var api = BookApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var chapter = api.BookPlan!.Chapters.Single(item => item.Id == "chapter-one");
        await fixture.Call("ProposeBookProseRewriteAsync", chapter);
        await fixture.Html(root);
        Assert.Contains("1 réécriture(s) · chapitres : chapter-one", (string)fixture.Field("announcement")!);
        Assert.DoesNotContain("image(s)", (string)fixture.Field("announcement")!);
        await fixture.OnUi(() => fixture.Child<StudioGenerationCard>().Confirm.InvokeAsync());
        var html = await fixture.Html(root);
        Assert.Contains("1 réécriture(s) · chapitres : chapter-one", (string)fixture.Field("announcement")!);
        Assert.Contains("sans sélection de version", (string)fixture.Field("announcement")!);
        Assert.Contains("1 terminée(s) · 0 échec(s) / 1 réécriture(s)", html);
        Assert.DoesNotContain("une image candidate n'est pas sélectionnée", html);
        var confirmed = fixture.Field("announcement");
        await fixture.Call("VerifyGenerationAsync");
        Assert.Equal(confirmed, fixture.Field("announcement")); // Unchanged artwork is not a prose image arrival.
    }

    [Theory]
    [InlineData("resend", false)]
    [InlineData("retry", false)]
    [InlineData("retry", true)]
    public async Task BookRecovery_CancelEitherConfirmationNeverSends(string action, bool cancelSecond)
    {
        var api = BookApi();
        api.Conversation = BookRecoveryConversation(action);
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        Assert.Contains(action == "retry" ? "Autoriser une nouvelle préparation" : "Renvoyer le message enregistré", await fixture.Html(root));
        Assert.Empty(api.BookRecoveryBodies);
        var recovery = fixture.Call("RecoverBookAsync", api.Conversation.Turns[0].ClientTurnId, action, BookId);
        if (cancelSecond) { await fixture.CloseDialog(true); await fixture.Until(() => fixture.DialogMessages.Count == 2); }
        await fixture.CloseDialog(false);
        await recovery;
        Assert.Empty(api.BookRecoveryBodies);
        if (cancelSecond) Assert.Contains("coût supplémentaire", fixture.DialogMessages[1]);
        Assert.False((bool)fixture.Field("busy")!);
    }

    [Theory]
    [InlineData("resend")]
    [InlineData("retry")]
    public async Task BookRecovery_ExactIdsDoubleClickAndLostResponseRemainVerifyOnly(string action)
    {
        var api = BookApi();
        api.Conversation = BookRecoveryConversation(action);
        api.BookRecoveryFails = true;
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var turnId = api.Conversation.Turns[0].ClientTurnId;
        var recovery = fixture.Call("RecoverBookAsync", turnId, action, BookId);
        await fixture.Call("RecoverBookAsync", turnId, action, BookId); // A second click cannot open another dialog.
        Assert.Single(fixture.DialogMessages);
        await fixture.CloseDialog(true);
        if (action == "retry")
        {
            await fixture.Until(() => fixture.DialogMessages.Count == 2);
            Assert.Contains("résultat", fixture.DialogMessages[1]);
            Assert.Contains("coût supplémentaire", fixture.DialogMessages[1]);
            await fixture.CloseDialog(true);
        }
        await recovery;
        var body = Assert.Single(api.BookRecoveryBodies);
        Assert.NotEqual(Guid.Empty, body.GetProperty("commandId").GetGuid());
        Assert.Equal(BookId.ToString("N"), body.GetProperty("requestId").GetString());
        Assert.Equal(action, body.GetProperty("action").GetString());
        Assert.True(body.GetProperty("confirmed").GetBoolean());
        Assert.Equal(4, body.EnumerateObject().Count());
        Assert.Contains($"POST /api/projects/{ProjectId:D}/assistant/turns/{turnId:D}/book-recovery", api.Calls);
        await fixture.Call("RecoverBookAsync", turnId, action, BookId);
        var html = await fixture.Html(root);
        Assert.Contains("Synthetic saved failure", html);
        Assert.Contains("synthetic_failure", html);
        Assert.Contains("8 chapitre(s) demandé(s)", html);
        Assert.Single(api.BookRecoveryBodies);
        Assert.Contains("Vérification uniquement", html);
        Assert.Contains("Saved chapter prose.", html);
        await fixture.Call("RefreshAsync");
        Assert.Single(api.BookRecoveryBodies); // Observational reload never sends a recovery action.
        var sameCommand = fixture.Call("RecoverBookAsync", turnId, action, BookId);
        await fixture.CloseDialog(true);
        if (action == "retry")
        {
            await fixture.Until(() => fixture.DialogMessages.Count == 4);
            await fixture.CloseDialog(true);
        }
        await sameCommand;
        Assert.Equal(2, api.BookRecoveryBodies.Count);
        Assert.Equal(body.GetProperty("commandId").GetGuid(), api.BookRecoveryBodies[1].GetProperty("commandId").GetGuid());
    }

    [Fact]
    public async Task BookRecovery_AuthoritativeFlagsAndExactRetryIdAreRequired()
    {
        var api = BookApi();
        api.Conversation = BookRecoveryConversation("retry", matchingId: false);
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        Assert.DoesNotContain("Autoriser une nouvelle préparation", await fixture.Html(root));
        await fixture.Call("RecoverBookAsync", api.Conversation.Turns[0].ClientTurnId, "retry", BookId);
        await fixture.Call("RecoverBookAsync", api.Conversation.Turns[0].ClientTurnId, "resend", BookId);
        Assert.Empty(fixture.DialogMessages);
        Assert.Empty(api.BookRecoveryBodies);
        api.Conversation = BookRecoveryConversation("resend", recoveryUnconfirmed: true);
        await fixture.Call("RefreshAsync");
        Assert.Contains("Vérification uniquement", await fixture.Html(root));
        Assert.DoesNotContain("Renvoyer le message enregistré", await fixture.Html(root));
        Assert.Empty(api.BookRecoveryBodies);
    }

    [Fact]
    public async Task BookRecovery_SuccessReloadsAuthoritativeConversationAndPlan_NotResponseCardAsPlan()
    {
        var api = BookApi();
        api.Conversation = BookRecoveryConversation("resend");
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var calls = api.Calls.Count;
        var recovery = fixture.Call("RecoverBookAsync", api.Conversation.Turns[0].ClientTurnId, "resend", BookId);
        await fixture.CloseDialog(true);
        await recovery;
        Assert.Single(api.BookRecoveryBodies);
        var after = api.Calls.Skip(calls).ToArray();
        Assert.Contains($"GET /api/projects/{ProjectId:D}/assistant/conversation", after);
        Assert.Contains($"GET /api/projects/{ProjectId:D}/book/plan", after);
        Assert.Contains("Completed · 2 chapitre(s)", await fixture.Html(root));
        Assert.Contains("Saved chapter prose.", await fixture.Html(root));
        Assert.DoesNotContain("Renvoyer le message enregistré", await fixture.Html(root));
    }

    [Fact]
    public async Task BookRecovery_StaleRequestAndProjectSwitchDuringDialogCannotDispatch()
    {
        var api = BookApi();
        api.RespondWithRoutedProjectId = true;
        api.Conversation = BookRecoveryConversation("resend");
        await using var fixture = new Fixture(api);
        await fixture.Render(ProjectId);
        var turnId = api.Conversation.Turns[0].ClientTurnId;
        await fixture.Call("RecoverBookAsync", turnId, "resend", ProjectId);
        Assert.Empty(fixture.DialogMessages);
        var recovery = fixture.Call("RecoverBookAsync", turnId, "resend", BookId);
        await fixture.ChangeProject(BookId);
        await fixture.CloseDialog(true);
        await recovery;
        Assert.Empty(api.BookRecoveryBodies);
        Assert.False((bool)fixture.Field("busy")!);
    }

    private static StudioConversation BookRecoveryConversation(string action, bool matchingId = true, bool recoveryUnconfirmed = false) =>
        new(1, [Turn("Prepare my book", "") with { BookPreparationConsent = true, BookKickoffRequestId = BookId,
            Events = [new(1, "book.job.updated", JsonSerializer.SerializeToElement(new
            {
                requestId = BookId, status = "Failed", chapterCount = 0, requestedChapterCount = 8,
                canResendKickoff = action == "resend", kickoffOutcomeUnconfirmed = action == "retry",
                retriableKickoffRequestId = matchingId ? BookId.ToString("N") : ProjectId.ToString("N"),
                error = "Synthetic saved failure", errorCode = "synthetic_failure", recoveryUnconfirmed
            }))] }]);

    [Fact]
    public async Task SavedUnreservedIdea_RequiresExplicitClickToResume()
    {
        await using var fixture = new Fixture(new FakeApi { Pristine = true });
        var root = await fixture.Render(ProjectId);
        Assert.Contains("Préparer mon idée sauvegardée", await fixture.Html(root));
        Assert.Empty(fixture.Js.Requests);
        await fixture.Call("ResumeIdeaAsync");
        var request = Assert.Single(fixture.Js.Requests);
        Assert.True(request.InitialPreparationConsent);
        Assert.Equal("Synthetic idea", request.Message);
        await fixture.Call("ResumeIdeaAsync");
        Assert.Single(fixture.Js.Requests);
    }

    [Fact]
    public async Task InitialHandoff_IsConsumedOnce_AndUncertainReservationCannotBeRestarted()
    {
        await using var fixture = new Fixture(new FakeApi { Pristine = true });
        fixture.Initial.ProjectId = ProjectId;
        fixture.Initial.Idea = "Synthetic idea";
        fixture.Initial.TurnId = Guid.NewGuid();
        fixture.Js.FailNext = true;
        var root = await fixture.Render(ProjectId);
        await fixture.ChangeProject(ProjectId);
        await fixture.Call("ResumeIdeaAsync");
        Assert.Single(fixture.Js.Requests);
        Assert.Equal(fixture.Initial.TurnId, fixture.Js.Requests[0].ClientTurnId);
        Assert.Null(fixture.Initial.Idea);
        Assert.Contains("Vérifier ce tour sans nouvel appel", await fixture.Html(root));
    }

    [Fact]
    public async Task ProjectSwitch_ClearsContext_AndRejectsMismatchedResponse()
    {
        await using var fixture = new Fixture(new FakeApi());
        var root = await fixture.Render(ProjectId);
        await fixture.Call("ToggleSelection", "ada");
        await fixture.ChangeProject(Guid.Parse("66666666-6666-6666-6666-666666666666"));
        var html = await fixture.Html(root);
        Assert.DoesNotContain("Retirer Ada", html);
        Assert.DoesNotContain("Synthetic moment", html);
        Assert.Contains("Cette histoire n'est pas disponible", html);
        Assert.Null(fixture.Field("project"));
    }

    [Fact]
    public async Task MissingTurn_VerificationIsReadOnly_AndNewSendRequiresComposerAction()
    {
        await using var fixture = new Fixture(new FakeApi());
        var root = await fixture.Render(ProjectId);
        await fixture.Call("MessageChanged", new ChangeEventArgs { Value = "Parle-moi de @Ada." });
        Assert.Contains("Retirer Ada", await fixture.Html(root));
        fixture.Js.FailNext = true;
        await fixture.Call("SendAsync");
        Assert.Contains("n'a pas été confirmé", await fixture.Html(root));
        var original = Assert.Single(fixture.Js.Requests);
        var calls = fixture.Api.Calls.Count;
        await fixture.Call("RetryAsync");
        Assert.Equal($"GET /api/projects/{ProjectId:D}/assistant/turns/{original.ClientTurnId:D}",
            Assert.Single(fixture.Api.Calls.Skip(calls)));
        Assert.Single(fixture.Js.Requests);
        Assert.Contains("Aucune réservation trouvée", await fixture.Html(root));
        Assert.Equal(original.Message, fixture.Field("message"));
        Assert.Equal(["ada"], original.Selections);
        Assert.False(original.InitialPreparationConsent);
        await fixture.Call("RetryAsync");
        Assert.Single(fixture.Js.Requests);
        Assert.Null(fixture.Field("progressTask"));
        Assert.All(fixture.Api.Calls, c => Assert.StartsWith("GET ", c));
        await fixture.Call("SendAsync");
        Assert.Equal(2, fixture.Js.Requests.Count);
        Assert.NotEqual(original.ClientTurnId, fixture.Js.Requests[1].ClientTurnId);
        Assert.Equal(original.Message, fixture.Js.Requests[1].Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExistingTurn_VerificationRestoresOnlyMatchingEvents_WithoutStreamOrPreparation(bool terminal)
    {
        var previous = Turn("Earlier message", "Earlier reply");
        var api = new FakeApi { Conversation = new(1, [previous]) };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.Set("message", "Original request");
        fixture.Js.FailNext = true;
        await fixture.Call("SendAsync");
        var original = Assert.Single(fixture.Js.Requests);
        var recorded = Turn(original.Message, "Recorded reply") with
        {
            ClientTurnId = original.ClientTurnId, Terminal = terminal, InitialPreparationConsent = true,
            Events = [new(1, "message.delta", JsonSerializer.SerializeToElement(new { text = "Recorded reply" })),
                Job("Running", null)]
        };
        api.Conversation = new(1, [previous, recorded]);
        var calls = api.Calls.Count;
        var jsCalls = fixture.Js.Calls.Count;
        await fixture.Call("RetryAsync");
        var html = await fixture.Html(root);
        Assert.Contains("Earlier reply", html);
        Assert.Contains("Recorded reply", html);
        Assert.Contains("Préparation en cours", html);
        Assert.Equal(terminal, fixture.Field("pendingTurn") is null);
        Assert.Collection(api.Calls.Skip(calls),
            call => Assert.Equal($"GET /api/projects/{ProjectId:D}/assistant/turns/{original.ClientTurnId:D}", call),
            call => Assert.Equal($"GET /api/projects/{ProjectId:D}/assistant/generation-proposals", call));
        Assert.Equal(jsCalls, fixture.Js.Calls.Count);
        Assert.Single(fixture.Js.Requests);
        Assert.Null(fixture.Field("progressTask"));
        Assert.All(api.Calls, c => Assert.StartsWith("GET ", c));
    }

    [Fact]
    public async Task MissingTurn_VerificationPreservesNewComposerEdits()
    {
        await using var fixture = new Fixture(new FakeApi());
        await fixture.Render(ProjectId);
        await fixture.Set("message", "Original request");
        fixture.Js.FailNext = true;
        await fixture.Call("SendAsync");
        await fixture.Set("message", "New unsent edit");
        await fixture.Call("RetryAsync");
        Assert.Equal("New unsent edit", fixture.Field("message"));
        Assert.Single(fixture.Js.Requests);
    }

    [Fact]
    public async Task SavedPreparationReservationWithoutJob_ShowsUncertainty_AndStreamAcceptsReservation()
    {
        var stageId = Guid.NewGuid();
        var turn = Turn("Saved idea", "Reply") with { InitialPreparationConsent = true };
        var api = new FakeApi { Conversation = new(1, [turn]) };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        Assert.Contains("aucun état de préparation associé n'est confirmé", await fixture.Html(root));
        await fixture.Set("pendingTurn", new StudioTurnRequest(turn.ClientTurnId, turn.Message, [], true));
        await fixture.Component!.OnStudioEvent($"{turn.ClientTurnId:D}:2", "preparation.reserved",
            JsonSerializer.Serialize(new { stageId }));
        var restored = Assert.IsType<StudioConversation>(fixture.Field("conversation"));
        Assert.Equal(stageId, Assert.Single(restored.Turns).PreparationStageId);
        Assert.Contains(Assert.Single(restored.Turns).Events, e => e.Type == "preparation.reserved");
        Assert.Null(fixture.Field("progressTask"));
        Assert.Empty(fixture.Js.Requests);
        Assert.All(api.Calls, c => Assert.StartsWith("GET ", c));
    }

    [Fact]
    public async Task ContextSelection_IsCapped_AndForeignLateCallbacksAreIgnored()
    {
        await using var fixture = new Fixture(new FakeApi());
        var root = await fixture.Render(ProjectId);
        for (var index = 0; index < 9; index++) await fixture.Call("ToggleSelection", $"id-{index}");
        Assert.Contains("Huit éléments au maximum", await fixture.Html(root));
        var calls = fixture.Api.Calls.Count;
        await fixture.Component!.OnStudioEvent("foreign:1", "message.delta", """{"text":"foreign reply"}""");
        Assert.Equal(calls, fixture.Api.Calls.Count);
        Assert.DoesNotContain("foreign reply", await fixture.Html(root));
    }

    [Fact]
    public async Task PartialArtwork_RendersBeforePendingPanel_AndUsesAuthenticatedClient()
    {
        var api = new FakeApi { HasBoard = true };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("data:image/png;base64", html);
        Assert.Contains("Illustration disponible", html);
        Assert.Contains("Illustration en attente", html);
        Assert.Contains("GET /api/artifact/panel", api.Calls);
        Assert.DoesNotContain("src=\"/api/", html);
        Assert.Contains("grid-row:1/span 1", html);
    }

    [Fact]
    public async Task FailedImage_RemainsExplicit_WithoutHidingSavedText()
    {
        await using var fixture = new Fixture(new FakeApi { HasBoard = true, ImageFails = true });
        var root = await fixture.Render(ProjectId);
        await fixture.WaitForArtwork();
        var html = await fixture.Html(root);
        Assert.Contains("Une image n'a pas pu être chargée", html);
        Assert.Contains("Synthetic moment", html);
    }

    [Fact]
    public async Task UiActions_OpenShellExportsAndNarration_WithoutAutoplayOrExtraStatusRegion()
    {
        await using var fixture = new Fixture(new FakeApi { HasBoard = true });
        var root = await fixture.Render(ProjectId);
        await fixture.Call("OpenActionAsync", JsonSerializer.SerializeToElement(new { name = "export" }));
        var html = await fixture.Html(root);
        Assert.Contains("Télécharger le PNG", html);
        Assert.Contains("Exporter en EPUB", html);
        await fixture.Call("OpenActionAsync", JsonSerializer.SerializeToElement(new
        { name = "open_narration", result = new { targetId = PanelId } }));
        html = await fixture.Html(root);
        Assert.Contains("Écouter la case 1", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "aria-live=\"polite\""));
        Assert.DoesNotContain("maiNarration.play", fixture.Js.Calls);
    }

    [Fact]
    public async Task AppliedPreparation_DoesNotStartAnotherPoll()
    {
        var api = new FakeApi();
        var turn = Turn("Idea", "Ready") with { InitialPreparationConsent = true };
        api.Conversation = new(1, [turn with { Events = [Job("Completed", DateTimeOffset.UtcNow)] }]);
        await using var fixture = new Fixture(api);
        await fixture.Render(ProjectId);
        Assert.Null(fixture.Field("progressTask"));
        Assert.DoesNotContain(api.Calls, c => c.StartsWith("POST", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ErasingConversation_RequiresConfirmation_AndDoesNotCancelPreparation()
    {
        var api = new FakeApi { Conversation = new(1, [Turn("Saved", "Reply")]) };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        var cancelled = fixture.Call("ClearAsync");
        await fixture.CloseDialog(false);
        await cancelled;
        Assert.Contains("Saved", await fixture.Html(root));
        Assert.DoesNotContain(api.Calls, c => c.StartsWith("DELETE", StringComparison.Ordinal));
        var confirmed = fixture.Call("ClearAsync");
        await fixture.CloseDialog(true);
        await confirmed;
        Assert.DoesNotContain("<p>Saved</p>", await fixture.Html(root));
        Assert.Single(api.Calls, c => c.StartsWith("DELETE", StringComparison.Ordinal));
        Assert.DoesNotContain(api.Calls, c => c.Contains("cancel", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ShellStates_HaveOneLogAndStatus_AndCanProduceSyntheticBrowserPreviews()
    {
        var reviewConversation = ReviewConversation(SavedReview());
        var clarification = Turn("Quelle case ?", "") with { Events = [new(1, "message.delta",
            JsonSerializer.SerializeToElement(new { kind = "clarification", text = "Quel élément et quelle modification souhaitez-vous ?" }))] };
        await using var fixture = new Fixture(new FakeApi { HasBoard = true, Changes = [Change()],
            Conversation = reviewConversation with { Turns = reviewConversation.Turns.Append(clarification).ToArray() } });
        var root = await fixture.Render(ProjectId);
        await fixture.WaitForArtwork();
        await fixture.Set("mobileExpanded", true);
        var html = await fixture.Html(root);
        Assert.Contains("aria-expanded=\"true\"", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "role=\"log\""));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "aria-live=\"polite\""));
        await WritePreviews("studio", html);
    }

    [Fact]
    public async Task BookShell_CanProduceSyntheticKeyboardPreviewsWithoutOpeningMicrophoneOrPlayback()
    {
        var api = BookApi();
        api.Conversation = BookRecoveryConversation("retry");
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.Call("ProposeBookProseRewriteAsync", api.BookPlan!.Chapters.Single(chapter => chapter.Id == "chapter-one"));
        await fixture.Call("OpenNarrationAsync", "chapter-one");
        await fixture.Call("OpenExportsAsync");
        await fixture.CallChild(fixture.Child<DictationButton>(), "OnAfterRenderAsync", true);
        await fixture.Set("mobileExpanded", false);
        var html = await fixture.Html(root);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "role=\"log\""));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "aria-live=\"polite\""));
        Assert.DoesNotContain("maiDictation.start", fixture.Js.Calls);
        Assert.DoesNotContain("maiNarration.play", fixture.Js.Calls);
        await WritePreviews("studio-book", html);
        await fixture.Set("mobileExpanded", true);
        await WritePreviews("studio-book-expanded", await fixture.Html(root));
    }

    private static async Task WritePreviews(string prefix, string html)
    {
        var directory = Environment.GetEnvironmentVariable("STUDIO_PREVIEW_DIRECTORY");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        var web = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "MaiImageGenerator.Web"));
        var css = await File.ReadAllTextAsync(Path.Combine(web, "wwwroot", "css", "app.css"));
        css = System.Text.RegularExpressions.Regex.Replace(css, """url\(["']?([^"')]+)["']?\)""", match =>
        {
            var asset = Path.GetFullPath(Path.Combine(web, "wwwroot", "css", match.Groups[1].Value));
            return $"url(\"data:image/png;base64,{Convert.ToBase64String(File.ReadAllBytes(asset))}\")";
        });
        css += (await File.ReadAllTextAsync(Path.Combine(web, "Pages", "AssistantStudio.razor.css"))).Replace("::deep", "");
        string Preview(string theme) =>
            $"""<!doctype html><html lang="fr" data-theme="{theme}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Synthetic Studio rendering - {theme}</title><style>{css}</style></head><body>{html}</body></html>""";
        foreach (var theme in new[] { "light", "dark" })
            await File.WriteAllTextAsync(Path.Combine(directory, $"{prefix}-{theme}.html"),
                Preview(theme));
        await File.WriteAllTextAsync(Path.Combine(directory, $"{prefix}-mobile.html"),
            $"""<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>390 px synthetic Studio layout</title></head><body><h1>Static Razor preview - 390 px mobile viewport</h1><iframe title="Synthetic mobile Studio" srcdoc="{WebUtility.HtmlEncode(Preview("light"))}" width="390" height="850" style="border:1px solid #777"></iframe></body></html>""");
    }

    [Fact]
    public async Task CompletedPreparation_IsAppliedFromPersistedConsent_AndStopsPolling()
    {
        var api = new FakeApi();
        var turn = Turn("Idea", "Ready") with { InitialPreparationConsent = true };
        api.Conversation = new(1, [turn with { Events = [Job("Completed", null)] }]);
        await using var fixture = new Fixture(api);
        await fixture.Render(ProjectId);
        var task = Assert.IsAssignableFrom<Task>(fixture.Field("progressTask"));
        await task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Single(api.Calls, c => c.EndsWith("/preparation", StringComparison.Ordinal));
        Assert.Null(fixture.Field("progressCancellation"));
    }

    private static StudioConversationTurn Turn(string message, string reply) =>
        new(Guid.NewGuid(), message, [], false, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(1),
            [new(1, "message.delta", JsonSerializer.SerializeToElement(new { text = reply }))], true, false);
    private static StudioConversationEvent Job(string state, DateTimeOffset? applied) =>
        new(1, "job.updated", JsonSerializer.SerializeToElement(new { stage = new { state, appliedAt = applied } }));

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly ServiceProvider services;
        private readonly HtmlRenderer renderer;
        private readonly Activator activator = new();
        public FakeApi Api { get; }
        public FakeJs Js { get; } = new();
        public TestNavigation Navigation { get; } = new();
        public StudioInitialTurn Initial { get; } = new();
        public List<string> DialogMessages { get; } = [];
        public AssistantStudio? Component => activator.Components.OfType<AssistantStudio>().FirstOrDefault();
        public Fixture(FakeApi api)
        {
            Api = api;
            var http = new HttpClient(api) { BaseAddress = new("https://studio.test/") };
            http.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic-download-token");
            services = new ServiceCollection().AddLogging()
                .AddSingleton<IJSRuntime>(Js).AddSingleton<NavigationManager>(Navigation)
                .AddSingleton<IAccessTokenProvider>(new Tokens())
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["ApiBaseUrl"] = "https://studio.test/", ["AzureAd:DefaultAccessTokenScopes:0"] = "synthetic-scope" }).Build())
                .AddSingleton(new StudioApiClient(http)).AddSingleton(new GenerationApiClient(http))
                .AddSingleton(new SpeechApiClient(http)).AddSingleton<DictationSession>()
                .AddSingleton(Initial).AddSingleton<DialogService>().AddSingleton<NotificationService>()
                .AddSingleton<IComponentActivator>(activator).BuildServiceProvider();
            var dialogs = services.GetRequiredService<DialogService>();
            dialogs.OnOpen += (_, _, parameters, options) =>
                DialogMessages.Add(string.Join(" ", parameters.Values.Append(options.ChildContent).Select(value => value switch
                {
                    RenderFragment<DialogService> template => FragmentText(template(dialogs)),
                    RenderFragment fragment => FragmentText(fragment),
                    string text => text,
                    _ => ""
                })));
            renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        }
        public Task<HtmlRootComponent> Render(Guid? id) => renderer.Dispatcher.InvokeAsync(() =>
            renderer.RenderComponentAsync<AssistantStudio>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { [nameof(AssistantStudio.ProjectId)] = id })));
        public Task<HtmlRootComponent> RenderRouted(Guid? id, string? type = null, bool inspire = false, Guid? board = null) =>
            renderer.Dispatcher.InvokeAsync(() =>
                renderer.RenderComponentAsync<ProbeStudio>(ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(AssistantStudio.ProjectId)] = id, [nameof(ProbeStudio.Type)] = type,
                    [nameof(ProbeStudio.Inspiration)] = inspire, [nameof(ProbeStudio.Board)] = board
                })));
        public Task<HtmlRootComponent> RenderProjects(string route = "/projects") =>
            renderer.Dispatcher.InvokeAsync(() =>
            {
                Navigation.NavigateTo(route);
                return renderer.RenderComponentAsync<Projects>();
            });
        public Task ChangeProject(Guid id) => renderer.Dispatcher.InvokeAsync(() =>
            ((IComponent)Component!).SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
            { [nameof(AssistantStudio.ProjectId)] = id })));
        public Task CloseDialog(bool confirmed) => renderer.Dispatcher.InvokeAsync(() => services.GetRequiredService<DialogService>().Close(confirmed));
        public Task OnUi(Func<Task> action) => renderer.Dispatcher.InvokeAsync(action);
        public T Child<T>() where T : IComponent => activator.Components.OfType<T>().Last();
        public IReadOnlyList<T> Children<T>() where T : IComponent => activator.Components.OfType<T>().ToArray();
        public Task CallChild(IComponent child, string method, params object?[] args) => renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = child.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(child, args);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(child, null);
        });
        public Task<string> Html(HtmlRootComponent root) => renderer.Dispatcher.InvokeAsync(() =>
        {
            if (Component is not null) typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Component, null);
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
        public object? Field(string name) => typeof(AssistantStudio).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Component);
        public object? Property(string name) => typeof(AssistantStudio).GetProperty(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Component);
        public Task CallReview(string method, params object?[] args) => renderer.Dispatcher.InvokeAsync(async () =>
        {
            var review = activator.Components.OfType<ComicScriptReviewPanel>().Last();
            var result = typeof(ComicScriptReviewPanel).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(review, args);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(review, null);
        });
        public async Task WaitForArtwork() { if (Field("artworkTask") is Task task) await task.WaitAsync(TimeSpan.FromSeconds(5)); }
        public async Task Until(Func<bool> condition)
        {
            for (var index = 0; index < 100; index++) { if (condition()) return; await Task.Delay(10); }
            Assert.True(condition(), "Expected the controlled book download to start.");
        }
        public Task Set(string name, object value) => renderer.Dispatcher.InvokeAsync(() =>
            typeof(AssistantStudio).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(Component, value));
        public Task Call(string method, params object?[] args) => renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(AssistantStudio).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(Component, args);
            if (result is Task task) await task;
        });
        public async ValueTask DisposeAsync() { await renderer.DisposeAsync(); await services.DisposeAsync(); }

        // Inspect only synthetic dialog fragments: Radzen Confirm supplies ChildContent rather than a Message parameter.
#pragma warning disable BL0006
        private static string FragmentText(RenderFragment fragment)
        {
            using var builder = new Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder();
            fragment(builder);
            var frames = builder.GetFrames();
            return string.Join(" ", frames.Array.Take(frames.Count).Select(frame => frame.FrameType switch
            {
                Microsoft.AspNetCore.Components.RenderTree.RenderTreeFrameType.Text => frame.TextContent,
                Microsoft.AspNetCore.Components.RenderTree.RenderTreeFrameType.Markup => frame.MarkupContent,
                Microsoft.AspNetCore.Components.RenderTree.RenderTreeFrameType.Attribute when frame.AttributeValue is RenderFragment child => FragmentText(child),
                _ => ""
            }));
        }
#pragma warning restore BL0006
    }
    private sealed class Activator : IComponentActivator
    {
        public List<IComponent> Components { get; } = [];
        public IComponent CreateInstance(Type type)
        {
            var component = (IComponent)System.Activator.CreateInstance(type)!;
            Components.Add(component);
            return component;
        }
    }
    private sealed class FakeApi : HttpMessageHandler
    {
        public bool CapabilitiesFail, HasBoard, ImageFails, Pristine, EmptyLibrary, IncludeBook;
        public ProjectType ProjectType = ProjectType.Comic;
        public BookPlanResponse? BookPlan;
        public bool BookImageFails, RespondWithRoutedProjectId;
        public bool EpubFails, BookRecoveryFails;
        public bool NarrationAudioFails;
        public TaskCompletionSource? NarrationAudioGate;
        public List<JsonElement> BookPlanRequests { get; } = [];
        public Func<JsonElement, BookPlanResponse>? BookPlanResult;
        public int BookPlanReads;
        public int NarrationAudioRequests;
        public JsonElement NarrationAudioBody;
        public string? NarrationAudioAuthorization, TranscriptionProjectId;
        public List<JsonElement> BookRecoveryBodies { get; } = [];
        public byte[] BookImageBytes = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j8n8AAAAASUVORK5CYII=");
        public TaskCompletionSource<HttpResponseMessage>? BookImageGate;
        public List<string> BookImageRequests { get; } = [];
        public List<string?> BookImageAuthorizations { get; } = [];
        public List<string> Calls { get; } = [];
        public CreateProjectRequest? Created;
        public StudioConversation Conversation = new(1, []);
        public List<StudioChange> Changes = [];
        public List<StudioGenerationStatus> GenerationStatuses = [];
        public bool JournalFails, UploadFails;
        public HttpStatusCode? CommandFailure;
        public TaskCompletionSource? CommandGate;
        public List<string> CommandBodies = [];
        public ComicScriptReview? Review;
        public JsonElement ReviewRequest;
        public int ScriptRevision = 1;
        public int? BoardScriptRevision = 1;
        public bool HasPanelImage = true;
        public DateTimeOffset BoardCreatedAt = DateTimeOffset.Parse("2026-12-28T07:00:00Z");
        public string Moment = "Synthetic moment";
        public BoardLetteringWorkspace? Lettering;
        public int LetteringReads;
        public string? LetteringWarningsHeader;
        public List<string> LetteringWrites { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            Calls.Add($"{request.Method} {path}");
            if (path == "/api/assistant/capabilities")
                return CapabilitiesFail ? new(HttpStatusCode.ServiceUnavailable) : Json(new StudioCapabilities(true, false));
            if (path == "/api/speech/capabilities")
                return Json(new SpeechCapabilities(new(true, 300), new(true, ["fr-FR"])));
            if (path == "/api/speech/transcriptions")
            {
                var form = Assert.IsType<MultipartFormDataContent>(request.Content);
                TranscriptionProjectId = await form.Single(part => part.Headers.ContentDisposition!.Name!.Trim('"') == "projectId").ReadAsStringAsync(token);
                return Json(new TranscriptionResponse("Synthetic dictated book request", "fr", 1000));
            }
            if (path.EndsWith("/narration", StringComparison.Ordinal))
                return Json(new NarrationPlanResponse("fr-FR", "synthetic-plan", [new(1, "Synthetic saved transcript", "unit-one")]));
            if (path.EndsWith("/narration/audio", StringComparison.Ordinal))
            {
                NarrationAudioRequests++;
                NarrationAudioBody = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                NarrationAudioAuthorization = request.Headers.Authorization?.ToString();
                if (NarrationAudioGate is { } audioGate) await audioGate.Task.WaitAsync(token);
                return NarrationAudioFails ? new(HttpStatusCode.ServiceUnavailable) : new(HttpStatusCode.OK)
                { Content = new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("audio/mpeg") } } };
            }
            if (path.EndsWith("/export/epub", StringComparison.Ordinal))
                return EpubFails ? new(HttpStatusCode.ServiceUnavailable) : new(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([80, 75, 3, 4]) { Headers =
                    { ContentType = new("application/epub+zip"), ContentDisposition = new("attachment") { FileNameStar = "synthetic-book.epub" } } }
                };
            if (path.EndsWith("/book-recovery", StringComparison.Ordinal))
            {
                BookRecoveryBodies.Add(await request.Content!.ReadFromJsonAsync<JsonElement>(token));
                if (BookRecoveryFails) return new(HttpStatusCode.ServiceUnavailable);
                var card = JsonSerializer.SerializeToElement(new { requestId = BookId, status = "Completed", chapterCount = 2,
                    canResendKickoff = false, kickoffOutcomeUnconfirmed = false, recoveryUnconfirmed = false });
                Conversation = Conversation with { Turns = Conversation.Turns.Select(turn => turn with
                { Events = [new(1, "book.job.updated", card)] }).ToArray() };
                return Json(card); // Deliberately a card, never a BookPlanResponse.
            }
            if (path.EndsWith("/assistant/generation-proposals", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Get) return Json(GenerationStatuses);
                var body = await request.Content!.ReadFromJsonAsync<StudioGenerationRequest>(token);
                var proposal = new StudioGenerationProposal(SecondPanelId, ProjectId, StudioChangeRisk.Paid,
                    body!.Scope, [], 1, body.Reason, new(1, 1, 1, BookPlan: 7), "saved-version", "Proposed",
                    Guid.Empty, null, [], null, DateTimeOffset.UtcNow, ChapterId: body.ChapterId,
                    ChapterIds: [body.ChapterId ?? "chapter-two"]);
                GenerationStatuses.Add(new(proposal, "Proposed", null));
                return Json(proposal);
            }
            if (path.EndsWith("/confirm-generation", StringComparison.Ordinal))
            {
                var status = GenerationStatuses.Single();
                GenerationStatuses[0] = status with { Status = "Completed", Completed = 1,
                    Proposal = status.Proposal with { State = "Confirmed", ConfirmedAt = DateTimeOffset.UtcNow } };
                return Json(GenerationStatuses[0]);
            }
            if (path.EndsWith("/assistant/changes", StringComparison.Ordinal))
                return JournalFails ? new(HttpStatusCode.ServiceUnavailable) : Json(Changes.Select(change => new
                {
                    change.Id, change.ProjectId, change.Kind, change.Risk, change.Target, change.Diff,
                    change.Impact, change.State, change.CreatedAt,
                    change.Expected, inversePayload = "PRIVATE_INVERSE_NEVER_RENDER"
                }));
            if (path.Contains("/assistant/changes/", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
            {
                CommandBodies.Add(request.Content is null ? "<no body>" : await request.Content.ReadAsStringAsync(token));
                if (CommandGate is { } gate) await gate.Task.WaitAsync(token);
                var changeId = Guid.Parse(path.Split('/')[^2]);
                var index = Changes.FindIndex(change => change.Id == changeId);
                if (CommandFailure is { } failure)
                {
                    if (failure == HttpStatusCode.Conflict && path.EndsWith("/apply", StringComparison.Ordinal))
                        Changes[index] = Changes[index] with { State = StudioChangeState.Stale };
                    return new(failure);
                }
                Changes[index] = Changes[index] with { State = path.Split('/').Last() switch
                {
                    "apply" => StudioChangeState.Applied, "undo" => StudioChangeState.Undone, _ => StudioChangeState.Rejected
                } };
                if (path.EndsWith("/apply", StringComparison.Ordinal)) { Moment = "After retouch"; ScriptRevision++; }
                return Json(Changes[index]);
            }
            if (path == "/api/references")
                return UploadFails ? new(HttpStatusCode.BadRequest) : Json(new ReferenceUploadResponse("owner-upload-id", "private-photo.jpg"));
            if (path.EndsWith("/book/plan/generate", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
            {
                var body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                BookPlanRequests.Add(body);
                BookPlan = BookPlanResult?.Invoke(body) ?? BookPlan;
                return new(HttpStatusCode.Accepted) { Content = JsonContent.Create(BookPlan) };
            }
            if (path.EndsWith("/book/plan", StringComparison.Ordinal))
            {
                BookPlanReads++;
                return BookPlan is null ? new(HttpStatusCode.NoContent) : Json(BookPlan);
            }
            if (path.EndsWith("/comic-script/review", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Post)
                {
                    ReviewRequest = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                    return Json(Review!);
                }
                return Review is null ? new(HttpStatusCode.NoContent) : Json(Review);
            }
            if (path.Contains("/findings/", StringComparison.Ordinal) && request.Method == HttpMethod.Put)
            {
                var body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                Review = Review! with { Revision = Review.Revision + 1, Findings = Review.Findings.Select(finding =>
                    finding with { Decision = new(body.GetProperty("disposition").GetString()!, DateTimeOffset.UtcNow) }).ToArray() };
                return Json(Review);
            }
            if (path.EndsWith("/conversation", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Delete) Conversation = new(1, []);
                return Json(Conversation);
            }
            if (path.EndsWith("/preparation", StringComparison.Ordinal))
            {
                Conversation = Conversation with { Turns = Conversation.Turns.Select(t => t with { Events = [Job("Completed", DateTimeOffset.UtcNow)] }).ToArray() };
                return Json(new { });
            }
            if (request.Method == HttpMethod.Get && path.StartsWith($"/api/projects/{ProjectId:D}/assistant/turns/", StringComparison.Ordinal) &&
                Guid.TryParse(path.Split('/').Last(), out var turnId))
                return Conversation.Turns.SingleOrDefault(t => t.ClientTurnId == turnId) is { } turn
                    ? Json(new StudioConversation(1, [turn])) : new(HttpStatusCode.NotFound);
            var project = new ProjectResponse(ProjectId, "Synthetic story", "Ligne claire", ProjectType, "Synthetic idea",
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, Pristine ? [] : [new("ada", "Ada", [])]);
            if (path == "/api/projects" && request.Method == HttpMethod.Post)
            { Created = await request.Content!.ReadFromJsonAsync<CreateProjectRequest>(token); return Json(project); }
            if (path == "/api/projects") return Json(EmptyLibrary ? Array.Empty<ProjectResponse>() : IncludeBook
                ? [project, project with { ProjectId = BookId, Title = "Synthetic book", Type = ProjectType.Book }]
                : new[] { project });
            if (path.StartsWith("/api/projects/", StringComparison.Ordinal) &&
                path.Count(c => c == '/') == 3) return Json(RespondWithRoutedProjectId
                    ? project with { ProjectId = Guid.Parse(path.Split('/')[3]) } : project);
            if (path.EndsWith("/comic-script", StringComparison.Ordinal))
                return Pristine ? new(HttpStatusCode.NoContent) : Json(new ComicScriptDraft { Revision = ScriptRevision, Scenes = [new() { Id = SceneId, Order = 1, Panels =
                    [new() { Id = PanelId, Order = 1, DepictedInstant = Moment },
                     new() { Id = SecondPanelId, Order = 2 }] }] });
            if (path.EndsWith("/comic-storyboard", StringComparison.Ordinal)) return new(HttpStatusCode.NoContent);
            if (path == $"/api/projects/{ProjectId:D}/boards/{BoardId:D}/lettering")
            {
                var workspace = Assert.IsType<BoardLetteringWorkspace>(Lettering);
                if (request.Method == HttpMethod.Get) { LetteringReads++; return Json(workspace); }
                var saved = Assert.IsType<SaveBoardLetteringRequest>(
                    await request.Content!.ReadFromJsonAsync<SaveBoardLetteringRequest>(token));
                LetteringWrites.Add($"{request.Method} {path}");
                if (saved.ExpectedRevision != (workspace.Layer?.Revision ?? 0)) return new(HttpStatusCode.Conflict);
                Lettering = workspace with { Layer = new(saved.SchemaVersion, saved.ExpectedRevision + 1, saved.Blocks) };
                return Json(Lettering.Layer);
            }
            if (path.EndsWith("/boards", StringComparison.Ordinal))
                return Json(HasBoard ? new[] { new GenerationSummaryResponse(BoardId, "Saved board", BoardCreatedAt,
                    GenerationStatus.Completed, null, 2, 1) } : []);
            if (path == $"/api/generations/{BoardId:D}")
                return Json(new GenerationResponse(BoardId, "Saved board", null, null, BoardCreatedAt, false,
                    BoardTemplate.Standard, [], GenerationStatus.Completed, 2, 1,
                    [new(1, "Synthetic", [], HasPanelImage ? PanelGenerationStatus.Completed : PanelGenerationStatus.Pending,
                        null, HasPanelImage ? new("/api/artifact/panel", UriKind.Relative) : null, null),
                     new(2, "Pending", [], PanelGenerationStatus.Pending, null, null, null)],
                    new("/api/artifact/board", UriKind.Relative), null,
                    Run: new(BoardScriptRevision is { } sourceRevision ? new(Guid.NewGuid(), sourceRevision, 1, BoardTemplate.Standard, ComicReadingDirection.LeftToRight, 2, 1,
                        [new(SceneId, PanelId, 1, 0, 0, 1, 1), new(SceneId, SecondPanelId, 2, 0, 1, 1, 1)]) : null),
                    LetteringRevision: Lettering?.Layer?.Revision ?? 0));
            if (path.StartsWith("/api/artifact/", StringComparison.Ordinal))
            {
                if (ImageFails && path.EndsWith("/panel", StringComparison.Ordinal)) return new(HttpStatusCode.ServiceUnavailable);
                var image = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j8n8AAAAASUVORK5CYII="))
                    { Headers = { ContentType = new("image/png") } } };
                if (LetteringWarningsHeader is { } warnings && path.EndsWith("/board", StringComparison.Ordinal))
                    image.Headers.Add("X-Lettering-Warnings", warnings);
                return image;
            }
            if (path.Contains("/book/chapters/", StringComparison.Ordinal) && path.EndsWith("/image", StringComparison.Ordinal))
            {
                var gate = BookImageGate;
                BookImageGate = null;
                BookImageRequests.Add(request.RequestUri.ToString());
                BookImageAuthorizations.Add(request.Headers.Authorization?.ToString());
                // Deliberately ignore cancellation: late transports must still be rejected by the UI guards.
                if (gate is not null) return await gate.Task;
                return BookImageFails ? new(HttpStatusCode.ServiceUnavailable) : ImageResponse(BookImageBytes);
            }
            throw new InvalidOperationException($"Unexpected synthetic route {request.Method} {path}");
        }
        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
    private sealed class FakeJs : IJSRuntime, IJSObjectReference
    {
        public bool FailNext;
        public Action<StudioTurnRequest>? OnSend;
        public List<StudioTurnRequest> Requests { get; } = [];
        public List<string> Calls { get; } = [];
        public string? DownloadName;
        public byte[]? DownloadBytes;
        public string? InsertionTarget, InsertedText;
        public byte[]? NarrationBytes;
        public ValueTask<T> InvokeAsync<T>(string name, object?[]? args) => InvokeAsync<T>(name, default, args);
        public async ValueTask<T> InvokeAsync<T>(string name, CancellationToken token, object?[]? args)
        {
            Calls.Add(name);
            if (name == "maiDictation.supported") return (T)(object)true;
            if (name == "maiDictation.stop") return (T)(object)new SyntheticRecording();
            if (name == "maiDictation.insertText")
            {
                InsertionTarget = (string)args![0]!;
                InsertedText = (string)args[1]!;
                return JsonSerializer.Deserialize<T>("""{"inserted":32,"truncated":false,"words":5}""", JsonSerializerOptions.Web)!;
            }
            if (name == "maiNarration.register") return (T)(object)1d;
            if (name == "maiNarration.prepare") return (T)(object)"ready";
            if (name == "maiNarration.play")
            {
                using var buffer = new MemoryStream();
                await ((DotNetStreamReference)args![2]!).Stream.CopyToAsync(buffer, token);
                NarrationBytes = buffer.ToArray();
                return (T)(object)"playing";
            }
            if (name == "maiStudio.downloadFile")
            {
                DownloadName = (string)args![0]!;
                using var buffer = new MemoryStream();
                await ((DotNetStreamReference)args[1]!).Stream.CopyToAsync(buffer, token);
                DownloadBytes = buffer.ToArray();
            }
            if (name == "import") return (T)(object)this;
            if (name == "start")
            {
                Requests.Add((StudioTurnRequest)args![3]!);
                if (FailNext) { FailNext = false; throw new JSException("synthetic interruption"); }
                OnSend?.Invoke((StudioTurnRequest)args![3]!);
                return JsonSerializer.Deserialize<T>("""{"status":200}""", JsonSerializerOptions.Web)!;
            }
            return default(T)!;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
    private sealed class SyntheticRecording : IJSStreamReference
    {
        public long Length => SpeechTests.Wav().Length;
        public ValueTask<Stream> OpenReadStreamAsync(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Stream>(new MemoryStream(SpeechTests.Wav()));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
    private sealed class Tokens : IAccessTokenProvider
    {
        public ValueTask<AccessTokenResult> RequestAccessToken() => RequestAccessToken(new());
        public ValueTask<AccessTokenResult> RequestAccessToken(AccessTokenRequestOptions options) =>
            ValueTask.FromResult(new AccessTokenResult(AccessTokenResultStatus.Success,
                new AccessToken { Value = "synthetic-token", Expires = DateTimeOffset.UtcNow.AddMinutes(1), GrantedScopes = ["synthetic-scope"] },
                "", null));
    }
    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation() => Initialize("https://studio.test/", "https://studio.test/projects");
        protected override void NavigateToCore(string uri, bool forceLoad)
        { Uri = ToAbsoluteUri(uri).ToString(); NotifyLocationChanged(false); }
    }
}
