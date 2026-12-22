using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Tests;

public sealed partial class GenerationSnapshotTests
{
    [Fact]
    public async Task GuidedContinuity_FreezesOnlyPlacedAuthoredFacts_AndUsesThemInParallelAndOnRetry()
    {
        var checks = new Checkpoints();
        await using var db = CreateContext(checks);
        var project = CreateProject();
        var blobs = new MemoryBlobs();
        var reference = AddReference(blobs, project);
        project.Characters.Add(new() { Id = "uploader", Name = "Unrelated identity", References = [project.Characters[0].References[0]] });
        project.Characters[0].References.Clear();
        var draft = await SaveStoryboardAsync(db, project, includeOmitted: true);
        var lookup = new ReferenceLookup(reference);
        var bibleService = new VisualBibleService(db, lookup, blobs);
        var bible = await bibleService.SaveAsync(Owner, project, new(1, 0,
            [
                new(null, VisualBibleKind.Location, null, "Harbor", "Unselected harbor architecture", null, null, [reference.Id]),
                new(null, VisualBibleKind.Prop, null, "Lantern", "Unselected prop guidance", null, null, []),
                new(null, VisualBibleKind.Style, null, "Ink", "Accepted inking style", null, null, [reference.Id])
            ]), default);
        var (first, second) = (draft.Placements[0], draft.Placements[1]);
        var (location, prop, style) = (bible.Entries[0], bible.Entries[1], bible.Entries[2]);
        var continuityService = new ComicContinuityService(db);
        var saved = await continuityService.SaveAsync(project, new(ComicContinuityService.Read(project)!.Version,
            [
                new(first.SceneId, first.PanelId, new(location.Id, "Dusk", null),
                    new(null, null, [new("hero", ContinuitySide.Left, ContinuitySide.Right, ContinuitySide.Right, "Raincoat", [prop.Id])])),
                new(second.SceneId, second.PanelId,
                    new(null, "Midnight", [new("hero", null, null, ContinuitySide.Left, null, [])]), new(null, null, [])),
                new(first.SceneId, Assert.Single(draft.OmittedPanelIds), new(null, "Unrelated omitted state", null), null)
            ]), default);
        var warning = saved.Warnings.Single(warning => warning.Key.Kind == ContinuityWarningKind.DirectionReversal);
        saved = await continuityService.DecideAsync(project, new(saved.Version, warning.Key,
            new(ContinuityExceptionKind.Crossing, "Private editorial explanation.")), default);
        Assert.Contains(saved.Warnings, warning => warning.Explanation is null);

        var approval = (await new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, null), default)).Draft!.Approval!;
        var queue = new Queue(checks);
        var api = CreateApi(db, blobs, queue, lookup);
        var response = await api.CreateGuidedBoardAsync(Owner, project, new(1, draft.Revision, approval.ApprovalId,
            new(bible.Revision, [new(second.PanelId, [style.Id])])), default);
        Assert.Equal(4, response.Run!.SnapshotVersion);
        Assert.Equal(approval.ApprovalId, response.Run.StoryboardApproval!.ApprovalId);
        var document = checks.Saved.Last();
        var snapshot = document.InputSnapshot!;
        var accepted = snapshot.Continuity!;
        Assert.Equal((saved.Version.Revision, 1, bible.Revision), (accepted.Revision, accepted.ScriptRevision, accepted.BibleRevision));
        Assert.Equal(BoardContextBuilder.ContinuityVersion, Assert.Single(document.Executions).ContextVersion);
        var (firstInput, secondInput) = (accepted.Panels[0], accepted.Panels[1]);
        Assert.Equal(new[] { (1, first.SceneId, first.PanelId), (2, second.SceneId, second.PanelId) },
            accepted.Panels.Select(panel => (panel.Number, panel.SceneId, panel.PanelId)));
        Assert.Null(firstInput.Before!.VisibleCharacters);
        Assert.Equal(new GenerationInputContinuityEntry(location.Id, "Harbor"), firstInput.Before.Location);
        var hero = Assert.Single(firstInput.After!.VisibleCharacters!);
        Assert.Equal("hero", hero.CharacterId);
        Assert.Equal((ContinuitySide.Left, ContinuitySide.Right, ContinuitySide.Right), (hero.Position, hero.Gaze, hero.Movement));
        Assert.Equal(new GenerationInputContinuityEntry(prop.Id, "Lantern"), Assert.Single(hero.HeldProps!));
        Assert.Empty(Assert.Single(secondInput.Before!.VisibleCharacters!).HeldProps!);
        Assert.Empty(secondInput.After!.VisibleCharacters!);
        Assert.Empty(BoardContextBuilder.Build(snapshot, 1).GetReferences());
        Assert.Equal(reference.Id, Assert.Single(BoardContextBuilder.Build(snapshot, 2).GetReferences()).Id);

        var snapshotType = db.Model.FindEntityType(typeof(GenerationDocument))!.FindNavigation(nameof(GenerationDocument.InputSnapshot))!.TargetEntityType;
        var property = snapshotType.FindProperty(nameof(GenerationInputSnapshot.Continuity))!;
        var converter = property.GetValueConverter()!;
        var persisted = Assert.IsType<string>(converter.ConvertToProvider(accepted));
        var reloaded = Assert.IsType<GenerationInputContinuity>(converter.ConvertFromProvider(persisted));
        Assert.Equal(persisted, converter.ConvertToProvider(reloaded));
        Assert.DoesNotContain("Unrelated omitted state", persisted);
        Assert.DoesNotContain("Private editorial explanation", persisted);

        var editedScript = ProjectService.ReadComicScript(project)!;
        editedScript.Scenes[0].Panels[0].ImagePrompt = "Live changed storyboard prompt";
        await new ProjectService(db, null!).SaveComicScriptAsync(project, editedScript, default);
        await bibleService.SaveAsync(Owner, project, new(1, bible.Revision,
            [new(location.Id, VisualBibleKind.Location, null, "Live changed harbor", "Live design", null, null, [])]), default);
        var changed = ComicContinuityService.Read(project)!;
        await continuityService.SaveAsync(project, new(changed.Version,
            [new(first.SceneId, first.PanelId, new(null, "Live changed time", null), null)]), default);
        project.Characters[0].Name = "Live changed identity";
        blobs.Content.Remove("references/" + reference.BlobName);

        var failSecond = true;
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider
        {
            Reject = body => failSecond && body.Contains("Red bicycle", StringComparison.Ordinal),
            BeforeReply = async (body, token) =>
            {
                if (!failSecond)
                    return;
                (body.Contains("Blue kite", StringComparison.Ordinal) ? firstStarted : secondStarted).TrySetResult();
                await Task.WhenAll(firstStarted.Task, secondStarted.Task).WaitAsync(TimeSpan.FromSeconds(10), token);
            }
        };
        await using var workerDb = CreateContext(new Checkpoints());
        workerDb.Generations.Attach(document);
        var worker = CreateWorker(workerDb, blobs, provider);
        var message = Assert.Single(queue.Messages).Body.ToObjectFromJson<BoardGenerationRequestMessage>()!;
        await ProcessAsync(worker, message, document, project);
        var selectedFirst = document.Panels[0].ImageBlobName;
        var selectedBoard = document.BoardBlobName;
        Assert.NotNull(selectedFirst);
        Assert.NotNull(selectedBoard);
        Assert.Equal(PanelGenerationStatus.Failed, document.Panels[1].Status);

        var retry = Guid.NewGuid();
        Assert.True(PanelVersionCommands.CreateAttempt(document, 2, retry, document.Revision, true, null, null, DateTimeOffset.UtcNow));
        failSecond = false;
        await ProcessAsync(worker, message with
        {
            SchemaVersion = 4, CommandId = retry.ToString("D"), PanelNumber = 2, Operation = "panel", Revision = document.Revision
        }, document, project);
        Assert.Equal(PanelGenerationStatus.Completed, document.Panels[1].Versions.Single(version => version.Id == retry.ToString("D")).Status);
        Assert.Equal(selectedFirst, document.Panels[0].ImageBlobName);
        Assert.Equal(selectedBoard, document.BoardBlobName);
        Assert.Equal(PanelGenerationStatus.Failed, document.Panels[1].Status);

        var firstPrompt = Assert.Single(provider.Requests, body => body.Contains("Blue kite", StringComparison.Ordinal));
        Assert.Contains("Location: Harbor", firstPrompt);
        Assert.Contains("Time: Dusk", firstPrompt);
        Assert.Contains("Visible character: Accepted identity; position: Left; gaze: Right; movement: Right; outfit: Raincoat; held props: Lantern", firstPrompt);
        Assert.DoesNotContain("Midnight", firstPrompt);
        Assert.DoesNotContain("Reference tile", firstPrompt);
        var secondPrompts = provider.Requests.Where(body => body.Contains("Red bicycle", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, secondPrompts.Length);
        Assert.All(secondPrompts, body =>
        {
            Assert.Contains("Time: Midnight", body);
            Assert.Contains("movement: Left; held props: none", body);
            Assert.Contains("Visible characters: none.", body);
            Assert.Contains("Accepted inking style", body);
            Assert.Contains("Reference tile(s): 1", body);
            Assert.DoesNotContain("Dusk", body);
            Assert.DoesNotContain("Lantern", body);
        });
        Assert.All(provider.Requests, body =>
        {
            Assert.DoesNotContain("Live changed", body);
            Assert.DoesNotContain("Unselected", body);
            Assert.DoesNotContain("Unrelated", body);
            Assert.DoesNotContain("Private editorial explanation", body);
        });
    }

    [Theory]
    [InlineData("foreign-owner")]
    [InlineData("stale-script")]
    [InlineData("stale-bible")]
    [InlineData("wrong-scene")]
    [InlineData("missing-character")]
    [InlineData("unsupported-schema")]
    [InlineData("oversized")]
    public async Task GuidedContinuity_RejectsInvalidInputsBeforeApprovalConsumptionOrDispatch(string failure)
    {
        var checks = new Checkpoints { ProjectStore = new ProjectCheckpoint() };
        await using var db = CreateContext(checks);
        var project = CreateProject();
        var draft = await SaveStoryboardAsync(db, project);
        var first = draft.Placements[0];
        var service = new ComicContinuityService(db);
        var state = new PanelContinuity(first.SceneId, first.PanelId, new(null, null,
            [new("hero", null, null, null, null, null)]), null);
        if (failure == "oversized")
        {
            project.Characters.AddRange(Enumerable.Range(1, 3)
                .Select(index => new ProjectCharacter { Id = $"cast-{index}", Name = new string('n', 1500) }));
            state = state with
            {
                Before = new(null, null, project.Characters.Select(character =>
                    new ContinuityCharacter(character.Id, null, null, null, null, null)).ToArray())
            };
        }
        await service.SaveAsync(project, new(ComicContinuityService.Read(project)!.Version, [state]), default);
        var scriptRevision = 1;
        var blobs = new MemoryBlobs();
        if (failure == "stale-script")
        {
            await new ProjectService(db, null!).SaveComicScriptAsync(project, ProjectService.ReadComicScript(project)!, default);
            scriptRevision++;
            draft = (await new ComicStoryboardService(db).SaveAsync(project,
                new(1, draft.Revision, scriptRevision, draft.Template, draft.Placements, []), default)).Draft!;
        }
        else if (failure == "stale-bible")
            await new VisualBibleService(db, new ReferenceLookup(), blobs).SaveAsync(Owner, project,
                new(1, 0, [new(null, VisualBibleKind.Prop, null, "Compass", "Silver prop", null, null, [])]), default);
        else if (failure is "wrong-scene" or "missing-character")
        {
            var stored = JsonSerializer.Deserialize<ComicContinuity>(project.ComicContinuityJson!, Json)!;
            var invalid = failure == "wrong-scene" ? state with { SceneId = Guid.NewGuid() } :
                state with { Before = new(null, null, [new("unknown", null, null, null, null, null)]) };
            project.ComicContinuityJson = JsonSerializer.Serialize(stored with { States = [invalid] }, Json);
        }
        else if (failure == "unsupported-schema")
        {
            var stored = JsonSerializer.Deserialize<ComicContinuity>(project.ComicContinuityJson!, Json)!;
            project.ComicContinuityJson = JsonSerializer.Serialize(stored with { SchemaVersion = 2 }, Json);
        }

        var approval = (await new ComicStoryboardService(db).ApproveAsync(project,
            new(scriptRevision, draft.Revision, null), default)).Draft!.Approval!;
        var etag = project.ETag;
        var queue = new Queue();
        var api = CreateApi(db, blobs, queue);
        var request = new CreateGuidedBoardRequest(scriptRevision, draft.Revision, approval.ApprovalId);
        if (failure == "oversized")
            await Assert.ThrowsAsync<ArgumentException>(() => api.CreateGuidedBoardAsync(Owner, project, request, default));
        else
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => api.CreateGuidedBoardAsync(
                failure == "foreign-owner" ? "foreign-owner" : Owner, project, request, default));
        Assert.Null(ComicStoryboardService.Read(project)!.Draft!.SubmittedApprovalId);
        Assert.Equal(etag, project.ETag);
        Assert.Empty(checks.Saved);
        Assert.Empty(queue.Messages);
        Assert.Empty(blobs.Content);

        var freeForm = await api.CreateBoardAsync(Owner, project,
            new("Free-form board", null, false, null, [new("Independent prompt", [])]), default);
        Assert.Equal(1, freeForm.Run!.SnapshotVersion);
        Assert.Null(checks.Saved.Last().InputSnapshot!.Continuity);
        Assert.Single(queue.Messages);
    }

    [Fact]
    public async Task GuidedContinuity_LeavesOmittedOnlyStaleStateOutWithoutBlockingSubmission()
    {
        var checks = new Checkpoints();
        await using var db = CreateContext(checks);
        var project = CreateProject();
        var draft = await SaveStoryboardAsync(db, project, includeOmitted: true);
        var continuity = new ComicContinuityService(db);
        await continuity.SaveAsync(project, new(ComicContinuityService.Read(project)!.Version,
            [new(draft.Placements[0].SceneId, Assert.Single(draft.OmittedPanelIds), new(null, "Ignored facts", null), null)]), default);
        var blobs = new MemoryBlobs();
        await new VisualBibleService(db, new ReferenceLookup(), blobs).SaveAsync(Owner, project,
            new(1, 0, [new(null, VisualBibleKind.Style, null, "Paper", "Ink on cotton paper", null, null, [])]), default);
        Assert.True(ComicContinuityService.Read(project)!.RequiresReview);

        var approval = (await new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, null), default)).Draft!.Approval!;
        var queue = new Queue(checks);
        var response = await CreateApi(db, blobs, queue).CreateGuidedBoardAsync(Owner, project,
            new(1, draft.Revision, approval.ApprovalId), default);
        Assert.Equal(2, response.Run!.SnapshotVersion);
        Assert.Null(checks.Saved.Last().InputSnapshot!.Continuity);
        Assert.Single(queue.Messages);
    }
}
