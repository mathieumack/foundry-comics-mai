using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Jobs.BookPlanGeneration.Services;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Messages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenAI;

namespace MaiImageGenerator.Tests;

public sealed class BookKickoffGenerationTests
{
    private const string Output = """
        {"cast":[{"key":"visitor","name":"Visitor"}],"chapters":[{"title":"Arrival",
        "summary":{"event":"A visitor arrives."},"characterEvents":["Trust the keeper."],
        "continuity":"Keep the beacon lit.","illustrationScene":"A visitor beside the beacon.",
        "characters":["visitor","keeper-id"]}]}
        """;

    [Fact]
    public async Task AppliesOneAtomicResultAndRedeliveryDoesNotBillOrDuplicate()
    {
        var fixture = new Fixture();
        await fixture.RunAsync();
        var result = fixture.Store.Saved!;
        var applied = Assert.Single(fixture.Store.Writes, item => item.BookPlan!.KickoffAppliedAt is not null);
        Assert.Equal(2, applied.Characters.Count);
        Assert.Equal(2, result.Characters.Count);
        var chapter = Assert.Single(result.BookPlan!.Chapters);
        Assert.Equal([result.Characters[1].Id, "keeper-id"], chapter.CharacterIds);
        Assert.Equal("A visitor beside the beacon.", chapter.ImagePrompt);
        Assert.Equal("event: A visitor arrives.", chapter.Summary);
        Assert.Null(chapter.Prose);
        Assert.Null(chapter.ImageBlobName);
        Assert.Equal("photo", Assert.Single(result.Characters[0].References).Id);
        Assert.Null(result.BookPlan.Prompt);
        Assert.Equal("book-kickoff", Assert.Single(result.BookPlan.Traces).Operation);
        Assert.Equal(GenerationStatus.Completed, result.BookPlan.Status);
        var saved = JsonSerializer.Serialize(result);
        var writes = fixture.Store.Writes.Count;
        await fixture.RunAsync();
        Assert.Equal(1, fixture.Model.Calls);
        Assert.Equal(writes, fixture.Store.Writes.Count);
        Assert.Equal(saved, JsonSerializer.Serialize(fixture.Store.Saved));
        Assert.DoesNotContain("private-photo.jpg", fixture.Model.Requests.Single());
        Assert.DoesNotContain("\"references\"", fixture.Model.Requests.Single());
    }

    [Fact]
    public async Task ConcurrentDeliveriesReserveOnlyOneCallAndObsoleteRequestDoesNothing()
    {
        var fixture = new Fixture();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Model.Release = release.Task;
        var original = fixture.RunAsync();
        try
        {
            await fixture.Model.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.RunAsync();
            Assert.Equal(GenerationStatus.Processing, fixture.Store.Saved!.BookPlan!.Status);
        }
        finally
        {
            release.TrySetResult();
            await original;
        }
        Assert.Equal(1, fixture.Model.Calls);
        await fixture.Worker.ProcessAsync(fixture.Message with { RequestId = Guid.NewGuid().ToString("N") }, default);
        Assert.Equal(1, fixture.Model.Calls);
    }

    [Fact]
    public async Task ProcessLossAfterReservationMakesRedeliveryIndistinguishableFromAnActiveCall()
    {
        var fixture = new Fixture();
        fixture.Store.AfterSave = project =>
        {
            if (project.BookPlan!.Status == GenerationStatus.Processing)
                throw new InvalidOperationException("Synthetic process loss after committed reservation");
        };
        await Assert.ThrowsAsync<InvalidOperationException>(fixture.RunAsync);
        Assert.Equal(0, fixture.Model.Calls);
        fixture.Store.AfterSave = null;
        Assert.Single(fixture.Store.Saved!.BookPlan!.Traces).StartedAt = DateTimeOffset.UnixEpoch;

        await fixture.RunAsync();

        Assert.Equal(0, fixture.Model.Calls);
        var plan = fixture.Store.Saved!.BookPlan!;
        Assert.Equal(GenerationStatus.Processing, plan.Status);
        Assert.Equal("reserved", Assert.Single(plan.Traces).Status);
        Assert.Empty(plan.Chapters);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("provider-failed")]
    public async Task LateModelOutcomeCannotCommitAfterAnExplicitNewRequestIsPersisted(string? error)
    {
        var fixture = new Fixture();
        fixture.Model.Code = error;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Model.Release = release.Task;
        var original = fixture.RunAsync();
        var replacement = fixture.Message with { RequestId = Guid.NewGuid().ToString("N") };
        try
        {
            await fixture.Model.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.RunAsync();
            Assert.Equal(1, fixture.Model.Calls);
            var afterRetry = (await fixture.Store.FindAsync(replacement.OwnerId, replacement.ProjectId, default))!;
            afterRetry.BookPlan!.GenerationRequestId = replacement.RequestId;
            afterRetry.BookPlan.Status = GenerationStatus.Pending;
            afterRetry.Characters[0].References.Add(new() { Id = "added-while-running", FileName = "author-photo.png" });
            Assert.True(await fixture.Store.TrySaveAsync(afterRetry, default));
        }
        finally
        {
            release.TrySetResult();
            await original;
        }

        var current = fixture.Store.Saved!;
        Assert.Equal(replacement.RequestId, current.BookPlan!.GenerationRequestId);
        Assert.Equal(GenerationStatus.Pending, current.BookPlan.Status);
        Assert.Empty(current.BookPlan.Chapters);
        Assert.Null(current.BookPlan.KickoffAppliedAt);
        Assert.Single(current.Characters);
        Assert.Contains(current.Characters[0].References, photo => photo.Id == "added-while-running");
        await fixture.RunAsync();
        Assert.Equal(1, fixture.Model.Calls);
        fixture.Model.Code = null;
        await fixture.Worker.ProcessAsync(replacement, default);
        Assert.Equal(2, fixture.Model.Calls);
        Assert.Equal(GenerationStatus.Completed, fixture.Store.Saved!.BookPlan!.Status);
        Assert.Single(fixture.Store.Writes, item => item.BookPlan!.KickoffAppliedAt is not null);
    }

    [Fact]
    public async Task ConcurrentEditRejectsWholeCandidateAndPreservesAuthorWork()
    {
        var fixture = new Fixture();
        fixture.Store.BeforeSave = project =>
        {
            if (project.BookPlan!.KickoffAppliedAt is null)
                return;
            fixture.Store.Saved!.Characters[0].Name = "Renamed keeper";
            fixture.Store.Saved.BookPlan!.Chapters.Add(new() { Id = "manual", Title = "Author chapter", Prose = "Saved prose" });
            fixture.Store.Saved.ETag = "changed";
        };
        await fixture.RunAsync();
        var result = fixture.Store.Saved!;
        Assert.Single(result.Characters);
        Assert.Equal("Renamed keeper", result.Characters[0].Name);
        Assert.Equal("Saved prose", Assert.Single(result.BookPlan!.Chapters).Prose);
        Assert.Null(result.BookPlan.KickoffAppliedAt);
        Assert.Equal("inputs-changed", result.BookPlan.ErrorCode);
        Assert.DoesNotContain(fixture.Store.Writes, project => project.Characters.Count > 1);
    }

    [Theory]
    [InlineData("invalid-output")]
    [InlineData("provider-failed")]
    [InlineData("provider-timeout")]
    [InlineData("content-safety-rejected")]
    public async Task TerminalFailureKeepsWorkAndNeedsExplicitRetry(string code)
    {
        var fixture = new Fixture();
        fixture.Model.Code = code;
        await fixture.RunAsync();
        var result = fixture.Store.Saved!;
        Assert.Equal(code, result.BookPlan!.ErrorCode);
        Assert.Equal(GenerationStatus.Failed, result.BookPlan.Status);
        Assert.Empty(result.BookPlan.Chapters);
        Assert.Null(result.BookPlan.KickoffAppliedAt);
        Assert.Single(result.Characters);
        Assert.Equal("photo", Assert.Single(result.Characters[0].References).Id);
        await fixture.RunAsync();
        Assert.Equal(1, fixture.Model.Calls);
        Assert.DoesNotContain(fixture.Store.Writes, project => project.Characters.Count > 1);
    }

    [Fact]
    public async Task UnavailableReservationAndNonPristineWorkNeverCallModel()
    {
        var fixture = new Fixture();
        fixture.Store.Saved!.BookPlan!.Chapters.Add(new() { Id = "manual", Title = "Author chapter" });
        await fixture.RunAsync();
        Assert.Equal(0, fixture.Model.Calls);
        Assert.Equal("inputs-changed", fixture.Store.Saved.BookPlan.ErrorCode);
        Assert.Single(fixture.Store.Saved.BookPlan.Chapters);

        var lost = new Fixture();
        lost.Store.BeforeSave = project =>
        {
            if (project.BookPlan!.Status == GenerationStatus.Processing)
                lost.Store.Saved!.ETag = "changed";
        };
        await lost.RunAsync();
        Assert.Equal(0, lost.Model.Calls);
        Assert.Equal("inputs-changed", lost.Store.Saved!.BookPlan!.ErrorCode);
    }

    [Fact]
    public async Task NewDispatchFencesStaleReservationWithoutFailingTheLogicalRequest()
    {
        var fixture = new Fixture();
        fixture.Store.Saved!.BookPlan!.KickoffDispatchId = "original-dispatch";
        fixture.Store.BeforeSave = project =>
        {
            if (project.BookPlan!.Status != GenerationStatus.Processing)
                return;
            fixture.Store.Saved!.BookPlan!.KickoffDispatchId = "new-dispatch";
            fixture.Store.Saved.ETag = "new-dispatch-etag";
            fixture.Store.BeforeSave = null;
        };

        await fixture.RunAsync();

        Assert.Equal(0, fixture.Model.Calls);
        Assert.Equal(GenerationStatus.Pending, fixture.Store.Saved.BookPlan!.Status);
        Assert.Null(fixture.Store.Saved.BookPlan.ErrorCode);
        Assert.Empty(fixture.Store.Saved.BookPlan.Traces);
        await fixture.RunAsync();
        Assert.Equal(1, fixture.Model.Calls);
        Assert.Equal(GenerationStatus.Completed, fixture.Store.Saved.BookPlan.Status);
    }

    [Fact]
    public async Task NewDispatchFencesStaleFailureCheckpointAfterReservationConflict()
    {
        var fixture = new Fixture();
        fixture.Store.Saved!.BookPlan!.KickoffDispatchId = "original-dispatch";
        fixture.Store.BeforeSave = project =>
        {
            if (project.BookPlan!.Status == GenerationStatus.Processing)
                fixture.Store.Saved!.ETag = "author-edit-etag";
            else if (project.BookPlan.Status == GenerationStatus.Failed)
            {
                fixture.Store.Saved!.BookPlan!.KickoffDispatchId = "new-dispatch";
                fixture.Store.Saved.ETag = "new-dispatch-etag";
                fixture.Store.BeforeSave = null;
            }
        };

        await fixture.RunAsync();

        Assert.Equal(0, fixture.Model.Calls);
        Assert.Equal(GenerationStatus.Pending, fixture.Store.Saved.BookPlan!.Status);
        Assert.Null(fixture.Store.Saved.BookPlan.ErrorCode);
        await fixture.RunAsync();
        Assert.Equal(1, fixture.Model.Calls);
        Assert.Equal(GenerationStatus.Completed, fixture.Store.Saved.BookPlan.Status);
    }

    [Fact]
    public async Task LargeIdeaIsSentOnceExistingCastIsBoundedAndNoIdeaIsCheckpointed()
    {
        var fixture = new Fixture();
        var idea = new string('é', 10_000);
        fixture.Store.Saved!.SourceIdea = idea;
        fixture.Store.Saved.Characters.AddRange(Enumerable.Range(0, 40)
            .Select(index => new ProjectCharacter { Id = $"z{index:D2}", Name = $"Existing {index}" }));
        await fixture.RunAsync();
        using var request = JsonDocument.Parse(fixture.Model.Requests.Single());
        var prompt = request.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
        Assert.Equal(1, prompt.Split(idea).Length - 1);
        Assert.DoesNotContain("Existing 39", prompt);
        Assert.Null(fixture.Store.Saved.BookPlan!.Prompt);
        var message = JsonSerializer.Serialize(fixture.Message);
        Assert.DoesNotContain(idea, message);
        Assert.True(Encoding.UTF8.GetByteCount(message) < 1024);
    }

    [Fact]
    public async Task LegacyPlanningKeepsSavedWorkAndLinks()
    {
        var fixture = new Fixture();
        fixture.Store.Saved!.BookPlan!.Kickoff = false;
        fixture.Store.Saved.BookPlan.Chapters = [new()
        {
            Id = "saved-chapter", Number = 1, Title = "Old", Prose = "Saved prose", ImagePrompt = "Author scene",
            CharacterIds = ["keeper-id"], ProseStatus = GenerationStatus.Completed
        }];
        fixture.Model.Output = """{"chapters":[{"title":"New","summary":"Summary","characterEvents":"Events","continuity":"Notes"}]}""";
        await fixture.Worker.ProcessAsync(fixture.Message with { Kickoff = false }, default);
        var chapter = Assert.Single(fixture.Store.Saved.BookPlan.Chapters);
        Assert.Equal("saved-chapter", chapter.Id);
        Assert.Equal("Saved prose", chapter.Prose);
        Assert.Equal("Author scene", chapter.ImagePrompt);
        Assert.Equal(["keeper-id"], chapter.CharacterIds);
        Assert.Single(fixture.Store.Saved.Characters);
        Assert.Null(fixture.Store.Saved.BookPlan.KickoffAppliedAt);
    }

    private sealed class Fixture
    {
        public Store Store { get; } = new();
        public Model Model { get; } = new();
        public BookPlanGenerationRequestMessage Message { get; }
        public BookPlanGenerationService Worker { get; }
        public Fixture()
        {
            Message = new() { ProjectId = Guid.NewGuid().ToString("D"), OwnerId = "owner-a",
                RequestId = Guid.NewGuid().ToString("N"), ChapterCount = 1, Kickoff = true };
            Store.Saved = new()
            {
                Id = Message.ProjectId, OwnerId = Message.OwnerId, Type = ProjectType.Book, ETag = "original",
                SourceIdea = "A visitor repairs a beacon.",
                Characters = [new() { Id = "keeper-id", Name = "Keeper",
                    References = [new() { Id = "photo", FileName = "private-photo.jpg" }] }],
                BookPlan = new() { GenerationRequestId = Message.RequestId, Status = GenerationStatus.Pending, Kickoff = true }
            };
            var client = new OpenAIClient(new ApiKeyCredential("unused-test-value"), new OpenAIClientOptions
            {
                Endpoint = new Uri("https://example.test/openai/v1/"),
                Transport = new HttpClientPipelineTransport(new HttpClient(Model)), RetryPolicy = new ClientRetryPolicy(0)
            });
            var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
                .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "unused").Options);
            Worker = new(client, Options.Create(new FoundryOptions { PromptModel = "test-model" }), db,
                NullLogger<BookPlanGenerationService>.Instance, Store, client);
        }
        public Task RunAsync() => Worker.ProcessAsync(Message, default);
    }

    private sealed class Store : IBookPlanGenerationStore
    {
        public ProjectDocument? Saved { get; set; }
        public List<ProjectDocument> Writes { get; } = [];
        public Action<ProjectDocument>? BeforeSave { get; set; }
        public Action<ProjectDocument>? AfterSave { get; set; }
        public Task<ProjectDocument?> FindAsync(string ownerId, string projectId, CancellationToken token) =>
            Task.FromResult(Saved?.OwnerId == ownerId && Saved.Id == projectId ? Clone(Saved) : null);
        public Task<bool> TrySaveAsync(ProjectDocument project, CancellationToken token)
        {
            BeforeSave?.Invoke(project);
            if (project.ETag != Saved?.ETag)
                return Task.FromResult(false);
            project.ETag = Guid.NewGuid().ToString("N");
            Saved = Clone(project);
            Writes.Add(Clone(project));
            AfterSave?.Invoke(project);
            return Task.FromResult(true);
        }
        private static ProjectDocument Clone(ProjectDocument project) =>
            JsonSerializer.Deserialize<ProjectDocument>(JsonSerializer.Serialize(project))!;
    }

    private sealed class Model : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public List<string> Requests { get; } = [];
        public string? Code { get; set; }
        public Task? Release { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Output { get; set; } = BookKickoffGenerationTests.Output;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Requests.Add(await request.Content!.ReadAsStringAsync(token));
            if (Release is not null)
            {
                Entered.TrySetResult();
                await Release.WaitAsync(token);
            }
            if (Code == "provider-timeout")
                throw new TimeoutException("Synthetic timeout");
            if (Code == "provider-failed")
                return new(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("""{"error":{"code":"unavailable"}}""") };
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    id = "synthetic", @object = "chat.completion", created = 1, model = "test-model",
                    choices = new[] { new { index = 0, message = new { role = "assistant",
                        content = Code == "invalid-output" ? "{}" : Output },
                        finish_reason = Code == "content-safety-rejected" ? "content_filter" : "stop" } }
                }), Encoding.UTF8, "application/json")
            };
        }
    }
}
