using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Services;

internal static class StudioRetouchData
{
    public static string Encode<T>(T value)
    {
        var json = JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
        if (json.Length > 4096)
            throw new ArgumentException("This change exceeds the retained Undo limit. Use a smaller edit.");
        return json;
    }

    public static T Decode<T>(ChangeRecord record) =>
        JsonSerializer.Deserialize<T>(record.InversePayload ?? throw new InvalidDataException("Missing change inverse."),
            JsonSerializerOptions.Web) ?? throw new InvalidDataException("Invalid change inverse.");

    public static string Version(ProjectDocument project, string id) => StudioChangeData.Hash(new
    {
        Character = project.Characters.SingleOrDefault(character => character.Id == id),
        project.ComicScriptJson,
        project.VisualBibleJson,
        project.ComicStoryboardJson,
        project.BookPlan
    });

    public static string[] Dependencies(ProjectDocument project, string id) =>
        new[] { $"character:{id}" }.Concat(ComicScriptStorage.Read(project)?.Scenes.SelectMany(scene => scene.Panels)
                .Select(panel => $"panel:{panel.Id:D}") ?? [])
            .Concat(project.BookPlan?.Chapters.Where(chapter => chapter.CharacterIds.Contains(id))
                .Select(chapter => $"book-chapter:{chapter.Id}") ?? [])
            .Append("storyboard").Append("visual-bible").ToArray();

    public static ProjectCharacter Character(ProjectDocument project, string id) =>
        ProjectService.FindCharacter(project, id) ?? throw new ArgumentException("Select a character from this project.");
}

public sealed class CharacterAddChangeAdapter(ProjectService projects) : IChangeAdapter
{
    public string Kind => "character.add";
    public Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token)
    {
        var name = StudioChangeData.Clean(((CharacterAdd)request).Name, StudioChangeData.MaxName);
        if (project.Characters.Count >= 32)
            throw new ArgumentException("The Studio supports at most 32 characters.");
        return Task.FromResult(StudioChangeData.Record(project, Kind, request,
            new("character", Guid.NewGuid().ToString("N"), name), [new("Name", null, name)]));
    }
    public string Inverse(ChangeRecord record) => "{}";
    public string Version(ProjectDocument project, ChangeRecord record) => StudioRetouchData.Version(project, record.Target.Id);
    public string[] Dependencies(ProjectDocument project, ChangeRecord record) => StudioRetouchData.Dependencies(project, record.Target.Id);
    public Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token)
    {
        if (project.Type == ProjectType.Book && project.BookPlan is { } plan)
            plan.Revision = checked(plan.Revision + 1);
        return projects.AddCharacterAsync(project, new(record.Diff[0].After), record.Target.Id, token);
    }
    public async Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token)
    {
        if (project.Type == ProjectType.Book && project.BookPlan is { } plan)
            plan.Revision = checked(plan.Revision + 1);
        if (!await projects.DeleteCharacterAsync(project, record.Target.Id, token))
            throw new StudioChangeConflictException("The added character no longer exists.");
    }
}

internal sealed record RemovedPanelCast(Guid PanelId, IReadOnlyList<ComicScriptCharacter> Characters,
    IReadOnlyList<ComicScriptLine>? Dialogue);
internal sealed record RemovedCharacter(ProjectCharacter Character, int Index, IReadOnlyList<RemovedPanelCast> Panels,
    IReadOnlyList<VisualBibleEntry> VisualEntries, IReadOnlyList<string>? BookChapters = null);

public sealed class CharacterRemoveChangeAdapter(ProjectService projects) : IChangeAdapter
{
    public string Kind => "character.remove";
    public Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token)
    {
        var character = StudioRetouchData.Character(project, ((CharacterRemove)request).CharacterId);
        var source = ComicScriptStorage.Read(project)?.Scenes.SelectMany(scene => scene.Panels).ToArray() ?? [];
        var panels = source
            .Where(panel => panel.Characters.Any(link => link.CharacterId == character.Id) ||
                panel.Dialogue?.Any(line => line.SpeakerId == character.Id) == true)
            .Select(panel => new RemovedPanelCast(panel.Id, panel.Characters, panel.Dialogue)).ToArray();
        var bookChapters = project.BookPlan?.Chapters.Where(chapter => chapter.CharacterIds.Contains(character.Id))
            .Select(chapter => chapter.Id).ToArray() ?? [];
        var inverse = new RemovedCharacter(character, project.Characters.IndexOf(character), panels,
            VisualBibleStorage.Read(project).Entries.Where(entry => entry.CharacterId == character.Id).ToArray(), bookChapters);
        var diff = new List<ChangeDiff> { new("Character", character.Name, "Removed") };
        foreach (var panel in source.Where(panel => panels.Any(saved => saved.PanelId == panel.Id)))
        {
            if (panel.Characters.Any(link => link.CharacterId == character.Id))
                diff.Add(new($"Panel.{panel.Order}.Cast", character.Name, "Removed from cast"));
            foreach (var line in panel.Dialogue?.Where(line => line.SpeakerId == character.Id) ?? [])
                diff.Add(new($"Panel.{panel.Order}.Dialogue.{line.Order}", line.Text, "Removed"));
        }
        foreach (var chapterId in bookChapters)
            diff.Add(new($"BookChapter.{chapterId}.Cast", character.Name, "Removed from cast"));
        var record = StudioChangeData.Record(project, Kind, request,
            new("character", character.Id, character.Name),
            diff, risk: ChangeRisk.Destructive);
        return Task.FromResult(record with { InversePayload = StudioRetouchData.Encode(inverse) });
    }
    public string Inverse(ChangeRecord record) => record.InversePayload!;
    public string Version(ProjectDocument project, ChangeRecord record) => StudioRetouchData.Version(project, record.Target.Id);
    public string[] Dependencies(ProjectDocument project, ChangeRecord record) => StudioRetouchData.Dependencies(project, record.Target.Id);

    public async Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token)
    {
        var inverse = StudioRetouchData.Decode<RemovedCharacter>(record);
        if (inverse.Panels.Count > 0)
        {
            var script = StudioChangeData.Script(project);
            foreach (var panel in script.Scenes.SelectMany(scene => scene.Panels))
            {
                panel.Characters.RemoveAll(link => link.CharacterId == record.Target.Id);
                panel.Dialogue?.RemoveAll(line => line.SpeakerId == record.Target.Id);
            }
            StudioChangeData.ValidateScript(project, script);
            project.ComicScriptJson = ComicScriptStorage.Serialize(script with { Revision = checked(script.Revision + 1) });
            project.ComicEditorialUndoJson = null;
        }
        var bible = VisualBibleStorage.Read(project);
        if (inverse.VisualEntries.Count > 0)
            project.VisualBibleJson = JsonSerializer.Serialize(bible with
            {
                Revision = checked(bible.Revision + 1),
                Entries = bible.Entries.Where(entry => entry.CharacterId != record.Target.Id).ToArray()
            }, JsonSerializerOptions.Web);
        if (inverse.BookChapters is { Count: > 0 } bookChapters && project.BookPlan is { } plan)
        {
            foreach (var chapter in plan.Chapters.Where(chapter => bookChapters.Contains(chapter.Id, StringComparer.Ordinal)))
                chapter.CharacterIds.RemoveAll(id => id == record.Target.Id);
            plan.Revision = checked(plan.Revision + 1);
        }
        if (!await projects.DeleteCharacterAsync(project, record.Target.Id, token))
            throw new StudioChangeConflictException("The character no longer exists.");
    }

    public Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token)
    {
        var inverse = StudioRetouchData.Decode<RemovedCharacter>(record);
        if (project.Characters.Any(character => character.Id == record.Target.Id))
            throw new StudioChangeConflictException("The character identity is already in use.");
        project.Characters.Insert(inverse.Index, inverse.Character);
        if (inverse.Panels.Count > 0)
        {
            var script = StudioChangeData.Script(project);
            foreach (var saved in inverse.Panels)
            {
                var panel = StudioChangeData.Panel(script, saved.PanelId);
                panel.Characters.Clear();
                panel.Characters.AddRange(saved.Characters);
                panel.Dialogue = saved.Dialogue?.ToList();
            }
            StudioChangeData.ValidateScript(project, script);
            project.ComicScriptJson = ComicScriptStorage.Serialize(script with { Revision = checked(script.Revision + 1) });
            project.ComicEditorialUndoJson = null;
        }
        if (inverse.VisualEntries.Count > 0)
        {
            var bible = VisualBibleStorage.Read(project);
            project.VisualBibleJson = JsonSerializer.Serialize(bible with
            {
                Revision = checked(bible.Revision + 1),
                Entries = bible.Entries.Concat(inverse.VisualEntries).ToArray()
            }, JsonSerializerOptions.Web);
        }
        if (inverse.BookChapters is { Count: > 0 } bookChapters && project.BookPlan is { } plan)
        {
            foreach (var chapter in plan.Chapters.Where(chapter => bookChapters.Contains(chapter.Id, StringComparer.Ordinal)))
                if (!chapter.CharacterIds.Contains(record.Target.Id, StringComparer.Ordinal))
                    chapter.CharacterIds.Add(record.Target.Id);
            plan.Revision = checked(plan.Revision + 1);
        }
        return projects.UpdateCharacterAsync(project, record.Target.Id, new(inverse.Character.Name), token);
    }
}

public sealed class CharacterReferenceChangeAdapter(ProjectService projects, IReferenceLookup references) : IChangeAdapter
{
    public string Kind => "character.reference.add";
    public async Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token)
    {
        var edit = (CharacterReferenceAdd)request;
        var character = StudioRetouchData.Character(project, edit.CharacterId);
        var upload = await FindAsync(project, edit.UploadId, token);
        if (character.References.Any(reference => reference.Id == upload.Id) || character.References.Count >= 8)
            throw new ArgumentException("Choose a new reference; a character can have at most eight Studio references.");
        return StudioChangeData.Record(project, Kind, request, new("character", character.Id, character.Name),
            [new("Reference", null, upload.Id)]);
    }
    public string Inverse(ChangeRecord record) => "{}";
    public string Version(ProjectDocument project, ChangeRecord record) => StudioRetouchData.Version(project, record.Target.Id);
    public string[] Dependencies(ProjectDocument project, ChangeRecord record) => StudioRetouchData.Dependencies(project, record.Target.Id);
    public async Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
        await projects.AddReferenceAsync(project, StudioRetouchData.Character(project, record.Target.Id),
            await FindAsync(project, record.Diff[0].After, token), token);
    public Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token)
    {
        var character = StudioRetouchData.Character(project, record.Target.Id);
        character.References.RemoveAll(reference => reference.Id == record.Diff[0].After);
        return projects.UpdateCharacterAsync(project, character.Id, new(character.Name), token);
    }
    private async Task<ReferenceDocument> FindAsync(ProjectDocument project, string id, CancellationToken token)
    {
        if (id is not { Length: > 0 and <= 80 } ||
            await references.GetAsync(project.OwnerId, id, token) is not { } upload ||
            !ReferenceService.IsEligibleVisualReference(upload, project.OwnerId, id))
            throw new ArgumentException("Select an available upload belonging to the authenticated author.");
        return upload;
    }
}

public sealed class ScriptEditorialChangeAdapter(ProjectService projects, IStudioChangeArtworkStore artwork) : IChangeAdapter
{
    public string Kind => "script.editorial";
    public async Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token)
    {
        var edit = (ScriptEditorialUpdate)request;
        var proposal = Proposal(project, edit);
        var (_, changes) = ComicEditorialService.Validate(project, proposal);
        var diffs = changes.Select(change => new ChangeDiff(
            $"{change.PanelId?.ToString("D") ?? "ending"}/{change.Field}/{change.LineOrder}",
            change.Before, change.After)).ToArray();
        var boards = await artwork.ReadAsync(project.OwnerId, project.Id, token);
        var ids = changes.Where(change => change.PanelId is not null).Select(change => change.PanelId!.Value).ToHashSet();
        var impact = StudioScriptImpact.Describe(boards, edit.SceneId, ids, proposal.Scope.ScriptRevision);
        return StudioChangeData.Record(project, Kind, request,
            new("scene", edit.SceneId.ToString("D"), $"Scene {StudioChangeData.Script(project).Scenes.Single(scene => scene.Id == edit.SceneId).Order}"),
            diffs, impact.Impact, impact.Unknown ? ChangeRisk.Large : ChangeRisk.Light);
    }
    public string Inverse(ChangeRecord record) => "{}";
    public string Version(ProjectDocument project, ChangeRecord record) =>
        StudioChangeData.Hash(new { project.ComicScriptJson, project.Characters, project.VisualBibleJson, project.ComicStoryboardJson });
    public string[] Dependencies(ProjectDocument project, ChangeRecord record) =>
        StudioRetouchData.Dependencies(project, "*").Append("script").ToArray();
    public Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) => SaveAsync(project, record, false, token);
    public Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) => SaveAsync(project, record, true, token);
    private Task SaveAsync(ProjectDocument project, ChangeRecord record, bool undo, CancellationToken token)
    {
        var script = StudioChangeData.Script(project);
        foreach (var diff in record.Diff)
        {
            var key = diff.Field.Split('/');
            var text = undo ? diff.Before : diff.After;
            if (key[0] == "ending") { script.Ending = text; continue; }
            var panel = StudioChangeData.Panel(script, Guid.Parse(key[0]));
            switch (key[1])
            {
                case "dialogue": panel.Dialogue!.Single(line => line.Order == int.Parse(key[2])).Text = text!; break;
                case "imagePrompt": panel.ImagePrompt = text; break;
                case "visibleAction": panel.VisibleAction = text; break;
                case "depictedInstant": panel.DepictedInstant = text; break;
                default: throw new InvalidDataException("Unsupported editorial field.");
            }
        }
        return projects.SaveComicScriptAsync(project, script, token);
    }
    private static ComicEditorialProposal Proposal(ProjectDocument project, ScriptEditorialUpdate edit) =>
        new(new(1, edit.Expected.Script!.Value, edit.Action, Guid.Parse(project.Id), edit.SceneId, edit.PanelId), edit.Suggestion);
}

internal static class StudioScriptImpact
{
    public static (ChangeImpact? Impact, bool Unknown) Describe(IReadOnlyList<GenerationDocument> boards,
        Guid sceneId, HashSet<Guid> panels, int revision) =>
        Describe(boards, panels.Select(id => (sceneId, id)).ToHashSet(), revision);

    public static (ChangeImpact? Impact, bool Unknown) Describe(IReadOnlyList<GenerationDocument> boards,
        HashSet<(Guid SceneId, Guid PanelId)> panels, int revision)
    {
        var reports = boards.Take(25).Select(board => ComicEditorialService.DescribeBoard(board, revision,
            panels)).OfType<ComicEditorialArtwork>().ToArray();
        if (boards.Count > 25 || reports.Any(report => report.Unknown)) return (null, true);
        var numbers = reports.SelectMany(report => report.Panels).Select(panel => panel.Number).Distinct().Order().ToArray();
        return (new(numbers, reports.Sum(report => report.Panels.Length)), false);
    }
}

public sealed class StoryboardLayoutChangeAdapter(ComicPacingService pacing) : IChangeAdapter
{
    public string Kind => "storyboard.layout";
    public Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token)
    {
        var edit = (StoryboardLayoutUpdate)request;
        var options = ComicPacingService.Derive(project, edit.Expected.Script!.Value, edit.Expected.Storyboard!.Value);
        var option = Select(options, edit.Layout);
        var draft = ComicStoryboardService.Read(project)!.Draft;
        if (draft is not null && JsonSerializer.Serialize(draft).Length > 3000)
            throw new ArgumentException("This storyboard exceeds the retained layout Undo limit.");
        var source = ComicStoryboardService.Read(project)!.SourcePanels;
        var numbers = source.ToDictionary(panel => panel.PanelId, panel => $"{panel.SceneOrder}:{panel.PanelOrder}");
        var omitted = source.Where(panel => !option.PanelIds.Contains(panel.PanelId)).Select(panel => numbers[panel.PanelId]).ToArray();
        return Task.FromResult(StudioChangeData.Record(project, Kind, request,
            new("storyboard", project.Id, "Storyboard"),
            [
                new("Layout", draft?.Template.ToString(), edit.Layout),
                new("Panel order", draft is null ? null : string.Join(", ", draft.Placements.OrderBy(panel => panel.Slot)
                    .Select(panel => numbers.GetValueOrDefault(panel.PanelId, panel.PanelId.ToString("D")))), string.Join(", ", option.PanelIds.Select(id => numbers[id]))),
                new("Omitted panels", draft is null ? null : string.Join(", ", draft.OmittedPanelIds.Select(id => numbers.GetValueOrDefault(id, id.ToString("D")))),
                    string.Join(", ", omitted))
            ],
            risk: ChangeRisk.Large));
    }
    public string Inverse(ChangeRecord record) => "{}";
    public string Version(ProjectDocument project, ChangeRecord record) =>
        StudioChangeData.Hash(new { project.ComicScriptJson, project.ComicStoryboardJson, project.ComicPacingUndoJson });
    public string[] Dependencies(ProjectDocument project, ChangeRecord record) =>
        StudioRetouchData.Dependencies(project, "*").Append("script").ToArray();
    public Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token)
    {
        var workspace = ComicStoryboardService.Read(project)!;
        var options = ComicPacingService.Derive(project, workspace.ScriptRevision, workspace.Draft?.Revision ?? 0);
        var option = Select(options, record.Diff[0].After);
        return pacing.ApplyAsync(project, new(new(options.ScriptRevision, options.StoryboardRevision, options.PreviewVersion),
            option, [], workspace.SourcePanels.Where(panel => !option.PanelIds.Contains(panel.PanelId))
                .Select(panel => panel.PanelId).ToArray()), token);
    }
    public Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token)
    {
        var workspace = ComicStoryboardService.Read(project)!;
        return pacing.UndoAsync(project,
            new(workspace.ScriptRevision, workspace.Draft!.Revision, workspace.PacingVersion!), token);
    }
    private static ComicPacingOption Select(ComicPacingOptions options, string layout) =>
        options.Options.FirstOrDefault(option => option.Template.ToString() == layout)
        ?? throw new ArgumentException("Choose an available saved-script pacing layout.");
}
