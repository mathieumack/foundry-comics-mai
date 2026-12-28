using System.Net;
using System.Text.RegularExpressions;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MaiImageGenerator.Tests;

// Reachability and consent coverage for the focused author tools the Studio mounts under the conversation.
public sealed partial class ComicPreparationWorkshopTests
{
    private static readonly string[] ComicTools =
        ["Scénario", "Brouillon du storyboard", "Continuité", "Bible visuelle", "Planche libre", "Détails et traces IA"];

    [Fact]
    public async Task ComicAuthorTools_AreEachReachableForAProjectWithoutAScriptOrBoard_AndSendNothingUntilUsed()
    {
        using var api = new WorkshopApi();
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        Assert.Empty(api.Commands);
        Assert.False(await workshop.HasButtonAsync("Plan du livre"));
        foreach (var label in ComicTools)
        {
            await workshop.ToolAsync(label);
            Assert.True(await workshop.IsToolVisibleAsync(label), label);
            foreach (var other in ComicTools.Where(name => name != label))
                Assert.False(await workshop.IsToolVisibleAsync(other), $"{other} stays hidden while {label} is open");
        }

        Assert.Empty(api.Commands);
        Assert.Empty(api.BoardRequests);
    }

    [Fact]
    public async Task BookAuthorTools_OfferOnlyTheBookPlanAndTraces()
    {
        using var api = new WorkshopApi { Kind = ProjectType.Book };
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        foreach (var label in ComicTools.Where(name => name != "Détails et traces IA"))
            Assert.False(await workshop.HasButtonAsync(label), label);
        await workshop.ToolAsync("Plan du livre");
        Assert.True(await workshop.IsToolVisibleAsync("Plan du livre"));
        await workshop.ToolAsync("Détails et traces IA");
        Assert.True(await workshop.IsToolVisibleAsync("Détails et traces IA"));
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task AuthorTools_AreDisabledWhileAnAssistantOperationRuns()
    {
        var project = new ProjectResponse(Guid.NewGuid(), "Lantern", null, ProjectType.Comic, null,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, []);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<StudioAuthorTools>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Project"] = project, ["Locked"] = true }))).ToHtmlString());

        Assert.Equal(ComicTools.Length, Regex.Matches(html, "<button[^>]* disabled").Count);
        Assert.Contains("les outils sont verrouillés", html);
    }

    [Fact]
    public async Task FreeBoard_ValidatesThenAsksConfirmationBeforeExactlyOnePaidRequest_AndHandsTheBoardToTheStudio()
    {
        using var api = new WorkshopApi { ProjectCharacters = [new("eli", "Eli", [])] };
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Planche libre");
        await workshop.ClickAsync("Préparer l'illustration libre");
        Assert.Contains("Donnez un titre à votre planche.", await workshop.TextAsync());
        Assert.False(await workshop.HasButtonAsync("Confirmer et lancer la planche libre"));

        await workshop.SetByIdAsync("free-board-title", "Planche libre d'Eli");
        await workshop.SetByIdAsync("free-board-template", nameof(BoardTemplate.Storyline), "onchange");
        await workshop.SetByIdAsync("free-board-panel-1", "Eli ouvre la porte.");
        await workshop.SetByIdAsync("free-board-panel-1-character-eli", true, "onchange");
        await workshop.SetByIdAsync("free-board-panel-2", "Le phare s'allume.");
        await workshop.ClickAsync("Préparer l'illustration libre");
        Assert.Contains("Décrivez la case 3 avant de lancer les images.", await workshop.TextAsync());
        Assert.False(await workshop.HasButtonAsync("Confirmer et lancer la planche libre"));

        await workshop.SetByIdAsync("free-board-panel-3", "Le bateau arrive.");
        await workshop.ClickAsync("Préparer l'illustration libre");
        var text = await workshop.FlatTextAsync();
        Assert.Contains("Confirmation payante.", text);
        Assert.Contains("lance 3 image(s)", text);
        Assert.Empty(api.BoardRequests);
        Assert.Empty(api.Commands);

        await workshop.ClickAsync("Confirmer et lancer la planche libre");
        var created = Assert.Single(api.BoardRequests);
        Assert.Equal("Planche libre d'Eli", created.Title);
        Assert.Equal(BoardTemplate.Storyline, created.Template);
        Assert.False(created.RewritePrompt);
        Assert.Null(created.ScaffoldId);
        Assert.Equal(["Eli ouvre la porte.", "Le phare s'allume.", "Le bateau arrive."], created.Panels.Select(panel => panel.Prompt));
        Assert.Equal(["eli"], created.Panels[0].CharacterIds);
        Assert.Empty(created.Panels[1].CharacterIds);
        Assert.Equal(["POST /boards"], api.Commands);
        var handed = Assert.Single(api.Probe.Boards);
        Assert.Equal(api.ProjectId, handed.ProjectId);
        Assert.Equal([true, false], api.Probe.Dirty);
        Assert.False(await workshop.HasButtonAsync("Confirmer et lancer la planche libre"));
        Assert.Equal("", await workshop.ValueByIdAsync("free-board-title"));
    }

    [Fact]
    public async Task FreeBoard_AnUncertainFailureKeepsTheDraftAndIsNeverResentAutomatically()
    {
        using var api = new WorkshopApi { CreateBoardError = HttpStatusCode.InternalServerError };
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Planche libre");
        await workshop.SetByIdAsync("free-board-title", "Planche libre");
        await workshop.SetByIdAsync("free-board-template", nameof(BoardTemplate.Storyline), "onchange");
        foreach (var number in Enumerable.Range(1, 3))
            await workshop.SetByIdAsync($"free-board-panel-{number}", $"Case {number}.");
        await workshop.ClickAsync("Préparer l'illustration libre");
        await workshop.ClickAsync("Confirmer et lancer la planche libre");

        Assert.Contains("L'envoi n'est pas confirmé.", await workshop.TextAsync());
        Assert.Single(api.BoardRequests);
        Assert.Empty(api.Probe.Boards);
        Assert.False(await workshop.HasButtonAsync("Confirmer et lancer la planche libre"));
        Assert.Equal("Planche libre", await workshop.ValueByIdAsync("free-board-title"));
        Assert.Equal("Case 2.", await workshop.ValueByIdAsync("free-board-panel-2"));

        api.CreateBoardError = null;
        await workshop.ClickAsync("Préparer l'illustration libre");
        Assert.Single(api.BoardRequests);
        await workshop.ClickAsync("Confirmer et lancer la planche libre");
        Assert.Equal(2, api.BoardRequests.Count);
        Assert.Single(api.Probe.Boards);
    }

    [Fact]
    public async Task FreeBoard_DraftIsNotCarriedIntoAnotherProject()
    {
        using var api = new WorkshopApi();
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Planche libre");
        await workshop.SetByIdAsync("free-board-title", "Brouillon du premier projet");
        await workshop.SetByIdAsync("free-board-panel-1", "Texte du premier projet.");
        Assert.Equal([true], api.Probe.Dirty);

        await workshop.OpenProjectAsync(api.OtherProjectId);
        await workshop.ToolAsync("Planche libre");
        Assert.Equal("", await workshop.ValueByIdAsync("free-board-title"));
        Assert.Equal("", await workshop.ValueByIdAsync("free-board-panel-1"));
        Assert.Empty(api.BoardRequests);
    }

    [Fact]
    public async Task BookPlan_CreatesAChapterPlanWithoutCharactersForAChosenCount_AndRejectsInvalidCounts()
    {
        using var api = new WorkshopApi { Kind = ProjectType.Book };
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Plan du livre");
        Assert.Contains("Aucun plan enregistré pour ce livre.", await workshop.TextAsync());
        Assert.Equal("8", await workshop.ValueByIdAsync("book-plan-chapter-count"));

        foreach (var invalid in new[] { "0", "31", "", "2.5", "-3" })
        {
            await workshop.SetByIdAsync("book-plan-chapter-count", invalid);
            Assert.Contains("Saisissez un nombre entier de 1 à 30.", await workshop.TextAsync());
            Assert.False(await workshop.IsButtonEnabledAsync("Créer le plan"), invalid);
        }

        Assert.Empty(api.PlanRequests);
        await workshop.SetByIdAsync("book-plan-chapter-count", "12");
        await workshop.ClickAsync("Créer le plan");
        var request = Assert.Single(api.PlanRequests);
        Assert.Equal(new GenerateBookPlanRequest(12, false), request);
        Assert.Empty(api.ProjectCharacters);
        Assert.Equal(["POST /book/plan/generate"], api.Commands);
        Assert.Contains("Le plan de chapitres se prépare.", await workshop.TextAsync());
        Assert.False(await workshop.IsButtonEnabledAsync("Créer le plan"));
    }

    [Fact]
    public async Task BookPlan_ReplacingAnExistingPlanNeedsAnExplicitConfirmation()
    {
        using var api = new WorkshopApi { Kind = ProjectType.Book };
        api.BookPlan = new(GenerationStatus.Completed, false, null, Enumerable.Range(1, 3).Select(BookChapter).ToArray(), Revision: 4);
        api.PlanResult = request => api.BookPlan with { Chapters = Enumerable.Range(1, request.ChapterCount).Select(BookChapter).ToArray(), Revision = 5 };
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Plan du livre");
        Assert.Contains("3 chapitre(s) enregistré(s). Révision 4.", await workshop.TextAsync());
        Assert.Equal("3", await workshop.ValueByIdAsync("book-plan-chapter-count"));

        await workshop.SetByIdAsync("book-plan-chapter-count", "5");
        await workshop.ClickAsync("Recréer le plan");
        var warning = await workshop.FlatTextAsync();
        Assert.Contains("remplace le titre, le résumé, les événements et la continuité des 3 chapitres", warning);
        Assert.Contains("les chapitres en trop sont supprimés avec leur contenu", warning);
        Assert.Empty(api.PlanRequests);
        await workshop.ClickAsync("Annuler");
        Assert.Empty(api.PlanRequests);
        Assert.True(await workshop.HasButtonAsync("Recréer le plan"));

        await workshop.ClickAsync("Recréer le plan");
        await workshop.ClickAsync("Confirmer la recréation du plan");
        Assert.Equal(new GenerateBookPlanRequest(5, false), Assert.Single(api.PlanRequests));
        Assert.Contains("5 chapitre(s) enregistré(s). Révision 5.", await workshop.TextAsync());
        Assert.Equal(1, api.Probe.Changes);
    }

    [Fact]
    public async Task BookPlan_AFailedRequestIsNotReplayedAutomatically()
    {
        using var api = new WorkshopApi { Kind = ProjectType.Book, PlanError = HttpStatusCode.BadGateway };
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Plan du livre");
        await workshop.ClickAsync("Créer le plan");

        Assert.Contains("Demande non confirmée", await workshop.TextAsync());
        Assert.Single(api.PlanRequests);
        Assert.Equal(0, api.Probe.Changes);
        await workshop.ClickAsync("Actualiser le plan (lecture seule)");
        Assert.Single(api.PlanRequests);
    }

    [Fact]
    public async Task BoardTraces_ExplainWhenNoBoardIsSelected_AndShowTheSelectedBoardsReadOnlyDetails()
    {
        using var api = new WorkshopApi();
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Détails et traces IA");
        Assert.Contains("Aucune planche sélectionnée.", await workshop.TextAsync());

        await workshop.OpenProjectAsync(api.ProjectId, api.BoardId);
        var text = await workshop.FlatTextAsync();
        Assert.Contains("Planche « Saved board »", text);
        Assert.Contains("Impact de la bible visuelle sur cette planche", text);
        Assert.Empty(api.Commands);
    }

    private static BookChapterResponse BookChapter(int number) => new($"chapter-{number}", number, $"Chapter {number}", "Summary",
        "Events", "Continuity", null, null, GenerationStatus.Pending, null, null, null, GenerationStatus.Pending, null);
}
