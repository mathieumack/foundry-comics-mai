using System.Diagnostics.Metrics;

namespace MaiImageGenerator.Api.Services;

public static class SpeechTelemetry
{
    public const string MeterName = "MaiStudio.Speech";
    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Outcomes = Meter.CreateCounter<long>("speech.dictation.outcomes");
    private static readonly Histogram<double> Audio = Meter.CreateHistogram<double>("speech.dictation.audio.seconds", "s");
    private static readonly Histogram<double> Latency = Meter.CreateHistogram<double>("speech.dictation.latency", "s");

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
}
