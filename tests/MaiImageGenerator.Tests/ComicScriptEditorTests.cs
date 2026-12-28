using System.Text.Json;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ScriptContract = MaiImageGenerator.Shared.Comics.ComicScriptDraft;

namespace MaiImageGenerator.Tests;

public sealed class ComicScriptEditorTests
{
    [Fact]
    public async Task SaveViaScriptResource_ThenReload_PersistsDraftWithoutGenerating()
    {
        var projectId = Guid.NewGuid();
        var project = new ProjectDocument { Id = projectId.ToString("D"), OwnerId = "test-owner" };
        var checkpoints = new ScriptCheckpoints();
        await using var context = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "script-tests")
            .AddInterceptors(checkpoints).Options);
        context.Attach(project);
        var service = new ProjectService(context, null!);
        var input = new ScriptContract
        {
            Brief = new() { Idea = "A tiny robot finds a key", Format = ComicScriptFormat.Strip, TargetPanelCount = 3 },
            Ending = "The robot shares the key.",
            Scenes = [new() { Id = Guid.NewGuid(), Order = 1, Panels = Enumerable.Range(1, 3)
                .Select(order => new ComicScriptPanel { Id = Guid.NewGuid(), Order = order }).ToList() }]
        };

        Assert.Null(ProjectService.ReadComicScript(project));
        var accepted = await service.SaveComicScriptAsync(project, input, default);

        Assert.Equal(1, accepted.Revision);
        Assert.NotNull(checkpoints.Json);
        Assert.Empty(context.Generations.Local);
        var reloaded = ProjectService.ReadComicScript(new ProjectDocument { ComicScriptJson = checkpoints.Json });
        Assert.Equal("The robot shares the key.", reloaded!.Ending);
        Assert.Equal(1, reloaded.Revision);

        var stale = JsonSerializer.Deserialize<ScriptContract>(JsonSerializer.Serialize(input, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;
        stale.Scenes[0].Panels[0].Dialogue = [new() { Order = 1, SpeakerId = "deleted", Text = "Hello" }];
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.SaveComicScriptAsync(project, stale, default));
        Assert.Equal(1, ProjectService.ReadComicScript(project)!.Revision);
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
}
