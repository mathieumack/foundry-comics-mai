using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Services;

public sealed record BoardPanelContext(string Version, string? StoryContext, string Prompt,
    IReadOnlyList<GenerationInputCharacter> Characters);

/// <summary>Builds task-scoped context from accepted inputs, never from a growing chat history.</summary>
public static class BoardContextBuilder
{
    public const string Version = "board-context/1";
    public const int MaxContextCharacters = 16000;
    public const int MaxPromptCharacters = 4000;
    public const int MaxIdentityCharacters = 2000;
    public const int MaxSelectedCharacters = 16;
    public const int MaxSelectedReferences = 16;

    public static BoardPanelContext Build(GenerationInputSnapshot snapshot, int panelNumber, string? revisedPrompt = null)
    {
        if (snapshot.Version is not (1 or 2) || snapshot.Panels.Count is < 1 or > 8 ||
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
        if (characters.SelectMany(character => character.References).DistinctBy(reference => reference.Id).Count() > MaxSelectedReferences)
            throw new InvalidDataException("The creative context has too many selected references.");
        return new(Version, snapshot.Context, prompt, characters);
    }

    private static void ValidateText(string? value, int limit, bool required)
    {
        if ((required && string.IsNullOrWhiteSpace(value)) || value?.Length > limit)
            throw new InvalidDataException("The creative context contains missing or oversized text.");
    }
}
