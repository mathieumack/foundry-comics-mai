using System.Text.Json.Serialization;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Comics;

public sealed record ComicKickoffRequest(
    [property: JsonRequired] int SchemaVersion,
    [property: JsonRequired] string Idea,
    [property: JsonRequired] BoardTemplate Template,
    string? Audience = null,
    string? GenreTone = null);

public sealed record ComicKickoffInput(
    ComicKickoffRequest Request, ComicScriptBrief Brief, string? Context,
    ComicPreparationCharacter[] ExistingCharacters);

public sealed record ComicKickoffCastMember(string Id, string Name, bool IsNew);

public sealed record ComicKickoffAppliedCharacter(string CharacterId, string Name);

public sealed record ComicKickoffApplied(
    int ScriptRevision, int StoryboardRevision, IReadOnlyList<ComicKickoffAppliedCharacter> Characters);
