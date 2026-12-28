using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MaiImageGenerator.Api.Services;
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

    [Fact]
    public async Task AssistantLock_FreezesEveryAlreadyOpenEditor_ThenRefreshesCleanOnesAndKeepsDraftsAndRevisionErrors()
    {
        var fixture = new ComicContinuityTests.Fixture();
        await using (var db = fixture.Open())
        {
            var initial = ComicContinuityService.Read(fixture.Project)!;
            await new ComicContinuityService(db).SaveAsync(fixture.Project, new(initial.Version, fixture.Facts), default);
        }

        var stairs = Guid.NewGuid();
        using var api = new WorkshopApi
        {
            Continuity = fixture,
            Script = JsonSerializer.Deserialize<ComicScriptDraft>(fixture.Project.ComicScriptJson!, JsonSerializerOptions.Web),
            Bible = new(1, 1, [new(stairs, 1, VisualBibleKind.Location, null, "Station", "Stone stairs", null, null, [])])
        };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.ToolAsync("Brouillon du storyboard");
        await workshop.ToolAsync("Bible visuelle");
        await workshop.ToolAsync("Continuité");
        await workshop.EditAsync("Dusk", "Nightfall", tag: "input");
        Assert.Equal([true], api.Probe.Dirty);
        var (scripts, bibles, storyboards, continuities) = (api.ScriptReads, api.BibleReads, api.StoryboardReads, api.ContinuityReads);

        await workshop.LockAsync(true);
        Assert.False(await workshop.IsButtonEnabledAsync("Enregistrer la continuité"));
        Assert.False(await workshop.IsButtonEnabledAsync("Recharger la continuité"));
        Assert.False(await workshop.IsButtonEnabledAsync("Recharger la bible"));
        Assert.False(await workshop.IsButtonEnabledAsync("Préparer le storyboard"));
        await workshop.ClickAsync("Enregistrer la continuité", allowDisabled: true);
        await workshop.ClickAsync("Recharger la continuité", allowDisabled: true);
        await workshop.ClickAsync("Ajouter le repère", allowDisabled: true);
        await workshop.ClickAsync("Recharger la bible", allowDisabled: true);
        await workshop.ClickAsync("Préparer le storyboard", allowDisabled: true);
        Assert.Empty(api.Commands);
        Assert.Equal((scripts, bibles, storyboards, continuities), (api.ScriptReads, api.BibleReads, api.StoryboardReads, api.ContinuityReads));
        Assert.DoesNotContain("Nouveau", await workshop.TextAsync());
        Assert.False(await workshop.HasButtonAsync("Bible visuelle · non enregistré"));
        Assert.Equal([true], api.Probe.Dirty);

        // The assistant changed the bible while the tools were locked; the unsaved continuity facts survive its release.
        api.Bible = new(1, 2, [new(stairs, 2, VisualBibleKind.Location, null, "Station", "Marble stairs", null, null, [])]);
        await workshop.LockAsync(false);
        Assert.True(await workshop.HasInputAsync("Marble stairs"));
        Assert.Equal(bibles + 1, api.BibleReads);
        Assert.Equal(storyboards + 1, api.StoryboardReads);
        Assert.Equal(scripts + 1, api.ScriptReads);
        Assert.True(await workshop.HasInputAsync("Nightfall", tag: "input"));
        Assert.True(await workshop.IsButtonEnabledAsync("Enregistrer la continuité"));
        Assert.Equal([true], api.Probe.Dirty);
        Assert.Empty(api.Commands);

        // A newer source revision refuses the stale facts instead of saving over the assistant's change.
        await workshop.LockAsync(true);
        fixture.Project.VisualBibleJson = JsonSerializer.Serialize(fixture.Bible with { Revision = 4 }, JsonSerializerOptions.Web);
        await workshop.LockAsync(false);
        Assert.Contains("La continuité n’a pas pu être confirmée.", await workshop.TextAsync());
        Assert.False(await workshop.IsButtonEnabledAsync("Enregistrer la continuité"));
        Assert.True(await workshop.HasInputAsync("Nightfall", tag: "input"));
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task AssistantLock_KeepsADirtyBibleAndScriptDraftAndNeverSavesThemUntilReleased()
    {
        var stairs = Guid.NewGuid();
        using var api = new WorkshopApi
        {
            Script = WorkshopApi.MakeScript(3),
            Bible = new(1, 1, [new(stairs, 1, VisualBibleKind.Location, null, "Station", "Stone stairs", null, null, [])])
        };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.EditAsync("The beacon lights up.", "My unsaved ending.");
        await workshop.ToolAsync("Bible visuelle");
        await workshop.EditAsync("Stone stairs", "Brass stairs");
        Assert.True(await workshop.IsButtonEnabledAsync("Enregistrer la bible"));
        var (scripts, bibles) = (api.ScriptReads, api.BibleReads);

        await workshop.LockAsync(true);
        Assert.False(await workshop.IsButtonEnabledAsync("Enregistrer la bible"));
        Assert.False(await workshop.IsButtonEnabledAsync("Enregistrer le scénario"));
        await workshop.ClickAsync("Enregistrer la bible", allowDisabled: true);
        await workshop.ClickAsync("Enregistrer le scénario", allowDisabled: true);
        Assert.Empty(api.Commands);

        api.Bible = new(1, 2, [new(stairs, 2, VisualBibleKind.Location, null, "Station", "Marble stairs", null, null, [])]);
        api.Script = api.Script! with { Revision = 4, Ending = "The assistant's ending." };
        await workshop.LockAsync(false);
        Assert.True(await workshop.HasInputAsync("Brass stairs"));
        Assert.True(await workshop.HasInputAsync("My unsaved ending."));
        Assert.Equal((scripts, bibles), (api.ScriptReads, api.BibleReads));
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task AssistantLock_RefreshesACleanScriptEditorOnRelease()
    {
        using var api = new WorkshopApi { Script = WorkshopApi.MakeScript(3) };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        Assert.True(await workshop.HasInputAsync("The beacon lights up."));
        var reads = api.ScriptReads;

        await workshop.LockAsync(true);
        api.Script = api.Script! with { Revision = 4, Ending = "The assistant's ending." };
        await workshop.LockAsync(false);
        Assert.Equal(reads + 1, api.ScriptReads);
        Assert.True(await workshop.HasInputAsync("The assistant's ending."));
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task FreeBoard_KeepsEverySlotsDraftAcrossLayoutChanges_AndSerializesOnlyTheApplicableSlots()
    {
        using var api = new WorkshopApi { ProjectCharacters = [new("eli", "Eli", [])] };
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Planche libre");
        await workshop.SetByIdAsync("free-board-title", "Planche libre");
        foreach (var number in Enumerable.Range(1, 6))
            await workshop.SetByIdAsync($"free-board-panel-{number}", $"Case {number}.");
        await workshop.SetByIdAsync("free-board-panel-5-character-eli", true, "onchange");
        await workshop.SetByIdAsync("free-board-panel-6-character-eli", true, "onchange");
        Assert.Equal([true], api.Probe.Dirty);

        await workshop.SetByIdAsync("free-board-template", nameof(BoardTemplate.Storyline), "onchange");
        Assert.False(await workshop.HasIdAsync("free-board-panel-4"));
        Assert.Contains("3 case(s) saisie(s) hors de cette mise en page sont conservées mais ne seront pas envoyées.", await workshop.FlatTextAsync());
        await workshop.SetByIdAsync("free-board-template", nameof(BoardTemplate.Standard), "onchange");
        foreach (var number in Enumerable.Range(1, 6))
            Assert.Equal($"Case {number}.", await workshop.ValueByIdAsync($"free-board-panel-{number}"));
        Assert.True(await workshop.CheckedByIdAsync("free-board-panel-5-character-eli"));
        Assert.True(await workshop.CheckedByIdAsync("free-board-panel-6-character-eli"));
        Assert.False(await workshop.CheckedByIdAsync("free-board-panel-1-character-eli"));

        await workshop.SetByIdAsync("free-board-template", nameof(BoardTemplate.Storyline), "onchange");
        await workshop.ClickAsync("Préparer l'illustration libre");
        await workshop.ClickAsync("Confirmer et lancer la planche libre");
        var created = Assert.Single(api.BoardRequests);
        Assert.Equal(BoardTemplate.Storyline, created.Template);
        Assert.Equal(["Case 1.", "Case 2.", "Case 3."], created.Panels.Select(panel => panel.Prompt));
        Assert.All(created.Panels, panel => Assert.Empty(panel.CharacterIds));
    }

    [Fact]
    public async Task FreeBoard_ALayoutChangeMarksTheToolUnsavedAndCancelsAPendingConfirmation()
    {
        using var api = new WorkshopApi();
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Planche libre");
        await workshop.SetByIdAsync("free-board-template", nameof(BoardTemplate.Storyline), "onchange");
        Assert.Equal([true], api.Probe.Dirty);
        Assert.True(await workshop.HasButtonAsync("Planche libre · non enregistré"));

        await workshop.SetByIdAsync("free-board-title", "Planche libre");
        foreach (var number in Enumerable.Range(1, 3))
            await workshop.SetByIdAsync($"free-board-panel-{number}", $"Case {number}.");
        await workshop.ClickAsync("Préparer l'illustration libre");
        Assert.True(await workshop.HasButtonAsync("Confirmer et lancer la planche libre"));
        Assert.Contains("lance 3 image(s)", await workshop.FlatTextAsync());

        await workshop.SetByIdAsync("free-board-template", nameof(BoardTemplate.Dynamic1), "onchange");
        Assert.False(await workshop.HasButtonAsync("Confirmer et lancer la planche libre"));
        Assert.Empty(api.BoardRequests);
        await workshop.ClickAsync("Préparer l'illustration libre");
        Assert.Contains("Décrivez la case 4 avant de lancer les images.", await workshop.TextAsync());
        Assert.Empty(api.BoardRequests);
    }

    [Fact]
    public async Task FreeBoardScaffold_NeedsAStory_ThenFillsEditablePromptsWithoutSavingOrGeneratingAnything()
    {
        using var api = new WorkshopApi { ProjectCharacters = [new("eli", "Eli", [])] };
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Planche libre");
        await workshop.ClickAsync("Proposer mes scènes");
        Assert.Contains("Décrivez votre idée avant de proposer les scènes.", await workshop.TextAsync());
        Assert.Empty(api.ScaffoldRequests);

        await workshop.SetByIdAsync("free-board-panel-1-character-eli", true, "onchange");
        await workshop.SetByIdAsync("free-board-story", "  Un phare, une tempête, une surprise.  ");
        await workshop.ClickAsync("Proposer mes scènes");
        var proposal = Assert.Single(api.ScaffoldRequests);
        Assert.Equal(new CreateProjectScaffoldRequest("Un phare, une tempête, une surprise.", 6), proposal);
        Assert.Empty(api.Commands);
        Assert.Empty(api.BoardRequests);
        Assert.Equal("Scaffold title", await workshop.ValueByIdAsync("free-board-title"));
        Assert.Equal("Proposed scene 1", await workshop.ValueByIdAsync("free-board-panel-1"));
        Assert.Equal("Proposed scene 6", await workshop.ValueByIdAsync("free-board-panel-6"));
        Assert.True(await workshop.CheckedByIdAsync("free-board-panel-1-character-eli"));

        await workshop.SetByIdAsync("free-board-panel-2", "My own second scene.");
        await workshop.ClickAsync("Préparer l'illustration libre");
        Assert.Contains("lance 6 image(s)", await workshop.FlatTextAsync());
        await workshop.ClickAsync("Confirmer et lancer la planche libre");
        var created = Assert.Single(api.BoardRequests);
        Assert.Equal(api.ScaffoldId, created.ScaffoldId);
        Assert.Equal("Scaffold description", created.Description);
        Assert.Equal("Scaffold title", created.Title);
        Assert.Equal(6, created.Panels.Count);
        Assert.Equal("My own second scene.", created.Panels[1].Prompt);
        Assert.Equal("Proposed scene 3", created.Panels[2].Prompt);
        Assert.Equal(["eli"], created.Panels[0].CharacterIds);
        Assert.Equal(["POST /boards"], api.Commands);
        Assert.Single(api.ScaffoldRequests);
    }

    [Fact]
    public async Task FreeBoardScaffold_AskedForTheStorylineLayoutRequestsThreeScenesAndReplacesOnlyThose()
    {
        using var api = new WorkshopApi();
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Planche libre");
        foreach (var number in Enumerable.Range(1, 6))
            await workshop.SetByIdAsync($"free-board-panel-{number}", $"Mine {number}.");
        await workshop.SetByIdAsync("free-board-template", nameof(BoardTemplate.Storyline), "onchange");
        await workshop.SetByIdAsync("free-board-story", "Une histoire courte.");

        await workshop.ClickAsync("Proposer mes scènes");
        Assert.Empty(api.ScaffoldRequests);
        Assert.Contains("Remplacer les consignes déjà saisies des 3 cases", await workshop.FlatTextAsync());
        await workshop.ClickAsync("Annuler");
        Assert.Empty(api.ScaffoldRequests);
        Assert.Equal("Mine 1.", await workshop.ValueByIdAsync("free-board-panel-1"));

        await workshop.ClickAsync("Proposer mes scènes");
        await workshop.ClickAsync("Remplacer par les propositions");
        Assert.Equal(new CreateProjectScaffoldRequest("Une histoire courte.", 3), Assert.Single(api.ScaffoldRequests));
        Assert.Equal("Proposed scene 3", await workshop.ValueByIdAsync("free-board-panel-3"));
        await workshop.SetByIdAsync("free-board-template", nameof(BoardTemplate.Standard), "onchange");
        Assert.Equal("Proposed scene 1", await workshop.ValueByIdAsync("free-board-panel-1"));
        Assert.Equal("Mine 4.", await workshop.ValueByIdAsync("free-board-panel-4"));
        Assert.Equal("Mine 6.", await workshop.ValueByIdAsync("free-board-panel-6"));
        Assert.Empty(api.BoardRequests);
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task FreeBoardScaffold_AFailureOrAMismatchedProposalKeepsTheDraftAndIsNeverRetriedAutomatically()
    {
        using var api = new WorkshopApi { ScaffoldError = HttpStatusCode.BadGateway };
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Planche libre");
        await workshop.SetByIdAsync("free-board-title", "Mon titre");
        await workshop.SetByIdAsync("free-board-panel-1", "Ma première case.");
        await workshop.SetByIdAsync("free-board-story", "Une histoire.");
        await workshop.ClickAsync("Proposer mes scènes");
        await workshop.ClickAsync("Remplacer par les propositions");
        Assert.Contains("Les scènes n'ont pas pu être proposées", await workshop.TextAsync());
        Assert.Single(api.ScaffoldRequests);
        Assert.Equal("Mon titre", await workshop.ValueByIdAsync("free-board-title"));
        Assert.Equal("Ma première case.", await workshop.ValueByIdAsync("free-board-panel-1"));

        api.ScaffoldError = null;
        api.ScaffoldResult = request => new("Other title", "Other description", "ctx", ["Only one scene."], null, api.ScaffoldId);
        await workshop.ClickAsync("Proposer mes scènes");
        await workshop.ClickAsync("Remplacer par les propositions");
        Assert.Equal(2, api.ScaffoldRequests.Count);
        Assert.Contains("ne correspond pas à la mise en page", await workshop.TextAsync());
        Assert.Equal("Ma première case.", await workshop.ValueByIdAsync("free-board-panel-1"));
        Assert.Empty(api.BoardRequests);
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task FreeBoardScaffold_IsBlockedWhileTheAssistantRuns()
    {
        using var api = new WorkshopApi();
        await using var workshop = await WorkshopRenderer.OpenAsync(api, openFirstTool: false);
        await workshop.ToolAsync("Planche libre");
        await workshop.SetByIdAsync("free-board-story", "Une histoire.");
        await workshop.LockAsync(true);
        await workshop.ClickAsync("Proposer mes scènes", allowDisabled: true);
        await workshop.ClickAsync("Préparer l'illustration libre", allowDisabled: true);
        Assert.Empty(api.ScaffoldRequests);
        Assert.Empty(api.BoardRequests);
    }

    private static BookChapterResponse BookChapter(int number) => new($"chapter-{number}", number, $"Chapter {number}", "Summary",
        "Events", "Continuity", null, null, GenerationStatus.Pending, null, null, null, GenerationStatus.Pending, null);
}
