using System.Diagnostics.Metrics;

namespace MaiImageGenerator.Api.Services;

public static class SpeechTelemetry
{
    public const string MeterName = "MaiStudio.Speech";
    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Outcomes = Meter.CreateCounter<long>("speech.dictation.outcomes");
    private static readonly Histogram<double> Audio = Meter.CreateHistogram<double>("speech.dictation.audio.seconds", "s");
    private static readonly Histogram<double> Latency = Meter.CreateHistogram<double>("speech.dictation.latency", "s");
    private static readonly Counter<long> NarrationOutcomes = Meter.CreateCounter<long>("speech.narration.outcomes");
    private static readonly Counter<long> Characters = Meter.CreateCounter<long>("speech.narration.characters", "{character}");
    private static readonly Histogram<double> NarrationLatency = Meter.CreateHistogram<double>("speech.narration.latency", "s");

    public static void Outcome(string code) => Outcomes.Add(1, new KeyValuePair<string, object?>("outcome", code switch
    {
        "ok" => "ok",
        "no_speech" or "audio_too_short" => "no_speech",
        "invalid_audio" or "audio_too_long" => "invalid_audio",
        "language_not_identified" => "language_not_identified",
        "rate_limited" => "rate_limited",
        "speech_auth_failed" => "auth_failed",
        _ => "unavailable"
    }));
    public static void AudioSeconds(long milliseconds) => Audio.Record(milliseconds / 1000.0);
    public static void SpeechSeconds(TimeSpan elapsed) => Latency.Record(elapsed.TotalSeconds);
    public static void NarrationCharacters(int count) => Characters.Add(count);
    public static void NarrationSeconds(TimeSpan elapsed) => NarrationLatency.Record(elapsed.TotalSeconds);
    public static void NarrationOutcome(string code) => NarrationOutcomes.Add(1,
        new KeyValuePair<string, object?>("outcome", code switch
        {
            "ok" => "ok",
            "canceled" => "canceled",
            "narration_stale" => "stale",
            "narration_too_long" => "too_long",
            "narration_empty" => "empty",
            "narration_invalid_request" or "narration_locale_unsupported" => "invalid_request",
            "rate_limited" => "rate_limited",
            "speech_auth_failed" => "auth_failed",
            _ => "unavailable"
        }));
}
