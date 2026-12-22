using Azure.Storage.Blobs;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Imaging;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed class BoardArtifactService
{
    private readonly BlobContainerClient container;
    private readonly Func<string, string, CancellationToken, Task<GenerationDocument?>> findBoard;
    private readonly Func<string, string, CancellationToken, Task<ProjectDocument?>> findProject;

    public BoardArtifactService(MaiImageGeneratorDbContext db, BlobServiceClient blobs) : this(blobs,
        (owner, id, token) => db.Generations.AsNoTracking().WithPartitionKey(owner)
            .SingleOrDefaultAsync(board => board.Id == id && board.OwnerId == owner, token),
        (owner, id, token) => db.Projects.AsNoTracking().WithPartitionKey(owner)
            .SingleOrDefaultAsync(project => project.Id == id && project.OwnerId == owner, token))
    {
    }

    internal BoardArtifactService(BlobServiceClient blobs,
        Func<string, string, CancellationToken, Task<GenerationDocument?>> findBoard,
        Func<string, string, CancellationToken, Task<ProjectDocument?>> findProject)
    {
        container = blobs.GetBlobContainerClient("generations");
        this.findBoard = findBoard;
        this.findProject = findProject;
    }

    internal async Task<BoardArtifact?> OpenAsync(string ownerId, Guid generationId,
        long? revision, int? letteringRevision, CancellationToken token)
    {
        var id = generationId.ToString("D");
        var document = await findBoard(ownerId, id, token);
        if (document is null || document.OwnerId != ownerId || document.Id != id)
            return null;

        // The unversioned endpoint remains the original unlettered download.
        var layer = revision is null ? null : BoardLetteringService.ReadLayer(document);
        if (revision is { } expected)
            RequireCurrentBoard(document, layer, expected, letteringRevision ?? 0);
        if (document.BoardBlobName is not { } path)
            return null;
        if (!path.StartsWith(ArtifactPathBuilder.GetGenerationBlobName(ownerId, generationId, string.Empty),
                StringComparison.Ordinal))
            throw new InvalidDataException("The board has an invalid artifact path.");

        var blob = container.GetBlobClient(path);
        if (layer is not { Blocks.Count: > 0 })
            return new(await blob.OpenReadAsync(cancellationToken: token), []);

        var project = await findProject(ownerId, document.ProjectId, token);
        if (project is null || BoardLetteringService.Read(ownerId, project, document) is not { } workspace)
            return null;

        var art = (await blob.DownloadContentAsync(token)).Value.Content.ToArray();
        var rendered = await RenderLetteringAsync(document, workspace, art, token);
        var current = await findBoard(ownerId, id, token);
        if (current is null || current.OwnerId != ownerId || current.Id != id)
            return null;
        RequireCurrentBoard(current, BoardLetteringService.ReadLayer(current), document.ComposedRevision, layer.Revision);
        if (current.BoardBlobName != path || current.LetteringLayerJson != document.LetteringLayerJson)
            throw new BoardArtifactConflictException();
        return new(new MemoryStream(rendered.Png, writable: false), rendered.Warnings);
    }

    private static void RequireCurrentBoard(GenerationDocument document, BoardLetteringLayer? layer,
        long revision, int letteringRevision)
    {
        if (revision != document.ComposedRevision || letteringRevision != (layer?.Revision ?? 0) ||
            layer is { Blocks.Count: > 0 } && document.SelectedRevision > document.ComposedRevision)
            throw new BoardArtifactConflictException();
    }

    internal static Task<LetteredBoard> RenderLetteringAsync(GenerationDocument document,
        BoardLetteringWorkspace workspace, byte[] art, CancellationToken token)
    {
        var layout = new BoardTemplateDefinition(workspace.Rows, workspace.Columns,
            workspace.Panels.Select(panel => panel.Slot).ToArray());
        var panels = workspace.Panels.ToDictionary(panel => panel.Number, panel => new LetteringPanelArtwork(
            panel.Slot, document.Panels.Single(art => art.Number == panel.Number).ImageBlobName is not null,
            panel.Speakers.ToDictionary(speaker => speaker.Id, speaker => speaker.Name, StringComparer.Ordinal),
            panel.TextSafeArea));
        var composer = new SkiaImageComposer(document.InputSnapshot?.Settings.ImageSize ?? new FoundryOptions().ImageSize);
        return composer.LetterBoardAsync(art, layout, panels, workspace.Layer!, token);
    }
}

internal sealed record BoardArtifact(Stream Content, IReadOnlyList<string> Warnings);
internal sealed class BoardArtifactConflictException : Exception;
