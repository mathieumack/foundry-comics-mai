using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Comics;

public sealed record ComicStoryboardDraft(
    int SchemaVersion,
    int Revision,
    int ScriptRevision,
    BoardTemplate Template,
    IReadOnlyList<ComicStoryboardPlacement> Placements,
    IReadOnlyList<Guid> OmittedPanelIds,
    ApprovedComicStoryboard? Approval = null,
    Guid? SubmittedApprovalId = null)
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxFramingLength = 800;
}

public sealed record ComicStoryboardPlacement(
    Guid SceneId,
    Guid PanelId,
    int Slot,
    string? FramingNotes,
    ComicStoryboardTextArea? TextSafeArea);

public sealed record ComicStoryboardTextArea(int X, int Y, int Width, int Height)
{
    public bool FitsPanel() =>
        X is >= 0 and < 100 && Y is >= 0 and < 100 &&
        Width > 0 && Width <= 100 - X && Height > 0 && Height <= 100 - Y;
}

public static class ComicStoryboardLayouts
{
    public static BoardTemplateDefinition Resolve(BoardTemplate template, int scriptPanelCount, ComicReadingDirection direction)
    {
        var native = BoardTemplateDefinitions.Get(template);
        var definition = template == BoardTemplate.Standard && scriptPanelCount > native.Slots.Count
            ? BoardTemplateDefinitions.Resolve(template, scriptPanelCount)
            : native;
        var rows = definition.Slots.OrderBy(slot => slot.Row);
        var ordered = direction switch
        {
            ComicReadingDirection.LeftToRight => rows.ThenBy(slot => slot.Column),
            ComicReadingDirection.RightToLeft => rows.ThenByDescending(slot => slot.Column),
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };
        return definition with { Slots = ordered.ToArray() };
    }
}
