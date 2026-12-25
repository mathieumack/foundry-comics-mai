using MaiImageGenerator.Shared.Data.Entities;
using SkiaSharp;

namespace MaiImageGenerator.Imaging;

internal sealed partial class SkiaImageComposer(int imageSize)
{
    private const int Gutter = 24;
    private const int Margin = 24;
    private const int TitleHeight = 104;
    private static readonly SKSamplingOptions Sampling = new(SKCubicResampler.Mitchell);

    internal static int ReferenceSheetColumns(int count) => (int)Math.Ceiling(Math.Sqrt(count));

    internal static (int Row, int Column) ReferenceSheetCell(int index, int columns) =>
        (index / columns, index % columns);

    public async Task<byte[]> BuildReferenceSheetAsync(
        IReadOnlyList<Stream> references,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(references.Count, 1, nameof(references));
        var columns = ReferenceSheetColumns(references.Count);
        var rows = (references.Count + columns - 1) / columns;
        var tileWidth = imageSize / columns;
        var tileHeight = imageSize / rows;
        using var sheet = CreateSurface(imageSize, imageSize);

        for (var index = 0; index < references.Count; index++)
        {
            using var buffer = new MemoryStream();
            await references[index].CopyToAsync(buffer, cancellationToken);
            using var image = Decode(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), cancellationToken);
            var scale = Math.Min((double)tileWidth / image.Width, (double)tileHeight / image.Height);
            var width = Math.Max(1, (int)Math.Round(image.Width * scale));
            var height = Math.Max(1, (int)Math.Round(image.Height * scale));
            var (row, column) = ReferenceSheetCell(index, columns);
            var x = column * tileWidth + (tileWidth - width) / 2;
            var y = row * tileHeight + (tileHeight - height) / 2;
            sheet.Canvas.DrawImage(image, SKRect.Create(x, y, width, height), Sampling);
        }

        return await EncodePngAsync(sheet, cancellationToken);
    }

    public Task<byte[]> BuildBoardAsync(
        string title,
        IReadOnlyList<byte[]?> panels,
        BoardTemplate template,
        CancellationToken cancellationToken) =>
        BuildBoardAsync(title, panels, BoardTemplateDefinitions.Resolve(template, panels.Count), cancellationToken);

    public async Task<byte[]> BuildBoardAsync(
        string title,
        IReadOnlyList<byte[]?> panels,
        BoardTemplateDefinition definition,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (width, height) = BoardSize(definition);
        using var board = CreateSurface(width, height);
        using var titleFace = LoadTypeface("DejaVuSans-Bold.ttf");
        using var titleFont = new SKFont(titleFace, 52);
        using var titlePaint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        DrawText(board.Canvas, title, Margin, Margin, titleFont, titlePaint);

        // Only the worker can pass missing panels.
        using var placeholderFace = panels.Contains(null) ? LoadTypeface("DejaVuSans.ttf") : null;
        using var placeholderFont = placeholderFace is null ? null : new SKFont(placeholderFace, 32);
        using var placeholderPaint = new SKPaint { Color = SKColors.DarkSlateGray, IsAntialias = true };
        using var fill = new SKPaint { Color = SKColors.LightGray };
        for (var index = 0; index < panels.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destination = PanelBounds(definition.Slots[index]);
            if (panels[index] is { } bytes)
            {
                using var image = Decode(bytes, cancellationToken);
                var scale = Math.Max((double)destination.Width / image.Width, (double)destination.Height / image.Height);
                var cropWidth = (float)(destination.Width / scale);
                var cropHeight = (float)(destination.Height / scale);
                var source = SKRect.Create(
                    (image.Width - cropWidth) / 2, (image.Height - cropHeight) / 2, cropWidth, cropHeight);
                board.Canvas.DrawImage(image, source, destination, Sampling);
            }
            else
            {
                board.Canvas.DrawRect(destination, fill);
                DrawText(board.Canvas, $"Panel {index + 1} was not generated", destination.Left + Margin, destination.Top + Margin,
                    placeholderFont!, placeholderPaint);
            }
        }

        return await EncodePngAsync(board, cancellationToken);
    }

    private (int Width, int Height) BoardSize(BoardTemplateDefinition definition) =>
        (definition.Columns * imageSize + (definition.Columns - 1) * Gutter + 2 * Margin,
            TitleHeight + definition.Rows * imageSize + (definition.Rows - 1) * Gutter + 2 * Margin);

    private SKRect PanelBounds(BoardTemplateSlot slot) => SKRect.Create(
        Margin + slot.Column * (imageSize + Gutter), TitleHeight + Margin + slot.Row * (imageSize + Gutter),
        slot.ColumnSpan * imageSize + (slot.ColumnSpan - 1) * Gutter,
        slot.RowSpan * imageSize + (slot.RowSpan - 1) * Gutter);

    internal static SKImage Decode(ReadOnlySpan<byte> bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data)
            ?? throw new InvalidDataException("The raster image could not be decoded.");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels(), bitmap.RowBytes, SKCodecOptions.Default);
        cancellationToken.ThrowIfCancellationRequested();
        if (result != SKCodecResult.Success)
            throw new InvalidDataException($"The raster image could not be decoded ({result}).");
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap)
            ?? throw new InvalidOperationException("The decoded raster could not be allocated.");
    }

    private static SKSurface CreateSurface(int width, int height)
    {
        var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque))
            ?? throw new InvalidOperationException("The image canvas could not be allocated.");
        surface.Canvas.Clear(SKColors.White);
        return surface;
    }

    private static SKTypeface LoadTypeface(string fileName) =>
        SKTypeface.FromFile(Path.Combine(AppContext.BaseDirectory, "Fonts", fileName))
        ?? throw new InvalidOperationException($"The board font '{fileName}' could not be loaded.");

    private static void DrawText(SKCanvas canvas, string text, float x, float top, SKFont font, SKPaint paint) =>
        canvas.DrawText(text, x, top - font.Metrics.Ascent, SKTextAlign.Left, font, paint);

    private static async Task<byte[]> EncodePngAsync(SKSurface surface, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("The composed image could not be encoded as PNG.");
        using var stream = png.AsStream();
        var bytes = new byte[checked((int)png.Size)];
        await stream.ReadExactlyAsync(bytes, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return bytes;
    }
}
