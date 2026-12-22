using System.Text.Json.Serialization;

namespace MaiImageGenerator.Shared.Comics;

public sealed record ComicScriptProposalRequest(
    [property: JsonRequired] int SchemaVersion,
    [property: JsonRequired] int Revision,
    ComicScriptBrief Brief,
    IReadOnlyList<string> CharacterIds,
    ComicScriptProposalSummary? AlternativeTo = null);

public sealed record ComicScriptProposalSummary(string StoryPromise, string Ending);
