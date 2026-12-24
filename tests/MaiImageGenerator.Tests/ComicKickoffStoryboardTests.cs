using System.Text.Json;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Tests;

public sealed class ComicKickoffStoryboardTests
{
    [Theory]
    [InlineData(BoardTemplate.Standard, ComicScriptFormat.Page, 6)]
    [InlineData(BoardTemplate.Storyline, ComicScriptFormat.Strip, 3)]
    [InlineData(BoardTemplate.Dynamic1, ComicScriptFormat.DynamicPage, 5)]
    [InlineData(BoardTemplate.Dynamic2, ComicScriptFormat.DynamicPage, 5)]
    public void SharedTemplateBriefAndStoryboardAgreeAndManualPlacementValidationAcceptsThem(
        BoardTemplate template, ComicScriptFormat format, int count)
    {
        var brief = ComicScriptBrief.FromTemplate("  A beacon.  ", template);
        Assert.Equal("A beacon.", brief.Idea);
        Assert.Equal(format, brief.Format);
        Assert.Equal(count, brief.TargetPanelCount);
        var script = Script(count) with { Brief = brief };
        var storyboard = ComicStoryboardInitializer.Create(script, template);
        Assert.Equal(1, storyboard.Revision);
        Assert.Equal(script.Revision, storyboard.ScriptRevision);
        Assert.Null(storyboard.Approval);
        Assert.Null(storyboard.SubmittedApprovalId);
        Assert.Equal(Enumerable.Range(1, count), storyboard.Placements.Select(placement => placement.Slot));
        Assert.Empty(storyboard.OmittedPanelIds);
        Assert.Equal(800, storyboard.Placements[0].FramingNotes!.Length);
        Assert.All(storyboard.Placements.Where((_, index) => index % 2 == 0),
            placement => Assert.Equal(new ComicStoryboardTextArea(8, 8, 65, 20), placement.TextSafeArea));
        Assert.All(storyboard.Placements.Where((_, index) => index % 2 == 1), placement => Assert.Null(placement.TextSafeArea));
        Assert.All(storyboard.Placements.Where(placement => placement.TextSafeArea is not null),
            placement => Assert.True(placement.TextSafeArea!.FitsPanel()));
        var workspace = ComicStoryboardService.Read(new ProjectDocument
        {
            ComicScriptJson = ComicScriptStorage.Serialize(script),
            ComicStoryboardJson = JsonSerializer.Serialize(storyboard, JsonSerializerOptions.Web)
        })!;
        Assert.Equal(count, ComicStoryboardService.ValidatePlacements(workspace, workspace.Layouts[template], storyboard.Placements).Count);
    }

    [Theory]
    [InlineData(ComicReadingDirection.LeftToRight, 0)]
    [InlineData(ComicReadingDirection.RightToLeft, 1)]
    public void InitializerOrdersAcrossScenesAndUsesReadingOrderSlots(ComicReadingDirection direction, int firstColumn)
    {
        var script = Script(6);
        script.Brief.ReadingDirection = direction;
        var expected = script.Scenes.SelectMany(scene => scene.Panels).Select(panel => panel.Id).ToArray();
        script.Scenes.Reverse();
        foreach (var scene in script.Scenes) scene.Panels.Reverse();
        var storyboard = ComicStoryboardInitializer.Create(script, BoardTemplate.Standard);
        Assert.Equal(expected, storyboard.Placements.Select(placement => placement.PanelId));
        Assert.Equal(Enumerable.Range(1, 6), storyboard.Placements.Select(placement => placement.Slot));
        Assert.Equal(firstColumn, ComicStoryboardLayouts.Resolve(BoardTemplate.Standard, 6, direction).Slots[0].Column);
        Assert.Equal(JsonSerializer.Serialize(storyboard),
            JsonSerializer.Serialize(ComicStoryboardInitializer.Create(script, BoardTemplate.Standard)));
    }

    [Fact]
    public void ExcessPanelsAreExplicitlyOmittedAndStandardCanUseItsExistingExpandedLayout()
    {
        var script = Script(8);
        var expected = script.Scenes.SelectMany(scene => scene.Panels).Select(panel => panel.Id).ToArray();
        var dynamic = ComicStoryboardInitializer.Create(script, BoardTemplate.Dynamic2);
        Assert.Equal(expected.Take(5), dynamic.Placements.Select(placement => placement.PanelId));
        Assert.Equal(expected.Skip(5), dynamic.OmittedPanelIds);
        var standard = ComicStoryboardInitializer.Create(script, BoardTemplate.Standard);
        Assert.Equal(8, standard.Placements.Count);
        Assert.Empty(standard.OmittedPanelIds);
    }

    private static ComicScriptDraft Script(int count)
    {
        var panels = Enumerable.Range(1, count).Select(number => new ComicScriptPanel
        {
            Id = Guid.NewGuid(), Order = number, Framing = number == 1 ? new string('x', 801) : "Wide",
            Dialogue = number % 2 == 1 ? [new() { Order = 1, SpeakerId = "lea", Text = "There!" }] : []
        }).ToArray();
        var split = count / 2;
        foreach (var (panel, index) in panels.Skip(split).Select((panel, index) => (panel, index))) panel.Order = index + 1;
        return new()
        {
            Revision = 1, Brief = new() { Format = ComicScriptFormat.Custom, TargetPanelCount = count },
            Scenes = [new() { Id = Guid.NewGuid(), Order = 1, Panels = panels.Take(split).ToList() },
                new() { Id = Guid.NewGuid(), Order = 2, Panels = panels.Skip(split).ToList() }]
        };
    }
}
