using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed class ComicStoryboardService(MaiImageGeneratorDbContext dbContext)
{
    public static ComicStoryboardWorkspace? Read(ProjectDocument project)
    {
        var draft = project.ComicStoryboardJson is { } json
            ? JsonSerializer.Deserialize<ComicStoryboardDraft>(json, JsonSerializerOptions.Web)
            : null;
        var script = ProjectService.ReadComicScript(project);
        if (script is null && draft is null)
            return null;
        if (script is null || script.SchemaVersion != ComicScriptDraft.CurrentSchemaVersion ||
            script.Revision < 1 || !Enum.IsDefined(script.Brief.ReadingDirection) ||
            draft is not null && (draft.SchemaVersion != ComicStoryboardDraft.CurrentSchemaVersion || !Enum.IsDefined(draft.Template)))
            throw new DbUpdateConcurrencyException();

        var panels = script.Scenes.OrderBy(scene => scene.Order)
            .SelectMany(scene => scene.Panels.OrderBy(panel => panel.Order)
                .Select(panel => new ComicStoryboardSourcePanel(scene.Id, panel.Id, scene.Order, panel.Order, panel.Framing, panel.Dialogue)))
            .ToArray();
        var layouts = Enum.GetValues<BoardTemplate>().ToDictionary(template => template,
            template => ComicStoryboardLayouts.Resolve(template, panels.Length, script.Brief.ReadingDirection));
        var defaultTemplate = panels.Length switch
        {
            <= 3 => BoardTemplate.Storyline,
            <= 5 => BoardTemplate.Dynamic1,
            _ => BoardTemplate.Standard
        };
        var previouslyOmitted = draft?.OmittedPanelIds.ToHashSet() ?? [];
        var retained = (draft?.Placements.Select(panel => panel.PanelId) ?? [])
            .Union(panels.Select(panel => panel.PanelId).Where(id => !previouslyOmitted.Contains(id))).ToArray();

        return new(script.Revision, script.Brief.ReadingDirection, defaultTemplate, panels, layouts, retained, draft);
    }

    public async Task<ComicStoryboardWorkspace> SaveAsync(
        ProjectDocument project, ComicStoryboardSaveRequest request, CancellationToken cancellationToken)
    {
        var workspace = Read(project);
        if (workspace is null || workspace.ScriptRevision != request.ScriptRevision ||
            (workspace.Draft?.Revision ?? 0) != request.Revision)
            throw new DbUpdateConcurrencyException();
        if (request.SchemaVersion != ComicStoryboardDraft.CurrentSchemaVersion ||
            !workspace.Layouts.TryGetValue(request.Template, out var layout))
            throw new ArgumentException("Unsupported storyboard schema or template.");

        if (request.Placements is not { Count: > 0 } placements || placements.Count > layout.Slots.Count)
            throw new ArgumentException("Map at least one panel and no more than the template can hold.");

        var sources = workspace.SourcePanels.ToDictionary(panel => panel.PanelId);
        HashSet<Guid> assigned = [];
        HashSet<int> usedSlots = [];
        foreach (var placement in placements)
        {
            if (placement is null || !sources.TryGetValue(placement.PanelId, out var source) || placement.SceneId != source.SceneId ||
                !assigned.Add(placement.PanelId) || placement.Slot < 1 || placement.Slot > layout.Slots.Count ||
                !usedSlots.Add(placement.Slot))
                throw new ArgumentException("Each placement must use a distinct slot and a distinct panel from the saved script.");
            if (placement.FramingNotes?.Length > ComicStoryboardDraft.MaxFramingLength ||
                placement.TextSafeArea?.FitsPanel() == false)
                throw new ArgumentException("Framing notes are too long or a text-safe area is outside its panel.");
        }

        var removed = workspace.RetainedPanelIds.Where(id => !assigned.Contains(id)).ToHashSet();
        if (request.ConfirmedDiscardedPanelIds is not { } confirmed ||
            removed.Count != confirmed.Count || !removed.SetEquals(confirmed))
            throw new ArgumentException("Confirm exactly the panels that will be removed from the storyboard.");

        var omitted = workspace.SourcePanels.Where(panel => !assigned.Contains(panel.PanelId)).Select(panel => panel.PanelId).ToArray();
        var saved = new ComicStoryboardDraft(request.SchemaVersion, checked(request.Revision + 1), workspace.ScriptRevision,
            request.Template, placements.OrderBy(panel => panel.Slot).ToArray(), omitted);
        project.ComicStoryboardJson = JsonSerializer.Serialize(saved, JsonSerializerOptions.Web);
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        return workspace with { Draft = saved, RetainedPanelIds = saved.Placements.Select(panel => panel.PanelId).ToArray() };
    }
}
