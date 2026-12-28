using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MaiImageGenerator.Tests;

public sealed class ComicScriptReviewPanelTests
{
    [Fact]
    public async Task OptionalReview_LinksFindingsAndRequiresRefreshAfterAStaleDecision()
    {
        var draft = new ComicScriptDraft
        {
            Revision = 5,
            Brief = new() { Idea = "The parcel arrives.", Format = ComicScriptFormat.Strip, TargetPanelCount = 3 },
            Scenes = [new() { Id = Guid.NewGuid(), Order = 1, Panels = [new() { Id = Guid.NewGuid(), Order = 1 }] }]
        };
        draft.Ending = "Keep the author's ending.";
        var scene = draft.Scenes[0];
        var panel = scene.Panels[0];
        var finding = new ComicScriptFinding(Guid.NewGuid(), scene.Id, panel.Id, "skipped-action", "major",
            "The handoff is not clear.", "Show the parcel change hands.", "medium", null);
        var review = new ComicScriptReview(1, Guid.NewGuid(), draft.Revision, 1, null, [finding]);
        var projectId = Guid.NewGuid();
        var path = $"/api/projects/{projectId:D}/comic-script/review";
        var reads = 0;
        var modelRequests = 0;
        var decisions = 0;
        using var http = new HttpClient(new ScriptHandler(async (request, token) =>
        {
            if (request.Method == HttpMethod.Get)
            {
                Assert.Equal(path, request.RequestUri!.AbsolutePath);
                Assert.Equal("?scriptRevision=5", request.RequestUri.Query);
                return ++reads == 1 ? new(HttpStatusCode.NoContent) : Json(review);
            }
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal(1, body.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal(5, body.RootElement.GetProperty("scriptRevision").GetInt32());
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal(path, request.RequestUri!.AbsolutePath);
                modelRequests++;
                return Json(review);
            }
            Assert.Equal(HttpMethod.Put, request.Method);
            Assert.Equal($"{path}/{review.Id:D}/findings/{finding.Id:D}/decision", request.RequestUri!.AbsolutePath);
            Assert.Equal("rejected", body.RootElement.GetProperty("disposition").GetString());
            Assert.Equal(review.Revision, body.RootElement.GetProperty("reviewRevision").GetInt32());
            if (++decisions == 1)
            {
                review = review with { Revision = 2 };
                return new(HttpStatusCode.Conflict) { Content = new StringContent("The review changed.") };
            }
            review = review with { Revision = 3, Findings = [finding with { Decision = new("rejected", DateTimeOffset.UnixEpoch) }] };
            return Json(review);
        })) { BaseAddress = new Uri("https://studio.test") };
        using var services = new ServiceCollection().AddLogging().AddSingleton(new GenerationApiClient(http)).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        TestPanel instance = null!;
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(ComicScriptReviewPanel.ProjectId)] = projectId,
            [nameof(ComicScriptReviewPanel.Draft)] = draft,
            [nameof(TestPanel.Observe)] = (Action<TestPanel>)(value => instance = value)
        });
        var root = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<TestPanel>(parameters));
        async Task<string> HtmlAsync() => WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(root.ToHtmlString));
        Assert.Equal(0, reads + modelRequests);

        await instance.RunAsync("LoadAsync");
        Assert.Equal(0, modelRequests);
        Assert.Contains("Choix créatifs intentionnels", await HtmlAsync());
        await instance.RunAsync("ReviewAsync");
        var html = await HtmlAsync();
        Assert.Equal(1, modelRequests);
        Assert.Contains($"""href="#comic-script-{panel.Id:N}">Scène 1, case 1</a>""", html);
        Assert.Contains("Scénario v5", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Show the parcel change hands.", html);
        Assert.Contains("ne valident pas le scénario", html);

        await instance.RunAsync("DecideAsync", finding.Id, "rejected");
        html = await HtmlAsync();
        Assert.Contains("The review changed.", html);
        Assert.DoesNotContain("Refuser le conseil", html);
        await instance.RunAsync("LoadAsync");
        await instance.RunAsync("DecideAsync", finding.Id, "rejected");
        Assert.Contains("Conseil refusé.", await HtmlAsync());
        Assert.Equal(2, decisions);
        Assert.Equal(1, modelRequests);
        Assert.Equal("Keep the author's ending.", draft.Ending);
    }

    private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

    private sealed class ScriptHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class TestPanel : ComicScriptReviewPanel
    {
        [Parameter] public Action<TestPanel>? Observe { get; set; }
        protected override void OnInitialized() => Observe?.Invoke(this);

        public Task RunAsync(string method, params object[] args) => InvokeAsync(async () =>
        {
            await (Task)typeof(ComicScriptReviewPanel).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(this, args)!;
            StateHasChanged();
        });
    }
}
