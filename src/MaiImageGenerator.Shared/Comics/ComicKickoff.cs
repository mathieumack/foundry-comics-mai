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
    ComicPreparationCharacter[] ExistingCharacters)
{
    public static ComicKickoffInput Create(
        ComicKickoffRequest request, string? context, ComicPreparationCharacter[] existingCharacters)
    {
        var brief = ComicScriptBrief.FromTemplate(request.Idea, request.Template);
        brief.Audience = request.Audience?.Trim() ?? brief.Audience;
        brief.GenreTone = request.GenreTone?.Trim() ?? brief.GenreTone;
        var normalized = request with { Idea = brief.Idea!, Audience = request.Audience?.Trim(), GenreTone = request.GenreTone?.Trim() };
        return new(normalized, brief, context, existingCharacters);
    }

    public int SerializedByteCount() => ComicKickoffBudget.Measure(this);
}

public sealed record ComicKickoffCastMember(string Id, string Name, bool IsNew);

public sealed record ComicKickoffAppliedCharacter(string CharacterId, string Name);

public sealed record ComicKickoffApplied(
    int ScriptRevision, int StoryboardRevision, IReadOnlyList<ComicKickoffAppliedCharacter> Characters);
