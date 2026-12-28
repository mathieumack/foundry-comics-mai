using System.Security.Cryptography;
using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed record ChangeKindDefinition(string Kind, ChangeRisk Risk, Type RequestType, string RiskReason);

public static class ChangeKindRegistry
{
    public static IReadOnlyList<ChangeKindDefinition> All { get; } =
    [
        new("script.panel.update", ChangeRisk.Light, typeof(ScriptPanelUpdate), "One reversible panel text field; never generates."),
        new("script.dialogue.update", ChangeRisk.Light, typeof(ScriptDialogueUpdate), "One reversible existing dialogue line; never generates."),
        new("visual-guidance.update", ChangeRisk.Light, typeof(VisualGuidanceUpdate), "One reversible guidance field; unknown artwork impact elevates risk to Large."),
        new("character.update", ChangeRisk.Light, typeof(CharacterUpdate), "One reversible name and optional cast link; unknown comic artwork impact elevates risk to Large; never generates."),
        new("character.add", ChangeRisk.Light, typeof(CharacterAdd), "One new character; never generates."),
        new("character.remove", ChangeRisk.Destructive, typeof(CharacterRemove), "Explicit confirmation removes the character and its script links; never deletes uploaded files."),
        new("character.reference.add", ChangeRisk.Light, typeof(CharacterReferenceAdd), "Link one owner-scoped upload, without analysing its pixels."),
        new("script.editorial", ChangeRisk.Light, typeof(ScriptEditorialUpdate), "Bounded, validated editorial text replacements; unknown artwork impact elevates risk."),
        new("storyboard.layout", ChangeRisk.Large, typeof(StoryboardLayoutUpdate), "Explicit author confirmation of layout and omitted panels; never generates."),
        new("book.chapter.prose", ChangeRisk.Light, typeof(BookChapterProseUpdate), "Both selected and replacement passages up to 160 characters are Light; longer replacements are Large and require author confirmation."),
        new("book.chapter.plan", ChangeRisk.Light, typeof(BookChapterPlanUpdate), "One reversible planning field in one saved chapter."),
        new("book.chapter.cast", ChangeRisk.Light, typeof(BookChapterCastUpdate), "Replace one chapter's links to known project characters.")
    ];
}

public sealed class BookChapterChangeAdapter(IBookStudioService books, string kind) : IChangeAdapter
{
    public string Kind => kind;

    public async Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token)
    {
        EnsureBook(project);
        if (request.GetType() != ChangeKindRegistry.All.Single(item => item.Kind == Kind).RequestType)
            throw new ArgumentException("The selected adapter cannot process this book chapter change.");
        var chapterId = request switch
        {
            BookChapterProseUpdate prose => prose.ChapterId,
            BookChapterPlanUpdate plan => plan.ChapterId,
            BookChapterCastUpdate cast => cast.ChapterId,
            _ => throw new ArgumentException("Unsupported book chapter change.")
        };
        var chapter = FindChapter(project, chapterId);
        if (project.BookPlan!.Status != GenerationStatus.Completed ||
            chapter.ProseStatus == GenerationStatus.Processing)
            throw new StudioChangeConflictException("Wait for book preparation and chapter writing to finish.");

        string field;
        string? before;
        string after;
        var risk = ChangeRisk.Light;
        switch (request)
        {
            case BookChapterProseUpdate edit:
                before = StudioChangeData.Clean(edit.Before, StudioChangeData.MaxText);
                after = StudioChangeData.Clean(edit.After, StudioChangeData.MaxText);
                if (before == after || chapter.Prose is null ||
                    chapter.Prose.Split(before, StringSplitOptions.None).Length != 2)
                    throw new ArgumentException("The selected passage must occur exactly once in the saved chapter.");
                var changedProse = chapter.Prose.Replace(before, after, StringComparison.Ordinal);
                if (changedProse.Split(after, StringSplitOptions.None).Length != 2)
                    throw new ArgumentException("The replacement must occur exactly once after the edit so Undo remains safe.");
                if (Math.Max(before.Length, after.Length) > 160) risk = ChangeRisk.Large;
                field = "Prose";
                break;
            case BookChapterPlanUpdate edit:
                if (!Enum.IsDefined(edit.Field)) throw new ArgumentException("Choose a supported chapter-plan field.");
                before = PlanValue(chapter, edit.Field);
                after = StudioChangeData.Clean(edit.Text, StudioChangeData.MaxText);
                field = edit.Field.ToString();
                break;
            case BookChapterCastUpdate edit:
                var ids = edit.CharacterIds;
                if (ids is not { Length: <= 6 } || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length ||
                    ids.Any(id => project.Characters.All(character => character.Id != id)))
                    throw new ArgumentException("Choose up to six distinct characters from this book.");
                before = JsonSerializer.Serialize(chapter.CharacterIds, JsonSerializerOptions.Web);
                after = JsonSerializer.Serialize(ids, JsonSerializerOptions.Web);
                if (after.Length > StudioChangeData.MaxText || before.Length > StudioChangeData.MaxText)
                    throw new ArgumentException("The chapter cast links exceed the supported change size.");
                field = "CharacterIds";
                break;
            default:
                throw new ArgumentException("Unsupported book chapter change.");
        }

        return StudioChangeData.Record(project, Kind, request,
            new("chapter", chapter.Id, $"Chapter {chapter.Number}: {chapter.Title}"),
            [new(field, before, after)], risk: risk);
    }

    public string Inverse(ChangeRecord record) => StudioChangeData.SerializeInverse(new(record.Diff[0].Before));

    public string Version(ProjectDocument project, ChangeRecord record)
    {
        var chapter = FindChapter(project, record.Target.Id);
        return StudioChangeData.Hash(new
        {
            chapter.Id, Value = CurrentValue(chapter, record.Diff[0].Field)
        });
    }

    public string[] Dependencies(ProjectDocument project, ChangeRecord record)
    {
        var chapter = FindChapter(project, record.Target.Id);
        return new[] { $"book-chapter:{chapter.Id}" }
            .Concat(chapter.CharacterIds.Select(id => $"character:{id}"))
            .Concat(record.Diff[0].Field == "CharacterIds"
                ? JsonSerializer.Deserialize<string[]>(record.Diff[0].After, JsonSerializerOptions.Web) ?? []
                : [])
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    public Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
        SaveAsync(project, record, record.Diff[0].After, token);

    public Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
        SaveAsync(project, record,
            StudioChangeData.ReadInverse(record).Text ?? throw new InvalidDataException("A chapter inverse requires text."), token);

    private async Task SaveAsync(ProjectDocument project, ChangeRecord record, string value, CancellationToken token)
    {
        EnsureBook(project);
        var chapters = project.BookPlan!.Chapters.OrderBy(item => item.Number).Select(item =>
        {
            var chapter = new BookChapterRequest(item.Id, item.Number, item.Title, item.Summary, item.CharacterEvents,
                item.Continuity, item.Prose, item.ImagePrompt, item.CharacterIds.ToArray());
            if (item.Id != record.Target.Id) return chapter;
            return record.Diff[0].Field switch
            {
                "Prose" => chapter with { Prose = ReplaceExact(chapter.Prose, record, value) },
                "Title" => chapter with { Title = value },
                "Summary" => chapter with { Summary = value },
                "CharacterEvents" => chapter with { CharacterEvents = value },
                "Continuity" => chapter with { Continuity = value },
                "CharacterIds" => chapter with
                {
                    CharacterIds = JsonSerializer.Deserialize<string[]>(value, JsonSerializerOptions.Web)
                        ?? throw new InvalidDataException("The saved chapter cast inverse is invalid.")
                },
                _ => throw new InvalidDataException("The saved chapter change field is invalid.")
            };
        }).ToArray();
        await books.UpdatePlanAsync(project, new(chapters), token);
    }

    private static string ReplaceExact(string? prose, ChangeRecord record, string replacement)
    {
        if (prose is null) throw new StudioChangeConflictException("The saved chapter prose is missing.");
        var expected = replacement == record.Diff[0].After ? record.Diff[0].Before : record.Diff[0].After;
        if (expected is null || prose.Split(expected, StringSplitOptions.None).Length != 2)
            throw new StudioChangeConflictException("The saved chapter passage changed.");
        return prose.Replace(expected, replacement, StringComparison.Ordinal);
    }

    private static string CurrentValue(BookChapter chapter, string field) => field switch
    {
        "Prose" => chapter.Prose ?? "",
        "Title" => chapter.Title,
        "Summary" => chapter.Summary,
        "CharacterEvents" => chapter.CharacterEvents,
        "Continuity" => chapter.Continuity,
        "CharacterIds" => JsonSerializer.Serialize(chapter.CharacterIds, JsonSerializerOptions.Web),
        _ => throw new ArgumentException("Choose a supported chapter field.")
    };

    private static string? PlanValue(BookChapter chapter, BookChapterPlanField field) => field switch
    {
        BookChapterPlanField.Title => chapter.Title,
        BookChapterPlanField.Summary => chapter.Summary,
        BookChapterPlanField.CharacterEvents => chapter.CharacterEvents,
        BookChapterPlanField.Continuity => chapter.Continuity,
        _ => throw new ArgumentException("Choose a supported chapter-plan field.")
    };

    private static BookChapter FindChapter(ProjectDocument project, string id) =>
        project.BookPlan?.Chapters.SingleOrDefault(chapter => chapter.Id == id)
            ?? throw new ArgumentException("Choose a chapter from the saved book.");

    private static void EnsureBook(ProjectDocument project)
    {
        if (project.Type != ProjectType.Book) throw new StudioChangeNotFoundException();
    }
}

public interface IChangeAdapter
{
    string Kind { get; }
    Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token);
    string Inverse(ChangeRecord record);
    string Version(ProjectDocument project, ChangeRecord record);
    string[] Dependencies(ProjectDocument project, ChangeRecord record);
    Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token);
    Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token);
}

internal sealed record ChangeInverse(string? Text, string? Name = null, bool? Linked = null, string? Position = null, int? CharacterIndex = null);

internal static class StudioChangeData
{
    public const int MaxText = 600;
    public const int MaxName = 200;

    public static string Clean(string? value, int maximum)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximum)
            throw new ArgumentException($"A nonblank value of at most {maximum} characters is required.");
        return value.Trim();
    }

    public static ComicScriptDraft Script(ProjectDocument project) =>
        ComicScriptStorage.Read(project) is { SchemaVersion: ComicScriptDraft.CurrentSchemaVersion } script
            ? script : throw new StudioChangeConflictException("A supported saved comic script is required.");

    public static ComicScriptPanel Panel(ComicScriptDraft script, Guid id) =>
        script.Scenes.SelectMany(scene => scene.Panels).SingleOrDefault(panel => panel.Id == id)
            ?? throw new ArgumentException("Select a panel from the saved script.");

    public static void ValidateScript(ProjectDocument project, ComicScriptDraft script)
    {
        if (ComicScriptValidator.FindError(script, project.Characters.Select(character => character.Id)) is { } error)
            throw new ArgumentException(error);
        _ = ComicScriptStorage.Serialize(script);
    }

    public static string Hash(object? value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web)));

    public static ChangeRecord Record(ProjectDocument project, string kind, ChangeRequest request,
        ChangeTarget target, IReadOnlyList<ChangeDiff> diff, ChangeImpact? impact = null, ChangeRisk risk = ChangeRisk.Light)
    {
        if (target.Id.Length > 80 || target.Label.Length > 200 ||
            diff.Count is < 1 or > 32 || diff.Any(item => item.Field.Length > 80 ||
                item.Before?.Length > MaxText || item.After.Length > MaxText))
            throw new ArgumentException("The target or existing value exceeds the supported change-field limits.");
        if (diff.All(item => item.Before == item.After))
            throw new ArgumentException("The change must modify a saved value.");
        return new(Guid.NewGuid(), Guid.Parse(project.Id), kind, risk, target, request.Expected, diff,
            impact, ChangeState.Proposed, DateTimeOffset.UtcNow, null);
    }

    public static ChangeInverse ReadInverse(ChangeRecord record) =>
        record.InversePayload is { Length: <= 4096 } json
            ? JsonSerializer.Deserialize<ChangeInverse>(json, JsonSerializerOptions.Web)
                ?? throw new InvalidDataException("The change inverse is invalid.")
            : throw new InvalidDataException("The change inverse is missing or too large.");

    public static string SerializeInverse(ChangeInverse inverse) =>
        JsonSerializer.Serialize(inverse, JsonSerializerOptions.Web);

    public static string[] PanelDependencies(ProjectDocument project, ComicScriptPanel panel) =>
        new[] { $"panel:{panel.Id:D}" }
            .Concat(panel.Characters.Select(character => $"character:{character.CharacterId}"))
            .Concat(panel.Dialogue?.Select(line => $"character:{line.SpeakerId}") ?? [])
            .Concat(VisualBibleStorage.Read(project).Entries
                .Where(entry => entry.CharacterId is null ||
                    panel.Characters.Any(character => character.CharacterId == entry.CharacterId))
                .Select(entry => $"visual:{entry.Id:D}"))
            .Distinct().Order(StringComparer.Ordinal).ToArray();

    public static object PanelVersion(ProjectDocument project, ComicScriptPanel panel) => new
    {
        Panel = panel,
        Characters = project.Characters.Where(character =>
            panel.Characters.Any(link => link.CharacterId == character.Id) ||
            panel.Dialogue?.Any(line => line.SpeakerId == character.Id) == true).ToArray(),
        Visual = VisualBibleStorage.Read(project).Entries.Where(entry => entry.CharacterId is null ||
            panel.Characters.Any(character => character.CharacterId == entry.CharacterId)).ToArray(),
        project.ComicStoryboardJson
    };

    public static string? Text(ComicScriptPanel panel, PanelTextField field) => field switch
    {
        PanelTextField.DepictedInstant => panel.DepictedInstant,
        PanelTextField.VisibleAction => panel.VisibleAction,
        PanelTextField.Framing => panel.Framing,
        PanelTextField.ReaderTakeaway => panel.ReaderTakeaway,
        _ => throw new ArgumentException("Choose a supported panel text field.")
    };

    public static void SetText(ComicScriptPanel panel, PanelTextField field, string? text)
    {
        switch (field)
        {
            case PanelTextField.DepictedInstant: panel.DepictedInstant = text; break;
            case PanelTextField.VisibleAction: panel.VisibleAction = text; break;
            case PanelTextField.Framing: panel.Framing = text; break;
            case PanelTextField.ReaderTakeaway: panel.ReaderTakeaway = text; break;
            default: throw new ArgumentException("Choose a supported panel text field.");
        }
    }
}

public sealed class ScriptPanelChangeAdapter(ProjectService projects, IStudioChangeArtworkStore artwork) : IChangeAdapter
{
    public string Kind => "script.panel.update";

    public async Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token)
    {
        var edit = (ScriptPanelUpdate)request;
        var script = StudioChangeData.Script(project);
        var panel = StudioChangeData.Panel(script, edit.PanelId);
        var before = StudioChangeData.Text(panel, edit.Field);
        var after = StudioChangeData.Clean(edit.Text, StudioChangeData.MaxText);
        StudioChangeData.SetText(panel, edit.Field, after);
        StudioChangeData.ValidateScript(project, script);
        var scene = script.Scenes.Single(scene => scene.Panels.Any(item => item.Id == panel.Id));
        var impact = StudioScriptImpact.Describe(await artwork.ReadAsync(project.OwnerId, project.Id, token),
            scene.Id, [panel.Id], script.Revision);
        return StudioChangeData.Record(project, Kind, request,
            new("panel", panel.Id.ToString("D"), $"Panel {panel.Order}"),
            [new(edit.Field.ToString(), before, after)], impact.Impact, impact.Unknown ? ChangeRisk.Large : ChangeRisk.Light);
    }

    public string Inverse(ChangeRecord record) => StudioChangeData.SerializeInverse(new(record.Diff[0].Before));
    public string Version(ProjectDocument project, ChangeRecord record) =>
        StudioChangeData.Hash(StudioChangeData.PanelVersion(project, StudioChangeData.Panel(StudioChangeData.Script(project), Guid.Parse(record.Target.Id))));
    public string[] Dependencies(ProjectDocument project, ChangeRecord record) =>
        StudioChangeData.PanelDependencies(project, StudioChangeData.Panel(StudioChangeData.Script(project), Guid.Parse(record.Target.Id)));
    public Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
        SaveAsync(project, record, record.Diff[0].After, token);
    public Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
        SaveAsync(project, record, StudioChangeData.ReadInverse(record).Text, token);

    private Task SaveAsync(ProjectDocument project, ChangeRecord record, string? text, CancellationToken token)
    {
        var script = StudioChangeData.Script(project);
        StudioChangeData.SetText(StudioChangeData.Panel(script, Guid.Parse(record.Target.Id)),
            Enum.Parse<PanelTextField>(record.Diff[0].Field), text);
        return projects.SaveComicScriptAsync(project, script, token);
    }
}

public sealed class ScriptDialogueChangeAdapter(ProjectService projects, IStudioChangeArtworkStore artwork) : IChangeAdapter
{
    public string Kind => "script.dialogue.update";

    public async Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token)
    {
        var edit = (ScriptDialogueUpdate)request;
        var script = StudioChangeData.Script(project);
        var panel = StudioChangeData.Panel(script, edit.PanelId);
        if (edit.LineIndex is < 0 or > 9 || panel.Dialogue is null || edit.LineIndex >= panel.Dialogue.Count)
            throw new ArgumentException("Select an existing dialogue line (index 0 to 9).");
        var line = panel.Dialogue[edit.LineIndex];
        var before = line.Text;
        line.Text = StudioChangeData.Clean(edit.Text, StudioChangeData.MaxText);
        StudioChangeData.ValidateScript(project, script);
        var scene = script.Scenes.Single(scene => scene.Panels.Any(item => item.Id == panel.Id));
        var impact = StudioScriptImpact.Describe(await artwork.ReadAsync(project.OwnerId, project.Id, token),
            scene.Id, [panel.Id], script.Revision);
        return StudioChangeData.Record(project, Kind, request,
            new("panel", panel.Id.ToString("D"), $"Panel {panel.Order}"),
            [new($"Dialogue.{edit.LineIndex}", before, line.Text)], impact.Impact, impact.Unknown ? ChangeRisk.Large : ChangeRisk.Light);
    }

    public string Inverse(ChangeRecord record) => StudioChangeData.SerializeInverse(new(record.Diff[0].Before));
    public string Version(ProjectDocument project, ChangeRecord record) =>
        StudioChangeData.Hash(StudioChangeData.PanelVersion(project, StudioChangeData.Panel(StudioChangeData.Script(project), Guid.Parse(record.Target.Id))));
    public string[] Dependencies(ProjectDocument project, ChangeRecord record) =>
        StudioChangeData.PanelDependencies(project, StudioChangeData.Panel(StudioChangeData.Script(project), Guid.Parse(record.Target.Id)));
    public Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
        SaveAsync(project, record, record.Diff[0].After, token);
    public Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
        SaveAsync(project, record, StudioChangeData.ReadInverse(record).Text
            ?? throw new InvalidDataException("A dialogue inverse requires text."), token);

    private Task SaveAsync(ProjectDocument project, ChangeRecord record, string text, CancellationToken token)
    {
        var script = StudioChangeData.Script(project);
        var panel = StudioChangeData.Panel(script, Guid.Parse(record.Target.Id));
        var index = int.Parse(record.Diff[0].Field["Dialogue.".Length..], System.Globalization.CultureInfo.InvariantCulture);
        if (panel.Dialogue is null || index >= panel.Dialogue.Count)
            throw new StudioChangeConflictException("The dialogue target no longer exists.");
        panel.Dialogue[index].Text = text;
        return projects.SaveComicScriptAsync(project, script, token);
    }
}

public sealed class VisualGuidanceChangeAdapter(
    VisualBibleService bibleService, VisualBibleImpactService impactService, IStudioChangeArtworkStore artwork) : IChangeAdapter
{
    public string Kind => "visual-guidance.update";

    public async Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token)
    {
        var edit = (VisualGuidanceUpdate)request;
        var bible = VisualBibleStorage.Read(project);
        if (!Enum.IsDefined(edit.Field))
            throw new ArgumentException("Choose guidance, outfit or expression.");
        if (edit.EntryId == Guid.Empty && edit.CharacterId is { } characterId)
        {
            if (edit.Field != VisualGuidanceField.Guidance)
                throw new ArgumentException("Create written character guidance before editing its outfit or expression.");
            var character = StudioRetouchData.Character(project, characterId);
            if (bible.Entries.Count >= VisualBible.MaxEntries)
                throw new ArgumentException("The visual bible is full (32 entries).");
            if (bible.Entries.Any(item => item.CharacterId == characterId))
                throw new ArgumentException("Choose the existing character guidance entry.");
            var boardsForCharacter = await artwork.ReadAsync(project.OwnerId, project.Id, token);
            return StudioChangeData.Record(project, Kind, request, new("character-look", character.Id, character.Name),
                [new("Guidance", null, StudioChangeData.Clean(edit.Guidance, VisualBible.MaxGuideLength))],
                boardsForCharacter.Count == 0 ? new([], 0) : null,
                boardsForCharacter.Count == 0 ? ChangeRisk.Light : ChangeRisk.Large);
        }
        var entry = Entry(bible, edit.EntryId);
        if (edit.Field != VisualGuidanceField.Guidance && entry.Kind != VisualBibleKind.Character)
            throw new ArgumentException("Outfit and expression require character guidance.");
        var after = StudioChangeData.Clean(edit.Guidance,
            edit.Field == VisualGuidanceField.Guidance ? VisualBible.MaxGuideLength : VisualBible.MaxDetailLength);
        var before = edit.Field switch
        {
            VisualGuidanceField.Guidance => entry.Guidance,
            VisualGuidanceField.Outfit => entry.Outfit,
            _ => entry.Expression
        };
        var updated = edit.Field switch
        {
            VisualGuidanceField.Guidance => entry with { Guidance = after },
            VisualGuidanceField.Outfit => entry with { Outfit = after },
            _ => entry with { Expression = after }
        };
        var preview = new ProjectDocument
        {
            Id = project.Id, OwnerId = project.OwnerId, Type = project.Type, Characters = project.Characters,
            VisualBibleJson = JsonSerializer.Serialize(bible with
            {
                Entries = bible.Entries.Select(item => item.Id == entry.Id
                    ? updated with { Version = checked(item.Version + 1) } : item).ToArray()
            }, JsonSerializerOptions.Web)
        };
        var boards = await artwork.ReadAsync(project.OwnerId, project.Id, token);
        var panels = new HashSet<int>();
        var images = 0;
        var unknown = boards.Count > 25;
        if (!unknown)
        {
            foreach (var board in boards)
            {
                var report = await impactService.CompareAsync(project.OwnerId, preview, board, token);
                if (report is null || report.Panels.Any(panel => panel.HasUnknownProvenance))
                    unknown = true;
                foreach (var panel in report?.Panels.Where(panel => panel.Changes.Count > 0) ?? [])
                {
                    panels.Add(panel.Number);
                    images++;
                }
            }
        }
        return StudioChangeData.Record(project, Kind, request,
            new("visual", entry.Id.ToString("D"), entry.Name ??
                project.Characters.Single(character => character.Id == entry.CharacterId).Name),
            [new(edit.Field.ToString(), before, after)], unknown ? null : new(panels.Order().ToArray(), images),
            unknown ? ChangeRisk.Large : ChangeRisk.Light);
    }

    public string Inverse(ChangeRecord record) => StudioChangeData.SerializeInverse(new(record.Diff[0].Before));
    public string[] Dependencies(ProjectDocument project, ChangeRecord record)
    {
        if (record.Target.Type == "character-look")
            return StudioRetouchData.Dependencies(project, record.Target.Id);
        var entry = Entry(VisualBibleStorage.Read(project), Guid.Parse(record.Target.Id));
        return new[] { $"visual:{entry.Id:D}" }
            .Concat(entry.CharacterId is { } id ? new[] { $"character:{id}" } : [])
            .Concat(ComicScriptStorage.Read(project)?.Scenes.SelectMany(scene => scene.Panels)
                .Where(panel => entry.CharacterId is null || panel.Characters.Any(character => character.CharacterId == entry.CharacterId))
                .Select(panel => $"panel:{panel.Id:D}") ?? []).Distinct().Order(StringComparer.Ordinal).ToArray();
    }

    public string Version(ProjectDocument project, ChangeRecord record)
    {
        if (record.Target.Type == "character-look")
            return StudioRetouchData.Version(project, record.Target.Id);
        var entry = Entry(VisualBibleStorage.Read(project), Guid.Parse(record.Target.Id));
        return StudioChangeData.Hash(new
        {
            Entry = entry,
            Characters = project.Characters.Where(character => entry.CharacterId is null || character.Id == entry.CharacterId).ToArray(),
            Panels = ComicScriptStorage.Read(project)?.Scenes.SelectMany(scene => scene.Panels)
                .Where(panel => entry.CharacterId is null || panel.Characters.Any(character => character.CharacterId == entry.CharacterId)).ToArray(),
            project.ComicStoryboardJson
        });
    }

    public Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
        SaveAsync(project, record, record.Diff[0].After, token);
    public Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
        SaveAsync(project, record, StudioChangeData.ReadInverse(record).Text, token);

    private Task SaveAsync(ProjectDocument project, ChangeRecord record, string? guidance, CancellationToken token)
    {
        var bible = VisualBibleStorage.Read(project);
        if (record.Target.Type == "character-look")
        {
            var edits = bible.Entries.Where(entry => entry.CharacterId != record.Target.Id)
                .Select(entry => new VisualBibleEntryEdit(entry.Id, entry.Kind, entry.CharacterId, entry.Name, entry.Guidance,
                    entry.Outfit, entry.Expression, entry.References.Select(reference => reference.Id).ToArray())).ToList();
            if (guidance is not null)
                edits.Add(new(null, VisualBibleKind.Character, record.Target.Id, null, guidance, null, null, []));
            return bibleService.SaveAsync(project.OwnerId, project, new(bible.SchemaVersion, bible.Revision, edits), token);
        }
        var field = Enum.Parse<VisualGuidanceField>(record.Diff[0].Field);
        if (guidance is null && field == VisualGuidanceField.Guidance)
            throw new InvalidDataException("An existing guidance inverse requires text.");
        var id = Guid.Parse(record.Target.Id);
        _ = Entry(bible, id);
        var entries = bible.Entries.Select(entry => new VisualBibleEntryEdit(entry.Id, entry.Kind, entry.CharacterId,
            entry.Name, entry.Id == id && field == VisualGuidanceField.Guidance ? guidance! : entry.Guidance,
            entry.Id == id && field == VisualGuidanceField.Outfit ? guidance : entry.Outfit,
            entry.Id == id && field == VisualGuidanceField.Expression ? guidance : entry.Expression,
            entry.References.Select(reference => reference.Id).ToArray())).ToArray();
        return bibleService.SaveAsync(project.OwnerId, project, new(bible.SchemaVersion, bible.Revision, entries), token);
    }

    private static VisualBibleEntry Entry(VisualBible bible, Guid id) =>
        bible.Entries.SingleOrDefault(entry => entry.Id == id)
            ?? throw new ArgumentException("Select an existing visual guidance entry.");
}

public sealed class CharacterChangeAdapter(ProjectService projects, IStudioChangeArtworkStore artwork) : IChangeAdapter
{
    public string Kind => "character.update";

    public async Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token)
    {
        var edit = (CharacterUpdate)request;
        if (edit.CharacterId is not { Length: > 0 and <= 80 } || (edit.PanelId is null) != (edit.Linked is null))
            throw new ArgumentException("Choose an existing character; a cast link requires both panelId and linked.");
        var character = Character(project, edit.CharacterId);
        var name = StudioChangeData.Clean(edit.Name, StudioChangeData.MaxName);
        var diff = new List<ChangeDiff> { new("Name", character.Name, name) };
        string? position = null;
        int? characterIndex = null;
        var castChanged = false;
        var script = project.Type == ProjectType.Comic ? ComicScriptStorage.Read(project) : null;
        if (edit.PanelId is { } panelId)
        {
            if (project.Type != ProjectType.Comic)
                throw new ArgumentException("Panel cast links require a comic.");
            script = StudioChangeData.Script(project);
            var panel = StudioChangeData.Panel(script, panelId);
            var linked = panel.Characters.Any(link => link.CharacterId == character.Id);
            castChanged = linked != edit.Linked!.Value;
            position = panel.Characters.SingleOrDefault(link => link.CharacterId == character.Id)?.Position;
            characterIndex = linked ? panel.Characters.FindIndex(link => link.CharacterId == character.Id) : null;
            if (position?.Length > StudioChangeData.MaxText)
                throw new ArgumentException("The existing cast position exceeds the supported 600-character limit.");
            diff.Add(new($"Panel.{panelId:D}", linked.ToString(), edit.Linked!.Value.ToString()));
            SetLink(panel, character.Id, edit.Linked.Value);
            StudioChangeData.ValidateScript(project, script);
        }
        (ChangeImpact? Impact, bool Unknown) impact = (null, false);
        if (project.Type == ProjectType.Comic)
        {
            var boards = await artwork.ReadAsync(project.OwnerId, project.Id, token);
            var affected = script?.Scenes.SelectMany(scene => scene.Panels.Where(panel =>
                    castChanged && panel.Id == edit.PanelId || name != character.Name &&
                        (panel.Characters.Any(link => link.CharacterId == character.Id) ||
                            panel.Dialogue?.Any(line => line.SpeakerId == character.Id) == true))
                .Select(panel => (scene.Id, panel.Id))).ToHashSet() ?? [];
            impact = script is null
                ? (boards.Count == 0 ? new ChangeImpact([], 0) : null, boards.Count > 0)
                : StudioScriptImpact.Describe(boards, affected, script.Revision);
        }
        var record = StudioChangeData.Record(project, Kind, request,
            new("character", character.Id, character.Name), diff, impact.Impact,
            impact.Unknown ? ChangeRisk.Large : ChangeRisk.Light);
        return record with
        {
            InversePayload = StudioChangeData.SerializeInverse(new(null, character.Name,
                diff.Count == 2 ? bool.Parse(diff[1].Before!) : null, position, characterIndex))
        };
    }

    public string Inverse(ChangeRecord record) => record.InversePayload
        ?? throw new InvalidDataException("The character inverse is missing.");

    public string[] Dependencies(ProjectDocument project, ChangeRecord record) =>
        new[] { $"character:{record.Target.Id}" }
            .Concat(ComicScriptStorage.Read(project)?.Scenes.SelectMany(scene => scene.Panels)
                .Where(panel => panel.Characters.Any(link => link.CharacterId == record.Target.Id) ||
                    panel.Dialogue?.Any(line => line.SpeakerId == record.Target.Id) == true)
                .Select(panel => $"panel:{panel.Id:D}") ?? [])
            .Concat(record.Diff.Count == 2 ? new[] { $"panel:{record.Diff[1].Field["Panel.".Length..]}" } : [])
            .Concat(VisualBibleStorage.Read(project).Entries.Where(entry => entry.CharacterId == record.Target.Id)
                .Select(entry => $"visual:{entry.Id:D}")).Distinct().Order(StringComparer.Ordinal).ToArray();

    public string Version(ProjectDocument project, ChangeRecord record) => StudioChangeData.Hash(new
    {
        Character = Character(project, record.Target.Id),
        Panels = ComicScriptStorage.Read(project)?.Scenes.SelectMany(scene => scene.Panels)
            .Where(panel => panel.Characters.Any(link => link.CharacterId == record.Target.Id) ||
                panel.Dialogue?.Any(line => line.SpeakerId == record.Target.Id) == true ||
                record.Diff.Count == 2 && record.Diff[1].Field == $"Panel.{panel.Id:D}").ToArray(),
        Visual = VisualBibleStorage.Read(project).Entries.Where(entry => entry.CharacterId == record.Target.Id).ToArray(),
        Chapters = project.BookPlan?.Chapters.Where(chapter => chapter.CharacterIds.Contains(record.Target.Id)).ToArray(),
        project.ComicStoryboardJson
    });

    public Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
        SaveAsync(project, record, record.Diff[0].After,
            record.Diff.Count == 2 ? bool.Parse(record.Diff[1].After) : null, null, null, token);
    public Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token)
    {
        var inverse = StudioChangeData.ReadInverse(record);
        return SaveAsync(project, record, inverse.Name
            ?? throw new InvalidDataException("A character inverse requires a name."), inverse.Linked, inverse.Position, inverse.CharacterIndex, token);
    }

    private Task SaveAsync(ProjectDocument project, ChangeRecord record, string name, bool? linked, string? position, int? characterIndex, CancellationToken token)
    {
        if (linked is { } link)
        {
            var script = StudioChangeData.Script(project);
            var panelId = Guid.Parse(record.Diff[1].Field["Panel.".Length..]);
            var panel = StudioChangeData.Panel(script, panelId);
            SetLink(panel, record.Target.Id, link);
            if (link && position is not null)
                panel.Characters.Single(character => character.CharacterId == record.Target.Id).Position = position;
            if (link && characterIndex is { } index)
            {
                var restored = panel.Characters.Single(character => character.CharacterId == record.Target.Id);
                panel.Characters.Remove(restored);
                if (index < 0 || index > panel.Characters.Count)
                    throw new InvalidDataException("The saved cast-link order is invalid.");
                panel.Characters.Insert(index, restored);
            }
            ProjectService.EnsureComicScriptRevision(project, script.Revision);
            StudioChangeData.ValidateScript(project, script);
            project.ComicScriptJson = ComicScriptStorage.Serialize(script with { Revision = checked(script.Revision + 1) });
            project.ComicEditorialUndoJson = null;
        }
        if (project.Type == ProjectType.Book && record.Diff[0].Before != name && project.BookPlan is { } bookPlan)
            bookPlan.Revision = checked(bookPlan.Revision + 1);
        return projects.UpdateCharacterAsync(project, record.Target.Id, new(name), token);
    }

    private static ProjectCharacter Character(ProjectDocument project, string id) =>
        ProjectService.FindCharacter(project, id) ?? throw new ArgumentException("Select a character from this project.");

    private static void SetLink(ComicScriptPanel panel, string id, bool linked)
    {
        if (linked && panel.Characters.All(character => character.CharacterId != id))
            panel.Characters.Add(new() { CharacterId = id });
        if (!linked)
            panel.Characters.RemoveAll(character => character.CharacterId == id);
    }
}
