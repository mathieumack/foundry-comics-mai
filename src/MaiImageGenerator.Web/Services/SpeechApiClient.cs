using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MaiImageGenerator.Web.Models;
using Microsoft.JSInterop;

namespace MaiImageGenerator.Web.Services;

public sealed class SpeechApiException(string code, int? status = null, TimeSpan? retryAfter = null) : Exception(MessageFor(code))
{
    public string Code { get; } = code;
    public bool Retryable => status is 429 or >= 500 || status is null;
    public TimeSpan? RetryAfter { get; } = retryAfter;
    public static string MessageFor(string code) => code switch
    {
        "permission_denied" => "Le micro est bloqué. Autorisez-le dans les réglages du navigateur.",
        "no_microphone" or "no_speech" or "audio_too_short" => "Je n'ai rien entendu. Rapprochez-vous du micro et réessayez.",
        "rate_limited" => "Trop de dictées d'affilée. Réessayez dans un instant.",
        "audio_too_long" => "La dictée dépasse cinq minutes. Enregistrez un passage plus court.",
        "invalid_audio" => "L'enregistrement n'est pas valide. Réessayez la dictée.",
        "language_not_identified" => "La langue n'a pas été reconnue. Rapprochez-vous du micro et réessayez.",
        _ => "La dictée est momentanément indisponible. Vous pouvez continuer à écrire."
    };
}

public sealed class SpeechApiClient(HttpClient http)
{
    public async Task<SpeechCapabilities> GetCapabilitiesAsync(CancellationToken token)
    {
        using var response = await http.GetAsync("api/speech/capabilities", token);
        await EnsureSuccessAsync(response, token);
        return await response.Content.ReadFromJsonAsync<SpeechCapabilities>(token)
            ?? throw new SpeechApiException("dictation_unavailable");
    }

    public async Task<TranscriptionResponse> TranscribeAsync(IJSStreamReference wav, Guid? projectId,
        CancellationToken token)
    {
        await using var stream = await wav.OpenReadStreamAsync(12 * 1024 * 1024, token);
        using var form = new MultipartFormDataContent();
        var audio = new StreamContent(stream);
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "audio", "dictation.wav");
        if (projectId is { } id) form.Add(new StringContent(id.ToString("D")), "projectId");
        using var response = await http.PostAsync("api/speech/transcriptions", form, token);
        await EnsureSuccessAsync(response, token);
        var result = await response.Content.ReadFromJsonAsync<TranscriptionResponse>(token);
        return result is { Text.Length: > 0 } ? result : throw new SpeechApiException("no_speech", 422);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken token)
    {
        if (response.IsSuccessStatusCode) return;
        var code = response.StatusCode == System.Net.HttpStatusCode.TooManyRequests ? "rate_limited" : "dictation_unavailable";
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            if (json.RootElement.TryGetProperty("code", out var value) && value.ValueKind == JsonValueKind.String)
                code = value.GetString() ?? code;
        }
        catch (JsonException) { /* Ingress failures may not return JSON; keep the safe status-based message. */ }
        var retry = response.Headers.RetryAfter;
        throw new SpeechApiException(code, (int)response.StatusCode, retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow));
    }
}
