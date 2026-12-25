using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json;
using Azure;
using Azure.Messaging.ServiceBus;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Jobs.BookPlanGeneration.Services;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenAI;
using SkiaSharp;

namespace MaiImageGenerator.Tests;

public sealed class BookKickoffServiceTests
{
    [Fact]
    public async Task RejectsNonPristineKickoffAndDeduplicatesPendingWithoutWriting()
    {
        var fixture = new Fixture();
        fixture.Project.BookPlan = new() { Chapters = [Chapter("saved")] };
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true));
        Assert.Empty(fixture.Saves.Writes);
        Assert.Empty(fixture.Queue.Messages);
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Pending, GenerationRequestId = "existing" };
        var pending = await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        Assert.True(pending.IsGenerating);
        Assert.Empty(fixture.Saves.Writes);
        Assert.Empty(fixture.Queue.Messages);
    }

    [Fact]
    public async Task QueuesOneSmallKickoffAndQueueFailureIsRecoverable()
    {
        var fixture = new Fixture();
        await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        var message = Assert.Single(fixture.Queue.Messages).Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!;
        Assert.True(message.Kickoff);
        Assert.Equal(fixture.Project.BookPlan!.GenerationRequestId, message.RequestId);
        Assert.DoesNotContain(fixture.Project.SourceIdea!, JsonSerializer.Serialize(message));
        Assert.Single(fixture.Saves.Writes);
        var failed = new Fixture();
        failed.Queue.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failed.Service.GeneratePlanAsync(failed.Project, 1, default, kickoff: true));
        Assert.Equal("queue-failed", failed.Project.BookPlan!.ErrorCode);
        Assert.Equal(GenerationStatus.Failed, failed.Project.BookPlan.Status);
        Assert.Empty(failed.Project.BookPlan.Chapters);
    }

    [Fact]
    public async Task PendingKickoffCanResendOriginalRequestAfterApiProcessLoss()
    {
        var fixture = new Fixture();
        fixture.Saves.LoseProcessAfterNextWrite = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.GeneratePlanAsync(fixture.Project, 13, default, kickoff: true));
        Assert.Single(fixture.Saves.Writes);
        var reloaded = fixture.Saves.Read();
        var plan = Assert.IsType<BookPlan>(reloaded.BookPlan);
        Assert.Equal(GenerationStatus.Pending, plan.Status);
        Assert.Empty(fixture.Queue.Messages);
        plan.KickoffRequestedAt = DateTimeOffset.UnixEpoch;
        var resend = new Fixture(reloaded, fixture.Saves, fixture.Queue);
        Assert.True(resend.Service.GetPlan(reloaded).CanResendKickoff);

        await resend.Service.GeneratePlanAsync(reloaded, 8, default, kickoff: true);
        Assert.Empty(fixture.Queue.Messages);
        fixture.Queue.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            resend.Service.ResendKickoffAsync(reloaded, default));
        Assert.Equal(GenerationStatus.Pending, plan.Status);
        Assert.Equal(2, fixture.Saves.Writes.Count);
        Assert.False(resend.Service.GetPlan(reloaded).CanResendKickoff);
        reloaded = fixture.Saves.Read();
        plan = reloaded.BookPlan!;
        plan.KickoffRequestedAt = DateTimeOffset.UnixEpoch;
        var retry = new Fixture(reloaded, fixture.Saves, fixture.Queue);
        fixture.Queue.Fail = false;
        await retry.Service.ResendKickoffAsync(reloaded, default);

        var delivery = Assert.Single(fixture.Queue.Messages);
        var message = delivery.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!;
        Assert.Equal(13, message.ChapterCount);
        Assert.Equal(plan.GenerationRequestId, message.RequestId);
        Assert.NotEqual(message.RequestId, delivery.MessageId);
        Assert.Equal(plan.KickoffDispatchId, delivery.MessageId);
        Assert.Equal(3, fixture.Saves.Writes.Count);
        plan.Status = GenerationStatus.Failed;
        await retry.Service.ResendKickoffAsync(reloaded, default);
        Assert.Single(fixture.Queue.Messages);
        Assert.Equal(3, fixture.Saves.Writes.Count);
    }

    [Fact]
    public async Task FailedKickoffKeepsOriginalCountInReloadResponse()
    {
        var fixture = new Fixture();
        fixture.Queue.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.GeneratePlanAsync(fixture.Project, 13, default, kickoff: true));

        var response = JsonSerializer.SerializeToElement(fixture.Service.GetPlan(fixture.Saves.Writes[^1]),
            JsonSerializerOptions.Web);
        Assert.True(response.TryGetProperty("requestedChapterCount", out var count));
        Assert.Equal(13, count.GetInt32());
    }

    [Fact]
    public async Task DeadLetteredSendCanBeResentInsideBrokerDedupWindowAndReservesOneModelCall()
    {
        var fixture = new Fixture();
        await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        var original = Assert.Single(fixture.Queue.Messages);
        fixture.Queue.DeadLetter(original);
        var pending = fixture.Saves.Read();
        pending.BookPlan!.KickoffRequestedAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        var resend = new Fixture(pending, fixture.Saves, fixture.Queue);

        await resend.Service.ResendKickoffAsync(resend.Project, default);

        Assert.Equal(2, fixture.Queue.Messages.Count);
        var delivery = Assert.Single(fixture.Queue.Available);
        Assert.NotEqual(original.MessageId, delivery.MessageId);
        Assert.Equal(fixture.Saves.Read().BookPlan!.KickoffDispatchId, delivery.MessageId);
        var request = original.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!;
        Assert.Equal(request.RequestId, delivery.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!.RequestId);
        await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        Assert.Equal(2, fixture.Queue.Messages.Count);

        var model = new KickoffModel();
        var worker = CreateWorker(fixture.Saves, model);
        await worker.ProcessAsync(delivery.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!, default);
        await worker.ProcessAsync(request, default);
        Assert.Equal(1, model.Calls);
        Assert.Equal(GenerationStatus.Completed, fixture.Saves.Read().BookPlan!.Status);
        Assert.Single(fixture.Saves.Writes, project => project.BookPlan!.Status == GenerationStatus.Processing);
        Assert.Single(fixture.Saves.Writes, project => project.BookPlan!.KickoffAppliedAt is not null);
    }

    [Fact]
    public async Task StaleConcurrentResendCannotEnqueueOrOverwriteNewerAttempt()
    {
        var fixture = new Fixture();
        await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        var first = fixture.Saves.Read();
        var second = fixture.Saves.Read();
        first.BookPlan!.KickoffRequestedAt = DateTimeOffset.UnixEpoch;
        second.BookPlan!.KickoffRequestedAt = DateTimeOffset.UnixEpoch;
        var winner = new Fixture(first, fixture.Saves, fixture.Queue);
        var stale = new Fixture(second, fixture.Saves, fixture.Queue);
        await winner.Service.ResendKickoffAsync(first, default);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.Service.ResendKickoffAsync(second, default));

        Assert.Equal(2, fixture.Queue.Messages.Count);
        Assert.Equal(2, fixture.Saves.Writes.Count);
        Assert.Equal(first.BookPlan.KickoffDispatchId, fixture.Saves.Read().BookPlan!.KickoffDispatchId);
        Assert.Equal(first.BookPlan.KickoffDispatchId, fixture.Queue.Messages[1].MessageId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OlderBlockedSendFailureCannotCancelPersistedResend(bool resendFails)
    {
        var fixture = new Fixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Queue.BeforeSend = async (_, token) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            throw new InvalidOperationException("Synthetic delayed original send failure");
        };
        var original = fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var pending = fixture.Saves.Read();
            pending.BookPlan!.KickoffRequestedAt = DateTimeOffset.UtcNow.AddMinutes(-2);
            var resend = new Fixture(pending, fixture.Saves, fixture.Queue);
            fixture.Queue.BeforeSend = null;
            fixture.Queue.Fail = resendFails;
            if (resendFails)
                await Assert.ThrowsAsync<InvalidOperationException>(() => resend.Service.ResendKickoffAsync(resend.Project, default));
            else
                await resend.Service.ResendKickoffAsync(resend.Project, default);
        }
        finally
        {
            release.TrySetResult();
            await Assert.ThrowsAsync<InvalidOperationException>(() => original);
        }

        var current = fixture.Saves.Read();
        Assert.Equal(GenerationStatus.Pending, current.BookPlan!.Status);
        Assert.Null(current.BookPlan.ErrorCode);
        Assert.Equal(2, fixture.Saves.Writes.Count);
        Assert.NotEqual(fixture.Saves.Writes[0].ETag, current.ETag);
        Assert.Equal(fixture.Saves.Writes[0].BookPlan!.GenerationRequestId, current.BookPlan.GenerationRequestId);
        if (resendFails)
        {
            Assert.Empty(fixture.Queue.Available);
            current.BookPlan.KickoffRequestedAt = DateTimeOffset.UtcNow.AddMinutes(-2);
            var retry = new Fixture(current, fixture.Saves, fixture.Queue);
            fixture.Queue.Fail = false;
            Assert.True(retry.Service.GetPlan(current).CanResendKickoff);
            await retry.Service.ResendKickoffAsync(retry.Project, default);
        }
        var model = new KickoffModel();
        await CreateWorker(fixture.Saves, model).ProcessAsync(
            Assert.Single(fixture.Queue.Available).Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!, default);
        Assert.Equal(1, model.Calls);
        Assert.Equal(GenerationStatus.Completed, fixture.Saves.Read().BookPlan!.Status);
    }

    [Fact]
    public async Task OldProcessingReservationIsReportedWithoutStartingAnotherCallThroughOrdinaryRoutes()
    {
        var fixture = new Fixture();
        fixture.Project.BookPlan = new()
        {
            Kickoff = true, Status = GenerationStatus.Processing, GenerationRequestId = "request-id",
            Traces = [new() { Operation = "book-kickoff", RunId = "request-id", Status = "reserved",
                StartedAt = DateTimeOffset.UnixEpoch }]
        };

        var status = await fixture.Service.GeneratePlanAsync(fixture.Project, 13, default, kickoff: true);
        Assert.True(status.IsGenerating);
        Assert.True(status.KickoffOutcomeUnconfirmed);
        Assert.False(status.CanResendKickoff);
        await fixture.Service.GeneratePlanAsync(fixture.Project, 13, default);
        await fixture.Service.ResendKickoffAsync(fixture.Project, default);
        Assert.Empty(fixture.Queue.Messages);
        Assert.Empty(fixture.Saves.Writes);
    }

    [Fact]
    public async Task UnconfirmedRetryRequiresConfirmationForCurrentPristineRequestAndPreservesItsCount()
    {
        var fixture = new Fixture();
        var previous = Guid.NewGuid().ToString("N");
        var trace = new AiGenerationTrace { Operation = "book-kickoff", RunId = previous, Status = "reserved",
            StartedAt = DateTimeOffset.UtcNow };
        fixture.Project.BookPlan = new()
        {
            Kickoff = true, Status = GenerationStatus.Processing, GenerationRequestId = previous,
            RequestedChapterCount = 13, Traces = [trace]
        };
        var service = fixture.Service;
        var project = fixture.Project;
        var confirmed = new RetryUnconfirmedBookKickoffRequest(previous, Confirmed: true);
        Assert.Null(service.GetPlan(project).RetriableKickoffRequestId);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.RetryUnconfirmedKickoffAsync(project, confirmed, default));
        trace.StartedAt = DateTimeOffset.UnixEpoch;
        Assert.Equal(previous, service.GetPlan(project).RetriableKickoffRequestId);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RetryUnconfirmedKickoffAsync(project, confirmed with { Confirmed = false }, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            service.RetryUnconfirmedKickoffAsync(project, confirmed with { RequestId = Guid.NewGuid().ToString("N") }, default));
        project.BookPlan.Chapters.Add(Chapter("author-work"));
        Assert.Null(service.GetPlan(project).RetriableKickoffRequestId);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.RetryUnconfirmedKickoffAsync(project, confirmed, default));
        Assert.Single(project.BookPlan.Chapters);
        Assert.Empty(fixture.Queue.Messages);
        Assert.Empty(fixture.Saves.Writes);
        project.BookPlan.Chapters.Clear();

        var result = await service.RetryUnconfirmedKickoffAsync(project, confirmed, default);

        Assert.Equal(GenerationStatus.Pending, result.Status);
        Assert.Equal(13, result.RequestedChapterCount);
        Assert.Null(result.RetriableKickoffRequestId);
        var delivery = Assert.Single(fixture.Queue.Messages);
        var message = delivery.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!;
        Assert.NotEqual(previous, message.RequestId);
        Assert.Equal(message.RequestId, delivery.MessageId);
        Assert.Equal(message.RequestId, Assert.Single(fixture.Saves.Writes).BookPlan!.GenerationRequestId);
        Assert.Equal(13, message.ChapterCount);
        Assert.Equal(previous, Assert.Single(project.BookPlan.Traces).RunId);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.RetryUnconfirmedKickoffAsync(project, confirmed, default));
        Assert.Single(fixture.Queue.Messages);
    }

    [Fact]
    public async Task SavingOmittedLinksPreservesThemAndExplicitLinksReplaceOrClear()
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [new() { Id = "first", Name = "First" }, new() { Id = "second", Name = "Second" }];
        fixture.Project.BookPlan = new() { Chapters = [Chapter("chapter", ["first"])] };
        var request = new BookChapterRequest("chapter", 1, "Title", "Summary", "Events", "Notes", null, "Author scene");
        await fixture.Service.UpdatePlanAsync(fixture.Project, new([request]), default);
        Assert.Equal(["first"], fixture.Project.BookPlan.Chapters[0].CharacterIds);
        await fixture.Service.UpdatePlanAsync(fixture.Project, new([request with { CharacterIds = ["second"] }]), default);
        Assert.Equal(["second"], fixture.Project.BookPlan.Chapters[0].CharacterIds);
        var writes = fixture.Saves.Writes.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Service.UpdatePlanAsync(fixture.Project,
            new([request with { CharacterIds = ["foreign"] }]), default));
        Assert.Equal(writes, fixture.Saves.Writes.Count);
        Assert.Equal(["second"], fixture.Project.BookPlan.Chapters[0].CharacterIds);
        await fixture.Service.UpdatePlanAsync(fixture.Project, new([request with { CharacterIds = [] }]), default);
        Assert.Empty(fixture.Project.BookPlan.Chapters[0].CharacterIds);
    }

    [Fact]
    public async Task IllustratesWithLinkedPhotosOnlyWithoutChangingStoredScene()
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [
            new() { Id = "linked", Name = "Linked", References = [new() { Id = "red" }, new() { Id = "blue" }] },
            new() { Id = "companion", Name = "Companion", References = [new() { Id = "red" }, new() { Id = "green" }] },
            new() { Id = "no-photo", Name = "No photo" },
            new() { Id = "other", Name = "Other", References = [new() { Id = "unlinked-photo" }] }];
        fixture.Reader.Photos["red"] = Png(SKColors.Red);
        fixture.Reader.Photos["blue"] = Png(SKColors.Blue);
        fixture.Reader.Photos["green"] = Png(SKColors.Green);
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("chapter", ["linked", "companion", "no-photo"])] };
        await fixture.Service.GenerateImageAsync(fixture.Project, "chapter", default);
        var request = Assert.Single(fixture.Images.Requests);
        Assert.NotNull(request.Sheet);
        using var sheet = SKBitmap.Decode(request.Sheet);
        Assert.Equal(SKColors.Red, sheet.GetPixel(sheet.Width / 4, sheet.Height / 4));
        Assert.Equal(SKColors.Blue, sheet.GetPixel(sheet.Width * 3 / 4, sheet.Height / 4));
        Assert.Equal(SKColors.Green, sheet.GetPixel(sheet.Width / 4, sheet.Height * 3 / 4));
        Assert.Contains("row 1, column 1: [\"Linked\",\"Companion\"]", request.Prompt);
        Assert.Contains("row 1, column 2: [\"Linked\"]", request.Prompt);
        Assert.Contains("row 2, column 1: [\"Companion\"]", request.Prompt);
        Assert.DoesNotContain("No photo", request.Prompt);
        Assert.Equal([("owner-a", "red"), ("owner-a", "blue"), ("owner-a", "green")], fixture.Reader.Reads);
        Assert.All(fixture.Reader.Streams, stream => Assert.True(stream.Disposed));
        Assert.Equal("Author scene", fixture.Project.BookPlan.Chapters[0].ImagePrompt);
        Assert.Equal(GenerationStatus.Completed, fixture.Project.BookPlan.Chapters[0].ImageStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoLinksOrNoPhotosRetainsNullSheetAndOriginalPrompt(bool links)
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [new() { Id = "linked", Name = "Linked" }];
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("chapter", links ? ["linked"] : [])] };
        await fixture.Service.GenerateImageAsync(fixture.Project, "chapter", default);
        var request = Assert.Single(fixture.Images.Requests);
        Assert.Null(request.Sheet);
        Assert.Equal("Author scene", request.Prompt);
        Assert.Empty(fixture.Reader.Reads);
    }

    [Fact]
    public async Task MissingPhotoFailsOnlyItsChapterAndDisposesAlreadyOpenedStreams()
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [new() { Id = "linked", Name = "Linked",
            References = [new() { Id = "available" }, new() { Id = "missing" }] }];
        fixture.Reader.Photos["available"] = Png(SKColors.Blue);
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("failed", ["linked"]), Chapter("success")] };
        await fixture.Service.GenerateRemainingImagesAsync(fixture.Project, default);
        Assert.Equal(GenerationStatus.Failed, fixture.Project.BookPlan.Chapters[0].ImageStatus);
        Assert.NotNull(fixture.Project.BookPlan.Chapters[0].ImageError);
        Assert.Equal(GenerationStatus.Completed, fixture.Project.BookPlan.Chapters[1].ImageStatus);
        Assert.Single(fixture.Images.Requests);
        Assert.All(fixture.Reader.Streams, stream => Assert.True(stream.Disposed));
        Assert.Null(fixture.Project.BookPlan.ImageGenerationRequestId);
    }

    [Fact]
    public async Task ParallelProviderWorkDoesNotOverlapReferenceDbReadWithCheckpoint()
    {
        var fixture = new Fixture();
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var overlap = false;
        fixture.Saves.OnSave = () => overlap |= fixture.Reader.IsReading;
        fixture.Reader.BeforeRead = async token =>
        {
            reading.SetResult();
            await Task.Delay(TimeSpan.FromMilliseconds(300), token);
        };
        fixture.Images.BeforeGenerate = token => reading.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        fixture.Reader.Photos["photo"] = Png(SKColors.Blue);
        fixture.Project.Characters = [new() { Id = "linked", Name = "Linked",
            References = [new() { Id = "photo" }] }];
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("unlinked"), Chapter("linked", ["linked"])] };

        await fixture.Service.GenerateRemainingImagesAsync(fixture.Project, default);

        Assert.Equal(2, fixture.Images.Requests.Count);
        Assert.False(overlap);
        Assert.All(fixture.Project.BookPlan.Chapters, chapter => Assert.Equal(GenerationStatus.Completed, chapter.ImageStatus));
    }

    [Fact]
    public async Task DeletingCharacterUnlinksChaptersWithoutDiscardingProseOrPreventingSaveAndIllustration()
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [new() { Id = "deleted", Name = "Removed" }, new() { Id = "kept", Name = "Kept" }];
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("chapter", ["deleted", "kept"])] };
        fixture.Project.BookPlan.Chapters[0].Prose = "Preserved prose";
        Assert.True(await fixture.Projects.DeleteCharacterAsync(fixture.Project, "deleted", default));
        var saved = Assert.Single(fixture.Saves.Writes).BookPlan!.Chapters.Single();
        Assert.Equal(["kept"], saved.CharacterIds);
        Assert.Equal("Preserved prose", saved.Prose);
        await fixture.Service.UpdatePlanAsync(fixture.Project, new([
            new("chapter", 1, "Title", "Summary", "Events", "Notes", saved.Prose, saved.ImagePrompt, saved.CharacterIds)
        ]), default);
        await fixture.Service.GenerateImageAsync(fixture.Project, "chapter", default);
        Assert.Equal(GenerationStatus.Completed, fixture.Project.BookPlan.Chapters.Single().ImageStatus);
        Assert.Null(Assert.Single(fixture.Images.Requests).Sheet);
    }

    private static BookChapter Chapter(string id, List<string>? characters = null) => new()
    {
        Id = id, Number = 1, Title = "Title", Summary = "Summary", CharacterEvents = "Events", Continuity = "Notes",
        ImagePrompt = "Author scene", CharacterIds = characters ?? []
    };

    private sealed class Fixture
    {
        public ProjectDocument Project { get; }
        public Saves Saves { get; }
        public Queue Queue { get; }
        public Images Images { get; } = new();
        public Reader Reader { get; } = new();
        public BookService Service { get; }
        public ProjectService Projects { get; }
        public Fixture(ProjectDocument? project = null, Saves? saves = null, Queue? queue = null)
        {
            Project = project ?? new()
                { Id = Guid.NewGuid().ToString("D"), OwnerId = "owner-a", Type = ProjectType.Book, SourceIdea = "Synthetic idea" };
            Saves = saves ?? new();
            Queue = queue ?? new();
            var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
                .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "unused")
                .AddInterceptors(Saves).Options);
            db.Attach(Project);
            Projects = new(db, new ScaffoldTraceStore(new Blobs(), NullLogger<ScaffoldTraceStore>.Instance));
            var options = Options.Create(new FoundryOptions { PromptModel = "test", ImageModel = "test",
                MaxParallelImages = 2, ImageRetryCount = 0 });
            Service = new(new OpenAIClient(new ApiKeyCredential("unused-test-value")), options, db, Images,
                new Blobs(), new BookPlanGenerationQueue(Queue), new ImageGenerationCoordinator(options.Value),
                Reader, new ImageComposer(options), NullLogger<BookService>.Instance);
        }
    }

    private sealed class Saves : SaveChangesInterceptor, IBookPlanGenerationStore
    {
        private ProjectDocument? committed;
        public List<ProjectDocument> Writes { get; } = [];
        public bool LoseProcessAfterNextWrite { get; set; }
        public Action? OnSave { get; set; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data,
            InterceptionResult<int> result, CancellationToken token = default)
        {
            OnSave?.Invoke();
            var project = ((MaiImageGeneratorDbContext)data.Context!).Projects.Local.Single();
            if (!Commit(project))
                throw new DbUpdateConcurrencyException("Synthetic stale project ETag");
            if (LoseProcessAfterNextWrite)
            {
                LoseProcessAfterNextWrite = false;
                throw new InvalidOperationException("Synthetic process loss after committed Pending");
            }
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
        }
        public ProjectDocument Read() => Clone(committed ?? throw new InvalidOperationException("No committed project"));
        public Task<ProjectDocument?> FindAsync(string ownerId, string projectId, CancellationToken token) =>
            Task.FromResult(committed is not null && committed.OwnerId == ownerId && committed.Id == projectId
                ? Read() : null);
        public Task<bool> TrySaveAsync(ProjectDocument project, CancellationToken token) => Task.FromResult(Commit(project));
        private bool Commit(ProjectDocument project)
        {
            if (committed is not null && project.ETag != committed.ETag)
                return false;
            project.ETag = Guid.NewGuid().ToString("N");
            committed = Clone(project);
            Writes.Add(Clone(project));
            return true;
        }
        private static ProjectDocument Clone(ProjectDocument project) =>
            JsonSerializer.Deserialize<ProjectDocument>(JsonSerializer.Serialize(project))!;
    }

    private sealed class Queue : ServiceBusSender
    {
        public List<ServiceBusMessage> Messages { get; } = [];
        public List<ServiceBusMessage> Available { get; } = [];
        private readonly HashSet<string> seen = new(StringComparer.Ordinal);
        public Func<ServiceBusMessage, CancellationToken, Task>? BeforeSend { get; set; }
        public bool Fail { get; set; }
        public override async Task SendMessageAsync(ServiceBusMessage message, CancellationToken token = default)
        {
            if (BeforeSend is not null)
                await BeforeSend(message, token);
            if (Fail) throw new InvalidOperationException("Synthetic queue failure");
            Messages.Add(message);
            // No test advances beyond the configured ten-minute broker history window.
            if (seen.Add(message.MessageId))
                Available.Add(message);
        }
        public void DeadLetter(ServiceBusMessage message) => Available.Remove(message);
    }

    private static BookPlanGenerationService CreateWorker(Saves store, KickoffModel model)
    {
        var client = new OpenAIClient(new ApiKeyCredential("unused-test-value"), new OpenAIClientOptions
        {
            Endpoint = new Uri("https://example.test/openai/v1/"),
            Transport = new HttpClientPipelineTransport(new HttpClient(model)), RetryPolicy = new ClientRetryPolicy(0)
        });
        var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "unused").Options);
        return new(client, Options.Create(new FoundryOptions { PromptModel = "test" }), db,
            NullLogger<BookPlanGenerationService>.Instance, store, client);
    }

    private sealed class KickoffModel : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    id = "synthetic", @object = "chat.completion", created = 1, model = "test",
                    choices = new[] { new { index = 0, message = new { role = "assistant",
                        content = """{"cast":[],"chapters":[{"title":"Arrival","summary":"A visitor arrives.","characterEvents":"Trust the keeper.","continuity":"Keep the beacon lit.","characters":[]}]}""" },
                        finish_reason = "stop" } }
                }), System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class Reader : IReferenceReader
    {
        public Dictionary<string, byte[]> Photos { get; } = [];
        public List<(string Owner, string Reference)> Reads { get; } = [];
        public List<PhotoStream> Streams { get; } = [];
        public Func<CancellationToken, Task>? BeforeRead { get; set; }
        public bool IsReading { get; private set; }
        public async Task<Stream?> OpenReadAsync(string ownerId, string referenceId, CancellationToken token)
        {
            if (BeforeRead is not null)
            {
                IsReading = true;
                try { await BeforeRead(token); }
                finally { IsReading = false; }
            }
            Reads.Add((ownerId, referenceId));
            if (!Photos.TryGetValue(referenceId, out var bytes))
                return null;
            var stream = new PhotoStream(bytes);
            Streams.Add(stream);
            return stream;
        }
    }

    private sealed class PhotoStream(byte[] bytes) : MemoryStream(bytes)
    {
        public bool Disposed { get; private set; }
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }

    private sealed class Images : IImageGenerator
    {
        public List<(string Prompt, byte[]? Sheet)> Requests { get; } = [];
        public Func<CancellationToken, Task>? BeforeGenerate { get; set; }
        public async Task<byte[]> GenerateAsync(string prompt, byte[]? sheet, CancellationToken token, AiGenerationTrace? trace = null)
        {
            if (BeforeGenerate is not null)
                await BeforeGenerate(token);
            lock (Requests) Requests.Add((prompt, sheet));
            return Png(SKColors.Green);
        }
    }

    private sealed class Blobs : BlobServiceClient
    {
        public override BlobContainerClient GetBlobContainerClient(string name) => new Container();
        private sealed class Container : BlobContainerClient
        {
            public override BlobClient GetBlobClient(string name) => new Blob();
        }
        private sealed class Blob : BlobClient
        {
            public override Task<Response<BlobContentInfo>> UploadAsync(
                BinaryData content, bool overwrite, CancellationToken token = default) =>
                Task.FromResult(Response.FromValue(
                    BlobsModelFactory.BlobContentInfo(new ETag("synthetic"), DateTimeOffset.UtcNow, [], null!, null!, 0), null!));
        }
    }

    private static byte[] Png(SKColor color)
    {
        using var bitmap = new SKBitmap(2, 2);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
