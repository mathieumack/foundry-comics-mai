namespace MaiImageGenerator.Shared.Comics;

public static class ComicContinuityRules
{
    public static IEnumerable<ContinuityWarning> Evaluate(ComicScriptDraft script, IReadOnlyList<PanelContinuity> states)
    {
        var byPanel = states.ToDictionary(state => (state.SceneId, state.PanelId));
        foreach (var scene in script.Scenes)
        {
            for (var index = 1; index < scene.Panels.Count; index++)
            {
                var previous = scene.Panels[index - 1].Id;
                var next = scene.Panels[index].Id;
                if (byPanel.GetValueOrDefault((scene.Id, previous))?.After?.VisibleCharacters is not { } after ||
                    byPanel.GetValueOrDefault((scene.Id, next))?.Before?.VisibleCharacters is not { } before)
                    continue;

                var nextCharacters = before.ToDictionary(character => character.CharacterId, StringComparer.Ordinal);
                var nextHeldProps = before.SelectMany(character => character.HeldPropIds ?? []).ToHashSet();
                foreach (var from in after)
                {
                    if (!nextCharacters.TryGetValue(from.CharacterId, out var to))
                        continue;

                    ContinuityWarningKey Key(ContinuityWarningKind kind, Guid? propId = null) =>
                        new(kind, scene.Id, previous, next, from.CharacterId, propId);

                    if (from.HeldPropIds is { } held && to.HeldPropIds is not null)
                    {
                        foreach (var propId in held.Where(id => !nextHeldProps.Contains(id)))
                            yield return new(Key(ContinuityWarningKind.DisappearingProp, propId));
                    }

                    if (from.Outfit is { } fromOutfit && to.Outfit is { } toOutfit &&
                        !string.Equals(fromOutfit, toOutfit, StringComparison.OrdinalIgnoreCase))
                        yield return new(Key(ContinuityWarningKind.OutfitChange), FromOutfit: fromOutfit, ToOutfit: toOutfit);

                    if (from.Movement is { } fromMovement && to.Movement is { } toMovement && fromMovement != toMovement)
                        yield return new(Key(ContinuityWarningKind.DirectionReversal), FromMovement: fromMovement, ToMovement: toMovement);
                }
            }
        }
    }
}
