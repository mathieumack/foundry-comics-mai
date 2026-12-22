using System.Security.Cryptography;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MaiImageGenerator.Shared.Services;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Services;

public sealed class GenerationSnapshotStore(BlobServiceClient blobs, IOptions<FoundryOptions> options)
{
    public async Task<Stream> OpenReferenceAsync(
        string ownerId,
        Guid generationId,
        GenerationInputReference reference,
        CancellationToken cancellationToken)
    {
        var expectedPath = ArtifactPathBuilder.GetGenerationBlobName(
            ownerId, generationId, $"input-{reference.Id}-{reference.ContentSha256}");
        if (reference.BlobName != expectedPath || reference.ContentSha256.Length != 64)
        {
            throw new InvalidDataException("The retained reference has an invalid artifact path.");
        }
        var content = (await blobs.GetBlobContainerClient("generations").GetBlobClient(expectedPath)
            .DownloadContentAsync(cancellationToken)).Value.Content;
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(content.ToMemory().Span)),
                reference.ContentSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The retained reference failed its content-version check.");
        }
        return content.ToStream();
    }

    public Task<GenerationInputSnapshot> CaptureAsync(
        GenerationDocument document,
        ProjectDocument project,
        IReadOnlyDictionary<string, ReferenceDocument> references,
        CancellationToken cancellationToken,
        ApprovedComicStoryboard? approval = null) =>
        CaptureAsync(document, project, references, cancellationToken, approval, null, null);

    internal async Task<GenerationInputSnapshot> CaptureAsync(
        GenerationDocument document,
        ProjectDocument project,
        IReadOnlyDictionary<string, ReferenceDocument> references,
        CancellationToken cancellationToken,
        ApprovedComicStoryboard? approval,
        ResolvedVisualBible? bible,
        GenerationInputContinuity? continuity)
    {
        if (document.OwnerId != project.OwnerId || document.ProjectId != project.Id)
        {
            throw new ArgumentException("The generation does not belong to this project.");
        }

        var settings = options.Value;
        if (settings.ImageSize != 1024 || string.IsNullOrWhiteSpace(settings.PromptModel) ||
            string.IsNullOrWhiteSpace(settings.ImageModel))
        {
            throw new InvalidOperationException("The board generation model settings are invalid.");
        }
        _ = new ImageGenerationCoordinator(settings);
        var selectedIds = document.Panels.SelectMany(panel => panel.CharacterIds).ToHashSet(StringComparer.Ordinal);
        var characters = project.Characters.Where(character => selectedIds.Contains(character.Id)).ToArray();
        if (characters.Length != selectedIds.Count)
        {
            throw new ArgumentException("A selected character was not found.");
        }

        var pins = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pin in bible?.Entries.SelectMany(entry => entry.References) ?? [])
        {
            if (!pins.TryAdd(pin.Id, pin.ETag) && pins[pin.Id] != pin.ETag)
                throw ReferenceService.MissingVisualReference();
        }

        var retained = new Dictionary<string, GenerationInputReference>(StringComparer.Ordinal);
        foreach (var referenceId in characters.SelectMany(character => character.References)
                     .Select(reference => reference.Id).Union(pins.Keys, StringComparer.Ordinal))
        {
            if (!references.TryGetValue(referenceId, out var reference) ||
                reference.OwnerId != document.OwnerId ||
                !reference.BlobName.StartsWith(
                    ArtifactPathBuilder.GetReferencePrefix(document.OwnerId, referenceId) + ".",
                    StringComparison.Ordinal))
            {
                throw new ArgumentException("A selected reference was not found for this owner.");
            }

            var source = blobs.GetBlobContainerClient("references").GetBlobClient(reference.BlobName);
            BinaryData content;
            try
            {
                if (pins.TryGetValue(referenceId, out var etag))
                {
                    if (!ReferenceService.IsEligibleVisualReference(reference, document.OwnerId, referenceId) ||
                        string.IsNullOrWhiteSpace(etag) || etag == "*")
                        throw ReferenceService.MissingVisualReference();
                    content = (await source.DownloadContentAsync(new BlobDownloadOptions
                    {
                        Conditions = new BlobRequestConditions { IfMatch = new ETag(etag) }
                    }, cancellationToken)).Value.Content;
                    if (content.ToMemory().Length != reference.Length)
                        throw ReferenceService.MissingVisualReference();
                }
                else
                {
                    content = (await source.DownloadContentAsync(cancellationToken)).Value.Content;
                }
            }
            catch (RequestFailedException exception) when (ReferenceService.IsUnavailableVersion(exception))
            {
                throw ReferenceService.MissingVisualReference(exception);
            }
            var hash = Convert.ToHexString(SHA256.HashData(content.ToMemory().Span)).ToLowerInvariant();
            var blobName = ArtifactPathBuilder.GetGenerationBlobName(
                document.OwnerId, Guid.Parse(document.Id), $"input-{referenceId}-{hash}");
            await blobs.GetBlobContainerClient("generations").GetBlobClient(blobName)
                .UploadAsync(content, cancellationToken);
            retained.Add(referenceId, new GenerationInputReference
            {
                Id = referenceId,
                FileName = reference.FileName,
                BlobName = blobName,
                ContentType = reference.ContentType,
                ContentSha256 = hash
            });
        }

        var snapshot = new GenerationInputSnapshot
        {
            Version = continuity is not null ? 4 : bible is not null ? 3 : approval is null ? 1 : 2,
            RunId = document.Id,
            AcceptedAt = document.CreatedAt,
            Title = document.Title,
            Description = document.Description,
            Context = document.Context,
            RewritePrompt = document.RewritePrompt,
            Template = document.Template,
            PromptTemplateVersion = continuity is not null ? BoardInputVersions.ContinuityPromptTemplate :
                bible is not null ? BoardInputVersions.VisualBiblePromptTemplate : BoardInputVersions.PromptTemplate,
            LayoutVersion = approval is null ? BoardInputVersions.Layout : BoardInputVersions.GuidedLayout,
            StoryboardApproval = approval,
            Continuity = continuity,
            Settings = new GenerationModelSettings
            {
                PromptDeployment = settings.PromptModel,
                ImageDeployment = settings.ImageModel,
                PromptModelVersion = settings.PromptModelVersion,
                ImageModelVersion = settings.ImageModelVersion,
                ImageSize = settings.ImageSize,
                MaxParallelImages = settings.MaxParallelImages,
                ImageRetryCount = settings.ImageRetryCount,
                ImageRetryBaseDelayMilliseconds = settings.ImageRetryBaseDelayMilliseconds
            },
            Panels = document.Panels.Select(panel => new GenerationInputPanel
            {
                Number = panel.Number,
                Prompt = panel.Prompt,
                CharacterIds = panel.CharacterIds.ToList(),
                VisualEntryIds = bible?.Panels.TryGetValue(panel.Number, out var entries) == true
                    ? entries.Select(id => id.ToString("D")).ToList() : []
            }).ToList(),
            Characters = characters.Select(character => new GenerationInputCharacter
            {
                Id = character.Id,
                Name = character.Name,
                References = character.References.Select(reference => CopyReference(reference.Id)).ToList()
            }).ToList(),
            VisualBible = bible is null ? null : new GenerationInputVisualBible
            {
                Revision = bible.Revision,
                Entries = bible.Entries.Select(entry => new GenerationInputVisualEntry
                {
                    Id = entry.Id.ToString("D"),
                    Version = entry.Version,
                    Kind = entry.Kind,
                    CharacterId = entry.CharacterId,
                    Name = entry.CharacterId is { } id
                        ? characters.Single(character => character.Id == id).Name : entry.Name!,
                    Guidance = entry.Guidance,
                    Outfit = entry.Outfit,
                    Expression = entry.Expression,
                    References = entry.References.Select(reference => CopyReference(reference.Id)).ToList()
                }).ToList()
            }
        };
        if (bible is not null || continuity is not null)
            foreach (var panel in snapshot.Panels)
                _ = BoardContextBuilder.Build(snapshot, panel.Number);
        return snapshot;

        GenerationInputReference CopyReference(string id)
        {
            var input = retained[id];
            return new()
            {
                Id = input.Id,
                FileName = input.FileName,
                BlobName = input.BlobName,
                ContentType = input.ContentType,
                ContentSha256 = input.ContentSha256
            };
        }
    }
}
