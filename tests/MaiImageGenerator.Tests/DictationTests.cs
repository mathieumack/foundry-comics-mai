using System.Net;
using System.Net.Http.Json;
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

public sealed class DictationTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task Control_RendersHiddenIdleRecordingAndTranscribing(bool enabled, bool recording, bool busy)
    {
        var html = await RenderAsync<DictationControl>(new()
        {
            [nameof(DictationControl.Available)] = enabled,
            [nameof(DictationControl.Recording)] = recording,
            [nameof(DictationControl.Busy)] = busy,
            [nameof(DictationControl.Elapsed)] = 270,
            [nameof(DictationControl.Announcement)] = recording ? "Il reste 30 secondes" : null,
            [nameof(DictationControl.HelpId)] = "audio-help"
        });
        if (!enabled) { Assert.DoesNotContain("<button", html); return; }
        Assert.Contains("type=\"button\"", html);
        Assert.Contains($"aria-pressed=\"{(recording ? "true" : "false")}\"", html);
        Assert.Contains("aria-describedby=\"audio-help\"", html);
        Assert.Contains("aria-live=\"polite\"", html);
        Assert.Contains("Il n'est pas conservé.", html);
        Assert.Contains(recording ? "Arrêter la dictée" : busy ? "Transcription en cours…" : "Dicter", html);
        if (recording) { Assert.Contains("04:30", html); Assert.Contains("aria-hidden=\"true\"", html); }
        if (busy) Assert.Contains("disabled", html);
    }

    [Theory]
    [InlineData("permission_denied", "Le micro est bloqué.")]
    [InlineData("no_microphone", "Je n'ai rien entendu.")]
    [InlineData("no_speech", "Je n'ai rien entendu.")]
    [InlineData("rate_limited", "Trop de dictées d'affilée.")]
    [InlineData("dictation_unavailable", "La dictée est momentanément indisponible.")]
    public async Task Control_AnnouncesSpecificFrenchErrorsAndOffersRetry(string code, string message)
    {
        var retry = code is "rate_limited" or "dictation_unavailable";
        var html = await RenderAsync<DictationControl>(new()
        {
            [nameof(DictationControl.Available)] = true,
            [nameof(DictationControl.Retryable)] = retry,
            [nameof(DictationControl.Error)] = SpeechApiException.MessageFor(code)
        });
        Assert.Contains("role=\"alert\"", html);
        Assert.Contains(message, html);
        Assert.Equal(retry, html.Contains("Réessayer la transcription"));
        Assert.Equal(retry, html.Contains("Abandonner"));
    }

    [Fact]
    public async Task Session_CachesCapabilitiesAndAllowsOnlyOneOwner()
    {
        var calls = 0;
        using var http = new HttpClient(new Handler(_ =>
        {
            calls++;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new SpeechCapabilities(new(true, 300))) };
        })) { BaseAddress = new Uri("https://studio.test/") };
        using var session = new DictationSession(new(http));
        Assert.True((await session.CapabilitiesAsync(default)).Dictation.Enabled);
        Assert.Equal(300, (await session.CapabilitiesAsync(default)).Dictation.MaxSeconds);
        Assert.Equal(1, calls);
        Assert.True(session.TryAcquire("one"));
        Assert.False(session.TryAcquire("two"));
        session.Release("two");
        Assert.Equal("one", session.ActiveId);
        session.Release("one");
        Assert.True(session.TryAcquire("two"));
    }

    [Theory]
    [InlineData(429, "rate_limited", true)]
    [InlineData(503, "dictation_unavailable", true)]
    [InlineData(422, "no_speech", false)]
    public async Task Client_UploadsStreamOnlyAndMapsSafeFailureWithRetryAfter(int status, string code, bool retryable)
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("/api/speech/transcriptions", request.RequestUri!.AbsolutePath);
            var form = Assert.IsType<MultipartFormDataContent>(request.Content);
            Assert.Single(form);
            Assert.Equal("audio/wav", form.First().Headers.ContentType!.MediaType);
            return new((HttpStatusCode)status)
            {
                Content = JsonContent.Create(new { code, detail = "Do not display this" }),
                Headers = { RetryAfter = new(TimeSpan.FromSeconds(5)) }
            };
        })) { BaseAddress = new Uri("https://studio.test/") };
        var error = await Assert.ThrowsAsync<SpeechApiException>(() => new SpeechApiClient(http).TranscribeAsync(new AudioStream(), null, default));
        Assert.Equal(retryable, error.Retryable);
        Assert.Equal(TimeSpan.FromSeconds(5), error.RetryAfter);
        Assert.DoesNotContain("Do not display", error.Message);
    }

    [Fact]
    public async Task Client_UsesOnlyProjectIdForBiasAndParsesServerResponse()
    {
        var id = Guid.NewGuid();
        using var http = new HttpClient(new Handler(request =>
        {
            var form = Assert.IsType<MultipartFormDataContent>(request.Content);
            Assert.Equal(new[] { "audio", "projectId" }, form.Select(part => part.Headers.ContentDisposition!.Name!.Trim('"')));
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new TranscriptionResponse("Bonjour", "fr", 1000)) };
        })) { BaseAddress = new Uri("https://studio.test/") };
        Assert.Equal("Bonjour", (await new SpeechApiClient(http).TranscribeAsync(new AudioStream(), id, default)).Text);
    }

    [Fact]
    public async Task Button_StaticRenderingDoesNotProbeBrowserOrShowUnavailableFeature()
    {
        Assert.DoesNotContain("<button", await RenderAsync<DictationButton>(new() { [nameof(DictationButton.TargetId)] = "idea" }));
    }

    private static async Task<string> RenderAsync<T>(Dictionary<string, object?> parameters) where T : IComponent
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(parameters))).ToHtmlString()));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(send(request));
    }
    private sealed class AudioStream : IJSStreamReference
    {
        public long Length => SpeechTests.Wav().Length;
        public ValueTask<Stream> OpenReadStreamAsync(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Stream>(new MemoryStream(SpeechTests.Wav()));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
