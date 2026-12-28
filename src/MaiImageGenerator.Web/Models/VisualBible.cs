namespace MaiImageGenerator.Web.Models;

public enum VisualBibleKind { Character, Location, Prop, Palette, Style }

public sealed record VisualBible(int SchemaVersion, int Revision, IReadOnlyList<VisualBibleEntry> Entries)
{
    public const int MaxEntries = 32;
    public const int MaxEntriesPerPanel = 4;
    public const int MaxReferencesPerEntry = 4;
    public const int MaxNameLength = 200;
    public const int MaxGuideLength = 600;
    public const int MaxDetailLength = 160;

    public static string KindLabel(VisualBibleKind kind) => kind switch
    {
        VisualBibleKind.Character => "Personnage",
        VisualBibleKind.Location => "Lieu",
        VisualBibleKind.Prop => "Accessoire",
        VisualBibleKind.Palette => "Palette",
        VisualBibleKind.Style => "Style",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

public sealed record VisualBibleEntry(
    Guid Id, int Version, VisualBibleKind Kind, string? CharacterId, string? Name, string Guidance,
    string? Outfit, string? Expression, IReadOnlyList<VisualBibleReference> References);
public sealed record VisualBibleReference(string Id);
public sealed record SaveVisualBibleRequest(int SchemaVersion, int Revision, IReadOnlyList<VisualBibleEntryEdit> Entries);
public sealed record VisualBibleEntryEdit(
    Guid? Id, VisualBibleKind Kind, string? CharacterId, string? Name, string Guidance,
    string? Outfit, string? Expression, IReadOnlyList<string> ReferenceIds);
public sealed record VisualBibleSelection(int Revision, IReadOnlyList<VisualBiblePanelSelection> Panels);
public sealed record VisualBiblePanelSelection(Guid PanelId, IReadOnlyList<Guid> EntryIds);
public sealed record AcceptedVisualBible(int Revision, IReadOnlyList<AcceptedVisualBiblePanel> Panels,
    IReadOnlyList<AcceptedVisualBibleEntry> Entries);
public sealed record AcceptedVisualBiblePanel(int Number, IReadOnlyList<Guid> EntryIds);
public sealed record AcceptedVisualBibleEntry(Guid Id, int Version, VisualBibleKind Kind, string Name, string Guidance,
    string? Outfit, string? Expression, IReadOnlyList<string> ReferenceIds);

public sealed record VisualBibleImpact(IReadOnlyList<VisualBiblePanelImpact> Panels);
public sealed record VisualBiblePanelImpact(
    int Number, bool HasUnknownProvenance, IReadOnlyList<VisualBibleDependencyChange> Changes);
public sealed record VisualBibleDependencyChange(
    VisualBibleChangeKind Kind, string EntryName, int AcceptedEntryVersion, int? CurrentEntryVersion,
    string? ReferenceName, string? AcceptedReferenceVersion, string? CurrentReferenceVersion);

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
