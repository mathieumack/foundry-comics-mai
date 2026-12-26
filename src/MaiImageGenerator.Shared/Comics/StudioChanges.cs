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
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public abstract record ChangeRequest(ExpectedRevisions Expected);

public enum PanelTextField { DepictedInstant, VisibleAction, Framing, ReaderTakeaway }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ScriptPanelUpdate(
    ExpectedRevisions Expected, Guid PanelId, PanelTextField Field, string Text) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ScriptDialogueUpdate(
    ExpectedRevisions Expected, Guid PanelId, int LineIndex, string Text) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record VisualGuidanceUpdate(
    ExpectedRevisions Expected, Guid EntryId, string Guidance) : ChangeRequest(Expected);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CharacterUpdate(
    ExpectedRevisions Expected, string CharacterId, string Name, Guid? PanelId = null, bool? Linked = null) : ChangeRequest(Expected);

public static class ChangePolicy
{
    public static ChangeDecision Decide(ChangeRecord change) => change switch
    {
        { Risk: ChangeRisk.Read } => ChangeDecision.Run,
        { Risk: ChangeRisk.Light, Impact: null or { ImagesToRegenerate: 0 } } => ChangeDecision.ApplyWithUndo,
        _ => ChangeDecision.AskAuthor
    };
}
