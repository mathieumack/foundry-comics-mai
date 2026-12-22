using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/projects/{projectId:guid}/comic-script/editorial")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ComicEditorialController(IHttpContextAccessor httpContext, ProjectService projects,
    ComicEditorialService editorial, ILogger<ComicEditorialController> logger) : ControllerBase
{
    [HttpPost("proposals")]
    [RequestSizeLimit(4 * 1024)]
    public Task<ActionResult<ComicEditorialProposal>> Propose(Guid projectId, ComicEditorialScope scope,
        [FromServices] ComicEditorialProposer proposer, CancellationToken token) =>
        ExecuteAsync(projectId, project => editorial.ProposeAsync(project, scope, proposer, token), token);

    [HttpPost("preview")]
    [RequestSizeLimit(128 * 1024)]
    public Task<ActionResult<ComicEditorialPreview>> Preview(Guid projectId, ComicEditorialProposal proposal,
        CancellationToken token) =>
        ExecuteAsync(projectId, project => editorial.PreviewAsync(project, proposal, token), token);

    [HttpPost("apply")]
    [RequestSizeLimit(128 * 1024)]
    public Task<ActionResult<ComicScriptDraft>> Apply(Guid projectId, ApplyComicEditorialRequest request,
        CancellationToken token) =>
        ExecuteAsync(projectId, project => editorial.ApplyAsync(project, request, token), token);

    [HttpPost("undo")]
    [RequestSizeLimit(4 * 1024)]
    public Task<ActionResult<ComicScriptDraft>> Undo(Guid projectId, UndoComicEditorialRequest request,
        CancellationToken token) =>
        ExecuteAsync(projectId, project => editorial.UndoAsync(project, request.ScriptRevision, token), token);

    [HttpGet("continuity")]
    public Task<ActionResult<ComicContinuityWorkspace>> Continuity(Guid projectId, [FromQuery] int scriptRevision,
        [FromQuery] Guid sceneId, CancellationToken token) =>
        ExecuteAsync(projectId, project => Task.FromResult(ComicEditorialService.CheckContinuity(project, scriptRevision, sceneId)), token);

    [HttpGet("pacing")]
    public Task<ActionResult<ComicPacingOptions>> Pacing(Guid projectId, [FromQuery, BindRequired] int scriptRevision,
        [FromQuery, BindRequired] int storyboardRevision, CancellationToken token) =>
        ExecuteAsync(projectId, project => Task.FromResult(ComicPacingService.Derive(project, scriptRevision, storyboardRevision)), token);

    [HttpPost("pacing/apply")]
    [RequestSizeLimit(8 * 1024)]
    public Task<ActionResult<ComicStoryboardWorkspace>> ApplyPacing(Guid projectId, ApplyComicPacingRequest request,
        [FromServices] ComicPacingService pacing, CancellationToken token) =>
        ExecuteAsync(projectId, project => pacing.ApplyAsync(project, request, token), token);

    [HttpPost("pacing/undo")]
    [RequestSizeLimit(4 * 1024)]
    public Task<ActionResult<ComicStoryboardWorkspace>> UndoPacing(Guid projectId, ComicPacingRevision revision,
        [FromServices] ComicPacingService pacing, CancellationToken token) =>
        ExecuteAsync(projectId, project => pacing.UndoAsync(project, revision, token), token);

    private async Task<ActionResult<T>> ExecuteAsync<T>(Guid projectId, Func<ProjectDocument, Task<T>> action,
        CancellationToken token)
    {
        var owner = httpContext.GetUserId();
        if (string.IsNullOrWhiteSpace(owner))
            return Unauthorized();
        var project = await projects.FindAsync(owner, projectId, token);
        if (project?.Type != ProjectType.Comic)
            return NotFound();
        if (project.DeletionRequestedAt is not null)
            return Conflict(new ProblemDetails { Detail = "Project deletion is pending." });

        try
        {
            return Ok(await action(project));
        }
        catch (ArgumentException error)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid editorial action", Detail = error.Message });
        }
        catch (ComicEditorialConflictException error)
        {
            return Conflict(new ProblemDetails { Detail = error.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails { Detail = "The project changed. Reload the current script before retrying." });
        }
        catch (FoundryGenerationException error)
        {
            logger.LogWarning("A scoped editorial proposal failed at the text provider.");
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "Editorial proposal failed", detail: error.Message);
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            logger.LogWarning("The saved data for a comic editorial action could not be read.");
            return Conflict(new ProblemDetails { Detail = "The saved data for this action is unsupported or invalid." });
        }
    }
}
