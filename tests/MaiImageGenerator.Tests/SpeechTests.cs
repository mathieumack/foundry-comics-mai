using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Azure.Core;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Speech;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.Azure.Cosmos;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Tests;

public sealed class SpeechTests
{
    [Fact]
    public void Phrases_PrioritizeNamesNormalizeAndBoundBothModels()
    {
        var names = new[] { "  Le\u0301a ", "LÉA", "Pixel", "", "bad\nname", new string('x', 65) };
        var result = DictationPhraseBuilder.Build("Pixel Planche", names, new());
        Assert.Equal(new[] { "Léa", "Pixel", "Planche", "bande dessinée" }, result.Take(4));
        Assert.DoesNotContain(result, value => value.Contains('\n') || value.Length > 64);
        Assert.Equal(500, DictationPhraseBuilder.Build(null, Enumerable.Range(0, 600).Select(i => $"name{i}"), new()).Count);
        Assert.Equal(200, DictationPhraseBuilder.Build(null, Enumerable.Range(0, 600).Select(i => $"name{i}"),
            new() { Model = "MAI-Transcribe-2" }).Count);
        Assert.Equal(2, DictationPhraseBuilder.Build("Title", names, new() { MaxPhrases = 2 }).Count);
    }

    [Fact]
    public void Phrases_BookIncludesCreativeContextChaptersAndNamesWithoutComicData()
    {
        var project = new ProjectDocument
        {
            Type = ProjectType.Book, Title = "Moon Garden", Context = "Pastel lunar",
            Characters = [new() { Name = "Pixel" }],
            BookPlan = new() { Chapters = [new() { Title = "Last Seed" }] }
        };
        Assert.Null(project.ComicScriptJson);
        Assert.Equal(new[] { "Pixel", "Moon", "Garden", "Pastel", "lunar", "Last", "Seed" },
            DictationPhraseBuilder.Build(project, new()).Take(7));
        project.BookPlan = null;
        Assert.Contains("lunar", DictationPhraseBuilder.Build(project, new()));
    }

    [Theory]
    [InlineData("valid", null)]
    [InlineData("rate", "invalid_audio")]
    [InlineData("stereo", "invalid_audio")]
    [InlineData("codec", "invalid_audio")]
    [InlineData("length", "invalid_audio")]
    [InlineData("truncated", "invalid_audio")]
    [InlineData("not-wav", "invalid_audio")]
    [InlineData("short", "audio_too_short")]
    [InlineData("long", "audio_too_long")]
    [InlineData("silence", "no_speech")]
    public void Wav_ValidatesBytesAndDerivedDuration(string kind, string? expected)
    {
        var bytes = Wav(kind == "short" ? 0.49 : kind == "long" ? 300.2 : 1, kind == "silence");
        switch (kind)
        {
            case "rate": BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), 48000); break;
            case "stereo": bytes[22] = 2; break;
            case "codec": bytes[20] = 3; break;
            case "length": BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), bytes.Length); break;
            case "truncated": bytes = bytes[..30]; break;
            case "not-wav": bytes[0] = 0; break;
        }
        using var stream = new MemoryStream(bytes);
        Assert.Equal(expected is null, WavAudio.TryRead(stream, 300, out var info, out var problem));
        if (expected is null) { Assert.Equal(1000, info.DurationMilliseconds); Assert.Equal(0, stream.Position); }
        else Assert.Equal(expected, problem.Code);
    }

    [Fact]
    public async Task Provider_UsesKeylessMultipartCleanModelAndParsesCombinedTextWithoutLoggingIt()
    {
        var logger = new CapturedLogger();
        var calls = 0;
        using var http = new HttpClient(new Handler(async request =>
        {
            calls++;
            Assert.Equal("https://speech.test/speechtotext/transcriptions:transcribe?api-version=2025-10-15", request.RequestUri!.ToString());
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("test-token", request.Headers.Authorization.Parameter);
            Assert.False(request.Headers.Contains("Ocp-Apim-Subscription-Key"));
            var form = Assert.IsType<MultipartFormDataContent>(request.Content);
            Assert.Equal(new[] { "audio", "definition" }, form.Select(part => part.Headers.ContentDisposition!.Name!.Trim('"')));
            Assert.Equal("audio/wav", form.First().Headers.ContentType!.MediaType);
            Assert.Equal(Wav(), await form.First().ReadAsByteArrayAsync());
            using var json = JsonDocument.Parse(await form.Last().ReadAsStringAsync());
            var enhanced = json.RootElement.GetProperty("enhancedMode");
            Assert.True(enhanced.GetProperty("enabled").GetBoolean());
            Assert.Equal("MAI-Transcribe-2", enhanced.GetProperty("model").GetString());
            Assert.Equal("clean", enhanced.GetProperty("modelOptions").GetProperty("transcribeStyle").GetString());
            Assert.Equal("none", enhanced.GetProperty("modelOptions").GetProperty("timestamps").GetString());
            Assert.False(json.RootElement.TryGetProperty("locales", out _));
            Assert.Equal("SecretCharacter", json.RootElement.GetProperty("phraseList").GetProperty("phrases")[0].GetString());
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
            {
                durationMilliseconds = 1000, combinedPhrases = new[] { new { text = "Private" }, new { text = "transcript" } },
                phrases = new[] { new { locale = "fr" } }
            }) };
        }));
        var provider = Provider(http, logger, new() { Model = "MAI-Transcribe-2" });
        using var wav = new MemoryStream(Wav());
        var transcript = await provider.TranscribeAsync(wav, null, ["SecretCharacter"], default);
        Assert.Equal("Private transcript", transcript.Text);
        Assert.Equal("fr", transcript.Language);
        Assert.Equal(1, calls);
        Assert.True(wav.CanRead);
        Assert.DoesNotContain(logger.Entries, entry => entry.Contains("Private") || entry.Contains("SecretCharacter") || entry.Contains("test-token"));
    }

    [Theory]
    [InlineData(400, "InvalidAudioFormat", 400, "invalid_audio")]
    [InlineData(400, "EmptyAudioFile", 400, "invalid_audio")]
    [InlineData(400, "AudioLengthLimitExceeded", 413, "audio_too_long")]
    [InlineData(400, "NoLanguageIdentified", 422, "language_not_identified")]
    [InlineData(400, "MultipleLanguagesIdentified", 422, "language_not_identified")]
    [InlineData(401, "secret", 502, "speech_auth_failed")]
    [InlineData(403, "secret", 502, "speech_auth_failed")]
    [InlineData(429, "secret", 429, "rate_limited")]
    [InlineData(500, "secret", 503, "dictation_unavailable")]
    [InlineData(200, "", 422, "no_speech")]
    public async Task Provider_MapsFailuresWithoutUpstreamDetails(int upstream, string code, int status, string stable)
    {
        using var http = new HttpClient(new Handler(_ =>
        {
            var result = new HttpResponseMessage((HttpStatusCode)upstream)
            {
                Content = upstream == 200 ? JsonContent.Create(new { combinedPhrases = Array.Empty<object>() })
                    : JsonContent.Create(new { error = new { code, message = "private-upstream-detail" } })
            };
            result.Headers.RetryAfter = new(TimeSpan.FromSeconds(12));
            return Task.FromResult(result);
        }));
        using var wav = new MemoryStream(Wav());
        var error = await Assert.ThrowsAsync<SpeechException>(() => Provider(http).TranscribeAsync(wav, "fr", [], default));
        Assert.Equal(status, error.Status);
        Assert.Equal(stable, error.Code);
        if (status == 429) Assert.Equal(TimeSpan.FromSeconds(12), error.RetryAfter);
        Assert.DoesNotContain("private", error.ToString());
    }

    [Theory]
    [InlineData("NoLanguageIdentified", true)]
    [InlineData("MultipleLanguagesIdentified", false)]
    public async Task Provider_RetriesLanguageExactlyOnceWithFrench(string code, bool succeed)
    {
        var calls = 0;
        using var http = new HttpClient(new Handler(async request =>
        {
            var form = Assert.IsType<MultipartFormDataContent>(request.Content);
            Assert.Equal(Wav(), await form.First().ReadAsByteArrayAsync());
            using var json = JsonDocument.Parse(await form.Last().ReadAsStringAsync());
            Assert.False(json.RootElement.TryGetProperty("phraseList", out _));
            if (++calls == 1) Assert.False(json.RootElement.TryGetProperty("locales", out _));
            else Assert.Equal("fr", json.RootElement.GetProperty("locales")[0].GetString());
            return calls == 2 && succeed
                ? new(HttpStatusCode.OK) { Content = JsonContent.Create(new { combinedPhrases = new[] { new { text = "Bonjour" } } }) }
                : new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = new { code } }) };
        }));
        using var wav = new MemoryStream(Wav());
        if (succeed) Assert.Equal("Bonjour", (await Provider(http).TranscribeAsync(wav, null, [], default)).Text);
        else await Assert.ThrowsAsync<SpeechException>(() => Provider(http).TranscribeAsync(wav, null, [], default));
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData("network")]
    [InlineData("timeout")]
    [InlineData("json")]
    public async Task Provider_MapsTransportTimeoutAndMalformedResponse(string kind)
    {
        using var http = new HttpClient(new Handler(_ => kind switch
        {
            "network" => throw new HttpRequestException("private network detail"),
            "timeout" => throw new TaskCanceledException("private timeout detail"),
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("bad-json") })
        }));
        using var wav = new MemoryStream(Wav());
        Assert.Equal("dictation_unavailable", (await Assert.ThrowsAsync<SpeechException>(() =>
            Provider(http).TranscribeAsync(wav, null, [], default))).Code);
    }

    [Fact]
    public async Task Provider_PropagatesCallerCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var http = new HttpClient(new Handler(_ => throw new OperationCanceledException(cancellation.Token)));
        using var wav = new MemoryStream(Wav());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Provider(http).TranscribeAsync(wav, null, [], cancellation.Token));
    }

    [Theory]
    [InlineData(200, "[]")]
    [InlineData(200, "{\"combinedPhrases\":[\"unexpected\"]}")]
    [InlineData(200, "{\"combinedPhrases\":[{\"text\":\"Bonjour\"}],\"phrases\":[null]}")]
    [InlineData(400, "{\"error\":[]}")]
    public async Task Provider_RejectsMalformedStructuredResponsesWithStableFailure(int status, string body)
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
        { Content = new StringContent(body) })));
        using var wav = new MemoryStream(Wav());
        var failure = await Assert.ThrowsAsync<SpeechException>(() => Provider(http).TranscribeAsync(wav, null, [], default));
        Assert.Equal(503, failure.Status);
        Assert.Equal("dictation_unavailable", failure.Code);
    }

    [Theory]
    [InlineData(null, true, "valid", 401, null)]
    [InlineData("owner", false, "valid", 503, "dictation_unavailable")]
    [InlineData("owner", true, "invalid", 400, "invalid_audio")]
    [InlineData("owner", true, "short", 422, "audio_too_short")]
    [InlineData("owner", true, "long", 413, "audio_too_long")]
    [InlineData("owner", true, "silence", 422, "no_speech")]
    public async Task Controller_RejectsBeforeProvider(string? owner, bool enabled, string kind, int status, string? code)
    {
        var context = new DefaultHttpContext();
        if (owner is not null) context.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = owner;
        var controller = Controller(context, enabled, new NeverTranscriber());
        var bytes = Wav(kind == "short" ? 0.1 : kind == "long" ? 301 : 1, kind == "silence");
        if (kind == "invalid") bytes[0] = 0;
        var result = (await controller.Transcribe(Request(bytes), default)).Result;
        if (status == 401) Assert.IsType<UnauthorizedResult>(result);
        else
        {
            var failure = Assert.IsType<ObjectResult>(result);
            Assert.Equal(status, failure.StatusCode);
            Assert.Equal(code, Assert.IsType<ProblemDetails>(failure.Value).Extensions["code"]);
        }
    }

    [Fact]
    public async Task Controller_CapabilitiesDerivedDurationAndRetryAfter()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = "owner";
        var controller = Controller(context, true, new DelegateTranscriber(() => new("Text", "fr", 999999)));
        Assert.True(Assert.IsType<SpeechCapabilities>(Assert.IsType<OkObjectResult>(controller.Capabilities().Result).Value).Dictation.Enabled);
        var result = Assert.IsType<TranscriptionResponse>(Assert.IsType<OkObjectResult>(
            (await controller.Transcribe(Request(Wav()), default)).Result).Value);
        Assert.Equal(1000, result.DurationMilliseconds);
        controller = Controller(context, true, new DelegateTranscriber(() => throw new SpeechException(429, "rate_limited", TimeSpan.FromSeconds(8))));
        Assert.Equal(429, Assert.IsType<ObjectResult>((await controller.Transcribe(Request(Wav()), default)).Result).StatusCode);
        Assert.Equal("8", context.Response.Headers.RetryAfter);
        Assert.False(Assert.IsType<SpeechCapabilities>(Assert.IsType<OkObjectResult>(Controller(context, false, new NeverTranscriber()).Capabilities().Result).Value).Dictation.Enabled);
        context.Request.Headers.Clear();
        Assert.IsType<UnauthorizedResult>(controller.Capabilities().Result);
    }

    [Fact]
    public async Task Controller_ForeignProjectReturns404FromAuthenticatedPartitionWithoutCallingSpeech()
    {
        using var transport = new ComicContinuityTests.ForeignPartitionTransport();
        await using var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://cosmos.test", Convert.ToBase64String(new byte[64]), "speech-tests",
                options => options.ConnectionMode(ConnectionMode.Gateway).LimitToEndpoint().HttpClientFactory(() => transport)).Options);
        var context = new DefaultHttpContext();
        context.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = "other-owner";
        var controller = new SpeechController(new HttpContextAccessor { HttpContext = context }, new ProjectService(db, null!),
            new NeverTranscriber(), Options.Create(new SpeechOptions { Dictation = new() { Enabled = true } }));
        var request = new TranscriptionRequest { Audio = Request(Wav()).Audio, ProjectId = Guid.NewGuid() };
        Assert.IsType<NotFoundResult>((await controller.Transcribe(request, default)).Result);
        Assert.Equal(1, transport.DocumentReads);
    }

    [Fact]
    public async Task Controller_BookUsesOwnedProjectHintsAndReturnsOrdinaryTextWithoutWriting()
    {
        var projectId = Guid.NewGuid();
        Microsoft.EntityFrameworkCore.Metadata.IModel model = null!;
        Dictionary<string, object?> Owned(Type type, Dictionary<string, object?> values)
        {
            var entity = model.GetEntityTypes().Single(item => item.ClrType == type);
            if (entity.FindDiscriminatorProperty() is { } discriminator)
                values[discriminator.GetJsonPropertyName()!] = entity.GetDiscriminatorValue();
            return values;
        }
        using var metadata = new ComicContinuityTests.ForeignPartitionTransport();
        using var transport = new HttpClient(new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath.Contains("/docs/"))
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("[\"book-owner\"]", Assert.Single(request.Headers.GetValues("x-ms-documentdb-partitionkey")));
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                {
                    id = projectId.ToString("D"), ownerId = "book-owner", type = "Book", title = "Moon Garden",
                    context = "Pastel lunar", characters = new[]
                    {
                        Owned(typeof(ProjectCharacter), new() { ["Id"] = "pixel", ["Name"] = "Pixel", ["references"] = Array.Empty<object>() })
                    },
                    bookPlan = Owned(typeof(BookPlan), new()
                    {
                        ["chapters"] = new[] { Owned(typeof(BookChapter), new() { ["Id"] = "one", ["Number"] = 1, ["Title"] = "Last Seed" }) }
                    })
                }) };
            }
            using var copy = new HttpRequestMessage(request.Method, request.RequestUri);
            foreach (var header in request.Headers) copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
            return await metadata.SendAsync(copy);
        }));
        await using var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://cosmos.test", Convert.ToBase64String(new byte[64]), "speech-tests",
                options => options.ConnectionMode(ConnectionMode.Gateway).LimitToEndpoint().HttpClientFactory(() => transport)).Options);
        model = db.Model;
        var context = new DefaultHttpContext();
        context.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = "book-owner";
        var provider = new BookTranscriber();
        var controller = new SpeechController(new HttpContextAccessor { HttpContext = context }, new ProjectService(db, null!),
            provider, Options.Create(new SpeechOptions { Dictation = new() { Enabled = true } }));
        var request = new TranscriptionRequest { Audio = Request(Wav()).Audio, ProjectId = projectId };
        var result = Assert.IsType<OkObjectResult>((await controller.Transcribe(request, default)).Result);
        Assert.Equal("Book text", Assert.IsType<TranscriptionResponse>(result.Value).Text);
        Assert.Equal(new[] { "Pixel", "Moon", "Garden", "Pastel", "lunar", "Last", "Seed" }, provider.Phrases.Take(7));
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task RateLimiter_IsPerOwnerAndReturnsStableCodeWithRetryAfter()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(SpeechController).Assembly);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped(_ => new ProjectService(null!, null!));
        builder.Services.AddSingleton<ISpeechTranscriber>(new DelegateTranscriber(() => new("Text", null, 1)));
        builder.Services.AddSingleton(Options.Create(new SpeechOptions { Dictation = new() { Enabled = true, RequestsPerMinutePerUser = 1 } }));
        builder.Services.AddRateLimiter(SpeechRateLimits.Configure);
        await using var app = builder.Build();
        app.UseDeveloperExceptionPage();
        app.UseRouting();
        app.UseRateLimiter();
        app.MapControllers();
        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            http.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", "owner");
            using var first = await http.PostAsync("/api/speech/transcriptions", Upload());
            Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());
            using var second = await http.PostAsync("/api/speech/transcriptions", Upload());
            Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
            Assert.NotNull(second.Headers.RetryAfter);
            Assert.Contains("\"code\":\"rate_limited\"", await second.Content.ReadAsStringAsync());
            http.DefaultRequestHeaders.Remove("X-MS-CLIENT-PRINCIPAL-ID");
            http.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", "other");
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/speech/transcriptions", Upload())).StatusCode);
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task MultipartBinding_ReturnsStableErrorsBeforeCallingProvider()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(SpeechController).Assembly);
        builder.Services.Configure<ApiBehaviorOptions>(SpeechController.ConfigureModelBinding);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped(_ => new ProjectService(null!, null!));
        builder.Services.AddSingleton<ISpeechTranscriber>(new NeverTranscriber());
        builder.Services.AddSingleton(Options.Create(new SpeechOptions { Dictation = new() { Enabled = true } }));
        builder.Services.AddRateLimiter(SpeechRateLimits.Configure);
        await using var app = builder.Build();
        app.UseRouting();
        app.UseRateLimiter();
        app.MapControllers();
        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            http.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", "owner");
            using var oversized = new MultipartFormDataContent();
            http.DefaultRequestHeaders.ExpectContinue = true;
            oversized.Add(new ByteArrayContent(new byte[SpeechController.MaximumRequestBytes + 1]), "audio", "dictation.wav");
            using var tooLarge = await http.PostAsync("/api/speech/transcriptions", oversized);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
            Assert.Contains("\"code\":\"audio_too_long\"", await tooLarge.Content.ReadAsStringAsync());

            using var malformed = new StringContent("invalid multipart");
            malformed.Headers.ContentType = new("multipart/form-data");
            using var invalid = await http.PostAsync("/api/speech/transcriptions", malformed);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Contains("\"code\":\"invalid_audio\"", await invalid.Content.ReadAsStringAsync());

            using var invalidId = Upload();
            invalidId.Add(new StringContent("not-a-guid"), "projectId");
            using var badId = await http.PostAsync("/api/speech/transcriptions", invalidId);
            Assert.Equal(HttpStatusCode.BadRequest, badId.StatusCode);
            Assert.Contains("\"code\":\"invalid_audio\"", await badId.Content.ReadAsStringAsync());
        }
        finally { await app.StopAsync(); }
    }

    private static MultipartFormDataContent Upload()
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(Wav()), "audio", "dictation.wav");
        return form;
    }
    private static TranscriptionRequest Request(byte[] bytes) =>
        new() { Audio = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "audio", "fake.wav") { Headers = new HeaderDictionary(), ContentType = "audio/wav" } };
    private static SpeechController Controller(DefaultHttpContext context, bool enabled, ISpeechTranscriber provider) =>
        new(new HttpContextAccessor { HttpContext = context }, null!, provider,
            Options.Create(new SpeechOptions { Dictation = new() { Enabled = enabled } }))
        { ControllerContext = new ControllerContext { HttpContext = context } };
    private static MaiSpeechTranscriber Provider(HttpClient http, CapturedLogger? logger = null, DictationOptions? options = null) =>
        new(new Factory(http), new Credential(), Options.Create(new SpeechOptions
        { Endpoint = "https://speech.test/", Dictation = options ?? new() }), logger ?? new());

    internal static byte[] Wav(double seconds = 1, bool silence = false)
    {
        var bytes = new byte[44 + (int)(seconds * 16000) * 2];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), bytes.Length - 8);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(bytes, 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), 16000);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), 32000);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 16);
        Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), bytes.Length - 44);
        for (var i = 44; !silence && i < bytes.Length; i += 2)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i), 4000);
        return bytes;
    }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request);
    }
    private sealed class Factory(HttpClient client) : IHttpClientFactory { public HttpClient CreateClient(string name) => client; }
    private sealed class Credential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext context, CancellationToken token)
        { token.ThrowIfCancellationRequested(); Assert.Equal("https://cognitiveservices.azure.com/.default", Assert.Single(context.Scopes)); return new("test-token", DateTimeOffset.MaxValue); }
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken token) => ValueTask.FromResult(GetToken(context, token));
    }
    private sealed class NeverTranscriber : ISpeechTranscriber
    {
        public Task<SpeechTranscript> TranscribeAsync(Stream wav, string? locale, IReadOnlyList<string> phrases, CancellationToken token) =>
            throw new InvalidOperationException("Provider must not be called.");
    }
    private sealed class DelegateTranscriber(Func<SpeechTranscript> run) : ISpeechTranscriber
    {
        public Task<SpeechTranscript> TranscribeAsync(Stream wav, string? locale, IReadOnlyList<string> phrases, CancellationToken token) => Task.FromResult(run());
    }
    private sealed class BookTranscriber : ISpeechTranscriber
    {
        public IReadOnlyList<string> Phrases { get; private set; } = [];
        public Task<SpeechTranscript> TranscribeAsync(Stream wav, string? locale, IReadOnlyList<string> phrases, CancellationToken token)
        { Phrases = phrases; return Task.FromResult(new SpeechTranscript("Book text", "fr", 1000)); }
    }
    private sealed class CapturedLogger : ILogger<MaiSpeechTranscriber>
    {
        public List<string> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> format) => Entries.Add(format(state, error));
    }
}
