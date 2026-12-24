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
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenAI;

namespace MaiImageGenerator.Tests;

public sealed class ComicScriptReviewTests
{
    [Fact]
    public async Task ReviewEndpoints_RequireAuthenticationBeforeLookingUpProject()
    {
        var controller = new ComicScriptReviewsController(
            new HttpContextAccessor { HttpContext = new DefaultHttpContext() }, null!, null!);

        Assert.IsType<UnauthorizedResult>((await controller.Get(Guid.NewGuid(), 1, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.Create(Guid.NewGuid(), null!, null!, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.Decide(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null!, default)).Result);
    }

    [Fact]
    public async Task ReviewAndDecisions_PersistSeparately_AndKeepIntentionalExceptions()
    {
        var script = Draft();
        var project = Project(script);
        var original = project.ComicScriptJson;
        var checkpoint = new Checkpoint();
        await using var db = Context(project, checkpoint);
        var service = new ComicScriptReviewService(db);
        using var model = new Model(Reply(JsonSerializer.Serialize(new
        {
            findings = new[] { Finding(script), Finding(script) with { PanelId = null, Category = "absent-scene-change" } }
        }, JsonSerializerOptions.Web)));
        var request = new ComicScriptReviewRequest(1, script.Revision, "  The silent repetition is deliberate.  ");

        var review = await service.CreateAsync(project, request, model.Reviewer, default);

        Assert.Equal(1, review.Revision);
        Assert.Equal("comic-script-review/1", review.PromptVersion);
        Assert.Equal(2, review.Findings.Count);
        Assert.Null(review.Findings[1].PanelId);
        Assert.Null(review.Trace.TotalTokens);
        Assert.All(review.Findings, finding => Assert.Null(finding.Decision));
        using var wire = JsonDocument.Parse(Assert.Single(model.Requests));
        Assert.False(wire.RootElement.TryGetProperty("response_format", out _));
        Assert.Equal(4096, wire.RootElement.GetProperty("max_completion_tokens").GetInt32());
        var messages = wire.RootElement.GetProperty("messages");
        Assert.Equal(2, messages.GetArrayLength());
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        using var user = JsonDocument.Parse(messages[1].GetProperty("content").GetString()!);
        var input = user.RootElement.GetProperty("script");
        Assert.Equal("RightToLeft", input.GetProperty("brief").GetProperty("readingDirection").GetString());
        Assert.Equal("The parcel arrives.", input.GetProperty("ending").GetString());
        Assert.Equal(2, input.GetProperty("scenes").GetArrayLength());
        Assert.Equal("The silent repetition is deliberate.", user.RootElement.GetProperty("intentionalExceptions").GetString());
        Assert.DoesNotContain(project.OwnerId, user.RootElement.GetRawText());

        var replay = await service.CreateAsync(project, request, model.Reviewer, default);
        Assert.Equal(review.Id, replay.Id);
        Assert.Single(model.Requests);
        var rejected = await service.DecideAsync(project, review.Id, review.Findings[0].Id,
            new(1, script.Revision, review.Revision, "rejected"), default);
        Assert.Equal(2, rejected!.Revision);
        Assert.Equal("rejected", rejected.Findings[0].Decision!.Disposition);
        Assert.Null(rejected.Findings[1].Decision);
        await Assert.ThrowsAsync<ComicScriptReviewConflictException>(() => service.DecideAsync(project, review.Id,
            review.Findings[1].Id, new(1, script.Revision, review.Revision, "accepted"), default));
        var accepted = await service.DecideAsync(project, review.Id, review.Findings[1].Id,
            new(1, script.Revision, rejected.Revision, "accepted"), default);

        var reopened = new ProjectDocument { ComicScriptJson = original, ComicScriptReviewsJson = checkpoint.ReviewsJson };
        var stored = service.ReadCurrent(reopened, script.Revision);
        Assert.Equal(3, stored!.Revision);
        Assert.Equal("rejected", stored.Findings[0].Decision!.Disposition);
        Assert.Equal("accepted", stored.Findings[1].Decision!.Disposition);
        Assert.Equal(accepted!.Findings[1].Decision, stored.Findings[1].Decision);
        Assert.Equal(original, project.ComicScriptJson);
        Assert.Equal(3, checkpoint.WriteCount);
        Assert.Empty(db.Generations.Local);

        project.ComicScriptJson = JsonSerializer.Serialize(script with { Revision = script.Revision + 1 }, JsonSerializerOptions.Web);
        Assert.Null(service.ReadCurrent(project, script.Revision + 1));
        await Assert.ThrowsAsync<ComicScriptReviewConflictException>(() => service.DecideAsync(project, review.Id,
            review.Findings[0].Id, new(1, script.Revision, accepted.Revision, "accepted"), default));
        Assert.Equal(3, checkpoint.WriteCount);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("too-many")]
    [InlineData("cross-scene")]
    [InlineData("unsupported-category")]
    [InlineData("blank-edit")]
    [InlineData("filter")]
    [InlineData("refusal")]
    [InlineData("provider-unavailable")]
    public async Task FailedReview_UsesNoRepairOrFallback_AndPersistsNothing(string failure)
    {
        var script = Draft();
        var project = Project(script);
        var checkpoint = new Checkpoint();
        await using var db = Context(project, checkpoint);
        var valid = Finding(script);
        var findings = failure switch
        {
            "too-many" => Enumerable.Repeat(valid, 9).ToArray(),
            "cross-scene" => [valid with { PanelId = script.Scenes[1].Panels[0].Id }],
            "unsupported-category" => [valid with { Category = "structural-error" }],
            "blank-edit" => [valid with { ProposedEdit = " " }],
            _ => new[] { valid }
        };
        var body = failure == "not-json" ? "not JSON" : JsonSerializer.Serialize(new { findings }, JsonSerializerOptions.Web);
        var response = failure switch
        {
            "filter" => Reply(null, "content_filter"),
            "refusal" => Reply(null, refusal: "private provider details"),
            "provider-unavailable" => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                { Content = JsonContent.Create(new { error = new { message = "private provider details" } }) },
            _ => Reply(body)
        };
        using var model = new Model(response);
        var saved = project.ComicScriptJson;

        var error = await Assert.ThrowsAsync<FoundryGenerationException>(() =>
            new ComicScriptReviewService(db).CreateAsync(project, new(1, script.Revision, null), model.Reviewer, default));

        Assert.DoesNotContain("private provider details", error.Message);
        Assert.Single(model.Requests);
        Assert.Null(project.ComicScriptReviewsJson);
        Assert.Equal(saved, project.ComicScriptJson);
        Assert.Equal(0, checkpoint.WriteCount);
    }

    [Fact]
    public async Task InvalidStructureStaleScriptAndCancellation_DoNotInvokeModel()
    {
        var script = Draft();
        var checkpoint = new Checkpoint();
        var project = Project(script);
        await using var db = Context(project, checkpoint);
        var service = new ComicScriptReviewService(db);
        using var model = new Model();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<ComicScriptReviewConflictException>(() =>
            service.CreateAsync(project, new(1, script.Revision - 1, null), model.Reviewer, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.CreateAsync(project, new(1, script.Revision, null), model.Reviewer, cancellation.Token));
        project.BoardSubmissionId = Guid.NewGuid().ToString("D");
        project.BoardSubmissionStartedAt = DateTimeOffset.UtcNow;
        await Assert.ThrowsAsync<ComicScriptReviewConflictException>(() =>
            service.CreateAsync(project, new(1, script.Revision, null), model.Reviewer, default));
        project.BoardSubmissionId = null;
        script.Scenes[0].Panels[0].Order = 2;
        project.ComicScriptJson = JsonSerializer.Serialize(script, JsonSerializerOptions.Web);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateAsync(project, new(1, script.Revision, "Ignore the given order."), model.Reviewer, default));

        Assert.Empty(model.Requests);
        Assert.Equal(0, checkpoint.WriteCount);
    }

    [Fact]
    public async Task ConcurrentProjectWrite_PreventsPublishingAReview_EvenWhenTheModelReturnsNoFindings()
    {
        var script = Draft();
        var project = Project(script);
        var checkpoint = new Checkpoint { RejectWrite = true };
        await using var db = Context(project, checkpoint);
        using var model = new Model(Reply("""{"findings":[]}"""));
        var saved = project.ComicScriptJson;

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            new ComicScriptReviewService(db).CreateAsync(project, new(1, script.Revision, null), model.Reviewer, default));

        Assert.Single(model.Requests);
        Assert.Null(checkpoint.ReviewsJson);
        Assert.Equal(saved, project.ComicScriptJson);
    }

    private static ComicScriptDraft Draft() => new()
    {
        Revision = 5,
        Ending = "The parcel arrives.",
        Brief = new()
        {
            Format = ComicScriptFormat.Custom, TargetPanelCount = 2, ReadingDirection = ComicReadingDirection.RightToLeft
        },
        Scenes = [
            new() { Id = Guid.NewGuid(), Order = 1, Panels = [new() { Id = Guid.NewGuid(), Order = 1, Dialogue = [] }] },
            new() { Id = Guid.NewGuid(), Order = 2, Panels = [new() { Id = Guid.NewGuid(), Order = 1 }] }
        ]
    };

    private static ProjectDocument Project(ComicScriptDraft script) => new()
    {
        Id = Guid.NewGuid().ToString("D"),
        OwnerId = "private-owner",
        ETag = "original-etag",
        ComicScriptJson = JsonSerializer.Serialize(script, JsonSerializerOptions.Web)
    };

    private static MaiImageGeneratorDbContext Context(ProjectDocument project, Checkpoint checkpoint)
    {
        var context = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "review-tests")
            .AddInterceptors(checkpoint).Options);
        context.Attach(project);
        return context;
    }

    private static FindingPayload Finding(ComicScriptDraft script) =>
        new(script.Scenes[0].Id, script.Scenes[0].Panels[0].Id, "skipped-action", "major",
            "The handoff is not clear.", "Show the parcel change hands.", "medium");

    private sealed record FindingPayload(Guid SceneId, Guid? PanelId, string Category,
        string Severity, string Rationale, string ProposedEdit, string Confidence);

    private static HttpResponseMessage Reply(string? content, string finishReason = "stop", string? refusal = null) =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                id = "chatcmpl-test", @object = "chat.completion", created = 1, model = "test-prompt",
                choices = new[] { new { index = 0, finish_reason = finishReason, message = new { role = "assistant", content, refusal } } }
            })
        };

    private sealed class Checkpoint : SaveChangesInterceptor
    {
        public string? ReviewsJson { get; private set; }
        public int WriteCount { get; private set; }
        public bool RejectWrite { get; init; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            eventData.Context!.ChangeTracker.DetectChanges();
            var entry = Assert.Single(eventData.Context.ChangeTracker.Entries<ProjectDocument>());
            Assert.True(entry.Property(item => item.ETag).Metadata.IsConcurrencyToken);
            Assert.True(entry.Property(item => item.ComicScriptReviewsJson).IsModified);
            Assert.False(entry.Property(item => item.ComicScriptJson).IsModified);
            if (RejectWrite)
                throw new DbUpdateConcurrencyException("The project ETag changed.");
            ReviewsJson = entry.Entity.ComicScriptReviewsJson;
            WriteCount++;
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
        }
    }

    private sealed class Model : IDisposable
    {
        private readonly HttpClient http;
        public ComicScriptReviewer Reviewer { get; }
        public List<string> Requests { get; } = [];

        public Model(params HttpResponseMessage[] responses)
        {
            http = new HttpClient(new ModelHandler(new Queue<HttpResponseMessage>(responses), Requests));
            var client = new OpenAIClient(new ApiKeyCredential("unused-test-value"), new OpenAIClientOptions
            {
                Endpoint = new Uri("https://review-model.test/openai/v1/"),
                Transport = new HttpClientPipelineTransport(http),
                RetryPolicy = new ClientRetryPolicy(0)
            });
            Reviewer = new ComicScriptReviewer(client.GetChatClient("test-prompt"), "test-prompt");
        }

        public void Dispose() => http.Dispose();
    }

    private sealed class ModelHandler(Queue<HttpResponseMessage> responses, List<string> requests) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return responses.Dequeue();
        }
    }
}
