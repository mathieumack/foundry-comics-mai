using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Tests;

public sealed class ComicStoryboardLayoutTests
{
    [Theory]
    [InlineData(BoardTemplate.Standard, 3, 2, "00 01 10 11 20 21", "01 00 11 10 21 20")]
    [InlineData(BoardTemplate.Storyline, 1, 3, "00 01 02", "02 01 00")]
    [InlineData(BoardTemplate.Dynamic1, 3, 2, "00 01 10+ 20 21", "01 00 10+ 21 20")]
    [InlineData(BoardTemplate.Dynamic2, 3, 2, "00+ 10 11 20 21", "00+ 11 10 21 20")]
    public void NativeSlotsKeepTheirShapeAndFollowTheSavedReadingDirection(
        BoardTemplate template, int rows, int columns, string ltr, string rtl)
    {
        var left = ComicStoryboardLayouts.Resolve(template, 6, ComicReadingDirection.LeftToRight);
        var right = ComicStoryboardLayouts.Resolve(template, 6, ComicReadingDirection.RightToLeft);

        Assert.Equal((rows, columns), (left.Rows, left.Columns));
        Assert.Equal((rows, columns), (right.Rows, right.Columns));
        Assert.Equal(ltr, Describe(left));
        Assert.Equal(rtl, Describe(right));
    }

    [Fact]
    public void StandardFitsAnEightPanelScriptWithoutChangingOtherTemplateCapacities()
    {
        var layout = ComicStoryboardLayouts.Resolve(BoardTemplate.Standard, 8, ComicReadingDirection.RightToLeft);
        Assert.Equal((4, 2), (layout.Rows, layout.Columns));
        Assert.Equal("01 00 11 10 21 20 31 30", Describe(layout));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ComicStoryboardLayouts.Resolve((BoardTemplate)999, 8, ComicReadingDirection.LeftToRight));
    }

    private static string Describe(BoardTemplateDefinition layout) => string.Join(' ',
        layout.Slots.Select(slot => $"{slot.Row}{slot.Column}{(slot.ColumnSpan > 1 ? "+" : "")}"));
}
