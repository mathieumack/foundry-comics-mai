using System.Text.Json;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Services;

public sealed class StudioRetouchService(StudioChangeEngine engine, IReferenceLookup references, ComicScriptReviewService reviews)
{
    public static bool IsChange(string? name) => name is "propose_panel_edit" or "propose_dialogue_edit" or
        "propose_editorial_change" or "propose_character_look" or "propose_character_change" or
        "attach_reference" or "propose_layout_change" or "propose_chapter_edit" or
        "propose_chapter_plan" or "propose_chapter_cast";

    public async Task ValidateUploadAsync(StudioSessionContext context, string? id, CancellationToken token)
    {
        if (id is null) return;
        if (await references.GetAsync(context.OwnerId, id, token) is not { } upload ||
            !ReferenceService.IsEligibleVisualReference(upload, context.OwnerId, id))
            throw new StudioNotFoundException();
    }

    public object Review(StudioSessionContext context, ProjectDocument project)
    {
        context.EnsureProject(project);
        var review = reviews.ReadCurrent(project, null);
        return new { review, requiresAuthorAction = review is null };
    }

    public async Task<ChangeRecord> ProposeAsync(StudioSessionContext context, ProjectDocument project,
        StudioEnvelope envelope, Guid reservedId, string? uploadId, CancellationToken token)
    {
        context.EnsureProject(project);
        var a = envelope.Arguments;
        string Text(string name) => a.GetProperty(name).GetString()!;
        Guid Id(string name) => Guid.TryParse(Text(name), out var id) && id != Guid.Empty
            ? id : throw new ArgumentException("Choose a known saved target ID.");
        var script = ComicScriptStorage.Read(project);
        var expected = project.Type == ProjectType.Book
            ? new ExpectedRevisions(null, null, null, project.BookPlan?.Revision ?? 0)
            : new ExpectedRevisions(script?.Revision, VisualBibleStorage.Read(project).Revision,
                ComicStoryboardService.Read(project)?.Draft?.Revision ?? 0, null);
        ChangeRequest request = envelope.Name switch
        {
            "propose_panel_edit" => new ScriptPanelUpdate(expected, Id("panelId"), Text("field") switch
            {
                "instant" => PanelTextField.DepictedInstant,
                "action" => PanelTextField.VisibleAction,
                "framing" => PanelTextField.Framing,
                "caption" => PanelTextField.ReaderTakeaway,
                _ => throw new StudioProtocolException()
            }, Text("guidance")),
            "propose_dialogue_edit" => new ScriptDialogueUpdate(expected, Id("panelId"),
                a.GetProperty("lineIndex").GetInt32(), Text("guidance")),
            "propose_character_look" => Look(),
            "propose_character_change" => Character(),
            "attach_reference" when uploadId is not null && Text("uploadId") == uploadId =>
                new CharacterReferenceAdd(expected, Text("characterId"), uploadId),
            "attach_reference" => throw new ArgumentException("Attach the selected upload through the composer first."),
            "propose_layout_change" => new StoryboardLayoutUpdate(expected, Text("layout")),
            "propose_chapter_edit" when project.Type == ProjectType.Book =>
                new BookChapterProseUpdate(expected, Text("chapterId"), Text("before"), Text("after")),
            "propose_chapter_plan" when project.Type == ProjectType.Book =>
                new BookChapterPlanUpdate(expected, Text("chapterId"), Enum.Parse<BookChapterPlanField>(
                    Text("field"), ignoreCase: true), Text("text")),
            "propose_chapter_cast" when project.Type == ProjectType.Book =>
                new BookChapterCastUpdate(expected, Text("chapterId"),
                    a.GetProperty("characterIds").EnumerateArray().Select(id => id.GetString()!).ToArray()),
            "propose_editorial_change" => new ScriptEditorialUpdate(expected, Id("sceneId"),
                Enum.Parse<ComicEditorialAction>(Text("action")),
                a.GetProperty("panelId").ValueKind == JsonValueKind.Null ? null : Id("panelId"),
                new(Text("rationale"), a.GetProperty("edits").EnumerateArray().Select(edit =>
                    new ComicEditorialEdit(edit.GetProperty("panelId").ValueKind == JsonValueKind.Null ? null :
                        Guid.TryParse(edit.GetProperty("panelId").GetString(), out var id) && id != Guid.Empty ? id :
                            throw new ArgumentException("Choose a known editorial panel ID."),
                        edit.GetProperty("lineOrder").ValueKind == JsonValueKind.Null ? null : edit.GetProperty("lineOrder").GetInt32(),
                        edit.GetProperty("text").GetString()!)).ToArray())),
            _ => throw new StudioProtocolException()
        };
        var change = await engine.ProposeAsync(context.OwnerId, context.ProjectId, request, token, reservedId);
        // This is the only automatic application path. Paid/large/destructive/unknown-impact changes stay Proposed.
        return change.State == ChangeState.Proposed && ChangePolicy.Decide(change) == ChangeDecision.ApplyWithUndo
            ? await engine.ApplyAsync(context.OwnerId, context.ProjectId, change.Id, token) : change;

        ChangeRequest Look()
        {
            var character = StudioRetouchData.Character(project, Text("characterId"));
            var entry = VisualBibleStorage.Read(project).Entries.SingleOrDefault(item =>
                item.Kind == VisualBibleKind.Character && item.CharacterId == character.Id);
            return new VisualGuidanceUpdate(expected, entry?.Id ?? Guid.Empty, Text("guidance"), character.Id,
                !a.TryGetProperty("field", out var field) ? VisualGuidanceField.Guidance :
                    field.GetString() == "outfit" ? VisualGuidanceField.Outfit : VisualGuidanceField.Expression);
        }

        ChangeRequest Character() => Text("operation") switch
        {
            "add" => new CharacterAdd(expected, Text("name")),
            "remove" => new CharacterRemove(expected, Text("characterId")),
            "rename" => new CharacterUpdate(expected, Text("characterId"), Text("name")),
            "link" when project.Type == ProjectType.Book && a.TryGetProperty("chapterId", out var chapterId) =>
                LinkChapter(Text("characterId"), chapterId.GetString()!, a.GetProperty("linked").GetBoolean()),
            "link" => new CharacterUpdate(expected, Text("characterId"),
                StudioRetouchData.Character(project, Text("characterId")).Name, Id("panelId"), a.GetProperty("linked").GetBoolean()),
            _ => throw new StudioProtocolException()
        };

        ChangeRequest LinkChapter(string characterId, string chapterId, bool linked)
        {
            var chapter = project.BookPlan?.Chapters.SingleOrDefault(item => item.Id == chapterId)
                ?? throw new StudioNotFoundException();
            var ids = chapter.CharacterIds.ToHashSet(StringComparer.Ordinal);
            if (linked) ids.Add(characterId); else ids.Remove(characterId);
            return new BookChapterCastUpdate(expected, chapterId, ids.Order(StringComparer.Ordinal).ToArray());
        }
    }
}
