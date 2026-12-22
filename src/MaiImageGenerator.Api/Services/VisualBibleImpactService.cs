using System.Security.Cryptography;
using Azure;
using Azure.Storage.Blobs;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed class VisualBibleImpactService(
    MaiImageGeneratorDbContext db, IReferenceLookup references, BlobServiceClient blobs)
{
    private const int MaxBoardPanels = 8; // Existing board and snapshot limit.

    public async Task<VisualBibleImpactResponse?> ReadAsync(
        string ownerId, ProjectDocument project, Guid boardId, CancellationToken token)
    {
        var id = boardId.ToString("D");
        var board = await db.Generations.WithPartitionKey(ownerId).AsNoTracking()
            .SingleOrDefaultAsync(board => board.OwnerId == ownerId && board.ProjectId == project.Id && board.Id == id, token);
        return board is null ? null : await CompareAsync(ownerId, project, board, token);
    }

    public async Task<VisualBibleImpactResponse?> CompareAsync(
        string ownerId, ProjectDocument project, GenerationDocument board, CancellationToken token)
    {
        if (project.OwnerId != ownerId || project.Type != ProjectType.Comic || project.DeletionRequestedAt is not null ||
            board.OwnerId != ownerId || board.ProjectId != project.Id)
            return null;

        if (board.Panels.Count > MaxBoardPanels)
            throw new InvalidDataException("The board exceeds the supported panel limit.");

        var panels = board.Panels.OrderBy(panel => panel.Number).ToArray();
        if (board.InputSnapshot is not { Version: 3 or 4, VisualBible: { Revision: > 0 } frozen } snapshot ||
            snapshot.RunId != board.Id || snapshot.Panels.Count is < 1 or > MaxBoardPanels ||
            frozen.Entries.Count is < 1 or > VisualBible.MaxEntries)
            return new(panels.Select(panel => new VisualBiblePanelImpact(panel.Number, true, [])).ToArray());

        var current = VisualBibleStorage.Read(project);
        if (current.Entries.Count > VisualBible.MaxEntries ||
            current.Entries.Select(entry => entry.Id).Distinct().Count() != current.Entries.Count ||
            current.Entries.Any(entry => entry.References.Count > VisualBible.MaxReferencesPerEntry ||
                entry.References.Select(reference => reference.Id).Distinct(StringComparer.Ordinal).Count() != entry.References.Count))
            throw new InvalidDataException("The current visual bible has an invalid entry or reference list.");

        var currentEntries = current.Entries.ToDictionary(entry => entry.Id);
        var currentCharacters = project.Characters.ToDictionary(character => character.Id, StringComparer.Ordinal);
        var linked = VisualBibleService.LinkedReferences(project);
        var frozenEntries = frozen.Entries.ToLookup(entry => entry.Id, StringComparer.Ordinal);
        var frozenPanels = snapshot.Panels.ToLookup(panel => panel.Number);
        var mappedEntries = snapshot.Panels
            .Where(panel => panel.VisualEntryIds is { Count: <= VisualBible.MaxEntriesPerPanel })
            .SelectMany(panel => panel.VisualEntryIds).ToHashSet(StringComparer.Ordinal);
        var hasUnmappedEntry = frozen.Entries.Any(entry => !mappedEntries.Contains(entry.Id));
        var observedReferences = new Dictionary<string, ObservedReference?>(StringComparer.Ordinal);
        var comparedEntries = new Dictionary<string, IReadOnlyList<VisualBibleDependencyChange>>(StringComparer.Ordinal);
        var report = new List<VisualBiblePanelImpact>(panels.Length);

        foreach (var panel in panels)
        {
            token.ThrowIfCancellationRequested();
            var matching = frozenPanels[panel.Number];
            if (matching.Count() != 1 || matching.Single().VisualEntryIds is not { Count: <= VisualBible.MaxEntriesPerPanel } ids ||
                ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
            {
                report.Add(new(panel.Number, true, []));
                continue;
            }

            var changes = new List<VisualBibleDependencyChange>();
            var unknown = hasUnmappedEntry;
            foreach (var id in ids.Order(StringComparer.Ordinal))
            {
                var accepted = frozenEntries[id];
                if (!Guid.TryParseExact(id, "D", out var entryId) || entryId == Guid.Empty || accepted.Count() != 1 ||
                    !HasProvenance(accepted.Single()))
                {
                    unknown = true;
                    continue;
                }

                if (!comparedEntries.TryGetValue(id, out var entryChanges))
                {
                    entryChanges = await CompareEntryAsync(entryId, accepted.Single());
                    comparedEntries.Add(id, entryChanges);
                }
                changes.AddRange(entryChanges);
            }
            report.Add(new(panel.Number, unknown, changes));
        }
        return new(report);

        async Task<IReadOnlyList<VisualBibleDependencyChange>> CompareEntryAsync(Guid id, GenerationInputVisualEntry accepted)
        {
            currentEntries.TryGetValue(id, out var entry);
            var changes = new List<VisualBibleDependencyChange>();
            void Add(VisualBibleChangeKind kind, GenerationInputReference? reference = null, string? observed = null) =>
                changes.Add(new(kind, id, accepted.Name, accepted.Version, entry?.Version,
                    reference?.Id, reference?.FileName, reference?.ContentSha256, observed));

            if (entry is null)
                Add(VisualBibleChangeKind.EntryRemoved);
            else
            {
                if (entry.Version != accepted.Version)
                    Add(VisualBibleChangeKind.EntryChanged);
                if (accepted.CharacterId is { } characterId)
                {
                    if (!currentCharacters.TryGetValue(characterId, out var character))
                        Add(VisualBibleChangeKind.CharacterRemoved);
                    else if (!string.Equals(character.Name, accepted.Name, StringComparison.Ordinal))
                        Add(VisualBibleChangeKind.CharacterRenamed);
                }
            }

            foreach (var reference in accepted.References.OrderBy(reference => reference.Id, StringComparer.Ordinal))
            {
                var pin = entry?.References.SingleOrDefault(link => link.Id == reference.Id);
                if (pin is null || !linked.Contains(reference.Id))
                {
                    Add(VisualBibleChangeKind.ReferenceUnlinked, reference);
                    continue;
                }

                if (!observedReferences.TryGetValue(reference.Id, out var observed))
                {
                    observed = await ObserveReferenceAsync(ownerId, reference.Id, token);
                    observedReferences.Add(reference.Id, observed);
                }
                if (observed is null)
                    Add(VisualBibleChangeKind.ReferenceUnavailable, reference);
                else if (!string.Equals(observed.Hash, reference.ContentSha256, StringComparison.OrdinalIgnoreCase))
                    Add(VisualBibleChangeKind.ReferenceChanged, reference, observed.Hash);
                else if (!string.Equals(observed.ETag, pin.ETag, StringComparison.Ordinal))
                    Add(VisualBibleChangeKind.ReferenceLinkOutdated, reference, observed.Hash);
            }
            return changes;
        }
    }

    private static bool HasProvenance(GenerationInputVisualEntry entry) =>
        entry.Version > 0 && !string.IsNullOrWhiteSpace(entry.Name) && Enum.IsDefined(entry.Kind) &&
        (entry.Kind == VisualBibleKind.Character) == !string.IsNullOrWhiteSpace(entry.CharacterId) &&
        entry.References is { Count: <= VisualBible.MaxReferencesPerEntry } &&
        entry.References.All(reference => Guid.TryParseExact(reference.Id, "N", out _) &&
            reference.ContentSha256 is { Length: 64 } && reference.ContentSha256.All(Uri.IsHexDigit)) &&
        entry.References.Select(reference => reference.Id).Distinct(StringComparer.Ordinal).Count() == entry.References.Count;

    private async Task<ObservedReference?> ObserveReferenceAsync(string ownerId, string id, CancellationToken token)
    {
        var reference = await references.GetAsync(ownerId, id, token);
        if (reference is null || !ReferenceService.IsEligibleVisualReference(reference, ownerId, id))
            return null;

        try
        {
            // Snapshot v3 retains the byte hash, not the source ETag. Read only the bounded source image.
            var download = (await blobs.GetBlobContainerClient("references").GetBlobClient(reference.BlobName)
                .DownloadStreamingAsync(cancellationToken: token)).Value;
            await using var content = download.Content;
            if (download.Details.ContentLength is <= 0 or > ReferenceService.MaximumFileLength)
                return null;
            var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(content, token));
            return new(hash, download.Details.ETag.ToString());
        }
        catch (RequestFailedException exception) when (ReferenceService.IsUnavailableVersion(exception))
        {
            return null;
        }
    }

    private sealed record ObservedReference(string Hash, string ETag);
}
