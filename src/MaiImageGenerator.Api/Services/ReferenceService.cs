using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace MaiImageGenerator.Api.Services;

public sealed class ReferenceService(
    MaiImageGeneratorDbContext dbContext,
    BlobServiceClient blobServiceClient,
    ILogger<ReferenceService>? logger = null)
{
    public const long MaximumFileLength = 10 * 1024 * 1024;

    private static readonly IReadOnlyDictionary<string, string> SupportedContentTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["image/png"] = ".png",
            ["image/jpeg"] = ".jpg"
        };

    private readonly BlobContainerClient _container = blobServiceClient.GetBlobContainerClient("references");
    private readonly ILogger _logger = logger ?? NullLogger<ReferenceService>.Instance;

    public async Task<ReferenceDocument> UploadAsync(
        string ownerId,
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (file.Length is <= 0 or > MaximumFileLength)
        {
            throw new ArgumentException($"Reference images must be between 1 byte and {MaximumFileLength} bytes.");
        }

        if (!SupportedContentTypes.TryGetValue(file.ContentType, out var extension))
        {
            throw new ArgumentException("Only PNG and JPEG reference images are supported.");
        }

        var id = Guid.NewGuid().ToString("N");
        var blobName = ArtifactPathBuilder.GetReferenceBlobName(ownerId, id, extension);
        var blob = _container.GetBlobClient(blobName);
        await using var content = file.OpenReadStream();

        await OperationTelemetry.TrackAsync(_logger, "UploadReference", "Upload", "Storage",
            () => blob.UploadAsync(content, new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders { ContentType = file.ContentType }
            }, cancellationToken), cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var document = new ReferenceDocument
        {
            Id = id,
            OwnerId = ownerId,
            FileName = file.FileName,
            ContentType = file.ContentType,
            Length = file.Length,
            BlobName = blobName,
            CreatedAt = now,
            UpdatedAt = now
        };

        try
        {
            dbContext.References.Add(document);
            await OperationTelemetry.TrackAsync(_logger, "UploadReference", "Checkpoint", "Database",
                () => dbContext.SaveChangesAsync(cancellationToken), cancellationToken);
            return document;
        }
        catch
        {
            await OperationTelemetry.TrackAsync(_logger, "UploadReference", "DeleteUncommittedBlob", "Storage",
                () => blob.DeleteIfExistsAsync(cancellationToken: cancellationToken), cancellationToken);
            throw;
        }
    }

    public Task<ReferenceDocument?> GetAsync(string ownerId, string referenceId, CancellationToken cancellationToken) =>
        dbContext.References
            .WithPartitionKey(ownerId)
            .SingleOrDefaultAsync(item => item.Id == referenceId && item.OwnerId == ownerId, cancellationToken);

    public async Task<Stream?> OpenReadAsync(
        string ownerId,
        string referenceId,
        CancellationToken cancellationToken)
    {
        var document = await GetAsync(ownerId, referenceId, cancellationToken);
        return document is null
            ? null
            : await OperationTelemetry.TrackAsync(_logger, "ReadReference", "Open", "Storage",
                () => _container.GetBlobClient(document.BlobName).OpenReadAsync(cancellationToken: cancellationToken),
                cancellationToken);
    }
}