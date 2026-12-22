using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Comics;

public sealed class ApprovedComicStoryboard
{
    public Guid ApprovalId { get; init; }
    public int ScriptRevision { get; init; }
    public int StoryboardRevision { get; init; }
    public DateTimeOffset ApprovedAt { get; init; }
    public BoardTemplate Template { get; init; }
    public ComicReadingDirection ReadingDirection { get; init; }
    public int Columns { get; init; }
    public int Rows { get; init; }
    public List<ApprovedComicPanel> Placements { get; init; } = [];

    public BoardTemplateDefinition GetLayout(int panelCount)
    {
        if (ApprovalId == Guid.Empty || ScriptRevision < 1 || StoryboardRevision < 1 || ApprovedAt == default ||
            !Enum.IsDefined(Template) || !Enum.IsDefined(ReadingDirection) ||
            Columns is < 1 or > 3 || Rows is < 1 or > 4 ||
            panelCount is < 1 or > 8 || Placements.Count != panelCount)
            throw new InvalidDataException("The accepted storyboard approval is invalid.");

        var previousSlot = 0;
        var occupied = new HashSet<(int Row, int Column)>();
        var panels = new HashSet<Guid>();
        foreach (var panel in Placements)
        {
            if (panel.Slot <= previousSlot || panel.Slot > Rows * Columns ||
                panel.SceneId == Guid.Empty || panel.PanelId == Guid.Empty || !panels.Add(panel.PanelId) ||
                panel.Row < 0 || panel.Row >= Rows || panel.RowSpan < 1 || panel.RowSpan > Rows - panel.Row ||
                panel.Column < 0 || panel.Column >= Columns || panel.ColumnSpan < 1 || panel.ColumnSpan > Columns - panel.Column)
                throw new InvalidDataException("The accepted storyboard placement is invalid.");
            previousSlot = panel.Slot;
            for (var row = panel.Row; row < panel.Row + panel.RowSpan; row++)
            for (var column = panel.Column; column < panel.Column + panel.ColumnSpan; column++)
                if (!occupied.Add((row, column)))
                    throw new InvalidDataException("The accepted storyboard placements overlap.");
        }

        return new(Rows, Columns, Placements.Select(panel =>
            new BoardTemplateSlot(panel.Row, panel.Column, panel.ColumnSpan, panel.RowSpan)).ToArray());
    }
}

public sealed record ApprovedComicPanel(
    Guid SceneId, Guid PanelId, int Slot, int Row, int Column, int ColumnSpan, int RowSpan);
