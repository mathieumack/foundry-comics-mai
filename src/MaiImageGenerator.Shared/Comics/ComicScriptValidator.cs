namespace MaiImageGenerator.Shared.Comics;

public static class ComicScriptValidator
{
    public static string? FindError(ComicScriptDraft draft, IEnumerable<string> projectCharacterIds)
    {
        if (draft.SchemaVersion != ComicScriptDraft.CurrentSchemaVersion || draft.Revision < 0)
            return "Unsupported script schema or invalid draft revision.";

        if (FindBriefError(draft.Brief) is { } error)
            return error;

        if (!HasValidOrder(draft.Scenes, scene => scene.Order))
            return "Scene order must be consecutive and match the listed order.";
        if (draft.Scenes.Count == 0 || draft.Scenes.Any(scene => scene.Panels is null || scene.Panels.Count == 0) ||
            draft.Scenes.Sum(scene => scene.Panels.Count) != draft.Brief.TargetPanelCount)
            return "Every scene needs a panel, and the total panel count must match the selected format and length.";

        var ids = new HashSet<Guid>();
        var characterIds = projectCharacterIds.ToHashSet(StringComparer.Ordinal);
        foreach (var scene in draft.Scenes)
        {
            if (scene.Id == Guid.Empty || !ids.Add(scene.Id))
                return "Scene and panel IDs must be non-empty and unique.";
            if (!HasValidOrder(scene.Panels, panel => panel.Order))
                return $"Scene {scene.Order}: panel order must be consecutive and match the listed order.";

            foreach (var panel in scene.Panels)
            {
                if (panel.Id == Guid.Empty || !ids.Add(panel.Id))
                    return "Scene and panel IDs must be non-empty and unique.";

                var position = $"Scene {scene.Order}, panel {panel.Order}";
                var visibleCharacters = new HashSet<string>(StringComparer.Ordinal);
                if (panel.Characters is null || panel.Characters.Any(character =>
                        character is null || !characterIds.Contains(character.CharacterId) ||
                        !visibleCharacters.Add(character.CharacterId)))
                    return $"{position}: visible characters must be distinct characters from this project.";

                if (panel.Dialogue is not { } dialogue)
                    continue;
                if (!HasValidOrder(dialogue, line => line.Order))
                    return $"{position}: dialogue order must be consecutive and match the listed order.";
                if (dialogue.Any(line => !characterIds.Contains(line.SpeakerId)))
                    return $"{position}: dialogue contains an unknown speaker.";
                if (dialogue.Any(line => string.IsNullOrWhiteSpace(line.Text)))
                    return $"{position}: dialogue lines must not be blank.";
            }
        }

        return null;
    }

    public static string? FindBriefError(ComicScriptBrief? brief)
    {
        if (brief is null || string.IsNullOrWhiteSpace(brief.Audience) || string.IsNullOrWhiteSpace(brief.GenreTone) ||
            !Enum.IsDefined(brief.ReadingDirection))
            return "The brief needs an audience, genre/tone, and valid reading direction.";
        if (!Enum.IsDefined(brief.Format) || brief.TargetPanelCount is < 1 or > 8 ||
            brief.Format != ComicScriptFormat.Custom && brief.TargetPanelCount != (int)brief.Format)
            return "The target panel count is incompatible with the selected format.";

        return null;
    }

    private static bool HasValidOrder<T>(List<T>? items, Func<T, int> getOrder) where T : class =>
        items is not null && items.Select((item, index) => item is not null && getOrder(item) == index + 1).All(valid => valid);
}
