namespace MaiImageGenerator.Shared.Comics;

public sealed record VisualBible(int SchemaVersion, int Revision, IReadOnlyList<VisualBibleEntry> Entries)
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxEntries = 32;
    public const int MaxEntriesPerPanel = 4;
    public const int MaxReferencesPerEntry = 4;
    public const int MaxNameLength = 200;
    public const int MaxGuideLength = 600;
    public const int MaxDetailLength = 160;
}

public enum VisualBibleKind { Character, Location, Prop, Palette, Style }

public sealed record VisualBibleEntry(
    Guid Id, int Version, VisualBibleKind Kind, string? CharacterId, string? Name, string Guidance,
    string? Outfit, string? Expression, IReadOnlyList<VisualBibleReference> References);

public sealed record VisualBibleReference(string Id, string ETag);
