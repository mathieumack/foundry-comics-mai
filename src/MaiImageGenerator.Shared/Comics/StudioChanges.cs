namespace MaiImageGenerator.Shared.Comics;

public enum ChangeRisk { Read, Light, Large, Paid, Destructive }
public enum ChangeState { Proposed, Applied, Rejected, Stale, Undone }
public enum ChangeDecision { Run, ApplyWithUndo, AskAuthor }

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

public static class ChangePolicy
{
    public static ChangeDecision Decide(ChangeRecord change) => change switch
    {
        { Risk: ChangeRisk.Read } => ChangeDecision.Run,
        { Risk: ChangeRisk.Light, Impact: null or { ImagesToRegenerate: 0 } } => ChangeDecision.ApplyWithUndo,
        _ => ChangeDecision.AskAuthor
    };
}
