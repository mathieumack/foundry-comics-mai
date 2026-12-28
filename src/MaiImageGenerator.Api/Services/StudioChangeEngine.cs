using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed class StudioChangeEngine
{
    private readonly IStudioChangeJournalStore store;
    private readonly IReadOnlyDictionary<string, IChangeAdapter> adapters;

    public StudioChangeEngine(IStudioChangeJournalStore store, IEnumerable<IChangeAdapter> adapters)
    {
        this.store = store;
        this.adapters = adapters.ToDictionary(adapter => adapter.Kind, StringComparer.Ordinal);
        if (!ChangeKindRegistry.All.Select(kind => kind.Kind).Order(StringComparer.Ordinal)
                .SequenceEqual(this.adapters.Keys.Order(StringComparer.Ordinal)))
            throw new InvalidOperationException("Every registered change kind must have exactly one adapter and documented risk.");
    }

    public async Task<ChangeRecord> ProposeAsync(
        string ownerId, Guid projectId, ChangeRequest request, CancellationToken token, Guid? reservedId = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var definition = ChangeKindRegistry.All.SingleOrDefault(kind => kind.RequestType == request.GetType())
            ?? throw new ArgumentException("The change kind is unsupported.");
        var project = await FindAsync(ownerId, projectId, token);
        EnsureKind(project, definition.Kind);
        ValidateExpected(project, request);
        var journal = StudioChangeJournalStore.Read(project);
        if (reservedId is { } id && journal.Entries.SingleOrDefault(entry => entry.Record.Id == id) is { } retained)
        {
            if (System.Text.Json.JsonSerializer.Serialize(retained.Request, System.Text.Json.JsonSerializerOptions.Web) !=
                System.Text.Json.JsonSerializer.Serialize(request, System.Text.Json.JsonSerializerOptions.Web))
                throw new StudioChangeConflictException("This reserved change identity already has a different request.");
            return retained.Record;
        }
        if (journal.Entries.Count == StudioChangeJournalStore.MaxEntries)
            throw new StudioChangeConflictException("The change journal is full (64 changes). Retained history is never silently evicted.");
        if (!Matches(project, request.Expected))
            throw new StudioChangeConflictException("The requested revisions are stale. Reload before proposing a change.");
        var adapter = adapters[definition.Kind];
        var record = await adapter.BuildAsync(project, request, token);
        if (reservedId is { } changeId) record = record with { Id = changeId };
        var entry = new StudioJournalEntry(record, request, adapter.Dependencies(project, record),
            adapter.Version(project, record), null, null);
        StudioChangeJournalStore.Stage(project, journal with { Entries = journal.Entries.Append(entry).ToArray() });
        try
        {
            await store.SaveAsync(project, token);
            return record;
        }
        finally
        {
            store.Discard();
        }
    }

    public async Task<IReadOnlyList<ChangeRecord>> ListAsync(string ownerId, Guid projectId, CancellationToken token)
    {
        var project = await FindAsync(ownerId, projectId, token);
        return StudioChangeJournalStore.Read(project).Entries.Select(entry => entry.Record)
            .OrderByDescending(record => record.CreatedAt).ThenBy(record => record.Id).ToArray();
    }

    public async Task<ChangeRecord> ApplyAsync(string ownerId, Guid projectId, Guid changeId, CancellationToken token)
    {
        var project = await FindAsync(ownerId, projectId, token);
        var journal = StudioChangeJournalStore.Read(project);
        var entry = Find(journal, changeId);
        if (entry.Record.State == ChangeState.Applied)
            return entry.Record;
        if (entry.Record.State != ChangeState.Proposed)
            throw Conflict(entry);
        var adapter = adapters[entry.Record.Kind];
        if (!Matches(project, entry.Record.Expected) || !VersionMatches(adapter, project, entry.Record, entry.BeforeVersion))
            return await StaleAsync(project, journal, entry, token);

        var applied = entry with
        {
            Record = entry.Record with { State = ChangeState.Applied, InversePayload = adapter.Inverse(entry.Record) },
            AppliedSequence = checked(journal.Sequence + 1)
        };
        try
        {
            await store.CommitMutationAsync(project, () => adapter.ApplyAsync(project, applied.Record, token), () =>
            {
                applied = applied with
                {
                    AppliedVersion = adapter.Version(project, applied.Record),
                    Dependencies = entry.Dependencies.Concat(adapter.Dependencies(project, applied.Record))
                        .Distinct().Order(StringComparer.Ordinal).ToArray()
                };
                Stage(project, journal with { Sequence = applied.AppliedSequence!.Value }, applied);
            });
            return applied.Record;
        }
        catch (DbUpdateConcurrencyException)
        {
            // The losing single-document ETag write persisted neither mutation nor journal.
            // Reload to distinguish a successful duplicate from an unrelated winner.
            store.Discard();
            var current = await FindAsync(ownerId, projectId, token);
            var currentJournal = StudioChangeJournalStore.Read(current);
            var winner = Find(currentJournal, changeId);
            if (winner.Record.State == ChangeState.Applied)
                return winner.Record;
            if (winner.Record.State != ChangeState.Proposed)
                throw Conflict(winner);
            return await StaleAsync(current, currentJournal, winner, token);
        }
        finally
        {
            store.Discard();
        }
    }

    public async Task<ChangeRecord> RejectAsync(string ownerId, Guid projectId, Guid changeId, CancellationToken token)
    {
        var project = await FindAsync(ownerId, projectId, token);
        var journal = StudioChangeJournalStore.Read(project);
        var entry = Find(journal, changeId);
        if (entry.Record.State == ChangeState.Rejected)
            return entry.Record;
        if (entry.Record.State != ChangeState.Proposed)
            throw Conflict(entry);
        var rejected = entry with { Record = entry.Record with { State = ChangeState.Rejected } };
        Stage(project, journal, rejected);
        try
        {
            await store.SaveAsync(project, token);
            return rejected.Record;
        }
        finally
        {
            store.Discard();
        }
    }

    public async Task<ChangeRecord> UndoAsync(string ownerId, Guid projectId, Guid changeId, CancellationToken token)
    {
        var project = await FindAsync(ownerId, projectId, token);
        var journal = StudioChangeJournalStore.Read(project);
        var entry = Find(journal, changeId);
        if (entry.Record.State == ChangeState.Undone)
            return entry.Record;
        if (entry.Record.State != ChangeState.Applied)
            throw Conflict(entry);
        if (journal.Entries.Any(other => other.AppliedSequence > entry.AppliedSequence &&
                other.Dependencies.Intersect(entry.Dependencies, StringComparer.Ordinal).Any()))
            throw new StudioChangeConflictException("Undo refused: a newer applied change touched the same target or dependent work, even if it was later undone.");
        var adapter = adapters[entry.Record.Kind];
        if (!VersionMatches(adapter, project, entry.Record, entry.AppliedVersion))
            throw new StudioChangeConflictException("Undo refused: the target or dependent work changed outside this journal.");

        var undone = entry with { Record = entry.Record with { State = ChangeState.Undone } };
        try
        {
            await store.CommitMutationAsync(project, () => adapter.UndoAsync(project, entry.Record, token),
                () => Stage(project, journal, undone));
            return undone.Record;
        }
        finally
        {
            store.Discard();
        }
    }

    private async Task<ProjectDocument> FindAsync(string ownerId, Guid projectId, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
            throw new StudioChangeNotFoundException();
        var project = await store.FindAsync(ownerId, projectId, token);
        if (project is null || project.OwnerId != ownerId || project.Id != projectId.ToString("D"))
            throw new StudioChangeNotFoundException();
        if (project.DeletionRequestedAt is not null)
            throw new StudioChangeConflictException("Project deletion is pending.");
        if (BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow) ||
            BookImageGenerationLease.IsActive(project, DateTimeOffset.UtcNow))
            throw new StudioChangeConflictException("Wait for the active artwork operation to finish.");
        return project;
    }

    private async Task<ChangeRecord> StaleAsync(
        ProjectDocument project, StudioChangeJournal journal, StudioJournalEntry entry, CancellationToken token)
    {
        var stale = entry with { Record = entry.Record with { State = ChangeState.Stale } };
        Stage(project, journal, stale);
        try
        {
            await store.SaveAsync(project, token);
            return stale.Record;
        }
        finally
        {
            store.Discard();
        }
    }

    private static void Stage(ProjectDocument project, StudioChangeJournal journal, StudioJournalEntry replacement) =>
        StudioChangeJournalStore.Stage(project, journal with
        {
            Entries = journal.Entries.Select(entry => entry.Record.Id == replacement.Record.Id ? replacement : entry).ToArray()
        });

    private static StudioJournalEntry Find(StudioChangeJournal journal, Guid id) =>
        journal.Entries.SingleOrDefault(entry => entry.Record.Id == id) ?? throw new StudioChangeNotFoundException();

    private static StudioChangeConflictException Conflict(StudioJournalEntry entry) =>
        new($"The change is {entry.Record.State}; this transition is not allowed.");

    private static void EnsureKind(ProjectDocument project, string kind)
    {
        var comicKind = kind is "script.panel.update" or "script.dialogue.update" or "visual-guidance.update" or
            "script.editorial" or "storyboard.layout";
        var bookKind = kind.StartsWith("book.chapter.", StringComparison.Ordinal);
        var sharedCharacterKind = kind is "character.update" or "character.add" or "character.remove" or "character.reference.add";
        if (project.Type is not (ProjectType.Comic or ProjectType.Book) ||
            project.Type == ProjectType.Comic && bookKind ||
            project.Type == ProjectType.Book && (comicKind || !sharedCharacterKind && !bookKind))
            throw new StudioChangeNotFoundException();
    }

    private static void ValidateExpected(ProjectDocument project, ChangeRequest request)
    {
        if (request.Expected is not { } expected || expected.Script < 0 || expected.VisualBible < 0 ||
            expected.Storyboard < 0 || expected.BookPlan < 0)
            throw new ArgumentException("Expected revisions must be nonnegative.");
        var legacyBookRename = request is CharacterUpdate { PanelId: null } &&
            expected == new ExpectedRevisions(null, null, null, null);
        if (project.Type == ProjectType.Book &&
                (expected.Script is not null || expected.VisualBible is not null || expected.Storyboard is not null ||
                 expected.BookPlan is null && !legacyBookRename) ||
            project.Type == ProjectType.Comic && expected.BookPlan is not null)
            throw new ArgumentException("Book changes require the current BookPlan revision; comic revisions cannot target a book.");
        if (request is ScriptPanelUpdate or ScriptDialogueUpdate && expected.Script is null ||
            request is VisualGuidanceUpdate && expected.VisualBible is null ||
            request is CharacterUpdate { PanelId: not null } && expected.Script is null ||
            request is ScriptEditorialUpdate or StoryboardLayoutUpdate && expected.Script is null ||
            request is StoryboardLayoutUpdate && expected.Storyboard is null)
            throw new ArgumentException("A script or visual bible expected revision is required for this change kind.");
    }

    private static bool Matches(ProjectDocument project, ExpectedRevisions expected) =>
        (expected.Script is null || ComicScriptStorage.Matches(project, expected.Script.Value)) &&
        (expected.VisualBible is null || VisualBibleStorage.Read(project).Revision == expected.VisualBible) &&
        (expected.Storyboard is null || (ComicStoryboardService.Read(project)?.Draft?.Revision ?? 0) == expected.Storyboard) &&
        (expected.BookPlan is null || (project.BookPlan?.Revision ?? 0) == expected.BookPlan);

    private static bool VersionMatches(IChangeAdapter adapter, ProjectDocument project, ChangeRecord record, string? version)
    {
        try
        {
            return version is not null && adapter.Version(project, record) == version;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (StudioChangeConflictException)
        {
            return false;
        }
    }
}
