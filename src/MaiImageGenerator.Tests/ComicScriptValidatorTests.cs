using System.Text.Json;
using MaiImageGenerator.Shared.Comics;

namespace MaiImageGenerator.Tests;

public sealed class ComicScriptValidatorTests
{
    [Fact]
    public void ReorderAndRoundTrip_KeepStableIdsAndSeparateDialogue()
    {
        var draft = Draft();
        var first = draft.Scenes[0];
        var second = draft.Scenes[1];
        var panel = first.Panels[0];
        (draft.Scenes[0], draft.Scenes[1]) = (second, first);
        second.Order = 1;
        first.Order = 2;
        first.Panels.Remove(panel);
        second.Panels.Add(panel);
        first.Panels[0].Order = 1;
        panel.Order = 2;

        var restored = JsonSerializer.Deserialize<ComicScriptDraft>(
            JsonSerializer.Serialize(draft, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;

        Assert.Null(ComicScriptValidator.FindError(restored, ["pip", "moss"]));
        Assert.Equal(new[] { second.Id, first.Id }, restored.Scenes.Select(scene => scene.Id));
        var moved = restored.Scenes[0].Panels[1];
        Assert.Equal(panel.Id, moved.Id);
        Assert.Equal("pip", Assert.Single(moved.Characters).CharacterId);
        Assert.Equal("left", Assert.Single(moved.Characters).Position);
        Assert.Equal(new[] { "moss", "pip" }, moved.Dialogue!.Select(line => line.SpeakerId));
        Assert.Equal("Is the door open?", moved.Dialogue![0].Text);
        Assert.Equal("Two robots by a blue door", moved.ImagePrompt);
        Assert.Null(restored.Scenes[0].Panels[0].Dialogue);
    }

    [Theory]
    [InlineData("speaker", "unknown speaker")]
    [InlineData("character", "distinct characters from this project")]
    [InlineData("id", "non-empty and unique")]
    [InlineData("scene-order", "Scene order")]
    [InlineData("panel-order", "panel order")]
    [InlineData("dialogue-order", "dialogue order")]
    [InlineData("format", "incompatible with the selected format")]
    [InlineData("count", "total panel count")]
    public void InvalidContract_IsRejectedExplicitly(string change, string message)
    {
        var draft = Draft();
        var scene = draft.Scenes[0];
        var panel = scene.Panels[0];
        switch (change)
        {
            case "speaker": panel.Dialogue![0].SpeakerId = "not-a-project-character"; break;
            case "character": panel.Characters[0].CharacterId = "not-a-project-character"; break;
            case "id": scene.Panels[1] = new() { Id = panel.Id, Order = 2 }; break;
            case "scene-order": scene.Order = 2; break;
            case "panel-order": panel.Order = 2; break;
            case "dialogue-order": panel.Dialogue![0].Order = 2; break;
            case "format": draft.Brief.Format = ComicScriptFormat.Page; break;
            case "count": scene.Panels.RemoveAt(1); break;
        }

        Assert.Contains(message, ComicScriptValidator.FindError(draft, ["pip", "moss"]));
    }

    private static ComicScriptDraft Draft() => new()
    {
        Brief = new() { Format = ComicScriptFormat.Strip, TargetPanelCount = 3 },
        Scenes =
        [
            new()
            {
                Id = Guid.NewGuid(), Order = 1, Panels =
                [
                    new()
                    {
                        Id = Guid.NewGuid(), Order = 1, ImagePrompt = "Two robots by a blue door",
                        Characters = [new() { CharacterId = "pip", Position = "left" }],
                        Dialogue =
                        [
                            new() { Order = 1, SpeakerId = "moss", Text = "Is the door open?" },
                            new() { Order = 2, SpeakerId = "pip", Text = "Yes." }
                        ]
                    },
                    new() { Id = Guid.NewGuid(), Order = 2 }
                ]
            },
            new() { Id = Guid.NewGuid(), Order = 2, Panels = [new() { Id = Guid.NewGuid(), Order = 1 }] }
        ]
    };
}
