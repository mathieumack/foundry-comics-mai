using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Services;

public sealed record BoardPanelContext(string Version, string? StoryContext, string Prompt,
    IReadOnlyList<GenerationInputCharacter> Characters, IReadOnlyList<GenerationInputVisualEntry> VisualEntries)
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
    public const int MaxContextCharacters = 16000;
    public const int MaxPromptCharacters = 4000;
    public const int MaxIdentityCharacters = 2000;
    public const int MaxSelectedCharacters = 16;
    public const int MaxSelectedReferences = 16;

    public static string GetVersion(GenerationInputSnapshot snapshot) =>
        snapshot.Version == 3 ? VisualBibleVersion : Version;

    public static BoardPanelContext Build(GenerationInputSnapshot snapshot, int panelNumber, string? revisedPrompt = null)
    {
        if (snapshot.Version is not (1 or 2 or 3) || snapshot.Panels.Count is < 1 or > 8 ||
            (snapshot.Version == 3) != (snapshot.VisualBible is not null) ||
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
        var context = new BoardPanelContext(GetVersion(snapshot), snapshot.Context, prompt, characters, visualEntries);
        if (context.GetReferences().Count > MaxSelectedReferences)
            throw new InvalidDataException("The creative context has too many selected references.");
        return context;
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
