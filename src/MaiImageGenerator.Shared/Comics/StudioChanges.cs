using System.Text.Json.Serialization;

namespace MaiImageGenerator.Shared.Comics;

public enum ChangeRisk { Read, Light, Large, Paid, Destructive }
public enum ChangeState { Proposed, Applied, Rejected, Stale, Undone }
public enum ChangeDecision { Run, ApplyWithUndo, AskAuthor }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExpectedRevisions(int? Script, int? VisualBible, int? Storyboard, int? BookPlan);
public sealed record ChangeTarget(string Type, string Id, string Label);
public sealed record ChangeDiff(string Field, string? Before, string After);
public sealed record ChangeImpact(int[] OutdatedPanels, int ImagesToRegenerate);

public sealed record ChangeRecord(
    Guid Id,
    Guid ProjectId,
    string Kind,
    ChangeRisk Risk,
    ChangeTarget Target,
    ExpectedRevisions Expected,
    IReadOnlyList<ChangeDiff> Diff,
    ChangeImpact? Impact,
    ChangeState State,
    DateTimeOffset CreatedAt,
    string? InversePayload);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ScriptPanelUpdate), "script.panel.update")]
[JsonDerivedType(typeof(ScriptDialogueUpdate), "script.dialogue.update")]
[JsonDerivedType(typeof(VisualGuidanceUpdate), "visual-guidance.update")]
[JsonDerivedType(typeof(CharacterUpdate), "character.update")]
[JsonDerivedType(typeof(CharacterAdd), "character.add")]
[JsonDerivedType(typeof(CharacterRemove), "character.remove")]
[JsonDerivedType(typeof(CharacterReferenceAdd), "character.reference.add")]
[JsonDerivedType(typeof(ScriptEditorialUpdate), "script.editorial")]
[JsonDerivedType(typeof(StoryboardLayoutUpdate), "storyboard.layout")]
[JsonDerivedType(typeof(BookChapterProseUpdate), "book.chapter.prose")]
[JsonDerivedType(typeof(BookChapterPlanUpdate), "book.chapter.plan")]
[JsonDerivedType(typeof(BookChapterCastUpdate), "book.chapter.cast")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public abstract record ChangeRequest(ExpectedRevisions Expected);

public enum PanelTextField { DepictedInstant, VisibleAction, Framing, ReaderTakeaway }
public enum VisualGuidanceField { Guidance, Outfit, Expression }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ScriptPanelUpdate(
    ExpectedRevisions Expected, Guid PanelId, PanelTextField Field, string Text) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ScriptDialogueUpdate(
    ExpectedRevisions Expected, Guid PanelId, int LineIndex, string Text) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record VisualGuidanceUpdate(
    ExpectedRevisions Expected, Guid EntryId, string Guidance, string? CharacterId = null,
    VisualGuidanceField Field = VisualGuidanceField.Guidance) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CharacterUpdate(
    ExpectedRevisions Expected, string CharacterId, string Name, Guid? PanelId = null, bool? Linked = null) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CharacterAdd(ExpectedRevisions Expected, string Name) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CharacterRemove(ExpectedRevisions Expected, string CharacterId) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CharacterReferenceAdd(ExpectedRevisions Expected, string CharacterId, string UploadId) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ScriptEditorialUpdate(ExpectedRevisions Expected, Guid SceneId, ComicEditorialAction Action,
    Guid? PanelId, ComicEditorialSuggestion Suggestion) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StoryboardLayoutUpdate(ExpectedRevisions Expected, string Layout) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BookChapterProseUpdate(
    ExpectedRevisions Expected, string ChapterId, string Before, string After) : ChangeRequest(Expected);

public enum BookChapterPlanField { Title, Summary, CharacterEvents, Continuity }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BookChapterPlanUpdate(
    ExpectedRevisions Expected, string ChapterId, BookChapterPlanField Field, string Text) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BookChapterCastUpdate(
    ExpectedRevisions Expected, string ChapterId, string[] CharacterIds) : ChangeRequest(Expected);

public static class ChangePolicy
{
    public static ChangeDecision Decide(ChangeRecord change) => change switch
    {
        { Risk: ChangeRisk.Read } => ChangeDecision.Run,
        { Risk: ChangeRisk.Light, Impact: null or { ImagesToRegenerate: 0 } } => ChangeDecision.ApplyWithUndo,
        _ => ChangeDecision.AskAuthor
    };
}
