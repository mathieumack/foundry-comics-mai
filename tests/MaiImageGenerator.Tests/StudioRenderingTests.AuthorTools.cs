using System.Reflection;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Models;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace MaiImageGenerator.Tests;

// The real Studio page, not the tool host alone: a book opened at /studio/{id} must reach its author tools.
public sealed partial class StudioRenderingTests
{
    private static object AuthorTool(string name) =>
        Enum.Parse(typeof(StudioAuthorTools).GetNestedType("AuthorTool", BindingFlags.NonPublic)!, name);

    private static BookChapterResponse PlannedChapter(int number) => new($"chapter-{number}", number, $"Chapter {number}", "Summary",
        "Events", "Continuity", null, null, GenerationStatus.Pending, null, null, null, GenerationStatus.Pending, null);

    [Fact]
    public async Task BookStudio_MountsOnlyTheBookAuthorTools()
    {
        await using var fixture = new Fixture(BookApi());
        var root = await fixture.Render(ProjectId);
        var html = await fixture.Html(root);

        Assert.Contains("Outils de l'auteur", html);
        Assert.Contains("Plan du livre", html);
        Assert.Contains("Détails et traces IA", html);
        Assert.DoesNotContain("Brouillon du storyboard", html);
        Assert.DoesNotContain("Bible visuelle", html);
        Assert.DoesNotContain("Planche libre", html);
        Assert.Single(fixture.Children<StudioAuthorTools>());
    }

    [Fact]
    public async Task BookStudio_ALegacyBookWithoutAPlanOrCharactersCreatesAChapterPlanForAChosenCount()
    {
        var api = BookApi();
        api.Pristine = true;
        api.BookPlan = new(GenerationStatus.Pending, false, null, [], Revision: 0);
        api.BookPlanResult = body => new(GenerationStatus.Completed, false, null,
            Enumerable.Range(1, body.GetProperty("chapterCount").GetInt32()).Select(PlannedChapter).ToArray(), Revision: 1);
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        Assert.Contains("Aucun chapitre préparé pour le moment.", await fixture.Html(root));
        Assert.DoesNotContain("Chapitre 1 ·", await fixture.Html(root));

        await fixture.CallChild(fixture.Child<StudioAuthorTools>(), "ToggleAsync", AuthorTool("BookPlan"));
        await fixture.Until(() => api.BookPlanReads >= 2);
        Assert.Contains("Aucun plan enregistré pour ce livre.", await fixture.Html(root));

        var tool = fixture.Child<BookPlanTool>();
        foreach (var invalid in new[] { "0", "31", "2.5", "" })
        {
            await fixture.CallChild(tool, "UpdateCount", new ChangeEventArgs { Value = invalid });
            await fixture.CallChild(tool, "RequestAsync");
            Assert.Contains("Saisissez un nombre entier de 1 à 30.", await fixture.Html(root));
        }

        Assert.Empty(api.BookPlanRequests);
        await fixture.CallChild(tool, "UpdateCount", new ChangeEventArgs { Value = "5" });
        await fixture.CallChild(tool, "RequestAsync");

        var request = Assert.Single(api.BookPlanRequests);
        Assert.Equal(5, request.GetProperty("chapterCount").GetInt32());
        Assert.False(request.GetProperty("kickoff").GetBoolean());
        Assert.DoesNotContain(api.Calls, call => call.Contains("/characters", StringComparison.Ordinal));
        var html = await fixture.Html(root);
        Assert.Contains("5 chapitre(s) enregistré(s). Révision 1.", html);
        Assert.Contains("Chapitre 5 · Chapter 5", html);
        Assert.DoesNotContain("Aucun chapitre préparé", html);
        Assert.Equal(ProjectId, ((ProjectResponse)fixture.Field("project")!).ProjectId);
    }

    [Fact]
    public async Task BookStudio_ReplacingAPlanNeedsConfirmation_AndABusyAssistantLocksTheAlreadyOpenTool()
    {
        var api = BookApi();
        api.BookPlanResult = _ => api.BookPlan! with { Chapters = Enumerable.Range(1, 3).Select(PlannedChapter).ToArray(), Revision = 8 };
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.CallChild(fixture.Child<StudioAuthorTools>(), "ToggleAsync", AuthorTool("BookPlan"));
        await fixture.Until(() => api.BookPlanReads >= 2);
        var tool = fixture.Child<BookPlanTool>();
        await fixture.CallChild(tool, "UpdateCount", new ChangeEventArgs { Value = "3" });

        await fixture.Set("busy", true);
        Assert.Contains("les outils sont verrouillés", await fixture.Html(root));
        await fixture.CallChild(tool, "RequestAsync");
        await fixture.CallChild(tool, "SubmitAsync");
        await fixture.CallChild(tool, "UpdateCount", new ChangeEventArgs { Value = "9" });
        Assert.DoesNotContain("Confirmer la recréation du plan", await fixture.Html(root));
        Assert.Empty(api.BookPlanRequests);

        await fixture.Set("busy", false);
        await fixture.Html(root);
        await fixture.CallChild(tool, "RequestAsync");
        Assert.Contains("Confirmer la recréation du plan", await fixture.Html(root));
        Assert.Empty(api.BookPlanRequests);
        await fixture.CallChild(tool, "SubmitAsync");
        await fixture.CallChild(tool, "SubmitAsync");

        var request = Assert.Single(api.BookPlanRequests);
        Assert.Equal(3, request.GetProperty("chapterCount").GetInt32());
        Assert.Contains("3 chapitre(s) enregistré(s). Révision 8.", await fixture.Html(root));
    }

    [Fact]
    public async Task BookStudio_TracesToolIsReachableAndReadOnly()
    {
        var api = BookApi();
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.CallChild(fixture.Child<StudioAuthorTools>(), "ToggleAsync", AuthorTool("Details"));

        var html = await fixture.Html(root);
        Assert.Contains("Lecture seule : provenance des requêtes du plan", html);
        Assert.Contains("Chapitre 1 · The moon garden", html);
        Assert.All(api.Calls, call => Assert.StartsWith("GET ", call));
    }

    [Fact]
    public async Task BookNarration_ChapterSwitchDisposesTheKeyedPlayer_AndLateAudioNeverPlays()
    {
        var api = BookApi();
        api.NarrationAudioGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = new Fixture(api);
        var root = await fixture.Render(ProjectId);
        await fixture.Call("OpenNarrationAsync", "chapter-two");
        var narration = fixture.Child<NarrationBar>();
        await fixture.CallChild(narration, "OnAfterRenderAsync", true);
        await fixture.CallChild(narration, "ToggleAsync");
        await fixture.Until(() => api.NarrationAudioRequests == 1);

        await fixture.Call("SelectBookChapterAsync", "chapter-one");
        var html = await fixture.Html(root);
        Assert.False((bool)fixture.Field("narrationOpen")!);
        Assert.DoesNotContain("Synthetic saved transcript", html);
        Assert.Contains("maiNarration.dispose", fixture.Js.Calls);

        api.NarrationAudioGate.SetResult();
        await Task.Delay(150);
        Assert.DoesNotContain("maiNarration.play", fixture.Js.Calls);
        Assert.Null(fixture.Js.NarrationBytes);
    }
}
