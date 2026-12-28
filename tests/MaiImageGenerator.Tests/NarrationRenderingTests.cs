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
using Microsoft.JSInterop;

namespace MaiImageGenerator.Tests;

public sealed class NarrationRenderingTests
{
    private static readonly NarrationPlanResponse Plan = new("fr-FR", "whole-plan-hash",
    [
        new(1, "Case 1 sur 3. Léa ouvre la porte. Léa dit : « Bonjour ! »", "unit-one"),
        new(2, "Case 2 sur 3. La lampe oscille.", "unit-two"),
        new(3, "Case 3 sur 3. Le soir tombe.", "unit-three")
    ]);
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BoardId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Theory]
    [InlineData(NarrationState.Idle, "Écouter la planche")]
    [InlineData(NarrationState.Loading, "Écouter la planche")]
    [InlineData(NarrationState.Playing, "Mettre en pause")]
    [InlineData(NarrationState.Paused, "Reprendre la lecture")]
    public async Task Controls_RenderPlaylistStateTranscriptAndSinglePoliteRegion(NarrationState state, string label)
    {
        var html = await RenderControls(new()
        {
            [nameof(NarrationControls.Plan)] = Plan,
            [nameof(NarrationControls.IdPrefix)] = "board-text",
            [nameof(NarrationControls.State)] = state,
            [nameof(NarrationControls.CurrentUnit)] = state is NarrationState.Playing or NarrationState.Paused ? 2 : null
        });
        Assert.Contains(label, html);
        Assert.Contains("Lire la transcription", html);
        Assert.Contains("Voix de synthèse (MAI Voice), générée par IA.", html);
        Assert.Contains("prévisualisation publique, sans SLA", html);
        Assert.Contains("id=\"board-text-transcript\"", html);
        Assert.Contains("id=\"board-text-unit-2\"", html);
        foreach (var unit in Plan.Units) Assert.Contains(unit.Text, html);
        Assert.Single(html.Split("role=\"status\"").Skip(1));
        Assert.Contains("aria-live=\"polite\"", html);
        Assert.Contains("aria-describedby=\"board-text-help\"", html);
        Assert.Equal(state is NarrationState.Playing or NarrationState.Paused ? 1 : 0, html.Split("aria-current=\"true\"").Length - 1);
        if (state is NarrationState.Playing or NarrationState.Paused) Assert.Contains("▶ En cours ·", html);
        var stop = html[html.LastIndexOf("<button", html.IndexOf("Arrêter", StringComparison.Ordinal), StringComparison.Ordinal)..];
        stop = stop[..stop.IndexOf("</button>", StringComparison.Ordinal)];
        Assert.Equal(state == NarrationState.Idle, stop.Contains("disabled"));
        foreach (var value in new[] { "0.75", "1", "1.25", "1.5", "2" }) Assert.Contains($"value=\"{value}\"", html);
        Assert.DoesNotContain("Langue de narration", html);
    }

    [Theory]
    [InlineData("Ce chapitre n'a pas encore de texte à lire.")]
    [InlineData("Enregistrez vos modifications pour écouter la dernière version.")]
    [InlineData("Une génération ou un enregistrement est en cours.")]
    public async Task Controls_ChapterExplainsDisabledStateWithoutReadingIllustration(string reason)
    {
        var html = await RenderControls(new()
        {
            [nameof(NarrationControls.ListenLabel)] = "Écouter le chapitre",
            [nameof(NarrationControls.DisabledReason)] = reason,
            [nameof(NarrationControls.Plan)] = Plan
        });
        Assert.Contains("Écouter le chapitre", html);
        Assert.Contains(reason, html);
        Assert.Contains("disabled", html);
        Assert.DoesNotContain("image prompt", html);
    }

    [Theory]
    [InlineData("narration_unavailable", false, "La narration est momentanément indisponible. La transcription reste disponible.")]
    [InlineData("speech_auth_failed", false, "La narration est momentanément indisponible. La transcription reste disponible.")]
    [InlineData("rate_limited", false, "Trop de demandes. Réessayez dans un instant.")]
    [InlineData("narration_stale", false, "Cette planche a changé : rechargez-la pour l'écouter.")]
    [InlineData("narration_stale", true, "Ce chapitre a changé : rechargez-le pour l'écouter.")]
    [InlineData("narration_too_long", true, "Ce chapitre est trop long pour être lu d'un seul bloc.")]
    [InlineData("playback_blocked", true, "Le navigateur a bloqué la lecture. Appuyez de nouveau sur Écouter.")]
    [InlineData("playback_error", false, "La lecture audio a échoué. Appuyez de nouveau sur Écouter.")]
    public async Task Controls_FrenchAlertsRetainExactTranscript(string code, bool chapter, string message)
    {
        Assert.Equal(message, NarrationApiException.MessageFor(code, chapter));
        var html = await RenderControls(new()
        {
            [nameof(NarrationControls.Plan)] = Plan,
            [nameof(NarrationControls.Error)] = NarrationApiException.MessageFor(code, chapter)
        });
        Assert.Contains($"role=\"alert\">{message}", html);
        Assert.Contains(Plan.Units[0].Text, html);
    }

    [Fact]
    public async Task Controls_OnlyMultipleConfiguredLocalesShowAChoice()
    {
        var html = await RenderControls(new() { [nameof(NarrationControls.Locales)] = new[] { "fr-FR", "en-US" } });
        Assert.Contains("Langue de narration", html);
        Assert.Contains("Français", html);
        Assert.Contains("Anglais", html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bar_DisabledOrLegacyCapabilitiesStillLoadTextWithoutSynthesis(bool legacy)
    {
        var requests = new List<string>();
        using var http = Client((request, _) =>
        {
            requests.Add(request.Method + " " + request.RequestUri!.PathAndQuery);
            return Task.FromResult(request.RequestUri.AbsolutePath.EndsWith("/capabilities")
                ? Json(new SpeechCapabilities(new(true, 300), legacy ? null : new(false, ["fr-FR"]))) : Json(Plan));
        });
        await using var fixture = new Fixture(http);
        var root = await fixture.RenderBar();
        var html = await fixture.Html(root);
        Assert.Contains("La narration est momentanément indisponible. La transcription reste disponible.", html);
        Assert.Contains(Plan.Units[0].Text, html);
        Assert.Contains("disabled", html);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request => Assert.StartsWith("GET ", request));
        Assert.Empty(fixture.Js.Calls); // Static rendering neither unlocks nor plays media.
    }

    [Fact]
    public async Task Bar_TranscriptFailureOffersRetryAndNeverInventsText()
    {
        var fail = true;
        using var http = Client((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("/capabilities")
            ? Capabilities() : fail ? Json(new { code = "narration_unavailable", detail = "private upstream detail" }, 503) : Json(Plan)));
        await using var fixture = new Fixture(http);
        var root = await fixture.RenderBar();
        var html = await fixture.Html(root);
        Assert.Contains("role=\"alert\"", html);
        Assert.Contains("Réessayer la transcription", html);
        Assert.DoesNotContain("private upstream detail", html);
        Assert.DoesNotContain(Plan.Units[0].Text, html);
        fail = false;
        await fixture.Call("LoadPlanAsync");
        Assert.Contains(Plan.Units[0].Text, await fixture.Html(root));
    }

    [Fact]
    public async Task Bar_InitialTranscriptLoadingIsIndependentOfPlayback()
    {
        var release = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = Client((request, _) => request.RequestUri!.AbsolutePath.EndsWith("/capabilities") ? Task.FromResult(Capabilities()) : release.Task);
        await using var fixture = new Fixture(http);
        var root = await fixture.BeginBar();
        Assert.Contains("Chargement de la transcription…", await fixture.Html(root));
        Assert.Empty(fixture.Js.Calls);
        release.SetResult(Json(Plan));
        await root.QuiescenceTask;
        Assert.Contains(Plan.Units[2].Text, await fixture.Html(root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Client_UsesAuthenticatedIdentityRoutesAndEntirePlanHashOnly(bool chapter)
    {
        var source = chapter ? new NarrationSource(ProjectId, ChapterId: "chapter / one") : new(ProjectId, BoardId, PanelNumber: 2);
        using var http = Client(async (request, token) =>
        {
            Assert.StartsWith("/" + source.Route, request.RequestUri!.AbsolutePath);
            if (request.Method == HttpMethod.Get)
            {
                Assert.Equal("?locale=fr-FR", request.RequestUri.Query);
                return Json(Plan);
            }
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal(new[] { "unitNumber", "locale", "planHash" }, json.RootElement.EnumerateObject().Select(property => property.Name));
            Assert.Equal(2, json.RootElement.GetProperty("unitNumber").GetInt32());
            Assert.Equal(Plan.Hash, json.RootElement.GetProperty("planHash").GetString());
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            return Audio();
        });
        http.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic-test-token");
        var client = new SpeechApiClient(http);
        Assert.Equal(Plan.Hash, (await client.GetNarrationPlanAsync(source, "fr-FR", default)).Hash);
        Assert.Equal(new byte[] { 1, 2, 3 }, await client.GetNarrationAudioAsync(source, new(2, Plan.Locale, Plan.Hash), default));
    }

    [Theory]
    [InlineData(409, "narration_stale")]
    [InlineData(422, "narration_too_long")]
    [InlineData(429, "rate_limited")]
    [InlineData(502, "speech_auth_failed")]
    [InlineData(503, "narration_unavailable")]
    public async Task Client_NarrationMappingDoesNotChangeDictationMessages(int status, string code)
    {
        using var http = Client((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = JsonContent.Create(new { code, detail = "Never display me." }),
            Headers = { RetryAfter = new(TimeSpan.FromSeconds(5)) }
        }));
        var error = await Assert.ThrowsAsync<NarrationApiException>(() => new SpeechApiClient(http).GetNarrationAudioAsync(
            new(ProjectId, ChapterId: "one"), new(1, "fr-FR", Plan.Hash), default));
        Assert.Equal(NarrationApiException.MessageFor(code, true), error.Message);
        Assert.Equal(TimeSpan.FromSeconds(5), error.RetryAfter);
        Assert.DoesNotContain("Never display", error.Message);
        Assert.Equal("Trop de dictées d'affilée. Réessayez dans un instant.", SpeechApiException.MessageFor("rate_limited"));
    }

    [Fact]
    public async Task Bar_PrefetchesOnlyOneAheadPausesResumesAndRateDoesNotSynthesize()
    {
        var posts = new List<int>();
        using var http = Client(async (request, token) =>
        {
            if (request.Method != HttpMethod.Post) return request.RequestUri!.AbsolutePath.EndsWith("/capabilities") ? Capabilities() : Json(Plan);
            var audio = await request.Content!.ReadFromJsonAsync<NarrationAudioRequest>(token);
            Assert.Equal(Plan.Hash, audio!.PlanHash);
            posts.Add(audio.UnitNumber);
            return Audio();
        });
        await using var fixture = new Fixture(http);
        var root = await fixture.RenderBar();
        await fixture.Register();
        await fixture.Call("ToggleAsync");
        await fixture.Until(() => posts.Count == 2 && fixture.Js.PlayCount == 1);
        Assert.Equal(new[] { 1, 2 }, posts);
        var html = await fixture.Html(root);
        Assert.Contains("aria-current=\"true\"", html);
        Assert.Contains("Lecture de la case 1 sur 3.", html);
        await fixture.Call("ToggleAsync");
        Assert.Contains("Reprendre la lecture", await fixture.Html(root));
        await fixture.Call("SetRateAsync", new ChangeEventArgs { Value = "1.5" });
        await fixture.Call("ToggleAsync");
        Assert.Equal(2, posts.Count);
        Assert.Equal(1, fixture.Js.PlayCount);
        await fixture.Component!.OnClipEnded(fixture.Run);
        await fixture.Until(() => fixture.Js.PlayCount == 2);
        Assert.Contains("id=\"test-text-unit-2\" value=\"2\" aria-current=\"true\"", await fixture.Html(root));
        await fixture.Component.StopAsync();
        await fixture.Until(() => fixture.State == NarrationState.Idle);
        Assert.DoesNotContain("aria-current=\"true\"", await fixture.Html(root));
    }

    [Fact]
    public async Task Bar_StoppedRunCannotEraseRestartedRunsPendingPrefetch()
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var aheadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAhead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posts = new List<int>();
        using var http = Client(async (request, token) =>
        {
            if (request.Method != HttpMethod.Post)
                return request.RequestUri!.AbsolutePath.EndsWith("/capabilities") ? Capabilities() : Json(Plan);
            var payload = await request.Content!.ReadFromJsonAsync<NarrationAudioRequest>(token);
            posts.Add(payload!.UnitNumber);
            if (posts.Count == 1)
            {
                firstStarted.SetResult();
                await releaseFirst.Task; // A late response deliberately ignores the stopped run's cancellation.
            }
            else if (payload.UnitNumber == 2)
            {
                aheadStarted.TrySetResult();
                await releaseAhead.Task;
            }
            return Audio();
        });
        await using var fixture = new Fixture(http);
        await fixture.RenderBar();
        await fixture.Register();
        using var firstCancellation = new CancellationTokenSource();
        await fixture.SetPlaybackCancellation(firstCancellation);
        var firstPlayback = fixture.Call("PlayAsync", Plan, new NarrationSource(ProjectId, BoardId),
            fixture.Run, firstCancellation.Token);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.Component!.StopAsync();
        Assert.True(firstCancellation.IsCancellationRequested);
        await fixture.Call("ToggleAsync");
        await aheadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.Until(() => fixture.Js.PlayCount == 1);

        releaseFirst.SetResult();
        await firstPlayback.WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.Component.OnClipEnded(fixture.Run);
        await fixture.Until(() => fixture.CurrentUnit == 2 && fixture.State == NarrationState.Loading);
        releaseAhead.SetResult();
        await fixture.Until(() => fixture.Js.PlayCount == 2);

        Assert.Single(posts, number => number == 2);
        await fixture.Component.StopAsync();
    }

    [Fact]
    public async Task Bar_StopDuringLoadingCancelsAndLateClipNeverPlays()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken audioToken = default;
        using var http = Client(async (request, token) =>
        {
            if (request.Method != HttpMethod.Post) return request.RequestUri!.AbsolutePath.EndsWith("/capabilities") ? Capabilities() : Json(Plan);
            audioToken = token;
            started.SetResult();
            await release.Task; // Deliberately ignore cancellation, simulating a late provider response.
            return Audio();
        });
        await using var fixture = new Fixture(http);
        var root = await fixture.RenderBar();
        await fixture.Register();
        await fixture.Call("ToggleAsync");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(NarrationState.Loading, fixture.State);
        await fixture.Component!.StopAsync();
        Assert.True(audioToken.IsCancellationRequested);
        release.SetResult();
        await fixture.Until(() => fixture.State == NarrationState.Idle);
        Assert.Equal(0, fixture.Js.PlayCount);
        Assert.DoesNotContain("aria-current=\"true\"", await fixture.Html(root));
    }

    [Fact]
    public async Task Bar_NavigationStopsPlaybackAndDisposalRemovesInteropOwnership()
    {
        using var http = Client((request, _) => Task.FromResult(request.Method == HttpMethod.Post ? Audio() :
            request.RequestUri!.AbsolutePath.EndsWith("/capabilities") ? Capabilities() : Json(Plan)));
        await using var fixture = new Fixture(http);
        var root = await fixture.RenderBar();
        await fixture.Register();
        await fixture.Call("ToggleAsync");
        await fixture.Until(() => fixture.State == NarrationState.Playing);
        await fixture.Navigate();
        await fixture.Until(() => fixture.State == NarrationState.Idle);
        Assert.DoesNotContain("aria-current=\"true\"", await fixture.Html(root));
        await fixture.Component!.DisposeAsync();
        Assert.Contains("maiNarration.stop", fixture.Js.Calls);
        Assert.Contains("maiNarration.dispose", fixture.Js.Calls);
    }

    [Fact]
    public async Task SharedCapabilitiesCacheRetainsDictationAndNarrationWithoutDuplicateRequests()
    {
        var reads = 0;
        using var http = Client((_, _) => { reads++; return Task.FromResult(Capabilities()); });
        using var session = new DictationSession(new SpeechApiClient(http));
        Assert.True((await session.CapabilitiesAsync(default)).Dictation.Enabled);
        Assert.Equal(new[] { "fr-FR", "en-US" }, (await session.CapabilitiesAsync(default)).Narration!.Locales);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task Bar_SinglePanelKeepsWholeHashAndOtherImagesTextAlternatives()
    {
        NarrationAudioRequest? sent = null;
        using var http = Client(async (request, token) =>
        {
            if (request.Method != HttpMethod.Post) return request.RequestUri!.AbsolutePath.EndsWith("/capabilities") ? Capabilities() : Json(Plan);
            sent = await request.Content!.ReadFromJsonAsync<NarrationAudioRequest>(token);
            return Audio();
        });
        await using var fixture = new Fixture(http);
        var root = await fixture.RenderBar(new(ProjectId, BoardId, PanelNumber: 2));
        var html = await fixture.Html(root);
        Assert.Contains("Écouter la case 2", html);
        Assert.Contains(Plan.Units[1].Text, html);
        Assert.Contains(Plan.Units[0].Text, html);
        await fixture.Register();
        await fixture.Call("ToggleAsync");
        await fixture.Until(() => fixture.Js.PlayCount == 1);
        Assert.Equal(new(2, "fr-FR", Plan.Hash), sent);
        Assert.Contains("Lecture de la case 2 sur 3.", await fixture.Html(root));
    }

    private static HttpResponseMessage Capabilities() => Json(new SpeechCapabilities(new(true, 300), new(true, ["fr-FR", "en-US"])));
    private static HttpResponseMessage Json<T>(T value, int status = 200) => new((HttpStatusCode)status) { Content = JsonContent.Create(value) };
    private static HttpResponseMessage Audio() => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("audio/mpeg") } }
    };
    private static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(new Handler(send)) { BaseAddress = new("https://narration.test/") };
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
    private static async Task<string> RenderControls(Dictionary<string, object?> parameters)
    {
        using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime>(new FakeJs())
            .AddSingleton<NavigationManager>(new TestNavigation()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<NarrationControls>(ParameterView.FromDictionary(parameters))).ToHtmlString()));
    }
    public sealed class ProbeBar : NarrationBar
    {
        [Parameter] public Action<ProbeBar>? Capture { get; set; }
        protected override void OnInitialized() { base.OnInitialized(); Capture?.Invoke(this); }
        public Task RegisterForTest() => base.OnAfterRenderAsync(false);
        public void RenderForTest() => StateHasChanged();
    }
    private sealed class Fixture : IAsyncDisposable
    {
        public FakeJs Js { get; } = new();
        public ProbeBar? Component { get; private set; }
        private readonly ServiceProvider services;
        private readonly HtmlRenderer renderer;
        private readonly TestNavigation navigation = new();
        public Fixture(HttpClient http)
        {
            services = new ServiceCollection().AddLogging()
                .AddSingleton<IJSRuntime>(Js).AddSingleton<NavigationManager>(navigation)
                .AddSingleton(new SpeechApiClient(http)).AddScoped<DictationSession>().BuildServiceProvider();
            renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        }
        private Dictionary<string, object?> Parameters(NarrationSource? source) => new()
        {
            [nameof(NarrationBar.Source)] = source ?? new(ProjectId, BoardId),
            [nameof(NarrationBar.IdPrefix)] = "test-text",
            [nameof(ProbeBar.Capture)] = (Action<ProbeBar>)(bar => Component = bar)
        };
        public Task<Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent> RenderBar(NarrationSource? source = null) =>
            renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<ProbeBar>(ParameterView.FromDictionary(Parameters(source))));
        public Task<Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent> BeginBar() =>
            renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent<ProbeBar>(ParameterView.FromDictionary(Parameters(null))));
        public async Task<string> Html(Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root) =>
            WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(() => { Component?.RenderForTest(); return root.ToHtmlString(); }));
        public Task Register() => renderer.Dispatcher.InvokeAsync(() => Component!.RegisterForTest());
        public Task Navigate() => renderer.Dispatcher.InvokeAsync(() => navigation.NavigateTo("/projects"));
        public Task Call(string name, params object[] args) => renderer.Dispatcher.InvokeAsync(async () =>
        {
            await (Task)typeof(NarrationBar).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Component, args)!;
            Component!.RenderForTest();
        });
        public int Run => (int)Field("run")!;
        public int? CurrentUnit => (int?)Field("currentUnit");
        public NarrationState State => (NarrationState)Field("state")!;
        public Task SetPlaybackCancellation(CancellationTokenSource cancellation) => renderer.Dispatcher.InvokeAsync(() =>
            typeof(NarrationBar).GetField("playbackCancellation", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(Component, cancellation));
        private object? Field(string name) => typeof(NarrationBar).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Component);
        public async Task Until(Func<bool> condition)
        {
            for (var index = 0; index < 100; index++)
            {
                if (await renderer.Dispatcher.InvokeAsync(condition)) return;
                await Task.Delay(10);
            }
            Assert.True(condition(), "The expected narration lifecycle state was not reached.");
        }
        public async ValueTask DisposeAsync() { await renderer.DisposeAsync(); await services.DisposeAsync(); }
    }
    public sealed class FakeJs : IJSRuntime
    {
        public List<string> Calls { get; } = [];
        public int PlayCount => Calls.Count(call => call == "maiNarration.play");
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, default, args);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Calls.Add(identifier);
            object? result = identifier switch
            {
                "maiNarration.register" => 1d,
                "maiNarration.prepare" => "ready",
                "maiNarration.play" or "maiNarration.resume" => "playing",
                _ => default(TValue)
            };
            return ValueTask.FromResult((TValue)result!);
        }
    }
    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation() => Initialize("https://narration.test/", "https://narration.test/");
        protected override void NavigateToCore(string uri, bool forceLoad) { Uri = ToAbsoluteUri(uri).ToString(); NotifyLocationChanged(false); }
    }
}
