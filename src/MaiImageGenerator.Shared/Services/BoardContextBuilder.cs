using System.Text;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Services;

public sealed record BoardPanelContext(string Version, string? StoryContext, string Prompt,
    IReadOnlyList<GenerationInputCharacter> Characters, IReadOnlyList<GenerationInputVisualEntry> VisualEntries,
    string? ContinuityGuidance = null)
{
    public IReadOnlyList<GenerationInputReference> GetReferences() =>
        Characters.SelectMany(character => character.References)
            .Concat(VisualEntries.SelectMany(entry => entry.References))
            .DistinctBy(reference => reference.Id).ToArray();

    public string BuildVisualPrompt()
    {
        var indices = GetReferences().Select((reference, index) => (reference.Id, Tile: index + 1))
            .ToDictionary(item => item.Id, item => item.Tile, StringComparer.Ordinal);
        string Tiles(IEnumerable<GenerationInputReference> references) =>
            string.Join(", ", references.Select(reference => indices[reference.Id]));

        var lines = Characters.Where(character => character.References.Count > 0)
            .Select(character => $"Character identity {character.Name}: reference tile(s) {Tiles(character.References)}")
            .Concat(VisualEntries.Select(entry =>
                $"{entry.Kind} - {entry.Name}: {entry.Guidance}" +
                (entry.Outfit is { } outfit ? $"\nOutfit: {outfit}" : "") +
                (entry.Expression is { } expression ? $"\nExpression: {expression}" : "") +
                (entry.References.Count > 0 ? $"\nReference tile(s): {Tiles(entry.References)}" : "")));
        var sheetNote = indices.Count == 0 ? "" : "Reference tiles are numbered from left to right, then top to bottom.\n";
        return $"{Prompt}\n\nFrozen visual guidance for this panel; preserve the scene action and framing.\n{sheetNote}{string.Join("\n", lines)}";
    }
}

/// <summary>Builds task-scoped context from accepted inputs, never from a growing chat history.</summary>
public static class BoardContextBuilder
{
    public const string Version = "board-context/1";
    public const string VisualBibleVersion = "board-context/2";
    public const string ContinuityVersion = "board-context/3";
    public const int MaxContextCharacters = 16000;
    public const int MaxPromptCharacters = 4000;
    public const int MaxIdentityCharacters = 2000;
    public const int MaxSelectedCharacters = 16;
    public const int MaxSelectedReferences = 16;
    public const int MaxContinuityCharacters = 4000;

    public static string GetVersion(GenerationInputSnapshot snapshot) => snapshot.Version switch
    {
        3 => VisualBibleVersion,
        4 => ContinuityVersion,
        _ => Version
    };

    public static BoardPanelContext Build(GenerationInputSnapshot snapshot, int panelNumber, string? revisedPrompt = null)
    {
        if (snapshot.Version is not (1 or 2 or 3 or 4) || snapshot.Panels.Count is < 1 or > 8 ||
            (snapshot.Version != 4 && (snapshot.Version == 3) != (snapshot.VisualBible is not null)) ||
            (snapshot.Version == 4) != (snapshot.Continuity is not null) ||
            snapshot.Panels.Select(panel => panel.Number).Distinct().Count() != snapshot.Panels.Count ||
            snapshot.Characters.Select(character => character.Id).Distinct(StringComparer.Ordinal).Count() != snapshot.Characters.Count)
            throw new InvalidDataException("The creative context has an invalid shape.");
        var panel = snapshot.Panels.SingleOrDefault(item => item.Number == panelNumber)
            ?? throw new InvalidDataException("The creative context panel is missing.");
        var prompt = revisedPrompt ?? panel.Prompt;
        ValidateText(snapshot.Context, MaxContextCharacters, false);
        ValidateText(prompt, MaxPromptCharacters, true);
        if (panel.CharacterIds.Count > MaxSelectedCharacters ||
            panel.CharacterIds.Distinct(StringComparer.Ordinal).Count() != panel.CharacterIds.Count)
            throw new InvalidDataException("The creative context character selection is invalid.");
        var characters = snapshot.Characters.Where(character => panel.CharacterIds.Contains(character.Id)).ToArray();
        if (characters.Length != panel.CharacterIds.Count)
            throw new InvalidDataException("A selected creative context character is missing.");
        foreach (var character in characters)
            ValidateText(character.Name, MaxIdentityCharacters, true);
        var visualEntries = ResolveVisualEntries(snapshot, panel);
        var context = new BoardPanelContext(GetVersion(snapshot), snapshot.Context, prompt, characters, visualEntries,
            ResolveContinuity(snapshot, panel.Number));
        if (context.GetReferences().Count > MaxSelectedReferences)
            throw new InvalidDataException("The creative context has too many selected references.");
        return context;
    }

    private static string? ResolveContinuity(GenerationInputSnapshot snapshot, int panelNumber)
    {
        if (snapshot.Continuity is not { } continuity)
            return null;

        var placements = snapshot.StoryboardApproval?.Placements.OrderBy(panel => panel.Slot).ToArray();
        if (snapshot.StoryboardApproval is not { ScriptRevision: > 0 } approval ||
            placements is null || placements.Length != snapshot.Panels.Count ||
            continuity.Revision < 1 || continuity.ScriptRevision != approval.ScriptRevision || continuity.BibleRevision < 0 ||
            (snapshot.VisualBible is { } bible && continuity.BibleRevision != bible.Revision) ||
            continuity.Panels is not { Count: > 0 } || continuity.Panels.Count > placements.Length ||
            continuity.Panels.Any(panel => panel is null || panel.Number < 1 || panel.Number > placements.Length ||
                panel.SceneId == Guid.Empty || panel.PanelId == Guid.Empty ||
                panel.SceneId != placements[panel.Number - 1].SceneId || panel.PanelId != placements[panel.Number - 1].PanelId ||
                !snapshot.Panels.Any(input => input.Number == panel.Number)) ||
            continuity.Panels.Select(panel => panel.Number).Distinct().Count() != continuity.Panels.Count)
            throw new InvalidDataException("The accepted continuity does not match the approved storyboard or visual bible.");

        return continuity.Panels.SingleOrDefault(panel => panel.Number == panelNumber) is { } local
            ? BuildContinuityGuidance(local) : null;
    }

    public static string BuildContinuityGuidance(GenerationInputPanelContinuity panel)
    {
        var guidance = new StringBuilder(
            "Frozen continuity facts for this panel; use them to preserve the depicted instant, not to draw multiple instants.");
        var hasBefore = AppendMoment("Before", panel.Before);
        var hasAfter = AppendMoment("After", panel.After);
        if (!hasBefore && !hasAfter)
            throw new InvalidDataException("The panel has no authored continuity facts.");
        if (guidance.Length > MaxContinuityCharacters)
            throw new InvalidDataException($"Panel continuity must fit within {MaxContinuityCharacters} characters of guidance.");
        return guidance.ToString();

        bool AppendMoment(string label, GenerationInputContinuityMoment? moment)
        {
            if (moment is null)
                return false;
            if (moment.Location is null && moment.Time is null && moment.VisibleCharacters is null)
                throw new InvalidDataException("An accepted continuity moment has no authored facts.");
            guidance.Append('\n').Append(label).Append(':');
            if (moment.Location is { } location)
                guidance.Append("\n- Location: ").Append(EntryName(location));
            if (moment.Time is { } time)
            {
                ValidateText(time, ComicContinuity.MaxFactLength, true);
                guidance.Append("\n- Time: ").Append(time);
            }
            if (moment.VisibleCharacters is not { } characters)
                return true;
            if (characters.Count > MaxSelectedCharacters || characters.Any(character => character is null) ||
                characters.Select(character => character.CharacterId).Distinct(StringComparer.Ordinal).Count() != characters.Count)
                throw new InvalidDataException($"Panel continuity supports at most {MaxSelectedCharacters} distinct visible characters per moment.");
            if (characters.Count == 0)
                guidance.Append("\n- Visible characters: none.");
            foreach (var character in characters)
            {
                ValidateText(character.CharacterId, MaxIdentityCharacters, true);
                ValidateText(character.Name, MaxIdentityCharacters, true);
                guidance.Append("\n- Visible character: ").Append(character.Name);
                AppendSide("; position: ", character.Position);
                AppendSide("; gaze: ", character.Gaze);
                AppendSide("; movement: ", character.Movement);
                if (character.Outfit is { } outfit)
                {
                    ValidateText(outfit, ComicContinuity.MaxFactLength, true);
                    guidance.Append("; outfit: ").Append(outfit);
                }
                if (character.HeldProps is { } props)
                {
                    if (props.Count > VisualBible.MaxEntries || props.Any(prop => prop is null) ||
                        props.Select(prop => prop.Id).Distinct().Count() != props.Count)
                        throw new InvalidDataException("The accepted continuity prop selection is invalid.");
                    guidance.Append("; held props: ").Append(props.Count == 0 ? "none" : string.Join(", ", props.Select(EntryName)));
                }
            }
            return true;
        }

        void AppendSide(string label, ContinuitySide? side)
        {
            if (side is { } value)
            {
                if (!Enum.IsDefined(value))
                    throw new InvalidDataException("An accepted continuity direction is invalid.");
                guidance.Append(label).Append(value);
            }
        }

        static string EntryName(GenerationInputContinuityEntry entry)
        {
            if (entry.Id == Guid.Empty)
                throw new InvalidDataException("An accepted continuity entry is missing its identity.");
            ValidateText(entry.Name, VisualBible.MaxNameLength, true);
            return entry.Name;
        }
    }

    private static IReadOnlyList<GenerationInputVisualEntry> ResolveVisualEntries(
        GenerationInputSnapshot snapshot, GenerationInputPanel panel)
    {
        if (snapshot.VisualBible is not { } bible)
        {
            if (panel.VisualEntryIds.Count != 0)
                throw new InvalidDataException("The selected visual guidance is missing.");
            return [];
        }

        var selectedIds = snapshot.Panels.SelectMany(input => input.VisualEntryIds).ToHashSet();
        if (bible.Revision < 1 || bible.Entries.Count is < 1 or > VisualBible.MaxEntries ||
            bible.Entries.Count != selectedIds.Count || !selectedIds.SetEquals(bible.Entries.Select(entry => entry.Id)) ||
            panel.VisualEntryIds.Count > VisualBible.MaxEntriesPerPanel ||
            panel.VisualEntryIds.Distinct().Count() != panel.VisualEntryIds.Count)
            throw new InvalidDataException("The creative context visual guidance selection is invalid.");

        var entries = bible.Entries.Where(entry => panel.VisualEntryIds.Contains(entry.Id)).ToArray();
        foreach (var entry in entries)
        {
            if (!Guid.TryParseExact(entry.Id, "D", out var id) || id == Guid.Empty ||
                entry.Version < 1 || !Enum.IsDefined(entry.Kind) ||
                entry.References.Count > VisualBible.MaxReferencesPerEntry ||
                (entry.Kind == VisualBibleKind.Character
                    ? entry.CharacterId is null || !panel.CharacterIds.Contains(entry.CharacterId)
                    : entry.CharacterId is not null || entry.Outfit is not null || entry.Expression is not null))
                throw new InvalidDataException("A selected visual entry is invalid for this panel.");
            ValidateText(entry.Name, VisualBible.MaxNameLength, true);
            ValidateText(entry.Guidance, VisualBible.MaxGuideLength, true);
            ValidateText(entry.Outfit, VisualBible.MaxDetailLength, false);
            ValidateText(entry.Expression, VisualBible.MaxDetailLength, false);
        }
        return entries;
    }

    private static void ValidateText(string? value, int limit, bool required)
    {
        if ((required && string.IsNullOrWhiteSpace(value)) || value?.Length > limit)
            throw new InvalidDataException("The creative context contains missing or oversized text.");
    }
}
