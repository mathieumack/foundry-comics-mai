using System.Net;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Pages;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Xunit;

namespace MaiImageGenerator.Tests;

// Studio is the only creation and editing entry: query-driven entries, older boards and the retained lettering editor.
public sealed partial class StudioRenderingTests
{
    public sealed class ProbeStudio : AssistantStudio
    {
        [Parameter] public string? Type { get; set; }
        [Parameter] public bool Inspiration { get; set; }
        [Parameter] public Guid? Board { get; set; }

        protected override Task OnParametersSetAsync()
        {
            RequestedType = Type;
            Inspired = Inspiration;
            RequestedBoardId = Board;
            return base.OnParametersSetAsync();
        }
    }

    [Theory]
    [InlineData("book", "Démarrer et préparer mon livre")]
    [InlineData("BOOK", "Démarrer et préparer mon livre")]
    [InlineData("comic", "Démarrer et préparer ma BD")]
    [InlineData(null, "Démarrer et préparer ma BD")]
    [InlineData("unknown", "Démarrer et préparer ma BD")]
    public async Task CreationQuery_PreselectsTheStoryType_WithoutCreatingOrCallingAnything(string? type, string button)
    {
        await using var fixture = new Fixture(new FakeApi());
        var root = await fixture.RenderRouted(null, type);

        Assert.Contains(button, await fixture.Html(root));
        Assert.Null(fixture.Api.Created);
        Assert.All(fixture.Api.Calls, call => Assert.StartsWith("GET ", call));
        Assert.Empty(fixture.Js.Requests);
    }

    [Fact]
    public async Task InspirationQuery_FillsTheComposerOnce_NeverOverwritesTheAuthor_AndNeverStartsPreparation()
    {
        await using var fixture = new Fixture(new FakeApi());
        var root = await fixture.RenderRouted(null, "book", inspire: true);

        Assert.Equal(StudioInspirations.At(0), fixture.Field("idea"));
        Assert.Contains(StudioInspirations.At(0), await fixture.Html(root));
        await fixture.OnUi(() => ((IComponent)fixture.Component!).SetParametersAsync(ParameterView.Empty));
        Assert.Equal(StudioInspirations.At(0), fixture.Field("idea"));
        await fixture.Set("idea", "Mon idée à moi");
        await fixture.OnUi(() => ((IComponent)fixture.Component!).SetParametersAsync(ParameterView.Empty));
        Assert.Equal("Mon idée à moi", fixture.Field("idea"));
        Assert.Null(fixture.Api.Created);
        Assert.All(fixture.Api.Calls, call => Assert.StartsWith("GET ", call));
        Assert.Empty(fixture.Js.Requests);
    }

    [Fact]
    public async Task RequestedBoard_IsSelectedWhenItBelongsToTheRoutedProject()
    {
        await using var fixture = new Fixture(new FakeApi { HasBoard = true });
        var root = await fixture.RenderRouted(ProjectId, board: BoardId);
        await fixture.WaitForArtwork();

        Assert.Equal(BoardId, Assert.IsType<Guid>(fixture.Field("selectedBoard")));
        Assert.DoesNotContain("n'appartient pas à cette histoire", await fixture.Html(root));
    }

    [Fact]
    public async Task RequestedBoard_FromAnotherProjectIsRefusedExplicitlyAndLatestBoardRemains()
    {
        await using var fixture = new Fixture(new FakeApi { HasBoard = true });
        var root = await fixture.RenderRouted(ProjectId, board: Guid.NewGuid());
        await fixture.WaitForArtwork();

        var html = await fixture.Html(root);
        Assert.Contains("La planche demandée n'appartient pas à cette histoire.", html);
        Assert.Equal(BoardId, Assert.IsType<Guid>(fixture.Field("selectedBoard")));
        Assert.All(fixture.Api.Calls, call => Assert.StartsWith("GET ", call));
    }

    [Fact]
    public async Task OlderFreeBoardProject_WithoutScript_OpensWithBoardNarrationExportAndLetteringActions()
    {
        await using var fixture = new Fixture(new FakeApi { HasBoard = true, Pristine = true });
        var root = await fixture.RenderRouted(ProjectId);
        await fixture.WaitForArtwork();

        var html = await fixture.Html(root);
        Assert.Contains("ancienne planche libre", html);
        Assert.Contains("Saved board", html);
        Assert.Contains(">Écouter<", html);
        Assert.Contains(">Exporter<", html);
        Assert.Contains("Modifier le lettrage de la planche", html);
        Assert.DoesNotContain("Atelier classique", html);
        Assert.All(fixture.Api.Calls, call => Assert.StartsWith("GET ", call));
    }

    [Fact]
    public async Task Lettering_IsReachableFromTheBoard_LoadsOnRequest_GuardsUnsavedWork_AndRefreshesThePngOnSave()
    {
        var api = new FakeApi { HasBoard = true, LetteringWarningsHeader = "1:text-overflow", Lettering = LetteringFixture() };
        await using var fixture = new Fixture(api);
        var root = await fixture.RenderRouted(ProjectId);
        await fixture.WaitForArtwork();

        Assert.Contains("Modifier le lettrage de la planche", await fixture.Html(root));
        Assert.Equal(0, api.LetteringReads);

        await fixture.Call("OpenLetteringAsync", [null]);
        var editor = await WaitForEditor(fixture, root);
        Assert.Equal(1, api.LetteringReads);
        Assert.Contains("Lettrage spatial de la planche", await fixture.Html(root));

        await fixture.CallChild(editor, "AddAsync", LetteringKind.Caption);
        Assert.True(Assert.IsType<bool>(fixture.Field("letteringDirty")));
        Assert.True(Assert.IsType<bool>(fixture.Property("HasUnsavedWork")));
        var dirtyHtml = await fixture.Html(root);
        Assert.Matches("<select id=\"assistant-board\"[^>]*disabled", dirtyHtml);
        Assert.Matches("disabled[^>]*>Fermer le lettrage", dirtyHtml);

        var blocks = Assert.IsType<List<BoardLetteringBlock>>(EditorField(editor, "blocks"));
        await fixture.CallChild(editor, "UpdateAsync", blocks[^1] with { Text = "Épilogue" });
        await fixture.CallChild(editor, "SaveAsync");

        Assert.Equal(["PUT " + $"/api/projects/{ProjectId:D}/boards/{BoardId:D}/lettering"], api.LetteringWrites);
        Assert.Equal(2, Assert.IsType<BoardLetteringWorkspace>(api.Lettering).Layer!.Revision);
        Assert.Equal("Épilogue", api.Lettering.Layer!.Blocks[^1].Text);
        Assert.False(Assert.IsType<bool>(fixture.Field("letteringDirty")));
        Assert.Equal(2, Assert.IsType<int>(fixture.Field("minimumLetteringRevision")));
        await fixture.Until(() => fixture.Field("boardImage") is string);
        var savedHtml = await fixture.Html(root);
        Assert.Contains("Bloc 1 : du texte ne tient pas.", savedHtml);
        Assert.DoesNotMatch("<select id=\"assistant-board\"[^>]*disabled", savedHtml);
    }

    [Fact]
    public async Task Lettering_ForASelectedPanelOpensTheEditorOnThatPanel()
    {
        var api = new FakeApi { HasBoard = true, Lettering = LetteringFixture() };
        await using var fixture = new Fixture(api);
        var root = await fixture.RenderRouted(ProjectId);
        await fixture.WaitForArtwork();

        await fixture.Call("ToggleSelection", PanelId.ToString("D"));
        var html = await fixture.Html(root);
        Assert.Contains("Lettrage de la case 1", html);

        await fixture.Call("OpenLetteringAsync", [1]);
        var editor = await WaitForEditor(fixture, root);
        Assert.Equal(1, Assert.IsType<int>(EditorField(editor, "panelNumber")));
        Assert.Equal(1, api.LetteringReads);
    }

    [Fact]
    public async Task Lettering_LoadFailureIsExplicitAndNeverReplacesTheSavedLayer()
    {
        var api = new FakeApi { HasBoard = true, Lettering = LetteringFixture() };
        await using var fixture = new Fixture(api);
        var root = await fixture.RenderRouted(ProjectId);
        await fixture.WaitForArtwork();
        api.Lettering = LetteringFixture() with { SchemaVersion = 99 };

        await fixture.Call("OpenLetteringAsync", [null]);
        await WaitForEditor(fixture, root);

        Assert.Contains("Impossible de charger le lettrage de cette planche.", await fixture.Html(root));
        Assert.Empty(api.LetteringWrites);
    }

    private static BoardLetteringWorkspace LetteringFixture() =>
        new(1, 1, 2, [new(1, PanelId, new(0, 0), [new("ada", "Ada")]), new(2, SecondPanelId, new(0, 1), [])],
            new(1, 1, [new(Guid.NewGuid(), 1, PanelId, 1, LetteringKind.Speech, "Où sont les clés ?",
                new(75, 40, 620, 220), LetteringFont.SansSerif, 40, new("ada", 500, 300))]),
            BoardLetteringImportStatus.Unavailable, []);

    private static async Task<BoardLetteringEditor> WaitForEditor(Fixture fixture, HtmlRootComponent root)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            await fixture.Html(root);
            try
            {
                var editor = fixture.Child<BoardLetteringEditor>();
                if (!(bool)EditorField(editor, "loading")!) return editor;
            }
            catch (InvalidOperationException) { }
            await Task.Delay(10);
        }
        throw new TimeoutException("The retained lettering editor did not finish loading.");
    }

    private static object? EditorField(BoardLetteringEditor editor, string name) =>
        typeof(BoardLetteringEditor).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(editor);
}
