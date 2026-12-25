namespace MaiImageGenerator.Shared.Speech;

public sealed record SpeechCapabilities(DictationCapability Dictation, NarrationCapability? Narration = null);
public sealed record DictationCapability(bool Enabled, int MaxSeconds);
public sealed record TranscriptionResponse(string Text, string? Language, long DurationMilliseconds);
public sealed record NarrationCapability(bool Enabled, IReadOnlyList<string> Locales);
