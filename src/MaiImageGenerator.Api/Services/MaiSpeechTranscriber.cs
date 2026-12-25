using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Core;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Shared.Telemetry;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Services;

public interface ISpeechTranscriber
{
    Task<SpeechTranscript> TranscribeAsync(Stream wav, string? forcedLocale, IReadOnlyList<string> phrases,
        CancellationToken cancellationToken);
}

public sealed record SpeechTranscript(string Text, string? Language, long DurationMilliseconds);

public sealed class SpeechException(int status, string code, TimeSpan? retryAfter = null) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed class MaiSpeechTranscriber(IHttpClientFactory clients, TokenCredential credential,
    IOptions<SpeechOptions> options, ILogger<MaiSpeechTranscriber> logger) : ISpeechTranscriber
{
    public const string HttpClientName = "SpeechTranscription";
    private static readonly string[] Scopes = ["https://cognitiveservices.azure.com/.default"];

    public async Task<SpeechTranscript> TranscribeAsync(Stream wav, string? forcedLocale,
        IReadOnlyList<string> phrases, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            return await OperationTelemetry.TrackAsync(logger, "Speech.Transcribe", "Dictation", "AzureSpeech", async () =>
            {
                try { return await SendAsync(wav, forcedLocale, phrases, cancellationToken); }
                catch (SpeechException error) when (error.Code == "language_not_identified" && forcedLocale is null)
                {
                    return await SendAsync(wav, "fr", phrases, cancellationToken);
                }
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SpeechException(503, "dictation_unavailable");
        }
        catch (HttpRequestException) { throw new SpeechException(503, "dictation_unavailable"); }
        catch (Azure.Identity.AuthenticationFailedException) { throw new SpeechException(502, "speech_auth_failed"); }
        catch (JsonException) { throw new SpeechException(503, "dictation_unavailable"); }
        finally { SpeechTelemetry.SpeechSeconds(Stopwatch.GetElapsedTime(started)); }
    }

    private async Task<SpeechTranscript> SendAsync(Stream wav, string? locale, IReadOnlyList<string> phrases,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var token = await credential.GetTokenAsync(new TokenRequestContext(Scopes), cancellationToken);
        var definition = new JsonObject
        {
            ["enhancedMode"] = new JsonObject
            {
                ["enabled"] = true,
                ["model"] = settings.Dictation.Model,
                ["modelOptions"] = new JsonObject { ["transcribeStyle"] = "clean", ["timestamps"] = "none" }
            }
        };
        if (locale is not null) definition["locales"] = new JsonArray(locale);
        if (phrases.Count > 0)
            definition["phraseList"] = new JsonObject
            {
                ["phrases"] = new JsonArray(phrases.Select(phrase => (JsonNode?)JsonValue.Create(phrase)).ToArray())
            };

        // Each attempt uses a new multipart stream while leaving the validated source open for the single language retry.
        wav.Position = 0;
        using var buffer = new MemoryStream();
        await wav.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;
        using var form = new MultipartFormDataContent();
        var audio = new StreamContent(buffer);
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "audio", "dictation.wav");
        form.Add(new StringContent(definition.ToJsonString(), Encoding.UTF8, "application/json"), "definition");
        var uri = new Uri(new Uri(settings.Endpoint),
            $"speechtotext/transcriptions:transcribe?api-version={Uri.EscapeDataString(settings.Dictation.ApiVersion)}");
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        using var response = await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Speech transcription returned HTTP {Status}.", (int)response.StatusCode);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new SpeechException(502, "speech_auth_failed");
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter;
                throw new SpeechException(429, "rate_limited",
                    retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow));
            }
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                var code = error.RootElement.ValueKind == JsonValueKind.Object &&
                    error.RootElement.TryGetProperty("error", out var body) && body.ValueKind == JsonValueKind.Object &&
                    body.TryGetProperty("code", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                throw code switch
                {
                    "InvalidAudioFormat" or "EmptyAudioFile" => new SpeechException(400, "invalid_audio"),
                    "AudioLengthLimitExceeded" => new SpeechException(413, "audio_too_long"),
                    "NoLanguageIdentified" or "MultipleLanguagesIdentified" => new SpeechException(422, "language_not_identified"),
                    _ => new SpeechException(503, "dictation_unavailable")
                };
            }
            throw new SpeechException(503, "dictation_unavailable");
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("combinedPhrases", out var combined) || combined.ValueKind != JsonValueKind.Array ||
            combined.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.Object))
            throw new SpeechException(503, "dictation_unavailable");
        var text = string.Join(" ", combined.EnumerateArray().Select(item =>
            item.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null)
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        if (string.IsNullOrWhiteSpace(text)) throw new SpeechException(422, "no_speech");
        string? language = null;
        if (root.TryGetProperty("phrases", out var segments) && segments.ValueKind == JsonValueKind.Array)
        {
            if (segments.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.Object))
                throw new SpeechException(503, "dictation_unavailable");
            language = segments.EnumerateArray().Select(item =>
                item.TryGetProperty("locale", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        }
        return new(text, language, root.TryGetProperty("durationMilliseconds", out var duration) &&
            duration.ValueKind == JsonValueKind.Number && duration.TryGetInt64(out var ms) ? ms : 0);
    }
}
