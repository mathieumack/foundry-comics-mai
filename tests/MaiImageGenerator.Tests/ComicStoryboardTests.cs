using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WebModels = MaiImageGenerator.Web.Models;

namespace MaiImageGenerator.Tests;

public sealed class ComicStoryboardTests
{
    [Theory]
    [InlineData(1, BoardTemplate.Dynamic2)]
    [InlineData(5, BoardTemplate.Dynamic2)]
    [InlineData(6, BoardTemplate.Standard)]
    [InlineData(8, BoardTemplate.Standard)]
    public async Task PacingFitsSupportedLayouts_AndDoesNotSaveOrCreateWork(int count, BoardTemplate emotionTemplate)
    {
        var script = new ComicScriptDraft
        {
            Revision = 4,
            Brief = new() { Format = ComicScriptFormat.Custom, TargetPanelCount = count },
            Scenes = [new()
            {
                Id = Guid.NewGuid(), Order = 1, Panels = Enumerable.Range(1, count)
                    .Select(order => new ComicScriptPanel { Id = Guid.NewGuid(), Order = order }).ToList()
            }]
        };
        var project = Project(script);
        var checkpoint = new Checkpoint();
        await using var db = Context(project, checkpoint);
        var source = ComicStoryboardService.Read(project)!;
        var options = ComicPacingService.Derive(project, script.Revision, 0).Options;
        Assert.Equal(
            new[] { BoardTemplate.Storyline, BoardTemplate.Dynamic1, emotionTemplate },
            options.Select(option => option.Template));
        Assert.Equal(source.SourcePanels.Select(panel => panel.PanelId), options[2].PanelIds);
        foreach (var option in options)
        {
            Assert.Equal(Math.Min(count, source.Layouts[option.Template].Slots.Count), option.PanelIds.Count);
            Assert.Equal(source.SourcePanels[0].PanelId, option.PanelIds[0]);
            Assert.Equal(source.SourcePanels[^1].PanelId, option.PanelIds[^1]);
        }

        Assert.Throws<ComicEditorialConflictException>(() => ComicPacingService.Derive(project, script.Revision - 1, 0));
        Assert.Throws<ComicEditorialConflictException>(() => ComicPacingService.Derive(project, script.Revision, 1));
        Assert.Equal(0, checkpoint.Writes);
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Empty(db.Generations.Local);
    }

    [Fact]
    public void PacingRejectsClashingSavedSlotsInsteadOfDisplayingAnAmbiguousOriginal()
    {
        var script = Script();
        script.Scenes[0].Panels[1].Dialogue = null;
        var project = Project(script);
        var workspace = ComicStoryboardService.Read(project)!;
        var placements = Placements(workspace);
        placements[1] = placements[1] with { Slot = placements[0].Slot };
        project.ComicStoryboardJson = JsonSerializer.Serialize(
            new ComicStoryboardDraft(1, 2, script.Revision, BoardTemplate.Dynamic1, placements, []), JsonSerializerOptions.Web);

        Assert.Throws<InvalidDataException>(() => ComicPacingService.Derive(project, script.Revision, 2));
    }

    [Theory]
    [InlineData("changed-preview")]
    [InlineData("changed-template")]
    [InlineData("missing-discard")]
    [InlineData("duplicate-remap")]
    [InlineData("foreign-panel")]
    [InlineData("unsupported-slot")]
    [InlineData("changed-etag")]
    public async Task PacingRejectsInvalidOrStaleApplyWithoutChangingEitherDraft(string fault)
    {
        var project = Project(Script());
        project.Characters.Add(new() { Id = "eli" });
        var request = PacingRequest(project);
        var scriptJson = project.ComicScriptJson;
        var omitted = Assert.IsType<Guid[]>(request.ConfirmedDiscardedPanelIds);
        request = fault switch
        {
            "changed-preview" => request with { Option = request.Option with { PanelIds = request.Option.PanelIds.Reverse().ToArray() } },
            "changed-template" => request with { Option = request.Option with { Template = BoardTemplate.Standard } },
            "missing-discard" => request with { ConfirmedDiscardedPanelIds = [] },
            "duplicate-remap" => request with { Remaps = [new(omitted[0], 1), new(omitted[0], 2)] },
            "foreign-panel" => request with { Remaps = [new(Guid.NewGuid(), 2)] },
            "unsupported-slot" => request with { Remaps = [new(omitted[0], 4)] },
            _ => request
        };
        if (fault == "changed-etag")
            project.ETag = "\"a concurrent save with the same creative revisions\"";

        var persisted = new PacingCheckpoint();
        await using var db = Context(project, persisted);
        var service = new ComicPacingService(db);
        if (fault == "changed-etag")
            await Assert.ThrowsAsync<ComicEditorialConflictException>(() => service.ApplyAsync(project, request, default));
        else
            await Assert.ThrowsAsync<ArgumentException>(() => service.ApplyAsync(project, request, default));
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Equal(scriptJson, project.ComicScriptJson);
        Assert.Null(project.ComicStoryboardJson);
        Assert.Null(project.ComicPacingUndoJson);
        Assert.Equal(0, persisted.Writes);
    }

    [Theory]
    [InlineData("current")]
    [InlineData("stale")]
    [InlineData("none")]
    public async Task PacingRemapAndUndoPreserveContentAndNeverRestoreApproval(string priorState)
    {
        var project = Project(Script());
        project.Characters.Add(new() { Id = "eli" });
        project.ETag = "\"before\"";
        var originalScript = project.ComicScriptJson;
        var source = ComicStoryboardService.Read(project)!;
        var approvalId = Guid.NewGuid();
        if (priorState != "none")
        {
            var oldPlacements = Placements(source);
            oldPlacements[1] = oldPlacements[1] with { FramingNotes = "keep this shot", TextSafeArea = new(8, 12, 45, 28) };
            if (priorState == "stale")
                oldPlacements[^1] = oldPlacements[^1] with { PanelId = Guid.NewGuid(), FramingNotes = "older panel" };
            var previous = new ComicStoryboardDraft(1, 2, priorState == "current" ? 4 : 3, BoardTemplate.Dynamic1,
                oldPlacements, [], new() { ApprovalId = approvalId }, approvalId);
            project.ComicStoryboardJson = JsonSerializer.Serialize(previous, JsonSerializerOptions.Web);
        }
        var original = ComicStoryboardService.Read(project)!.Draft;
        var request = PacingRequest(project);
        var retained = source.SourcePanels[1].PanelId;
        var displaced = request.Option.PanelIds[1];
        request = request with
        {
            Remaps = [new(retained, 2)],
            ConfirmedDiscardedPanelIds = request.ConfirmedDiscardedPanelIds.Where(id => id != retained).Append(displaced).ToArray()
        };
        var persisted = new PacingCheckpoint();
        await using var db = Context(project, persisted);
        var acceptedBoard = new GenerationDocument
        {
            Id = Guid.NewGuid().ToString("D"), OwnerId = project.OwnerId, ProjectId = project.Id,
            InputSnapshot = new() { StoryboardApproval = original?.Approval },
            Panels = [new() { Number = 1, SelectedVersionId = "selected-art" }],
            LetteringLayerJson = JsonSerializer.Serialize(new BoardLetteringLayer(1, 3, []), JsonSerializerOptions.Web)
        };
        var acceptedJson = JsonSerializer.Serialize(acceptedBoard);
        db.Attach(acceptedBoard);
        var service = new ComicPacingService(db);

        var applied = await service.ApplyAsync(project, request, default);
        Assert.True(applied.CanUndoPacing);
        Assert.Equal(1, persisted.Writes);
        Assert.Equal(5, applied.ScriptRevision);
        var draft = Assert.IsType<ComicStoryboardDraft>(applied.Draft);
        Assert.Equal((original?.Revision ?? 0) + 1, draft.Revision);
        Assert.Equal(applied.ScriptRevision, draft.ScriptRevision);
        Assert.Null(draft.Approval);
        Assert.Null(draft.SubmittedApprovalId);
        Assert.Equal(request.Option.PanelIds.Select((id, index) => index == 1 ? retained : id), draft.Placements.Select(p => p.PanelId));
        Assert.Equal(priorState == "none" ? null : "keep this shot", draft.Placements[1].FramingNotes);
        Assert.Equal(original?.Placements[1].TextSafeArea, draft.Placements[1].TextSafeArea);
        Assert.Equal(source.SourcePanels[1].SceneId, draft.Placements[1].SceneId);
        Assert.Equal(2, applied.Layouts[draft.Template].Slots[0].Column);
        Assert.Equal(originalScript, ComicScriptStorage.Serialize(ProjectService.ReadComicScript(project)! with { Revision = 4 }));
        await Assert.ThrowsAsync<ComicEditorialConflictException>(() => service.ApplyAsync(project, request, default));

        var appliedRevision = new ComicPacingRevision(5, draft.Revision, applied.PacingVersion!);
        await Assert.ThrowsAsync<ComicEditorialConflictException>(() => service.UndoAsync(project,
            appliedRevision with { ScriptRevision = 4 }, default));
        persisted.Reject = true;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.UndoAsync(project, appliedRevision, default));
        Assert.Equal(1, persisted.Writes);

        // A new HTTP request reads the last committed pair, not the failed request's tracked changes.
        var reloaded = new ProjectDocument
        {
            Id = project.Id, OwnerId = project.OwnerId, ETag = project.ETag, Type = project.Type,
            ComicScriptJson = persisted.Script, ComicStoryboardJson = persisted.Storyboard, ComicPacingUndoJson = persisted.Undo,
            Characters = [new() { Id = "eli" }]
        };
        persisted.Reject = false;
        await using var undoDb = Context(reloaded, persisted);
        undoDb.Attach(acceptedBoard);
        var undoService = new ComicPacingService(undoDb);
        var restored = await undoService.UndoAsync(reloaded, appliedRevision, default);
        Assert.Equal(2, persisted.Writes);
        Assert.Equal(acceptedJson, JsonSerializer.Serialize(acceptedBoard));
        Assert.Equal(6, restored.ScriptRevision);
        Assert.Equal(originalScript, ComicScriptStorage.Serialize(ProjectService.ReadComicScript(reloaded)! with { Revision = 4 }));
        Assert.False(restored.CanUndoPacing);
        if (original is null)
            Assert.Null(restored.Draft);
        else
        {
            var restoredDraft = Assert.IsType<ComicStoryboardDraft>(restored.Draft);
            Assert.Equal(draft.Revision + 1, restoredDraft.Revision);
            Assert.Equal(priorState == "current" ? 6 : 3, restoredDraft.ScriptRevision);
            Assert.Equal(original.Placements, restoredDraft.Placements);
            Assert.Null(restoredDraft.Approval);
            Assert.Null(restoredDraft.SubmittedApprovalId);
            Assert.Throws<DbUpdateConcurrencyException>(() => ComicStoryboardService.ResolveSubmission(reloaded,
                new(6, restoredDraft.Revision, approvalId)));
        }
        await Assert.ThrowsAsync<ComicEditorialConflictException>(() => undoService.UndoAsync(reloaded,
            new(6, restored.Draft?.Revision ?? 0, restored.PacingVersion!), default));
    }

    private static ApplyComicPacingRequest PacingRequest(ProjectDocument project)
    {
        var workspace = ComicStoryboardService.Read(project)!;
        var options = ComicPacingService.Derive(project, workspace.ScriptRevision, workspace.Draft?.Revision ?? 0);
        var fast = options.Options[0];
        var omitted = workspace.SourcePanels.Select(panel => panel.PanelId)
            .Union(workspace.Draft?.Placements.Select(panel => panel.PanelId) ?? [])
            .Except(fast.PanelIds).ToArray();
        return new(new(options.ScriptRevision, options.StoryboardRevision, options.PreviewVersion), fast, [], omitted);
    }

    [Fact]
    public async Task SaveAndReload_OnlyUseStoryboardResource_AndRenderSavedMappingAndSourceDialogue()
    {
        var project = Project(Script());
        var scriptJson = project.ComicScriptJson;
        var checkpoint = new Checkpoint();
        await using var db = Context(project, checkpoint);
        var service = new ComicStoryboardService(db);
        var projectId = Guid.Parse(project.Id);
        var requests = new List<HttpMethod>();
        using var http = new HttpClient(new StoryboardHandler(async (message, token) =>
        {
            Assert.Equal($"/api/projects/{projectId:D}/comic-storyboard", message.RequestUri!.AbsolutePath);
            requests.Add(message.Method);
            if (message.Method == HttpMethod.Put)
            {
                var request = await message.Content!.ReadFromJsonAsync<ComicStoryboardSaveRequest>(token);
                var saved = await service.SaveAsync(project, request!, token);
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(saved) };
            }

            Assert.Equal(HttpMethod.Get, message.Method);
            var reloaded = new ProjectDocument { ComicScriptJson = scriptJson, ComicStoryboardJson = checkpoint.Json };
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(ComicStoryboardService.Read(reloaded)) };
        })) { BaseAddress = new Uri("https://studio.test") };
        var client = new GenerationApiClient(http);

        var source = (await client.GetComicStoryboardAsync(projectId, default))!;
        Assert.Null(source.Draft);
        Assert.Equal(0, checkpoint.Writes);
        var draft = WebModels.ComicStoryboardMapping.Propose(source, null, WebModels.BoardTemplate.Dynamic2).Draft;
        var first = draft.Placements[0];
        var second = draft.Placements[1];
        var edited = draft with
        {
            Placements =
            [
                second with { Slot = 1, FramingNotes = "Leave room above the kite", TextSafeArea = new(8, 12, 45, 28) },
                first with { Slot = 2 },
                .. draft.Placements.Skip(2)
            ]
        };
        var saved = await client.SaveComicStoryboardAsync(projectId, source, edited, default);
        Assert.Equal(1, saved.Draft!.Revision);
        Assert.Equal(4, saved.Draft.ScriptRevision);
        Assert.Equal(edited.Placements, saved.Draft.Placements.ToArray());
        Assert.DoesNotContain("Look at the kite", checkpoint.Json!, StringComparison.Ordinal);
        Assert.Equal("Look at the kite!", saved.SourcePanels[1].Dialogue![0].Text);
        Assert.Null(saved.SourcePanels[0].Dialogue);
        Assert.Empty(saved.SourcePanels[2].Dialogue!);
        Assert.Equal(scriptJson, project.ComicScriptJson);
        Assert.Empty(db.Generations.Local);
        Assert.Equal(1, checkpoint.Writes);

        var html = WebUtility.HtmlDecode(await RenderAsync(client, projectId));
        Assert.Contains("Scénario v4 · Storyboard v1", html);
        Assert.Contains("de droite à gauche", html);
        Assert.Contains("1 · Scène 1, case 2", html);
        Assert.Contains("grid-column:1/span 2;grid-row:1/span 1;", html);
        Assert.Contains("left:8%;top:12%;width:45%;height:28%;", html);
        Assert.Contains("Leave room above the kite", html);
        Assert.Contains("Look at the kite!", html);
        Assert.Equal(new[] { HttpMethod.Get, HttpMethod.Put, HttpMethod.Get }, requests);
    }

    [Fact]
    public async Task Remap_RequiresExactlyTheDiscardedPanelIds_AndDoesNotDeleteAnythingFromScript()
    {
        var project = Project(Script(6));
        var originalScript = project.ComicScriptJson;
        var checkpoint = new Checkpoint();
        await using var db = Context(project, checkpoint);
        var service = new ComicStoryboardService(db);
        var workspace = ComicStoryboardService.Read(project)!;
        var panels = Placements(workspace);
        var saved = await service.SaveAsync(project, Request(workspace, BoardTemplate.Standard, panels), default);
        var originalStoryboard = checkpoint.Json;
        var clientState = JsonSerializer.Deserialize<WebModels.ComicStoryboardWorkspace>(
            JsonSerializer.Serialize(saved, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;

        var proposal = WebModels.ComicStoryboardMapping.Propose(clientState, clientState.Draft, WebModels.BoardTemplate.Storyline);
        Assert.Equal(panels.Skip(3).Select(panel => panel.PanelId), proposal.DiscardedPanelIds);
        Assert.Equal(panels.Take(3).Select(panel => panel.PanelId), proposal.Draft.Placements.Select(panel => panel.PanelId));
        Assert.Equal(panels.Length, clientState.Draft!.Placements.Count);
        Assert.Contains("do not lose this note", originalStoryboard!);
        var retained = panels.Take(3).ToArray();
        var removed = proposal.DiscardedPanelIds.ToArray();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveAsync(project, Request(saved, (BoardTemplate)999, retained, removed), default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(project, Request(saved, BoardTemplate.Storyline, retained), default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveAsync(project, Request(saved, BoardTemplate.Storyline, retained, [removed[0], removed[1], retained[0].PanelId]), default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(project, Request(saved, BoardTemplate.Storyline,
            [retained[0] with { SceneId = Guid.NewGuid() }, retained[1], retained[2]], removed), default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(project, Request(saved, BoardTemplate.Storyline,
            [retained[0], retained[1] with { Slot = 1 }, retained[2]], removed), default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(project, Request(saved, BoardTemplate.Storyline,
            [retained[0] with { TextSafeArea = new(90, 8, 11, 40) }, retained[1], retained[2]], removed), default));
        Assert.Equal(originalStoryboard, project.ComicStoryboardJson);
        Assert.Equal(1, checkpoint.Writes);

        var accepted = await service.SaveAsync(project, Request(saved, BoardTemplate.Storyline, retained, removed), default);
        Assert.Equal(removed, accepted.Draft!.OmittedPanelIds);
        Assert.Equal(2, accepted.Draft.Revision);
        Assert.Equal(originalScript, project.ComicScriptJson);
        Assert.Equal(6, accepted.SourcePanels.Count);
        var widened = await service.SaveAsync(project, Request(accepted, BoardTemplate.Standard, [.. retained, panels[3]]), default);
        Assert.Equal(removed.Skip(1), widened.Draft!.OmittedPanelIds);
    }

    [Fact]
    public async Task StaleRevisionsAndETagConflictLeaveLastSave_AndRebasePreservesSurvivingPlacements()
    {
        var script = Script();
        var project = Project(script);
        var checkpoint = new Checkpoint();
        await using var db = Context(project, checkpoint);
        var service = new ComicStoryboardService(db);
        var workspace = ComicStoryboardService.Read(project)!;
        var initial = Request(workspace, BoardTemplate.Dynamic1, Placements(workspace));
        var saved = await service.SaveAsync(project, initial, default);
        var json = checkpoint.Json;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.SaveAsync(project, initial, default));
        var missing = script.Scenes[0].Panels[0];
        script.Scenes[0].Panels[0] = new ComicScriptPanel { Id = Guid.NewGuid(), Order = missing.Order };
        var currentScript = script with { Revision = 5 };
        currentScript.Brief.ReadingDirection = ComicReadingDirection.LeftToRight;
        project.ComicScriptJson = JsonSerializer.Serialize(currentScript, JsonSerializerOptions.Web);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            service.SaveAsync(project, Request(saved, BoardTemplate.Dynamic1, saved.Draft!.Placements), default));
        Assert.Equal(json, project.ComicStoryboardJson);
        var stale = JsonSerializer.Deserialize<WebModels.ComicStoryboardWorkspace>(
            JsonSerializer.Serialize(ComicStoryboardService.Read(project), JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;
        Assert.Equal(5, stale.ScriptRevision);
        Assert.Equal(4, stale.Draft!.ScriptRevision);

        var remap = WebModels.ComicStoryboardMapping.Propose(stale, stale.Draft, stale.Draft.Template);
        Assert.Equal([missing.Id], remap.DiscardedPanelIds);
        Assert.Equal("do not lose this note", remap.Draft.Placements.Single(panel => panel.PanelId == initial.Placements[^1].PanelId).FramingNotes);
        Assert.Equal(script.Scenes[0].Panels[0].Id, remap.Draft.Placements[^1].PanelId);
        var updated = JsonSerializer.Deserialize<ComicStoryboardPlacement[]>(JsonSerializer.Serialize(remap.Draft.Placements))!;
        var request = new ComicStoryboardSaveRequest(1, 1, 5, BoardTemplate.Dynamic1, updated, remap.DiscardedPanelIds);

        checkpoint.Reject = true;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.SaveAsync(project, request, default));
        Assert.Equal(1, checkpoint.Writes);
        Assert.Equal(json, checkpoint.Json);
        var reloaded = new ProjectDocument { ComicScriptJson = project.ComicScriptJson, ComicStoryboardJson = checkpoint.Json };
        await using var reopened = Context(reloaded, new Checkpoint());
        var rebased = await new ComicStoryboardService(reopened).SaveAsync(reloaded, request, default);
        Assert.Equal(2, rebased.Draft!.Revision);
        Assert.Equal(5, rebased.Draft.ScriptRevision);
        Assert.Equal(updated, rebased.Draft.Placements.ToArray());
    }

    [Fact]
    public async Task MissingScriptRendersAnEmptyWorkspace_AndUnauthenticatedRequestsNeverLookUpAProject()
    {
        var projectId = Guid.NewGuid();
        Assert.Null(ComicStoryboardService.Read(new ProjectDocument()));
        using var http = new HttpClient(new StoryboardHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal($"/api/projects/{projectId:D}/comic-storyboard", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        })) { BaseAddress = new Uri("https://studio.test") };
        var html = WebUtility.HtmlDecode(await RenderAsync(new GenerationApiClient(http), projectId));
        Assert.Contains("Enregistrez d’abord votre scénario", html);
        Assert.DoesNotContain("Enregistrer le storyboard", html);

        var controller = new ProjectsController(new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            null!, null!, null!, null!, null!);
        Assert.IsType<UnauthorizedResult>((await controller.GetComicStoryboard(projectId, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.SaveComicStoryboard(projectId, null!, null!, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.ApproveComicStoryboard(projectId, null!, null!, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.CreateGuidedBoard(projectId, null!, default)).Result);
    }

    [Fact]
    public async Task GuidedActions_UseSeparateRevisionOnlyRequests_AndRenderThePersistedApprovalState()
    {
        var script = Script();
        foreach (var panel in script.Scenes.SelectMany(scene => scene.Panels))
            panel.VisibleAction = "A visible action.";
        var project = Project(script);
        var projectId = Guid.Parse(project.Id);
        var checkpoint = new Checkpoint();
        await using var db = Context(project, checkpoint);
        var service = new ComicStoryboardService(db);
        var initial = ComicStoryboardService.Read(project)!;
        var saved = await service.SaveAsync(project, Request(initial, BoardTemplate.Dynamic2, Placements(initial)), default);
        var guid = Guid.NewGuid();
        using var http = new HttpClient(new StoryboardHandler(async (message, token) =>
        {
            var path = message.RequestUri!.AbsolutePath;
            if (message.Method == HttpMethod.Get)
            {
                Assert.Equal($"/api/projects/{projectId:D}/comic-storyboard", path);
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(ComicStoryboardService.Read(project)) };
            }
            Assert.Equal(HttpMethod.Post, message.Method);
            if (path.EndsWith("/approval", StringComparison.Ordinal))
            {
                Assert.Equal($"/api/projects/{projectId:D}/comic-storyboard/approval", path);
                var request = await message.Content!.ReadFromJsonAsync<ApproveComicStoryboardRequest>(token);
                Assert.Equal(new ApproveComicStoryboardRequest(4, 1, null), request);
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(await service.ApproveAsync(project, request!, token)) };
            }
            Assert.Equal($"/api/projects/{projectId:D}/guided-boards", path);
            var submission = await message.Content!.ReadFromJsonAsync<CreateGuidedBoardRequest>(token);
            var current = ComicStoryboardService.Read(project)!.Draft!;
            Assert.Equal(new CreateGuidedBoardRequest(4, 1, current.Approval!.ApprovalId), submission);
            project.ComicStoryboardJson = JsonSerializer.Serialize(current with { SubmittedApprovalId = submission!.ApprovalId }, JsonSerializerOptions.Web);
            return new(HttpStatusCode.Created) { Content = JsonContent.Create(new { GenerationId = guid }) };
        })) { BaseAddress = new Uri("https://studio.test") };
        var client = new GenerationApiClient(http);

        var unapproved = WebUtility.HtmlDecode(await RenderAsync(client, projectId));
        Assert.Contains("Approuver cette révision", unapproved);
        Assert.DoesNotContain("Illustrer le storyboard approuvé", unapproved);
        Assert.Equal(1, checkpoint.Writes);

        var workspace = (await client.GetComicStoryboardAsync(projectId, default))!;
        var approved = await client.ApproveComicStoryboardAsync(projectId, workspace.Draft!, default);
        Assert.Equal(saved.Draft!.Revision, approved.Draft!.Revision);
        Assert.Equal(2, checkpoint.Writes);
        Assert.Empty(db.Generations.Local);
        var approvedHtml = WebUtility.HtmlDecode(await RenderAsync(client, projectId));
        Assert.Contains("Illustrer le storyboard approuvé", approvedHtml);
        Assert.DoesNotMatch("disabled[^>]*>Illustrer le storyboard approuvé", approvedHtml);
        var dirtyHtml = WebUtility.HtmlDecode(await RenderAsync(client, projectId, scriptDirty: true));
        Assert.Contains("Enregistrez le scénario modifié", dirtyHtml);
        Assert.Matches("disabled[^>]*>Illustrer le storyboard approuvé", dirtyHtml);

        var board = await client.CreateGuidedBoardAsync(projectId, new(4, 1, approved.Draft.Approval!.ApprovalId), default);
        Assert.Equal(guid, board.GenerationId);
        var consumed = WebUtility.HtmlDecode(await RenderAsync(client, projectId));
        Assert.Contains("Approuver un nouvel envoi de cette révision", consumed);
        Assert.DoesNotContain("Illustrer le storyboard approuvé", consumed);
    }

    [Fact]
    public async Task GuidedIllustration_ListsOnlyPlacedPanelsWithoutVisualsAndDisablesSubmission()
    {
        var script = Script();
        script.Scenes[0].Panels[0].VisibleAction = "A kite rises.";
        script.Scenes[0].Panels[1].DepictedInstant = "  ";
        script.Scenes[0].Panels[2].ImagePrompt = "A child waves.";
        var project = Project(script);
        var projectId = Guid.Parse(project.Id);
        await using var db = Context(project, new Checkpoint());
        var service = new ComicStoryboardService(db);
        var initial = ComicStoryboardService.Read(project)!;
        var placements = Placements(initial).Take(3).ToArray();
        var saved = await service.SaveAsync(project, Request(initial, BoardTemplate.Dynamic2, placements,
            initial.SourcePanels.Skip(3).Select(panel => panel.PanelId).ToArray()), default);
        await service.ApproveAsync(project, new(saved.ScriptRevision, saved.Draft!.Revision, null), default);
        using var http = new HttpClient(new StoryboardHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = JsonContent.Create(ComicStoryboardService.Read(project)) })))
            { BaseAddress = new Uri("https://studio.test") };

        var html = WebUtility.HtmlDecode(await RenderAsync(new GenerationApiClient(http), projectId));

        Assert.Contains("Avant d’illustrer, ajoutez une consigne visuelle", html);
        Assert.Contains("Emplacement 2 · Scène 1, case 2", html);
        Assert.DoesNotContain("Emplacement 1 · Scène 1, case 1", html);
        Assert.DoesNotContain("Emplacement 3 · Scène 1, case 3", html);
        Assert.DoesNotContain("Emplacement 4 ·", html);
        Assert.Matches("disabled[^>]*>Illustrer le storyboard approuvé", html);
    }

    private static async Task<string> RenderAsync(GenerationApiClient client, Guid projectId, bool scriptDirty = false)
    {
        using var services = new ServiceCollection().AddLogging().AddSingleton(client)
            .AddSingleton<Microsoft.JSInterop.IJSRuntime>(new UnusedJS()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ComicStoryboardEditor>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(ComicStoryboardEditor.ProjectId)] = projectId,
                    [nameof(ComicStoryboardEditor.Active)] = true,
                    [nameof(ComicStoryboardEditor.ScriptDirty)] = scriptDirty,
                    [nameof(ComicStoryboardEditor.Characters)] = new[] { new WebModels.CharacterDraft { Id = "eli", Name = "Eli" } }
                }))).ToHtmlString());
    }

    private static ComicScriptDraft Script(int count = 5)
    {
        var panels = Enumerable.Range(1, count).Select(number => new ComicScriptPanel
        {
            Id = Guid.NewGuid(),
            Order = number,
            Dialogue = number switch
            {
                2 => [new() { Order = 1, SpeakerId = "eli", Text = "Look at the kite!" }],
                3 => [],
                _ => null
            }
        }).ToList();
        return new()
        {
            Revision = 4,
            Brief = new() { ReadingDirection = ComicReadingDirection.RightToLeft, TargetPanelCount = count, Format = (ComicScriptFormat)count },
            Scenes = [new() { Id = Guid.NewGuid(), Order = 1, Panels = panels.GetRange(0, 3) },
                new() { Id = Guid.NewGuid(), Order = 2, Panels = panels.Skip(3).Select((panel, index) =>
                {
                    panel.Order = index + 1;
                    return panel;
                }).ToList() }]
        };
    }

    private static ProjectDocument Project(ComicScriptDraft script) => new()
    {
        Id = Guid.NewGuid().ToString("D"),
        OwnerId = "test-owner",
        Type = ProjectType.Comic,
        ComicScriptJson = JsonSerializer.Serialize(script, JsonSerializerOptions.Web)
    };

    private static ComicStoryboardPlacement[] Placements(ComicStoryboardWorkspace workspace) => workspace.SourcePanels
        .Select((panel, index) => new ComicStoryboardPlacement(panel.SceneId, panel.PanelId, index + 1,
            index + 1 == workspace.SourcePanels.Count ? "do not lose this note" : null, null)).ToArray();

    private static ComicStoryboardSaveRequest Request(ComicStoryboardWorkspace workspace, BoardTemplate template,
        IReadOnlyList<ComicStoryboardPlacement> placements, IReadOnlyList<Guid>? confirmed = null) =>
        new(1, workspace.Draft?.Revision ?? 0, workspace.ScriptRevision, template, placements, confirmed ?? []);

    private static MaiImageGeneratorDbContext Context(ProjectDocument project, SaveChangesInterceptor checkpoint)
    {
        var context = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "storyboard-tests")
            .AddInterceptors(checkpoint).Options);
        context.Attach(project);
        return context;
    }

    internal sealed class PacingCheckpoint : SaveChangesInterceptor
    {
        public string? Script { get; private set; }
        public string? Storyboard { get; private set; }
        public string? Undo { get; private set; }
        public int Writes { get; private set; }
        public bool Reject { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var entry = Assert.Single(eventData.Context!.ChangeTracker.Entries(), entry => entry.State != EntityState.Unchanged);
            var project = Assert.IsType<ProjectDocument>(entry.Entity);
            Assert.True(entry.Property(nameof(ProjectDocument.ETag)).Metadata.IsConcurrencyToken);
            Assert.True(entry.Property(nameof(ProjectDocument.ComicScriptJson)).IsModified);
            Assert.True(entry.Property(nameof(ProjectDocument.ComicStoryboardJson)).IsModified);
            Assert.True(entry.Property(nameof(ProjectDocument.ComicPacingUndoJson)).IsModified);
            if (Reject)
                throw new DbUpdateConcurrencyException("A newer project ETag won.");
            Script = project.ComicScriptJson;
            Storyboard = project.ComicStoryboardJson;
            Undo = project.ComicPacingUndoJson;
            Writes++;
            eventData.Context.ChangeTracker.AcceptAllChanges();
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
        }
    }

    private sealed class Checkpoint : SaveChangesInterceptor
    {
        public string? Json { get; private set; }
        public int Writes { get; private set; }
        public bool Reject { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Reject)
                throw new DbUpdateConcurrencyException("A newer project ETag won.");
            var entry = Assert.Single(eventData.Context!.ChangeTracker.Entries<ProjectDocument>());
            Assert.True(entry.Property(item => item.ComicStoryboardJson).IsModified);
            Assert.False(entry.Property(item => item.ComicScriptJson).IsModified);
            Json = entry.Entity.ComicStoryboardJson;
            Writes++;
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
        }
    }

    private sealed class StoryboardHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class UnusedJS : Microsoft.JSInterop.IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException(identifier);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new InvalidOperationException(identifier);
    }
}
