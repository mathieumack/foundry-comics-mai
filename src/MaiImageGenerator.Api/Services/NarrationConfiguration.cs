using MaiImageGenerator.Api.Configuration;

namespace MaiImageGenerator.Api.Services;

internal static class NarrationConfiguration
{
    public static bool IsValid(SpeechOptions options)
    {
        var settings = options.Narration;
        return settings.MaxCharacters is >= 1 and <= 4000 &&
            settings.MaxChapterCharacters >= settings.MaxCharacters && settings.MaxChapterCharacters <= 30000 &&
            settings.RequestsPerMinutePerUser is >= 1 and <= 60 &&
            settings.Model is "MAI-Voice-2.1-Flash" or "MAI-Voice-2.1" &&
            settings.OutputFormat == "audio-24khz-96kbitrate-mono-mp3" &&
            settings.Voices is { Count: > 0 and <= 2 } &&
            NarrationLocale.Find(settings.DefaultLocale) is not null && settings.Voices.ContainsKey(settings.DefaultLocale) &&
            settings.Voices.All(pair => pair.Value is not null &&
                (pair.Key, pair.Value.Name) is ("fr-FR", "fr-FR-Harper") or ("en-US", "en-US-Harper") &&
                pair.Value.Style is null or "narrator" or "neutral" or "audiobook" or "educational" or "agent" or "customer_call_center") &&
            (!settings.Enabled || Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var uri) &&
                uri.Scheme == "https" && uri.IsDefaultPort &&
                uri.Host.EndsWith(".cognitiveservices.azure.com", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment) &&
                uri.AbsolutePath == "/");
    }

    public static (NarrationLocale Locale, NarrationVoice Voice) Resolve(NarrationOptions settings, string? code)
    {
        code ??= settings.DefaultLocale;
        if (NarrationLocale.Find(code) is not { } locale || !settings.Voices.TryGetValue(code, out var voice))
            throw new SpeechException(400, "narration_locale_unsupported");
        return (locale, voice);
    }
}
