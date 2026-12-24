using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;

namespace MaiImageGenerator.Tests;

public sealed class ComicEditorialTests
{
    [Theory]
    [InlineData("foreign-project")]
    [InlineData("wrong-scene")]
    [InlineData("wrong-panel")]
    [InlineData("unknown-line")]
    [InlineData("dialogue-longer")]
    [InlineData("duplicate")]
    [InlineData("ending-outside-final-panel")]
    public async Task OutOfScopeOrInvalidEditsNeverStageAWritingChange(string invalid)
    {
        var fixture = new Fixture();
        await using var db = fixture.Open();
        var proposal = fixture.DialogueEdit;
        var scope = proposal.Scope;
        var edit = proposal.Suggestion.Edits[0];
        proposal = invalid switch
        {
            "foreign-project" => proposal with { Scope = scope with { ProjectId = Guid.NewGuid() } },
            "wrong-scene" => proposal with { Scope = scope with { SceneId = fixture.Source.OtherScene } },
            "wrong-panel" => proposal with { Suggestion = proposal.Suggestion with
                { Edits = [edit with { PanelId = fixture.Source.Second }] } },
            "unknown-line" => proposal with { Suggestion = proposal.Suggestion with { Edits = [edit with { LineOrder = 2 }] } },
            "dialogue-longer" => proposal with { Suggestion = proposal.Suggestion with
                { Edits = [edit with { Text = fixture.Dialogue + " Extra text." }] } },
            "duplicate" => proposal with { Suggestion = proposal.Suggestion with { Edits = [edit, edit] } },
            _ => proposal with { Scope = scope with { Action = ComicEditorialAction.StrengthenEnding },
                Suggestion = proposal.Suggestion with { Edits = [new(null, null, "A new ending.")] } }
        };
        var service = new ComicEditorialService(db);
        var original = fixture.Project.ComicScriptJson;
        await Assert.ThrowsAsync<ArgumentException>(() => service.PreviewAsync(fixture.Project, proposal, default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.ApplyAsync(fixture.Project, new(proposal, "preview"), default));
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Equal(original, fixture.Project.ComicScriptJson);
        Assert.Equal(0, fixture.Writes.Count);
    }

    [Fact]
    public async Task PreviewApplyAndUndo_ReviseOnlyScriptAndDoNotReactivateApproval()
    {
        var fixture = new Fixture();
        var board = fixture.MakeBoard();
        var boardState = JsonSerializer.Serialize(board);
        var proposal = fixture.DialogueEdit;
        var original = fixture.Project.ComicScriptJson;
        var storyboard = fixture.Project.ComicStoryboardJson;
        await using (var db = fixture.Open())
        {
            db.Attach(board);
            Assert.Equal(2, ComicStoryboardService.ResolveSubmission(fixture.Project,
                new(7, 2, fixture.Approval.ApprovalId)).Panels.Length);
            var service = new ComicEditorialService(db);
            var preview = await service.PreviewAsync(fixture.Project, proposal, default);
            var line = Assert.Single(preview.Changes);
            Assert.Equal((fixture.Source.First, fixture.Dialogue, "Look!", "eli"), (line.PanelId, line.Before, line.After, line.SpeakerId));
            Assert.Equal("Read faster.", preview.Rationale);
            Assert.Equal("willInvalidate", preview.Approval);
            Assert.Empty(preview.Artwork);
            Assert.Equal(original, fixture.Project.ComicScriptJson);
            Assert.False(db.ChangeTracker.HasChanges());
            Assert.Equal(0, fixture.Writes.Count);

            var tampered = proposal with { Suggestion = proposal.Suggestion with { Rationale = "Changed after preview." } };
            await Assert.ThrowsAsync<ComicEditorialConflictException>(() =>
                service.ApplyAsync(fixture.Project, new(tampered, preview.Version), default));
            Assert.False(db.ChangeTracker.HasChanges());
            var revised = await service.ApplyAsync(fixture.Project, new(proposal, preview.Version), default);
            Assert.Equal(8, revised.Revision);
            Assert.Equal("Look!", revised.Scenes[0].Panels[0].Dialogue![0].Text);
            Assert.Equal(fixture.Source.Script.Scenes[0].Panels[0].VisibleAction, revised.Scenes[0].Panels[0].VisibleAction);
            Assert.Equal(storyboard, fixture.Project.ComicStoryboardJson);
            Assert.Throws<DbUpdateConcurrencyException>(() =>
                ComicStoryboardService.ResolveSubmission(fixture.Project, new(8, 2, fixture.Approval.ApprovalId)));
            Assert.Equal(boardState, JsonSerializer.Serialize(board));
        }

        var reopened = fixture.Reopen();
        await using var db2 = fixture.Open(reopened);
        db2.Attach(board);
        var undo = new ComicEditorialService(db2);
        await Assert.ThrowsAsync<ComicEditorialConflictException>(() => undo.UndoAsync(reopened, 7, default));
        var restored = await undo.UndoAsync(reopened, 8, default);
        Assert.Equal(9, restored.Revision);
        Assert.Equal(original, ComicScriptStorage.Serialize(restored with { Revision = 7 }));
        Assert.Null(reopened.ComicEditorialUndoJson);
        Assert.Equal(storyboard, reopened.ComicStoryboardJson);
        Assert.Throws<DbUpdateConcurrencyException>(() =>
            ComicStoryboardService.ResolveSubmission(reopened, new(9, 2, fixture.Approval.ApprovalId)));
        Assert.Equal(boardState, JsonSerializer.Serialize(board));
        await Assert.ThrowsAsync<ComicEditorialConflictException>(() => undo.UndoAsync(reopened, 9, default));
        Assert.Equal(2, fixture.Writes.Count);
    }

    [Fact]
    public async Task StaleApplyAndUndoRace_DoNotReplaceTheCommittedScript()
    {
        var fixture = new Fixture();
        var proposal = fixture.DialogueEdit;
        await using (var db = fixture.Open())
        {
            var service = new ComicEditorialService(db);
            var preview = await service.PreviewAsync(fixture.Project, proposal, default);
            await service.ApplyAsync(fixture.Project, new(proposal, preview.Version), default);
            await Assert.ThrowsAsync<ComicEditorialConflictException>(() =>
                service.ApplyAsync(fixture.Project, new(proposal, preview.Version), default));
        }
        var reopened = fixture.Reopen();
        await using var writer = fixture.Open(reopened);
        fixture.Writes.Reject = true;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            new ComicEditorialService(writer).UndoAsync(reopened, 8, default));
        Assert.Equal(8, ComicScriptStorage.Read(fixture.Reopen())!.Revision);
        Assert.NotNull(fixture.Reopen().ComicEditorialUndoJson);
        Assert.Equal(1, fixture.Writes.Count);
    }

    [Fact]
    public void VisualAndEndingTargetsUseStableIds_AndOnlyAcceptedArtworkCanBeIdentified()
    {
        var fixture = new Fixture();
        var scene = fixture.Source.Script.Scenes[0];
        var scope = fixture.DialogueEdit.Scope with { Action = ComicEditorialAction.MakeSceneVisual, PanelId = null };
        var (draft, changes) = ComicEditorialService.Validate(fixture.Project,
            new(scope, new("Show the action.", [new(fixture.Source.First, null, "Eli points at the lighthouse.")])));
        var change = Assert.Single(changes);
        Assert.Equal(("visibleAction", scene.Panels[0].VisibleAction, "Eli points at the lighthouse."),
            (change.Field, change.Before, change.After));
        Assert.Equal(fixture.Dialogue, draft.Scenes[0].Panels[0].Dialogue![0].Text);
        Assert.Equal(JsonSerializer.Serialize(scene.Panels[1]), JsonSerializer.Serialize(draft.Scenes[0].Panels[1]));
        var finalPanelScope = scope with { Action = ComicEditorialAction.StrengthenEnding,
            SceneId = fixture.Source.OtherScene, PanelId = fixture.Source.Fourth };
        var (ending, endingChanges) = ComicEditorialService.Validate(fixture.Project,
            new(finalPanelScope, new("Pay off the promise.", [new(null, null, "Eli finds his way home."), new(fixture.Source.Fourth, null, "Eli enters his house.")])));
        Assert.Equal("Eli finds his way home.", ending.Ending);
        Assert.Equal("Eli enters his house.", ending.Scenes[^1].Panels[^1].VisibleAction);
        Assert.Equal(new[] { "ending", "visibleAction" }, endingChanges.Select(field => field.Field));
        var board = fixture.MakeBoard();
        var affected = ComicEditorialService.DescribeBoard(board, 7, [(scope.SceneId, change.PanelId!.Value)]);
        Assert.Equal(new ComicEditorialArtworkPanel(2, "alternative"), Assert.Single(affected!.Panels));
        Assert.False(affected.Unknown);
        Assert.Null(ComicEditorialService.DescribeBoard(board, 7, [(scope.SceneId, fixture.Source.Third)]));
        Assert.True(ComicEditorialService.DescribeBoard(board, 6, [(scope.SceneId, fixture.Source.First)])!.Unknown);
        board.InputSnapshot = null;
        var legacy = ComicEditorialService.DescribeBoard(board, 7, [(scope.SceneId, fixture.Source.First)]);
        Assert.True(legacy!.Unknown);
        Assert.Empty(legacy.Panels);
    }

    [Fact]
    public async Task ContinuityUsesSavedRulesAndExceptions_AndNoOtherSceneOrWrite()
    {
        var fixture = new ComicContinuityTests.Fixture();
        await using var db = fixture.Open();
        var continuity = new ComicContinuityService(db);
        var facts = await continuity.SaveAsync(fixture.Project, new(ComicContinuityService.Read(fixture.Project)!.Version, fixture.Facts), default);
        var explained = await continuity.DecideAsync(fixture.Project,
            new(facts.Version, facts.Warnings[0].Key, new(ContinuityExceptionKind.TimeJump, "An hour passes.")), default);
        Assert.Equal(explained.Warnings, ComicEditorialService.CheckContinuity(fixture.Project, 7, fixture.Scene).Warnings);
        Assert.Empty(ComicEditorialService.CheckContinuity(fixture.Project, 7, fixture.OtherScene).Warnings);
        Assert.Throws<ComicEditorialConflictException>(() => ComicEditorialService.CheckContinuity(fixture.Project, 6, fixture.Scene));
        Assert.Equal(2, fixture.Store.Writes);
    }

    [Fact]
    public async Task CommandsRequireAuthenticationAndUseOnlyTheCallersPartition()
    {
        using var transport = new ComicContinuityTests.ForeignPartitionTransport();
        await using var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://cosmos.test", Convert.ToBase64String(new byte[64]), "editorial-tests",
                options => options.ConnectionMode(ConnectionMode.Gateway).LimitToEndpoint().HttpClientFactory(() => transport)).Options);
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var controller = new ComicEditorialController(accessor, new ProjectService(db, null!),
            new ComicEditorialService(db), NullLogger<ComicEditorialController>.Instance);
        var proposal = new Fixture().DialogueEdit;
        var id = proposal.Scope.ProjectId;
        Assert.IsType<UnauthorizedResult>((await controller.Propose(id, proposal.Scope, null!, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.Preview(id, proposal, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.Pacing(id, 7, 0, default)).Result);
        var pacing = new ComicPacingService(db);
        var revision = new ComicPacingRevision(7, 0, "preview");
        var apply = new ApplyComicPacingRequest(revision, new(ComicPacingKind.Fast, BoardTemplate.Storyline, []), [], []);
        Assert.IsType<UnauthorizedResult>((await controller.ApplyPacing(id, apply, pacing, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.UndoPacing(id, revision, pacing, default)).Result);
        Assert.Equal(0, transport.DocumentReads);
        accessor.HttpContext.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = "other-owner";
        Assert.IsType<NotFoundResult>((await controller.Apply(id, new(proposal, "preview"), default)).Result);
        Assert.IsType<NotFoundResult>((await controller.Undo(id, new(7), default)).Result);
        Assert.IsType<NotFoundResult>((await controller.Continuity(id, 7, proposal.Scope.SceneId, default)).Result);
        Assert.IsType<NotFoundResult>((await controller.Pacing(id, 7, 0, default)).Result);
        Assert.IsType<NotFoundResult>((await controller.ApplyPacing(id, apply, pacing, default)).Result);
        Assert.IsType<NotFoundResult>((await controller.UndoPacing(id, revision, pacing, default)).Result);
        Assert.Equal(6, transport.DocumentReads);
    }

    [Fact]
    public async Task TextProviderCannotChangeAnotherPanelsDialogue()
    {
        var fixture = new Fixture();
        var expected = fixture.DialogueEdit;
        var content = JsonSerializer.Serialize(expected.Suggestion with
            { Edits = [new(fixture.Source.Second, 1, "No.")] }, JsonSerializerOptions.Web);
        using var model = new ModelHandler(content);
        using var http = new HttpClient(model);
        var client = new OpenAIClient(new ApiKeyCredential("unused-test-value"), new OpenAIClientOptions
        {
            Endpoint = new Uri("https://model.test/openai/v1/"), Transport = new HttpClientPipelineTransport(http),
            RetryPolicy = new ClientRetryPolicy(0)
        });
        var proposer = new ComicEditorialProposer(client.GetChatClient("test-prompt"), "test-prompt");
        await using var db = fixture.Open();
        var service = new ComicEditorialService(db);
        await Assert.ThrowsAsync<FoundryGenerationException>(() => service.ProposeAsync(fixture.Project, expected.Scope, proposer, default));
        var prompt = Assert.Single(model.Requests);
        using var wire = JsonDocument.Parse(prompt);
        Assert.False(wire.RootElement.TryGetProperty("response_format", out _));
        Assert.Equal(4096, wire.RootElement.GetProperty("max_completion_tokens").GetInt32());
        Assert.Contains(fixture.Source.First.ToString(), prompt);
        Assert.DoesNotContain(fixture.Source.Second.ToString(), prompt);
        Assert.DoesNotContain(fixture.Source.Fourth.ToString(), prompt);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    private sealed class ModelHandler(string content) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add(await request.Content!.ReadAsStringAsync(token));
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    id = "chatcmpl-test", @object = "chat.completion", created = 1, model = "test-prompt",
                    choices = new[] { new { index = 0, finish_reason = "stop", message = new { role = "assistant", content } } }
                })
            };
        }
    }

    private sealed class Fixture
    {
        public ComicContinuityTests.Fixture Source { get; } = new();
        public ProjectDocument Project => Source.Project;
        public string Dialogue => "Please look at the lighthouse!";
        public ApprovedComicStoryboard Approval { get; }
        public Checkpoints Writes { get; } = new();

        public Fixture()
        {
            Source.Script.Scenes[0].Panels[0].Dialogue = [new() { Order = 1, SpeakerId = "eli", Text = Dialogue }];
            Source.Script.Scenes[0].Panels[1].VisibleAction = "Eli turns toward the light.";
            Project.ComicScriptJson = ComicScriptStorage.Serialize(Source.Script);
            var layout = ComicStoryboardLayouts.Resolve(BoardTemplate.Standard, 4, Source.Script.Brief.ReadingDirection);
            Approval = new()
            {
                ApprovalId = Guid.NewGuid(), ScriptRevision = 7, StoryboardRevision = 2,
                ApprovedAt = DateTimeOffset.UnixEpoch, Template = BoardTemplate.Standard, Columns = layout.Columns, Rows = layout.Rows,
                Placements = [Placement(Source.Second, 2), Placement(Source.First, 4)]
            };
            Project.ComicStoryboardJson = JsonSerializer.Serialize(new ComicStoryboardDraft(1, 2, 7,
                BoardTemplate.Standard, [new(Source.Scene, Source.Second, 2, null, null), new(Source.Scene, Source.First, 4, null, null)],
                [Source.Third, Source.Fourth], Approval, null), JsonSerializerOptions.Web);

            ApprovedComicPanel Placement(Guid panel, int number)
            {
                var slot = layout.Slots[number - 1];
                return new(Source.Scene, panel, number, slot.Row, slot.Column, slot.ColumnSpan, slot.RowSpan);
            }
        }

        public ComicEditorialProposal DialogueEdit => new(
            new(1, 7, ComicEditorialAction.ShortenDialogue, Guid.Parse(Project.Id), Source.Scene, Source.First),
            new("Read faster.", [new(Source.First, 1, "Look!")]));

        public GenerationDocument MakeBoard()
        {
            var id = Guid.NewGuid().ToString("D");
            return new()
            {
                Id = id, OwnerId = Project.OwnerId, ProjectId = Project.Id, Title = "Guided board",
                LetteringLayerJson = "saved lettering",
                LetteringSourceJson = "accepted dialogue",
                Panels = [new() { Number = 1, ImageBlobName = "unchanged" },
                    new() { Number = 2, ImageBlobName = "retained", SelectedVersionId = "alternative" }],
                InputSnapshot = new()
                {
                    RunId = id, Version = 2, Template = BoardTemplate.Standard, StoryboardApproval = Approval,
                    PromptTemplateVersion = BoardInputVersions.PromptTemplate, LayoutVersion = BoardInputVersions.GuidedLayout,
                    Panels = [new() { Number = 1 }, new() { Number = 2 }]
                }
            };
        }

        public ProjectDocument Reopen()
        {
            var project = Source.Reopen();
            project.ComicScriptJson = Writes.Script;
            project.ComicEditorialUndoJson = Writes.Undo;
            project.ComicStoryboardJson = Project.ComicStoryboardJson;
            return project;
        }

        public MaiImageGeneratorDbContext Open(ProjectDocument? project = null)
        {
            var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
                .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "editorial-tests")
                .AddInterceptors(Writes).Options);
            db.Attach(project ?? Project);
            return db;
        }
    }

    private sealed class Checkpoints : SaveChangesInterceptor
    {
        public string? Script, Undo;
        public int Count;
        public bool Reject;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var entry = Assert.Single(eventData.Context!.ChangeTracker.Entries(), item => item.State is not EntityState.Unchanged);
            var project = Assert.IsType<ProjectDocument>(entry.Entity);
            Assert.True(entry.Property(nameof(ProjectDocument.ETag)).Metadata.IsConcurrencyToken);
            Assert.Equal(new[] { "ComicEditorialUndoJson", "ComicScriptJson", "UpdatedAt" },
                entry.Properties.Where(property => property.IsModified).Select(property => property.Metadata.Name).Order().ToArray());
            if (Reject)
                throw new DbUpdateConcurrencyException("Another write won the project ETag.");
            (Script, Undo) = (project.ComicScriptJson, project.ComicEditorialUndoJson);
            Count++;
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
        }
    }
}
