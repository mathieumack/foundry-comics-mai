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
    public async Task UnavailableStudio_DoesNotReadProjectOrOpenStream()
    {
        await using var fixture = new Fixture(new FakeApi { CapabilitiesFail = true });
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);
        Assert.Contains("Studio indisponible", html);
        Assert.Matches($"href=\"/projects/{ProjectId:D}\"[^>]*>Atelier classique", html);
        Assert.Contains("href=\"/new/book\"", html);
        Assert.Single(fixture.Api.Calls);
        Assert.Empty(fixture.Js.Requests);
    }

    [Fact]
    public async Task FailedCapability_KeepsClassicLibraryAndCreation()
    {
        await using var fixture = new Fixture(new FakeApi { CapabilitiesFail = true });
        var root = await fixture.RenderProjects();
        var html = await fixture.Html(root);
        Assert.Contains("Synthetic story", html);
        Assert.Contains($"class=\"project-card-link\" href=\"/projects/{ProjectId:D}\"", html);
        Assert.Contains("href=\"/new\"", html);
        Assert.Contains("href=\"/new/book\"", html);
        Assert.DoesNotContain("href=\"/studio", html);
        Assert.DoesNotContain("role=\"alert\"", html);
        Assert.Contains("Le Studio est indisponible", html);
        Assert.All(fixture.Api.Calls, c => Assert.StartsWith("GET ", c));
    }

    [Theory]
    [InlineData("/", false)]
    [InlineData("/projects", false)]
    [InlineData("/", true)]
    [InlineData("/projects", true)]
    public async Task AvailableStudio_PrefersStudioForComics_AndPreservesBookAndClassicEntries(string route, bool empty)
    {
        await using var fixture = new Fixture(new FakeApi { EmptyLibrary = empty, IncludeBook = true });
        var root = await fixture.RenderProjects(route);
        var html = await fixture.Html(root);
        Assert.Contains("href=\"/studio\"", html);
        Assert.Contains("href=\"/new/book\"", html);
        if (!empty)
        {
            Assert.Contains($"class=\"project-card-link\" href=\"/studio/{ProjectId:D}\"", html);
            Assert.Contains($"href=\"/projects/{ProjectId:D}\">Atelier classique", html);
            Assert.Contains($"class=\"project-card-link\" href=\"/projects/{BookId:D}/book\"", html);
            Assert.DoesNotContain($"href=\"/studio/{BookId:D}\"", html);
        }
        Assert.All(fixture.Api.Calls, c => Assert.StartsWith("GET ", c));
        Assert.Empty(fixture.Js.Requests);
    }

    [Fact]
    public async Task CapabilityFailureAfterProjectSwitch_ShowsUnavailableWithClassicFallback()
    {
        var api = new FakeApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        api.CapabilitiesFail = true;
        var next = Guid.Parse("66666666-6666-6666-6666-666666666666");
        await fixture.ChangeProject(next);
        var html = await fixture.Html(root);
        Assert.Contains("Studio indisponible", html);
        Assert.Matches($"href=\"/projects/{next:D}\"[^>]*>Atelier classique", html);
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
            await File.WriteAllTextAsync(Path.Combine(directory, $"studio-{theme}.html"),
                Preview(theme));
        await File.WriteAllTextAsync(Path.Combine(directory, "studio-mobile.html"),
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
        public AssistantStudio? Component => activator.Components.OfType<AssistantStudio>().FirstOrDefault();
        public Fixture(FakeApi api)
        {
            Api = api;
            var http = new HttpClient(api) { BaseAddress = new("https://studio.test/") };
            services = new ServiceCollection().AddLogging()
                .AddSingleton<IJSRuntime>(Js).AddSingleton<NavigationManager>(Navigation)
                .AddSingleton<IAccessTokenProvider>(new Tokens())
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["ApiBaseUrl"] = "https://studio.test/", ["AzureAd:DefaultAccessTokenScopes:0"] = "synthetic-scope" }).Build())
                .AddSingleton(new StudioApiClient(http)).AddSingleton(new GenerationApiClient(http))
                .AddSingleton(Initial).AddSingleton<DialogService>().AddSingleton<NotificationService>()
                .AddSingleton<IComponentActivator>(activator).BuildServiceProvider();
            renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        }
        public Task<HtmlRootComponent> Render(Guid? id) => renderer.Dispatcher.InvokeAsync(() =>
            renderer.RenderComponentAsync<AssistantStudio>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { [nameof(AssistantStudio.ProjectId)] = id })));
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
        public Task Set(string name, object value) => renderer.Dispatcher.InvokeAsync(() =>
            typeof(AssistantStudio).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(Component, value));
        public Task Call(string method, params object?[] args) => renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(AssistantStudio).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(Component, args);
            if (result is Task task) await task;
        });
        public async ValueTask DisposeAsync() { await renderer.DisposeAsync(); await services.DisposeAsync(); }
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
        public List<string> Calls { get; } = [];
        public CreateProjectRequest? Created;
        public StudioConversation Conversation = new(1, []);
        public List<StudioChange> Changes = [];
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
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            Calls.Add($"{request.Method} {path}");
            if (path == "/api/assistant/capabilities")
                return CapabilitiesFail ? new(HttpStatusCode.ServiceUnavailable) : Json(new StudioCapabilities(true, false));
            if (request.Method == HttpMethod.Get && path.EndsWith("/assistant/generation-proposals", StringComparison.Ordinal))
                return Json(Array.Empty<StudioGenerationStatus>());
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
            if (path.EndsWith("/book/plan", StringComparison.Ordinal))
                return BookPlan is null ? new(HttpStatusCode.NoContent) : Json(BookPlan);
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
                path.Count(c => c == '/') == 3) return Json(project);
            if (path.EndsWith("/comic-script", StringComparison.Ordinal))
                return Pristine ? new(HttpStatusCode.NoContent) : Json(new ComicScriptDraft { Revision = ScriptRevision, Scenes = [new() { Id = SceneId, Order = 1, Panels =
                    [new() { Id = PanelId, Order = 1, DepictedInstant = Moment },
                     new() { Id = SecondPanelId, Order = 2 }] }] });
            if (path.EndsWith("/comic-storyboard", StringComparison.Ordinal)) return new(HttpStatusCode.NoContent);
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
                        [new(SceneId, PanelId, 1, 0, 0, 1, 1), new(SceneId, SecondPanelId, 2, 0, 1, 1, 1)]) : null)));
            if (path.StartsWith("/api/artifact/", StringComparison.Ordinal))
                return ImageFails && path.EndsWith("/panel", StringComparison.Ordinal) ? new(HttpStatusCode.ServiceUnavailable) :
                    new(HttpStatusCode.OK) { Content = new ByteArrayContent(Convert.FromBase64String(
                        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j8n8AAAAASUVORK5CYII="))
                    { Headers = { ContentType = new("image/png") } } };
            if (path.EndsWith("/book/chapters/chapter-one/image", StringComparison.Ordinal))
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j8n8AAAAASUVORK5CYII="))
                { Headers = { ContentType = new("image/png") } } };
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
        public ValueTask<T> InvokeAsync<T>(string name, object?[]? args) => InvokeAsync<T>(name, default, args);
        public ValueTask<T> InvokeAsync<T>(string name, CancellationToken token, object?[]? args)
        {
            Calls.Add(name);
            if (name == "import") return ValueTask.FromResult((T)(object)this);
            if (name == "start")
            {
                Requests.Add((StudioTurnRequest)args![3]!);
                if (FailNext) { FailNext = false; throw new JSException("synthetic interruption"); }
                OnSend?.Invoke((StudioTurnRequest)args![3]!);
                return ValueTask.FromResult(JsonSerializer.Deserialize<T>("""{"status":200}""", JsonSerializerOptions.Web)!);
            }
            return ValueTask.FromResult(default(T)!);
        }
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
