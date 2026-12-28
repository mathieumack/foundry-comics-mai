using System.Net;
using System.Net.Http.Json;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Pages;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Xunit;

namespace MaiImageGenerator.Tests;

public sealed class LegacyRoutesTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BoardId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid BookId = Guid.Parse("77777777-7777-7777-7777-777777777777");

    [Theory]
    [InlineData("/new", false, null, null, "/studio")]
    [InlineData("/new", true, null, null, "/studio?inspire=true")]
    [InlineData("/new/book", false, null, null, "/studio?type=book")]
    [InlineData("/new/book", true, null, null, "/studio?type=book&inspire=true")]
    [InlineData("/boards/new", false, null, null, "/studio")]
    [InlineData("/projects/11111111-1111-1111-1111-111111111111", false, "11111111-1111-1111-1111-111111111111", null,
        "/studio/11111111-1111-1111-1111-111111111111")]
    [InlineData("/projects/11111111-1111-1111-1111-111111111111/book", false, "11111111-1111-1111-1111-111111111111", null,
        "/studio/11111111-1111-1111-1111-111111111111")]
    [InlineData("/projects/11111111-1111-1111-1111-111111111111/boards/33333333-3333-3333-3333-333333333333", false,
        "11111111-1111-1111-1111-111111111111", "33333333-3333-3333-3333-333333333333",
        "/studio/11111111-1111-1111-1111-111111111111?board=33333333-3333-3333-3333-333333333333")]
    public async Task OlderRoutes_ReplaceTheirEntryWithStudioWithoutCallingTheApi(
        string route, bool inspire, string? project, string? board, string expected)
    {
        var api = new LibraryApi();
        await using var fixture = new Fixture(api, route);

        await fixture.RenderAsync(inspire, project is null ? null : Guid.Parse(project), board is null ? null : Guid.Parse(board));

        Assert.Equal($"https://legacy.test{expected}", fixture.Navigation.Uri);
        Assert.True(fixture.Navigation.Replaced);
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task OlderBoardLink_ResolvesTheOwnersProjectDirectly_WithoutScanningTheLibrary()
    {
        var api = new LibraryApi();
        for (var index = 0; index < 60; index++) api.Projects.Add(Project(Guid.NewGuid(), ProjectType.Comic));
        api.Projects.Add(Project(ProjectId, ProjectType.Comic));
        api.Generations[BoardId] = Generation(BoardId, ProjectId);
        await using var fixture = new Fixture(api, $"/boards/new?generationId={BoardId:D}");

        await fixture.RenderAsync(generationId: BoardId);

        Assert.Equal($"https://legacy.test/studio/{ProjectId:D}?board={BoardId:D}", fixture.Navigation.Uri);
        Assert.Equal([$"GET /api/generations/{BoardId:D}"], api.Calls);
    }

    [Fact]
    public async Task OlderBoardLink_ForABoardSavedBeforeItCarriedAProject_ScansTheWholeOwnLibrary()
    {
        var api = new LibraryApi();
        api.Projects.Add(Project(BookId, ProjectType.Book));
        for (var index = 0; index < 40; index++) api.Projects.Add(Project(Guid.NewGuid(), ProjectType.Comic));
        api.Projects.Add(Project(ProjectId, ProjectType.Comic));
        api.Boards[ProjectId] = [Board(BoardId)];
        api.Generations[BoardId] = Generation(BoardId, null);
        await using var fixture = new Fixture(api, $"/boards/new?generationId={BoardId:D}");

        await fixture.RenderAsync(generationId: BoardId);

        Assert.Equal($"https://legacy.test/studio/{ProjectId:D}?board={BoardId:D}", fixture.Navigation.Uri);
        Assert.All(api.Calls, call => Assert.StartsWith("GET ", call));
        Assert.Equal(41, api.Calls.Count(call => call.EndsWith("/boards", StringComparison.Ordinal)));
        Assert.DoesNotContain(api.Calls, call => call.Contains(BookId.ToString("D"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task OlderBoardLink_WithoutAnOwnedBoard_ShowsAnHonestErrorAndNeverGuessesAProject()
    {
        var api = new LibraryApi();
        api.Projects.Add(Project(ProjectId, ProjectType.Comic));
        api.Boards[ProjectId] = [Board(Guid.NewGuid())];
        await using var fixture = new Fixture(api, $"/boards/new?generationId={BoardId:D}");

        var html = await fixture.RenderAsync(generationId: BoardId);

        Assert.Equal("https://legacy.test/boards/new?generationId=" + BoardId.ToString("D"), fixture.Navigation.Uri);
        Assert.Contains("Aucune histoire de votre bibliothèque ne contient cette planche.", html);
        Assert.Contains("href=\"/projects\"", html);
        Assert.Contains("role=\"alert\"", html);
        Assert.Equal([$"GET /api/generations/{BoardId:D}"], api.Calls);
    }

    [Fact]
    public async Task OlderBoardLink_LibraryFailureIsExplicitAndDoesNotNavigate()
    {
        var api = new LibraryApi { Fails = true };
        await using var fixture = new Fixture(api, $"/boards/new?generationId={BoardId:D}");

        var html = await fixture.RenderAsync(generationId: BoardId);

        Assert.Contains("La planche n'a pas pu être retrouvée.", html);
        Assert.Contains("Retrouver mes histoires", html);
        Assert.EndsWith($"/boards/new?generationId={BoardId:D}", fixture.Navigation.Uri);
    }

    private static ProjectResponse Project(Guid id, ProjectType type) =>
        new(id, "Synthetic legacy story", null, type, null, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, []);

    private static GenerationSummaryResponse Board(Guid id) =>
        new(id, "Synthetic board", DateTimeOffset.UnixEpoch, GenerationStatus.Completed, null, 1, 1);

    private static GenerationResponse Generation(Guid id, Guid? project) =>
        new(id, "Synthetic board", null, null, DateTimeOffset.UnixEpoch, false, BoardTemplate.Standard, [],
            GenerationStatus.Completed, 1, 1, [], null, null, ProjectId: project);

    public sealed class ProbeRoutes : LegacyRoutes
    {
        [Parameter] public Guid? Generation { get; set; }
        [Parameter] public bool Inspiration { get; set; }

        protected override Task OnParametersSetAsync()
        {
            GenerationId = Generation;
            Inspire = Inspiration;
            return base.OnParametersSetAsync();
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly ServiceProvider services;
        private readonly HtmlRenderer renderer;
        public TestNavigation Navigation { get; }

        public Fixture(LibraryApi api, string route)
        {
            Navigation = new(route);
            var http = new HttpClient(api) { BaseAddress = new("https://legacy.test/") };
            services = new ServiceCollection().AddLogging().AddSingleton<NavigationManager>(Navigation)
                .AddSingleton<IJSRuntime>(new NoJs()).AddSingleton(new GenerationApiClient(http)).BuildServiceProvider();
            renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        }

        public async Task<string> RenderAsync(bool inspire = false, Guid? project = null, Guid? board = null, Guid? generationId = null)
        {
            var parameters = new Dictionary<string, object?>
            {
                [nameof(ProbeRoutes.Generation)] = generationId,
                [nameof(ProbeRoutes.Inspiration)] = inspire,
                [nameof(LegacyRoutes.ProjectId)] = project,
                [nameof(LegacyRoutes.BoardId)] = board
            };
            return WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var root = await renderer.RenderComponentAsync<ProbeRoutes>(ParameterView.FromDictionary(parameters));
                return root.ToHtmlString();
            }));
        }

        public async ValueTask DisposeAsync()
        {
            await renderer.DisposeAsync();
            await services.DisposeAsync();
        }
    }

    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => ValueTask.FromResult(default(T)!);
    }

    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation(string route) => Initialize("https://legacy.test/", "https://legacy.test" + route);
        public bool Replaced { get; private set; }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            Replaced = options.ReplaceHistoryEntry;
            Uri = ToAbsoluteUri(uri).ToString();
            NotifyLocationChanged(false);
        }
    }

    private sealed class LibraryApi : HttpMessageHandler
    {
        public List<ProjectResponse> Projects { get; } = [];
        public Dictionary<Guid, GenerationSummaryResponse[]> Boards { get; } = [];
        public Dictionary<Guid, GenerationResponse> Generations { get; } = [];
        public List<string> Calls { get; } = [];
        public bool Fails { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Calls.Add($"{request.Method} {path}");
            if (Fails) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            if (path == "/api/projects") return Task.FromResult(Json(Projects));
            var segments = path.Split('/');
            if (segments is ["", "api", "generations", var generation] && Guid.TryParse(generation, out var generationId))
                return Task.FromResult(Generations.TryGetValue(generationId, out var found)
                    ? Json(found) : new HttpResponseMessage(HttpStatusCode.NotFound));
            return segments is ["", "api", "projects", var id, "boards"] && Guid.TryParse(id, out var projectId)
                ? Task.FromResult(Json(Boards.GetValueOrDefault(projectId) ?? []))
                : throw new InvalidOperationException($"Unexpected synthetic route {request.Method} {path}");
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
