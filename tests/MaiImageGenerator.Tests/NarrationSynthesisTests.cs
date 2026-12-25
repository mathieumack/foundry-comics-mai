using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Azure.Core;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Tests;

public sealed class NarrationSynthesisTests
{
    private const string Ssml = "<speak xmlns=\"http://www.w3.org/2001/10/synthesis\"><voice name=\"fr-FR-Harper:MAI-Voice-2.1-Flash\">Private story.</voice></speak>";
    internal static readonly byte[] Mp3 = [0xff, 0xfb, 0x90, 0x00, 1, 2, 3];

    [Fact]
    public async Task Provider_UsesProvenKeylessRouteAndOnlySafeTelemetry()
    {
        var logger = new CapturedLogger();
        var credential = new Credential();
        var calls = 0;
        var measurements = new List<(string Name, double Value)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == SpeechTelemetry.MeterName) meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            lock (measurements) measurements.Add((instrument.Name, value));
            Assert.DoesNotContain(tags.ToArray(), tag => tag.Value?.ToString()?.Contains("Private") == true);
        });
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            lock (measurements) measurements.Add((instrument.Name, value));
        });
        listener.Start();
        using var http = new HttpClient(new Handler(async (request, token) =>
        {
            calls++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://sample.cognitiveservices.azure.com/tts/cognitiveservices/v1", request.RequestUri!.ToString());
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("fake-token", request.Headers.Authorization.Parameter);
            Assert.Equal("application/ssml+xml", request.Content!.Headers.ContentType!.MediaType);
            Assert.Equal("utf-8", request.Content.Headers.ContentType.CharSet);
            Assert.Equal(Ssml, await request.Content.ReadAsStringAsync(token));
            Assert.Equal("audio-24khz-96kbitrate-mono-mp3", Assert.Single(request.Headers.GetValues("X-Microsoft-OutputFormat")));
            Assert.False(request.Headers.Contains("Ocp-Apim-Subscription-Key"));
            return Audio();
        }));
        var audio = await Provider(http, logger, credential).SynthesizeAsync(Ssml, default);
        Assert.Equal(Mp3, audio.Content);
        Assert.Equal("audio/mpeg", audio.ContentType);
        Assert.Equal(1, calls);
        Assert.Equal(new[] { "https://cognitiveservices.azure.com/.default" }, credential.Scopes);
        Assert.Contains(logger.Entries, entry => entry.Contains("Speech.Synthesize") && entry.Contains("Succeeded"));
        Assert.DoesNotContain(logger.Entries, entry => entry.Contains("Private") || entry.Contains("<speak") || entry.Contains("fake-token"));
        lock (measurements)
        {
            Assert.Contains(measurements, item => item.Name == "speech.narration.characters" && item.Value == "Private story.".Length);
            Assert.Contains(measurements, item => item.Name == "speech.narration.outcomes" && item.Value == 1);
            Assert.Contains(measurements, item => item.Name == "speech.narration.latency" && item.Value >= 0);
        }
    }

    [Theory]
    [InlineData(400, 503, "narration_unavailable")]
    [InlineData(401, 502, "speech_auth_failed")]
    [InlineData(403, 502, "speech_auth_failed")]
    [InlineData(404, 503, "narration_unavailable")]
    [InlineData(429, 429, "rate_limited")]
    [InlineData(500, 503, "narration_unavailable")]
    [InlineData(503, 503, "narration_unavailable")]
    [InlineData(204, 503, "narration_unavailable")]
    [InlineData(302, 503, "narration_unavailable")]
    public async Task Provider_MapsStatusesWithoutReadingOrLoggingErrorBodyOrRetrying(int upstream, int status, string code)
    {
        var calls = 0;
        var logger = new CapturedLogger();
        using var http = new HttpClient(new Handler((_, _) =>
        {
            calls++;
            var response = new HttpResponseMessage((HttpStatusCode)upstream) { Content = new UnreadableContent() };
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(12));
            return Task.FromResult(response);
        }));
        var error = await Assert.ThrowsAsync<SpeechException>(() => Provider(http, logger).SynthesizeAsync(Ssml, default));
        Assert.Equal(status, error.Status);
        Assert.Equal(code, error.Code);
        Assert.Equal(1, calls);
        if (upstream == 429) Assert.Equal(TimeSpan.FromSeconds(12), error.RetryAfter);
        Assert.DoesNotContain("private-upstream-body", error.ToString());
        Assert.DoesNotContain(logger.Entries, entry => entry.Contains("Private") || entry.Contains("private-upstream-body") || entry.Contains(Ssml));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("wrong-type")]
    [InlineData("not-mp3")]
    [InlineData("declared-too-large")]
    [InlineData("stream-too-large")]
    public async Task Provider_BoundsAndValidatesSuccessBeforeReturningAudio(string invalid)
    {
        using var http = new HttpClient(new Handler((_, _) =>
        {
            var response = Audio();
            if (invalid == "empty") response.Content = new ByteArrayContent([]);
            if (invalid == "not-mp3") response.Content = new ByteArrayContent(Encoding.UTF8.GetBytes("private-upstream-body"));
            if (invalid == "stream-too-large")
                response.Content = new StreamContent(new MemoryStream(new byte[MaiSpeechSynthesizer.MaximumResponseBytes + 1]));
            response.Content.Headers.ContentType = new(invalid == "wrong-type" ? "application/json" : "audio/mpeg");
            if (invalid == "declared-too-large") response.Content.Headers.ContentLength = MaiSpeechSynthesizer.MaximumResponseBytes + 1L;
            return Task.FromResult(response);
        }));
        var error = await Assert.ThrowsAsync<SpeechException>(() => Provider(http).SynthesizeAsync(Ssml, default));
        Assert.Equal(503, error.Status);
        Assert.Equal("narration_unavailable", error.Code);
    }

    [Fact]
    public async Task Provider_CancellationTimeoutTransportAndCredentialFailuresAreDistinct()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        using var http = new HttpClient(new Handler((_, token) => throw new OperationCanceledException(token)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Provider(http).SynthesizeAsync(Ssml, canceled.Token));
        var timeout = await Assert.ThrowsAsync<SpeechException>(() => Provider(http).SynthesizeAsync(Ssml, default));
        Assert.Equal(503, timeout.Status);
        using var broken = new HttpClient(new Handler((_, _) => throw new HttpRequestException("private transport body")));
        Assert.Equal(503, (await Assert.ThrowsAsync<SpeechException>(() => Provider(broken).SynthesizeAsync(Ssml, default))).Status);
        Assert.Equal(502, (await Assert.ThrowsAsync<SpeechException>(() => Provider(http,
            credential: new Credential { Fail = true }).SynthesizeAsync(Ssml, default))).Status);
    }

    [Fact]
    public async Task Provider_BoundsUnknownLengthStreamingResponsesAndSupportsId3Headers()
    {
        var stream = new GeneratedStream(MaiSpeechSynthesizer.MaximumResponseBytes + 1);
        using var http = new HttpClient(new Handler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
            response.Content.Headers.ContentType = new("audio/mpeg");
            Assert.Null(response.Content.Headers.ContentLength);
            return Task.FromResult(response);
        }));
        Assert.Equal(503, (await Assert.ThrowsAsync<SpeechException>(() => Provider(http).SynthesizeAsync(Ssml, default))).Status);
        Assert.Equal(MaiSpeechSynthesizer.MaximumResponseBytes + 1, stream.BytesRead);
        using var id3 = new HttpClient(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent("ID3\0\0\0\0\0\0\0"u8.ToArray())
            { Headers = { ContentType = new MediaTypeHeaderValue("audio/mpeg") } }
        })));
        Assert.Equal("audio/mpeg", (await Provider(id3).SynthesizeAsync(Ssml, default)).ContentType);
    }

    [Fact]
    public async Task Provider_DefenseInDepthRejectsDisabledOversizedAndMalformedSsmlBeforeDispatch()
    {
        using var http = new HttpClient(new Handler((_, _) => throw new Xunit.Sdk.XunitException("Must not dispatch")));
        var disabled = await Assert.ThrowsAsync<SpeechException>(() => Provider(http, enabled: false).SynthesizeAsync(Ssml, default));
        Assert.Equal(503, disabled.Status);
        var huge = "<speak>" + new string('x', 4001) + "</speak>";
        Assert.Equal(422, (await Assert.ThrowsAsync<SpeechException>(() => Provider(http).SynthesizeAsync(huge, default))).Status);
        Assert.Equal(503, (await Assert.ThrowsAsync<SpeechException>(() => Provider(http).SynthesizeAsync("<bad", default))).Status);
        Assert.Equal(TimeSpan.FromSeconds(60), MaiSpeechSynthesizer.BoundRetryAfter(null));
        Assert.Equal(TimeSpan.FromSeconds(1), MaiSpeechSynthesizer.BoundRetryAfter(TimeSpan.FromSeconds(-1)));
        Assert.Equal(TimeSpan.FromSeconds(300), MaiSpeechSynthesizer.BoundRetryAfter(TimeSpan.FromDays(1)));
    }

    private static MaiSpeechSynthesizer Provider(HttpClient http, CapturedLogger? logger = null, Credential? credential = null, bool enabled = true) =>
        new(new Factory(http), credential ?? new(), Options.Create(new SpeechOptions
        { Endpoint = "https://sample.cognitiveservices.azure.com/", Narration = new() { Enabled = enabled } }), logger ?? new());
    private static HttpResponseMessage Audio() => new(HttpStatusCode.OK)
    { Content = new ByteArrayContent(Mp3) { Headers = { ContentType = new MediaTypeHeaderValue("audio/mpeg") } } };

    internal sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
    private sealed class Factory(HttpClient http) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) { Assert.Equal(MaiSpeechSynthesizer.HttpClientName, name); return http; }
    }
    private sealed class Credential : TokenCredential
    {
        public string[] Scopes { get; private set; } = [];
        public bool Fail { get; init; }
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            Scopes = requestContext.Scopes;
            if (Fail) throw new Azure.Identity.AuthenticationFailedException("private credential text");
            return new("fake-token", DateTimeOffset.UtcNow.AddHours(1));
        }
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
    private sealed class CapturedLogger : ILogger<MaiSpeechSynthesizer>
    {
        public List<string> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? error, Func<TState, Exception?, string> formatter) =>
            Entries.Add(formatter(state, error));
    }
    private sealed class UnreadableContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new Xunit.Sdk.XunitException("private-upstream-body must not be read");
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }
    private sealed class GeneratedStream(int length) : Stream
    {
        public int BytesRead { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = Math.Min(count, length - BytesRead);
            Array.Clear(buffer, offset, read);
            BytesRead += read;
            return read;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = Math.Min(buffer.Length, length - BytesRead);
            buffer.Span[..read].Clear();
            BytesRead += read;
            return ValueTask.FromResult(read);
        }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
