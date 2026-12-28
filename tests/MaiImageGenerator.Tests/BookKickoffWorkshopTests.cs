using System.Collections;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Pages;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Radzen;

namespace MaiImageGenerator.Tests;

public sealed class BookKickoffWorkshopTests
{
    [Fact]
    public async Task BookEntryHandlesReusedWizardWithoutOverridingManualFormatSelection()
    {
        using var api = new BookApi();
        await using var view = new View(api);
        var wizard = await view.RenderAsync<Create>();
        view.Navigation.NavigateTo("/new/book");
        await view.ParametersAsync(wizard);
        Assert.Equal(ProjectType.Book, Get(wizard, "type"));
        await view.ChangeAsync(() => Set(wizard, "type", ProjectType.Comic), wizard);
        await view.ParametersAsync(wizard);
        Assert.Equal(ProjectType.Comic, Get(wizard, "type"));
        view.Navigation.NavigateTo("/new");
        await view.ParametersAsync(wizard);
        Assert.Equal(ProjectType.Comic, Get(wizard, "type"));
        Assert.Empty(api.Commands);
        Assert.Equal(0, api.ProjectCreates);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BookWizardKeepsPrimaryAndSecondaryActionsAndSendsOnlyTheBookFlag(bool kickoff)
    {
        using var api = new BookApi();
        await using var view = new View(api);
        view.Navigation.NavigateTo("/new/book");
        var wizard = await view.RenderAsync<Create>();
        await view.ChangeAsync(() =>
        {
            Set(wizard, "step", 3);
            Set(wizard, "idea", new string('星', 4000)); // The comic-only encoded budget must not gate books.
            Set(wizard, "title", "Le jardin lunaire");
        }, wizard);
        var html = await view.HtmlAsync();
        Assert.Contains("Tout préparer avec MAI", html);
        Assert.Contains("Préparer mon plan", html);
        Assert.Contains("MAI écrit le plan, crée les personnages et propose une scène à illustrer par chapitre. Il ne vous restera qu'à ajouter les photos.", html);
        Assert.DoesNotContain("32 768", html);
        await view.CallAsync(wizard, "NextAsync", false, kickoff);
        Assert.Equal(1, api.ProjectCreates);
        Assert.Equal(new GenerateBookPlanRequest(8, kickoff), Assert.Single(api.Starts));
        Assert.EndsWith($"/projects/{api.ProjectId:D}/book", view.Navigation.Uri);
        Assert.DoesNotContain(api.Commands, command => command.Contains("comic", StringComparison.Ordinal));
        Assert.DoesNotContain(api.Commands, command => command.Contains("prose", StringComparison.Ordinal) || command.Contains("images", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WizardGuardsDoubleSubmitAndRetriesAgainstTheAlreadyCreatedProject()
    {
        using var api = new BookApi { StartFails = true };
        await using var view = new View(api);
        var wizard = await view.RenderAsync<Create>();
        await view.ChangeAsync(() =>
        {
            Set(wizard, "step", 3);
            Set(wizard, "type", ProjectType.Book);
            Set(wizard, "idea", "Léa et Pixel explorent la Lune.");
            Set(wizard, "title", "Le jardin lunaire");
        }, wizard);
        await view.CallAsync(wizard, "NextAsync", false, true);
        var html = await view.HtmlAsync();
        Assert.Contains("La préparation du livre n’a pas été confirmée.", html);
        Assert.Contains("ouvrez le livre", html);
        Assert.DoesNotContain("upstream-private", html);
        api.StartFails = false;
        api.StartGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var send = view.CallAsync(wizard, "NextAsync", false, true);
        await api.StartEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await view.CallAsync(wizard, "NextAsync", false, true);
        Assert.Equal(2, api.Starts.Count);
        Assert.Equal(1, api.ProjectCreates);
        Assert.True((bool)Get(wizard, "isBusy")!);
        api.StartGate.SetResult();
        await send;
        Assert.EndsWith("/book", view.Navigation.Uri);
        Assert.Equal(1, api.ProjectCreates);
    }

    [Theory]
    [InlineData(GenerationStatus.Pending)]
    [InlineData(GenerationStatus.Processing)]
    public async Task PreparingReloadUsesPersistedKickoffCopyWithoutReadinessOrInventedPercent(GenerationStatus status)
    {
        using var api = new BookApi { Plan = new(status, true, null, [], Kickoff: true) };
        await using var view = new View(api);
        await view.RenderBookAsync(api.ProjectId);
        var html = await view.HtmlAsync();
        Assert.Contains("MAI prépare votre livre : plan, personnages et scènes à illustrer. Vous pouvez quitter cette page, la préparation continue.", html);
        Assert.Contains("aria-live=\"polite\"", html);
        Assert.DoesNotContain("Votre livre est prêt à être rédigé et illustré", html);
        Assert.DoesNotContain("%", System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", ""));
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task FailedKickoffReloadRetriesWithTheOriginallyRequestedCount()
    {
        using var api = new BookApi
        {
            Plan = new(GenerationStatus.Failed, false, "Sanitized", [], ErrorCode: "invalid-output",
                Kickoff: true, RequestedChapterCount: 13)
        };
        await using var view = new View(api);
        var book = await view.RenderBookAsync(api.ProjectId);
        Assert.Contains("value=\"13\"", await view.HtmlAsync());

        await view.CallAsync(book, "GeneratePlanCoreAsync", true);

        Assert.Equal(new GenerateBookPlanRequest(13, Kickoff: true), Assert.Single(api.Starts));
    }

    [Fact]
    public async Task PendingResendUsesOnlyTheDedicatedRouteAndUnconfirmedCallShowsNoRetry()
    {
        using var api = new BookApi
        {
            Plan = new(GenerationStatus.Pending, true, null, [], Kickoff: true, RequestedChapterCount: 13,
                CanResendKickoff: true)
        };
        await using var view = new View(api);
        var book = await view.RenderBookAsync(api.ProjectId);
        Assert.Contains("Renvoyer la même préparation", await view.HtmlAsync());
        await view.CallAsync(book, "ResendKickoffAsync");
        Assert.Equal("POST /book/plan/resend", Assert.Single(api.Commands));
        Assert.Empty(api.Starts);

        using var processing = new BookApi
        {
            Plan = new(GenerationStatus.Processing, true, null, [], Kickoff: true, RequestedChapterCount: 13,
                KickoffOutcomeUnconfirmed: true)
        };
        await using var processingView = new View(processing);
        await processingView.RenderBookAsync(processing.ProjectId);
        var html = await processingView.HtmlAsync();
        Assert.Contains("Le résultat de la préparation n’est pas confirmé.", html);
        Assert.DoesNotContain("Renvoyer la même préparation", html);
        Assert.DoesNotContain("Réessayer", html);
    }

    [Fact]
    public async Task AmbiguousKickoffShowsBillingWarningAndOnlySendsConfirmedRequest()
    {
        var requestId = Guid.NewGuid().ToString("N");
        using var api = new BookApi
        {
            Plan = new(GenerationStatus.Processing, true, null, [], Kickoff: true, RequestedChapterCount: 13,
                KickoffOutcomeUnconfirmed: true, RetriableKickoffRequestId: requestId)
        };
        await using var view = new View(api);
        var book = await view.RenderBookAsync(api.ProjectId);
        Assert.Contains("Relancer la préparation", await view.HtmlAsync());
        await view.CallAsync(book, "ConfirmKickoffRestartAsync");
        await view.CallAsync(book, "ShowKickoffRestartConfirmation");
        var html = await view.HtmlAsync();
        Assert.Contains("L’appel précédent a peut-être déjà été exécuté et facturé.", html);
        Assert.Contains("Une nouvelle tentative peut entraîner une deuxième facturation.", html);
        Assert.Empty(api.Commands);
        await view.CallAsync(book, "CancelKickoffRestart");
        await view.CallAsync(book, "ConfirmKickoffRestartAsync");
        Assert.Empty(api.Commands);

        await view.CallAsync(book, "ShowKickoffRestartConfirmation");
        await view.CallAsync(book, "ConfirmKickoffRestartAsync");

        Assert.Equal("POST /book/plan/retry-unconfirmed", Assert.Single(api.Commands));
        Assert.Equal(new RetryUnconfirmedBookKickoffRequest(requestId, Confirmed: true), api.LastRetry);
    }

    [Theory]
    [InlineData("ready", true)]
    [InlineData("legacy", false)]
    [InlineData("prose", false)]
    [InlineData("image", false)]
    public async Task ReadinessUsesAppliedMarkerAndActualContentAndKeepsCastAfterGeneration(string state, bool ready)
    {
        using var api = new BookApi();
        if (state == "legacy") api.Plan = api.Plan with { KickoffAppliedAt = null, Kickoff = false };
        if (state == "prose") api.Plan = api.Plan with { Chapters = [api.Plan.Chapters[0] with { Prose = "Un début.", ProseStatus = GenerationStatus.Completed }] };
        if (state == "image") api.Plan = api.Plan with { Chapters = [api.Plan.Chapters[0] with { ImageStatus = GenerationStatus.Completed }] };
        await using var view = new View(api);
        await view.RenderBookAsync(api.ProjectId);
        var html = await view.HtmlAsync();
        Assert.Equal(ready, html.Contains("Votre livre est prêt à être rédigé et illustré"));
        if (ready)
        {
            Assert.Contains("aria-labelledby=\"book-readiness-title\"", html);
            Assert.Contains("2 chapitres", html);
            Assert.Contains("href=\"#book-plan\"", html);
            Assert.Contains("Apparaît dans les chapitres 1, 2", html);
            Assert.Contains("for=\"book-kickoff-photo-lea\"", html);
            Assert.Contains("accept=\"image/png,image/jpeg\"", html);
            Assert.Contains("4 fichiers par envoi · 10 Mo maximum par image.", html);
            Assert.Contains("En cliquant, vous lancez la rédaction de chaque chapitre puis son illustration. Gardez cette page ouverte pendant la génération.", html);
            Assert.DoesNotContain("Générer les éléments manquants", html);
        }
        if (state != "legacy")
        {
            Assert.Contains("<legend", html);
            Assert.Contains("Personnages présents", html);
            Assert.Contains("chapter-one-character-lea", html);
            Assert.Contains("type=\"checkbox\"", html);
        }
        if (state is "prose" or "image") Assert.Contains("Personnages et photos</summary>", html);
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task FinalActionRequiresNamedInlineConfirmationThenUsesExistingSaveProseImagesSequence()
    {
        using var api = new BookApi();
        await using var view = new View(api);
        await view.RenderBookAsync(api.ProjectId);
        var card = view.Component<BookReadinessCard>();
        await view.CallAsync(card, "GenerateAsync", false);
        var html = await view.HtmlAsync();
        Assert.Contains("Léa et Pixel n’ont pas de photo : leur apparence pourra varier d’un chapitre à l’autre. Continuer ?", html);
        Assert.Contains("aria-labelledby=\"book-photo-confirmation-message\"", html);
        Assert.Empty(api.Commands);
        await view.CallAsync(card, "DismissPhotoConfirmation");
        Assert.DoesNotContain("Rédiger et illustrer quand même", await view.HtmlAsync());
        await view.CallAsync(card, "GenerateAsync", false);
        await view.CallAsync(card, "GenerateAsync", true);
        Assert.Equal(["PUT /book/plan", "POST /book/chapters/one/prose/generate", "POST /book/chapters/two/prose/generate", "POST /book/images/generate"], api.Commands);
        Assert.Equal(["lea"], api.LastUpdate!.Chapters[0].CharacterIds);
        html = await view.HtmlAsync();
        Assert.DoesNotContain("Votre livre est prêt à être rédigé et illustré", html);
        Assert.Contains("Personnages et photos</summary>", html);
    }

    [Fact]
    public async Task PhotosSkipConfirmationAndSharedRowsPreserveNameSaveAndUploadCallbacks()
    {
        using var api = new BookApi();
        api.Cast = api.Cast.Select(character => character with { References = [new("photo-" + character.CharacterId, "portrait.png")] }).ToArray();
        await using var view = new View(api);
        var book = await view.RenderBookAsync(api.ProjectId);
        var row = view.Components<ReadinessCharacterRow>().First();
        await view.ChangeAsync(() => row.Character.Name = "Léa pilote", book);
        Assert.True((bool)Property(book, "HasUnsavedNames")!);
        await view.CallAsync(book, "SaveCharacterAsync", row.Character);
        Assert.False((bool)Property(book, "HasUnsavedNames")!);
        Assert.Equal("Léa pilote", api.Cast[0].Name);
        Assert.Contains("1 photo(s)", await view.HtmlAsync());
        await view.CallAsync(book, "UploadReferencesAsync", row.Character, new InputFileChangeEventArgs([new PhotoFile("image/jpeg", 32)]));
        Assert.Equal(2, row.Character.References.Count);
        api.Commands.Clear();
        await view.CallAsync(view.Component<BookReadinessCard>(), "GenerateAsync", false);
        Assert.Contains("POST /book/images/generate", api.Commands);
        Assert.DoesNotContain("Continuer ?", await view.HtmlAsync());
    }

    [Theory]
    [InlineData("image/gif", 32L, 1)]
    [InlineData("image/png", 10485761L, 1)]
    [InlineData("image/jpeg", 32L, 5)]
    public async Task BookUploadsEnforceExistingLimitsBeforeSendingAnything(string mime, long size, int count)
    {
        using var api = new BookApi();
        await using var view = new View(api);
        var book = await view.RenderBookAsync(api.ProjectId);
        var character = view.Components<ReadinessCharacterRow>().First().Character;
        await view.CallAsync(book, "UploadReferencesAsync", character,
            new InputFileChangeEventArgs(Enumerable.Range(0, count).Select(_ => (IBrowserFile)new PhotoFile(mime, size)).ToArray()));
        Assert.Contains("Choisissez au maximum 4 images PNG/JPEG, de 10 Mo maximum chacune.", await view.HtmlAsync());
        Assert.Empty(api.Commands);
    }

    [Theory]
    [InlineData("name", "Enregistrez les noms modifiés")]
    [InlineData("chapter", "Gardez les modifications des chapitres")]
    [InlineData("generating", "Une génération est déjà en cours.")]
    [InlineData("operation", "Une opération est en cours")]
    public async Task ReadinessExplainsDisabledReasonsAndGuardsTheFinalAction(string state, string reason)
    {
        using var api = new BookApi();
        await using var view = new View(api);
        var book = await view.RenderBookAsync(api.ProjectId);
        await view.ChangeAsync(() =>
        {
            if (state == "name") view.Components<ReadinessCharacterRow>().First().Character.Name = "Léa pilote";
            if (state == "chapter") Chapter(book, 0).GetType().GetProperty("Title")!.SetValue(Chapter(book, 0), "Un nouveau titre");
            if (state == "generating") Set(book, "isGenerating", true);
            if (state == "operation") Set(book, "isCharacterSaving", true);
        }, book);
        Assert.Contains(reason, await view.HtmlAsync());
        await view.CallAsync(view.Component<BookReadinessCard>(), "GenerateAsync", false);
        await view.CallAsync(book, "GenerateRemainingAsync");
        Assert.Empty(api.Commands);
        if (state == "name") Assert.True((bool)Property(book, "HasUnsavedChanges")!);
    }

    [Fact]
    public async Task DirtyLinksAndNamesSurvivePollMergeAndSavePersistsExplicitEmptyLinksAndSelection()
    {
        using var api = new BookApi();
        await using var view = new View(api);
        var book = await view.RenderBookAsync(api.ProjectId);
        var first = Chapter(book, 0);
        await view.CallAsync(book, "SetChapterCharacter", first, "lea", false);
        await view.CallAsync(book, "SelectChapter", "two");
        await view.ChangeAsync(() => view.Components<ReadinessCharacterRow>().First().Character.Name = "Léa pilote", book);
        await view.CallAsync(book, "ApplyPlan", api.Plan with
        {
            Chapters = [api.Plan.Chapters[0] with { Summary = "Résumé actualisé", CharacterIds = ["lea", "pixel"] }, api.Plan.Chapters[1]]
        }, false, null);
        await view.CallAsync(book, "MergeCharacters", api.Project());
        Assert.Empty((IEnumerable<string>)first.GetType().GetProperty("CharacterIds")!.GetValue(first)!);
        Assert.Equal("Résumé actualisé", first.GetType().GetProperty("Summary")!.GetValue(first));
        Assert.Equal("two", Get(book, "selectedChapterId"));
        Assert.True((bool)Property(book, "HasUnsavedChapterChanges")!);
        Assert.True((bool)Property(book, "HasUnsavedNames")!);
        await view.CallAsync(book, "SaveAsync");
        Assert.Empty(api.LastUpdate!.Chapters[0].CharacterIds!);
        Assert.False((bool)Property(book, "HasUnsavedChapterChanges")!);
        Assert.True((bool)Property(book, "HasUnsavedNames")!);
        Assert.Equal("two", Get(book, "selectedChapterId"));
    }

    [Theory]
    [InlineData("provider-failed", "Le service de génération")]
    [InlineData("provider-timeout", "Le délai de préparation est dépassé.")]
    [InlineData("content-safety-rejected", "refusée par la sécurité du contenu")]
    [InlineData("invalid-output", "La réponse reçue")]
    [InlineData("inputs-changed", "Le projet a changé")]
    [InlineData("queue-failed", "n’a pas pu être envoyée")]
    [InlineData("unknown", "La préparation du livre a échoué.")]
    public async Task PersistedFailuresUseFrenchCopyAndOfferExplicitKickoffRetryAndPlainPlan(string code, string copy)
    {
        using var api = new BookApi { Plan = new(GenerationStatus.Failed, false, "upstream-private", [], ErrorCode: code, Kickoff: true) };
        await using var view = new View(api);
        var book = await view.RenderBookAsync(api.ProjectId);
        var html = await view.HtmlAsync();
        Assert.Contains(copy, html);
        Assert.Contains("Réessayer", html);
        Assert.Contains("Créer le plan sans personnages", html);
        Assert.DoesNotContain("upstream-private", html);
        await view.CallAsync(book, "GeneratePlanCoreAsync", true);
        await view.CallAsync(book, "GeneratePlanAsync");
        Assert.Equal([true, false], api.Starts.Select(request => request.Kickoff));
        Assert.DoesNotContain(api.Commands, command => command.Contains("prose", StringComparison.Ordinal) || command.Contains("images", StringComparison.Ordinal));
    }

    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object? Get(object target, string field) => target.GetType().GetField(field, Private)!.GetValue(target);
    private static void Set(object target, string field, object? value) => target.GetType().GetField(field, Private)!.SetValue(target, value);
    private static object? Property(object target, string name) => target.GetType().GetProperty(name, Private)!.GetValue(target);
    private static object Chapter(Book book, int index) => ((IList)Get(book, "chapters")!)[index]!;

    // Static rendering plus the component's real handlers and authenticated client's HTTP boundary.
    private sealed class View : IAsyncDisposable
    {
        private readonly ServiceProvider services;
        private readonly HtmlRenderer renderer;
        private readonly CaptureActivator activator = new();
        private HtmlRootComponent root;
        public TestNavigation Navigation { get; } = new();

        public View(BookApi api)
        {
            var http = new HttpClient(api, false) { BaseAddress = new("https://book.test") };
            services = new ServiceCollection().AddLogging().AddSingleton(http).AddSingleton<GenerationApiClient>()
                .AddSingleton<StoryDraftState>().AddSingleton<NavigationManager>(Navigation)
                .AddSingleton<IJSRuntime, NoJs>().AddSingleton<DialogService>()
                .AddSingleton<IComponentActivator>(activator).BuildServiceProvider();
            renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        }
        public Task<T> RenderAsync<T>(Dictionary<string, object?>? parameters = null) where T : IComponent => renderer.Dispatcher.InvokeAsync(async () =>
        {
            root = await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(parameters ?? []));
            return Component<T>();
        });
        public Task<Book> RenderBookAsync(Guid id) => RenderAsync<Book>(new() { [nameof(Book.ProjectId)] = id });
        public Task ParametersAsync(IComponent component) => renderer.Dispatcher.InvokeAsync(() => component.SetParametersAsync(ParameterView.Empty));
        public T Component<T>() => activator.Instances.OfType<T>().Last();
        public IEnumerable<T> Components<T>() => activator.Instances.OfType<T>();
        public Task<string> HtmlAsync() => renderer.Dispatcher.InvokeAsync(() => WebUtility.HtmlDecode(root.ToHtmlString()));
        public Task ChangeAsync(Action change, object component) => renderer.Dispatcher.InvokeAsync(() =>
        {
            change();
            Render(component);
        });
        public Task CallAsync(object component, string method, params object?[] arguments) => renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = component.GetType().GetMethod(method, Private)!.Invoke(component, arguments);
            if (result is Task task) await task;
            Render(component);
        });
        private static void Render(object component) => typeof(ComponentBase).GetMethod("StateHasChanged", Private)!.Invoke(component, null);
        public async ValueTask DisposeAsync()
        {
            await renderer.DisposeAsync();
            await services.DisposeAsync();
        }
    }

    private sealed class CaptureActivator : IComponentActivator
    {
        public List<IComponent> Instances { get; } = [];
        public IComponent CreateInstance(Type componentType)
        {
            var component = (IComponent)Activator.CreateInstance(componentType)!;
            Instances.Add(component);
            return component;
        }
    }
    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation() => Initialize("https://book.test/", "https://book.test/new");
        protected override void SetNavigationLockState(bool value) { }
        protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).ToString();
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => ValueTask.FromResult(default(T)!);
    }
    private sealed class PhotoFile(string mime, long size) : IBrowserFile
    {
        public string Name => "portrait.jpg";
        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
        public long Size => size;
        public string ContentType => mime;
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new MemoryStream(new byte[32]);
    }
    private sealed class BookApi : HttpMessageHandler
    {
        public Guid ProjectId { get; } = Guid.NewGuid();
        public int ProjectCreates { get; private set; }
        public List<GenerateBookPlanRequest> Starts { get; } = [];
        public List<string> Commands { get; } = [];
        public bool StartFails { get; set; }
        public TaskCompletionSource? StartGate { get; set; }
        public TaskCompletionSource StartEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public UpdateBookPlanRequest? LastUpdate { get; private set; }
        public RetryUnconfirmedBookKickoffRequest? LastRetry { get; private set; }
        public ProjectCharacterResponse[] Cast { get; set; } = [new("lea", "Léa", []), new("pixel", "Pixel", [])];
        public BookPlanResponse Plan { get; set; } = new(GenerationStatus.Completed, false, null,
            [MakeChapter("one", 1, ["lea"]), MakeChapter("two", 2, ["lea", "pixel"])],
            KickoffAppliedAt: DateTimeOffset.UnixEpoch, Kickoff: true);
        public ProjectResponse Project() => new(ProjectId, "Le jardin lunaire", "Pastel", ProjectType.Book,
            "Léa et Pixel explorent la Lune.", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, Cast);
        private static BookChapterResponse MakeChapter(string id, int number, string[] characters) => new(
            id, number, $"Chapitre {number}", "Le jardin se réveille.", "Léa découvre la graine.", "La nuit continue.",
            null, null, GenerationStatus.Pending, null, "La graine brille dans le jardin.", null, GenerationStatus.Pending, null, CharacterIds: characters);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/projects" && request.Method == HttpMethod.Post)
            {
                ProjectCreates++;
                return Json(Project(), HttpStatusCode.Created);
            }
            var relative = path.Replace($"/api/projects/{ProjectId:D}", "", StringComparison.Ordinal);
            if (request.Method == HttpMethod.Get)
            {
                if (relative == "") return Json(Project());
                if (relative == "/book/plan") return Json(Plan);
                throw new InvalidOperationException("Unexpected GET: " + relative);
            }
            Commands.Add($"{request.Method} {relative}");
            if (relative == "/book/plan/generate")
            {
                Starts.Add((await request.Content!.ReadFromJsonAsync<GenerateBookPlanRequest>(token))!);
                if (StartFails) return Json(new { detail = "upstream-private" }, HttpStatusCode.ServiceUnavailable);
                if (StartGate is not null) { StartEntered.TrySetResult(); await StartGate.Task.WaitAsync(token); }
                return Json(Plan, HttpStatusCode.Accepted);
            }
            if (relative == "/book/plan/resend")
                return Json(Plan, HttpStatusCode.Accepted);
            if (relative == "/book/plan/retry-unconfirmed")
            {
                LastRetry = await request.Content!.ReadFromJsonAsync<RetryUnconfirmedBookKickoffRequest>(token);
                Plan = Plan with { Status = GenerationStatus.Pending, KickoffOutcomeUnconfirmed = false,
                    RetriableKickoffRequestId = null };
                return Json(Plan, HttpStatusCode.Accepted);
            }
            if (relative == "/book/plan")
            {
                LastUpdate = (await request.Content!.ReadFromJsonAsync<UpdateBookPlanRequest>(token))!;
                Plan = Plan with { Chapters = LastUpdate.Chapters.Select(chapter =>
                {
                    var saved = Plan.Chapters.Single(item => item.Id == chapter.Id);
                    return saved with { Title = chapter.Title, Summary = chapter.Summary, Prose = chapter.Prose,
                        ImagePrompt = chapter.ImagePrompt, CharacterIds = chapter.CharacterIds };
                }).ToArray() };
                return Json(Plan);
            }
            if (relative.StartsWith("/book/chapters/", StringComparison.Ordinal))
            {
                var id = relative.Split('/')[3];
                Plan = Plan with { Chapters = Plan.Chapters.Select(chapter => chapter.Id == id
                    ? chapter with { Prose = "Le récit commence.", ProseStatus = GenerationStatus.Completed } : chapter).ToArray() };
                return Json(Plan);
            }
            if (relative == "/book/images/generate")
            {
                Plan = Plan with { Chapters = Plan.Chapters.Select(chapter => chapter with { ImageStatus = GenerationStatus.Completed }).ToArray() };
                return Json(Plan);
            }
            if (relative.EndsWith("/references", StringComparison.Ordinal))
                return Json(new ReferenceUploadResponse("photo-new", "portrait.jpg"));
            if (relative.StartsWith("/characters/", StringComparison.Ordinal))
            {
                var id = relative.Split('/')[2];
                var input = (await request.Content!.ReadFromJsonAsync<ProjectCharacterRequest>(token))!;
                Cast = Cast.Select(character => character.CharacterId == id ? character with { Name = input.Name } : character).ToArray();
                return Json(Cast.Single(character => character.CharacterId == id));
            }
            throw new InvalidOperationException("Unexpected command: " + relative);
        }
        private static HttpResponseMessage Json<T>(T value, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = JsonContent.Create(value) };
    }
}
