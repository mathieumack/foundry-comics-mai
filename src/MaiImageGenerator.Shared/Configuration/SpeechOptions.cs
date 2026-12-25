namespace MaiImageGenerator.Api.Configuration;

public sealed class SpeechOptions
{
    public const string SectionName = "Speech";
    public string Endpoint { get; init; } = string.Empty;
    public DictationOptions Dictation { get; init; } = new();
}

public sealed class DictationOptions
{
    public bool Enabled { get; init; }
    public string Model { get; init; } = "MAI-Transcribe-2.5";
    public string ApiVersion { get; init; } = "2025-10-15";
    public int MaxAudioSeconds { get; init; } = 300;
    public int MaxPhrases { get; init; } = 500;
    public int RequestsPerMinutePerUser { get; init; } = 6;
}
