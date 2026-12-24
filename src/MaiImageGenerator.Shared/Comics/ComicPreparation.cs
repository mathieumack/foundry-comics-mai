using System.Text.Json;
using System.Text.Json.Serialization;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Comics;

[JsonConverter(typeof(JsonStringEnumConverter<ComicPreparationKind>))]
public enum ComicPreparationKind { Creator, Review, Kickoff }

[JsonConverter(typeof(JsonStringEnumConverter<ComicPreparationState>))]
public enum ComicPreparationState { Dispatching, DispatchUnconfirmed, Queued, Running, Completed, Failed, Unknown, Expired, Stale }

public sealed record ComicPreparationCharacter(string Id, string Name);
public sealed record ComicPreparationCreatorInput(
    ComicScriptProposalRequest Request, string? Context, ComicPreparationCharacter[] Characters);

public sealed record ComicPreparationStage(
    Guid Id, ComicPreparationKind Kind, int ScriptRevision, DateTimeOffset Deadline,
    ComicPreparationCreatorInput? CreatorInput = null, string? IntentionalExceptions = null)
{
    public ComicPreparationState State { get; init; }
    public string? Reason { get; init; }
    public int DispatchAttempts { get; init; }
    public DateTimeOffset RetryDispatchAt { get; init; }
    public Guid? LeaseId { get; init; }
    public AiGenerationTrace[] Calls { get; init; } = [];
    public ComicScriptDraft? Proposal { get; init; }
    public ComicScriptReview? Review { get; init; }
    public ComicKickoffInput? KickoffInput { get; init; }
    public IReadOnlyList<ComicKickoffCastMember>? Cast { get; init; }
    public DateTimeOffset? AppliedAt { get; init; }
    public ComicKickoffApplied? AppliedResult { get; init; }

    public int CallLimit => Kind switch
    {
        ComicPreparationKind.Creator or ComicPreparationKind.Kickoff => 2,
        ComicPreparationKind.Review => 1,
        _ => 0
    };
    public bool CanDispatch(DateTimeOffset now) =>
        now < Deadline && DispatchAttempts < ComicPreparationCheckpoint.DispatchLimit &&
        (State == ComicPreparationState.DispatchUnconfirmed ||
         (State is ComicPreparationState.Dispatching or ComicPreparationState.Queued) && now >= RetryDispatchAt);

    public ComicPreparationStage BeginDispatch(DateTimeOffset now) => this with
    {
        State = ComicPreparationState.Dispatching,
        Reason = null,
        DispatchAttempts = DispatchAttempts + 1,
        RetryDispatchAt = now.AddSeconds(30)
    };
}

public sealed record ComicPreparationCheckpoint(
    int SchemaVersion, ComicPreparationStage? Creator, ComicPreparationStage? Review, ComicPreparationStage? Kickoff = null)
{
    public const int CurrentSchemaVersion = 1;
    public const int DispatchLimit = 3;
    public static readonly TimeSpan StageDuration = TimeSpan.FromMinutes(5);

    public static ComicPreparationCheckpoint Read(ProjectDocument project)
    {
        if (project.ComicPreparationJson is null)
            return new(CurrentSchemaVersion, null, null);
        var checkpoint = JsonSerializer.Deserialize<ComicPreparationCheckpoint>(
            project.ComicPreparationJson, JsonSerializerOptions.Web);
        return checkpoint is { SchemaVersion: CurrentSchemaVersion }
            ? checkpoint
            : throw new InvalidDataException("Unsupported comic preparation checkpoint.");
    }

    public ComicPreparationStage? Find(Guid id) =>
        Creator?.Id == id ? Creator : Review?.Id == id ? Review : Kickoff?.Id == id ? Kickoff : null;

    public ComicPreparationCheckpoint With(ComicPreparationStage stage) => stage.Kind switch
    {
        ComicPreparationKind.Creator => this with { Creator = stage },
        ComicPreparationKind.Review => this with { Review = stage },
        ComicPreparationKind.Kickoff => this with { Kickoff = stage },
        _ => throw new InvalidDataException("Unsupported comic preparation kind.")
    };

    public static bool IsPristine(ProjectDocument project) =>
        project.ComicScriptJson is null && project.ComicStoryboardJson is null;

    public static bool IsCurrent(ProjectDocument project, ComicPreparationStage stage)
    {
        if (project.DeletionRequestedAt is not null)
            return false;
        if (stage.Kind == ComicPreparationKind.Kickoff)
            return stage.AppliedAt is not null ||
                stage.KickoffInput is { } kickoff && IsPristine(project) && project.Context == kickoff.Context &&
                kickoff.ExistingCharacters.SequenceEqual(SnapshotCharacters(project.Characters));
        if (!ComicScriptStorage.Matches(project, stage.ScriptRevision))
            return false;
        if (stage.CreatorInput is not { } input)
            return true;
        if (project.Context != input.Context)
            return false;
        return input.Characters.SequenceEqual(SnapshotCharacters(project.Characters, input.Request.CharacterIds));
    }

    public static ComicPreparationCharacter[] SnapshotCharacters(IEnumerable<ProjectCharacter> characters) =>
        characters.OrderBy(character => character.Id, StringComparer.Ordinal)
            .Select(character => new ComicPreparationCharacter(character.Id, character.Name)).ToArray();

    public static ComicPreparationCharacter[] SnapshotCharacters(
        IEnumerable<ProjectCharacter> characters, IReadOnlyList<string> ids)
    {
        var selected = ids.ToHashSet(StringComparer.Ordinal);
        return characters.Where(character => selected.Contains(character.Id))
            .OrderBy(character => character.Id, StringComparer.Ordinal)
            .Select(character => new ComicPreparationCharacter(character.Id, character.Name)).ToArray();
    }
}

public sealed record ComicPreparationCallStatus(string Outcome, long? InputTokens, long? OutputTokens, long? TotalTokens);

public sealed record ComicPreparationStageStatus(
    Guid Id, int ScriptRevision, ComicPreparationState State, string? Reason, DateTimeOffset Deadline,
    int DispatchAttempts, DateTimeOffset? RetryDispatchAt, int ReservedCalls, IReadOnlyList<ComicPreparationCallStatus> Calls,
    ComicScriptDraft? Proposal, ComicScriptReview? Review,
    DateTimeOffset? AppliedAt = null, IReadOnlyList<ComicKickoffCastMember>? Cast = null,
    BoardTemplate? Template = null)
{
    public static ComicPreparationStageStatus From(ProjectDocument project, ComicPreparationStage stage, DateTimeOffset now)
    {
        var (state, reason) = (stage.State, stage.Reason);
        var current = ComicPreparationCheckpoint.IsCurrent(project, stage);
        if (!current)
            (state, reason) = (ComicPreparationState.Stale, "inputs-changed");
        else if (now >= stage.Deadline)
        {
            if (state == ComicPreparationState.Running)
                (state, reason) = (ComicPreparationState.Unknown, "lease-expired");
            else if (state is ComicPreparationState.Queued or ComicPreparationState.Dispatching or ComicPreparationState.DispatchUnconfirmed)
                (state, reason) = (ComicPreparationState.Expired, "deadline");
        }
        var retryAt = current && stage.DispatchAttempts < ComicPreparationCheckpoint.DispatchLimit && now < stage.Deadline
            ? state switch
            {
                ComicPreparationState.DispatchUnconfirmed => now,
                ComicPreparationState.Dispatching or ComicPreparationState.Queued when stage.RetryDispatchAt < stage.Deadline
                    => stage.RetryDispatchAt,
                _ => (DateTimeOffset?)null
            }
            : null;
        return new(stage.Id, stage.ScriptRevision, state, reason, stage.Deadline, stage.DispatchAttempts, retryAt,
            stage.Calls.Length, stage.Calls.Select(call =>
                new ComicPreparationCallStatus(call.ProviderOutcome, call.InputTokens, call.OutputTokens, call.TotalTokens)).ToArray(),
            current ? stage.Proposal : null, current ? stage.Review : null,
            stage.AppliedAt, current ? stage.Cast : null, stage.KickoffInput?.Request.Template);
    }
}
