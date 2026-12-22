using MaiImageGenerator.Shared.Comics;

namespace MaiImageGenerator.Api.Contracts;

public sealed record ComicEditorialDiff(Guid? PanelId, int? PanelOrder, int? LineOrder, string? SpeakerId,
    string Field, string? Before, string After);

public sealed record ComicEditorialArtworkPanel(int Number, string? SelectedVersionId);
public sealed record ComicEditorialArtwork(Guid BoardId, string BoardTitle, ComicEditorialArtworkPanel[] Panels, bool Unknown);

public sealed record ComicEditorialPreview(string Version, string Rationale, IReadOnlyList<ComicEditorialDiff> Changes,
    string Approval, IReadOnlyList<ComicEditorialArtwork> Artwork, bool ArtworkLimited);

public sealed record ApplyComicEditorialRequest(ComicEditorialProposal Proposal, string PreviewVersion);
public sealed record UndoComicEditorialRequest(int ScriptRevision);
