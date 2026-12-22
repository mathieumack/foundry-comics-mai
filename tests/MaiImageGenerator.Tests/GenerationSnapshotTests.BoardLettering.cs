using System.Text.Json;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Messages;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using WebModels = MaiImageGenerator.Web.Models;

namespace MaiImageGenerator.Tests;

public sealed partial class GenerationSnapshotTests
{
    [Fact]
    public async Task LetteringEndpoints_RequireAnAuthenticatedOwnerBeforeLoadingAnyDocument()
    {
        var controller = new ProjectsController(new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            null!, null!, null!, null!, null!);
        var project = Guid.NewGuid();
        var board = Guid.NewGuid();
        Assert.IsType<UnauthorizedResult>((await controller.GetBoardLettering(project, board, null!, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.SaveBoardLettering(project, board, new(1, 0, []), null!, default)).Result);
    }

    [Fact]
    public async Task Lettering_ImportsOnlyApprovedPanelsAndSpeakers_ThenSavesAndReopensWithoutTouchingArt()
    {
        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        var project = CreateProject();
        project.Characters.Add(new() { Id = "guide", Name = "Guide hors champ" });
        var draft = await SaveStoryboardAsync(db, project, includeOmitted: true);
        var script = ComicScriptStorage.Read(project)!;
        const string dialogue = "Écoute, où vas-tu ?\nÀ l’île.";
        script.Scenes[0].Panels[0].Dialogue = [new() { Order = 1, SpeakerId = "guide", Text = dialogue }];
        script.Scenes[0].Panels[2].Dialogue = [new() { Order = 1, SpeakerId = "hero", Text = "Omitted dialogue" }];
        project.ComicScriptJson = ComicScriptStorage.Serialize(script);
        var approved = await new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, null), default);
        var blobs = new MemoryBlobs();
        var queue = new Queue(checkpoints);
        queue.BeforeSend = _ =>
        {
            Assert.NotNull(checkpoints.Saved.Last().LetteringSourceJson);
            Assert.Null(checkpoints.Saved.Last().LetteringLayerJson);
        };
        var response = await CreateApi(db, blobs, queue, settings: new FoundryOptions { MaxParallelImages = 1 })
            .CreateGuidedBoardAsync(Owner, project,
            new(1, draft.Revision, approved.Draft!.Approval!.ApprovalId), default);
        var board = checkpoints.Saved.Last();
        var provider = new Provider
        {
            ReplyImage = body => Png(body.Contains("Blue kite", StringComparison.Ordinal) ? SKColors.Blue : SKColors.Red)
        };
        await using (var workerDb = CreateContext(new Checkpoints()))
        {
            workerDb.Attach(board);
            await ProcessAsync(CreateWorker(workerDb, blobs, provider),
                Assert.Single(queue.Messages).Body.ToObjectFromJson<BoardGenerationRequestMessage>()!, board, project);
        }
        Assert.Equal(GenerationStatus.Completed, board.Status);
        Assert.All(board.Panels, panel => Assert.Equal(PanelGenerationStatus.Completed, panel.Status));
        Assert.NotEmpty(provider.Requests);
        Assert.All(provider.Requests, request =>
        {
            Assert.DoesNotContain("Omitted dialogue", request);
            Assert.DoesNotContain("Guide hors champ", request);
        });
        Assert.DoesNotContain("letteringSource", JsonSerializer.Serialize(response, Json));

        Assert.Single(script.Scenes[0].Panels[0].Dialogue!).Text = "Later script";
        await new ProjectService(db, null!).SaveComicScriptAsync(project, script, default);
        project.Characters.Single(character => character.Id == "guide").Name = "Later name";
        var unchangedProject = JsonSerializer.Serialize(project, Json);
        var unchangedBoard = JsonSerializer.Serialize(board, Json);
        var providerCallCount = provider.Requests.Count;
        var artifactNames = blobs.Content.Keys.Order().ToArray();

        var workspace = BoardLetteringService.Read(Owner, project, board)!;
        var import = Assert.Single(workspace.ImportBlocks);
        Assert.Null(workspace.Layer);
        Assert.Equal(BoardLetteringImportStatus.Ready, workspace.ImportStatus);
        Assert.Equal(draft.Placements[0].PanelId, import.PanelId);
        Assert.Equal(draft.Placements[1].PanelId, workspace.Panels[1].PanelId);
        Assert.Equal(2, workspace.Panels[1].Number);
        Assert.Equal(new BoardTemplateSlot(1, 0), workspace.Panels[1].Slot);
        Assert.Equal(new ComicStoryboardTextArea(8, 12, 45, 28), workspace.Panels[0].TextSafeArea);
        Assert.Null(workspace.Panels[1].TextSafeArea);
        Assert.Equal(dialogue, import.Text);
        Assert.Equal("guide", import.Anchor!.SpeakerId);
        Assert.Equal("Guide hors champ", Assert.Single(workspace.Panels[0].Speakers).Name);
        Assert.Empty(workspace.Panels[1].Speakers);
        var wire = JsonSerializer.Deserialize<WebModels.BoardLetteringWorkspace>(JsonSerializer.Serialize(workspace, Json), Json)!;
        Assert.Equal(dialogue, Assert.Single(wire.ImportBlocks).Text);

        var edited = import with { Text = "Déjà vu !\nÇa ira. 🌙", Box = new(115, 215, 535, 260),
            Anchor = new("guide", 399, 700), Font = LetteringFont.Serif, FontSize = 55, Order = 2 };
        var caption = new BoardLetteringBlock(Guid.NewGuid(), 2, workspace.Panels[1].PanelId, 1, LetteringKind.Caption,
            "À suivre…", new(20, 40, 350, 95), LetteringFont.SansSerif, 30, null);
        var save = new Checkpoints
        {
            BeforeSave = context =>
            {
                var entry = context.Entry(board);
                Assert.True(entry.Property(item => item.ETag).Metadata.IsConcurrencyToken);
                Assert.Equal(nameof(GenerationDocument.LetteringLayerJson),
                    Assert.Single(entry.Properties, property => property.IsModified).Metadata.Name);
                Assert.DoesNotContain(context.ChangeTracker.Entries(), item =>
                    item.Entity != board && item.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
                return Task.CompletedTask;
            }
        };
        await using var editorDb = CreateContext(save);
        editorDb.Attach(board);
        editorDb.Attach(project);
        await new BoardLetteringService(editorDb).SaveAsync(Owner, project, board, new(1, 0, [caption, edited]), default);

        var persisted = Assert.Single(save.Saved);
        var reopened = BoardLetteringService.Read(Owner, project, persisted)!;
        Assert.Equal(1, reopened.Layer!.Revision);
        Assert.Equal(new[] { caption, edited }, reopened.Layer.Blocks);
        Assert.Equal(dialogue, Assert.Single(reopened.ImportBlocks).Text);
        var originalArt = blobs.Content["generations/" + board.BoardBlobName].ToArray();
        var lettering = await BoardArtifactService.RenderLetteringAsync(persisted, reopened, originalArt, default);
        Assert.Equal(new[] { "2:outside-safe-area", "2:font-fallback", "2:unsupported-glyph" }, lettering.Warnings);
        using (var image = SKBitmap.Decode(lettering.Png))
        using (var unlettered = SKBitmap.Decode(originalArt))
        {
            // Caption is on the lower-left slot; the speech is on the full-width top slot.
            Assert.Equal(new SKColor(255, 247, 215), image.GetPixel(52, 1240));
            Assert.Equal(SKColors.White, image.GetPixel(310, 540));
            Assert.NotEqual(unlettered.GetPixel(843, 760), image.GetPixel(843, 760)); // Tail approaches the saved speaker anchor.
            Assert.True(HasLetteringInk(image, 300, 367, 1100, 413)); // The attribution line precedes dialogue.
        }
        Assert.Equal(originalArt, blobs.Content["generations/" + board.BoardBlobName].ToArray());
        persisted.LetteringLayerJson = null;
        Assert.Equal(unchangedBoard, JsonSerializer.Serialize(persisted, Json));
        Assert.Equal(unchangedProject, JsonSerializer.Serialize(project, Json));
        Assert.Equal(providerCallCount, provider.Requests.Count);
        Assert.Single(queue.Messages);
        Assert.Equal(artifactNames, blobs.Content.Keys.Order().ToArray());
    }

    [Fact]
    public async Task Lettering_LegacyBoardStartsBlank_AndRejectsForeignAndStaleWrites()
    {
        var project = CreateProject();
        var board = CreateDocument(project);
        board.Status = GenerationStatus.Completed;
        board.Panels[0].Prompt = "Inferred speech should not appear";
        var staleBoard = JsonSerializer.Deserialize<GenerationDocument>(JsonSerializer.Serialize(board, Json), Json)!;
        var workspace = BoardLetteringService.Read(Owner, project, board)!;
        Assert.Equal(BoardLetteringImportStatus.Unavailable, workspace.ImportStatus);
        Assert.Null(workspace.Layer);
        Assert.Empty(workspace.ImportBlocks);
        Assert.Null(Assert.Single(workspace.Panels).PanelId);
        Assert.Empty(workspace.Panels[0].Speakers);

        var caption = new BoardLetteringBlock(Guid.NewGuid(), 1, null, 1, LetteringKind.Caption, "L’été arrive.",
            new(100, 100, 400, 200), LetteringFont.SansSerif, 40, null);
        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        db.Attach(board);
        var service = new BoardLetteringService(db);
        Assert.Null(BoardLetteringService.Read("other-owner", project, board));
        Assert.Null(await service.SaveAsync("other-owner", project, board, new(1, 0, [caption]), default));
        Assert.Null(await service.SaveAsync(Owner, CreateProject(), board, new(1, 0, [caption]), default));
        Assert.Empty(checkpoints.Saved);
        await service.SaveAsync(Owner, project, board, new(1, 0, [caption]), default);
        var accepted = Assert.Single(checkpoints.Saved).LetteringLayerJson;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            service.SaveAsync(Owner, project, board, new(1, 0, []), default));
        Assert.Equal(accepted, board.LetteringLayerJson);
        Assert.Single(checkpoints.Saved);

        // A writer that read before revision 1 still has revision 0; the board ETag must reject it.
        var tryCommit = new Checkpoints { BeforeSave = _ => throw new DbUpdateConcurrencyException("Newer ETag committed.") };
        await using var staleDb = CreateContext(tryCommit);
        staleDb.Attach(staleBoard);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => new BoardLetteringService(staleDb)
            .SaveAsync(Owner, project, staleBoard, new(1, 0, []), default));
        Assert.Null(staleBoard.LetteringLayerJson);
        Assert.Empty(tryCommit.Saved);
        Assert.Equal(accepted, board.LetteringLayerJson);

        board.PendingCommandId = "art-command";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            service.SaveAsync(Owner, project, board, new(1, 1, []), default));
        Assert.Equal(accepted, board.LetteringLayerJson);
    }

    [Theory]
    [InlineData("order")]
    [InlineData("duplicate")]
    [InlineData("panel")]
    [InlineData("geometry")]
    [InlineData("font")]
    [InlineData("font-size")]
    [InlineData("speaker")]
    [InlineData("text")]
    [InlineData("panel-limit")]
    [InlineData("total-text")]
    public async Task Lettering_RejectsInvalidLayerWithoutCommitting(string failure)
    {
        var project = CreateProject();
        var board = CreateDocument(project);
        board.Status = GenerationStatus.Completed;
        var caption = new BoardLetteringBlock(Guid.NewGuid(), 1, null, 1, LetteringKind.Caption, "Épilogue",
            new(100, 100, 400, 200), LetteringFont.SansSerif, 40, null);
        IReadOnlyList<BoardLetteringBlock> blocks = failure switch
        {
            "order" => [caption with { Order = 2 }],
            "duplicate" => [caption, caption with { Order = 2 }],
            "panel" => [caption with { PanelId = Guid.NewGuid() }],
            "geometry" => [caption with { Box = new(928, 0, 100, 100) }],
            "font" => [caption with { Font = (LetteringFont)15 }],
            "font-size" => [caption with { FontSize = 151 }],
            "speaker" => [caption with { Kind = LetteringKind.Speech, Anchor = new("hero", 100, 100) }],
            "text" => [caption with { Text = new string('é', BoardLetteringLayer.MaxTextLength + 1) }],
            "panel-limit" => Enumerable.Range(1, BoardLetteringLayer.MaxBlocksPerPanel + 1)
                .Select(order => caption with { Id = Guid.NewGuid(), Order = order }).ToArray(),
            "total-text" => Enumerable.Range(1, 9)
                .Select(order => caption with { Id = Guid.NewGuid(), Order = order, Text = new string('é', 2000) }).ToArray(),
            _ => throw new InvalidOperationException()
        };
        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        db.Attach(board);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            new BoardLetteringService(db).SaveAsync(Owner, project, board, new(1, 0, blocks), default));
        Assert.Empty(checkpoints.Saved);
        Assert.Null(board.LetteringLayerJson);
    }
}
