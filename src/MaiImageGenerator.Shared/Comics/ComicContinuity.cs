namespace MaiImageGenerator.Shared.Comics;

public sealed record ComicContinuity(
    int SchemaVersion, int Revision, int ScriptRevision, int BibleRevision,
    IReadOnlyList<PanelContinuity> States, IReadOnlyList<ContinuityException> Exceptions)
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxFactLength = 160;
    public const int MaxExplanationLength = 480;
    public const int MaxDocumentBytes = 256 * 1024;
}

public sealed record PanelContinuity(Guid SceneId, Guid PanelId, ContinuityMoment? Before, ContinuityMoment? After);

public sealed record ContinuityMoment(
    Guid? LocationId, string? Time, IReadOnlyList<ContinuityCharacter>? VisibleCharacters);

public sealed record ContinuityCharacter(
    string CharacterId, ContinuitySide? Position, ContinuitySide? Gaze, ContinuitySide? Movement,
    string? Outfit, IReadOnlyList<Guid>? HeldPropIds);

public enum ContinuitySide { Left = 1, Right = 2 }
public enum ContinuityWarningKind { DisappearingProp = 1, OutfitChange = 2, DirectionReversal = 3 }
public enum ContinuityExceptionKind { Crossing = 1, TimeJump = 2, Other = 3 }

public sealed record ContinuityWarningKey(
    ContinuityWarningKind Kind, Guid SceneId, Guid FromPanelId, Guid ToPanelId, string CharacterId, Guid? PropId = null);

public sealed record ContinuityExplanation(ContinuityExceptionKind Kind, string Note);
public sealed record ContinuityException(ContinuityWarningKey Warning, ContinuityExplanation Explanation);

public sealed record ContinuityWarning(
    ContinuityWarningKey Key, string? FromOutfit = null, string? ToOutfit = null,
    ContinuitySide? FromMovement = null, ContinuitySide? ToMovement = null, ContinuityExplanation? Explanation = null);
