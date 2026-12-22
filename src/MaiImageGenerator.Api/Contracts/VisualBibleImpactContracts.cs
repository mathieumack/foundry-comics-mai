namespace MaiImageGenerator.Api.Contracts;

public sealed record VisualBibleImpactResponse(IReadOnlyList<VisualBiblePanelImpact> Panels);
public sealed record VisualBiblePanelImpact(
    int Number, bool HasUnknownProvenance, IReadOnlyList<VisualBibleDependencyChange> Changes);
public sealed record VisualBibleDependencyChange(
    VisualBibleChangeKind Kind, Guid EntryId, string EntryName, int AcceptedEntryVersion, int? CurrentEntryVersion,
    string? ReferenceId = null, string? ReferenceName = null,
    string? AcceptedReferenceVersion = null, string? CurrentReferenceVersion = null);

public enum VisualBibleChangeKind
{
    EntryChanged,
    EntryRemoved,
    CharacterRenamed,
    CharacterRemoved,
    ReferenceUnlinked,
    ReferenceUnavailable,
    ReferenceChanged,
    ReferenceLinkOutdated
}
