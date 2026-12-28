using System.Text;
using System.Text.Json;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed record StudioJournalEntry(
    ChangeRecord Record, ChangeRequest Request, string[] Dependencies,
    string BeforeVersion, string? AppliedVersion, long? AppliedSequence);

public sealed record StudioChangeJournal(int SchemaVersion, long Sequence, IReadOnlyList<StudioJournalEntry> Entries);

public interface IStudioChangeJournalStore
{
    Task<ProjectDocument?> FindAsync(string ownerId, Guid projectId, CancellationToken token);
    Task SaveAsync(ProjectDocument project, CancellationToken token);
    Task CommitMutationAsync(ProjectDocument project, Func<Task> mutation, Action finalizeJournal);
    void Discard();
}

public sealed class StudioChangeJournalStore(MaiImageGeneratorDbContext db) : IStudioChangeJournalStore
{
    public const int MaxEntries = 64;
    public const int MaxBytes = 256 * 1024;
    public const int MaxEntryBytes = 16 * 1024;

    public Task<ProjectDocument?> FindAsync(string ownerId, Guid projectId, CancellationToken token)
    {
        db.ChangeTracker.Clear();
        return db.Projects.AsTracking().WithPartitionKey(ownerId)
            .SingleOrDefaultAsync(project => project.Id == projectId.ToString("D") && project.OwnerId == ownerId, token);
    }

    public Task SaveAsync(ProjectDocument project, CancellationToken token) => db.SaveChangesAsync(token);

    public async Task CommitMutationAsync(ProjectDocument project, Func<Task> mutation, Action finalizeJournal)
    {
        var saves = 0;
        void BeforeSave(object? sender, SavingChangesEventArgs args)
        {
            if (++saves != 1)
                throw new InvalidOperationException("A change adapter must save exactly one project document.");
            finalizeJournal();
            db.ChangeTracker.DetectChanges();
            if (db.ChangeTracker.Entries().Any(entry =>
                    entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted &&
                    !ReferenceEquals(entry.Entity, project) && !entry.Metadata.IsOwned()))
                throw new InvalidOperationException("A change adapter cannot write another document.");
        }

        // EF raises this event before change detection and persistence, including for SaveChangesAsync.
        // The domain service's single project write carries the final journal and the same ETag.
        db.SavingChanges += BeforeSave;
        try
        {
            await mutation();
            if (saves != 1)
                throw new InvalidOperationException("The change adapter did not save its mutation.");
        }
        finally
        {
            db.SavingChanges -= BeforeSave;
        }
    }

    public void Discard() => db.ChangeTracker.Clear();

    public static StudioChangeJournal Read(ProjectDocument project)
    {
        if (project.StudioChangeJournalJson is not { } json)
            return new(1, 0, []);
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new InvalidDataException("The saved change journal is too large.");
        var journal = JsonSerializer.Deserialize<StudioChangeJournal>(json, JsonSerializerOptions.Web);
        if (journal is not { SchemaVersion: 1, Sequence: >= 0, Entries.Count: <= MaxEntries } ||
            journal.Entries.Any(entry => !IsValid(entry, project.Id, journal.Sequence) ||
                JsonSerializer.SerializeToUtf8Bytes(entry, JsonSerializerOptions.Web).Length > MaxEntryBytes) ||
            journal.Entries.Select(entry => entry.Record.Id).Distinct().Count() != journal.Entries.Count)
            throw new InvalidDataException("The saved change journal is unsupported or invalid.");
        return journal;
    }

    public static void Stage(ProjectDocument project, StudioChangeJournal journal)
    {
        if (journal.Entries.Count > MaxEntries)
            throw new StudioChangeConflictException("The change journal is full (64 changes). Create a new project to continue; retained history is never silently evicted.");
        foreach (var entry in journal.Entries)
        {
            if (!IsValid(entry, project.Id, journal.Sequence))
                throw new ArgumentException("The change contains an unsupported or oversized journal field.");
            if (JsonSerializer.SerializeToUtf8Bytes(ReserveTransition(entry), JsonSerializerOptions.Web).Length > MaxEntryBytes)
                throw new ArgumentException("The change exceeds the 16 KiB journal-entry limit.");
        }
        var json = JsonSerializer.Serialize(journal, JsonSerializerOptions.Web);
        var reserved = journal with
        {
            Sequence = long.MaxValue,
            Entries = journal.Entries.Select(ReserveTransition).ToArray()
        };
        if (JsonSerializer.SerializeToUtf8Bytes(reserved, JsonSerializerOptions.Web).Length > MaxBytes)
            throw new StudioChangeConflictException("The change journal has reached its 256 KiB limit.");
        project.StudioChangeJournalJson = json;
    }

    private static StudioJournalEntry ReserveTransition(StudioJournalEntry entry) =>
        entry.Record.State == ChangeState.Proposed ? entry with
        {
            Record = entry.Record with
            {
                State = ChangeState.Applied,
                InversePayload = entry.Record.InversePayload ??
                    StudioChangeData.SerializeInverse(new(entry.Record.Diff[0].Before))
            },
            AppliedVersion = entry.BeforeVersion,
            AppliedSequence = long.MaxValue
        } : entry;

    private static bool IsValid(StudioJournalEntry? entry, string projectId, long sequence)
    {
        if (entry is not { Record: { } record, Request: { } request, BeforeVersion.Length: 64,
                Dependencies.Length: <= 128 } ||
            record.Id == Guid.Empty || record.ProjectId.ToString("D") != projectId ||
            record.Target is not { Type.Length: <= 20, Id.Length: > 0 and <= 80, Label.Length: <= 200 } ||
            record.Expected is null || request.Expected != record.Expected || record.Diff is not { Count: > 0 and <= 32 } ||
            !Enum.IsDefined(record.Risk) || !Enum.IsDefined(record.State) ||
            record.Diff.Any(diff => diff is not { Field.Length: > 0 and <= 80, After.Length: <= 600 } || diff.Before?.Length > 600) ||
            record.Impact is { } impact && (impact.OutdatedPanels is not { Length: <= 8 } ||
                impact.OutdatedPanels.Any(number => number is < 1 or > 8) || impact.ImagesToRegenerate is < 0 or > 200) ||
            record.InversePayload?.Length > 4096 || entry.AppliedVersion is { Length: not 64 } ||
            entry.AppliedSequence is <= 0 || entry.AppliedSequence > sequence ||
            entry.Dependencies.Any(key => key is not { Length: > 0 and <= 100 }) ||
            !ChangeKindRegistry.All.Any(kind => kind.Kind == record.Kind && kind.RequestType == request.GetType()))
            return false;
        return request switch
        {
            ScriptPanelUpdate edit => edit.Text is { Length: <= 600 } && Enum.IsDefined(edit.Field),
            ScriptDialogueUpdate edit => edit.Text is { Length: <= 600 } && edit.LineIndex is >= 0 and <= 9,
            VisualGuidanceUpdate edit => edit.Guidance is { Length: <= 600 } && Enum.IsDefined(edit.Field),
            CharacterUpdate edit => edit.Name is { Length: <= 200 } && edit.CharacterId is { Length: > 0 and <= 80 },
            CharacterAdd edit => edit.Name is { Length: > 0 and <= 200 },
            CharacterRemove edit => edit.CharacterId is { Length: > 0 and <= 80 },
            CharacterReferenceAdd edit => edit.CharacterId is { Length: > 0 and <= 80 } && edit.UploadId is { Length: > 0 and <= 80 },
            ScriptEditorialUpdate edit => Enum.IsDefined(edit.Action) && edit.SceneId != Guid.Empty &&
                edit.Suggestion is { Rationale.Length: <= 480, Edits.Count: > 0 and <= 32 } &&
                edit.Suggestion.Edits.All(item => item is { Text.Length: > 0 and <= 600 }),
            StoryboardLayoutUpdate edit => edit.Layout is "Standard" or "Storyline" or "Dynamic1" or "Dynamic2",
            BookChapterProseUpdate edit => edit.ChapterId is { Length: > 0 and <= 80 } &&
                edit.Before is { Length: > 0 and <= 600 } && edit.After is { Length: > 0 and <= 600 },
            BookChapterPlanUpdate edit => edit.ChapterId is { Length: > 0 and <= 80 } &&
                Enum.IsDefined(edit.Field) && edit.Text is { Length: > 0 and <= 600 },
            BookChapterCastUpdate edit => edit.ChapterId is { Length: > 0 and <= 80 } &&
                edit.CharacterIds is { Length: <= 6 } && edit.CharacterIds.Distinct(StringComparer.Ordinal).Count() == edit.CharacterIds.Length &&
                edit.CharacterIds.All(id => id is { Length: > 0 and <= 80 }),
            _ => false
        };
    }
}

public sealed class StudioChangeNotFoundException : Exception;
public sealed class StudioChangeConflictException(string message) : Exception(message);
