using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Services;

internal static class ComicPacingService
{
    public static ComicPacingOptions Derive(ProjectDocument project, int scriptRevision, int storyboardRevision)
    {
        var script = ProjectService.ReadComicScript(project);
        if (script is null || scriptRevision < 1 || script.Revision != scriptRevision)
            throw new ComicEditorialConflictException("Reload the saved script before requesting pacing options.");

        if (ComicScriptValidator.FindError(script, project.Characters.Select(character => character.Id)) is not null)
            throw new InvalidDataException("The saved script is not valid for a pacing comparison.");

        var workspace = ComicStoryboardService.Read(project)!;
        var draft = workspace.Draft;
        if ((draft?.Revision ?? 0) != storyboardRevision)
            throw new ComicEditorialConflictException("Reload the saved storyboard before requesting pacing options.");

        var sourceIds = workspace.SourcePanels.Select(panel => panel.PanelId).ToArray();
        if (draft?.ScriptRevision == scriptRevision)
        {
            var slots = workspace.Layouts[draft.Template].Slots.Count;
            var sources = workspace.SourcePanels.ToDictionary(panel => panel.PanelId, panel => panel.SceneId);
            if (draft.Placements is not { Count: > 0 } placements || placements.Count > slots ||
                placements.Any(panel => panel is null || panel.Slot < 1 || panel.Slot > slots ||
                    !sources.TryGetValue(panel.PanelId, out var sceneId) || panel.SceneId != sceneId) ||
                placements.Select(panel => panel.Slot).Distinct().Count() != placements.Count ||
                placements.Select(panel => panel.PanelId).Distinct().Count() != placements.Count)
                throw new InvalidDataException("The saved storyboard has invalid panel placements.");

            sourceIds = placements.OrderBy(panel => panel.Slot).Select(panel => panel.PanelId).ToArray();
        }

        ComicPacingOption Option(ComicPacingKind kind, BoardTemplate template)
        {
            var count = Math.Min(sourceIds.Length, workspace.Layouts[template].Slots.Count);
            // Sample in reading order, retaining the opening and closing beats when reducing the count.
            var ids = count == 1 ? [sourceIds[0]] : Enumerable.Range(0, count)
                .Select(index => sourceIds[index * (sourceIds.Length - 1) / (count - 1)]).ToArray();
            return new(kind, template, ids);
        }

        return new(Guid.Parse(project.Id), scriptRevision, storyboardRevision, workspace.ReadingDirection,
        [
            Option(ComicPacingKind.Fast, BoardTemplate.Storyline),
            Option(ComicPacingKind.Suspense, BoardTemplate.Dynamic1),
            Option(ComicPacingKind.Emotion,
                sourceIds.Length > workspace.Layouts[BoardTemplate.Dynamic2].Slots.Count ? BoardTemplate.Standard : BoardTemplate.Dynamic2)
        ]);
    }
}
