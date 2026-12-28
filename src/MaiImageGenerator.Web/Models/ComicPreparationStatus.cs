using System.Text.Json.Serialization;
using MaiImageGenerator.Shared.Comics;

namespace MaiImageGenerator.Web.Models;

[JsonConverter(typeof(JsonStringEnumConverter<ComicPreparationState>))]
internal enum ComicPreparationState
{
    Dispatching, DispatchUnconfirmed, Queued, Running, Completed, Failed, Unknown, Expired, Stale
}

internal sealed record ComicPreparationStatus(
    int SchemaVersion, ComicPreparationStageStatus? Creator, ComicPreparationStageStatus? Kickoff = null);

internal sealed record ComicKickoffRequest(int SchemaVersion, string Idea, BoardTemplate Template);

internal static class ComicKickoffBudgetPreview
{
    public const string SizeMessage = "L’idée ou le contexte est trop long pour la préparation. Raccourcissez l’idée ou les notes visuelles avant de réessayer.";

    public static int Measure(string idea, string context, BoardTemplate template)
    {
        idea = idea.Trim();
        var brief = new ComicScriptBrief
        {
            Idea = idea,
            Format = template switch
            {
                BoardTemplate.Storyline => ComicScriptFormat.Strip,
                BoardTemplate.Dynamic1 or BoardTemplate.Dynamic2 => ComicScriptFormat.DynamicPage,
                BoardTemplate.Standard => ComicScriptFormat.Page,
                _ => throw new ArgumentOutOfRangeException(nameof(template))
            },
            TargetPanelCount = BoardTemplateDefinitions.Get(template).Slots.Count
        };
        return ComicKickoffBudget.Measure(new
        {
            Request = new { SchemaVersion = 1, Idea = idea, Template = template, Audience = (string?)null, GenreTone = (string?)null },
            Brief = brief,
            Context = context,
            ExistingCharacters = Array.Empty<object>()
        });
    }
}

internal sealed record ComicKickoffApplied(
    int ScriptRevision, int StoryboardRevision, IReadOnlyList<ComicKickoffCharacter> Characters);

internal sealed record ComicKickoffCharacter(string CharacterId, string Name);

internal sealed record ComicPreparationStageStatus(
    Guid Id, int ScriptRevision, [property: JsonRequired] ComicPreparationState State,
    DateTimeOffset Deadline, DateTimeOffset? RetryDispatchAt, ComicScriptDraft? Proposal,
    string? Reason = null, DateTimeOffset? AppliedAt = null, BoardTemplate? Template = null)
{
    public bool IsPending => State is ComicPreparationState.Dispatching or ComicPreparationState.DispatchUnconfirmed
        or ComicPreparationState.Queued or ComicPreparationState.Running;
}
