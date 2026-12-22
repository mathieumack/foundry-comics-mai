using System.Text;
using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed class ComicContinuityService(MaiImageGeneratorDbContext dbContext)
{
    public static ComicContinuityWorkspace? Read(ProjectDocument project)
    {
        var script = ComicScriptStorage.Read(project);
        if (script is null)
            return null;
        if (script.SchemaVersion != ComicScriptDraft.CurrentSchemaVersion)
            throw new InvalidDataException("This comic script uses an unsupported schema.");

        var bible = VisualBibleStorage.Read(project);
        var saved = ReadSaved(project);

        var panels = script.Scenes.SelectMany(scene => scene.Panels.Select(panel =>
            new ContinuityPanelSource(scene.Id, panel.Id, scene.Order, panel.Order))).ToArray();
        var characters = project.Characters.Select(character => new ContinuityChoice<string>(character.Id, character.Name)).ToArray();

        ContinuityChoice<Guid>[] Choices(VisualBibleKind kind) => bible.Entries.Where(entry => entry.Kind == kind)
            .Select(entry => new ContinuityChoice<Guid>(entry.Id,
                entry.Name ?? throw new InvalidDataException("A visual bible entry is missing its name."))).ToArray();

        var workspace = new ComicContinuityWorkspace(new(ComicContinuity.CurrentSchemaVersion, saved?.Revision ?? 0,
            script.Revision, bible.Revision), false, panels, characters, Choices(VisualBibleKind.Location),
            Choices(VisualBibleKind.Prop), [], []);
        if (saved is null)
            return workspace;

        var available = new AvailableIds(workspace);
        var retained = saved.States.Where(state => available.Panels.Contains((state.SceneId, state.PanelId)))
            .Select(state => state with
            {
                Before = RetainMoment(state.Before, available),
                After = RetainMoment(state.After, available)
            }).Where(state => state.Before is not null || state.After is not null).ToArray();
        if (saved.ScriptRevision != script.Revision || saved.BibleRevision != bible.Revision || !saved.States.SequenceEqual(retained))
            return workspace with { RequiresReview = true, States = retained };

        return WithWarnings(workspace, script, saved.States, saved.Exceptions);
    }

    internal static GenerationInputContinuity? ResolveSubmission(
        ProjectDocument project, ApprovedComicStoryboard approval)
    {
        ComicContinuity? saved;
        try
        {
            saved = ReadSaved(project);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            throw new DbUpdateConcurrencyException("The saved panel continuity could not be validated.", exception);
        }
        if (saved is null)
            return null;

        var approved = approval.Placements.OrderBy(panel => panel.Slot)
            .Select((panel, index) => (Placement: panel, Number: index + 1))
            .ToDictionary(item => item.Placement.PanelId);
        var applicable = saved.States.Where(state => approved.ContainsKey(state.PanelId)).ToArray();
        if (applicable.Length == 0)
            return null;

        var bible = VisualBibleStorage.Read(project);
        if (saved.ScriptRevision != approval.ScriptRevision || saved.BibleRevision != bible.Revision ||
            applicable.Select(state => state.PanelId).Distinct().Count() != applicable.Length)
            throw StaleContinuity();

        var characters = project.Characters.ToDictionary(character => character.Id, StringComparer.Ordinal);
        var entries = bible.Entries.ToDictionary(entry => entry.Id);
        var panels = applicable.Select(state =>
        {
            var (placement, number) = approved[state.PanelId];
            if (state.SceneId != placement.SceneId)
                throw StaleContinuity();

            var panel = new GenerationInputPanelContinuity(number, state.SceneId, state.PanelId,
                FreezeMoment(state.Before), FreezeMoment(state.After));
            try
            {
                _ = BoardContextBuilder.BuildContinuityGuidance(panel);
            }
            catch (InvalidDataException exception)
            {
                throw new ArgumentException(exception.Message, exception);
            }
            return panel;
        }).OrderBy(panel => panel.Number).ToArray();
        return new(saved.Revision, saved.ScriptRevision, saved.BibleRevision, panels);

        GenerationInputContinuityMoment? FreezeMoment(ContinuityMoment? moment) => moment is null ? null : new(
            moment.LocationId is { } location ? FreezeEntry(location, VisualBibleKind.Location) : null,
            moment.Time,
            moment.VisibleCharacters?.Select(character => new GenerationInputContinuityCharacter(
                character.CharacterId,
                characters.TryGetValue(character.CharacterId, out var identity) ? identity.Name : throw StaleContinuity(),
                character.Position, character.Gaze, character.Movement, character.Outfit,
                character.HeldPropIds?.Select(id => FreezeEntry(id, VisualBibleKind.Prop)).ToArray())).ToArray());

        GenerationInputContinuityEntry FreezeEntry(Guid id, VisualBibleKind kind) =>
            entries.TryGetValue(id, out var entry) && entry.Kind == kind && entry.Name is { } name
                ? new(id, name) : throw StaleContinuity();
    }

    private static DbUpdateConcurrencyException StaleContinuity() =>
        new("The saved continuity for an approved panel no longer matches the script or visual bible.");

    private static ComicContinuity? ReadSaved(ProjectDocument project)
    {
        if (project.ComicContinuityJson is not { } json)
            return null;
        var saved = JsonSerializer.Deserialize<ComicContinuity>(json, JsonSerializerOptions.Web);
        return saved is { SchemaVersion: ComicContinuity.CurrentSchemaVersion, Revision: > 0 }
            ? saved : throw new InvalidDataException("This panel continuity record uses an unsupported schema.");
    }

    public async Task<ComicContinuityWorkspace> SaveAsync(ProjectDocument project, SaveComicContinuityRequest request,
        CancellationToken token)
    {
        var workspace = EnsureCurrent(project, request.Version);
        var available = new AvailableIds(workspace);
        var panels = new HashSet<(Guid SceneId, Guid PanelId)>();
        if (request.States is null || request.States.Count > workspace.Panels.Count)
            throw new ArgumentException("Supply at most one continuity state per saved panel.");

        var states = request.States.Select(state =>
        {
            if (state is null || !available.Panels.Contains((state.SceneId, state.PanelId)) ||
                !panels.Add((state.SceneId, state.PanelId)))
                throw new ArgumentException("Continuity requires distinct scene and panel pairs from the saved script.");
            return state with
            {
                Before = NormalizeMoment(state.Before, available),
                After = NormalizeMoment(state.After, available)
            };
        }).Where(state => state.Before is not null || state.After is not null).OrderBy(state => state.PanelId).ToArray();
        if (!workspace.RequiresReview && JsonSerializer.Serialize(states, JsonSerializerOptions.Web) ==
            JsonSerializer.Serialize(workspace.States, JsonSerializerOptions.Web))
            return workspace;

        return await StoreAsync(project, workspace, states, [], token);
    }

    public async Task<ComicContinuityWorkspace> DecideAsync(ProjectDocument project, DecideComicContinuityRequest request,
        CancellationToken token)
    {
        var workspace = EnsureCurrent(project, request.Version);
        if (workspace.RequiresReview || !workspace.Warnings.Any(warning => warning.Key == request.Warning))
            throw new DbUpdateConcurrencyException("This warning no longer applies. Reload the current continuity state.");

        var exceptions = workspace.Warnings
            .Where(warning => warning.Key != request.Warning && warning.Explanation is not null)
            .Select(warning => new ContinuityException(warning.Key, warning.Explanation!)).ToList();
        if (request.Explanation is { } explanation)
        {
            var note = explanation.Note?.Trim();
            if (!Enum.IsDefined(explanation.Kind) || string.IsNullOrEmpty(note) || note.Length > ComicContinuity.MaxExplanationLength)
                throw new ArgumentException($"Provide an exception type and an explanation of 1 to {ComicContinuity.MaxExplanationLength} characters.");
            exceptions.Add(new(request.Warning, explanation with { Note = note }));
        }

        return await StoreAsync(project, workspace, workspace.States, exceptions, token);
    }

    private static ComicContinuityWorkspace EnsureCurrent(ProjectDocument project, ContinuityVersion version)
    {
        var workspace = Read(project);
        if (workspace is null || version != workspace.Version || BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow))
            throw new DbUpdateConcurrencyException("The saved continuity, script or visual bible changed, or a board submission is in progress.");
        return workspace;
    }

    private async Task<ComicContinuityWorkspace> StoreAsync(ProjectDocument project, ComicContinuityWorkspace workspace,
        IReadOnlyList<PanelContinuity> states, IReadOnlyList<ContinuityException> exceptions, CancellationToken token)
    {
        var version = workspace.Version with { Revision = checked(workspace.Version.Revision + 1) };
        var saved = new ComicContinuity(version.SchemaVersion, version.Revision, version.ScriptRevision, version.BibleRevision,
            states, exceptions);
        var json = JsonSerializer.Serialize(saved, JsonSerializerOptions.Web);
        if (Encoding.UTF8.GetByteCount(json) > ComicContinuity.MaxDocumentBytes)
            throw new ArgumentException("Panel continuity exceeds the storage limit. Reduce the saved facts or explanations.");

        project.ComicContinuityJson = json;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(token);
        return WithWarnings(workspace with { Version = version, RequiresReview = false }, ComicScriptStorage.Read(project)!, states, exceptions);
    }

    private static ComicContinuityWorkspace WithWarnings(ComicContinuityWorkspace workspace, ComicScriptDraft script,
        IReadOnlyList<PanelContinuity> states, IReadOnlyList<ContinuityException> exceptions)
    {
        var decisions = exceptions.ToDictionary(exception => exception.Warning, exception => exception.Explanation);
        var warnings = ComicContinuityRules.Evaluate(script, states).Select(warning =>
            warning with { Explanation = decisions.GetValueOrDefault(warning.Key) }).ToArray();
        return workspace with { States = states, Warnings = warnings };
    }

    private static ContinuityMoment? NormalizeMoment(ContinuityMoment? moment, AvailableIds available)
    {
        if (moment is null)
            return null;
        if (moment.LocationId is { } location && !available.Locations.Contains(location))
            throw new ArgumentException("Select a location from the saved visual bible.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var visible = moment.VisibleCharacters?.Select(character =>
        {
            if (character is null || !available.Characters.Contains(character.CharacterId) || !seen.Add(character.CharacterId))
                throw new ArgumentException("Select distinct visible characters from this project.");
            if (!ValidSide(character.Position) || !ValidSide(character.Gaze) || !ValidSide(character.Movement))
                throw new ArgumentException("Position, gaze and movement must be left, right or unspecified.");
            if (character.HeldPropIds is { } held &&
                (held.Any(id => !available.Props.Contains(id)) || held.Distinct().Count() != held.Count))
                throw new ArgumentException("Select distinct props from the saved visual bible.");
            return character with { Outfit = NormalizeText(character.Outfit), HeldPropIds = character.HeldPropIds?.Order().ToArray() };
        }).OrderBy(character => character.CharacterId, StringComparer.Ordinal).ToArray();

        var time = NormalizeText(moment.Time);
        return moment.LocationId is null && time is null && visible is null ? null : new(moment.LocationId, time, visible);
    }

    private static ContinuityMoment? RetainMoment(ContinuityMoment? moment, AvailableIds available)
    {
        if (moment is null)
            return null;
        var location = moment.LocationId is { } id && available.Locations.Contains(id) ? id : (Guid?)null;
        var visible = moment.VisibleCharacters;
        if (visible is not null)
        {
            var retained = visible.Where(character => available.Characters.Contains(character.CharacterId)).Select(character =>
                character.HeldPropIds?.Any(prop => !available.Props.Contains(prop)) == true
                    ? character with { HeldPropIds = null }
                    : character).ToArray();
            // Removing a missing identity cannot establish an explicitly empty cast or inventory.
            if (!retained.SequenceEqual(visible))
                visible = retained.Length == 0 ? null : retained;
        }
        return location is null && moment.Time is null && visible is null ? null
            : moment.LocationId == location && ReferenceEquals(moment.VisibleCharacters, visible) ? moment
            : new(location, moment.Time, visible);
    }

    private static bool ValidSide(ContinuitySide? side) => side is null || Enum.IsDefined(side.Value);

    private static string? NormalizeText(string? value)
    {
        var text = value?.Trim();
        if (text?.Length > ComicContinuity.MaxFactLength)
            throw new ArgumentException($"Continuity text must be at most {ComicContinuity.MaxFactLength} characters.");
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private sealed class AvailableIds(ComicContinuityWorkspace workspace)
    {
        public HashSet<(Guid, Guid)> Panels { get; } = workspace.Panels.Select(panel => (panel.SceneId, panel.PanelId)).ToHashSet();
        public HashSet<string> Characters { get; } = workspace.Characters.Select(character => character.Id).ToHashSet(StringComparer.Ordinal);
        public HashSet<Guid> Locations { get; } = workspace.Locations.Select(location => location.Id).ToHashSet();
        public HashSet<Guid> Props { get; } = workspace.Props.Select(prop => prop.Id).ToHashSet();
    }
}
