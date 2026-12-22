using System.Globalization;
using System.Text;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using SkiaSharp;

namespace MaiImageGenerator.Imaging;

internal sealed partial class SkiaImageComposer
{
    internal async Task<LetteredBoard> LetterBoardAsync(byte[] art, BoardTemplateDefinition layout,
        IReadOnlyDictionary<int, LetteringPanelArtwork> panels, BoardLetteringLayer layer, CancellationToken token)
    {
        var (width, height) = BoardSize(layout);
        using var image = Decode(art, token);
        if (image.Width != width || image.Height != height)
            throw new InvalidDataException("The board image does not match the saved composition geometry.");

        using var surface = CreateSurface(width, height);
        using var regular = LoadTypeface("DejaVuSans.ttf");
        using var bold = LoadTypeface("DejaVuSans-Bold.ttf");
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var fill = new SKPaint { IsAntialias = true };
        using var outline = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke };
        var canvas = surface.Canvas;
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));

        var warnings = new List<string>();
        foreach (var block in layer.Blocks.OrderBy(block => block.Order))
        {
            token.ThrowIfCancellationRequested();
            var panel = panels[block.PanelNumber];
            void Warn(string code) => warnings.Add(FormattableString.Invariant($"{block.Order}:{code}"));

            if (!panel.HasImage)
            {
                Warn("missing-art");
                continue;
            }
            if (panel.SafeArea is { } area && !FitsSafeArea(block.Box, area))
                Warn("outside-safe-area");
            if (block.Font == LetteringFont.Serif)
                Warn("font-fallback");

            var bounds = PanelBounds(panel.Slot);
            var box = MapBox(bounds, block.Box);
            var fontSize = block.FontSize * Math.Min(bounds.Width, bounds.Height) / BoardLetteringLayer.PanelUnits;
            var speech = block.Kind == LetteringKind.Speech;
            var depth = canvas.Save();
            canvas.ClipRect(bounds);
            fill.Color = speech ? SKColors.White : new SKColor(255, 247, 215);
            outline.StrokeWidth = Math.Clamp(fontSize / 12, 1, 4);
            var radius = speech ? Math.Min(Math.Min(box.Width / 4, box.Height / 4), fontSize / 2) : 0;
            if (block.Anchor is { } anchor)
                DrawTail(canvas, box, MapPoint(bounds, anchor.X, anchor.Y), fill, outline);
            canvas.DrawRoundRect(box, radius, radius, fill);
            canvas.DrawRoundRect(box, radius, radius, outline);

            var textBounds = box;
            textBounds.Inflate(-Math.Max(2, fontSize * 0.35f), -Math.Max(2, fontSize * 0.25f));
            using var font = new SKFont(regular, fontSize);
            using var speakerFont = new SKFont(bold, fontSize * 0.8f);
            var replacedGlyph = false;
            var overflow = textBounds.Width <= 0 || textBounds.Height <= 0;
            if (!overflow)
            {
                canvas.ClipRect(textBounds);
                var top = textBounds.Top;
                if (block.Anchor is { } speaker)
                    PaintLines(panel.Speakers[speaker.SpeakerId], speakerFont);
                if (!overflow)
                    PaintLines(block.Text, font);

                void PaintLines(string text, SKFont face)
                {
                    var printable = Printable(text, face, ref replacedGlyph);
                    var metrics = face.Metrics;
                    foreach (var line in Wrap(printable, face, textBounds.Width))
                    {
                        var width = TextWidth(face, line, out var inkBounds);
                        var left = (speech ? (textBounds.Width - width) / 2 : 0) - Math.Min(0, inkBounds.Left);
                        var baseline = top - Math.Min(metrics.Ascent, inkBounds.Top);
                        if (width > textBounds.Width ||
                            baseline + Math.Max(metrics.Descent, inkBounds.Bottom) > textBounds.Bottom)
                        {
                            overflow = true;
                            break;
                        }
                        canvas.DrawText(line, textBounds.Left + left, baseline, SKTextAlign.Left, face, ink);
                        top = Math.Max(top + face.Spacing, baseline + inkBounds.Bottom);
                    }
                }
            }
            if (overflow)
                Warn("text-overflow");
            if (replacedGlyph)
                Warn("unsupported-glyph");
            canvas.RestoreToCount(depth);
        }

        return new(await EncodePngAsync(surface, token), warnings);
    }

    private static bool FitsSafeArea(LetteringBox box, ComicStoryboardTextArea area) =>
        box.X >= area.X * 10 && box.Y >= area.Y * 10 &&
        box.X + box.Width <= (area.X + area.Width) * 10 &&
        box.Y + box.Height <= (area.Y + area.Height) * 10;

    private static SKPoint MapPoint(SKRect panel, int x, int y) => new(
        panel.Left + panel.Width * x / BoardLetteringLayer.PanelUnits,
        panel.Top + panel.Height * y / BoardLetteringLayer.PanelUnits);

    private static SKRect MapBox(SKRect panel, LetteringBox box)
    {
        var start = MapPoint(panel, box.X, box.Y);
        var end = MapPoint(panel, box.X + box.Width, box.Y + box.Height);
        return new(start.X, start.Y, end.X, end.Y);
    }

    private static void DrawTail(SKCanvas canvas, SKRect box, SKPoint anchor, SKPaint fill, SKPaint outline)
    {
        if (box.Contains(anchor.X, anchor.Y))
            return;

        var center = new SKPoint(box.MidX, box.MidY);
        var x = (anchor.X - center.X) / box.Width;
        var y = (anchor.Y - center.Y) / box.Height;
        // Extend the tail from inside the nearest side; the balloon covers the base.
        var offset = Math.Abs(x) > Math.Abs(y)
            ? new SKPoint(0, Math.Min(box.Height / 5, 16))
            : new SKPoint(Math.Min(box.Width / 5, 16), 0);
        using var builder = new SKPathBuilder();
        builder.MoveTo(center - offset);
        builder.LineTo(anchor);
        builder.LineTo(center + offset);
        builder.Close();
        using var path = builder.Detach();
        canvas.DrawPath(path, fill);
        canvas.DrawPath(path, outline);
    }

    private static string Printable(string text, SKFont font, ref bool replaced)
    {
        var result = new StringBuilder(text.Length);
        var elements = StringInfo.GetTextElementEnumerator(text.Normalize(NormalizationForm.FormC));
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (string.IsNullOrWhiteSpace(element) || font.ContainsGlyphs(element))
                result.Append(element);
            else
            {
                result.Append('\uFFFD');
                replaced = true;
            }
        }
        return result.ToString();
    }

    private static IEnumerable<string> Wrap(string text, SKFont font, float width)
    {
        foreach (var paragraph in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = string.Empty;
            foreach (var word in paragraph.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (TextWidth(font, candidate, out _) <= width)
                {
                    line = candidate;
                    continue;
                }
                if (line.Length > 0)
                    yield return line;
                line = string.Empty;
                var starts = StringInfo.ParseCombiningCharacters(word);
                for (var index = 0; index < starts.Length; index++)
                {
                    var end = index + 1 < starts.Length ? starts[index + 1] : word.Length;
                    var element = word[starts[index]..end];
                    if (line.Length > 0 && TextWidth(font, line + element, out _) > width)
                    {
                        yield return line;
                        line = string.Empty;
                    }
                    line += element;
                }
            }
            yield return line;
        }
    }

    private static float TextWidth(SKFont font, string text, out SKRect ink) =>
        Math.Max(font.MeasureText(text, out ink), ink.Right) - Math.Min(0, ink.Left);
}

internal sealed record LetteringPanelArtwork(BoardTemplateSlot Slot, bool HasImage,
    IReadOnlyDictionary<string, string> Speakers, ComicStoryboardTextArea? SafeArea);

internal sealed record LetteredBoard(byte[] Png, IReadOnlyList<string> Warnings);
