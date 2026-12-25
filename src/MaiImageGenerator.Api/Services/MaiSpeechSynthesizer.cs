using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;
using Azure.Core;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Shared.Telemetry;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Services;

public interface ISpeechSynthesizer
{
    Task<SynthesizedAudio> SynthesizeAsync(string ssml, CancellationToken cancellationToken);
}

public sealed record SynthesizedAudio(byte[] Content, string ContentType);

public sealed class MaiSpeechSynthesizer(IHttpClientFactory clients, TokenCredential credential,
    IOptions<SpeechOptions> options, ILogger<MaiSpeechSynthesizer> logger) : ISpeechSynthesizer
{
    public const string HttpClientName = "SpeechSynthesis";
    public const int MaximumResponseBytes = 8 * 1024 * 1024;
    private static readonly string[] Scopes = ["https://cognitiveservices.azure.com/.default"];

    public async Task<SynthesizedAudio> SynthesizeAsync(string ssml, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            return await OperationTelemetry.TrackAsync(logger, "Speech.Synthesize", "Narration", "AzureSpeech", async () =>
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!options.Value.Narration.Enabled) throw new SpeechException(503, "narration_unavailable");
                    // Defense in depth: only our bounded XML builder calls this adapter.
                    if (ssml.Length > 128 * 1024) throw new SpeechException(422, "narration_too_long");
                    var characters = XElement.Parse(ssml).Value.Length;
                    if (characters > options.Value.Narration.MaxCharacters) throw new SpeechException(422, "narration_too_long");
                    var result = await SendAsync(ssml, deadline.Token);
                    SpeechTelemetry.NarrationCharacters(characters);
                    SpeechTelemetry.NarrationOutcome("ok");
                    return result;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                { throw new SpeechException(503, "narration_unavailable"); }
                catch (HttpRequestException) { throw new SpeechException(503, "narration_unavailable"); }
                catch (IOException) { throw new SpeechException(503, "narration_unavailable"); }
                catch (Azure.Identity.AuthenticationFailedException) { throw new SpeechException(502, "speech_auth_failed"); }
                catch (System.Xml.XmlException) { throw new SpeechException(503, "narration_unavailable"); }
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SpeechTelemetry.NarrationOutcome("canceled");
            throw;
        }
        finally { SpeechTelemetry.NarrationSeconds(Stopwatch.GetElapsedTime(started)); }
    }

    private async Task<SynthesizedAudio> SendAsync(string ssml, CancellationToken token)
    {
        var settings = options.Value;
        var access = await credential.GetTokenAsync(new TokenRequestContext(Scopes), token);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(settings.Endpoint), "tts/cognitiveservices/v1"))
        {
            Content = new StringContent(ssml, Encoding.UTF8, "application/ssml+xml")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access.Token);
        request.Headers.Add("X-Microsoft-OutputFormat", settings.Narration.OutputFormat);
        // No application retries: uncertain provider acceptance must not silently double synthesis.
        using var response = await clients.CreateClient(HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            logger.LogWarning("Speech synthesis returned HTTP {Status}.", (int)response.StatusCode);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new SpeechException(502, "speech_auth_failed");
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter;
                throw new SpeechException(429, "rate_limited",
                    BoundRetryAfter(retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow)));
            }
            // Do not read, log or expose any upstream error body (including upstream 400).
            throw new SpeechException(503, "narration_unavailable");
        }
        if (response.Content.Headers.ContentType?.MediaType != "audio/mpeg" ||
            response.Content.Headers.ContentLength is > MaximumResponseBytes or 0)
            throw new SpeechException(503, "narration_unavailable");
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, token)) > 0)
        {
            if (buffer.Length + read > MaximumResponseBytes) throw new SpeechException(503, "narration_unavailable");
            buffer.Write(chunk, 0, read);
        }
        var bytes = buffer.ToArray();
        if (bytes.Length < 3 ||
            !(bytes.AsSpan(0, 3).SequenceEqual("ID3"u8) || bytes[0] == 0xff && (bytes[1] & 0xe0) == 0xe0))
            throw new SpeechException(503, "narration_unavailable");
        return new(bytes, "audio/mpeg");
    }

    internal static TimeSpan BoundRetryAfter(TimeSpan? delay) =>
        TimeSpan.FromSeconds(Math.Clamp(delay?.TotalSeconds ?? 60, 1, 300));
}
