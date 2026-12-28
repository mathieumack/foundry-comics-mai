using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using Azure;
using Azure.Core;
using Azure.Messaging.ServiceBus;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MaiImageGenerator.Shared.Messages;
using System.Diagnostics;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenAI;
using SkiaSharp;
using Worker = MaiImageGenerator.Jobs.BoardGeneration.Services;

namespace MaiImageGenerator.Tests;

public sealed partial class GenerationSnapshotTests
{
    private const string Owner = "owner-a";
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;
    private static readonly FoundryOptions Settings = new()
    {
        Endpoint = "https://example.test",
        PromptModel = "accepted-text",
        ImageModel = "accepted-image",
        ImageRetryCount = 1,
        ImageRetryBaseDelayMilliseconds = 1
    };

    [Fact]
    public async Task StudioGuidedSubmissionRetainsReservedCorrelationThroughSnapshotAndQueue()
    {
        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        var project = CreateProject();
        var blobs = new MemoryBlobs();
        var queue = new Queue(checkpoints);
        var draft = await SaveStoryboardAsync(db, project);
        var approved = await new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, null), default);
        var reservedId = Guid.NewGuid();
        var response = await CreateApi(db, blobs, queue).CreateGuidedBoardAsync(Owner, project,
            new(1, draft.Revision, approved.Draft!.Approval!.ApprovalId), reservedId, default);

        Assert.Equal(reservedId, response.GenerationId);
        var message = Assert.Single(queue.Messages).Body.ToObjectFromJson<BoardGenerationRequestMessage>()!;
        Assert.Equal(reservedId.ToString("D"), message.BoardId);
        Assert.Equal(reservedId.ToString("D"), message.RunId);
        Assert.Equal(reservedId.ToString("D"), checkpoints.Saved.Last().InputSnapshot!.RunId);
        Assert.Equal(0, response.Budget!.ReservedModelCalls);
        Assert.Single(response.Executions!);
    }

    [Fact]
    public async Task StudioConfirmationRefreshesSamePlacementsBeforeExistingApprovalAndGuidedSubmission()
    {
        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        var project = CreateProject();
        var blobs = new MemoryBlobs();
        var queue = new Queue(checkpoints);
        var draft = await SaveStoryboardAsync(db, project);
        var script = ComicScriptStorage.Read(project)!;
        script.Scenes[0].Panels[0].Framing = "Updated author framing";
        await new ProjectService(db, null!).SaveComicScriptAsync(project, script, default);
        var context = StudioSessionContext.FromAuthenticatedRequest(Owner, Guid.Parse(project.Id));
        var proposal = new StudioGenerationProposal(Guid.NewGuid(), context.ProjectId, ChangeRisk.Paid, "board",
            draft.Placements.Select(item => item.PanelId).ToArray(), draft.Placements.Count, "Author confirmed",
            new(2, 0, draft.Revision, null), new string('A', 64), "Confirmed", Guid.NewGuid(), null, [], null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        var gateway = new StudioGenerationGateway(db, new(db), CreateApi(db, blobs, queue));

        await gateway.StartBoardAsync(context, project, proposal, default);

        var saved = ComicStoryboardService.Read(project)!.Draft!;
        Assert.Equal(2, saved.ScriptRevision);
        Assert.Equal(draft.Revision + 1, saved.Revision);
        Assert.Equal(draft.Placements, saved.Placements);
        Assert.Equal(saved.Approval!.ApprovalId, saved.SubmittedApprovalId);
        var input = checkpoints.Saved.Last().InputSnapshot!;
        Assert.Equal(2, input.StoryboardApproval!.ScriptRevision);
        Assert.Contains("Updated author framing", input.Panels[0].Prompt);
        Assert.Equal(proposal.GenerationId.ToString("D"), Assert.Single(queue.Messages).MessageId);
    }

    [Fact]
    public async Task Submission_PersistsSnapshotBeforeQueue_AndReadsFrozenCharacters()
    {
        using var activity = new Activity("Submit").SetIdFormat(ActivityIdFormat.W3C).Start();
        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        var blobs = new MemoryBlobs();
        var queue = new Queue(checkpoints);
        var project = CreateProject();
        db.Projects.Attach(project);
        queue.BeforeSend = _ => Assert.True(BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow));
        var service = CreateApi(db, blobs, queue);

        var response = await service.CreateBoardAsync(Owner, project,
            new CreateBoardRequest("Accepted title", null, false, null,
                [new PanelRequest("Accepted scene", ["hero"])]), CancellationToken.None);
        var document = Assert.Single(db.Generations.Local);
        Assert.Equal(4, document.SchemaVersion);
        Assert.False(BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow));
        Assert.Equal(document.Id, response.Run!.RunId);
        Assert.Equal(1, response.Run.SnapshotVersion);
        Assert.Null(response.Run.StoryboardApproval);
        Assert.Equal("accepted-image", response.Run.Settings.ImageDeployment);
        Assert.Null(response.Run.Settings.ImageModelVersion);
        Assert.Equal(BoardInputVersions.PromptTemplate, response.Run.PromptTemplateVersion);
        var message = Assert.Single(queue.Messages).Body.ToObjectFromJson<BoardGenerationRequestMessage>()!;
        Assert.Equal(activity.Id, message.TraceParent);
        Assert.Equal(3, message.SchemaVersion);
        Assert.Equal(document.Id, message.RunId);
        Assert.NotNull(checkpoints.Saved.Last().InputSnapshot);

        project.Context = "Changed context";
        project.Characters[0].Name = "Changed identity";
        project.Characters.Clear();
        document.Context = "Changed projection";
        document.Panels[0].Prompt = "Changed projection";
        document.Panels[0].CharacterIds.Clear();
        var saved = GenerationService.ToResponse(document, project);
        Assert.Equal("Accepted identity", Assert.Single(saved.Characters).Name);
        Assert.Equal("Accepted context", saved.Context);
        Assert.Equal("Accepted scene", Assert.Single(saved.Panels).Prompt);
        Assert.Equal(["hero"], saved.Panels[0].CharacterIds);
    }

    [Fact]
    public async Task GuidedSubmission_UsesSavedInputs_AndFreezesSparseRightToLeftLayoutThroughRetryAndRedelivery()
    {
        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        var project = CreateProject();
        var blobs = new MemoryBlobs();
        var queue = new Queue(checkpoints);
        var service = CreateApi(db, blobs, queue);
        var draft = await SaveStoryboardAsync(db, project);
        var approved = await new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, null), default);
        var approval = approved.Draft!.Approval!;
        Assert.Empty(queue.Messages);
        Assert.Empty(db.Generations.Local);
        Assert.Empty(blobs.Content);

        var request = new CreateGuidedBoardRequest(1, draft.Revision, approval.ApprovalId);
        var response = await service.CreateGuidedBoardAsync(Owner, project, request, default);
        var message = Assert.Single(queue.Messages).Body.ToObjectFromJson<BoardGenerationRequestMessage>()!;
        var retained = checkpoints.Saved.Last();
        var run = response.Run!;
        Assert.Equal(2, run.SnapshotVersion);
        Assert.False(response.RewritePrompt);
        Assert.Equal(approval.ApprovalId, run.StoryboardApproval!.ApprovalId);
        Assert.StartsWith("Blue kite\nWide shot\nRoom overhead\n", response.Panels[0].Prompt);
        Assert.Contains("left 8%, top 12%, width 45%, height 28%", response.Panels[0].Prompt);
        Assert.StartsWith("Red bicycle\n", response.Panels[1].Prompt);
        Assert.DoesNotContain("uncluttered area", response.Panels[1].Prompt);
        Assert.Equal(["hero"], response.Panels[0].CharacterIds);
        Assert.Equal(new[] { 1, 3 }, run.StoryboardApproval.Placements.Select(panel => panel.Slot));
        Assert.Equal(draft.Placements.Select(panel => panel.PanelId), run.StoryboardApproval.Placements.Select(panel => panel.PanelId));
        Assert.Equal(ComicReadingDirection.RightToLeft, run.StoryboardApproval.ReadingDirection);
        Assert.Null(response.Context);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.CreateGuidedBoardAsync(Owner, project, request, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, null), default));
        var reapproved = await new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, approval.ApprovalId), default);
        Assert.NotEqual(approval.ApprovalId, reapproved.Draft!.Approval!.ApprovalId);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.CreateGuidedBoardAsync(Owner, project, request, default));
        Assert.Single(queue.Messages);

        var edited = ProjectService.ReadComicScript(project)!;
        edited.Scenes[0].Panels[0].ImagePrompt = "New script, not accepted";
        await new ProjectService(db, null!).SaveComicScriptAsync(project, edited, default);
        project.ComicStoryboardJson = null;
        retained.Panels[0].Prompt = "Mutable generation projection";
        var frozen = JsonSerializer.Serialize(retained.InputSnapshot, Json);
        await using var workerDb = CreateContext(new Checkpoints());
        workerDb.Generations.Attach(retained);
        var provider = new Provider
        {
            FailuresRemaining = 1,
            ReplyImage = body => Png(body.Contains("Blue kite", StringComparison.Ordinal) ? SKColors.Blue : SKColors.Red)
        };
        var worker = CreateWorker(workerDb, blobs, provider);
        await ProcessAsync(worker, message with { RewritePrompt = true }, retained, project);
        Assert.Equal(GenerationStatus.Completed, retained.Status);
        Assert.Equal(3, provider.Requests.Count);
        var wide = provider.Requests.Where(body => body.Contains("Blue kite", StringComparison.Ordinal));
        Assert.All(wide, body => Assert.Equal(1365, JsonDocument.Parse(body).RootElement.GetProperty("width").GetInt32()));
        Assert.All(provider.Requests.Where(body => body.Contains("Red bicycle", StringComparison.Ordinal)),
            body => Assert.Equal(1024, JsonDocument.Parse(body).RootElement.GetProperty("width").GetInt32()));
        Assert.All(provider.Requests, body =>
        {
            Assert.DoesNotContain("not accepted", body);
            Assert.DoesNotContain("Mutable generation projection", body);
            Assert.DoesNotContain("Dialogue excluded", body);
            Assert.Contains("Do not draw dialogue", body);
            if (body.Contains("Blue kite", StringComparison.Ordinal))
                Assert.Contains("left 8%, top 12%, width 45%, height 28%", body);
        });
        using var bitmap = SKBitmap.Decode(blobs.Content["generations/" + retained.BoardBlobName].ToArray());
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(1700, 200));
        Assert.Equal(SKColors.Red, bitmap.GetPixel(100, 1300));
        Assert.Equal(SKColors.White, bitmap.GetPixel(1700, 1300));

        await ProcessAsync(worker, message, retained, project);
        Assert.Equal(3, provider.Requests.Count);
        Assert.Single(retained.Attempts);
        Assert.Equal(frozen, JsonSerializer.Serialize(retained.InputSnapshot, Json));
    }

    [Fact]
    public async Task GuidedSubmission_RejectsMissingForeignAndMismatchedApprovalsBeforeAnySideEffects()
    {
        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        var project = CreateProject();
        var blobs = new MemoryBlobs();
        var queue = new Queue(checkpoints);
        var service = CreateApi(db, blobs, queue);
        var storyboards = new ComicStoryboardService(db);
        var draft = await SaveStoryboardAsync(db, project);
        var reviewId = Guid.NewGuid();
        var findingId = Guid.NewGuid();
        project.ComicScriptReviewsJson = JsonSerializer.Serialize(new[]
        {
            new ComicScriptReview(1, reviewId, 1, 1, "test-review/1", null,
                [new ComicScriptFinding(findingId, draft.Placements[0].SceneId, draft.Placements[0].PanelId,
                    "missing-action", "low", "Advice", "Show the takeoff.", "high")],
                new AiGenerationTrace())
        }, Json);
        var review = await new ComicScriptReviewService(db).DecideAsync(project, reviewId, findingId, new(1, 1, 1, "accepted"), default);
        Assert.Equal("accepted", Assert.Single(review!.Findings).Decision!.Disposition);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            service.CreateGuidedBoardAsync(Owner, project, new(1, draft.Revision, Guid.NewGuid()), default));

        var approved = await storyboards.ApproveAsync(project, new(1, draft.Revision, null), default);
        var request = new CreateGuidedBoardRequest(1, draft.Revision, approved.Draft!.Approval!.ApprovalId);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.CreateGuidedBoardAsync("other-owner", project, request, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.CreateGuidedBoardAsync(Owner, project, request with { ApprovalId = Guid.NewGuid() }, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.CreateGuidedBoardAsync(Owner, project, request with { StoryboardRevision = request.StoryboardRevision + 1 }, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.CreateGuidedBoardAsync(Owner, project, request with { ScriptRevision = 0 }, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => storyboards.ApproveAsync(project, new(2, draft.Revision, null), default));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CreateGuidedBoardRequest>(
            """{"scriptRevision":1,"storyboardRevision":1,"template":2,"panels":[{"prompt":"Override"}]}""", Json));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ApproveComicStoryboardRequest>(
            """{"scriptRevision":1,"storyboardRevision":1,"ownerId":"another-owner"}""", Json));
        Assert.Empty(queue.Messages);
        Assert.Empty(checkpoints.Saved);
        Assert.Empty(blobs.Content);
        Assert.False(BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData("script")]
    [InlineData("storyboard")]
    [InlineData("bible")]
    [InlineData("continuity")]
    [InlineData("submission")]
    public async Task GuidedSubmission_ProjectWriteThatWinsTheLeaseFencePreventsStaleEnqueue(string winner)
    {
        var committed = new ProjectCheckpoint();
        var writerChecks = new Checkpoints { ProjectStore = committed };
        await using var writer = CreateContext(writerChecks);
        var project = CreateProject();
        var draft = await SaveStoryboardAsync(writer, project);
        var approved = await new ComicStoryboardService(writer).ApproveAsync(project, new(1, draft.Revision, null), default);
        var request = new CreateGuidedBoardRequest(1, draft.Revision, approved.Draft!.Approval!.ApprovalId);
        var bibleService = new VisualBibleService(writer, new ReferenceLookup(), new MemoryBlobs());
        var guide = new VisualBibleEntryEdit(null, VisualBibleKind.Style, null, "Paper", "Ink on cotton paper", null, null, []);
        if (winner == "bible")
        {
            var bible = await bibleService.SaveAsync(Owner, project, new(1, 0, [guide]), default);
            request = request with { VisualBible = new(bible.Revision, [new(draft.Placements[0].PanelId, [bible.Entries[0].Id])]) };
        }
        var first = draft.Placements[0];
        var continuity = new ComicContinuityService(writer);
        var facts = new PanelContinuity(first.SceneId, first.PanelId, new(null, "Dawn", null), null);
        if (winner == "continuity")
            await continuity.SaveAsync(project, new(ComicContinuityService.Read(project)!.Version, [facts]), default);
        var staleProject = Clone(committed.Saved!);
        var acquireReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readerChecks = new Checkpoints
        {
            ProjectStore = committed,
            BeforeSave = async context =>
            {
                var pending = Assert.Single(context.Projects.Local);
                Assert.True(BoardSubmissionLease.IsActive(pending, DateTimeOffset.UtcNow));
                Assert.Equal(request.ApprovalId, ComicStoryboardService.Read(pending)!.Draft!.SubmittedApprovalId);
                acquireReached.SetResult();
                await resume.Task;
            }
        };
        await using var reader = CreateContext(readerChecks);
        reader.Projects.Attach(staleProject);
        var blobs = new MemoryBlobs();
        var queue = new Queue(writerChecks);
        var contender = CreateApi(reader, blobs, queue).CreateGuidedBoardAsync(Owner, staleProject, request, default);
        try
        {
            await acquireReached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (winner == "script")
            {
                var script = ProjectService.ReadComicScript(project)!;
                script.Scenes[0].Panels[0].Dialogue![0].Text = "Edited dialogue";
                await new ProjectService(writer, null!).SaveComicScriptAsync(project, script, default);
            }
            else if (winner == "storyboard")
            {
                await new ComicStoryboardService(writer).SaveAsync(project, new(1, draft.Revision, 1, BoardTemplate.Dynamic1,
                    [draft.Placements[0] with { Slot = 2, FramingNotes = "New framing" }, draft.Placements[1]], []), default);
            }
            else if (winner == "bible")
            {
                var previous = VisualBibleStorage.Read(project);
                await bibleService.SaveAsync(Owner, project, new(1, previous.Revision,
                    [guide with { Id = previous.Entries[0].Id, Guidance = "New inking style" }]), default);
            }
            else if (winner == "continuity")
            {
                var latest = ComicContinuityService.Read(project)!;
                await continuity.SaveAsync(project, new(latest.Version, [facts with { Before = new(null, "Midnight", null) }]), default);
            }
            else
            {
                await CreateApi(writer, blobs, queue).CreateGuidedBoardAsync(Owner, project, request, default);
            }
        }
        finally { resume.TrySetResult(); }

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => contender);
        Assert.Empty(readerChecks.Saved);
        Assert.Empty(blobs.Content);
        Assert.Equal(winner == "submission" ? 1 : 0, queue.Messages.Count);
        if (winner == "continuity")
        {
            Assert.Null(ComicStoryboardService.Read(project)!.Draft!.SubmittedApprovalId);
            await CreateApi(writer, blobs, queue).CreateGuidedBoardAsync(Owner, project, request, default);
            var accepted = writerChecks.Saved.Last().InputSnapshot!.Continuity!;
            Assert.Equal(2, accepted.Revision);
            Assert.Equal("Midnight", Assert.Single(accepted.Panels).Before!.Time);
            Assert.Single(queue.Messages);
            return;
        }
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            CreateApi(writer, blobs, queue).CreateGuidedBoardAsync(Owner, project, request, default));
        Assert.Equal(winner == "submission" ? 1 : 0, queue.Messages.Count);
    }

    [Fact]
    public async Task VisualBible_SaveReopenAndEdit_PreservesIdentityAndRejectsStaleOrForeignInputs()
    {
        var store = new ProjectCheckpoint();
        await using var db = CreateContext(new Checkpoints { ProjectStore = store });
        var project = CreateProject();
        var blobs = new MemoryBlobs();
        var reference = AddReference(blobs, project);
        db.Attach(project);
        var lookup = new ReferenceLookup(reference);
        var service = new VisualBibleService(db, lookup, blobs);
        var character = new VisualBibleEntryEdit(null, VisualBibleKind.Character, "hero", null,
            "  Silver hair and a small scar  ", "Blue cloak", "Quiet smile", [reference.Id]);
        var palette = new VisualBibleEntryEdit(null, VisualBibleKind.Palette, null, "Evening", "Ochre and indigo", null, null, []);

        var saved = await service.SaveAsync(Owner, project, new(1, 0, [character, palette]), default);
        var reopened = VisualBibleStorage.Read(Clone(store.Saved!));
        Assert.Equal(saved.Revision, reopened.Revision);
        Assert.Equal(saved.Entries.Select(item => item.Id), reopened.Entries.Select(item => item.Id));
        Assert.Equal("Silver hair and a small scar", reopened.Entries[0].Guidance);
        Assert.Equal("Blue cloak", reopened.Entries[0].Outfit);
        Assert.Equal("Quiet smile", reopened.Entries[0].Expression);
        Assert.Equal(reference.Id, Assert.Single(reopened.Entries[0].References).Id);

        var edit = new SaveVisualBibleRequest(1, 1, [character with { Id = saved.Entries[0].Id, Outfit = "Raincoat" },
            palette with { Id = saved.Entries[1].Id }]);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.SaveAsync("other-owner", project, edit, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.SaveAsync(Owner, project, edit with { Revision = 0 }, default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(Owner, project, edit with
        {
            Entries = [edit.Entries[0] with { ReferenceIds = [Guid.NewGuid().ToString("N")] }]
        }, default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(Owner, CreateProject(),
            new(1, 0, edit.Entries), default));
        Assert.Equal(saved.Revision, VisualBibleStorage.Read(store.Saved!).Revision);

        var changed = await service.SaveAsync(Owner, project, edit, default);
        Assert.Equal(2, changed.Revision);
        Assert.Equal(saved.Entries.Select(item => item.Id), changed.Entries.Select(item => item.Id));
        Assert.Equal(new[] { 2, 1 }, changed.Entries.Select(item => item.Version));
        Assert.Equal("Raincoat", changed.Entries[0].Outfit);
        Assert.Empty(db.Generations.Local);
    }

    [Fact]
    public async Task GuidedVisualBible_FreezesOnlySelectedPanelGuidanceAndAssetsAcrossRetryAndCleanup()
    {
        var checks = new Checkpoints();
        await using var db = CreateContext(checks);
        var project = CreateProject();
        var blobs = new MemoryBlobs();
        var reference = AddReference(blobs, project);
        project.Characters.Add(new() { Id = "holding-uploads", Name = "Reference uploader", References = [project.Characters[0].References[0]] });
        project.Characters[0].References.Clear();
        var referenceSource = "references/" + reference.BlobName;
        var bytes = blobs.Content[referenceSource].ToArray();
        var lookup = new ReferenceLookup(reference);
        var queue = new Queue(checks);
        var draft = await SaveStoryboardAsync(db, project);
        var bibleService = new VisualBibleService(db, lookup, blobs);
        VisualBibleEntryEdit[] edits =
        [
            new(null, VisualBibleKind.Character, "hero", null, "Silver braid", "Blue cloak", "Wry smile", []),
            new(null, VisualBibleKind.Location, null, "Depot", "Frozen copper station", null, null, [reference.Id]),
            new(null, VisualBibleKind.Prop, null, "Prop", "Unused guidance", null, null, [])
        ];
        var bible = await bibleService.SaveAsync(Owner, project, new(1, 0, edits), default);
        var approval = (await new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, null), default)).Draft!.Approval!;
        var request = new CreateGuidedBoardRequest(1, draft.Revision, approval.ApprovalId,
            new(bible.Revision, [
                new(draft.Placements[0].PanelId, [bible.Entries[0].Id]),
                new(draft.Placements[1].PanelId, [bible.Entries[1].Id])
            ]));
        var response = await CreateApi(db, blobs, queue, lookup).CreateGuidedBoardAsync(Owner, project, request, default);
        var run = response.Run!;
        Assert.Equal(3, run.SnapshotVersion);
        Assert.Equal(approval.ApprovalId, run.StoryboardApproval!.ApprovalId);
        Assert.Equal(1, run.VisualBible!.Revision);
        Assert.Equal(bible.Entries.Take(2).Select(item => item.Id).Order(), run.VisualBible.Entries.Select(entry => entry.Id));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), Assert.Single(run.References).ContentSha256);
        var message = Assert.Single(queue.Messages).Body.ToObjectFromJson<BoardGenerationRequestMessage>()!;
        var document = checks.Saved.Last();
        Assert.Equal(BoardContextBuilder.VisualBibleVersion, Assert.Single(document.Executions).ContextVersion);
        var retained = Assert.Single(document.InputSnapshot!.GetReferences());
        Assert.Equal(bytes, blobs.Content["generations/" + retained.BlobName].ToArray());
        Assert.Empty(BoardContextBuilder.Build(document.InputSnapshot, 1).GetReferences());
        Assert.Equal(reference.Id, Assert.Single(BoardContextBuilder.Build(document.InputSnapshot, 2).GetReferences()).Id);

        await bibleService.SaveAsync(Owner, project, new(1, bible.Revision,
            [edits[1] with { Id = bible.Entries[1].Id, Guidance = "Mutable new text", ReferenceIds = [] }]), default);
        project.Characters.Clear();
        blobs.Content.Remove(referenceSource);
        await using var workerDb = CreateContext(new Checkpoints());
        workerDb.Generations.Attach(document);
        var failLocation = true;
        var provider = new Provider { Reject = body => failLocation && body.Contains("Red bicycle", StringComparison.Ordinal) };
        var worker = CreateWorker(workerDb, blobs, provider);
        await ProcessAsync(worker, message, document, project);
        Assert.Equal(GenerationStatus.Completed, document.Status);
        var firstImage = document.Panels[0].ImageBlobName;
        Assert.NotNull(firstImage);
        var board = document.BoardBlobName;
        Assert.NotNull(board);
        Assert.Equal(PanelGenerationStatus.Failed, document.Panels[1].Status);
        var first = Assert.Single(provider.Requests, body => body.Contains("Blue kite", StringComparison.Ordinal));
        Assert.Contains("Silver braid", first);
        Assert.Contains("Blue cloak", first);
        Assert.Contains("Wry smile", first);
        Assert.DoesNotContain("Frozen copper station", first);

        var retry = Guid.NewGuid();
        Assert.True(PanelVersionCommands.CreateAttempt(document, 2, retry, document.Revision, true, null, null, DateTimeOffset.UtcNow));
        failLocation = false;
        await ProcessAsync(worker, message with
        {
            SchemaVersion = 4, CommandId = retry.ToString("D"), PanelNumber = 2,
            Operation = "panel", Revision = document.Revision
        }, document, project);
        Assert.Equal(PanelGenerationStatus.Completed, document.Panels[1].Versions.Single(version => version.Id == retry.ToString("D")).Status);
        var locationCalls = provider.Requests.Where(body => body.Contains("Red bicycle", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, locationCalls.Length);
        Assert.All(locationCalls, body =>
        {
            Assert.Contains("Frozen copper station", body);
            Assert.Contains("Reference tile(s): 1", body);
            Assert.DoesNotContain("Silver braid", body);
            Assert.DoesNotContain("Unused guidance", body);
            Assert.DoesNotContain("Mutable new text", body);
        });
        Assert.Equal(firstImage, document.Panels[0].ImageBlobName);
        Assert.Equal(board, document.BoardBlobName);
        Assert.Equal(PanelGenerationStatus.Failed, document.Panels[1].Status);

        var foreignPath = "generations/" + ArtifactPathBuilder.GetGenerationBlobName("other-owner", Guid.Parse(document.Id), "input-foreign");
        blobs.Content[foreignPath] = BinaryData.FromBytes([7]);
        await new BlobProjectArtifactStore(blobs).DeleteAsync(Owner, Guid.Parse(project.Id), [Guid.Parse(document.Id)],
            document.InputSnapshot.GetReferences().Select(item => item.Id).ToArray(), default);
        Assert.Equal(foreignPath, Assert.Single(blobs.Content).Key);
    }

    [Theory]
    [InlineData("unlinked")]
    [InlineData("missing-row")]
    [InlineData("missing-blob")]
    [InlineData("foreign")]
    [InlineData("stale-version")]
    public async Task GuidedVisualBible_RejectsInvalidSelectedReferenceWithoutQueueOrAcceptedSnapshot(string failure)
    {
        var checks = new Checkpoints();
        await using var db = CreateContext(checks);
        var project = CreateProject();
        var blobs = new MemoryBlobs();
        var reference = AddReference(blobs, project);
        var lookup = new ReferenceLookup(reference);
        var draft = await SaveStoryboardAsync(db, project);
        var bible = await new VisualBibleService(db, lookup, blobs).SaveAsync(Owner, project, new(1, 0, [
            new(null, VisualBibleKind.Location, null, "Location", "Stone pillars", null, null, [reference.Id])
        ]), default);
        var approval = (await new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, null), default)).Draft!.Approval!;
        switch (failure)
        {
            case "unlinked": project.Characters[0].References.Clear(); break;
            case "missing-row": lookup.Items.Clear(); break;
            case "missing-blob": blobs.Content.Remove("references/" + reference.BlobName); break;
            case "foreign": reference.OwnerId = "other-owner"; break;
            case "stale-version": blobs.Versions["references/" + reference.BlobName] = new ETag("\"changed\""); break;
        }
        var request = new CreateGuidedBoardRequest(1, draft.Revision, approval.ApprovalId,
            new(bible.Revision, [new(draft.Placements[1].PanelId, [bible.Entries[0].Id])]));
        var queue = new Queue(checks);
        var service = CreateApi(db, blobs, queue, lookup);
        var error = await Assert.ThrowsAsync<ArgumentException>(() => service.CreateGuidedBoardAsync(Owner, project, request, default));
        Assert.Contains("reference", error.Message);
        Assert.Empty(queue.Messages);
        Assert.All(db.Generations.Local, item => Assert.Null(item.InputSnapshot));
        Assert.DoesNotContain(blobs.Content.Keys, key => key.StartsWith("generations/", StringComparison.Ordinal));
        Assert.False(BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task GuidedVisualBible_RejectsOversizedUnmappedAndStaleSelections_AndRemainsOptIn()
    {
        var checks = new Checkpoints();
        await using var db = CreateContext(checks);
        var project = CreateProject();
        var blobs = new MemoryBlobs();
        var queue = new Queue(checks);
        var draft = await SaveStoryboardAsync(db, project);
        var bible = await new VisualBibleService(db, new ReferenceLookup(), blobs).SaveAsync(Owner, project, new(1, 0,
            Enumerable.Range(1, 5).Select(index => new VisualBibleEntryEdit(null, VisualBibleKind.Style, null,
                $"Style {index}", "A distinct pencil texture", null, null, [])).ToArray()), default);
        var approval = (await new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, null), default)).Draft!.Approval!;
        var request = new CreateGuidedBoardRequest(1, draft.Revision, approval.ApprovalId);
        var id = draft.Placements[0].PanelId;
        var service = CreateApi(db, blobs, queue);

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateGuidedBoardAsync(Owner, project, request with
        {
            VisualBible = new(bible.Revision, [new(id, bible.Entries.Select(item => item.Id).ToArray())])
        }, default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateGuidedBoardAsync(Owner, project, request with
        {
            VisualBible = new(bible.Revision, [new(Guid.NewGuid(), [bible.Entries[0].Id])])
        }, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.CreateGuidedBoardAsync(Owner, project, request with
        {
            VisualBible = new(0, [new(id, [bible.Entries[0].Id])])
        }, default));
        Assert.Empty(queue.Messages);
        Assert.Empty(db.Generations.Local);

        var legacy = await service.CreateGuidedBoardAsync(Owner, project, request, default);
        Assert.Equal(2, legacy.Run!.SnapshotVersion);
        Assert.Null(legacy.Run.VisualBible);
        Assert.Single(queue.Messages);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Submission_QueueFailureNeverReportsSuccess_AndKeepsCleanupAnchor(bool freeForm)
    {
        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        var service = CreateApi(db, new MemoryBlobs(), new Queue(checkpoints) { Fail = true });
        if (freeForm)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.GenerateAsync(Owner,
                new CreateGenerationRequest("Title", null, "Context", false, null,
                    [new PanelRequest("Scene", [])], []), CancellationToken.None));
            Assert.Single(db.Projects.Local);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateBoardAsync(Owner, CreateProject(),
                new CreateBoardRequest("Title", null, false, null,
                    [new PanelRequest("Scene", [])]), CancellationToken.None));
        }
        var document = checkpoints.Saved.Last();
        Assert.Equal(GenerationStatus.Failed, document.Status);
        Assert.NotNull(document.InputSnapshot);
        Assert.Equal("The generation could not be queued.", document.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Worker_UsesRetainedBytesAndFrozenMetadata_AfterReplacementOrDeletion(bool delete)
    {
        var blobs = new MemoryBlobs();
        var project = CreateProject();
        var document = CreateDocument(project);
        var reference = AddReference(blobs, project);
        document.InputSnapshot = await new GenerationSnapshotStore(blobs, Options.Create(Settings))
            .CaptureAsync(document, project, new Dictionary<string, ReferenceDocument> { [reference.Id] = reference },
                CancellationToken.None);
        var snapshot = document.InputSnapshot;
        var retained = Assert.Single(Assert.Single(snapshot.Characters).References);
        var acceptedBytes = blobs.Content["generations/" + retained.BlobName].ToArray();
        Assert.Equal(blobs.Content["references/" + reference.BlobName].ToArray(), acceptedBytes);
        project.Context = "Changed context";
        project.Characters[0].Name = "Changed identity";
        project.Characters[0].References.Clear();
        if (delete)
        {
            project.Characters.Clear();
            blobs.Content.Remove("references/" + reference.BlobName);
        }
        else
        {
            blobs.Content["references/" + reference.BlobName] = BinaryData.FromBytes([4, 5, 6]);
        }
        reference.BlobName = "changed-metadata";
        document.Panels[0].Prompt = "Changed scene";
        document.Panels[0].CharacterIds.Clear();
        document.Context = "Changed context";
        document.RewritePrompt = true;
        document.InputSnapshot = JsonSerializer.Deserialize<GenerationInputSnapshot>(
            JsonSerializer.Serialize(snapshot, Json), Json);

        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        db.Generations.Add(document);
        var provider = new Provider();
        var worker = CreateWorker(db, blobs, provider);
        var message = Message(document);
        // A queue field cannot override the accepted rewrite decision.
        await ProcessAsync(worker, message with { RewritePrompt = true }, document, project);

        Assert.Equal(GenerationStatus.Completed, document.Status);
        var request = Assert.Single(provider.Requests);
        Assert.Contains("accepted-image", request);
        Assert.Contains("Accepted identity", request);
        Assert.Contains("Accepted scene", request);
        Assert.DoesNotContain("Changed", request);
        Assert.Equal(acceptedBytes, blobs.Content["generations/" + retained.BlobName].ToArray());
        var response = GenerationService.ToResponse(document, project);
        Assert.Equal($"api/generations/{document.Id}/references/{reference.Id}/content",
            Assert.Single(Assert.Single(response.Characters).References).ContentUri!.OriginalString);
        Assert.DoesNotContain(retained.BlobName, JsonSerializer.Serialize(response, Json));
        var attempt = Assert.Single(document.Attempts);
        Assert.True(Guid.TryParse(attempt.Id, out _));
        Assert.Equal("completed", attempt.Status);
        Assert.NotNull(attempt.CompletedAt);
        Assert.Equal(attempt.Id, Assert.Single(document.Panels[0].Traces).AttemptId);
        Assert.Contains(checkpoints.Saved, item => item.Attempts.Any(saved => saved.Id == attempt.Id));

        await ProcessAsync(worker, message, document, project);
        Assert.Single(document.Attempts);
        Assert.Single(provider.Requests);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("version")]
    [InlineData("foreign-path")]
    [InlineData("corrupt")]
    public async Task Worker_InvalidSnapshotFailsClosed_WithoutLiveReferenceFallback(string failure)
    {
        var blobs = new MemoryBlobs();
        var project = CreateProject();
        var document = CreateDocument(project);
        var reference = AddReference(blobs, project);
        var snapshot = await new GenerationSnapshotStore(blobs, Options.Create(Settings))
            .CaptureAsync(document, project, new Dictionary<string, ReferenceDocument> { [reference.Id] = reference },
                CancellationToken.None);
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(snapshot, Json))!;
        var retained = snapshot.Characters[0].References[0];
        if (failure == "version") node["version"] = 99;
        if (failure == "foreign-path")
            node["characters"]![0]!["references"]![0]!["blobName"] =
                ArtifactPathBuilder.GetGenerationBlobName("owner-b", Guid.Parse(document.Id), "input");
        if (failure == "corrupt")
            blobs.Content["generations/" + retained.BlobName] = BinaryData.FromBytes([7]);
        document.InputSnapshot = failure == "missing" ? null :
            JsonSerializer.Deserialize<GenerationInputSnapshot>(node.ToJsonString(), Json);
        await using var db = CreateContext(new Checkpoints());
        var provider = new Provider();

        await Assert.ThrowsAnyAsync<Exception>(() =>
            ProcessAsync(CreateWorker(db, blobs, provider), Message(document), document, project));

        Assert.Equal(GenerationStatus.Failed, document.Status);
        Assert.Equal("failed", Assert.Single(document.Attempts).Status);
        Assert.Empty(provider.Requests);
        Assert.Null(document.BoardBlobName);
    }

    [Fact]
    public async Task Worker_RedeliveryRetainsRunAndPreparedPrompt_WithoutResettingRetryBudget()
    {
        var project = CreateProject();
        var document = CreateDocument(project);
        var blobs = new MemoryBlobs();
        document.InputSnapshot = await new GenerationSnapshotStore(blobs, Options.Create(Settings))
            .CaptureAsync(document, project, new Dictionary<string, ReferenceDocument>(), CancellationToken.None);
        document.Panels[0].EffectivePrompt = "Previously prepared approved prompt";
        await using var db = CreateContext(new Checkpoints());
        var provider = new Provider { FailuresRemaining = 1 };
        var worker = CreateWorker(db, blobs, provider);
        await ProcessAsync(worker, Message(document), document, project);
        Assert.Equal(2, document.Panels[0].Traces.Count);
        Assert.All(document.Panels[0].Traces, trace => Assert.Equal(document.Attempts[0].Id, trace.AttemptId));
        Assert.All(provider.Requests, request => Assert.Contains("Previously prepared approved prompt", request));
        document.Status = GenerationStatus.Pending;
        // Simulate recovery of an unfinished execution, not reopening a terminal run.
        Assert.Single(document.Executions).State = CreativeExecutionState.Suspended;
        blobs.Content.Remove("generations/" + document.Panels[0].ImageBlobName);
        await ProcessAsync(worker, Message(document), document, project);
        Assert.Equal(2, document.Attempts.Count);
        Assert.NotEqual(document.Attempts[0].Id, document.Attempts[1].Id);
        Assert.Equal(document.Id, document.InputSnapshot.RunId);
        Assert.All(document.Panels[0].Traces, trace => Assert.Equal(document.Attempts[0].Id, trace.AttemptId));
        Assert.Equal(2, document.Panels[0].Traces.Count);
        Assert.Equal(2, document.Budget!.ReservedModelCalls);
        Assert.Equal("retry-limit", document.Budget.StopReason);
        Assert.Equal(GenerationStatus.Failed, document.Status);
        Assert.Contains("retry limit", document.Error);
    }

    [Fact]
    public async Task LegacyRecords_HaveNoInventedSnapshotFacts_AndSchemaTwoStillExecutes()
    {
        var project = CreateProject();
        var document = JsonSerializer.Deserialize<GenerationDocument>(
            $$"""{"id":"{{Guid.NewGuid():D}}","ownerId":"{{Owner}}","projectId":"{{project.Id}}","schemaVersion":3,"panels":[{"number":1,"prompt":"Legacy scene"}]}""",
            Json)!;
        Assert.Null(document.InputSnapshot);
        Assert.Empty(document.Attempts);
        Assert.Null(GenerationService.ToResponse(document, project).Run);
        await using var db = CreateContext(new Checkpoints());
        var provider = new Provider();
        await ProcessAsync(CreateWorker(db, new MemoryBlobs(), provider), Message(document) with
        {
            SchemaVersion = 2,
            RunId = null,
            RewritePrompt = false
        }, document, project);
        Assert.Equal(GenerationStatus.Completed, document.Status);
        Assert.Null(document.InputSnapshot);
        Assert.Null(GenerationService.ToResponse(document, project).Run);
    }

    [Fact]
    public async Task RetentionAndDeletion_AreOwnerScoped_AndIncludeDetachedSnapshotArtifacts()
    {
        var blobs = new MemoryBlobs();
        var project = CreateProject();
        var document = CreateDocument(project);
        var reference = AddReference(blobs, project);
        var store = new GenerationSnapshotStore(blobs, Options.Create(Settings));
        reference.OwnerId = "owner-b";
        await Assert.ThrowsAsync<ArgumentException>(() => store.CaptureAsync(document, project,
            new Dictionary<string, ReferenceDocument> { [reference.Id] = reference }, CancellationToken.None));
        Assert.DoesNotContain(blobs.Content.Keys, key => key.StartsWith("generations/", StringComparison.Ordinal));
        reference.OwnerId = Owner;
        document.InputSnapshot = await store.CaptureAsync(document, project,
            new Dictionary<string, ReferenceDocument> { [reference.Id] = reference }, CancellationToken.None);
        var retained = document.InputSnapshot.Characters[0].References[0];
        await using var content = await store.OpenReferenceAsync(Owner, Guid.Parse(document.Id), retained, CancellationToken.None);
        Assert.Equal(Png(), BinaryData.FromStream(content).ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            store.OpenReferenceAsync("owner-b", Guid.Parse(document.Id), retained, CancellationToken.None));
        var otherPath = ArtifactPathBuilder.GetGenerationBlobName("owner-b", Guid.Parse(document.Id), "input-retained");
        blobs.Content["generations/" + otherPath] = BinaryData.FromBytes([9]);
        project.Characters.Clear();
        await new BlobProjectArtifactStore(blobs).DeleteAsync(Owner, Guid.Parse(project.Id),
            [Guid.Parse(document.Id)], [reference.Id], CancellationToken.None);
        Assert.Equal("generations/" + otherPath, Assert.Single(blobs.Content).Key);
    }

    [Fact]
    public async Task SnapshotStorageFailure_DoesNotProduceAnAcceptedSnapshot()
    {
        var blobs = new MemoryBlobs { FailInputs = true };
        var project = CreateProject();
        var reference = AddReference(blobs, project);
        var document = CreateDocument(project);
        await Assert.ThrowsAsync<RequestFailedException>(() =>
            new GenerationSnapshotStore(blobs, Options.Create(Settings)).CaptureAsync(document, project,
                new Dictionary<string, ReferenceDocument> { [reference.Id] = reference }, CancellationToken.None));
        Assert.Null(document.InputSnapshot);
    }

    [Fact]
    public async Task Capture_IsProtectedFromDeletionThroughoutRetainedReferenceUpload()
    {
        var blobs = new MemoryBlobs();
        var project = CreateProject();
        var document = CreateDocument(project);
        var reference = AddReference(blobs, project);
        var lease = BoardSubmissionLease.Acquire(project, DateTimeOffset.UtcNow);
        blobs.BeforeInputUpload = () =>
        {
            Assert.True(BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow));
            Assert.Throws<ArgumentException>(() => BoardSubmissionLease.Acquire(project, DateTimeOffset.UtcNow));
        };
        document.InputSnapshot = await new GenerationSnapshotStore(blobs, Options.Create(Settings))
            .CaptureAsync(document, project, new Dictionary<string, ReferenceDocument> { [reference.Id] = reference },
                CancellationToken.None);
        BoardSubmissionLease.Release(project, lease);
        Assert.NotNull(document.InputSnapshot);
        Assert.False(BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow));
    }

    private static ProjectDocument CreateProject() => new()
    {
        Id = Guid.NewGuid().ToString("D"), OwnerId = Owner, Title = "Accepted title", Context = "Accepted context",
        Characters = [new ProjectCharacter { Id = "hero", Name = "Accepted identity" }]
    };

    private static async Task<ComicStoryboardDraft> SaveStoryboardAsync(MaiImageGeneratorDbContext db, ProjectDocument project,
        bool includeOmitted = false)
    {
        var script = new ComicScriptDraft
        {
            Revision = 1,
            Brief = new() { Format = ComicScriptFormat.Custom, TargetPanelCount = includeOmitted ? 3 : 2, ReadingDirection = ComicReadingDirection.RightToLeft },
            Scenes = [new()
            {
                Id = Guid.NewGuid(), Order = 1,
                Panels =
                [
                    new() { Id = Guid.NewGuid(), Order = 1, ImagePrompt = "Blue kite", Framing = "Wide shot",
                        Characters = [new() { CharacterId = "hero" }],
                        Dialogue = [new() { Order = 1, SpeakerId = "hero", Text = "Dialogue excluded" }] },
                    new() { Id = Guid.NewGuid(), Order = 2, VisibleAction = "Red bicycle" }
                ]
            }]
        };
        var scene = script.Scenes[0];
        if (includeOmitted)
            scene.Panels.Add(new() { Id = Guid.NewGuid(), Order = 3, ImagePrompt = "An omitted panel" });
        project.ComicScriptJson = JsonSerializer.Serialize(script, Json);
        db.Attach(project);
        var saved = await new ComicStoryboardService(db).SaveAsync(project, new(1, 0, 1, BoardTemplate.Dynamic2,
            [new(scene.Id, scene.Panels[0].Id, 1, "Room overhead", new(8, 12, 45, 28)),
                new(scene.Id, scene.Panels[1].Id, 3, null, null)], includeOmitted ? [scene.Panels[2].Id] : []), default);
        return saved.Draft!;
    }

    private static ProjectDocument Clone(ProjectDocument project) =>
        JsonSerializer.Deserialize<ProjectDocument>(JsonSerializer.Serialize(project, Json), Json)!;

    private static GenerationDocument CreateDocument(ProjectDocument project) => new()
    {
        Id = Guid.NewGuid().ToString("D"), OwnerId = Owner, ProjectId = project.Id, SchemaVersion = 4,
        Title = "Accepted title", Context = project.Context, RewritePrompt = false,
        CreatedAt = DateTimeOffset.UtcNow,
        Panels = [new GenerationPanel { Number = 1, Prompt = "Accepted scene", CharacterIds = ["hero"] }]
    };

    private static ReferenceDocument AddReference(MemoryBlobs blobs, ProjectDocument project)
    {
        var id = Guid.NewGuid().ToString("N");
        var data = Png();
        var reference = new ReferenceDocument
        {
            Id = id, OwnerId = Owner, FileName = "identity.png", ContentType = "image/png", Length = data.Length,
            BlobName = ArtifactPathBuilder.GetReferenceBlobName(Owner, id, ".png")
        };
        project.Characters[0].References.Add(new ProjectCharacterReference { Id = id, FileName = reference.FileName });
        blobs.Content["references/" + reference.BlobName] = BinaryData.FromBytes(data);
        return reference;
    }

    private static MaiImageGeneratorDbContext CreateContext(Checkpoints checkpoints) => new(
        new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "snapshot-tests")
            .AddInterceptors(checkpoints).Options);

    private static GenerationService CreateApi(MaiImageGeneratorDbContext db, MemoryBlobs blobs, Queue queue,
        IReferenceLookup? lookup = null, FoundryOptions? settings = null) =>
        new(db, lookup ?? new ReferenceService(db, blobs), blobs, queue,
            new ScaffoldTraceStore(blobs, NullLogger<ScaffoldTraceStore>.Instance),
            new GenerationSnapshotStore(blobs, Options.Create(settings ?? Settings)), NullLogger<GenerationService>.Instance);

    private static Worker.GenerationService CreateWorker(MaiImageGeneratorDbContext db, MemoryBlobs blobs, Provider provider)
    {
        var http = new HttpClient(provider);
        var openAI = new OpenAIClient(new ApiKeyCredential("unused-test-value"), new OpenAIClientOptions
        {
            Endpoint = new Uri("https://example.test/openai/v1/"),
            Transport = new HttpClientPipelineTransport(http), RetryPolicy = new ClientRetryPolicy(0)
        });
        var changed = new FoundryOptions { Endpoint = "https://example.test", ImageModel = "changed-image" };
        var client = new Worker.FoundryImageClient(openAI, openAI.GetImageClient("changed-image"),
            http, new Credential(), Options.Create(changed));
        return new(db, new Worker.ReferenceService(db, blobs), blobs, client,
            new Worker.ImageComposer(Options.Create(changed)), new Worker.PanelGenerationNotifier(new Queue(), new Queue()),
            new ImageGenerationCoordinator(changed), NullLogger<Worker.GenerationService>.Instance);
    }

    private static BoardGenerationRequestMessage Message(GenerationDocument document) => new()
    {
        SchemaVersion = 3, OwnerId = document.OwnerId, ProjectId = document.ProjectId,
        BoardId = document.Id, RunId = document.Id
    };

    private static Task ProcessAsync(Worker.GenerationService worker, BoardGenerationRequestMessage message,
        GenerationDocument document, ProjectDocument project) =>
        (Task)typeof(Worker.GenerationService).GetMethod("ProcessAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(worker, [message, document, project, CancellationToken.None])!;

    private static byte[] Png(SKColor? color = null)
    {
        using var image = new SKBitmap(2, 2);
        image.Erase(color ?? SKColors.Transparent);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class Checkpoints : SaveChangesInterceptor
    {
        public List<GenerationDocument> Saved { get; } = [];
        public ProjectCheckpoint? ProjectStore { get; init; }
        public Func<MaiImageGeneratorDbContext, Task>? BeforeSave { get; init; }
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var db = (MaiImageGeneratorDbContext)eventData.Context!;
            if (BeforeSave is not null)
                await BeforeSave(db);
            db.ChangeTracker.DetectChanges();
            ProjectStore?.Commit(db);
            Saved.AddRange(db.Generations.Local.Select(document =>
                JsonSerializer.Deserialize<GenerationDocument>(JsonSerializer.Serialize(document, Json), Json)!));
            return InterceptionResult<int>.SuppressWithResult(1);
        }
    }

    private sealed class ProjectCheckpoint
    {
        public ProjectDocument? Saved { get; private set; }

        public void Commit(MaiImageGeneratorDbContext db)
        {
            foreach (var entry in db.ChangeTracker.Entries<ProjectDocument>().Where(entry => entry.State == EntityState.Modified))
            {
                var etag = entry.Property(project => project.ETag);
                Assert.True(etag.Metadata.IsConcurrencyToken);
                if (etag.OriginalValue != Saved?.ETag)
                    throw new DbUpdateConcurrencyException("A newer project ETag committed the write.");
                etag.CurrentValue = Guid.NewGuid().ToString("N");
                Saved = Clone(entry.Entity);
                entry.OriginalValues.SetValues(entry.CurrentValues);
                entry.State = EntityState.Unchanged;
            }
        }
    }

    private sealed class Queue(Checkpoints? checkpoints = null) : ServiceBusSender
    {
        public bool Fail { get; init; }
        public Action<ServiceBusMessage>? BeforeSend { get; set; }
        public List<ServiceBusMessage> Messages { get; } = [];
        public override Task SendMessageAsync(ServiceBusMessage message, CancellationToken cancellationToken = default)
        {
            BeforeSend?.Invoke(message);
            if (checkpoints is not null)
            {
                var accepted = checkpoints.Saved.Last();
                Assert.NotNull(accepted.InputSnapshot);
                Assert.NotNull(accepted.Budget);
                Assert.Equal(0, accepted.Budget.ReservedModelCalls);
                var execution = Assert.Single(accepted.Executions);
                Assert.Equal(CreativeExecutionState.Ready, execution.State);
                Assert.Equal(0, execution.ReservedInvocations);
            }
            if (Fail) throw new InvalidOperationException("Queue unavailable");
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class ReferenceLookup(params ReferenceDocument[] documents) : IReferenceLookup
    {
        public Dictionary<string, ReferenceDocument> Items { get; } = documents.ToDictionary(document => document.Id);
        public Task<ReferenceDocument?> GetAsync(string ownerId, string referenceId, CancellationToken cancellationToken)
        {
            Assert.Equal(Owner, ownerId);
            return Task.FromResult(Items.GetValueOrDefault(referenceId));
        }
    }

    private sealed class Provider : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public int FailuresRemaining { get; set; }
        public Func<string, byte[]>? ReplyImage { get; init; }
        public Func<string, bool>? Reject { get; init; }
        public Func<string, CancellationToken, Task>? BeforeReply { get; init; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = await request.Content!.ReadAsStringAsync(token);
            bool fail;
            lock (Requests)
            {
                Requests.Add(body);
                fail = FailuresRemaining-- > 0;
            }
            if (BeforeReply is not null)
                await BeforeReply(body, token);
            var rejected = Reject?.Invoke(body) == true;
            return new HttpResponseMessage(fail ? HttpStatusCode.ServiceUnavailable : rejected ? HttpStatusCode.BadRequest : HttpStatusCode.OK)
            {
                Content = new StringContent(fail || rejected ? """{"error":{"code":"unavailable"}}""" :
                    $$"""{"data":[{"b64_json":"{{Convert.ToBase64String(ReplyImage?.Invoke(body) ?? Png())}}"}]}""", Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class Credential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext context, CancellationToken token) =>
            new("unused-test-value", DateTimeOffset.UtcNow.AddMinutes(5));
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken token) =>
            ValueTask.FromResult(GetToken(context, token));
    }

    private sealed class MemoryBlobs : BlobServiceClient
    {
        public Dictionary<string, BinaryData> Content { get; } = [];
        public Dictionary<string, ETag> Versions { get; } = [];
        public List<string> StreamReads { get; } = [];
        public bool FailInputs { get; init; }
        public Action? BeforeInputUpload { get; set; }
        public Action<string>? ReadingContent { get; set; }
        public override BlobContainerClient GetBlobContainerClient(string name) => new Container(this, name);

        private sealed class Container(MemoryBlobs service, string container) : BlobContainerClient
        {
            public override BlobClient GetBlobClient(string name) => new Blob(service, container + "/" + name);
            public override AsyncPageable<BlobItem> GetBlobsAsync(BlobTraits traits, BlobStates states,
                string? prefix = null, CancellationToken cancellationToken = default)
            {
                var items = states != BlobStates.None ? [] : service.Content.Keys
                    .Where(key => key.StartsWith(container + "/" + prefix, StringComparison.Ordinal))
                    .Select(key => BlobsModelFactory.BlobItem(name: key[(container.Length + 1)..])).ToArray();
                return AsyncPageable<BlobItem>.FromPages([Page<BlobItem>.FromValues(items, null, null!)]);
            }
        }

        private sealed class Blob(MemoryBlobs service, string key) : BlobClient
        {
            private ETag CurrentVersion => service.Versions.TryGetValue(key, out var version) ? version : new("\"original\"");

            public override Task<Response<BlobContentInfo>> UploadAsync(BinaryData content,
                CancellationToken cancellationToken = default)
            {
                service.BeforeInputUpload?.Invoke();
                if (service.FailInputs) throw new RequestFailedException(503, "Storage unavailable");
                service.Content.Add(key, content);
                return Task.FromResult(Response.FromValue(
                    BlobsModelFactory.BlobContentInfo(new ETag("test"), DateTimeOffset.UtcNow, [], null!, null!, 0), null!));
            }
            public override Task<Response<BlobContentInfo>> UploadAsync(BinaryData content, bool overwrite,
                CancellationToken cancellationToken = default)
            {
                service.Content[key] = content;
                return Task.FromResult(Response.FromValue(
                    BlobsModelFactory.BlobContentInfo(new ETag("test"), DateTimeOffset.UtcNow, [], null!, null!, 0), null!));
            }
            public override Task<Response<BlobDownloadResult>> DownloadContentAsync(CancellationToken cancellationToken = default)
            {
                service.ReadingContent?.Invoke(key);
                return service.Content.TryGetValue(key, out var content)
                    ? Task.FromResult(Response.FromValue(BlobsModelFactory.BlobDownloadResult(content), null!))
                    : throw new RequestFailedException(404, "Not found");
            }
            public override Task<Stream> OpenReadAsync(long position = 0, int? bufferSize = null,
                BlobRequestConditions conditions = default!, CancellationToken cancellationToken = default)
            {
                var stream = service.Content[key].ToStream();
                stream.Position = position;
                return Task.FromResult(stream);
            }
            public override Task<Response<BlobDownloadResult>> DownloadContentAsync(BlobDownloadOptions options,
                CancellationToken cancellationToken = default)
            {
                if (options.Conditions?.IfMatch != CurrentVersion)
                    throw new RequestFailedException(412, "Version changed");
                return DownloadContentAsync(cancellationToken);
            }
            public override Task<Response<BlobDownloadStreamingResult>> DownloadStreamingAsync(
                BlobDownloadOptions options = default!, CancellationToken cancellationToken = default)
            {
                service.StreamReads.Add(key);
                if (!service.Content.TryGetValue(key, out var content))
                    throw new RequestFailedException(404, "Not found");
                return Task.FromResult(Response.FromValue(BlobsModelFactory.BlobDownloadStreamingResult(
                    content.ToStream(), BlobsModelFactory.BlobDownloadDetails(contentLength: content.ToMemory().Length,
                        eTag: CurrentVersion)), null!));
            }
            public override Task<Response<BlobProperties>> GetPropertiesAsync(BlobRequestConditions? conditions = null,
                CancellationToken cancellationToken = default) =>
                service.Content.TryGetValue(key, out var content)
                    ? Task.FromResult(Response.FromValue(BlobsModelFactory.BlobProperties(contentLength: content.ToMemory().Length,
                        eTag: CurrentVersion), null!))
                    : throw new RequestFailedException(404, "Not found");
            public override Task<Response<BlobContentInfo>> UploadAsync(BinaryData content, BlobUploadOptions options,
                CancellationToken cancellationToken = default) => UploadAsync(content, cancellationToken);
            public override Task<Response<BlobInfo>> SetHttpHeadersAsync(BlobHttpHeaders headers,
                BlobRequestConditions? conditions = null, CancellationToken cancellationToken = default) =>
                Task.FromResult(Response.FromValue(BlobsModelFactory.BlobInfo(new ETag("test"), DateTimeOffset.UtcNow), null!));
            public override Task<Response<bool>> DeleteIfExistsAsync(DeleteSnapshotsOption snapshotsOption = default,
                BlobRequestConditions? conditions = null, CancellationToken cancellationToken = default) =>
                Task.FromResult(Response.FromValue(service.Content.Remove(key), null!));
        }
    }
}
