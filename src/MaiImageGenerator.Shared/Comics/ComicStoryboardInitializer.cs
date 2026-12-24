using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Comics;

public static class ComicStoryboardInitializer
{
    private static readonly ComicStoryboardTextArea DialogueArea = new(8, 8, 65, 20);

    public static ComicStoryboardDraft Create(ComicScriptDraft script, BoardTemplate template)
    {
        var panels = script.Scenes.OrderBy(scene => scene.Order)
            .SelectMany(scene => scene.Panels.OrderBy(panel => panel.Order)
                .Select(panel => (Scene: scene, Panel: panel))).ToArray();
        var layout = ComicStoryboardLayouts.Resolve(template, panels.Length, script.Brief.ReadingDirection);
        var placements = panels.Take(layout.Slots.Count).Select((item, index) => new ComicStoryboardPlacement(
            item.Scene.Id, item.Panel.Id, index + 1,
            item.Panel.Framing is { Length: > ComicStoryboardDraft.MaxFramingLength } framing
                ? framing[..ComicStoryboardDraft.MaxFramingLength] : item.Panel.Framing,
            item.Panel.Dialogue is { Count: > 0 } ? DialogueArea : null)).ToArray();
        return new(ComicStoryboardDraft.CurrentSchemaVersion, 1, script.Revision, template, placements,
            panels.Skip(placements.Length).Select(item => item.Panel.Id).ToArray());
    }
}
