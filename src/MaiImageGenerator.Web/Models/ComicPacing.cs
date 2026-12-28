using System.Text.Json.Serialization;

namespace MaiImageGenerator.Web.Models;

public enum ComicPacingKind { Fast = 1, Suspense, Emotion }

public sealed record ComicPacingOption(ComicPacingKind Kind, [property: JsonRequired] BoardTemplate Template,
    IReadOnlyList<Guid> PanelIds);

public sealed record ComicPacingOptions(Guid ProjectId, int ScriptRevision, [property: JsonRequired] int StoryboardRevision,
    [property: JsonRequired] ComicReadingDirection ReadingDirection, IReadOnlyList<ComicPacingOption> Options, string? PreviewVersion = null)
{
    public bool Matches(Guid projectId, ComicStoryboardWorkspace? workspace) =>
        workspace is not null && ProjectId == projectId && ScriptRevision > 0 && ScriptRevision == workspace.ScriptRevision &&
        StoryboardRevision == (workspace.Draft?.Revision ?? 0) && ReadingDirection == workspace.ReadingDirection;
}

public sealed record ComicPacingRevision(int ScriptRevision, int StoryboardRevision, string PreviewVersion);
public sealed record ComicPacingRemap(Guid PanelId, int Slot);
public sealed record ApplyComicPacingRequest(ComicPacingRevision Revision, ComicPacingOption Option,
    IReadOnlyList<ComicPacingRemap> Remaps, IReadOnlyList<Guid> ConfirmedDiscardedPanelIds);

internal sealed record ComicPacingComparison(
    ComicPacingOption Option, BoardTemplateDefinition Layout, bool FromStoryboard,
    IReadOnlyList<Guid> OriginalOrder, IReadOnlyDictionary<Guid, int> OriginalSlots,
    BoardTemplateDefinition? OriginalLayout, IReadOnlyList<Guid> Unmapped)
{
    public bool KeepsPosition(Guid id, int slot) => OriginalSlots.TryGetValue(id, out var before) && before == slot &&
        (OriginalLayout is null || OriginalLayout.Rows == Layout.Rows && OriginalLayout.Columns == Layout.Columns &&
            OriginalLayout.Slots[before - 1] == Layout.Slots[slot - 1]);

    public static bool TryBuild(ComicStoryboardWorkspace workspace, ComicPacingOptions options,
        out ComicPacingComparison[] comparisons)
    {
        comparisons = [];
        if (options.Options is not { Count: 3 } variants || variants.Any(option => option is null || !Enum.IsDefined(option.Kind)) ||
            variants.Select(option => option.Kind).Distinct().Count() != 3 ||
            !Enum.IsDefined(workspace.ReadingDirection) || workspace.SourcePanels is not { Count: >= 1 and <= 8 } panels ||
            panels.Any(panel => panel is null || panel.PanelId == Guid.Empty || panel.SceneId == Guid.Empty) ||
            panels.Select(panel => panel.PanelId).Distinct().Count() != panels.Count)
            return false;

        var sources = panels.ToDictionary(panel => panel.PanelId);
        var sourceOrder = panels.OrderBy(panel => panel.SceneOrder).ThenBy(panel => panel.PanelOrder)
            .Select(panel => panel.PanelId).ToArray();
        var saved = workspace.Draft;
        var fromStoryboard = saved?.ScriptRevision == workspace.ScriptRevision;
        var originalOrder = sourceOrder;
        var originalSlots = sourceOrder.Select((id, index) => (id, index)).ToDictionary(item => item.id, item => item.index + 1);
        BoardTemplateDefinition? originalLayout = null;
        if (saved is not null)
        {
            if (saved.Placements is not { Count: >= 1 and <= 8 } placements ||
                placements.Any(panel => panel is null || panel.PanelId == Guid.Empty || panel.SceneId == Guid.Empty))
                return false;

            if (fromStoryboard)
            {
                originalLayout = ValidatedLayout(workspace, saved.Template);
                if (originalLayout is null || placements.Any(panel => panel.Slot < 1 || panel.Slot > originalLayout.Slots.Count ||
                        !sources.TryGetValue(panel.PanelId, out var source) || panel.SceneId != source.SceneId) ||
                    placements.Select(panel => panel.Slot).Distinct().Count() != placements.Count ||
                    placements.Select(panel => panel.PanelId).Distinct().Count() != placements.Count)
                    return false;

                originalOrder = placements.OrderBy(panel => panel.Slot).Select(panel => panel.PanelId).ToArray();
                originalSlots = placements.ToDictionary(panel => panel.PanelId, panel => panel.Slot);
            }
        }

        var result = new List<ComicPacingComparison>(3);
        foreach (var option in variants.OrderBy(option => option.Kind))
        {
            var expectedTemplate = option.Kind switch
            {
                ComicPacingKind.Fast => BoardTemplate.Storyline,
                ComicPacingKind.Suspense => BoardTemplate.Dynamic1,
                _ => originalOrder.Length > BoardTemplateDefinitions.Get(BoardTemplate.Dynamic2).Slots.Count
                    ? BoardTemplate.Standard : BoardTemplate.Dynamic2
            };
            var layout = ValidatedLayout(workspace, option.Template);
            if (option.Template != expectedTemplate || layout is null || option.PanelIds is not { Count: > 0 } ids)
                return false;
            var count = Math.Min(originalOrder.Length, layout.Slots.Count);
            if (count == 1 ? ids.Count != 1 || ids[0] != originalOrder[0] :
                !ids.SequenceEqual(Enumerable.Range(0, count)
                    .Select(index => originalOrder[index * (originalOrder.Length - 1) / (count - 1)])))
                return false;

            var assigned = ids.ToHashSet();
            var unmapped = sourceOrder.Union(saved?.Placements.Select(panel => panel.PanelId) ?? [])
                .Where(id => !assigned.Contains(id)).ToArray();
            result.Add(new(option, layout, fromStoryboard, originalOrder, originalSlots, originalLayout, unmapped));
        }
        comparisons = result.ToArray();
        return true;
    }

    private static BoardTemplateDefinition? ValidatedLayout(ComicStoryboardWorkspace workspace, BoardTemplate template)
    {
        if (!Enum.IsDefined(template) || workspace.Layouts?.TryGetValue(template, out var returned) != true ||
            returned?.Slots is null)
            return null;

        var native = BoardTemplateDefinitions.Get(template);
        var layout = template == BoardTemplate.Standard && workspace.SourcePanels.Count > native.Slots.Count
            ? BoardTemplateDefinitions.Resolve(template, workspace.SourcePanels.Count)
            : native;
        var rows = layout.Slots.OrderBy(slot => slot.Row);
        var ordered = workspace.ReadingDirection == ComicReadingDirection.RightToLeft
            ? rows.ThenByDescending(slot => slot.Column) : rows.ThenBy(slot => slot.Column);
        return returned.Rows == layout.Rows && returned.Columns == layout.Columns && returned.Slots.SequenceEqual(ordered)
            ? returned : null;
    }
}
