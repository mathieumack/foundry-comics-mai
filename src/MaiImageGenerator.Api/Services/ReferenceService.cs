using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace MaiImageGenerator.Api.Services;

public interface IReferenceLookup
{
    Task<ReferenceDocument?> GetAsync(string ownerId, string referenceId, CancellationToken cancellationToken);
}

public interface IReferenceReader
{
    Task<Stream?> OpenReadAsync(string ownerId, string referenceId, CancellationToken cancellationToken);
}

public sealed class ReferenceService(
    MaiImageGeneratorDbContext dbContext,
    BlobServiceClient blobServiceClient,
    ILogger<ReferenceService>? logger = null) : IReferenceLookup, IReferenceReader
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

    internal static async Task<string> ReadVisualVersionAsync(
        BlobServiceClient blobs, ReferenceDocument? document, string ownerId, string referenceId, CancellationToken token)
    {
        if (document is null || !IsEligibleVisualReference(document, ownerId, referenceId))
            throw MissingVisualReference();
        try
        {
            var properties = (await blobs.GetBlobContainerClient("references").GetBlobClient(document.BlobName)
                .GetPropertiesAsync(cancellationToken: token)).Value;
            if (properties.ContentLength != document.Length || properties.ETag == default)
                throw MissingVisualReference();
            return properties.ETag.ToString();
        }
        catch (RequestFailedException exception) when (IsUnavailableVersion(exception))
        {
            throw MissingVisualReference(exception);
        }
    }

    internal static bool IsEligibleVisualReference(ReferenceDocument reference, string ownerId, string id) =>
        reference.Id == id && reference.OwnerId == ownerId && reference.Length is > 0 and <= MaximumFileLength &&
        SupportedContentTypes.TryGetValue(reference.ContentType, out var extension) &&
        reference.BlobName == ArtifactPathBuilder.GetReferenceBlobName(ownerId, id, extension);

    internal static bool IsUnavailableVersion(RequestFailedException exception) =>
        exception.Status is 404 or 410 or 412 ||
        exception.ErrorCode is "BlobArchived" or "BlobBeingRehydrated";

    internal static ArgumentException MissingVisualReference(Exception? inner = null) =>
        new("A selected visual reference is missing, unavailable or changed. Check the project's uploaded references.", inner);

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