using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using Microsoft.EntityFrameworkCore;
using OpenAI;

namespace MaiImageGenerator.Tests;

public sealed partial class ComicScriptCreatorTests
{
    [Fact]
    public async Task DefaultProposal_UsesTheBriefAndOnlySelectedProjectCharacters()
    {
        using var model = new Model(CreateResponse(StoryJson(Story("Pip lights the lamp."))));
        var project = Project();
        var request = Request();

        var proposal = Assert.Single(await model.Creator.CreateAsync(project, request, default));

        Assert.Null(project.ComicScriptJson);
        Assert.Equal("Pip lights the lamp.", proposal.Ending);
        Assert.Equal(request.Revision, proposal.Revision);
        Assert.Same(request.Brief, proposal.Brief);
        Assert.Null(ComicScriptValidator.FindError(proposal, ["pip"]));
        var scene = Assert.Single(proposal.Scenes);
        Assert.Equal([1, 2, 3], scene.Panels.Select(panel => panel.Order));
        Assert.All(scene.Panels, panel => Assert.Null(panel.ImagePrompt));
        var first = scene.Panels[0];
        Assert.Equal("pip", Assert.Single(first.Characters).CharacterId);
        Assert.Equal("pip", Assert.Single(first.Dialogue!).SpeakerId);
        Assert.Empty(scene.Panels[1].Dialogue!);

        using var wire = JsonDocument.Parse(Assert.Single(model.Requests));
        Assert.False(wire.RootElement.TryGetProperty("response_format", out _));
        Assert.Equal(6000, wire.RootElement.GetProperty("max_completion_tokens").GetInt32());
        using var brief = JsonDocument.Parse(wire.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
        Assert.Equal(1, brief.RootElement.GetProperty("proposalCount").GetInt32());
        Assert.Equal(3, brief.RootElement.GetProperty("targetPanelCount").GetInt32());
        Assert.Equal("RightToLeft", brief.RootElement.GetProperty("readingDirection").GetString());
        Assert.Equal(project.Context, brief.RootElement.GetProperty("projectContext").GetString());
        Assert.Equal("pip", Assert.Single(brief.RootElement.GetProperty("characters").EnumerateArray()).GetProperty("id").GetString());
        Assert.DoesNotContain("Unselected", brief.RootElement.GetRawText());
        Assert.DoesNotContain(project.OwnerId, brief.RootElement.GetRawText());
    }

    [Fact]
    public async Task AdditionalAlternatives_ReturnExactlyTwoAndRepairADuplicateEndingOnce()
    {
        using var model = new Model(
            CreateResponse(StoryJson(Story("Pip lights the lamp."), Story("Pip finds a signal."))),
            CreateResponse(StoryJson(Story("Pip sends a signal."), Story("Pip guides a ship."))));
        var request = Request() with { AlternativeTo = new("Find a way home.", "Pip lights the lamp.") };

        var variants = await model.Creator.CreateAsync(Project(), request, default);

        Assert.Equal(["Pip sends a signal.", "Pip guides a ship."], variants.Select(item => item.Ending));
        Assert.Equal(2, model.Requests.Count);
        Assert.Contains("Repair the response once.", model.Requests[1]);
    }

    [Theory]
    [InlineData("malformed JSON")]
    [InlineData("too few panels")]
    [InlineData("unknown speaker")]
    [InlineData("unselected character")]
    [InlineData("blank ending")]
    [InlineData("unexpected alternative")]
    public async Task InvalidOutput_NeverChangesTheSavedScriptAndStopsAfterOneRepair(string failure)
    {
        var story = failure switch
        {
            "too few panels" => Story("An ending", panelCount: 2),
            "unknown speaker" => Story("An ending", speakerId: "unknown"),
            "unselected character" => Story("An ending", characterId: "other"),
            "blank ending" => Story(" "),
            _ => Story("An ending")
        };
        var invalid = failure switch
        {
            "malformed JSON" => "{not JSON",
            "unexpected alternative" => StoryJson(story, Story("A second ending")),
            _ => StoryJson(story)
        };
        using var model = new Model(CreateResponse(invalid), CreateResponse(invalid));
        var project = Project(savedRevision: 2);
        var saved = project.ComicScriptJson;

        var error = await Assert.ThrowsAsync<FoundryGenerationException>(() =>
            model.Creator.CreateAsync(project, Request(2), default));

        Assert.Contains("after one format repair", error.Message);
        Assert.Equal(2, model.Requests.Count);
        Assert.Equal(saved, project.ComicScriptJson);
    }

    [Theory]
    [InlineData("filter")]
    [InlineData("refusal")]
    [InlineData("http filter")]
    [InlineData("unavailable")]
    public async Task ProviderFailureOrRejection_DoesNotRepairOrOverwrite(string failure)
    {
        var response = failure switch
        {
            "filter" => CreateResponse(null, "content_filter"),
            "refusal" => CreateResponse(null, refusal: "private refusal"),
            "http filter" => ErrorResponse(HttpStatusCode.BadRequest, "content_filter"),
            _ => ErrorResponse(HttpStatusCode.ServiceUnavailable, "provider_error")
        };
        using var model = new Model(response);
        var project = Project(savedRevision: 4);
        var saved = project.ComicScriptJson;

        var error = await Assert.ThrowsAsync<FoundryGenerationException>(() =>
            model.Creator.CreateAsync(project, Request(4), default));

        Assert.Contains(failure == "unavailable" ? "request failed" : "model declined", error.Message);
        Assert.DoesNotContain("private", error.Message);
        Assert.Single(model.Requests);
        Assert.Equal(saved, project.ComicScriptJson);
    }

    [Fact]
    public async Task InvalidInputsAndStaleRevisions_DoNotCallTheModel()
    {
        using var model = new Model();
        var request = Request(4);
        var project = Project(savedRevision: 4);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            model.Creator.CreateAsync(project, request with { SchemaVersion = 2 }, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            model.Creator.CreateAsync(project, request with { CharacterIds = ["foreign"] }, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            model.Creator.CreateAsync(project, request with { CharacterIds = ["pip", "pip"] }, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            model.Creator.CreateAsync(project, request with { Revision = 3 }, default));
        request.Brief.TargetPanelCount = 4;
        await Assert.ThrowsAsync<ArgumentException>(() => model.Creator.CreateAsync(project, request, default));
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task ConcurrentAuthorSaveMakesAPreviouslyGeneratedProposalStale()
    {
        using var model = new Model(CreateResponse(StoryJson(Story("An unapproved ending."))));
        var project = Project(savedRevision: 2);
        var proposal = Assert.Single(await model.Creator.CreateAsync(project, Request(2), default));
        project.ComicScriptJson = Project(savedRevision: 3).ComicScriptJson;
        var latest = project.ComicScriptJson;
        await using var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "script-tests").Options);
        var service = new ProjectService(db, null!);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.SaveComicScriptAsync(project, proposal, default));

        Assert.Equal(latest, project.ComicScriptJson);
    }

    [Fact]
    public async Task Cancellation_DoesNotBeginAnAttempt()
    {
        using var model = new Model();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            model.Creator.CreateAsync(Project(), Request(), cancellation.Token));

        Assert.Empty(model.Requests);
    }

    private static ComicScriptProposalRequest Request(int revision = 0) => new(1, revision,
        new ComicScriptBrief
        {
            Idea = "Pip is lost in a dark harbor.",
            Format = ComicScriptFormat.Strip,
            TargetPanelCount = 3,
            ReadingDirection = ComicReadingDirection.RightToLeft
        }, ["pip"]);

    private static ProjectDocument Project(int? savedRevision = null) => new()
    {
        OwnerId = "private-owner",
        Context = "Paper-cutout harbor with a foghorn.",
        Characters = [new() { Id = "pip", Name = "Pip" }, new() { Id = "other", Name = "Unselected" }],
        ComicScriptJson = savedRevision is { } revision
            ? JsonSerializer.Serialize(new ComicScriptDraft { Ending = "The author's approved ending.", Revision = revision }, JsonSerializerOptions.Web)
            : null
    };

    private static object Story(string ending, int panelCount = 3, string characterId = "pip", string speakerId = "pip") => new
    {
        storyPromise = "Find a way home.",
        ending,
        scenes = new[]
        {
            new
            {
                goal = "Find the harbor.",
                obstacle = "Fog obscures the pier.",
                change = "Pip finds a landmark.",
                panels = Enumerable.Range(1, panelCount).Select(number => new
                {
                    depictedInstant = $"Harbor, instant {number}.",
                    visibleAction = $"Pip tests beacon {number}.",
                    readerTakeaway = $"The way home is clearer after panel {number}.",
                    characters = new[] { new { characterId } },
                    dialogue = number == 1 ? new[] { new { speakerId, text = "There!" } } : []
                })
            }
        }
    };

    private static string StoryJson(params object[] proposals) => JsonSerializer.Serialize(new { proposals });

    private static HttpResponseMessage CreateResponse(string? content, string reason = "stop", string? refusal = null) =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                id = "chatcmpl-test",
                @object = "chat.completion",
                created = 1,
                model = "test-prompt",
                choices = new[] { new { index = 0, finish_reason = reason, message = new { role = "assistant", content, refusal } } }
            })
        };

    private static HttpResponseMessage ErrorResponse(HttpStatusCode status, string code) => new(status)
    {
        Content = JsonContent.Create(new { error = new { message = "private provider error", code } })
    };

    private sealed class Model : IDisposable
    {
        private readonly HttpClient http;
        public ComicScriptCreator Creator { get; }
        public List<string> Requests { get; } = [];

        public Model(params HttpResponseMessage[] responses)
        {
            http = new HttpClient(new ModelHandler(new Queue<HttpResponseMessage>(responses), Requests));
            var client = new OpenAIClient(new ApiKeyCredential("unused-test-value"), new OpenAIClientOptions
            {
                Endpoint = new Uri("https://model.test/openai/v1/"),
                Transport = new HttpClientPipelineTransport(http),
                RetryPolicy = new ClientRetryPolicy(0)
            });
            Creator = new ComicScriptCreator(client.GetChatClient("test-prompt"), "test-prompt");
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
