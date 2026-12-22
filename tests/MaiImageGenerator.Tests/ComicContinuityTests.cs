using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MaiImageGenerator.Tests;

public sealed class ComicContinuityTests
{
    [Fact]
    public async Task BeforeAfterFactsAndExplicitExceptionsSurviveReopen_WithoutChangingOtherProjectState()
    {
        var fixture = new Fixture();
        await using var db = fixture.Open();
        var service = new ComicContinuityService(db);
        var source = ComicContinuityService.Read(fixture.Project)!;
        var saved = await service.SaveAsync(fixture.Project, new(source.Version, fixture.Facts), default);

        Assert.Equal(1, saved.Version.Revision);
        Assert.Equal((7, 3), (saved.Version.ScriptRevision, saved.Version.BibleRevision));
        Assert.Collection(saved.Warnings,
            warning => Assert.Equal((ContinuityWarningKind.DisappearingProp, fixture.Prop), (warning.Key.Kind, warning.Key.PropId)),
            warning => Assert.Equal(("Coat", "Vest"), (warning.FromOutfit, warning.ToOutfit)),
            warning => Assert.Equal((ContinuitySide.Right, ContinuitySide.Left), (warning.FromMovement, warning.ToMovement)));
        Assert.All(saved.Warnings, warning => Assert.Equal(
            (fixture.Scene, fixture.First, fixture.Second, Fixture.Character),
            (warning.Key.SceneId, warning.Key.FromPanelId, warning.Key.ToPanelId, warning.Key.CharacterId)));
        var crossing = new ContinuityExplanation(ContinuityExceptionKind.Crossing, "Eli deliberately turns toward the guide.");
        var jump = new ContinuityExplanation(ContinuityExceptionKind.TimeJump, "A day elapses at this cut.");
        var explained = await service.DecideAsync(fixture.Project, new(saved.Version, saved.Warnings[2].Key, crossing), default);
        explained = await service.DecideAsync(fixture.Project, new(explained.Version, saved.Warnings[1].Key, jump), default);

        var current = ComicContinuityService.Read(fixture.Reopen())!;
        Assert.Equal(explained.Version, current.Version);
        Assert.Equal(crossing, current.Warnings[2].Explanation);
        Assert.Equal(jump, current.Warnings[1].Explanation);
        Assert.Null(current.Warnings[0].Explanation);
        var after = current.States.Single(state => state.PanelId == fixture.First).After!;
        Assert.Equal(fixture.Location, after.LocationId);
        Assert.Equal("Dusk", after.Time);
        var character = Assert.Single(after.VisibleCharacters!);
        Assert.Equal(Fixture.Character, character.CharacterId);
        Assert.Equal(ContinuitySide.Left, character.Position);
        Assert.Equal(ContinuitySide.Right, character.Gaze);
        Assert.Equal(fixture.Prop, Assert.Single(character.HeldPropIds!));
        Assert.Empty(Assert.Single(current.States.Single(state => state.PanelId == fixture.Second).Before!.VisibleCharacters!).HeldPropIds!);

        var noOp = await service.SaveAsync(fixture.Project, new(current.Version, current.States.Reverse().ToArray()), default);
        Assert.Equal(current.Version, noOp.Version);
        Assert.Equal(3, fixture.Store.Writes);
        var removed = await service.DecideAsync(fixture.Project, new(noOp.Version, saved.Warnings[2].Key, null), default);
        Assert.Null(removed.Warnings[2].Explanation);
        Assert.Equal(jump, removed.Warnings[1].Explanation);
        Assert.Empty(db.Generations.Local);
    }

    [Fact]
    public void RulesNeverTurnMissingFactsIntoContradictionsOrSkipAcrossPanels()
    {
        var fixture = new Fixture();
        var first = fixture.Facts[0];
        var second = fixture.Facts[1];
        var subject = Assert.Single(second.Before!.VisibleCharacters!);
        var unknown = second with { Before = new(null, null, [subject with { HeldPropIds = null, Outfit = null, Movement = null }]) };

        Assert.Empty(ComicContinuityRules.Evaluate(fixture.Script, [first, unknown]));
        Assert.Empty(ComicContinuityRules.Evaluate(fixture.Script, [first, second with { Before = new(null, null, []) }]));
        Assert.Empty(ComicContinuityRules.Evaluate(fixture.Script, [first, second with { PanelId = fixture.Third }]));
        Assert.Empty(ComicContinuityRules.Evaluate(fixture.Script,
            [first with { PanelId = fixture.Third }, second with { SceneId = fixture.OtherScene, PanelId = fixture.Fourth }]));

        var transfer = second with { Before = new(null, null, [subject, new("guide", null, null, null, null, [fixture.Prop])]) };
        Assert.Equal(new[] { ContinuityWarningKind.OutfitChange, ContinuityWarningKind.DirectionReversal },
            ComicContinuityRules.Evaluate(fixture.Script, [first, transfer]).Select(warning => warning.Key.Kind));
    }

    [Theory]
    [InlineData("facts")]
    [InlineData("script")]
    [InlineData("bible")]
    [InlineData("character")]
    public async Task StaleDecisionsCannotApplyToNewInputs(string change)
    {
        var fixture = new Fixture();
        await using var db = fixture.Open();
        var service = new ComicContinuityService(db);
        var saved = await service.SaveAsync(fixture.Project, new(ComicContinuityService.Read(fixture.Project)!.Version, fixture.Facts), default);
        var key = saved.Warnings[2].Key;
        var explanation = new ContinuityExplanation(ContinuityExceptionKind.Crossing, "Intentional crossing.");
        var decided = await service.DecideAsync(fixture.Project, new(saved.Version, key, explanation), default);

        var next = fixture.Reopen();
        var changed = fixture.Facts.Select(state => state.PanelId == fixture.First
            ? state with { After = state.After! with { Time = "Next morning" } } : state).ToArray();
        switch (change)
        {
            case "facts":
                await service.SaveAsync(fixture.Project, new(decided.Version, changed), default);
                next.ComicContinuityJson = fixture.Store.Json;
                break;
            case "script":
                next.ComicScriptJson = JsonSerializer.Serialize(fixture.Script with { Revision = 8 }, JsonSerializerOptions.Web);
                break;
            case "bible":
                next.VisualBibleJson = JsonSerializer.Serialize(fixture.Bible with
                {
                    Revision = 4, Entries = fixture.Bible.Entries.Where(entry => entry.Id != fixture.Prop).ToArray()
                }, JsonSerializerOptions.Web);
                break;
            case "character":
                next.Characters.Clear();
                break;
        }

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            service.DecideAsync(next, new(decided.Version, key, explanation), default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.SaveAsync(next, new(saved.Version, fixture.Facts), default));
        var current = ComicContinuityService.Read(next)!;
        Assert.Equal(change != "facts", current.RequiresReview);
        if (change == "facts")
        {
            Assert.Null(current.Warnings.Single(warning => warning.Key == key).Explanation);
        }
        else
        {
            Assert.Empty(current.Warnings);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                service.DecideAsync(next, new(current.Version, key, explanation), default));
            if (change == "bible")
            {
                var after = current.States.Single(state => state.PanelId == fixture.First).After!;
                Assert.Null(Assert.Single(after.VisibleCharacters!).HeldPropIds);
                Assert.Equal(fixture.Location, after.LocationId);
                await using var rebaseContext = fixture.Open(next);
                var rebased = await new ComicContinuityService(rebaseContext).SaveAsync(next, new(current.Version, current.States), default);
                Assert.False(rebased.RequiresReview);
                Assert.Equal(4, rebased.Version.BibleRevision);
                Assert.DoesNotContain(rebased.Warnings, warning => warning.Key.Kind == ContinuityWarningKind.DisappearingProp);
                Assert.All(rebased.Warnings, warning => Assert.Null(warning.Explanation));
            }
        }
    }

    [Fact]
    public async Task RejectsInvalidIdentitiesAndDoesNotReplaceTheConcurrentCommit()
    {
        var fixture = new Fixture();
        await using var db = fixture.Open();
        var service = new ComicContinuityService(db);
        var initial = ComicContinuityService.Read(fixture.Project)!.Version;
        var first = fixture.Facts[0];
        foreach (var invalid in new[]
        {
            first with { SceneId = fixture.OtherScene },
            first with { After = first.After! with { LocationId = fixture.Prop } },
            first with { After = new(null, null, [new("foreign-character", null, null, null, null, null)]) },
            first with { After = new(null, null, [new(Fixture.Character, null, null, null, null, [fixture.Location])]) }
        })
            await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(fixture.Project, new(initial, [invalid]), default));
        Assert.Equal(0, fixture.Store.Writes);

        var saved = await service.SaveAsync(fixture.Project, new(initial, fixture.Facts), default);
        var committed = fixture.Store.Json;
        fixture.Store.Reject = true;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            service.DecideAsync(fixture.Project, new(saved.Version, saved.Warnings[0].Key,
                new(ContinuityExceptionKind.TimeJump, "Intentional ellipsis.")), default));
        Assert.Equal(committed, fixture.Store.Json);
        Assert.Equal(1, fixture.Store.Writes);
    }

    [Fact]
    public async Task EndpointsRequireIdentityAndNeverReadOrWriteAnotherOwnersPartition()
    {
        using var transport = new ForeignPartitionTransport();
        await using var db = new MaiImageGeneratorDbContext(Options()
            .UseCosmos("https://cosmos.test", Convert.ToBase64String(new byte[64]), "continuity-tests",
                options => options.ConnectionMode(ConnectionMode.Gateway).LimitToEndpoint().HttpClientFactory(() => transport)).Options);
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var controller = new ProjectsController(accessor, new ProjectService(db, null!), null!, null!, null!, null!);
        var id = Guid.NewGuid();
        var service = new ComicContinuityService(db);
        var request = new SaveComicContinuityRequest(new(1, 0, 7, 3), []);
        var decision = new DecideComicContinuityRequest(request.Version,
            new(ContinuityWarningKind.OutfitChange, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Fixture.Character), null);

        Assert.IsType<UnauthorizedResult>((await controller.GetComicContinuity(id, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.SaveComicContinuity(id, request, service, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.DecideComicContinuity(id, decision, service, default)).Result);
        Assert.Equal(0, transport.DocumentReads);

        accessor.HttpContext.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = "other-owner";
        Assert.IsType<NotFoundResult>((await controller.GetComicContinuity(id, default)).Result);
        Assert.IsType<NotFoundResult>((await controller.SaveComicContinuity(id, request, service, default)).Result);
        Assert.IsType<NotFoundResult>((await controller.DecideComicContinuity(id, decision, service, default)).Result);
        Assert.Equal(3, transport.DocumentReads);
    }

    private static DbContextOptionsBuilder<MaiImageGeneratorDbContext> Options() => new();

    internal sealed class Fixture
    {
        internal const string Character = "eli";
        internal readonly Guid Scene = Guid.NewGuid(), OtherScene = Guid.NewGuid(), First = Guid.NewGuid(), Second = Guid.NewGuid(),
            Third = Guid.NewGuid(), Fourth = Guid.NewGuid(), Prop = Guid.NewGuid(), Location = Guid.NewGuid();
        internal readonly ProjectDocument Project;
        internal readonly ComicScriptDraft Script;
        internal readonly VisualBible Bible;
        internal readonly Checkpoint Store = new();

        internal Fixture()
        {
            Script = new()
            {
                Revision = 7, Brief = new() { Format = ComicScriptFormat.Custom, TargetPanelCount = 4 },
                Scenes =
                [
                    new() { Id = Scene, Order = 1, Panels =
                    [
                        new() { Id = First, Order = 1, VisibleAction = "No facts are extracted from this prose." },
                        new() { Id = Second, Order = 2 }, new() { Id = Third, Order = 3 }
                    ] },
                    new() { Id = OtherScene, Order = 2, Panels = [new() { Id = Fourth, Order = 1 }] }
                ]
            };
            Bible = new(1, 3,
            [
                new(Prop, 1, VisualBibleKind.Prop, null, "Compass", "Brass case", null, null, []),
                new(Location, 1, VisualBibleKind.Location, null, "Station", "Stone stairs", null, null, [])
            ]);
            Project = new()
            {
                Id = Guid.NewGuid().ToString("D"), OwnerId = "owner", Type = ProjectType.Comic, ETag = "\"prior\"",
                ComicScriptJson = JsonSerializer.Serialize(Script, JsonSerializerOptions.Web),
                VisualBibleJson = JsonSerializer.Serialize(Bible, JsonSerializerOptions.Web),
                ComicStoryboardJson = "untouched approved storyboard",
                ComicScriptReviewsJson = "untouched advisory review",
                ComicPreparationJson = "untouched preparation",
                Characters = [new() { Id = Character, Name = "Eli" }]
            };
        }

        internal PanelContinuity[] Facts =>
        [
            new(Scene, First, null,
                new(Location, "Dusk", [new(Character, ContinuitySide.Left, ContinuitySide.Right, ContinuitySide.Right, "Coat", [Prop])])),
            new(Scene, Second,
                new(Location, null, [new(Character, ContinuitySide.Right, null, ContinuitySide.Left, "Vest", [])]), null)
        ];

        internal ProjectDocument Reopen() => new()
        {
            Id = Project.Id, OwnerId = Project.OwnerId, Type = Project.Type, ETag = Project.ETag,
            ComicScriptJson = Project.ComicScriptJson, ComicContinuityJson = Store.Json, VisualBibleJson = Project.VisualBibleJson,
            Characters = Project.Characters.Select(character => new ProjectCharacter { Id = character.Id, Name = character.Name }).ToList()
        };

        internal MaiImageGeneratorDbContext Open(ProjectDocument? project = null)
        {
            var db = new MaiImageGeneratorDbContext(Options()
                .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "continuity-tests")
                .AddInterceptors(Store).Options);
            db.Attach(project ?? Project);
            return db;
        }
    }

    internal sealed class Checkpoint : SaveChangesInterceptor
    {
        internal string? Json;
        internal int Writes;
        internal bool Reject;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            var entry = Assert.Single(tracker.Entries(), item => item.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
            Assert.IsType<ProjectDocument>(entry.Entity);
            Assert.True(entry.Property(nameof(ProjectDocument.ETag)).Metadata.IsConcurrencyToken);
            Assert.Equal(new[] { nameof(ProjectDocument.ComicContinuityJson), nameof(ProjectDocument.UpdatedAt) },
                entry.Properties.Where(property => property.IsModified).Select(property => property.Metadata.Name).Order().ToArray());
            if (Reject)
                throw new DbUpdateConcurrencyException("Another write won the project ETag.");
            Json = ((ProjectDocument)entry.Entity).ComicContinuityJson;
            Writes++;
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
        }
    }

    internal sealed class ForeignPartitionTransport : HttpClient
    {
        private readonly Handler handler;

        public ForeignPartitionTransport() : this(new Handler()) { }
        private ForeignPartitionTransport(Handler handler) : base(handler) => this.handler = handler;
        public int DocumentReads => handler.DocumentReads;

        private sealed class Handler : HttpMessageHandler
        {
            internal int DocumentReads;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path == "/")
                    return Task.FromResult(Json(HttpStatusCode.OK, new
                    {
                        id = "test", _rid = "test",
                        readableLocations = new[] { new { name = "Test", databaseAccountEndpoint = "https://cosmos.test/" } },
                        writableLocations = new[] { new { name = "Test", databaseAccountEndpoint = "https://cosmos.test/" } },
                        userConsistencyPolicy = new { defaultConsistencyLevel = "Eventual" },
                        userReplicationPolicy = new { minReplicaSetSize = 1, maxReplicasetSize = 1 },
                        systemReplicationPolicy = new { minReplicaSetSize = 1, maxReplicasetSize = 1 }
                    }));
                if (path.EndsWith("/colls/projects", StringComparison.Ordinal))
                    return Task.FromResult(Json(HttpStatusCode.OK, new
                    {
                        id = "projects", _rid = "qWlqAPHE8xU=",
                        partitionKey = new { paths = new[] { "/ownerId" }, kind = "Hash", version = 2 }
                    }));
                if (path.EndsWith("/pkranges", StringComparison.Ordinal))
                {
                    if (request.Headers.IfNoneMatch.Count > 0)
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
                    var response = Json(HttpStatusCode.OK, new
                    {
                        _rid = "qWlqAPHE8xU=", _count = 1,
                        PartitionKeyRanges = new[]
                        {
                            new { id = "0", minInclusive = "", maxExclusive = "FF", parents = Array.Empty<string>() }
                        }
                    });
                    response.Headers.ETag = new("\"ranges\"");
                    return Task.FromResult(response);
                }

                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Contains("/docs/", path, StringComparison.Ordinal);
                Assert.Equal("[\"other-owner\"]", Assert.Single(request.Headers.GetValues("x-ms-documentdb-partitionkey")));
                DocumentReads++;
                return Task.FromResult(Json(HttpStatusCode.NotFound, new { code = "NotFound", message = "No item in this partition." }));
            }

            private static HttpResponseMessage Json<T>(HttpStatusCode status, T body) => new(status) { Content = JsonContent.Create(body) };
        }
    }
}
