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
    public async Task<NarrationPlanResponse> GetNarrationPlanAsync(NarrationSource source, string locale, CancellationToken token)
    {
        using var response = await http.GetAsync($"{source.Route}?locale={Uri.EscapeDataString(locale)}", token);
        await EnsureNarrationSuccessAsync(response, source.IsChapter, token);
        return await response.Content.ReadFromJsonAsync<NarrationPlanResponse>(token)
            ?? throw new NarrationApiException("narration_unavailable", source.IsChapter);
    }

    public async Task<byte[]> GetNarrationAudioAsync(NarrationSource source, NarrationAudioRequest request, CancellationToken token)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{source.Route}/audio") { Content = JsonContent.Create(request) };
        using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token);
        await EnsureNarrationSuccessAsync(response, source.IsChapter, token);
        const int maxBytes = 8 * 1024 * 1024;
        if (response.Content.Headers.ContentType?.MediaType != "audio/mpeg" ||
            response.Content.Headers.ContentLength > maxBytes)
            throw new NarrationApiException("narration_unavailable", source.IsChapter);
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var content = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (content.Length + read > maxBytes) throw new NarrationApiException("narration_unavailable", source.IsChapter);
            await content.WriteAsync(buffer.AsMemory(0, read), token);
        }
        return content.Length > 0 ? content.ToArray() : throw new NarrationApiException("narration_unavailable", source.IsChapter);
    }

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

    private static async Task EnsureNarrationSuccessAsync(HttpResponseMessage response, bool chapter, CancellationToken token)
    {
        if (response.IsSuccessStatusCode) return;
        var code = (int)response.StatusCode switch
        {
            401 => "unauthenticated",
            404 => "narration_not_found",
            409 => "narration_stale",
            429 => "rate_limited",
            _ => "narration_unavailable"
        };
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            if (json.RootElement.TryGetProperty("code", out var value) && value.ValueKind == JsonValueKind.String)
                code = value.GetString() ?? code;
        }
        catch (JsonException) { /* Keep the safe status-based message for non-JSON ingress failures. */ }
        var retry = response.Headers.RetryAfter;
        throw new NarrationApiException(code, chapter, (int)response.StatusCode,
            retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow));
    }
}

public sealed class NarrationApiException(string code, bool chapter = false, int? status = null, TimeSpan? retryAfter = null)
    : Exception(MessageFor(code, chapter))
{
    public string Code { get; } = code;
    public TimeSpan? RetryAfter { get; } = retryAfter;
    public bool Retryable => status is 429 or >= 500 || status is null;
    public static string MessageFor(string code, bool chapter = false) => code switch
    {
        "rate_limited" => "Trop de demandes. Réessayez dans un instant.",
        "narration_stale" => chapter ? "Ce chapitre a changé : rechargez-le pour l'écouter." :
            "Cette planche a changé : rechargez-la pour l'écouter.",
        "narration_empty" when chapter => "Ce chapitre n'a pas encore de texte à lire.",
        "narration_too_long" => chapter ? "Ce chapitre est trop long pour être lu d'un seul bloc." :
            "Cette case est trop longue pour être lue d'un seul bloc.",
        "playback_blocked" or "gesture_required" => "Le navigateur a bloqué la lecture. Appuyez de nouveau sur Écouter.",
        "playback_error" => "La lecture audio a échoué. Appuyez de nouveau sur Écouter.",
        "unauthenticated" => "Reconnectez-vous pour écouter. La transcription reste disponible.",
        "narration_not_found" => chapter ? "Ce chapitre n'est plus disponible. Rechargez le livre." :
            "Cette planche n'est plus disponible. Rechargez le projet.",
        _ => "La narration est momentanément indisponible. La transcription reste disponible."
    };
}
