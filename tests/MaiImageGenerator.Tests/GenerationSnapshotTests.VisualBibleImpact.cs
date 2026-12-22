using System.Security.Cryptography;
using System.Text.Json;
using Azure;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace MaiImageGenerator.Tests;

public sealed partial class GenerationSnapshotTests
{
    [Fact]
    public async Task VisualBibleImpact_UsesShippedSelectionsAndObservesSharedUploadOnlyOncePerCheck()
    {
        var checkpoints = new Checkpoints();
        await using var db = CreateContext(checkpoints);
        var project = CreateProject();
        var blobs = new MemoryBlobs();
        var upload = AddReference(blobs, project);
        var source = "references/" + upload.BlobName;
        var lookup = new ReferenceLookup(upload);
        var ownerBible = new VisualBibleService(db, lookup, blobs);
        var draft = await SaveStoryboardAsync(db, project);
        var edits = new VisualBibleEntryEdit[]
        {
            new(null, VisualBibleKind.Location, null, "Station", "Stone stairs", null, null, [upload.Id]),
            new(null, VisualBibleKind.Prop, null, "Lantern", "Brass handle", null, null, [upload.Id]),
            new(null, VisualBibleKind.Style, null, "Pencil", "Soft lines", null, null, [])
        };
        var bible = await ownerBible.SaveAsync(Owner, project, new(1, 0, edits), default);
        var approval = (await new ComicStoryboardService(db).ApproveAsync(project, new(1, draft.Revision, null), default)).Draft!.Approval!;
        var queue = new Queue(checkpoints);
        await CreateApi(db, blobs, queue, lookup).CreateGuidedBoardAsync(Owner, project,
            new(1, draft.Revision, approval.ApprovalId, new(bible.Revision,
            [
                new(draft.Placements[0].PanelId, [bible.Entries[0].Id]),
                new(draft.Placements[1].PanelId, [bible.Entries[1].Id])
            ])), default);
        var board = checkpoints.Saved.Last();
        board.Panels[0].SelectedVersionId = Guid.NewGuid().ToString("D");
        board.Panels[0].ImageBlobName = "saved-panel";
        var before = JsonSerializer.Serialize(board);
        var acceptedHash = board.InputSnapshot!.GetReferences().First().ContentSha256;
        var reportReader = new VisualBibleImpactService(db, lookup, blobs);
        edits = edits.Select((edit, index) => edit with { Id = bible.Entries[index].Id }).ToArray();

        bible = await ownerBible.SaveAsync(Owner, project, new(1, bible.Revision,
            [edits[0], edits[1], edits[2] with { Guidance = "Sharp lines" }]), default);
        var unrelated = await reportReader.CompareAsync(Owner, project, board, default);
        Assert.All(unrelated!.Panels, panel => { Assert.False(panel.HasUnknownProvenance); Assert.Empty(panel.Changes); });
        Assert.Equal(source, Assert.Single(blobs.StreamReads));

        blobs.StreamReads.Clear();
        blobs.Versions[source] = new ETag("\"replacement\"");
        var stalePin = await reportReader.CompareAsync(Owner, project, board, default);
        Assert.All(stalePin!.Panels, panel =>
        {
            var change = Assert.Single(panel.Changes);
            Assert.Equal(VisualBibleChangeKind.ReferenceLinkOutdated, change.Kind);
            Assert.Equal(acceptedHash, change.CurrentReferenceVersion);
        });
        Assert.Equal(source, Assert.Single(blobs.StreamReads));

        blobs.StreamReads.Clear();
        blobs.Content[source] = BinaryData.FromBytes([7, 8, 9]);
        var writesBeforeCheck = checkpoints.Saved.Count;
        var blobsBeforeCheck = blobs.Content.Keys.ToArray();
        var projectBeforeCheck = JsonSerializer.Serialize(project);
        var changed = await reportReader.CompareAsync(Owner, project, board, default);
        Assert.Equal([1, 2], changed!.Panels.Select(panel => panel.Number));
        Assert.Equal(source, Assert.Single(blobs.StreamReads));
        Assert.All(changed.Panels, panel =>
        {
            var change = Assert.Single(panel.Changes);
            Assert.Equal(VisualBibleChangeKind.ReferenceChanged, change.Kind);
            Assert.Equal(upload.Id, change.ReferenceId);
            Assert.Equal(acceptedHash, change.AcceptedReferenceVersion);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData([7, 8, 9])), change.CurrentReferenceVersion);
        });
        Assert.Equal(writesBeforeCheck, checkpoints.Saved.Count);
        Assert.Equal(blobsBeforeCheck, blobs.Content.Keys);
        Assert.Equal(projectBeforeCheck, JsonSerializer.Serialize(project));

        blobs.StreamReads.Clear();
        blobs.Content.Remove(source);
        var missing = await reportReader.CompareAsync(Owner, project, board, default);
        Assert.All(missing!.Panels, panel =>
            Assert.Equal(VisualBibleChangeKind.ReferenceUnavailable, Assert.Single(panel.Changes).Kind));
        Assert.Equal(source, Assert.Single(blobs.StreamReads));

        blobs.StreamReads.Clear();
        await ownerBible.SaveAsync(Owner, project, new(1, bible.Revision, [edits[1] with { ReferenceIds = [] }]), default);
        var removed = await reportReader.CompareAsync(Owner, project, board, default);
        Assert.Collection(removed!.Panels[0].Changes,
            change =>
            {
                Assert.Equal(VisualBibleChangeKind.EntryRemoved, change.Kind);
                Assert.Null(change.CurrentEntryVersion);
            },
            change => Assert.Equal(VisualBibleChangeKind.ReferenceUnlinked, change.Kind));
        Assert.Collection(removed.Panels[1].Changes,
            change =>
            {
                Assert.Equal(VisualBibleChangeKind.EntryChanged, change.Kind);
                Assert.Equal(1, change.AcceptedEntryVersion);
                Assert.Equal(2, change.CurrentEntryVersion);
            },
            change =>
            {
                Assert.Equal(VisualBibleChangeKind.ReferenceUnlinked, change.Kind);
                Assert.Null(change.CurrentReferenceVersion);
            });
        Assert.Empty(blobs.StreamReads);
        Assert.Equal(before, JsonSerializer.Serialize(board));
        Assert.Single(queue.Messages);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task VisualBibleImpact_SeparatesMissingProvenanceFromVerifiedUnselectedPanels(
        int snapshotVersion, bool secondUnknown)
    {
        var project = CreateProject();
        var board = CreateDocument(project);
        var frozenId = Guid.NewGuid().ToString("D");
        board.Panels[0].Prompt = "Station"; // Free text matching an entry is not provenance.
        board.Panels.Add(new() { Number = 2, Prompt = "Station" });
        board.InputSnapshot = snapshotVersion == 0 ? null : new()
        {
            Version = snapshotVersion,
            RunId = board.Id,
            Panels =
            [
                new() { Number = 1, VisualEntryIds = [frozenId] },
                new() { Number = 2 }
            ],
            VisualBible = snapshotVersion == 3 ? new()
            {
                Revision = 1,
                Entries = [new() { Id = frozenId, Version = 1, Name = "Station", Kind = VisualBibleKind.Location,
                    References = [new() { Id = Guid.NewGuid().ToString("N") }] }]
            } : null
        };
        var report = await new VisualBibleImpactService(null!, new ReferenceLookup(), new MemoryBlobs())
            .CompareAsync(Owner, project, board, default);
        Assert.Equal([true, secondUnknown], report!.Panels.Select(panel => panel.HasUnknownProvenance));
        Assert.All(report.Panels, panel => Assert.Empty(panel.Changes));
    }

    [Fact]
    public async Task VisualBibleImpact_RequiresAuthenticatedOwnerAndMatchingActiveComicProject()
    {
        var controller = new ProjectsController(new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            null!, null!, null!, null!, null!);
        Assert.IsType<UnauthorizedResult>((await controller.GetVisualBibleImpact(
            Guid.NewGuid(), Guid.NewGuid(), null!, default)).Result);

        var project = CreateProject();
        var board = CreateDocument(project);
        var service = new VisualBibleImpactService(null!, null!, null!);
        await AssertNotAccessible("another-owner");
        board.OwnerId = "another-owner";
        await AssertNotAccessible(Owner);
        board.OwnerId = Owner;
        board.ProjectId = Guid.NewGuid().ToString("D");
        await AssertNotAccessible(Owner);
        board.ProjectId = project.Id;
        project.DeletionRequestedAt = DateTimeOffset.UnixEpoch;
        await AssertNotAccessible(Owner);

        async Task AssertNotAccessible(string ownerId) =>
            Assert.Null(await service.CompareAsync(ownerId, project, board, default));
    }
}
