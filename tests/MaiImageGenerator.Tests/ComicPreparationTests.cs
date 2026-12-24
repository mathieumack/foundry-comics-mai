using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Jobs.BookPlanGeneration.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;

namespace MaiImageGenerator.Tests;

public sealed partial class ComicPreparationTests
{
    private const string Owner = "owner";
    private const string Foreign = "foreign";

    [Fact]
    public async Task HttpCommandsAreOwnerScopedAndReadsNeverDispatch()
    {
        var fixture = new Fixture();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(ComicPreparationController).Assembly);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton(fixture.Api);
        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var url = $"api/projects/{fixture.Id:D}/comic-preparation";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync($"{url}/creator", fixture.Request)).StatusCode);
        client.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", Owner);
        using var missingRevision = await client.PostAsJsonAsync($"{url}/creator", new
        {
            schemaVersion = 1, fixture.Request.Brief, fixture.Request.CharacterIds
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingRevision.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"{url}/review", new
        {
            schemaVersion = 1, scriptRevision = 1
        })).StatusCode);
        fixture.Sender.ThrowOnSend = true;
        using var first = await client.PostAsJsonAsync($"{url}/creator", fixture.Request);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
        var stage = (await first.Content.ReadFromJsonAsync<ComicPreparationStageStatus>())!;
        client.DefaultRequestHeaders.Remove("X-MS-CLIENT-PRINCIPAL-ID");
        client.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", Foreign);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"{url}/creator", fixture.Request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"{url}/{stage.Id}/dispatch", null)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-MS-CLIENT-PRINCIPAL-ID");
        client.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", Owner);
        using var read = await client.GetAsync(url);
        Assert.True(read.Headers.CacheControl!.NoStore);
        var status = (await read.Content.ReadFromJsonAsync<ComicPreparationStatus>())!;
        Assert.Equal(stage.Id, status.Creator!.Id);
        Assert.Null(status.Review);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync($"{url}/creator", fixture.Request)).StatusCode);
        Assert.Single(fixture.Sender.Messages);
        fixture.Sender.ThrowOnSend = false;
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync($"{url}/{stage.Id}/dispatch", null)).StatusCode);
        Assert.Equal(2, fixture.Sender.Messages.Count);
        Assert.Equal(Owner, fixture.Message.OwnerId);
        Assert.Equal(2, fixture.Message.DispatchAttempt);
        Assert.NotEqual(fixture.Sender.Messages[0].MessageId, fixture.Sender.Messages[1].MessageId);
    }

    [Fact]
    public async Task RestartAndConcurrentDeliveryCannotRepeatACommittedCreatorOrInventUsage()
    {
        var fixture = new Fixture();
        var added = await fixture.StartAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = new Model(async (_, token) =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(token);
            return Reply(ValidProposal, usage: new { completion_tokens = 0 });
        });
        using var never = new Model((_, _) => throw new InvalidOperationException("Unexpected repeat call."));
        var inFlight = fixture.Worker(model).ProcessAsync(fixture.Message, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            await fixture.Worker(never).ProcessAsync(fixture.Message, default);
            await fixture.Worker(never).ProcessAsync(fixture.Message with { OwnerId = Foreign }, default);
            Assert.Equal(ComicPreparationState.Running, (await fixture.ReadAsync()).Creator!.State);
        }
        finally { release.SetResult(); }
        await inFlight;
        await fixture.Worker(never).ProcessAsync(fixture.Message, default);
        Assert.Equal(added!.Id, (await fixture.StartAsync())!.Id);

        var status = await fixture.ReadAsync();
        Assert.Equal(ComicPreparationState.Completed, status.Creator!.State);
        Assert.Equal("The lamps turn on.", status.Creator.Proposal!.Ending);
        var usage = Assert.Single(status.Creator.Calls);
        Assert.Equal("succeeded", usage.Outcome);
        Assert.Equal(0, usage.OutputTokens);
        Assert.Null(usage.TotalTokens);
        Assert.Null(status.Review);
        Assert.Null(fixture.Store.Project.ComicScriptJson);
        Assert.Equal("existing storyboard", fixture.Store.Project.ComicStoryboardJson);
        Assert.Null(fixture.Store.Project.BoardSubmissionId);
        Assert.Single(fixture.Sender.Messages);
        Assert.Equal(1, model.Calls);
        Assert.Equal(0, never.Calls);
    }

    [Fact]
    public async Task BrokerAcceptanceBeforeApiCheckpointAllowsRestartWithoutAnotherDispatch()
    {
        var fixture = new Fixture();
        fixture.Store.BeforeWrite = checkpoint =>
        {
            if (checkpoint.Creator?.State == ComicPreparationState.Queued)
                throw new IOException("The API stopped after sending.");
        };
        await Assert.ThrowsAsync<IOException>(() => fixture.StartAsync());
        var initial = (await fixture.ReadAsync()).Creator!;
        Assert.Equal(ComicPreparationState.Dispatching, initial.State);
        fixture.Store.BeforeWrite = null;
        Assert.Equal(initial.Id, (await fixture.StartAsync())!.Id);
        Assert.Single(fixture.Sender.Messages);
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidProposal)));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        Assert.Equal(ComicPreparationState.Completed, (await fixture.ReadAsync()).Creator!.State);
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task ProjectCheckpointFailureBeforeQueueSendNeverDispatches()
    {
        var fixture = new Fixture();
        fixture.Store.BeforeWrite = _ => throw new IOException("The create checkpoint did not commit.");
        await Assert.ThrowsAsync<IOException>(() => fixture.StartAsync());
        Assert.Empty(fixture.Sender.Messages);
        Assert.Null((await fixture.ReadAsync()).Creator);
    }

    [Fact]
    public async Task LostCommitAfterResponseSurfacesUnknownAndNeverReplaysTheReservation()
    {
        var fixture = new Fixture();
        await fixture.StartAsync();
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidProposal, new { total_tokens = 15 })));
        fixture.Store.BeforeWrite = checkpoint =>
        {
            if (checkpoint.Creator?.State == ComicPreparationState.Completed)
                throw new IOException("Simulate process loss before the result write.");
        };
        await Assert.ThrowsAsync<IOException>(() => fixture.Worker(model).ProcessAsync(fixture.Message, default));
        fixture.Store.BeforeWrite = null;
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        fixture.Clock.Advance(ComicPreparationCheckpoint.StageDuration);
        var saves = fixture.Store.Writes;
        var status = (await fixture.ReadAsync()).Creator!;
        Assert.Equal(ComicPreparationState.Unknown, status.State);
        Assert.Equal("lease-expired", status.Reason);
        Assert.Equal("unknown", Assert.Single(status.Calls).Outcome);
        Assert.Null(status.Calls[0].TotalTokens);
        Assert.Null(status.Proposal);
        Assert.Equal(saves, fixture.Store.Writes);
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task StaleEditDuringModelCallWinsConditionalWriteAndPreventsOldDelivery()
    {
        var fixture = new Fixture();
        await fixture.StartAsync();
        using var model = new Model((_, _) =>
        {
            fixture.Store.ExtraConflict = () => fixture.Store.SaveScript(1);
            return Task.FromResult(Reply(ValidProposal));
        });
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        var status = (await fixture.ReadAsync()).Creator!;
        Assert.Equal(ComicPreparationState.Stale, status.State);
        Assert.Null(status.Proposal);
        Assert.Equal("succeeded", Assert.Single(status.Calls).Outcome);
        Assert.Equal(1, ComicScriptStorage.Read(fixture.Store.Project)!.Revision);
        Assert.Equal("existing storyboard", fixture.Store.Project.ComicStoryboardJson);
        Assert.Equal(1, model.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationAndDeadlineDoNotAuthorizeAnotherProviderCall(bool cancelDuringCall)
    {
        var fixture = new Fixture();
        await fixture.StartAsync();
        using var cancellation = new CancellationTokenSource();
        using var model = new Model((_, token) =>
        {
            if (cancelDuringCall)
            {
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
            }
            fixture.Clock.Advance(ComicPreparationCheckpoint.StageDuration);
            return Task.FromResult(Reply("{invalid first attempt"));
        });
        await fixture.Worker(model).ProcessAsync(fixture.Message, cancellation.Token);
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        var status = (await fixture.ReadAsync()).Creator!;
        Assert.Equal(cancelDuringCall ? ComicPreparationState.Unknown : ComicPreparationState.Expired, status.State);
        Assert.Equal(cancelDuringCall ? "worker-cancelled" : "deadline", status.Reason);
        Assert.Equal(1, model.Calls);
        Assert.Equal(1, status.ReservedCalls);
        Assert.Null(status.Proposal);
    }

    [Fact]
    public async Task SameDeadlineAndBoundedReservationsSurviveQueueFailuresAndCreatorRepair()
    {
        var fixture = new Fixture();
        fixture.Sender.ThrowOnSend = true;
        var first = (await fixture.StartAsync())!;
        var second = (await fixture.Api.RetryDispatchAsync(Owner, fixture.Id, first.Id, default))!;
        var third = (await fixture.Api.RetryDispatchAsync(Owner, fixture.Id, first.Id, default))!;
        Assert.Equal(first.Deadline, third.Deadline);
        Assert.Equal(2, second.DispatchAttempts);
        Assert.Equal(3, third.DispatchAttempts);
        Assert.Null(third.RetryDispatchAt);
        await Assert.ThrowsAsync<ComicPreparationConflictException>(() =>
            fixture.Api.RetryDispatchAsync(Owner, fixture.Id, first.Id, default));

        // The broker may have accepted the first send despite reporting a timeout.
        var firstMessage = fixture.Sender.Messages[0].Body.ToObjectFromJson<ComicPreparationMessage>()!;
        using var model = new Model((number, _) =>
        {
            Assert.Equal(number, ComicPreparationCheckpoint.Read(fixture.Store.Project).Creator!.Calls.Length);
            return Task.FromResult(Reply(number == 1 ? "{needs repair" : ValidProposal, new { total_tokens = number }));
        });
        await fixture.Worker(model).ProcessAsync(firstMessage, default);
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        Assert.Equal(2, model.Calls);
        Assert.Equal(new long?[] { 1, 2 }, (await fixture.ReadAsync()).Creator!.Calls.Select(call => call.TotalTokens));
        Assert.Equal(first.Deadline, (await fixture.ReadAsync()).Creator!.Deadline);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdvisoryReviewIsAnIndependentExplicitStageForASavedScript(bool success)
    {
        var fixture = new Fixture();
        fixture.Store.SaveScript(1);
        await fixture.Api.StartCreatorAsync(Owner, fixture.Id, fixture.Request with { Revision = 1 }, default);
        var creatorMessage = fixture.Message;
        var review = (await fixture.Api.StartReviewAsync(Owner, fixture.Id, 1, 1, "  Deliberate silence. ", default))!;
        var reviewMessage = fixture.Message;
        Assert.NotEqual(creatorMessage.StageId, review.Id);
        var script = fixture.Store.Project.ComicScriptJson;
        using var model = new Model((number, _) => Task.FromResult(number == 1
            ? success ? Reply("""{"findings":[]}""") : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            { Content = JsonContent.Create(new { error = new { message = "Synthetic provider failure" } }) }
            : Reply(ValidProposal)));
        await fixture.Worker(model).ProcessAsync(reviewMessage, default);
        await fixture.Worker(model).ProcessAsync(reviewMessage, default);
        await fixture.Worker(model).ProcessAsync(creatorMessage, default);
        var status = await fixture.ReadAsync();
        Assert.Equal(ComicPreparationState.Completed, status.Creator!.State);
        Assert.Equal(success ? ComicPreparationState.Completed : ComicPreparationState.Failed, status.Review!.State);
        Assert.Equal(success ? "Deliberate silence." : null, status.Review.Review?.IntentionalExceptions);
        Assert.Equal(script, fixture.Store.Project.ComicScriptJson);
        Assert.Equal("existing storyboard", fixture.Store.Project.ComicStoryboardJson);
        Assert.Null(fixture.Store.Project.ComicScriptReviewsJson);
        Assert.Equal(2, model.Calls);
        Assert.Equal(2, fixture.Sender.Messages.Count);
        fixture.Store.SaveScript(2);
        Assert.Equal(ComicPreparationState.Stale, (await fixture.ReadAsync()).Review!.State);
        Assert.Null((await fixture.ReadAsync()).Review!.Review);
    }

    private sealed class Fixture
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Sender Sender { get; } = new();
        public Clock Clock { get; } = new();
        public Store Store { get; }
        public ComicPreparationService Api { get; }
        public ComicScriptProposalRequest Request { get; } = new(1, 0,
            new() { Idea = "A harbor loses power.", Format = ComicScriptFormat.Strip, TargetPanelCount = 3 }, []);
        public ComicPreparationMessage Message => Sender.Messages[^1].Body.ToObjectFromJson<ComicPreparationMessage>()!;
        public Fixture(bool pristine = false)
        {
            Store = new Store(new ProjectDocument { Id = Id.ToString("D"), OwnerId = Owner,
                ComicStoryboardJson = pristine ? null : "existing storyboard", ETag = "0" });
            Api = new(Store, new ComicPreparationQueue(Sender), Clock, NullLogger<ComicPreparationService>.Instance);
        }
        public Task<ComicPreparationStageStatus?> StartAsync() => Api.StartCreatorAsync(Owner, Id, Request, default);
        public async Task<ComicPreparationStatus> ReadAsync() => (await Api.ReadAsync(Owner, Id, default))!;
        public ComicPreparationWorker Worker(Model model) =>
            new(Store, model.Creator, model.Reviewer, Clock, NullLogger<ComicPreparationWorker>.Instance);
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }

    private sealed class Store(ProjectDocument saved) : IComicPreparationStore
    {
        private readonly object gate = new();
        public ProjectDocument Project => saved;
        public int Writes { get; private set; }
        public Action<ComicPreparationCheckpoint>? BeforeWrite { get; set; }
        public Action? AfterWrite { get; set; }
        public Action? ExtraConflict { get; set; }
        public Task<ProjectDocument?> FindAsync(string ownerId, Guid projectId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            lock (gate)
                return Task.FromResult(saved.OwnerId == ownerId && saved.Id == projectId.ToString("D")
                    ? JsonSerializer.Deserialize<ProjectDocument>(JsonSerializer.Serialize(saved)) : null);
        }
        public Task<bool> TrySaveAsync(ProjectDocument project, ComicPreparationCheckpoint checkpoint, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            lock (gate)
            {
                var conflict = ExtraConflict;
                ExtraConflict = null;
                conflict?.Invoke();
                if (project.ETag != saved.ETag)
                    return Task.FromResult(false);
                BeforeWrite?.Invoke(checkpoint);
                saved = JsonSerializer.Deserialize<ProjectDocument>(JsonSerializer.Serialize(project))!;
                saved.ComicPreparationJson = JsonSerializer.Serialize(checkpoint, JsonSerializerOptions.Web);
                saved.ETag = (++Writes).ToString();
                AfterWrite?.Invoke();
                return Task.FromResult(true);
            }
        }
        public void SaveScript(int revision)
        {
            lock (gate)
            {
                saved.ComicScriptJson = ComicScriptStorage.Serialize(new ComicScriptDraft
                {
                    Revision = revision,
                    Brief = new() { Idea = "A harbor loses power.", Format = ComicScriptFormat.Strip, TargetPanelCount = 3 },
                    Scenes = [new() { Id = Guid.NewGuid(), Order = 1, Panels =
                        Enumerable.Range(1, 3).Select(order => new ComicScriptPanel { Id = Guid.NewGuid(), Order = order }).ToList() }]
                });
                saved.ETag = (++Writes).ToString();
            }
        }
    }

    private sealed class Sender : ServiceBusSender
    {
        public List<ServiceBusMessage> Messages { get; } = [];
        public bool ThrowOnSend { get; set; }
        public override Task SendMessageAsync(ServiceBusMessage message, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Messages.Add(message);
            return ThrowOnSend ? Task.FromException(new TimeoutException("Broker acknowledgment was lost.")) : Task.CompletedTask;
        }
    }

    private static readonly string ValidProposal = JsonSerializer.Serialize(new
    {
        proposals = new[]
        {
            new { storyPromise = "Restore the harbor beacon.", ending = "The lamps turn on.",
                scenes = new[] { new { panels = Enumerable.Range(1, 3).Select(number => new
                {
                    depictedInstant = $"Pier {number}", visibleAction = "A keeper repairs the signal.",
                    readerTakeaway = "The harbor is closer to safety.", characters = Array.Empty<object>(), dialogue = Array.Empty<object>()
                }) } } }
        }
    });

    private static HttpResponseMessage Reply(string content, object? usage = null) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            id = "test", @object = "chat.completion", created = 1, model = "test-model", usage,
            choices = new[] { new { index = 0, finish_reason = "stop", message = new { role = "assistant", content } } }
        })
    };

    private sealed class Model : IDisposable
    {
        private readonly HttpClient http;
        public int Calls { get; private set; }
        public ComicScriptCreator Creator { get; }
        public ComicScriptReviewer Reviewer { get; }
        public Model(Func<int, CancellationToken, Task<HttpResponseMessage>> respond)
        {
            http = new HttpClient(new Handler((request, token) =>
            {
                Assert.EndsWith("/chat/completions", request.RequestUri!.AbsolutePath);
                return respond(++Calls, token);
            }));
            var client = new OpenAIClient(new ApiKeyCredential("unused-test-value"), new OpenAIClientOptions
            {
                Endpoint = new Uri("https://model.test/openai/v1/"), Transport = new HttpClientPipelineTransport(http),
                RetryPolicy = new ClientRetryPolicy(0)
            }).GetChatClient("test-model");
            Creator = new(client, "test-model");
            Reviewer = new(client, "test-model");
        }
        public void Dispose() => http.Dispose();
        private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> call) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                call(request, cancellationToken);
        }
    }
}
