using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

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
    public async Task SaveAndReload_OnlyUseStoryboardResource_AndKeepSourceDialogueOutOfTheDraft()
    {
        var project = Project(Script());
        var scriptJson = project.ComicScriptJson;
        var checkpoint = new Checkpoint();
        await using var db = Context(project, checkpoint);
        var service = new ComicStoryboardService(db);

        var source = ComicStoryboardService.Read(project)!;
        Assert.Null(source.Draft);
        Assert.Equal(0, checkpoint.Writes);
        var placements = Placements(source);
        var first = placements[0];
        var second = placements[1];
        ComicStoryboardPlacement[] edited =
        [
            second with { Slot = 1, FramingNotes = "Leave room above the kite", TextSafeArea = new(8, 12, 45, 28) },
            first with { Slot = 2 },
            .. placements.Skip(2)
        ];
        var saved = await service.SaveAsync(project, Request(source, BoardTemplate.Dynamic2, edited), default);
        Assert.Equal(1, saved.Draft!.Revision);
        Assert.Equal(4, saved.Draft.ScriptRevision);
        Assert.Equal(edited, saved.Draft.Placements.ToArray());
        Assert.DoesNotContain("Look at the kite", checkpoint.Json!, StringComparison.Ordinal);
        Assert.Equal("Look at the kite!", saved.SourcePanels[1].Dialogue![0].Text);
        Assert.Null(saved.SourcePanels[0].Dialogue);
        Assert.Empty(saved.SourcePanels[2].Dialogue!);
        Assert.Equal(scriptJson, project.ComicScriptJson);
        Assert.Empty(db.Generations.Local);
        Assert.Equal(1, checkpoint.Writes);

        var reloaded = ComicStoryboardService.Read(
            new ProjectDocument { ComicScriptJson = scriptJson, ComicStoryboardJson = checkpoint.Json })!;
        Assert.Equal(edited, reloaded.Draft!.Placements.ToArray());
        Assert.Equal("Look at the kite!", reloaded.SourcePanels[1].Dialogue![0].Text);
        Assert.Equal(ComicReadingDirection.RightToLeft, reloaded.ReadingDirection);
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

        Assert.Equal(panels.Length, saved.Draft!.Placements.Count);
        Assert.Contains("do not lose this note", originalStoryboard!);
        var retained = panels.Take(3).ToArray();
        var removed = panels.Skip(3).Select(panel => panel.PanelId).ToArray();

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
        var stale = ComicStoryboardService.Read(project)!;
        Assert.Equal(5, stale.ScriptRevision);
        Assert.Equal(4, stale.Draft!.ScriptRevision);

        var replacement = script.Scenes[0].Panels[0].Id;
        var updated = stale.Draft.Placements
            .Select(placement => placement.PanelId == missing.Id ? placement with { PanelId = replacement } : placement)
            .ToArray();
        Assert.Equal("do not lose this note", updated.Single(panel => panel.PanelId == initial.Placements[^1].PanelId).FramingNotes);
        var request = new ComicStoryboardSaveRequest(1, 1, 5, BoardTemplate.Dynamic1, updated, [missing.Id]);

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
    public async Task MissingScriptHasNoWorkspace_AndUnauthenticatedRequestsNeverLookUpAProject()
    {
        var projectId = Guid.NewGuid();
        Assert.Null(ComicStoryboardService.Read(new ProjectDocument()));

        var controller = new ProjectsController(new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            null!, null!, null!, null!, null!);
        Assert.IsType<UnauthorizedResult>((await controller.GetComicStoryboard(projectId, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.SaveComicStoryboard(projectId, null!, null!, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.ApproveComicStoryboard(projectId, null!, null!, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.CreateGuidedBoard(projectId, null!, default)).Result);
    }

    [Fact]
    public async Task Approval_UsesRevisionOnlyRequests_AndMarksThePersistedApprovalSubmittedWithoutCreatingWork()
    {
        var script = Script();
        foreach (var panel in script.Scenes.SelectMany(scene => scene.Panels))
            panel.VisibleAction = "A visible action.";
        var project = Project(script);
        var checkpoint = new Checkpoint();
        await using var db = Context(project, checkpoint);
        var service = new ComicStoryboardService(db);
        var initial = ComicStoryboardService.Read(project)!;
        var saved = await service.SaveAsync(project, Request(initial, BoardTemplate.Dynamic2, Placements(initial)), default);
        Assert.Null(saved.Draft!.Approval);
        Assert.Equal(1, checkpoint.Writes);

        var approved = await service.ApproveAsync(project, new ApproveComicStoryboardRequest(4, 1, null), default);
        Assert.Equal(saved.Draft.Revision, approved.Draft!.Revision);
        Assert.NotNull(approved.Draft.Approval);
        Assert.Null(approved.Draft.SubmittedApprovalId);
        Assert.Equal(2, checkpoint.Writes);
        Assert.Empty(db.Generations.Local);

        var approval = approved.Draft.Approval!;
        project.ComicStoryboardJson = JsonSerializer.Serialize(
            approved.Draft with { SubmittedApprovalId = approval.ApprovalId }, JsonSerializerOptions.Web);
        var consumed = ComicStoryboardService.Read(project)!.Draft!;
        Assert.Equal(approval.ApprovalId, consumed.SubmittedApprovalId);
        Assert.Equal(approval.ApprovalId, consumed.Approval!.ApprovalId);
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
}
