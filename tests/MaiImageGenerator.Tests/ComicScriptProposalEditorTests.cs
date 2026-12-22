using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MaiImageGenerator.Tests;

public sealed class ComicScriptProposalEditorTests
{
    [Fact]
    public async Task PreviewAndFailedAlternativesKeepAuthorText_SelectionPersistsOnlyOnSave()
    {
        var saved = Script("Author-approved ending.", 7);
        var primary = Script("A lantern lights up.", 7) with { StoryPromise = "Find the pier." };
        var alternative = Script("A ship sounds its horn.", 7) with { StoryPromise = "Follow the sound." };
        var other = Script("Pip ties a ribbon to the pier.", 7) with { StoryPromise = "Leave a trail." };
        var requests = new List<ComicScriptProposalRequest>();
        var writes = 0;
        var projectId = Guid.NewGuid();
        using var http = new HttpClient(new ScriptHandler(async (request, token) =>
        {
            var resource = $"/api/projects/{projectId:D}/comic-script";
            if (request.RequestUri!.AbsolutePath == $"/api/projects/{projectId:D}/comic-preparation")
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                return Json(new { SchemaVersion = 1, Creator = (object?)null });
            }
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal($"{resource}/proposals", request.RequestUri!.AbsolutePath);
                var body = (await request.Content!.ReadFromJsonAsync<ComicScriptProposalRequest>(token))!;
                requests.Add(body);
                Assert.Equal(saved.Revision, body.Revision);
                if (body.AlternativeTo is null)
                    return Json(new[] { primary });
                Assert.Equal(primary.Ending, body.AlternativeTo.Ending);
                return requests.Count == 2
                    ? new(HttpStatusCode.BadGateway) { Content = new StringContent("Model unavailable.") }
                    : Json(new[] { alternative, other });
            }

            Assert.Equal(resource, request.RequestUri!.AbsolutePath);
            if (request.Method == HttpMethod.Put)
            {
                var draft = (await request.Content!.ReadFromJsonAsync<ComicScriptDraft>(token))!;
                Assert.Equal(alternative.Ending, draft.Ending);
                Assert.Equal(7, draft.Revision);
                saved = draft with { Revision = 8 };
                writes++;
            }
            return Json(saved);
        })) { BaseAddress = new Uri("https://studio.test") };
        using var services = new ServiceCollection().AddLogging().AddSingleton(new GenerationApiClient(http)).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        TestEditor editor = null!;
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(ComicScriptEditor.ProjectId)] = projectId,
            [nameof(ComicScriptEditor.Active)] = true,
            [nameof(TestEditor.Observe)] = (Action<TestEditor>)(instance => editor = instance)
        });
        var root = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<TestEditor>(parameters));
        async Task<string> HtmlAsync() => WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(root.ToHtmlString));
        Assert.Empty(requests);
        Assert.DoesNotContain("Demander deux variantes", await HtmlAsync());

        await editor.RunAsync("CreateProposalsAsync", false);
        Assert.Single(requests);
        Assert.Contains("Demander deux variantes", await HtmlAsync());
        Assert.Contains("Author-approved ending.", await HtmlAsync());
        await editor.RunAsync("CreateProposalsAsync", true);
        Assert.Contains("Model unavailable.", await HtmlAsync());
        Assert.Contains("A lantern lights up.", await HtmlAsync());
        Assert.Contains("Author-approved ending.", await HtmlAsync());
        Assert.Equal(0, writes);

        await editor.RunAsync("CreateProposalsAsync", true);
        Assert.Contains("Variante 2", await HtmlAsync());
        var proposals = (IReadOnlyList<ComicScriptDraft>)typeof(ComicScriptEditor)
            .GetField("proposals", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
        await editor.RunAsync("UseProposalAsync", proposals[1]);
        Assert.DoesNotContain("Author-approved ending.", await HtmlAsync());
        Assert.DoesNotContain("Ouvrir la relecture", await HtmlAsync());
        Assert.Equal("Author-approved ending.", saved.Ending);
        Assert.Equal(0, writes);

        await editor.RunAsync("SaveAsync");
        Assert.Equal(1, writes);
        Assert.Contains("Version 8 enregistrée.", await HtmlAsync());
        await editor.RunAsync("LoadAsync");
        Assert.Contains(alternative.Ending!, await HtmlAsync());
        Assert.DoesNotContain("Variante 2", await HtmlAsync());
    }

    private static ComicScriptDraft Script(string ending, int revision) =>
        ComicScriptDraft.Start("Pip finds its way home.", BoardTemplate.Storyline, null, []) with
        {
            Revision = revision,
            Ending = ending
        };

    private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

    private sealed class ScriptHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class TestEditor : ComicScriptEditor
    {
        [Parameter] public Action<TestEditor>? Observe { get; set; }
        protected override void OnInitialized() => Observe?.Invoke(this);

        public Task RunAsync(string method, params object[] args) => InvokeAsync(async () =>
        {
            await (Task)typeof(ComicScriptEditor).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(this, args)!;
            StateHasChanged();
        });
    }
}
