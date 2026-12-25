using System.Text.RegularExpressions;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Services;

internal static class BookNarrationPlanBuilder
{
    public static NarrationPlan Build(BookChapter chapter, int chapterCount, NarrationLocale locale,
        NarrationVoice voice, string model, int maxClipCharacters, int maxChapterCharacters)
    {
        if (maxClipCharacters is < 1 or > 4000 || maxChapterCharacters is < 1 or > 30000)
            throw new ArgumentOutOfRangeException(nameof(maxClipCharacters));
        var paragraphs = NormalizeParagraphs(chapter.Prose);
        if (paragraphs.Length == 0) throw new SpeechException(422, "narration_empty");
        var heading = locale.ChapterHeading(chapter.Number, chapterCount, NormalizeMarkdown(chapter.Title));
        if (heading.Length + 1 + string.Join(' ', paragraphs).Length > maxChapterCharacters)
            throw new SpeechException(422, "narration_too_long");
        if (heading.Length > maxClipCharacters) throw new SpeechException(422, "narration_too_long");

        var units = new List<NarrationUnit>();
        var current = new List<NarrationSegment> { new(NarrationSegmentKind.Heading, heading) };
        var length = heading.Length;
        foreach (var paragraph in paragraphs)
        {
            // Prefer a whole paragraph; split only paragraphs that cannot fit an empty clip.
            foreach (var part in Split(paragraph, maxClipCharacters))
            {
                if (length + (current.Count == 0 ? 0 : 1) + part.Length > maxClipCharacters) Flush();
                current.Add(new(NarrationSegmentKind.Paragraph, part));
                length += (current.Count == 1 ? 0 : 1) + part.Length;
            }
        }
        Flush();
        return new(locale.Code, NarrationHash.Of("book/1", chapter.Id, chapter.Number, chapterCount,
            chapter.Title, chapter.Prose, locale.Code, voice.Name, voice.Style, model,
            units.Select(unit => unit.Hash).ToArray()), units);

        void Flush()
        {
            if (current.Count == 0) return;
            var number = units.Count + 1;
            var segments = current.ToArray();
            units.Add(new(number, NarrationHash.Unit(locale, voice, model, chapter.Id, number, segments), segments));
            current = [];
            length = 0;
        }
    }

    internal static string[] NormalizeParagraphs(string? prose)
    {
        var text = NormalizeMarkdown(prose);
        return Regex.Split(text, @"\n\s*\n").Select(NarrationText.Normalize).Where(value => value.Length > 0).ToArray();
    }

    private static string NormalizeMarkdown(string? text)
    {
        var value = NarrationText.RemoveControls(text?.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\t', ' '), newlines: true);
        value = value.Replace("*", "").Replace("_", "").Replace("`", "");
        return Regex.Replace(value, @"(?m)^[ ]*#+[ ]*", "");
    }

    private static IEnumerable<string> Split(string paragraph, int cap)
    {
        var remaining = paragraph;
        while (remaining.Length > cap)
        {
            // Take the last sentence boundary within the cap, otherwise the last whitespace.
            var boundary = Regex.Matches(remaining[..Math.Min(remaining.Length, cap + 1)], @"[.!?…]\s")
                .Select(match => match.Index + 1).LastOrDefault();
            if (boundary == 0) boundary = remaining.LastIndexOf(' ', cap);
            if (boundary <= 0) throw new SpeechException(422, "narration_too_long");
            yield return remaining[..boundary];
            remaining = remaining[(boundary + 1)..];
        }
        if (remaining.Length > 0) yield return remaining;
    }
}
