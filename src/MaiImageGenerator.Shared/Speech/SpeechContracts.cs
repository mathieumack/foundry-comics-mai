namespace MaiImageGenerator.Shared.Speech;

public sealed record SpeechCapabilities(DictationCapability Dictation);
public sealed record DictationCapability(bool Enabled, int MaxSeconds);
public sealed record TranscriptionResponse(string Text, string? Language, long DurationMilliseconds);
