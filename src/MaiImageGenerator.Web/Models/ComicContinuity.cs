namespace MaiImageGenerator.Web.Models;

public sealed record ContinuityVersion(int SchemaVersion, int Revision, int ScriptRevision, int BibleRevision);

public sealed record ContinuityPanelSource(Guid SceneId, Guid PanelId, int SceneNumber, int PanelNumber)
{
    public string Label => $"Scène {SceneNumber}, case {PanelNumber}";
}

public sealed record ContinuityChoice<T>(T Id, string Name);

public sealed record ComicContinuityWorkspace(
    ContinuityVersion Version, bool RequiresReview, IReadOnlyList<ContinuityPanelSource> Panels,
    IReadOnlyList<ContinuityChoice<string>> Characters, IReadOnlyList<ContinuityChoice<Guid>> Locations,
    IReadOnlyList<ContinuityChoice<Guid>> Props, IReadOnlyList<PanelContinuity> States, IReadOnlyList<ContinuityWarning> Warnings);

public sealed class PanelContinuity
{
    public Guid SceneId { get; init; }
    public Guid PanelId { get; init; }
    public ContinuityMoment? Before { get; set; }
    public ContinuityMoment? After { get; set; }
}

public sealed class ContinuityMoment
{
    public Guid? LocationId { get; set; }
    public string? Time { get; set; }
    public List<ContinuityCharacter>? VisibleCharacters { get; set; }
}

public sealed class ContinuityCharacter
{
    public string CharacterId { get; init; } = "";
    public ContinuitySide? Position { get; set; }
    public ContinuitySide? Gaze { get; set; }
    public ContinuitySide? Movement { get; set; }
    public string? Outfit { get; set; }
    public List<Guid>? HeldPropIds { get; set; }
}

public enum ContinuitySide { Left = 1, Right = 2 }
public enum ContinuityWarningKind { DisappearingProp = 1, OutfitChange = 2, DirectionReversal = 3 }
public enum ContinuityExceptionKind { Crossing = 1, TimeJump = 2, Other = 3 }

public sealed record ContinuityWarningKey(
    ContinuityWarningKind Kind, Guid SceneId, Guid FromPanelId, Guid ToPanelId, string CharacterId, Guid? PropId);

public sealed record ContinuityExplanation(ContinuityExceptionKind Kind, string Note);
public sealed record ContinuityWarning(
    ContinuityWarningKey Key, string? FromOutfit, string? ToOutfit,
    ContinuitySide? FromMovement, ContinuitySide? ToMovement, ContinuityExplanation? Explanation);
