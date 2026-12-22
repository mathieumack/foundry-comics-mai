using System.Text;
using System.Text.Json;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace MaiImageGenerator.Tests;

public sealed partial class GenerationSnapshotTests
{
    [Fact]
    public async Task LetteredPng_UsesCurrentOwnersComposition_DeterministicallyAndWithoutWrites()
    {
        var (project, board, blocks, blobs, art) = await LetteredPngFixtureAsync();
        using var bitmap = SKBitmap.Decode(art);
        var documents = new BoardArtifactDocuments(board, project);
        var service = new BoardArtifactService(blobs, documents.FindBoardAsync, documents.FindProjectAsync);
        var controller = CreateBoardDownloadController(Owner);
        Task<IActionResult> Download(int revision) =>
            controller.DownloadBoard(Guid.Parse(board.Id), service, default, 3, revision);
        var pngUri = GenerationService.ToResponse(board, project).BoardUri!;
        Assert.EndsWith("/board?revision=3&letteringRevision=2", pngUri.OriginalString);

        var first = await ReadPngAsync(await Download(2));
        var warnings = controller.Response.Headers["X-Lettering-Warnings"].ToString();
        Assert.Equal("2:font-fallback,2:text-overflow", warnings);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl);
        Assert.Equal(first, await ReadPngAsync(await Download(2)));
        using var rendered = SKBitmap.Decode(first);
        Assert.Equal(bitmap.GetPixel(70, 180), rendered.GetPixel(70, 180));
        Assert.Equal(SKColors.Orange, rendered.GetPixel(940, 900));
        Assert.Equal(SKColors.Blue, rendered.GetPixel(1250, 900));
        Assert.Equal(SKColors.White, rendered.GetPixel(1060, 470)); // Gutter remains untouched.
        Assert.True(HasLetteringInk(rendered, 175, 270, 840, 420)); // Several wrapped lines of accented text.
        Assert.True(HasLetteringInk(rendered, 175, 455, 840, 550)); // Text continues below the first lines.
        var captionColor = new SKColor(255, 247, 215);
        Assert.Equal(captionColor, rendered.GetPixel(246, 317)); // Later caption covers the speech balloon.

        // NFC and decomposed accents render identically, but accents are not stripped.
        board.LetteringLayerJson = SerializeLayer(3, [blocks[0] with { Text = blocks[0].Text.Normalize(NormalizationForm.FormD) }, blocks[1]]);
        Assert.Equal(first, await ReadPngAsync(await Download(3)));
        board.LetteringLayerJson = SerializeLayer(4, [blocks[0] with { Text = blocks[0].Text.Replace('é', 'e') }, blocks[1]]);
        var noAccents = await ReadPngAsync(await Download(4));
        Assert.False(first.SequenceEqual(noAccents));
        Assert.Equal(art, blobs.Content["generations/" + board.BoardBlobName].ToArray());
        Assert.Equal(3, blobs.Content.Count);
        Assert.All(documents.Reads, read => Assert.Equal(Owner, read.Owner));
        Assert.Equal(new[] { board.Id, project.Id }, documents.Reads.Select(read => read.Id).Distinct());
    }

    [Fact]
    public async Task LetteredPng_RejectsStaleAndForeignReads_PreservesLegacyAndEmptyLayers()
    {
        var (project, board, blocks, blobs, art) = await LetteredPngFixtureAsync();
        var documents = new BoardArtifactDocuments(board, project);
        var service = new BoardArtifactService(blobs, documents.FindBoardAsync, documents.FindProjectAsync);
        var id = Guid.Parse(board.Id);
        var owner = CreateBoardDownloadController(Owner);
        Task<IActionResult> Download(long? revision = null, int? lettering = null) =>
            owner.DownloadBoard(id, service, default, revision, lettering);
        Assert.IsType<UnauthorizedResult>(await CreateBoardDownloadController(null).DownloadBoard(id, service, default, 3, 2));
        Assert.Empty(documents.Reads);
        Assert.IsType<NotFoundResult>(await CreateBoardDownloadController("different-owner").DownloadBoard(id, service, default, 3, 2));
        Assert.Equal(("different-owner", board.Id), Assert.Single(documents.Reads));
        Assert.IsType<ConflictObjectResult>(await Download(2, 2));
        Assert.IsType<ConflictObjectResult>(await Download(3, 1));

        blobs.ReadingContent = _ => board.SelectedRevision = 4;
        Assert.IsType<ConflictObjectResult>(await Download(3, 2));
        Assert.Null(GenerationService.ToResponse(board, project).BoardUri);
        blobs.ReadingContent = _ => board.LetteringLayerJson = SerializeLayer(3, blocks);
        board.ComposedRevision = 4;
        Assert.IsType<ConflictObjectResult>(await Download(4, 2));

        var privatePath = board.BoardBlobName;
        board.BoardBlobName = ArtifactPathBuilder.GetGenerationBlobName("different-owner", id, "board.png");
        await Assert.ThrowsAsync<InvalidDataException>(() => Download(4, 3));
        board.BoardBlobName = privatePath;
        blobs.ReadingContent = _ => throw new InvalidOperationException("The legacy download should not render.");
        Assert.Equal(art, await ReadPngAsync(await Download()));
        board.LetteringLayerJson = SerializeLayer(4, []);
        Assert.Equal(art, await ReadPngAsync(await Download(4, 4)));
        board.LetteringLayerJson = null;
        Assert.Equal(art, await ReadPngAsync(await Download(4)));
    }

    private static async Task<(ProjectDocument Project, GenerationDocument Board, BoardLetteringBlock[] Blocks,
        MemoryBlobs Blobs, byte[] Art)> LetteredPngFixtureAsync()
    {
        var project = CreateProject();
        var board = CreateDocument(project);
        board.Status = GenerationStatus.Completed;
        board.ComposedRevision = board.SelectedRevision = 3;
        board.Template = BoardTemplate.Storyline;
        var id = Guid.Parse(board.Id);
        board.BoardBlobName = ArtifactPathBuilder.GetGenerationBlobName(Owner, id, "selected-board.png");
        board.Panels[0].Status = PanelGenerationStatus.Completed;
        board.Panels[0].ImageBlobName = ArtifactPathBuilder.GetGenerationBlobName(Owner, id, "selected-one.png");
        board.Panels.Add(new()
        {
            Number = 2,
            Status = PanelGenerationStatus.Completed,
            ImageBlobName = ArtifactPathBuilder.GetGenerationBlobName(Owner, id, "selected-two.png")
        });
        var french = string.Join(" ", Enumerable.Repeat(
            "Écoute, où vas-tu ? À l’île, près du chêne, répond Hélène !", 9));
        BoardLetteringBlock[] blocks =
        [
            new(Guid.NewGuid(), 1, null, 1, LetteringKind.Speech, french, new(110, 110, 780, 615), LetteringFont.SansSerif, 32, null),
            new(Guid.NewGuid(), 1, null, 2, LetteringKind.Caption, "À suivre…", new(210, 180, 90, 27), LetteringFont.Serif, 35, null)
        ];
        board.LetteringLayerJson = SerializeLayer(2, blocks);
        var selected = Png(SKColors.Orange);
        var peer = Png(SKColors.Blue);
        var art = await new ImageComposer(Options.Create(new FoundryOptions()))
            .BuildBoardAsync(board.Title, [selected, peer], board.Template, default);
        var blobs = new MemoryBlobs();
        blobs.Content["generations/" + board.BoardBlobName] = BinaryData.FromBytes(art);
        blobs.Content["generations/" + board.Panels[0].ImageBlobName] = BinaryData.FromBytes(selected);
        blobs.Content["generations/" + board.Panels[1].ImageBlobName] = BinaryData.FromBytes(peer);
        return (project, board, blocks, blobs, art);
    }

    private static string SerializeLayer(int revision, IReadOnlyList<BoardLetteringBlock> blocks) =>
        JsonSerializer.Serialize(new BoardLetteringLayer(1, revision, blocks), JsonSerializerOptions.Web);

    private static bool HasLetteringInk(SKBitmap bitmap, int left, int top, int right, int bottom) =>
        Enumerable.Range(top, bottom - top).Any(y =>
            Enumerable.Range(left, right - left).Any(x => bitmap.GetPixel(x, y).Red < 50));

    private static async Task<byte[]> ReadPngAsync(IActionResult action)
    {
        var file = Assert.IsType<FileStreamResult>(action);
        Assert.Equal("image/png", file.ContentType);
        await using var stream = file.FileStream;
        using var bytes = new MemoryStream();
        await stream.CopyToAsync(bytes);
        return bytes.ToArray();
    }

    private static GenerationsController CreateBoardDownloadController(string? user)
    {
        var context = new DefaultHttpContext();
        if (user is not null)
            context.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = user;
        return new GenerationsController(new FixedHttpContext { HttpContext = context }, null!, null!, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
    }

    private sealed class FixedHttpContext : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class BoardArtifactDocuments(GenerationDocument board, ProjectDocument project)
    {
        public List<(string Owner, string Id)> Reads { get; } = [];

        public Task<GenerationDocument?> FindBoardAsync(string owner, string id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Reads.Add((owner, id));
            return Task.FromResult(board.OwnerId == owner && board.Id == id
                ? JsonSerializer.Deserialize<GenerationDocument>(JsonSerializer.Serialize(board, Json), Json)
                : null);
        }

        public Task<ProjectDocument?> FindProjectAsync(string owner, string id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Reads.Add((owner, id));
            return Task.FromResult(project.OwnerId == owner && project.Id == id ? project : null);
        }
    }
}
