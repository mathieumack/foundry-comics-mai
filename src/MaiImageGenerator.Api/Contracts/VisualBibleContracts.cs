using System.Text.Json.Serialization;
using MaiImageGenerator.Shared.Comics;

namespace MaiImageGenerator.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveVisualBibleRequest(int SchemaVersion, int Revision, IReadOnlyList<VisualBibleEntryEdit> Entries);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record VisualBibleEntryEdit(
    Guid? Id, VisualBibleKind Kind, string? CharacterId, string? Name, string Guidance,
    string? Outfit, string? Expression, IReadOnlyList<string> ReferenceIds);

public sealed record VisualBibleSelection(int Revision, IReadOnlyList<VisualBiblePanelSelection> Panels);
public sealed record VisualBiblePanelSelection(Guid PanelId, IReadOnlyList<Guid> EntryIds);
