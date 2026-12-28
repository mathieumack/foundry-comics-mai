using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScriptContract = MaiImageGenerator.Shared.Comics.ComicScriptDraft;
using WebTemplate = MaiImageGenerator.Web.Models.BoardTemplate;
using WebStatus = MaiImageGenerator.Web.Models.GenerationStatus;
using WebPanelStatus = MaiImageGenerator.Web.Models.PanelGenerationStatus;

namespace MaiImageGenerator.Tests;

public sealed class ComicScriptEditorTests
{
    [Fact]
    public async Task SaveViaScriptResource_ThenReload_RendersPersistedDraftWithoutGenerating()
    {
        var projectId = Guid.NewGuid();
        var project = new ProjectDocument { Id = projectId.ToString("D"), OwnerId = "test-owner" };
        var checkpoints = new ScriptCheckpoints();
        await using var context = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "script-tests")
            .AddInterceptors(checkpoints).Options);
        context.Attach(project);
        var service = new ProjectService(context, null!);
        using var http = new HttpClient(new ScriptHandler(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath == $"/api/projects/{projectId:D}/comic-preparation")
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { SchemaVersion = 1, Creator = (object?)null }) };
            }
            Assert.Equal($"/api/projects/{projectId:D}/comic-script", request.RequestUri!.AbsolutePath);
            if (request.Method == HttpMethod.Put)
            {
                var draft = await request.Content!.ReadFromJsonAsync<ScriptContract>(token);
                var saved = await service.SaveComicScriptAsync(project, draft!, token);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(saved) };
            }

            Assert.Equal(HttpMethod.Get, request.Method);
            var reloaded = ProjectService.ReadComicScript(new ProjectDocument { ComicScriptJson = checkpoints.Json });
            return reloaded is null ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(reloaded) };
        })) { BaseAddress = new Uri("https://studio.test") };
        var client = new GenerationApiClient(http);

        Assert.Null(await client.GetComicScriptAsync(projectId, default));
        var input = ComicScriptDraft.Start("A tiny robot finds a key", WebTemplate.Storyline, null, []);
        input.Ending = "The robot shares the key.";
        var accepted = await client.SaveComicScriptAsync(projectId, input, default);

        Assert.Equal(1, accepted.Revision);
        Assert.NotNull(checkpoints.Json);
        Assert.Empty(context.Generations.Local);
        Assert.Contains("The robot shares the key.", await RenderAsync(client, projectId));
        Assert.Contains("Version 1", await RenderAsync(client, projectId));

        var stale = JsonSerializer.Deserialize<ScriptContract>(JsonSerializer.Serialize(input, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;
        stale.Scenes[0].Panels[0].Dialogue = [new() { Order = 1, SpeakerId = "deleted", Text = "Hello" }];
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.SaveComicScriptAsync(project, stale, default));
        Assert.Equal(1, ProjectService.ReadComicScript(project)!.Revision);
    }

    [Fact]
    public async Task LegacyBoard_AdaptsOnlyOnRequest_AndDoesNotInventNarrativeFacts()
    {
        var board = new GenerationResponse(Guid.NewGuid(), "Legacy", null, null, DateTimeOffset.UnixEpoch, true,
            WebTemplate.Standard, [], WebStatus.Completed, 2, 2,
            [
                new(2, "Close shot", ["pip", "deleted"], WebPanelStatus.Completed, "Effective second", null, null),
                new(1, "Wide shot", [], WebPanelStatus.Completed, "Effective first", null, null)
            ], null, null);
        using var http = new HttpClient(new ScriptHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        })) { BaseAddress = new Uri("https://studio.test") };

        var characters = new[] { new CharacterDraft { Id = "pip", Name = "Pip" } };
        var html = await RenderAsync(new GenerationApiClient(http), Guid.NewGuid(), board);
        Assert.Contains("Adapter cette planche", html);
        var draft = ComicScriptDraft.Start(null, board.Template, board, characters);
        Assert.Equal(0, draft.Revision);
        Assert.Equal(ComicScriptFormat.Custom, draft.Brief.Format);
        Assert.Null(draft.StoryPromise);
        Assert.Null(draft.Ending);
        var scene = Assert.Single(draft.Scenes);
        Assert.Null(scene.Goal);
        Assert.Equal(new[] { "Wide shot", "Close shot" }, scene.Panels.Select(panel => panel.ImagePrompt));
        Assert.All(scene.Panels, panel =>
        {
            Assert.Null(panel.DepictedInstant);
            Assert.Null(panel.VisibleAction);
            Assert.Null(panel.Dialogue);
        });
        var visible = Assert.Single(scene.Panels[1].Characters);
        Assert.Equal("pip", visible.CharacterId);
        Assert.Null(visible.Position);
        Assert.Equal("Effective second", board.Panels[0].EffectivePrompt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ScriptEndpoints_RequireAuthenticationBeforeLookingUpProject(string? ownerId)
    {
        var context = new DefaultHttpContext();
        if (ownerId is not null)
            context.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = ownerId;
        var controller = new ProjectsController(new HttpContextAccessor { HttpContext = context },
            null!, null!, null!, null!, null!);

        Assert.IsType<UnauthorizedResult>((await controller.GetComicScript(Guid.NewGuid(), default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.SaveComicScript(Guid.NewGuid(), new(), default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.CreateComicScriptProposals(Guid.NewGuid(), null!, null!, default)).Result);
    }

    [Fact]
    public async Task ScriptLoadTimeout_ShowsRetryWithoutStartingAnEmptyDraft()
    {
        using var http = new HttpClient(new ScriptHandler((_, _) => throw new TaskCanceledException()))
            { BaseAddress = new Uri("https://studio.test") };

        var html = WebUtility.HtmlDecode(await RenderAsync(new GenerationApiClient(http), Guid.NewGuid()));

        Assert.Contains("role=\"alert\"", html);
        Assert.Contains("L’ouverture du scénario a expiré.", html);
        Assert.Contains("Réessayer l’ouverture", html);
        Assert.DoesNotContain("Écrire un scénario", html);
    }

    private static async Task<string> RenderAsync(GenerationApiClient client, Guid projectId, GenerationResponse? board = null)
    {
        using var services = new ServiceCollection().AddLogging().AddSingleton(client).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ComicScriptEditor>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(ComicScriptEditor.ProjectId)] = projectId,
                    [nameof(ComicScriptEditor.Active)] = true,
                    [nameof(ComicScriptEditor.SourceBoard)] = board
                }))).ToHtmlString());
    }

    private sealed class ScriptCheckpoints : SaveChangesInterceptor
    {
        public string? Json { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var project = Assert.Single(eventData.Context!.ChangeTracker.Entries<ProjectDocument>());
            Assert.True(project.Property(item => item.ComicScriptJson).IsModified);
            Json = project.Entity.ComicScriptJson;
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
        }
    }

    private sealed class ScriptHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
