using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Speech;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using Microsoft.Azure.Cosmos;

namespace MaiImageGenerator.Tests;

public sealed class NarrationApiTests
{
    private static readonly Guid ProjectId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid BoardId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private const string ChapterId = "chapter-one";
    private static string BoardRoute => $"/api/projects/{ProjectId}/boards/{BoardId}/narration";
    private static string ChapterRoute => $"/api/projects/{ProjectId}/book/chapters/{ChapterId}/narration";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Controllers_RequireAuthenticationAndReturn404ForForeignOrMissingSourcesAndUnits(bool book)
    {
        var source = new Source();
        var provider = new Synthesizer();
        var context = Context(null);
        Assert.IsType<UnauthorizedResult>((await Get(book, context, source, provider)).Result);
        Assert.IsType<UnauthorizedResult>(await Audio(book, context, source, provider, Request(source)));
        Assert.Equal(0, source.Calls);
        context = Context("other-owner");
        Assert.IsType<NotFoundResult>((await Get(book, context, source, provider)).Result);
        Assert.IsType<NotFoundResult>(await Audio(book, context, source, provider, Request(source)));
        context = Context("owner");
        source.Missing = true;
        Assert.IsType<NotFoundResult>((await Get(book, context, source, provider)).Result);
        source.Missing = false;
        Assert.IsType<NotFoundResult>(await Audio(book, context, source, provider, Request(source) with { UnitNumber = 99 }));
        Assert.Equal(0, provider.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Controllers_TranscriptWorksWhenDisabledAndGetNeverSynthesizes(bool book)
    {
        var source = new Source();
        var provider = new Synthesizer();
        var context = Context("owner");
        var response = Assert.IsType<NarrationPlanResponse>(Assert.IsType<OkObjectResult>(
            (await Get(book, context, source, provider, enabled: false)).Result).Value);
        Assert.Equal(source.Plan().Hash, response.Hash);
        Assert.Equal(source.Plan().Units[0].Text, response.Units[0].Text);
        Assert.Equal("private, no-store", context.Response.Headers.CacheControl);
        Assert.Equal(0, provider.Calls);
        AssertProblem(await Audio(book, context, source, provider, Request(source), enabled: false), 503, "narration_unavailable");
        AssertProblem(await Audio(book, context, source, provider, Request(source) with { PlanHash = "stale" }, enabled: false),
            503, "narration_unavailable");
        source.Error = new SpeechException(422, "narration_empty");
        AssertProblem(await Audio(book, context, source, provider, Request(new Source()), enabled: false), 503, "narration_unavailable");
        source.Error = null;
        Assert.Equal(0, provider.Calls);
        var speech = new SpeechController(new HttpContextAccessor { HttpContext = context }, null!, null!,
            Options.Create(new SpeechOptions { Narration = new() { Enabled = false }, Dictation = new() { Enabled = true } }));
        var capabilities = Assert.IsType<SpeechCapabilities>(Assert.IsType<OkObjectResult>(speech.Capabilities().Result).Value);
        Assert.True(capabilities.Dictation.Enabled);
        Assert.False(capabilities.Narration!.Enabled);
        Assert.Equal(new[] { "en-US", "fr-FR" }, capabilities.Narration.Locales);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Controllers_CompareEntirePlanNotUnitHashAndRejectChangesToAnotherUnit(bool book)
    {
        var source = new Source();
        var provider = new Synthesizer();
        var context = Context("owner");
        var request = Request(source);
        var unitHash = source.Plan().Units[0].Hash;
        source.Chapter.Prose += " Another word.";
        Assert.Equal(unitHash, source.Plan().Units[0].Hash);
        AssertProblem(await Audio(book, context, source, provider, request), 409, "narration_stale");
        AssertProblem(await Audio(book, context, source, provider, Request(source) with { PlanHash = unitHash }), 409, "narration_stale");
        Assert.Equal(0, provider.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Controllers_EnforceClipCapAndReturnMp3PrivatelyWithoutWriting(bool book)
    {
        var source = new Source();
        var provider = new Synthesizer();
        var context = Context("owner");
        var result = Assert.IsType<FileContentResult>(await Audio(book, context, source, provider, Request(source)));
        Assert.Equal("audio/mpeg", result.ContentType);
        Assert.Equal(NarrationSynthesisTests.Mp3, result.FileContents);
        Assert.Equal("private, no-store", context.Response.Headers.CacheControl);
        Assert.Equal(1, provider.Calls);
        var xml = System.Xml.Linq.XElement.Parse(provider.Ssml!);
        Assert.Equal(source.Plan().Units[0].Text, xml.Value);
        source.Oversized = true;
        AssertProblem(await Audio(book, context, source, provider, Request(source)), 422, "narration_too_long");
        Assert.Equal(1, provider.Calls);
    }

    [Theory]
    [InlineData(false, 429, "rate_limited")]
    [InlineData(true, 429, "rate_limited")]
    [InlineData(false, 502, "speech_auth_failed")]
    [InlineData(true, 502, "speech_auth_failed")]
    [InlineData(false, 503, "narration_unavailable")]
    [InlineData(true, 503, "narration_unavailable")]
    public async Task Controllers_MapSafeProviderErrorsAndRetryAfter(bool book, int status, string code)
    {
        var source = new Source();
        var context = Context("owner");
        var provider = new Synthesizer { Error = new(status, code, status == 429 ? TimeSpan.FromSeconds(8) : null) };
        var result = await Audio(book, context, source, provider, Request(source));
        AssertProblem(result, status, code);
        if (status == 429) Assert.Equal("8", context.Response.Headers.RetryAfter);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(Assert.IsType<ObjectResult>(result).Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Controllers_PreserveCancellationAndRejectUnsupportedLocaleAndInvalidRequests(bool book)
    {
        var source = new Source();
        var context = Context("owner");
        var provider = new Synthesizer();
        var request = Request(source);
        AssertProblem(await Audio(book, context, source, provider, request with { Locale = "de-DE" }), 400, "narration_locale_unsupported");
        AssertProblem(await Audio(book, context, source, provider, request with { Locale = "" }), 400, "narration_invalid_request");
        AssertProblem(await Audio(book, context, source, provider, request with { UnitNumber = 0 }), 400, "narration_invalid_request");
        AssertProblem(await Audio(book, context, source, provider, request with { PlanHash = null! }), 400, "narration_invalid_request");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Audio(book, context, source, provider, request, token: canceled.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Controllers_MapInvalidSavedDataWithoutLeakingText(bool book)
    {
        var source = new Source { Error = new InvalidDataException("private source text") };
        var context = Context("owner");
        AssertProblem((await Get(book, context, source, new())).Result!, 503, "narration_unavailable");
        AssertProblem(await Audio(book, context, source, new(), Request(new Source())), 503, "narration_unavailable");
        source.Error = new SpeechException(422, "narration_empty");
        AssertProblem((await Get(book, context, source, new())).Result!, 422, "narration_empty");
        source.Error = new SpeechException(422, "narration_too_long");
        AssertProblem((await Get(book, context, source, new())).Result!, 422, "narration_too_long");
    }

    [Fact]
    public async Task Routes_ShareOwnerLimiterAcrossBoardsAndChaptersButNotDictationOrOtherOwners()
    {
        var source = new Source();
        var provider = new Synthesizer();
        await using var app = await Host(source, provider, limit: 1);
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            http.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", "owner");
            using var plan = await http.GetAsync(BoardRoute + "?locale=fr-FR");
            Assert.Equal(HttpStatusCode.OK, plan.StatusCode);
            Assert.Equal(source.Plan().Hash, (await plan.Content.ReadFromJsonAsync<NarrationPlanResponse>())!.Hash);
            Assert.True(plan.Headers.CacheControl!.NoStore);
            Assert.Equal(0, provider.Calls);
            using var first = await http.PostAsJsonAsync(BoardRoute + "/audio", Request(source));
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal("audio/mpeg", first.Content.Headers.ContentType!.MediaType);
            Assert.True(first.Headers.CacheControl!.Private);
            Assert.True(first.Headers.CacheControl.NoStore);
            using var second = await http.PostAsJsonAsync(ChapterRoute + "/audio", Request(source));
            Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
            Assert.NotNull(second.Headers.RetryAfter);
            Assert.Contains("\"code\":\"rate_limited\"", await second.Content.ReadAsStringAsync());
            using var transcript = await http.GetAsync(ChapterRoute + "?locale=fr-FR");
            Assert.Equal(HttpStatusCode.OK, transcript.StatusCode);
            http.DefaultRequestHeaders.Remove("X-MS-CLIENT-PRINCIPAL-ID");
            http.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", "other-owner");
            using var other = await http.PostAsJsonAsync(ChapterRoute + "/audio", Request(source));
            Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
            Assert.Equal(1, provider.Calls);
            http.DefaultRequestHeaders.Remove("X-MS-CLIENT-PRINCIPAL-ID");
            using var anonymous = await http.PostAsJsonAsync(BoardRoute + "/audio", Request(source));
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        finally { await app.StopAsync(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Routes_RejectClientTextUnknownFieldsMissingFieldsAndOversizedBodiesWithSafeProblems(bool book)
    {
        var source = new Source();
        var provider = new Synthesizer();
        await using var app = await Host(source, provider);
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            var route = (book ? ChapterRoute : BoardRoute) + "/audio";
            http.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", "owner");
            var bodies = new[]
            {
                "{\"unitNumber\":1,\"locale\":\"fr-FR\",\"planHash\":\"hash\",\"text\":\"private client text\"}",
                "{\"unitNumber\":1,\"locale\":\"fr-FR\"}", "{\"unitNumber\":\"private client text\"}", "not-json"
            };
            foreach (var body in bodies)
            {
                using var response = await http.PostAsync(route, new StringContent(body, Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var safe = await response.Content.ReadAsStringAsync();
                Assert.Contains("\"code\":\"narration_invalid_request\"", safe);
                Assert.DoesNotContain("private client text", safe);
            }
            using var oversized = await http.PostAsync(route,
                new StringContent("{\"text\":\"" + new string('x', 1100) + "\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
            Assert.Equal(0, provider.Calls);
            http.DefaultRequestHeaders.Remove("X-MS-CLIENT-PRINCIPAL-ID");
            using var anonymous = await http.PostAsync(route, new StringContent("invalid", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task Source_QueriesOnlyAuthenticatedOwnerPartitionForForeignProjects()
    {
        using var transport = new ComicContinuityTests.ForeignPartitionTransport();
        await using var db = Database(transport);
        var source = new NarrationPlanSource(new ProjectService(db, null!), new BoardLetteringService(db), Settings());
        Assert.Null(await source.BoardAsync("other-owner", ProjectId, BoardId, "fr-FR", default));
        Assert.Null(await source.ChapterAsync("other-owner", ProjectId, ChapterId, "fr-FR", default));
        Assert.Equal(2, transport.DocumentReads);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData("Comic", ChapterId, false)]
    [InlineData("Book", "unknown", false)]
    [InlineData("Book", ChapterId, true)]
    public async Task Source_ReadsOwnedSavedBookAndRejectsNonBookOrUnknownChapterWithoutWriting(string type, string chapter, bool exists)
    {
        Microsoft.EntityFrameworkCore.Metadata.IModel model = null!;
        Dictionary<string, object?> Owned(Type entityType, Dictionary<string, object?> values)
        {
            var entity = model.GetEntityTypes().Single(item => item.ClrType == entityType);
            if (entity.FindDiscriminatorProperty() is { } discriminator)
                values[discriminator.GetJsonPropertyName()!] = entity.GetDiscriminatorValue();
            return values;
        }
        using var metadata = new ComicContinuityTests.ForeignPartitionTransport();
        using var transport = new HttpClient(new NarrationSynthesisTests.Handler(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath.Contains("/docs/"))
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("[\"owner\"]", Assert.Single(request.Headers.GetValues("x-ms-documentdb-partitionkey")));
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                {
                    id = ProjectId.ToString("D"), ownerId = "owner", type,
                    bookPlan = Owned(typeof(BookPlan), new()
                    {
                        ["chapters"] = new[] { Owned(typeof(BookChapter), new()
                        {
                            ["Id"] = ChapterId, ["Number"] = 1, ["Title"] = "Moon", ["Prose"] = "Saved prose.",
                            ["Summary"] = "private-summary", ["ImagePrompt"] = "private-image-prompt"
                        }) }
                    })
                }) };
            }
            using var copy = new HttpRequestMessage(request.Method, request.RequestUri);
            foreach (var header in request.Headers) copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
            return await metadata.SendAsync(copy, token);
        }));
        await using var db = Database(transport);
        model = db.Model;
        var source = new NarrationPlanSource(new ProjectService(db, null!), new BoardLetteringService(db), Settings());
        var plan = await source.ChapterAsync("owner", ProjectId, chapter, "fr-FR", default);
        if (exists)
        {
            Assert.Equal("Chapitre 1 sur 1. Moon. Saved prose.", Assert.Single(plan!.Units).Text);
            Assert.DoesNotContain("private", plan.Units[0].Text);
        }
        else Assert.Null(plan);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("missing")]
    [InlineData("foreign-owner")]
    [InlineData("foreign-project")]
    public async Task Source_BoardLookupsPropagateOwnerAndCheckRelationshipBeforeBuildingTranscript(string kind)
    {
        var project = new ProjectDocument { Id = ProjectId.ToString("D"), OwnerId = "owner", Type = ProjectType.Comic };
        var board = new GenerationDocument
        {
            Id = BoardId.ToString("D"), OwnerId = kind == "foreign-owner" ? "other-owner" : "owner",
            ProjectId = kind == "foreign-project" ? Guid.NewGuid().ToString("D") : project.Id,
            Panels = [new() { Number = 1, Prompt = "Saved author prompt.", EffectivePrompt = "private-effective" }]
        };
        var boardReads = 0;
        using var canceled = new CancellationTokenSource();
        var source = new NarrationPlanSource((owner, id, token) =>
        {
            Assert.Equal("owner", owner);
            Assert.Equal(ProjectId, id);
            Assert.Equal(canceled.Token, token);
            return Task.FromResult<ProjectDocument?>(project);
        }, (owner, foundProject, id, token) =>
        {
            boardReads++;
            Assert.Equal("owner", owner);
            Assert.Same(project, foundProject);
            Assert.Equal(BoardId, id);
            Assert.Equal(canceled.Token, token);
            return Task.FromResult<GenerationDocument?>(kind == "missing" ? null : board);
        }, Settings());
        var plan = await source.BoardAsync("owner", ProjectId, BoardId, null, canceled.Token);
        if (kind == "valid")
        {
            Assert.Equal("Case 1 sur 1. Saved author prompt.", Assert.Single(plan!.Units).Text);
            Assert.DoesNotContain("private-effective", plan.Units[0].Text);
        }
        else Assert.Null(plan);
        Assert.Equal(1, boardReads);
        Assert.Equal("Saved author prompt.", board.Panels[0].Prompt);
    }

    [Theory]
    [InlineData("foreign-owner")]
    [InlineData("foreign-id")]
    [InlineData("non-comic")]
    [InlineData("deleting")]
    public async Task Source_RejectsInvalidProjectBeforeAnyBoardLookup(string invalid)
    {
        var project = new ProjectDocument { Id = ProjectId.ToString("D"), OwnerId = "owner", Type = ProjectType.Comic };
        switch (invalid)
        {
            case "foreign-owner": project.OwnerId = "other"; break;
            case "foreign-id": project.Id = Guid.NewGuid().ToString("D"); break;
            case "non-comic": project.Type = ProjectType.Book; break;
            case "deleting": project.DeletionRequestedAt = DateTimeOffset.UtcNow; break;
        }
        var source = new NarrationPlanSource((owner, id, token) => Task.FromResult<ProjectDocument?>(project),
            (owner, foundProject, id, token) =>
            {
                throw new Xunit.Sdk.XunitException("No board lookup for an invalid project.");
            }, Settings());
        Assert.Null(await source.BoardAsync("owner", ProjectId, BoardId, "fr-FR", default));
    }

    private static MaiImageGeneratorDbContext Database(HttpClient transport) =>
        new(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://cosmos.test", Convert.ToBase64String(new byte[64]), "narration-tests",
                options => options.ConnectionMode(ConnectionMode.Gateway).LimitToEndpoint().HttpClientFactory(() => transport)).Options);

    private static DefaultHttpContext Context(string? owner)
    {
        var context = new DefaultHttpContext();
        if (owner is not null) context.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = owner;
        return context;
    }
    private static IOptions<SpeechOptions> Settings(bool enabled = true, int limit = 20) =>
        Options.Create(new SpeechOptions { Narration = new() { Enabled = enabled, RequestsPerMinutePerUser = limit } });
    private static NarrationAudioRequest Request(Source source) => new(1, "fr-FR", source.Plan().Hash);
    private static NarrationController Board(DefaultHttpContext context, Source source, Synthesizer provider, bool enabled) =>
        new(new HttpContextAccessor { HttpContext = context }, source, provider, Settings(enabled))
        { ControllerContext = new ControllerContext { HttpContext = context } };
    private static BookNarrationController Book(DefaultHttpContext context, Source source, Synthesizer provider, bool enabled) =>
        new(new HttpContextAccessor { HttpContext = context }, source, provider, Settings(enabled))
        { ControllerContext = new ControllerContext { HttpContext = context } };
    private static Task<ActionResult<NarrationPlanResponse>> Get(bool book, DefaultHttpContext context, Source source,
        Synthesizer provider, bool enabled = true) => book ? Book(context, source, provider, enabled).Get(ProjectId, ChapterId, "fr-FR", default)
            : Board(context, source, provider, enabled).Get(ProjectId, BoardId, "fr-FR", default);
    private static Task<IActionResult> Audio(bool book, DefaultHttpContext context, Source source, Synthesizer provider,
        NarrationAudioRequest request, bool enabled = true, CancellationToken token = default) =>
        book ? Book(context, source, provider, enabled).Audio(ProjectId, ChapterId, request, token)
            : Board(context, source, provider, enabled).Audio(ProjectId, BoardId, request, token);
    private static void AssertProblem(IActionResult result, int status, string code)
    {
        var response = Assert.IsType<ObjectResult>(result);
        Assert.Equal(status, response.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(response.Value);
        Assert.Equal(code, problem.Extensions["code"]);
        Assert.Null(problem.Detail);
    }
    private static async Task<WebApplication> Host(Source source, Synthesizer provider, int limit = 20)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(NarrationController).Assembly);
        builder.Services.Configure<ApiBehaviorOptions>(SpeechController.ConfigureModelBinding);
        builder.Services.Configure<ApiBehaviorOptions>(NarrationControllerBase.ConfigureModelBinding);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<INarrationPlanSource>(source);
        builder.Services.AddSingleton<ISpeechSynthesizer>(provider);
        builder.Services.AddSingleton(Settings(limit: limit));
        builder.Services.AddRateLimiter(SpeechRateLimits.Configure);
        var app = builder.Build();
        app.UseRouting();
        app.UseRateLimiter();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

    private sealed class Source : INarrationPlanSource
    {
        public BookChapter Chapter { get; } = new()
        { Id = ChapterId, Number = 1, Title = "Moon", Prose = string.Join(' ', Enumerable.Repeat("A word.", 1000)) };
        public bool Missing { get; set; }
        public bool Oversized { get; set; }
        public Exception? Error { get; set; }
        public int Calls { get; private set; }
        public NarrationPlan Plan()
        {
            var plan = BookNarrationPlanBuilder.Build(Chapter, 1, new("fr-FR"), new("fr-FR-Harper", "narrator"),
                "MAI-Voice-2.1-Flash", 4000, 30000);
            return Oversized ? plan with { Units = [new(1, "unit-hash", [new(NarrationSegmentKind.Paragraph, new string('x', 4001))])] } : plan;
        }
        private Task<NarrationPlan?> Read(string owner, Guid project, string? locale, CancellationToken token)
        {
            Calls++;
            token.ThrowIfCancellationRequested();
            if (Error is not null) throw Error;
            if (Missing || owner != "owner" || project != ProjectId) return Task.FromResult<NarrationPlan?>(null);
            if (locale != "fr-FR") throw new SpeechException(400, "narration_locale_unsupported");
            return Task.FromResult<NarrationPlan?>(Plan());
        }
        public Task<NarrationPlan?> BoardAsync(string ownerId, Guid projectId, Guid boardId, string? locale, CancellationToken token)
        { Assert.Equal(BoardId, boardId); return Read(ownerId, projectId, locale, token); }
        public Task<NarrationPlan?> ChapterAsync(string ownerId, Guid projectId, string chapterId, string? locale, CancellationToken token)
        { Assert.Equal(ChapterId, chapterId); return Read(ownerId, projectId, locale, token); }
    }
    private sealed class Synthesizer : ISpeechSynthesizer
    {
        public int Calls { get; private set; }
        public string? Ssml { get; private set; }
        public SpeechException? Error { get; init; }
        public Task<SynthesizedAudio> SynthesizeAsync(string ssml, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Calls++;
            Ssml = ssml;
            if (Error is not null) throw Error;
            return Task.FromResult(new SynthesizedAudio(NarrationSynthesisTests.Mp3, "audio/mpeg"));
        }
    }
}
