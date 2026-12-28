namespace MaiImageGenerator.Web.Models;

// Display contracts only. Authorization, revisions and transitions belong to the API.
public enum StudioChangeRisk { Read, Light, Large, Paid, Destructive }
public enum StudioChangeState { Proposed, Applied, Rejected, Stale, Undone }
public enum StudioChangeAction { Apply, Reject, Undo }
public sealed record StudioChangeTarget(string Type, string Id, string Label);
public sealed record StudioChangeDiff(string Field, string? Before, string After);
public sealed record StudioChangeImpact(int[] OutdatedPanels, int ImagesToRegenerate);
public sealed record StudioChangeExpected(int? Script = null, int? VisualBible = null, int? Storyboard = null, int? BookPlan = null);
public sealed record StudioChange(
    Guid Id, Guid ProjectId, string Kind, StudioChangeRisk Risk, StudioChangeTarget Target,
    IReadOnlyList<StudioChangeDiff> Diff, StudioChangeImpact? Impact, StudioChangeState State,
    DateTimeOffset CreatedAt, StudioChangeExpected? Expected = null);
