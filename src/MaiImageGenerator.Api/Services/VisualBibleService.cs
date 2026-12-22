using System.Text.Json;
using Azure.Storage.Blobs;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed class VisualBibleService(MaiImageGeneratorDbContext db, IReferenceLookup references, BlobServiceClient blobs)
{
    public async Task<VisualBible> SaveAsync(
        string ownerId, ProjectDocument project, SaveVisualBibleRequest request, CancellationToken token)
    {
        EnsureEditable(ownerId, project);
        var current = VisualBibleStorage.Read(project);
        if (request.Revision != current.Revision || BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow))
            throw new DbUpdateConcurrencyException();
        if (request.SchemaVersion != VisualBible.CurrentSchemaVersion ||
            request.Entries is not { Count: <= VisualBible.MaxEntries })
            throw new ArgumentException("Unsupported visual bible schema or too many entries (maximum 32).");

        var existing = current.Entries.ToDictionary(entry => entry.Id);
        var characters = project.Characters.ToDictionary(character => character.Id, StringComparer.Ordinal);
        var availableIds = LinkedReferences(project);
        var pinned = new Dictionary<string, VisualBibleReference>(StringComparer.Ordinal);
        var usedEntries = new HashSet<Guid>();
        var usedCharacters = new HashSet<string>(StringComparer.Ordinal);
        var saved = new List<VisualBibleEntry>(request.Entries.Count);
        foreach (var edit in request.Entries)
        {
            if (edit is null || !Enum.IsDefined(edit.Kind))
                throw new ArgumentException("Each visual entry requires a supported kind.");
            VisualBibleEntry? previous = null;
            if (edit.Id is { } id && (!usedEntries.Add(id) || !existing.TryGetValue(id, out previous)))
                throw new ArgumentException("A visual entry is duplicated or not part of this project.");
            if (previous is not null && (previous.Kind != edit.Kind || previous.CharacterId != edit.CharacterId))
                throw new ArgumentException("Create a new entry to change its kind or character identity.");

            var name = Clean(edit.Name, VisualBible.MaxNameLength);
            var guidance = Clean(edit.Guidance, VisualBible.MaxGuideLength)
                ?? throw new ArgumentException("Each visual entry requires written guidance.");
            var outfit = Clean(edit.Outfit, VisualBible.MaxDetailLength);
            var expression = Clean(edit.Expression, VisualBible.MaxDetailLength);
            if (edit.Kind == VisualBibleKind.Character)
            {
                if (edit.CharacterId is null || !characters.ContainsKey(edit.CharacterId) ||
                    !usedCharacters.Add(edit.CharacterId) || name is not null)
                    throw new ArgumentException("Character guidance must use one existing project character.");
            }
            else if (name is null || edit.CharacterId is not null || outfit is not null || expression is not null)
            {
                throw new ArgumentException("Non-character guidance requires a name and cannot have character details.");
            }

            if (edit.ReferenceIds is not { Count: <= VisualBible.MaxReferencesPerEntry } ||
                edit.ReferenceIds.Distinct(StringComparer.Ordinal).Count() != edit.ReferenceIds.Count ||
                edit.ReferenceIds.Any(id => !availableIds.Contains(id)))
                throw new ArgumentException("Choose up to four distinct reference uploads already attached to this project.");
            var links = new List<VisualBibleReference>(edit.ReferenceIds.Count);
            foreach (var referenceId in edit.ReferenceIds.Order(StringComparer.Ordinal))
            {
                if (!pinned.TryGetValue(referenceId, out var link))
                {
                    var document = await references.GetAsync(ownerId, referenceId, token);
                    link = new(referenceId, await ReferenceService.ReadVisualVersionAsync(blobs, document, ownerId, referenceId, token));
                    pinned.Add(referenceId, link);
                }
                if (previous?.References.Any(reference => reference.Id == referenceId && reference.ETag != link.ETag) == true)
                    throw new ArgumentException("A linked upload changed. Remove the stale link and select an available upload.");
                links.Add(link);
            }

            var entry = new VisualBibleEntry(previous?.Id ?? Guid.NewGuid(), previous?.Version ?? 1, edit.Kind,
                edit.CharacterId, name, guidance, outfit, expression, links);
            if (previous is not null && ((entry with { References = previous.References }) != previous ||
                !entry.References.SequenceEqual(previous.References)))
                entry = entry with { Version = checked(previous.Version + 1) };
            saved.Add(entry);
        }

        var bible = new VisualBible(VisualBible.CurrentSchemaVersion, checked(current.Revision + 1), saved);
        project.VisualBibleJson = JsonSerializer.Serialize(bible, JsonSerializerOptions.Web);
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return bible;
    }

    internal static ResolvedVisualBible? Resolve(
        string ownerId, ProjectDocument project, VisualBibleSelection? selection,
        ApprovedComicStoryboard approval, IReadOnlyList<PanelRequest> panels)
    {
        if (selection is null)
            return null;
        EnsureEditable(ownerId, project);
        var bible = VisualBibleStorage.Read(project);
        if (bible.Revision == 0 || bible.Revision != selection.Revision)
            throw new DbUpdateConcurrencyException();
        if (selection.Panels is not { Count: > 0 } || selection.Panels.Count > panels.Count)
            throw new ArgumentException("Choose guidance for one or more approved storyboard panels.");

        var selected = new Dictionary<int, IReadOnlyList<Guid>>();
        var entries = bible.Entries.ToDictionary(entry => entry.Id);
        var linked = LinkedReferences(project);
        var approvedNumbers = approval.Placements.OrderBy(panel => panel.Slot)
            .Select((panel, index) => (panel.PanelId, Number: index + 1))
            .ToDictionary(item => item.PanelId, item => item.Number);
        foreach (var pick in selection.Panels)
        {
            if (pick is null || !approvedNumbers.TryGetValue(pick.PanelId, out var number) ||
                pick.EntryIds is not { Count: > 0 and <= VisualBible.MaxEntriesPerPanel } ||
                pick.EntryIds.Distinct().Count() != pick.EntryIds.Count ||
                !selected.TryAdd(number, pick.EntryIds.Order().ToArray()))
                throw new ArgumentException("Select up to four distinct entries for each approved panel.");

            var chosen = new List<VisualBibleEntry>(pick.EntryIds.Count);
            foreach (var entryId in pick.EntryIds)
            {
                if (!entries.TryGetValue(entryId, out var entry) ||
                    (entry.CharacterId is { } characterId && !panels[number - 1].CharacterIds.Contains(characterId)))
                    throw new ArgumentException("A selected visual entry is not available for this panel.");
                if (entry.References.Any(reference => !linked.Contains(reference.Id)))
                    throw new ArgumentException("A selected visual reference is no longer attached to this project.");
                chosen.Add(entry);
            }
            var total = project.Characters.Where(character => panels[number - 1].CharacterIds.Contains(character.Id))
                .SelectMany(character => character.References).Select(reference => reference.Id)
                .Union(chosen.SelectMany(entry => entry.References).Select(reference => reference.Id), StringComparer.Ordinal)
                .Count();
            if (total > BoardContextBuilder.MaxSelectedReferences)
                throw new ArgumentException("A panel can use at most 16 distinct references including character uploads.");
        }

        var selectedEntries = selected.Values.SelectMany(ids => ids).Distinct().Order().Select(id => entries[id]).ToArray();
        return new(bible.Revision, selectedEntries, selected);
    }

    internal static HashSet<string> LinkedReferences(ProjectDocument project) =>
        project.Characters.SelectMany(character => character.References).Select(reference => reference.Id)
            .ToHashSet(StringComparer.Ordinal);

    private static void EnsureEditable(string ownerId, ProjectDocument project)
    {
        if (project.OwnerId != ownerId || project.Type != ProjectType.Comic || project.DeletionRequestedAt is not null)
            throw new DbUpdateConcurrencyException();
    }

    private static string? Clean(string? value, int limit)
    {
        var trimmed = value?.Trim();
        if (trimmed?.Length > limit)
            throw new ArgumentException($"Visual guidance fields cannot exceed their {limit}-character limit.");
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}

internal sealed record ResolvedVisualBible(
    int Revision, IReadOnlyList<VisualBibleEntry> Entries, IReadOnlyDictionary<int, IReadOnlyList<Guid>> Panels);
