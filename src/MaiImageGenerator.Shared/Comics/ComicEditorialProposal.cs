using System.Text.Json.Serialization;

namespace MaiImageGenerator.Shared.Comics;

public enum ComicEditorialAction { MakeSceneVisual = 1, ShortenDialogue, StrengthenEnding }

public sealed record ComicEditorialScope(
    int SchemaVersion, int ScriptRevision, ComicEditorialAction Action, Guid ProjectId, Guid SceneId, Guid? PanelId)
{
    public const int CurrentSchemaVersion = 1;
}

public sealed record ComicEditorialEdit(
    [property: JsonRequired] Guid? PanelId, [property: JsonRequired] int? LineOrder, string Text);
public sealed record ComicEditorialSuggestion(string Rationale, IReadOnlyList<ComicEditorialEdit> Edits);
public sealed record ComicEditorialProposal(ComicEditorialScope Scope, ComicEditorialSuggestion Suggestion);
