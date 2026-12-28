using System.Net;
using System.Net.Http.Json;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Pages;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Radzen;
using ContinuityApi = MaiImageGenerator.Api.Contracts;
using SharedComics = MaiImageGenerator.Shared.Comics;
using SharedData = MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Tests;

public sealed partial class ComicPreparationWorkshopTests
{
    [Theory]
    [InlineData(ComicReadingDirection.LeftToRight, 1)]
    [InlineData(ComicReadingDirection.RightToLeft, 3)]
    public async Task PacingPreviewUsesWorkshopControls_AndPreservesSavedAndUnsavedWork(ComicReadingDirection direction, int firstColumn)
    {
        using var api = new WorkshopApi();
        var (project, original) = SetupPacing(api, direction);
        var savedScript = project.ComicScriptJson;
        var savedStoryboard = project.ComicStoryboardJson;
        var reads = 0;
        api.Editorial = (request, path, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/comic-script/editorial/pacing", path);
            Assert.Equal("?scriptRevision=4&storyboardRevision=2", request.RequestUri!.Query);
            reads++;
            return Task.FromResult(WorkshopApi.Json(ComicPacingService.Derive(project, 4, 2)));
        };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.ToolAsync("Brouillon du storyboard");
        Assert.Equal(0, reads);
        await workshop.EditAsync("Saved opening", "Keep this unsaved edit");
        await workshop.ClickAsync("Proposer des variantes de rythme");
        Assert.Equal(1, reads);
        Assert.True(await workshop.HasButtonAsync("Suspense · 5 case(s)"));
        Assert.True(await workshop.HasButtonAsync("Émotion · 6 case(s)"));

        await workshop.ClickAsync("Rapide · 3 case(s)");
        Assert.Equal(1, reads);
        var html = string.Join(' ', (await workshop.TextAsync()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("Aperçu : Rapide", html);
        Assert.Contains("6 → 3", html);
        Assert.Contains("Scène 1, case 3 est déjà volontairement muette", html);
        Assert.Contains("Cases sans correspondance", html);
        Assert.Contains("Do not drop this scene", html);
        Assert.Contains("Saved framing from an unmapped panel", html);
        Assert.Contains("Déplacée depuis 6", html);
        var current = await workshop.ListItemsAsync("Ordre de lecture d’origine");
        Assert.StartsWith("Scène 1, case 2", current[0].Text);
        var proposed = await workshop.ListItemsAsync("Ordre de lecture proposé");
        Assert.Collection(proposed,
            item =>
            {
                Assert.StartsWith("1 · Scène 1, case 2", item.Text);
                Assert.StartsWith($"grid-column:{firstColumn}/span 1;", item.Style);
            },
            item => Assert.StartsWith("2 · Scène 1, case 3", item.Text),
            item => Assert.StartsWith("3 · Scène 1, case 6", item.Text));
        Assert.True(await workshop.HasInputAsync("Keep this unsaved edit"));
        Assert.False(await workshop.IsButtonEnabledAsync("Appliquer cette variante de rythme"));
        Assert.Equal(2, api.StoryboardReads);

        await workshop.ClickAsync("Émotion · 6 case(s)");
        Assert.Contains("Conservée à sa place", await workshop.TextAsync());
        Assert.Equal(6, (await workshop.ListItemsAsync("Ordre de lecture proposé")).Length);
        Assert.Equal(3, api.StoryboardReads);

        await workshop.ClickAsync("Écarter les variantes");
        Assert.DoesNotContain("Aperçu :", await workshop.TextAsync());
        await workshop.ToolAsync("Scénario");
        await workshop.ToolAsync("Brouillon du storyboard");
        Assert.True(await workshop.HasInputAsync("Keep this unsaved edit"));
        await using var reopened = await WorkshopRenderer.OpenAsync(api);
        await reopened.ToolAsync("Brouillon du storyboard");
        Assert.Equal(1, reads);
        Assert.True(await reopened.HasInputAsync("Saved opening"));
        Assert.Contains("scénario v4 approuvés", await reopened.TextAsync());
        Assert.Empty(api.Commands);
        Assert.Equal(savedScript, project.ComicScriptJson);
        Assert.Equal(savedStoryboard, project.ComicStoryboardJson);
        Assert.Equal(original, ComicStoryboardService.Read(project)!.Draft!.Placements);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PacingWorkshopAppliesOnlyReviewedRemapsAndCanUndoWithoutTouchingTheBoard(bool concurrentSave)
    {
        using var api = new WorkshopApi();
        var (project, original) = SetupPacing(api, ComicReadingDirection.RightToLeft);
        var checkpoint = new ComicStoryboardTests.PacingCheckpoint();
        await using var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "workshop-pacing-tests")
            .AddInterceptors(checkpoint).Options);
        db.Attach(project);
        var pacing = new ComicPacingService(db);
        var savedScript = project.ComicScriptJson;
        var savedStoryboard = project.ComicStoryboardJson;
        var remap = original[0].PanelId;
        var acceptedBoard = api.BoardId;
        api.Lettering = new(1, 1, 3, [], new(1, 3, []), BoardLetteringImportStatus.Ready, []);
        var savedLettering = api.Lettering;
        api.Editorial = async (request, path, token) =>
        {
            if (request.Method == HttpMethod.Get)
                return WorkshopApi.Json(ComicPacingService.Derive(project, 4, 2));
            ContinuityApi.ComicStoryboardWorkspace result;
            if (path.EndsWith("/apply", StringComparison.Ordinal))
            {
                var input = Assert.IsType<ContinuityApi.ApplyComicPacingRequest>(
                    await request.Content!.ReadFromJsonAsync<ContinuityApi.ApplyComicPacingRequest>(token));
                Assert.Equal(new ContinuityApi.ComicPacingRemap(remap, 2), Assert.Single(input.Remaps));
                Assert.Contains(original[2].PanelId, input.ConfirmedDiscardedPanelIds);
                Assert.DoesNotContain(remap, input.ConfirmedDiscardedPanelIds);
                if (concurrentSave)
                {
                    project.ETag = "\"a concurrent save\"";
                    await Assert.ThrowsAsync<ComicEditorialConflictException>(() => pacing.ApplyAsync(project, input, token));
                    return WorkshopApi.Json(new { detail = "Reload the saved revisions." }, HttpStatusCode.Conflict);
                }
                result = await pacing.ApplyAsync(project, input, token);
            }
            else
            {
                Assert.EndsWith("/undo", path);
                var revision = Assert.IsType<ContinuityApi.ComicPacingRevision>(
                    await request.Content!.ReadFromJsonAsync<ContinuityApi.ComicPacingRevision>(token));
                result = await pacing.UndoAsync(project, revision, token);
            }
            api.Script = api.Script! with { Revision = result.ScriptRevision };
            return WorkshopApi.Json(result);
        };

        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.ToolAsync("Brouillon du storyboard");
        await workshop.ClickAsync("Proposer des variantes de rythme");
        await workshop.ClickAsync("Rapide · 3 case(s)");
        const string apply = "Appliquer cette variante de rythme";
        const string confirm = "Confirmer le retrait des cases sans correspondance";
        await workshop.ClickAsync(apply, allowDisabled: true);
        Assert.Empty(api.Commands);
        await workshop.ChangeNamedAsync("input", confirm, true);
        Assert.True(await workshop.IsButtonEnabledAsync(apply));
        await workshop.ChangeNamedAsync("select", "Correspondance pour la case 2", remap.ToString());
        Assert.StartsWith("2 · Scène 1, case 1", (await workshop.ListItemsAsync("Ordre de lecture proposé"))[1].Text);
        Assert.False(await workshop.IsButtonEnabledAsync(apply));
        await workshop.ChangeNamedAsync("input", confirm, true);
        await workshop.ClickAsync(apply);
        if (concurrentSave)
        {
            Assert.Contains("Reload the saved revisions.", await workshop.TextAsync());
            Assert.Contains("scénario v4 approuvés", await workshop.TextAsync());
            Assert.StartsWith("2 · Scène 1, case 1", (await workshop.ListItemsAsync("Ordre de lecture proposé"))[1].Text);
            Assert.Equal(0, checkpoint.Writes);
            Assert.Equal(savedScript, project.ComicScriptJson);
            Assert.Equal(savedStoryboard, project.ComicStoryboardJson);
            Assert.Equal(["POST /comic-script/editorial/pacing/apply"], api.Commands);
        }
        else
        {
            Assert.Contains("Storyboard v3", await workshop.TextAsync());
            Assert.DoesNotContain("scénario v4 approuvés", await workshop.TextAsync());
            await workshop.ToolAsync("Scénario");
            Assert.Contains("Version 5 enregistrée", string.Join(' ', (await workshop.TextAsync())
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
            await workshop.ToolAsync("Brouillon du storyboard");
            await workshop.ClickAsync("Annuler la dernière variante de rythme");
            Assert.Contains("Storyboard v4", await workshop.TextAsync());
            Assert.Contains("Aucune approbation antérieure", await workshop.TextAsync());
            Assert.Equal(original.OrderBy(panel => panel.Slot), ComicStoryboardService.Read(project)!.Draft!.Placements.OrderBy(panel => panel.Slot));
            Assert.Equal(["POST /comic-script/editorial/pacing/apply", "POST /comic-script/editorial/pacing/undo"], api.Commands);
            Assert.Equal(2, checkpoint.Writes);
        }
        Assert.Same(savedLettering, api.Lettering);
        Assert.Equal(0, api.LetteringReads);
        Assert.Equal(acceptedBoard, api.BoardId);
    }

    [Theory]
    [InlineData("foreign", "ne correspondent pas aux cases ou aux modèles pris en charge")]
    [InlineData("duplicate", "ne correspondent pas aux cases ou aux modèles pris en charge")]
    [InlineData("reordered", "ne correspondent pas aux cases ou aux modèles pris en charge")]
    [InlineData("template", "ne correspondent pas aux cases ou aux modèles pris en charge")]
    [InlineData("geometry", "ne correspondent pas aux cases ou aux modèles pris en charge")]
    [InlineData("stale", "ne correspondent plus aux révisions enregistrées")]
    public async Task PacingDoesNotRenderStaleOrMalformedResponses(string fault, string message)
    {
        using var api = new WorkshopApi();
        var (project, _) = SetupPacing(api, ComicReadingDirection.RightToLeft);
        var result = ComicPacingService.Derive(project, 4, 2);
        var fast = result.Options[0];
        result = fault switch
        {
            "foreign" => result with { ProjectId = api.OtherProjectId },
            "duplicate" => result with { Options = [fast with { PanelIds = [fast.PanelIds[0], fast.PanelIds[0], fast.PanelIds[^1]] }, .. result.Options.Skip(1)] },
            "reordered" => result with { Options = [fast with { PanelIds = fast.PanelIds.Reverse().ToArray() }, .. result.Options.Skip(1)] },
            "template" => result with { Options = [fast with { Template = SharedData.BoardTemplate.Dynamic2 }, .. result.Options.Skip(1)] },
            _ => result
        };
        api.Editorial = (_, _, _) => Task.FromResult(WorkshopApi.Json(result));
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.ToolAsync("Brouillon du storyboard");
        await workshop.ClickAsync("Proposer des variantes de rythme");
        if (fault is "geometry" or "stale")
        {
            api.StoryboardResult = saved =>
            {
                if (fault == "stale")
                    return saved with { ScriptRevision = 5 };
                var layouts = saved.Layouts.ToDictionary();
                var strip = layouts[SharedData.BoardTemplate.Storyline];
                layouts[SharedData.BoardTemplate.Storyline] = strip with { Slots = [strip.Slots[0], strip.Slots[0], strip.Slots[2]] };
                return saved with { Layouts = layouts };
            };
            await workshop.ClickAsync("Rapide · 3 case(s)");
        }
        Assert.Contains(message, await workshop.TextAsync());
        Assert.DoesNotContain("Aperçu : Rapide", await workshop.TextAsync());
        Assert.False(await workshop.HasButtonAsync("Rapide · 3 case(s)"));
        Assert.Empty(api.Commands);
    }

    private static (SharedData.ProjectDocument Project, SharedComics.ComicStoryboardPlacement[] Placements)
        SetupPacing(WorkshopApi api, ComicReadingDirection direction)
    {
        var script = WorkshopApi.MakeScript(4);
        script.Brief.ReadingDirection = direction;
        var scene = Assert.Single(script.Scenes);
        scene.Panels[0].VisibleAction = "Do not drop this scene";
        scene.Panels[2].Dialogue = [];
        api.Script = script;
        var project = new SharedData.ProjectDocument
        {
            Id = api.ProjectId.ToString("D"), OwnerId = "workshop-owner", Type = SharedData.ProjectType.Comic,
            ComicScriptJson = JsonSerializer.Serialize(script, JsonSerializerOptions.Web)
        };
        var placements = scene.Panels.Select((panel, index) => new SharedComics.ComicStoryboardPlacement(
            scene.Id, panel.Id, index == 0 ? 2 : index == 1 ? 1 : index + 1,
            index == 0 ? "Saved framing from an unmapped panel" : index == 1 ? "Saved opening" : null, null)).ToArray();
        var draft = new SharedComics.ComicStoryboardDraft(1, 2, 4, SharedData.BoardTemplate.Standard, placements, [],
            new SharedComics.ApprovedComicStoryboard
            {
                ApprovalId = Guid.NewGuid(), StoryboardRevision = 2, ScriptRevision = 4,
                Template = SharedData.BoardTemplate.Standard
            });
        project.ComicStoryboardJson = JsonSerializer.Serialize(draft, JsonSerializerOptions.Web);
        api.PacingProject = project;
        return (project, placements);
    }

    [Fact]
    public async Task ReopenAfterLostResponse_RecoversSameRun_AndOnlyExplicitlyRetriesDispatch()
    {
        using var api = new WorkshopApi();
        await using (var workshop = await WorkshopRenderer.OpenAsync(api))
        {
            api.LoseSubmissionResponse = true;
            await workshop.ClickAsync("Préparer ma BD");
            Assert.Contains("L’envoi n’a pas été confirmé", await workshop.TextAsync());
            Assert.Equal("POST /comic-preparation/creator", Assert.Single(api.Commands));
        }

        await using var reopened = await WorkshopRenderer.OpenAsync(api);
        Assert.Contains("L’envoi n’a pas été confirmé", await reopened.TextAsync());
        Assert.Single(api.Commands);
        await reopened.ClickAsync("Actualiser la préparation");
        Assert.Single(api.Commands);
        await reopened.ClickAsync("Réessayer l’envoi de cette préparation");
        Assert.Equal(["POST /comic-preparation/creator", $"POST /comic-preparation/{api.StageId:D}/dispatch"], api.Commands);
        Assert.Contains("L’envoi n’a pas été confirmé", await reopened.TextAsync());

        api.State = "Completed";
        await reopened.WaitForTextAsync("La proposition est prête à être relue.");
        Assert.Contains("The beacon lights up.", await reopened.TextAsync());
        Assert.Null(api.Script);
        Assert.Equal(2, api.Commands.Count);
    }

    [Fact]
    public async Task DuplicateClickAndReopen_DoNotSubmitAgain_ProposalRequiresSelectionAndSaveBeforeStoryboard()
    {
        using var api = new WorkshopApi();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.BeforeSubmissionReturns = async token =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(token);
        };
        await using (var workshop = await WorkshopRenderer.OpenAsync(api))
        {
            var sending = workshop.ClickAsync("Préparer ma BD");
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await workshop.ClickAsync("Préparer ma BD", allowDisabled: true);
                Assert.Single(api.Commands);
            }
            finally { release.TrySetResult(); await sending; }
            Assert.Contains("Préparation en attente.", await workshop.TextAsync());
        }

        await using var reopened = await WorkshopRenderer.OpenAsync(api);
        Assert.Contains("Préparation en attente.", await reopened.TextAsync());
        api.State = "Completed";
        await reopened.ClickAsync("Actualiser la préparation");
        Assert.Contains("La proposition est prête à être relue.", await reopened.TextAsync());
        Assert.False(await reopened.HasButtonAsync("Continuer vers le storyboard"));
        await reopened.ClickAsync("Remplacer le brouillon par la proposition préparée");
        Assert.Null(api.Script);
        Assert.Single(api.Commands);
        Assert.False(await reopened.HasButtonAsync("Continuer vers le storyboard"));
        await reopened.ClickAsync("Enregistrer le scénario");
        Assert.Equal("The beacon lights up.", api.Script?.Ending);

        await reopened.ClickAsync("Continuer vers le storyboard");
        Assert.Contains("Brouillon du storyboard", await reopened.TextAsync());
        Assert.Equal(1, api.StoryboardReads);
        Assert.Equal(["POST /comic-preparation/creator", "PUT /comic-script"], api.Commands);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StaleOrConcurrentlyEditedProposal_PreservesUnsavedWork(bool remoteRevisionChanged)
    {
        using var api = new WorkshopApi { Script = WorkshopApi.MakeScript(7), State = "Completed" };
        api.SetSavedPreparationRevision(7);
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.EditAsync("The beacon lights up.", "My unsaved ending.");
        await workshop.ClickAsync("Remplacer le brouillon par la proposition préparée");
        Assert.True(await workshop.HasButtonAsync("Confirmer le remplacement du brouillon"));

        if (remoteRevisionChanged)
        {
            api.Script = api.Script! with { Revision = 8, Ending = "Other tab's saved ending." };
            await workshop.ClickAsync("Confirmer le remplacement du brouillon");
            Assert.Contains("Cette préparation est obsolète", await workshop.TextAsync());
            Assert.False(await workshop.HasButtonAsync("Remplacer le brouillon par la proposition préparée"));
            Assert.Equal("Other tab's saved ending.", api.Script.Ending);
        }
        else
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            api.BeforeStatusReturns = async token =>
            {
                entered.SetResult();
                await release.Task.WaitAsync(token);
            };
            var accepting = workshop.ClickAsync("Confirmer le remplacement du brouillon");
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await workshop.EditAsync("My unsaved ending.", "My newer unsaved ending.");
            }
            finally { release.TrySetResult(); await accepting; }
            Assert.Contains("Vos modifications ont été conservées.", await workshop.TextAsync());
        }

        Assert.True(await workshop.HasInputAsync(remoteRevisionChanged ? "My unsaved ending." : "My newer unsaved ending."));
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task SwitchingProjects_DoesNotApplyLateProposalFromThePreviousProject()
    {
        using var api = new WorkshopApi { State = "Completed" };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.BeforeStatusReturns = async _ => { entered.SetResult(); await release.Task; };
        var accepting = workshop.ClickAsync("Remplacer le brouillon par la proposition préparée");
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await workshop.OpenProjectAsync(api.OtherProjectId);
            await workshop.ToolAsync("Scénario");
            Assert.Contains("Aucune préparation enregistrée.", await workshop.TextAsync());
        }
        finally { release.TrySetResult(); await accepting; }

        Assert.False(await workshop.HasButtonAsync("Enregistrer le scénario"));
        Assert.DoesNotContain("The beacon lights up.", await workshop.TextAsync());
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task VisualBibleEditor_SavesAnEditAndReopensTheSavedVersion()
    {
        var api = new WorkshopApi();
        var id = Guid.NewGuid();
        api.Bible = new(1, 1, [new(id, 1, VisualBibleKind.Location, null, "Station", "Stone stairs", null, null, [])]);
        await using (var workshop = await WorkshopRenderer.OpenAsync(api))
        {
            await workshop.ClickAsync("Bible visuelle");
            Assert.Contains("Bible visuelle v1 enregistrée.", await workshop.TextAsync());
            await workshop.EditAsync("Stone stairs", "Brass stairs");
            await workshop.ClickAsync("Enregistrer la bible");
            Assert.Contains("Bible visuelle v2 enregistrée.", await workshop.TextAsync());
        }

        await using var reopened = await WorkshopRenderer.OpenAsync(api);
        await reopened.ClickAsync("Bible visuelle");
        Assert.True(await reopened.HasInputAsync("Brass stairs"));
        Assert.Equal(id, Assert.Single(api.Bible.Entries).Id);
        Assert.Equal(["PUT /visual-bible"], api.Commands);
    }

    [Fact]
    public async Task VisualBibleImpact_WorkshopShowsReadOnlyChangesUnknownAndRetry()
    {
        using var api = new WorkshopApi
        {
            Impact = new([
                new(1, false, [new(VisualBibleChangeKind.ReferenceChanged, "Station", 1, 1, "stairs.png", "accepted", "observed")]),
                new(2, false, []),
                new(3, true, [])
            ])
        };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.OpenProjectAsync(api.ProjectId, api.BoardId);
        await workshop.ToolAsync("Détails et traces IA");
        Assert.Equal(0, api.ImpactReads);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.BeforeImpactReturns = async token =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(token);
        };
        var checking = workshop.ClickAsync("Vérifier les cases");
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains("Vérification en cours", await workshop.TextAsync());
        }
        finally { release.TrySetResult(); await checking; }
        var text = await workshop.TextAsync();
        Assert.Contains("Cases affectées : 1", text);
        Assert.Contains("Impact inconnu", text);
        Assert.Contains("Station : contenu de la référence « stairs.png » modifié.", text);
        Assert.Contains("accepted", text);
        Assert.Contains("observed", text);

        api.BeforeImpactReturns = null;
        api.ImpactStatus = HttpStatusCode.GatewayTimeout;
        await workshop.ClickAsync("Vérifier les cases");
        Assert.Contains("La vérification a pris trop de temps", await workshop.TextAsync());
        Assert.DoesNotContain("Cases affectées : 1", await workshop.TextAsync());

        api.ImpactStatus = HttpStatusCode.OK;
        api.Impact = new([new(1, false, []), new(2, false, []), new(3, false, [])]);
        await workshop.ClickAsync("Vérifier les cases");
        Assert.Contains("Aucun repère retenu n’a changé", await workshop.TextAsync());
        Assert.Equal(3, api.ImpactReads);
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task PanelContinuity_SavesFactsAndExplanation_ReopensAndRejectsAnObsoleteDecision()
    {
        var fixture = new ComicContinuityTests.Fixture();
        await using (var db = fixture.Open())
        {
            var initial = ComicContinuityService.Read(fixture.Project)!;
            await new ComicContinuityService(db).SaveAsync(fixture.Project, new(initial.Version, fixture.Facts), default);
        }
        using var api = new WorkshopApi
        {
            Continuity = fixture,
            Script = JsonSerializer.Deserialize<ComicScriptDraft>(fixture.Project.ComicScriptJson!, JsonSerializerOptions.Web)
        };
        const string movement = "Le déplacement de Eli passe de la droite à la gauche.";
        const string warningLocation = "Scène 1, case 1 → Scène 1, case 2.";
        const string explanation = "Eli se retourne volontairement vers le guide.";
        await using (var workshop = await WorkshopRenderer.OpenAsync(api))
        {
            Assert.Equal(0, api.ContinuityReads);
            await workshop.ToolAsync("Brouillon du storyboard");
            await workshop.ToolAsync("Continuité");
            var text = await workshop.TextAsync();
            Assert.Contains("Avant la case", text);
            Assert.Contains("Après la case", text);
            Assert.Contains("Brouillon du storyboard", text);
            Assert.Contains("« Compass »", text);
            Assert.Contains("« Coat » à « Vest »", text);
            Assert.Contains(movement, text);

            await workshop.EditAsync("Dusk", "Nightfall", tag: "input");
            Assert.DoesNotContain(movement, await workshop.TextAsync());
            await workshop.ClickAsync("Enregistrer la continuité");
            await workshop.ClickAsync($"Expliquer : {warningLocation} {movement}", byAccessibleName: true);
            await workshop.EditAsync("", explanation);
            await workshop.ClickAsync("Enregistrer l’exception");
            Assert.Contains(explanation, await workshop.TextAsync());
        }

        await using var reopened = await WorkshopRenderer.OpenAsync(api);
        await reopened.ToolAsync("Brouillon du storyboard");
        await reopened.ToolAsync("Continuité");
        Assert.True(await reopened.HasInputAsync("Nightfall", tag: "input"));
        Assert.Contains(explanation, await reopened.TextAsync());
        await reopened.ClickAsync($"Modifier l’exception : {warningLocation} {movement}", byAccessibleName: true);
        fixture.Project.VisualBibleJson = JsonSerializer.Serialize(fixture.Bible with { Revision = 4 }, JsonSerializerOptions.Web);
        await reopened.ClickAsync("Enregistrer l’exception");
        Assert.Contains("La continuité n’a pas pu être confirmée.", await reopened.TextAsync());
        Assert.DoesNotContain(movement, await reopened.TextAsync());
        Assert.Equal(3, fixture.Store.Writes);
        Assert.Equal(["PUT /comic-continuity", "PUT /comic-continuity/decision", "PUT /comic-continuity/decision"], api.Commands);
    }

    [Fact]
    public async Task EditorialWorkshop_PreviewsScopeAndImpact_AndRequiresExplicitApplyAndUndo()
    {
        const string prefix = "/comic-script/editorial";
        const string before = "The beacon lights up.", after = "The guide relights the beacon for the next boat.";
        using var api = new WorkshopApi { Script = WorkshopApi.MakeScript(7) };
        var scene = api.Script.Scenes[^1];
        var finalPanel = scene.Panels[^1];
        var refuseApply = true;
        ComicEditorialProposal? requestedProposal = null;
        api.Editorial = async (request, suffix, token) =>
        {
            switch (suffix)
            {
                case prefix + "/proposals":
                    var scope = Assert.IsType<ComicEditorialScope>(await request.Content!.ReadFromJsonAsync<ComicEditorialScope>(token));
                    Assert.Equal(new ComicEditorialScope(1, 7, ComicEditorialAction.StrengthenEnding, api.ProjectId, scene.Id, finalPanel.Id), scope);
                    return WorkshopApi.Json(requestedProposal = new(scope, new("Pay off the promise.", [new(null, null, after)])));
                case prefix + "/preview":
                    var previewed = Assert.IsType<ComicEditorialProposal>(await request.Content!.ReadFromJsonAsync<ComicEditorialProposal>(token));
                    Assert.Equal(requestedProposal!.Scope, previewed.Scope);
                    return WorkshopApi.Json(new ComicEditorialPreview("verified-impact", "Pay off the promise.",
                        [new(null, null, null, null, "ending", before, after)], "willInvalidate", [], false));
                case prefix + "/apply":
                    var apply = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                    Assert.Equal("verified-impact", apply.GetProperty("previewVersion").GetString());
                    Assert.Equal(scene.Id, apply.GetProperty("proposal").GetProperty("scope").GetProperty("sceneId").GetGuid());
                    if (refuseApply) return new(HttpStatusCode.Conflict)
                    {
                        Content = JsonContent.Create(new { Detail = "The preview is no longer current." })
                    };
                    api.Script = api.Script! with { Revision = 8, Ending = after };
                    return WorkshopApi.Json(api.Script);
                case prefix + "/undo":
                    var undo = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                    Assert.Equal(8, undo.GetProperty("scriptRevision").GetInt32());
                    api.Script = api.Script! with { Revision = 9, Ending = before };
                    return WorkshopApi.Json(api.Script);
                default: throw new InvalidOperationException($"Unexpected editorial operation {suffix}.");
            }
        };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        Assert.Empty(api.Commands);
        Assert.False(await workshop.HasButtonAsync("Renforcer la fin"));
        await workshop.EditAsync(scene.Panels[0].Id.ToString(), finalPanel.Id.ToString(), "select", "onchange");
        await workshop.ClickAsync("Renforcer la fin");
        var text = await workshop.TextAsync();
        Assert.Contains("Pay off the promise.", text);
        Assert.Contains(before, text);
        Assert.Contains(after, text);
        Assert.Contains("l’approbation actuelle ne sera plus valable", text);
        Assert.Contains("les versions sélectionnées, les entrées acceptées et le lettrage restent inchangés", text);
        Assert.Equal(before, api.Script.Ending);
        await workshop.ClickAsync("Rejeter la proposition");
        Assert.DoesNotContain(after, await workshop.TextAsync());
        Assert.Equal([$"POST {prefix}/proposals", $"POST {prefix}/preview"], api.Commands);

        await workshop.ClickAsync("Renforcer la fin");
        await workshop.ClickAsync("Appliquer au scénario enregistré");
        Assert.Contains("The preview is no longer current.", await workshop.TextAsync());
        Assert.True(await workshop.HasInputAsync(before));
        Assert.Equal(7, api.Script.Revision);
        refuseApply = false;
        await workshop.ClickAsync("Actualiser l’aperçu");
        await workshop.ClickAsync("Appliquer au scénario enregistré");
        Assert.True(await workshop.HasInputAsync(after));
        Assert.Contains("Proposition appliquée. Aucune image n’a été lancée.", await workshop.TextAsync());
        Assert.Equal(8, api.Script.Revision);

        await workshop.ClickAsync("Annuler la dernière action éditoriale");
        Assert.Equal(8, api.Script.Revision);
        await workshop.ClickAsync("Confirmer l’annulation");
        Assert.True(await workshop.HasInputAsync(before));
        Assert.Contains("Texte précédent restauré dans une nouvelle révision.", await workshop.TextAsync());
        Assert.Equal(9, api.Script.Revision);
        Assert.Equal(new[] { "proposals", "preview", "proposals", "preview", "apply", "preview", "apply", "undo" }
            .Select(action => $"POST {prefix}/{action}"), api.Commands);
    }

    [Fact]
    public async Task BoardLettering_ImportsEditsPlacementAndOrder_ReopensAndKeepsLocalTextOnConflict()
    {
        using var api = new WorkshopApi();
        var panelId = Guid.NewGuid();
        api.Lettering = new(1, 1, 3,
            [new(1, panelId, new(0, 2), [new("guide", "Guide")]), new(2, Guid.NewGuid(), new(0, 0), [])],
            null, BoardLetteringImportStatus.Ready,
            [new(Guid.NewGuid(), 1, panelId, 1, LetteringKind.Speech, "Où sont les clés ?",
                new(75, 40, 620, 220), LetteringFont.SansSerif, 40, new("guide", 500, 300))]);
        const string revised = "Où sont les clés ?\nLe gardien les a trouvées.";
        await using (var workshop = await WorkshopRenderer.OpenAsync(api, lettering: true))
        {
            Assert.Equal(1, api.LetteringReads);
            Assert.Contains("Aucun calque enregistré.", await workshop.TextAsync());
            await workshop.ClickAsync("Importer les dialogues approuvés");
            await workshop.EditAsync("Où sont les clés ?", revised);
            await workshop.EditAsync("75", "105", "input", "onchange");
            await workshop.ClickAsync("Case 2");
            await workshop.ClickAsync("Ajouter un cartouche");
            await workshop.EditAsync("", "Épilogue");
            await workshop.ClickAsync("Lire plus tôt");
            Assert.Empty(api.Commands);
            await workshop.ClickAsync("Enregistrer le lettrage");
            Assert.Contains("Calque enregistré · version 1.", await workshop.TextAsync());
        }

        Assert.Equal(new[] { "Épilogue", revised }, api.Lettering.Layer!.Blocks.Select(block => block.Text));
        Assert.Equal(105, api.Lettering.Layer.Blocks[1].Box.X);
        Assert.Equal(new LetteringSpeakerAnchor("guide", 500, 300), api.Lettering.Layer.Blocks[1].Anchor);
        await using var reopened = await WorkshopRenderer.OpenAsync(api, lettering: true);
        Assert.True(await reopened.HasInputAsync(revised));
        Assert.True(await reopened.HasInputAsync("105", "input", "onchange"));
        await reopened.EditAsync(revised, "Mon brouillon doit rester.");
        Assert.True(await reopened.HasInputAsync("Mon brouillon doit rester."));
        api.Lettering = api.Lettering with { Layer = api.Lettering.Layer with { Revision = 2 } };
        await reopened.ClickAsync("Enregistrer le lettrage");
        Assert.Contains("Vos modifications locales sont conservées.", await reopened.TextAsync());
        Assert.True(await reopened.HasInputAsync("Mon brouillon doit rester."));
        Assert.Equal(revised, api.Lettering.Layer!.Blocks[1].Text);
        Assert.Equal(2, api.LetteringReads);
        Assert.Equal(Enumerable.Repeat($"PUT /boards/{api.BoardId:D}/lettering", 2), api.Commands);
    }

    private sealed class WorkshopApi : HttpMessageHandler
    {
        public readonly Guid ProjectId = Guid.NewGuid(), OtherProjectId = Guid.NewGuid(), StageId = Guid.NewGuid();
        public readonly Guid BoardId = Guid.NewGuid();
        public readonly Probe Probe = new();
        public readonly List<string> Commands = [];
        public ProjectType Kind = ProjectType.Comic;
        // The shape the API returns for a book that never had a plan: Pending, not generating, no chapters.
        public BookPlanResponse BookPlan = new(GenerationStatus.Pending, false, null, []);
        public readonly List<GenerateBookPlanRequest> PlanRequests = [];
        public readonly List<CreateBoardRequest> BoardRequests = [];
        public readonly List<CreateProjectScaffoldRequest> ScaffoldRequests = [];
        public readonly Guid ScaffoldId = Guid.NewGuid();
        public HttpStatusCode? CreateBoardError, PlanError, ScaffoldError;
        public Func<CreateProjectScaffoldRequest, ProjectScaffoldResponse>? ScaffoldResult;
        public int ScriptReads, BibleReads;
        public Func<GenerateBookPlanRequest, BookPlanResponse>? PlanResult;
        public ComicScriptDraft? Script;
        public string? KickoffState;
        public string ExpectedKickoffIdea = "A lantern guide.";
        public bool KickoffApplied, HasBoards = true;
        public List<ProjectCharacterResponse> ProjectCharacters = [];
        public ComicStoryboardWorkspace? KickoffStoryboard;
        public Func<HttpRequestMessage, string, CancellationToken, Task<HttpResponseMessage>>? Editorial;
        public SharedData.ProjectDocument? PacingProject;
        public Func<ContinuityApi.ComicStoryboardWorkspace, ContinuityApi.ComicStoryboardWorkspace>? StoryboardResult;
        public ComicContinuityTests.Fixture? Continuity;
        public BoardLetteringWorkspace? Lettering;
        public int LetteringReads;
        public int NarrationReads;
        public int ContinuityReads;
        public VisualBible Bible = new(1, 0, []);
        public VisualBibleImpact? Impact;
        public HttpStatusCode ImpactStatus = HttpStatusCode.OK;
        public int ImpactReads;
        public volatile string? State;
        public bool LoseSubmissionResponse;
        public int StoryboardReads;
        public Func<CancellationToken, Task>? BeforeSubmissionReturns, BeforeStatusReturns, BeforeImpactReturns;
        private readonly DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(5);
        private int stageRevision;

        public static ComicScriptDraft MakeScript(int revision) =>
            ComicScriptDraft.Start("A lantern guide.", BoardTemplate.Standard, null, []) with
            { Revision = revision, StoryPromise = "Find the shore.", Ending = "The beacon lights up." };

        private object Stage(string state) => new
        {
            Id = StageId, ScriptRevision = stageRevision, State = state, Deadline = deadline,
            RetryDispatchAt = state == "DispatchUnconfirmed" ? deadline.AddMinutes(-5) : (DateTimeOffset?)null,
            Proposal = state == "Completed" ? MakeScript(stageRevision) : null
        };

        private object? KickoffStage() => KickoffState is not { } state ? null : new
        {
            Id = StageId, ScriptRevision = 0, State = state, Reason = (string?)null, Deadline = deadline,
            AppliedAt = KickoffApplied ? DateTimeOffset.UnixEpoch : (DateTimeOffset?)null,
            Template = BoardTemplate.Standard,
            Proposal = state == "Completed" ? MakeScript(0) : null
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post && path == "/api/generations/scaffold")
            {
                var scaffold = Assert.IsType<CreateProjectScaffoldRequest>(
                    await request.Content!.ReadFromJsonAsync<CreateProjectScaffoldRequest>(token));
                ScaffoldRequests.Add(scaffold);
                if (ScaffoldError is { } scaffoldError) return new(scaffoldError) { Content = new StringContent("The scenes could not be proposed.") };
                return Json(ScaffoldResult?.Invoke(scaffold) ?? new ProjectScaffoldResponse("Scaffold title", "Scaffold description",
                    "Scaffold context", Enumerable.Range(1, scaffold.PanelCount).Select(number => $"Proposed scene {number}").ToArray(),
                    null, ScaffoldId));
            }
            if (request.Method == HttpMethod.Get && path == "/api/speech/capabilities")
                return Json(new SpeechCapabilities(new(false, 300), new(true, ["fr-FR"])));
            if (request.Method == HttpMethod.Get && path == $"/api/generations/{BoardId:D}")
                return Json(new GenerationResponse(BoardId, "Saved board", null, null, DateTimeOffset.UnixEpoch, false,
                    BoardTemplate.Storyline, [], GenerationStatus.Completed, 3, 3,
                    Enumerable.Range(1, 3).Select(number => new PanelGenerationResponse(number, $"Scene {number}", [],
                        PanelGenerationStatus.Completed, null, null, null)).ToArray(), null, null));
            var otherProject = $"/api/projects/{OtherProjectId:D}";
            var isOtherProject = path.StartsWith(otherProject, StringComparison.Ordinal);
            var project = isOtherProject ? otherProject : $"/api/projects/{ProjectId:D}";
            Assert.StartsWith(project, path);
            var suffix = path[project.Length..];
            if (request.Method != HttpMethod.Get) Commands.Add($"{request.Method} {suffix}");
            if (Editorial is not null && suffix.StartsWith("/comic-script/editorial/", StringComparison.Ordinal))
                return await Editorial(request, suffix, token);
            switch (request.Method.Method, suffix)
            {
                case ("GET", ""):
                    return Json(new ProjectResponse(isOtherProject ? OtherProjectId : ProjectId,
                        "Lantern", null, Kind, "A lantern guide.",
                        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, ProjectCharacters));
                case ("GET", "/book/plan") when !isOtherProject:
                    return Json(BookPlan);
                case ("POST", "/book/plan/generate") when !isOtherProject:
                    var plan = Assert.IsType<GenerateBookPlanRequest>(await request.Content!.ReadFromJsonAsync<GenerateBookPlanRequest>(token));
                    PlanRequests.Add(plan);
                    if (PlanError is { } planError) return new(planError) { Content = new StringContent("The plan could not be requested.") };
                    return Json(BookPlan = PlanResult?.Invoke(plan) ?? BookPlan with { Status = GenerationStatus.Pending, IsGenerating = true });
                case ("POST", "/boards") when !isOtherProject:
                    var created = Assert.IsType<CreateBoardRequest>(await request.Content!.ReadFromJsonAsync<CreateBoardRequest>(token));
                    BoardRequests.Add(created);
                    if (CreateBoardError is { } boardError) return new(boardError) { Content = new StringContent("The board could not be created.") };
                    return Json(new GenerationResponse(Guid.NewGuid(), created.Title, null, null, DateTimeOffset.UnixEpoch, created.RewritePrompt,
                        created.Template, [], GenerationStatus.Pending, created.Panels.Count, 0,
                        created.Panels.Select((panel, index) => new PanelGenerationResponse(index + 1, panel.Prompt, [],
                            PanelGenerationStatus.Pending, null, null, null)).ToArray(), null, null, ProjectId: ProjectId));
                case ("GET", "/boards"):
                    return Json(HasBoards ? new[] { new GenerationSummaryResponse(BoardId, "Legacy board",
                        DateTimeOffset.UnixEpoch, GenerationStatus.Completed, null) } : []);
                case ("GET", _) when !isOtherProject && suffix == $"/boards/{BoardId:D}/lettering":
                    LetteringReads++;
                    return Json(Assert.IsType<BoardLetteringWorkspace>(Lettering));
                case ("GET", _) when !isOtherProject && suffix == $"/boards/{BoardId:D}/narration":
                    Assert.Equal("?locale=fr-FR", request.RequestUri.Query);
                    NarrationReads++;
                    // The mounted bar reads its transcript without synthesis. Keep audio POSTs unexpected.
                    return Json(new NarrationPlanResponse("fr-FR", "synthetic-board-plan",
                        Enumerable.Range(1, 3).Select(number => new NarrationUnitResponse(number,
                            $"Case {number} sur 3. Scene {number}.", $"synthetic-unit-{number}")).ToArray()));
                case ("PUT", _) when !isOtherProject && suffix == $"/boards/{BoardId:D}/lettering":
                    var layer = Assert.IsType<BoardLetteringWorkspace>(Lettering);
                    var lettering = Assert.IsType<SaveBoardLetteringRequest>(
                        await request.Content!.ReadFromJsonAsync<SaveBoardLetteringRequest>(token));
                    if (lettering.ExpectedRevision != (layer.Layer?.Revision ?? 0))
                        return new(HttpStatusCode.Conflict);
                    Lettering = layer with { Layer = new(lettering.SchemaVersion, lettering.ExpectedRevision + 1, lettering.Blocks) };
                    return Json(Lettering.Layer);
                case ("GET", _) when !isOtherProject && suffix == $"/boards/{BoardId:D}/visual-bible-impact":
                    ImpactReads++;
                    if (BeforeImpactReturns is not null) await BeforeImpactReturns(token);
                    return ImpactStatus == HttpStatusCode.OK
                        ? Json(Assert.IsType<VisualBibleImpact>(Impact))
                        : new(ImpactStatus);
                case ("GET", "/comic-script"):
                    if (!isOtherProject) ScriptReads++;
                    return Script is null || isOtherProject ? new(HttpStatusCode.NoContent) : Json(Script);
                case (_, "/comic-continuity" or "/comic-continuity/decision"):
                    return await ContinuityAsync(request, suffix, token);
                case ("GET", "/visual-bible"):
                    BibleReads++;
                    return Json(Bible);
                case ("PUT", "/visual-bible"):
                    var edit = (await request.Content!.ReadFromJsonAsync<SaveVisualBibleRequest>(token))!;
                    Assert.Equal(Bible.Revision, edit.Revision);
                    var entry = Assert.Single(edit.Entries);
                    Assert.Equal(Bible.Entries[0].Id, entry.Id);
                    return Json(Bible = Bible with
                    {
                        Revision = Bible.Revision + 1,
                        Entries = [Bible.Entries[0] with { Version = 2, Guidance = entry.Guidance }]
                    });
                case ("GET", "/comic-preparation"):
                    if (!isOtherProject && BeforeStatusReturns is not null) await BeforeStatusReturns(token);
                    return Json(new { SchemaVersion = 1, Kickoff = isOtherProject ? null : KickoffStage(), Creator = !isOtherProject && State is { } state
                        ? Stage((Script?.Revision ?? 0) != stageRevision ? "Stale" : state) : null });
                case ("POST", "/comic-preparation/kickoff"):
                    var kickoff = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                    Assert.Equal(1, kickoff.GetProperty("schemaVersion").GetInt32());
                    Assert.Equal(ExpectedKickoffIdea, kickoff.GetProperty("idea").GetString());
                    KickoffState = "Queued";
                    return Json(KickoffStage(), HttpStatusCode.Accepted);
                case ("POST", _) when suffix == $"/comic-preparation/kickoff/{StageId:D}/apply":
                    KickoffApplied = true;
                    Script = MakeScript(1);
                    foreach (var panel in Script.Scenes[0].Panels)
                    {
                        panel.Characters.Add(new() { CharacterId = "lea" });
                        panel.VisibleAction = "Léa opens the lantern.";
                    }
                    ProjectCharacters = [new("lea", "Léa", [])];
                    var sources = Script.Scenes.SelectMany(scene => scene.Panels.Select(panel =>
                        new ComicStoryboardSourcePanel(scene.Id, panel.Id, scene.Order, panel.Order, "Close-up", [],
                            panel.VisibleAction, ["lea"]))).ToArray();
                    KickoffStoryboard = new(1, ComicReadingDirection.LeftToRight, BoardTemplate.Standard, sources,
                        new Dictionary<BoardTemplate, BoardTemplateDefinition> { [BoardTemplate.Standard] = BoardTemplateDefinitions.Get(BoardTemplate.Standard) },
                        sources.Select(panel => panel.PanelId).ToArray(),
                        new(1, 1, 1, BoardTemplate.Standard, sources.Select((panel, index) =>
                            new ComicStoryboardPlacement(panel.SceneId, panel.PanelId, index + 1)).ToArray(), []));
                    return Json(new { ScriptRevision = 1, StoryboardRevision = 1, Characters = ProjectCharacters });
                case ("POST", "/comic-storyboard/approval"):
                    var approvalRequest = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                    Assert.Equal(KickoffStoryboard!.ScriptRevision, approvalRequest.GetProperty("scriptRevision").GetInt32());
                    Assert.Equal(KickoffStoryboard.Draft!.Revision, approvalRequest.GetProperty("storyboardRevision").GetInt32());
                    KickoffStoryboard = KickoffStoryboard with
                    {
                        Draft = KickoffStoryboard.Draft with
                        {
                            Approval = new(Guid.NewGuid(), 1, 1, BoardTemplate.Standard,
                                ComicReadingDirection.LeftToRight, 3, 2, [])
                        }
                    };
                    return Json(KickoffStoryboard);
                case ("POST", "/guided-boards"):
                    var guided = (await request.Content!.ReadFromJsonAsync<GuidedBoardRequest>(token))!;
                    Assert.Equal(KickoffStoryboard!.Draft!.Approval!.ApprovalId, guided.ApprovalId);
                    Assert.Equal(1, guided.ScriptRevision);
                    Assert.Equal(1, guided.StoryboardRevision);
                    HasBoards = true;
                    return Json(new GenerationResponse(BoardId, "Lantern", null, null, DateTimeOffset.UnixEpoch, false,
                        BoardTemplate.Standard, [], GenerationStatus.Pending, 6, 0, [], null, null));
                case ("PUT", "/characters/lea"):
                    var name = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                    var character = new ProjectCharacterResponse("lea", name.GetProperty("name").GetString()!, []);
                    ProjectCharacters = [character];
                    return Json(character);
                case ("POST", "/comic-preparation/creator"):
                    var input = await request.Content!.ReadFromJsonAsync<ComicScriptProposalRequest>(token);
                    Assert.NotNull(input);
                    Assert.Equal(Script?.Revision ?? 0, input.Revision);
                    Assert.Equal("A lantern guide.", input.Brief.Idea);
                    Assert.Null(input.AlternativeTo);
                    stageRevision = input.Revision;
                    if (BeforeSubmissionReturns is not null) await BeforeSubmissionReturns(token);
                    State = LoseSubmissionResponse ? "DispatchUnconfirmed" : "Queued";
                    return LoseSubmissionResponse ? throw new HttpRequestException("Response dropped.")
                        : Json(Stage(State), HttpStatusCode.Accepted);
                case ("POST", _) when suffix == $"/comic-preparation/{StageId:D}/dispatch":
                    return Json(Stage("DispatchUnconfirmed"), HttpStatusCode.ServiceUnavailable);
                case ("PUT", "/comic-script"):
                    var draft = (await request.Content!.ReadFromJsonAsync<ComicScriptDraft>(token))!;
                    Assert.Equal(Script?.Revision ?? 0, draft.Revision);
                    return Json(Script = draft with { Revision = draft.Revision + 1 });
                case ("GET", "/comic-storyboard"):
                    StoryboardReads++;
                    if (KickoffStoryboard is not null) return Json(KickoffStoryboard);
                    if (PacingProject is { } pacingProject)
                    {
                        var source = ComicStoryboardService.Read(pacingProject)!;
                        return Json(StoryboardResult?.Invoke(source) ?? source);
                    }
                    if (Script is null) return new(HttpStatusCode.NoContent);
                    var saved = Assert.IsType<ComicScriptDraft>(Script);
                    var panels = saved.Scenes.SelectMany(scene => scene.Panels.Select(panel =>
                        new ComicStoryboardSourcePanel(scene.Id, panel.Id, scene.Order, panel.Order, null, null))).ToArray();
                    return Json(new ComicStoryboardWorkspace(saved.Revision, saved.Brief.ReadingDirection, BoardTemplate.Standard,
                        panels, new Dictionary<BoardTemplate, BoardTemplateDefinition>
                        { [BoardTemplate.Standard] = BoardTemplateDefinitions.Get(BoardTemplate.Standard) }, [], null));
                default:
                    throw new InvalidOperationException($"Unexpected request: {request.Method} {suffix}");
            }
        }

        private async Task<HttpResponseMessage> ContinuityAsync(HttpRequestMessage request, string suffix, CancellationToken token)
        {
            if (Continuity is null && request.Method == HttpMethod.Get) return new(HttpStatusCode.NoContent);
            var fixture = Assert.IsType<ComicContinuityTests.Fixture>(Continuity);
            if (request.Method == HttpMethod.Get)
            {
                ContinuityReads++;
                return Json(ComicContinuityService.Read(fixture.Reopen()));
            }

            Assert.Equal(HttpMethod.Put, request.Method);
            await using var db = fixture.Open();
            var service = new ComicContinuityService(db);
            try
            {
                if (suffix.EndsWith("/decision", StringComparison.Ordinal))
                {
                    var decision = await request.Content!.ReadFromJsonAsync<ContinuityApi.DecideComicContinuityRequest>(token);
                    return Json(await service.DecideAsync(fixture.Project, Assert.IsType<ContinuityApi.DecideComicContinuityRequest>(decision), token));
                }

                var save = await request.Content!.ReadFromJsonAsync<ContinuityApi.SaveComicContinuityRequest>(token);
                return Json(await service.SaveAsync(fixture.Project, Assert.IsType<ContinuityApi.SaveComicContinuityRequest>(save), token));
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
            {
                return new(HttpStatusCode.Conflict);
            }
        }

        public void SetSavedPreparationRevision(int revision) => stageRevision = revision;
        public static HttpResponseMessage Json<T>(T value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(value) };
    }

    // Dispatch the same event handlers as the workshop's rendered controls, without an Entra or SignalR connection.
#pragma warning disable BL0006
    private sealed class WorkshopRenderer(ServiceProvider services)
        : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        private int root;
        private Guid projectId;
        private Guid? boardId;
        private bool locked;
        private TaskCompletionSource updated = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public static async Task<WorkshopRenderer> OpenAsync(WorkshopApi api, bool lettering = false, bool openFirstTool = true)
        {
            var client = new HttpClient(api, disposeHandler: false) { BaseAddress = new("https://workshop.test") };
            var services = new ServiceCollection().AddLogging()
                .AddSingleton(_ => client).AddSingleton<GenerationApiClient>()
                .AddSingleton<SpeechApiClient>().AddSingleton<DictationSession>()
                .AddSingleton<NavigationManager, TestNavigation>().AddSingleton<IAccessTokenProvider, NoTokenProvider>()
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()).AddSingleton<IJSRuntime, NoJsRuntime>()
                .AddSingleton<NotificationService>().AddSingleton<DialogService>().AddSingleton(api.Probe).BuildServiceProvider();
            var renderer = new WorkshopRenderer(services)
            {
                ElementReferenceContext = new WebElementReferenceContext(services.GetRequiredService<IJSRuntime>())
            };
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                renderer.root = renderer.AssignRootComponentId(renderer.InstantiateComponent(lettering ? typeof(LetteringWorkshop) : typeof(Workshop)));
                await renderer.OpenProjectAsync(api.ProjectId, lettering ? api.BoardId : null);
            });
            // The author opens the scenario tool first, as the Studio's script work begins.
            if (!lettering && openFirstTool) await renderer.ToolAsync("Scénario");
            return renderer;
        }

        public Task OpenProjectAsync(Guid projectId, Guid? boardId = null) => Dispatcher.InvokeAsync(() =>
        {
            this.projectId = projectId;
            this.boardId = boardId;
            return RenderRootComponentAsync(root, RootParameters());
        });

        // Locks or releases the tools exactly as the Studio does while an assistant request runs.
        public Task LockAsync(bool locked) => Dispatcher.InvokeAsync(() =>
        {
            this.locked = locked;
            return RenderRootComponentAsync(root, RootParameters());
        });

        private ParameterView RootParameters() => ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(Workshop.ProjectId)] = projectId, [nameof(Workshop.BoardId)] = boardId, [nameof(Workshop.Locked)] = locked
        });

        // Opens an author tool by its button (which may carry an unsaved-work suffix); an already open tool stays open.
        public Task ToolAsync(string label) => Dispatcher.InvokeAsync(() =>
        {
            var attributes = Assert.Single(Controls("button", label, startsWith: true), fields =>
                fields.Any(field => field.AttributeName == "aria-controls" && field.AttributeValue?.ToString()?.StartsWith("author-tool-", StringComparison.Ordinal) == true));
            if (attributes.Any(field => field.AttributeName == "aria-pressed" && Equals(field.AttributeValue?.ToString(), "true")))
                return Task.CompletedTask;
            Assert.DoesNotContain(attributes, field => field.AttributeName == "disabled");
            return DispatchEventAsync(attributes.Single(field => field.AttributeName == "onclick").AttributeEventHandlerId,
                null, new MouseEventArgs());
        });

        public Task ClickAsync(string label, bool allowDisabled = false, bool byAccessibleName = false, bool startsWith = false) => Dispatcher.InvokeAsync(() =>
        {
            var attributes = Assert.Single(byAccessibleName
                ? Controls("button").Where(fields => fields.Any(field => field.AttributeName == "aria-label" && Equals(field.AttributeValue, label)))
                : Controls("button", label, startsWith));
            if (!allowDisabled) Assert.DoesNotContain(attributes, field => field.AttributeName == "disabled");
            return DispatchEventAsync(attributes.Single(field => field.AttributeName == "onclick").AttributeEventHandlerId,
                null, new MouseEventArgs());
        });

        public Task EditAsync(string currentValue, string newValue, string tag = "textarea", string eventName = "oninput") => Dispatcher.InvokeAsync(() =>
            DispatchEventAsync(Assert.Single(Input(currentValue, tag, eventName)).Single(field => field.AttributeName == eventName).AttributeEventHandlerId,
                null, new ChangeEventArgs { Value = newValue }));

        public Task SetByIdAsync(string id, object value, string eventName = "oninput") => Dispatcher.InvokeAsync(() =>
        {
            var attributes = Assert.Single(Elements(), fields => fields.Any(field => field.AttributeName == "id" && Equals(field.AttributeValue?.ToString(), id)));
            Assert.DoesNotContain(attributes, field => field.AttributeName == "disabled");
            return DispatchEventAsync(attributes.Single(field => field.AttributeName == eventName).AttributeEventHandlerId,
                null, new ChangeEventArgs { Value = value });
        });
        public Task<string?> ValueByIdAsync(string id) => Dispatcher.InvokeAsync(() =>
            Assert.Single(Elements(), fields => fields.Any(field => field.AttributeName == "id" && Equals(field.AttributeValue?.ToString(), id)))
                .FirstOrDefault(field => field.AttributeName == "value").AttributeValue?.ToString());
        public Task<bool> HasIdAsync(string id) => Dispatcher.InvokeAsync(() =>
            Elements().Any(fields => fields.Any(field => field.AttributeName == "id" && Equals(field.AttributeValue?.ToString(), id))));
        public Task<bool> CheckedByIdAsync(string id) => Dispatcher.InvokeAsync(() =>
            Assert.Single(Elements(), fields => fields.Any(field => field.AttributeName == "id" && Equals(field.AttributeValue?.ToString(), id)))
                .Any(field => field.AttributeName == "checked" && Equals(field.AttributeValue, true)));
        public Task<bool> IsToolVisibleAsync(string label) => Dispatcher.InvokeAsync(() => Elements().Any(fields =>
            fields.Any(field => field.AttributeName == "role" && Equals(field.AttributeValue?.ToString(), "region")) &&
            fields.Any(field => field.AttributeName == "aria-label" && Equals(field.AttributeValue?.ToString(), label)) &&
            fields.All(field => field.AttributeName != "hidden")));

        public Task<bool> HasInputAsync(string value, string tag = "textarea", string eventName = "oninput") =>
            Dispatcher.InvokeAsync(() => Input(value, tag, eventName).Any());
        public Task<bool> HasButtonAsync(string label) => Dispatcher.InvokeAsync(() => Controls("button", label).Any());
        public Task<bool> IsButtonEnabledAsync(string label) => Dispatcher.InvokeAsync(() =>
            Controls("button", label).Any(attributes => attributes.All(field => field.AttributeName != "disabled")));
        public Task ChangeNamedAsync(string tag, string label, object value) => Dispatcher.InvokeAsync(() =>
        {
            var attributes = Assert.Single(Controls(tag), fields =>
                fields.Any(field => field.AttributeName == "aria-label" && Equals(field.AttributeValue, label)));
            Assert.DoesNotContain(attributes, field => field.AttributeName == "disabled");
            return DispatchEventAsync(attributes.Single(field => field.AttributeName == "onchange").AttributeEventHandlerId,
                null, new ChangeEventArgs { Value = value });
        });
        public Task<string> TextAsync() => Dispatcher.InvokeAsync(Text);
        // Razor text with inline values renders as several frames; collapse the joins for phrase assertions.
        public Task<string> FlatTextAsync() => Dispatcher.InvokeAsync(() => Regex.Replace(Text(), @"\s+", " "));
        public Task<string?> NavigateUriAsync() => Dispatcher.InvokeAsync(() => (string?)services.GetRequiredService<NavigationManager>().Uri);
        public Task RefreshRootAsync() => Dispatcher.InvokeAsync(() => RenderRootComponentAsync(root));
        public Task<(string Text, string? Style)[]> ListItemsAsync(string name) => Dispatcher.InvokeAsync(() =>
        {
            var frames = Frames(root).ToArray();
            var list = Assert.Single(Enumerable.Range(0, frames.Length), index =>
                frames[index].FrameType == RenderTreeFrameType.Element && frames[index].ElementName == "ol" &&
                frames.Skip(index + 1).TakeWhile(frame => frame.FrameType == RenderTreeFrameType.Attribute)
                    .Any(frame => frame.AttributeName == "aria-label" && Equals(frame.AttributeValue, name)));
            return Enumerable.Range(list + 1, frames[list].ElementSubtreeLength - 1)
                .Where(index => frames[index].FrameType == RenderTreeFrameType.Element && frames[index].ElementName == "li")
                .Select(index =>
                {
                    var subtree = frames.Skip(index + 1).Take(frames[index].ElementSubtreeLength - 1).ToArray();
                    return (string.Concat(subtree.Select(FrameText)).Trim(),
                        subtree.FirstOrDefault(frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "style")
                            .AttributeValue as string);
                }).ToArray();
        });
        public async Task WaitForTextAsync(string expected)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (await Dispatcher.InvokeAsync<Task?>(() => Text().Contains(expected, StringComparison.Ordinal) ? null : updated.Task) is { } next)
                await next.WaitAsync(timeout.Token);
        }

        private string Text() => string.Join(" ", Frames(root).Select(FrameText));
        private IEnumerable<RenderTreeFrame[]> Input(string value, string tag, string eventName) => Controls(tag)
            .Where(attributes => attributes.Any(field => field.AttributeName == "value" && field.AttributeValue?.ToString() == value) &&
                attributes.Any(item => item.AttributeName == eventName));

        private IEnumerable<RenderTreeFrame[]> Elements()
        {
            var frames = Frames(root).ToArray();
            for (var index = 0; index < frames.Length; index++)
            {
                if (frames[index].FrameType != RenderTreeFrameType.Element) continue;
                yield return frames.Skip(index + 1).Take(frames[index].ElementSubtreeLength - 1)
                    .TakeWhile(item => item.FrameType == RenderTreeFrameType.Attribute).ToArray();
            }
        }

        private IEnumerable<RenderTreeFrame[]> Controls(string tag, string? label = null, bool startsWith = false)
        {
            var frames = Frames(root).ToArray();
            for (var index = 0; index < frames.Length; index++)
            {
                var frame = frames[index];
                if (frame.FrameType != RenderTreeFrameType.Element || frame.ElementName != tag) continue;
                var children = frames.Skip(index + 1).Take(frame.ElementSubtreeLength - 1).ToArray();
                var text = string.Concat(children.Select(FrameText)).Trim();
                if (label is null || (startsWith ? text.StartsWith(label, StringComparison.Ordinal) : text == label))
                    yield return children.TakeWhile(item => item.FrameType == RenderTreeFrameType.Attribute).ToArray();
            }
        }

        private IEnumerable<RenderTreeFrame> Frames(int component)
        {
            var frames = GetCurrentRenderTreeFrames(component);
            for (var index = 0; index < frames.Count; index++)
            {
                var frame = frames.Array[index];
                yield return frame;
                if (frame.FrameType == RenderTreeFrameType.Component)
                {
                    foreach (var child in Frames(frame.ComponentId)) yield return child;
                    index += frame.ComponentSubtreeLength - 1;
                }
            }
        }

        private static string? FrameText(RenderTreeFrame frame) => frame.FrameType switch
        {
            RenderTreeFrameType.Text => frame.TextContent,
            RenderTreeFrameType.Markup => WebUtility.HtmlDecode(frame.MarkupContent),
            _ => null
        };

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
        {
            updated.TrySetResult();
            updated = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return Task.CompletedTask;
        }

        protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Throw(exception);

        public new async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await services.DisposeAsync();
        }
    }
#pragma warning restore BL0006

    // What the Studio page would observe from the mounted tools.
    public sealed class Probe
    {
        public readonly List<GenerationResponse> Boards = [];
        public readonly List<bool> Dirty = [];
        public int Changes;
    }

    // The same focused tool host the Studio page mounts, loaded from the same owner-scoped API calls.
    public sealed class Workshop : ComponentBase
    {
        [Inject] private GenerationApiClient Client { get; set; } = default!;
        [Inject] private Probe Seen { get; set; } = default!;
        [Parameter] public Guid ProjectId { get; set; }
        [Parameter] public Guid? BoardId { get; set; }
        [Parameter] public bool Locked { get; set; }
        private ProjectResponse? project;
        private GenerationResponse? board;
        private (Guid Project, Guid? Board)? loaded;

        protected override async Task OnParametersSetAsync()
        {
            var requested = (ProjectId, BoardId);
            if (loaded == requested && project is not null) return;
            if (loaded?.Project != ProjectId) project = null;
            loaded = requested;
            var loadedProject = project ?? await Client.GetProjectAsync(ProjectId, default);
            var loadedBoard = BoardId is { } id ? await Client.GetAsync(id, default) : null;
            if (loaded != requested) return;
            project = loadedProject;
            board = loadedBoard;
        }

        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
        {
            if (project is null) return;
            builder.OpenComponent<StudioAuthorTools>(0);
            builder.SetKey(project.ProjectId);
            builder.AddAttribute(1, nameof(StudioAuthorTools.Project), project);
            builder.AddAttribute(2, nameof(StudioAuthorTools.Board), board);
            builder.AddAttribute(3, nameof(StudioAuthorTools.DirtyChanged),
                EventCallback.Factory.Create<bool>(this, value => Seen.Dirty.Add(value)));
            builder.AddAttribute(4, nameof(StudioAuthorTools.Changed), EventCallback.Factory.Create(this, () => Seen.Changes++));
            builder.AddAttribute(5, nameof(StudioAuthorTools.BoardSubmitted),
                EventCallback.Factory.Create<GenerationResponse>(this, submitted => Seen.Boards.Add(submitted)));
            builder.AddAttribute(6, nameof(StudioAuthorTools.Locked), Locked);
            builder.CloseComponent();
        }
    }

    public sealed class LetteringWorkshop : ComponentBase
    {
        [Parameter] public Guid ProjectId { get; set; }
        [Parameter] public Guid? BoardId { get; set; }
        [Parameter] public bool Locked { get; set; }

        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
        {
            builder.OpenComponent<BoardLetteringEditor>(0);
            builder.AddAttribute(1, nameof(BoardLetteringEditor.LoadOnOpen), true);
            builder.AddAttribute(2, nameof(BoardLetteringEditor.ProjectId), ProjectId);
            builder.AddAttribute(3, nameof(BoardLetteringEditor.BoardId), BoardId!.Value);
            builder.CloseComponent();
        }
    }

    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation() => Initialize("https://workshop.test/", "https://workshop.test/");
        protected override void SetNavigationLockState(bool value) { }
        protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).ToString();
    }

    private sealed class NoTokenProvider : IAccessTokenProvider
    {
        public ValueTask<AccessTokenResult> RequestAccessToken() => throw new NotSupportedException();
        public ValueTask<AccessTokenResult> RequestAccessToken(AccessTokenRequestOptions options) => throw new NotSupportedException();
    }

    private sealed class NoJsRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => ValueTask.FromResult(default(T)!);
    }
}
