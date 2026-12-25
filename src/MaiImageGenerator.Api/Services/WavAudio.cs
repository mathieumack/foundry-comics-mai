using System.Buffers.Binary;

namespace MaiImageGenerator.Api.Services;

public sealed record WavInfo(long DurationMilliseconds);
public sealed record SpeechProblem(int Status, string Code);

public static class WavAudio
{
    public const int MaximumBytes = 12 * 1024 * 1024;
    public const int SampleRate = 16000;
    public const double SilenceRms = 0.002;

    public static bool TryRead(Stream stream, int maxSeconds, out WavInfo info, out SpeechProblem problem)
    {
        info = new(0);
        problem = new(400, "invalid_audio");
        if (!stream.CanSeek || stream.Length < 44) return false;
        if (stream.Length > MaximumBytes) { problem = new(413, "audio_too_long"); return false; }
        stream.Position = 0;
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WAVE"u8) ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) != stream.Length - 8) return false;

        var formatFound = false;
        long dataOffset = 0, dataLength = 0;
        Span<byte> chunk = stackalloc byte[8];
        Span<byte> format = stackalloc byte[16];
        while (stream.Position < stream.Length)
        {
            if (stream.Length - stream.Position < 8) return false;
            stream.ReadExactly(chunk);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            var end = stream.Position + length + (length % 2);
            if (end > stream.Length) return false;
            if (chunk[..4].SequenceEqual("fmt "u8))
            {
                if (formatFound || length < 16) return false;
                stream.ReadExactly(format);
                if (BinaryPrimitives.ReadUInt16LittleEndian(format) != 1 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(format[2..]) != 1 ||
                    BinaryPrimitives.ReadUInt32LittleEndian(format[4..]) != SampleRate ||
                    BinaryPrimitives.ReadUInt32LittleEndian(format[8..]) != SampleRate * 2 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(format[12..]) != 2 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(format[14..]) != 16) return false;
                formatFound = true;
            }
            else if (chunk[..4].SequenceEqual("data"u8))
            {
                if (!formatFound || dataOffset != 0 || length % 2 != 0) return false;
                dataOffset = stream.Position;
                dataLength = length;
            }
            stream.Position = end;
        }
        if (!formatFound || dataOffset == 0) return false;
        info = new(dataLength * 1000 / (SampleRate * 2));
        if (dataLength < SampleRate) { problem = new(422, "audio_too_short"); return false; }
        if (dataLength > (maxSeconds + 0.1) * SampleRate * 2)
        {
            problem = new(413, "audio_too_long");
            return false;
        }

        stream.Position = dataOffset;
        Span<byte> samples = stackalloc byte[4096];
        double squares = 0;
        for (long remaining = dataLength; remaining > 0;)
        {
            var count = (int)Math.Min(remaining, samples.Length);
            stream.ReadExactly(samples[..count]);
            for (var offset = 0; offset < count; offset += 2)
            {
                var sample = BinaryPrimitives.ReadInt16LittleEndian(samples[offset..]) / 32768.0;
                squares += sample * sample;
            }
            remaining -= count;
        }
        if (Math.Sqrt(squares / (dataLength / 2)) < SilenceRms)
        {
            problem = new(422, "no_speech");
            return false;
        }
        stream.Position = 0;
        return true;
    }
}
