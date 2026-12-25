namespace MaiImageGenerator.Api.Configuration;

public sealed class SpeechOptions
{
    public const string SectionName = "Speech";
    public string Endpoint { get; init; } = string.Empty;
    public DictationOptions Dictation { get; init; } = new();
    public NarrationOptions Narration { get; init; } = new();
}

public sealed class NarrationOptions
{
    public bool Enabled { get; init; }
    public string Model { get; init; } = "MAI-Voice-2.1-Flash";
    public string OutputFormat { get; init; } = "audio-24khz-96kbitrate-mono-mp3";
    public int MaxCharacters { get; init; } = 4000;
    public int MaxChapterCharacters { get; init; } = 30000;
    public int RequestsPerMinutePerUser { get; init; } = 20;
    public string DefaultLocale { get; init; } = "fr-FR";
    public Dictionary<string, NarrationVoice> Voices { get; init; } = new()
    {
        ["fr-FR"] = new("fr-FR-Harper", "narrator"),
        ["en-US"] = new("en-US-Harper", "narrator")
    };
}

public sealed record NarrationVoice(string Name, string? Style);

public sealed class DictationOptions
{
    public bool Enabled { get; init; }
    public string Model { get; init; } = "MAI-Transcribe-2.5";
    public string ApiVersion { get; init; } = "2025-10-15";
    public int MaxAudioSeconds { get; init; } = 300;
    public int MaxPhrases { get; init; } = 500;
    public int RequestsPerMinutePerUser { get; init; } = 6;
}
