using System.ClientModel;
using System.Text.Json;
using Azure;
using Azure.Messaging.ServiceBus;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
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
            new() { Id = "linked", Name = "Linked", References = [new() { Id = "photo" }] },
            new() { Id = "companion", Name = "Companion", References = [new() { Id = "photo" }] },
            new() { Id = "other", Name = "Other", References = [new() { Id = "unlinked-photo" }] }];
        fixture.Reader.Photos["photo"] = Png(SKColors.Red);
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed, Chapters = [Chapter("chapter", ["linked", "companion"])] };
        await fixture.Service.GenerateImageAsync(fixture.Project, "chapter", default);
        var request = Assert.Single(fixture.Images.Requests);
        Assert.NotNull(request.Sheet);
        Assert.Equal("Use the reference sheet only as identity guidance for Linked, Companion. Preserve their identity and create this new scene: Author scene", request.Prompt);
        Assert.Equal([("owner-a", "photo")], fixture.Reader.Reads);
        Assert.True(Assert.Single(fixture.Reader.Streams).Disposed);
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
    public async Task DeletedCharacterDoesNotSilentlyDropIdentityOrAbortOtherChapters()
    {
        var fixture = new Fixture();
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("failed", ["deleted"]), Chapter("success")] };
        await fixture.Service.GenerateRemainingImagesAsync(fixture.Project, default);
        Assert.Equal(GenerationStatus.Failed, fixture.Project.BookPlan.Chapters[0].ImageStatus);
        Assert.Equal(GenerationStatus.Completed, fixture.Project.BookPlan.Chapters[1].ImageStatus);
        Assert.Single(fixture.Images.Requests);
    }

    private static BookChapter Chapter(string id, List<string>? characters = null) => new()
    {
        Id = id, Number = 1, Title = "Title", Summary = "Summary", CharacterEvents = "Events", Continuity = "Notes",
        ImagePrompt = "Author scene", CharacterIds = characters ?? []
    };

    private sealed class Fixture
    {
        public ProjectDocument Project { get; } = new()
            { Id = Guid.NewGuid().ToString("D"), OwnerId = "owner-a", Type = ProjectType.Book, SourceIdea = "Synthetic idea" };
        public Saves Saves { get; } = new();
        public Queue Queue { get; } = new();
        public Images Images { get; } = new();
        public Reader Reader { get; } = new();
        public BookService Service { get; }
        public Fixture()
        {
            var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
                .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "unused")
                .AddInterceptors(Saves).Options);
            db.Attach(Project);
            var options = Options.Create(new FoundryOptions { PromptModel = "test", ImageModel = "test",
                MaxParallelImages = 2, ImageRetryCount = 0 });
            Service = new(new OpenAIClient(new ApiKeyCredential("unused-test-value")), options, db, Images,
                new Blobs(), new BookPlanGenerationQueue(Queue), new ImageGenerationCoordinator(options.Value),
                Reader, new ImageComposer(options), NullLogger<BookService>.Instance);
        }
    }

    private sealed class Saves : SaveChangesInterceptor
    {
        public List<ProjectDocument> Writes { get; } = [];
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data,
            InterceptionResult<int> result, CancellationToken token = default)
        {
            Writes.Add(JsonSerializer.Deserialize<ProjectDocument>(
                JsonSerializer.Serialize(((MaiImageGeneratorDbContext)data.Context!).Projects.Local.Single()))!);
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
        }
    }

    private sealed class Queue : ServiceBusSender
    {
        public List<ServiceBusMessage> Messages { get; } = [];
        public bool Fail { get; set; }
        public override Task SendMessageAsync(ServiceBusMessage message, CancellationToken token = default)
        {
            if (Fail) throw new InvalidOperationException("Synthetic queue failure");
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class Reader : IReferenceReader
    {
        public Dictionary<string, byte[]> Photos { get; } = [];
        public List<(string Owner, string Reference)> Reads { get; } = [];
        public List<PhotoStream> Streams { get; } = [];
        public Task<Stream?> OpenReadAsync(string ownerId, string referenceId, CancellationToken token)
        {
            Reads.Add((ownerId, referenceId));
            if (!Photos.TryGetValue(referenceId, out var bytes))
                return Task.FromResult<Stream?>(null);
            var stream = new PhotoStream(bytes);
            Streams.Add(stream);
            return Task.FromResult<Stream?>(stream);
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
        public Task<byte[]> GenerateAsync(string prompt, byte[]? sheet, CancellationToken token, AiGenerationTrace? trace = null)
        {
            lock (Requests) Requests.Add((prompt, sheet));
            return Task.FromResult(Png(SKColors.Green));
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
