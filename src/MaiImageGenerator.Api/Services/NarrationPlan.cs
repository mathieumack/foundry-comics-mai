using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using MaiImageGenerator.Api.Configuration;

namespace MaiImageGenerator.Api.Services;

public enum NarrationSegmentKind { Heading, Description, Caption, Dialogue, Paragraph }
public sealed record NarrationSegment(NarrationSegmentKind Kind, string Text);
public sealed record NarrationUnit(int Number, string Hash, IReadOnlyList<NarrationSegment> Segments)
{
    public string Text => string.Join(' ', Segments.Select(segment => segment.Text));
}
public sealed record NarrationPlan(string Locale, string Hash, IReadOnlyList<NarrationUnit> Units);

internal sealed record NarrationLocale(string Code)
{
    public static NarrationLocale? Find(string code) => code is "fr-FR" or "en-US" ? new(code) : null;
    public string Heading(int number, int count) =>
        Code == "fr-FR" ? $"Case {number} sur {count}." : $"Panel {number} of {count}.";
    public string ChapterHeading(int number, int count, string title) =>
        (Code == "fr-FR" ? $"Chapitre {number} sur {count}." : $"Chapter {number} of {count}.") +
        (NarrationText.Normalize(title) is { Length: > 0 } text ? " " + NarrationText.Sentence(text) : "");
    public string Caption(string text) => Code == "fr-FR" ? $"Légende : {text}" : $"Caption: {text}";
    public string Says(string? speaker, string text) => Code == "fr-FR"
        ? (speaker is null ? "" : $"{speaker} dit : ") + $"« {text} »"
        : (speaker is null ? "" : $"{speaker} says: ") + $"\"{text}\"";
}

internal static class NarrationText
{
    // Keep valid surrogate pairs, discard lone surrogates and XML-forbidden characters.
    public static string RemoveControls(string? text, bool newlines = false)
    {
        var result = new StringBuilder();
        var value = text ?? "";
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsHighSurrogate(character) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
            {
                result.Append(character).Append(value[++index]);
            }
            else if (!char.IsSurrogate(character) && XmlConvert.IsXmlChar(character) &&
                (!char.IsControl(character) || newlines && character == '\n'))
                result.Append(character);
        }
        return result.ToString().Normalize(NormalizationForm.FormC);
    }

    public static string Normalize(string? text) =>
        Regex.Replace(RemoveControls(text?.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ")), @"\s+", " ").Trim();

    public static string Sentence(string text)
    {
        var end = text.TrimEnd('»', '"', '”', '\'', '’', ')', ']', ' ');
        return end.EndsWith('.') || end.EndsWith('!') || end.EndsWith('?') || end.EndsWith('…') ? text : text + ".";
    }
}

internal static class NarrationHash
{
    // Length-framed JSON avoids ambiguous concatenations; 192 bits of SHA-256, base64url.
    public static string Of(params object?[] values) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values)))[..24])
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Unit(NarrationLocale locale, NarrationVoice voice, string model, string identity,
        int number, IReadOnlyList<NarrationSegment> segments) =>
        Of("narration/1", locale.Code, voice.Name, voice.Style, model, identity, number,
            segments.Select(segment => new { segment.Kind, segment.Text }).ToArray());
}
