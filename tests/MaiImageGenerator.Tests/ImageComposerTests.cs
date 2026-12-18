using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.Extensions.Options;
using SkiaSharp;
using ApiComposer = MaiImageGenerator.Api.Services.ImageComposer;
using WorkerComposer = MaiImageGenerator.Jobs.BoardGeneration.Services.ImageComposer;

namespace MaiImageGenerator.Tests;

public sealed class ImageComposerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReferenceSheetCentersMixedAspectPngAndJpegWithoutDistortion(bool useApi)
    {
        var options = Options.Create(new FoundryOptions { ImageSize = 200 });
        using var wide = new MemoryStream(Encode(80, 20, SKColors.Red));
        using var tall = new MemoryStream(Encode(20, 80, SKColors.Blue, SKEncodedImageFormat.Jpeg));
        using var translucent = new MemoryStream(Encode(12, 12, new SKColor(0, 0, 0, 128)));
        Stream[] references = [wide, tall, translucent];
        var bytes = useApi
            ? await new ApiComposer(options).BuildReferenceSheetAsync(references, default)
            : await new WorkerComposer(options).BuildReferenceSheetAsync(references, default);

        using var sheet = ReadPng(bytes, 200, 200);
        Assert.Equal(SKColors.Red, sheet.GetPixel(6, 50));
        Assert.Equal(SKColors.Red, sheet.GetPixel(94, 50));
        Assert.Equal(SKColors.White, sheet.GetPixel(50, 34));
        Assert.Equal(SKColors.White, sheet.GetPixel(50, 65));
        foreach (var y in new[] { 6, 94 })
        {
            var jpegPixel = sheet.GetPixel(150, y);
            Assert.InRange(jpegPixel.Blue, 245, 255);
            Assert.InRange(jpegPixel.Red, 0, 10);
        }
        Assert.Equal(SKColors.White, sheet.GetPixel(134, 50));
        Assert.Equal(SKColors.White, sheet.GetPixel(165, 50));
        Assert.InRange(sheet.GetPixel(6, 106).Red, 125, 130);
        Assert.Equal(SKColors.White, sheet.GetPixel(150, 150));
        Assert.All(references, stream => Assert.True(stream.CanRead));
    }

    [Fact]
    public async Task BoardCenterCropsWideSlotAndPreservesMarginsGuttersOrderAndPlaceholderText()
    {
        var worker = new WorkerComposer(Options.Create(new FoundryOptions { ImageSize = 512 }));
        using var portrait = new SKBitmap(80, 100);
        portrait.Erase(SKColors.Green);
        using var canvas = new SKCanvas(portrait);
        using var paint = new SKPaint { Color = SKColors.Red };
        canvas.DrawRect(0, 0, 80, 30, paint);
        paint.Color = SKColors.Blue;
        canvas.DrawRect(0, 70, 80, 30, paint);
        using var croppedPanel = portrait.Encode(SKEncodedImageFormat.Png, 100);

        var bytes = await worker.BuildBoardAsync("Titre accentu\u00e9",
            [croppedPanel.ToArray(), null, Encode(20, 20, SKColors.Orange),
                Encode(20, 20, SKColors.Purple), Encode(20, 20, SKColors.Yellow)],
            BoardTemplate.Dynamic2, default);

        using var board = ReadPng(bytes, 1096, 1736);
        Assert.Equal(SKColors.Green, board.GetPixel(40, 168));
        Assert.Equal(SKColors.Green, board.GetPixel(1024, 588));
        Assert.Equal(SKColors.White, board.GetPixel(23, 400));
        Assert.Equal(SKColors.White, board.GetPixel(540, 648));
        Assert.Equal(SKColors.White, board.GetPixel(547, 850));
        Assert.Equal(SKColors.LightGray, board.GetPixel(260, 900));
        Assert.Equal(SKColors.Orange, board.GetPixel(750, 900));
        Assert.Equal(SKColors.Purple, board.GetPixel(250, 1400));
        Assert.Equal(SKColors.Yellow, board.GetPixel(750, 1400));
        Assert.True(HasDarkInk(board, 24, 24, 420, 104));
        Assert.True(HasDarkInk(board, 48, 688, 510, 745));
    }

    [Fact]
    public async Task InvalidRasterFailsCompositionRatherThanProducingAPartialImage()
    {
        var worker = new WorkerComposer(Options.Create(new FoundryOptions { ImageSize = 200 }));
        using var badReference = new MemoryStream("not an image"u8.ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() => worker.BuildReferenceSheetAsync([badReference], default));

        // Keep the PNG header but cut off the image data so a dimensions-only check would pass.
        var truncated = Encode(100, 50, SKColors.Red)[..45];
        await Assert.ThrowsAsync<InvalidDataException>(
            () => worker.BuildBoardAsync("Title", [truncated], BoardTemplate.Standard, default));
    }

    [Fact]
    public async Task CanceledBoardCompositionDoesNotDecodePanelData()
    {
        var api = new ApiComposer(Options.Create(new FoundryOptions { ImageSize = 200 }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => api.BuildBoardAsync("Title", [[]], BoardTemplate.Standard, new CancellationToken(true)));
    }

    private static SKBitmap ReadPng(byte[] bytes, int width, int height)
    {
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, bytes[..8]);
        var image = SKBitmap.Decode(bytes);
        Assert.NotNull(image);
        Assert.Equal((width, height), (image.Width, image.Height));
        return image;
    }

    private static bool HasDarkInk(SKBitmap bitmap, int left, int top, int right, int bottom)
    {
        for (var y = top; y < bottom; y++)
        for (var x = left; x < right; x++)
            if (bitmap.GetPixel(x, y).Red < 100)
                return true;
        return false;
    }

    private static byte[] Encode(int width, int height, SKColor color, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        using var data = bitmap.Encode(format, 100);
        return data.ToArray();
    }
}
