namespace MaiImageGenerator.Web.Models;

public enum ComicEditorialAction { MakeSceneVisual = 1, ShortenDialogue, StrengthenEnding }

public sealed record ComicEditorialScope(
    int SchemaVersion, int ScriptRevision, ComicEditorialAction Action, Guid ProjectId, Guid SceneId, Guid? PanelId);
public sealed record ComicEditorialEdit(Guid? PanelId, int? LineOrder, string Text);
public sealed record ComicEditorialSuggestion(string Rationale, IReadOnlyList<ComicEditorialEdit> Edits);
public sealed record ComicEditorialProposal(ComicEditorialScope Scope, ComicEditorialSuggestion Suggestion);
public sealed record ComicEditorialDiff(Guid? PanelId, int? PanelOrder, int? LineOrder, string? SpeakerId,
    string Field, string? Before, string After);
public sealed record ComicEditorialArtworkPanel(int Number, string? SelectedVersionId);
public sealed record ComicEditorialArtwork(Guid BoardId, string BoardTitle, ComicEditorialArtworkPanel[] Panels, bool Unknown);
public sealed record ComicEditorialPreview(string Version, string Rationale, IReadOnlyList<ComicEditorialDiff> Changes,
    string Approval, IReadOnlyList<ComicEditorialArtwork> Artwork, bool ArtworkLimited);
