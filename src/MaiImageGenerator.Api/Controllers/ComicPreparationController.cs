using System.Text.Json.Serialization;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/projects/{projectId:guid}/comic-preparation")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ComicPreparationController(IHttpContextAccessor httpContext, ComicPreparationService preparation) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ComicPreparationStatus>> Get(Guid projectId, CancellationToken token)
    {
        var owner = httpContext.GetUserId();
        if (string.IsNullOrWhiteSpace(owner))
            return Unauthorized();
        var status = await preparation.ReadAsync(owner, projectId, token);
        return status is null ? NotFound() : Ok(status);
    }

    [HttpPost("creator")]
    [RequestSizeLimit(48 * 1024)]
    public Task<ActionResult<ComicPreparationStageStatus>> Creator(
        Guid projectId, ComicScriptProposalRequest request, CancellationToken token) =>
        ExecuteAsync(owner => preparation.StartCreatorAsync(owner, projectId, request, token));

    [HttpPost("kickoff")]
    [RequestSizeLimit(48 * 1024)]
    public Task<ActionResult<ComicPreparationStageStatus>> Kickoff(
        Guid projectId, ComicKickoffRequest request, CancellationToken token) =>
        ExecuteAsync(owner => preparation.StartKickoffAsync(owner, projectId, request, token));

    [HttpPost("kickoff/{stageId:guid}/apply")]
    public async Task<ActionResult<ComicKickoffApplied>> ApplyKickoff(Guid projectId, Guid stageId, CancellationToken token)
    {
        var owner = httpContext.GetUserId();
        if (string.IsNullOrWhiteSpace(owner))
            return Unauthorized();
        try
        {
            var result = await preparation.ApplyKickoffAsync(owner, projectId, stageId, token);
            return result is null ? NotFound() : Ok(result);
        }
        catch (ComicPreparationConflictException error)
        {
            return Conflict(new ProblemDetails { Detail = error.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails { Detail = "Reload the project and its preparation state." });
        }
    }

    [HttpPost("review")]
    [RequestSizeLimit(8 * 1024)]
    public Task<ActionResult<ComicPreparationStageStatus>> Review(
        Guid projectId, ComicPreparationReviewRequest request, CancellationToken token) =>
        ExecuteAsync(owner => preparation.StartReviewAsync(owner, projectId, request.SchemaVersion, request.ScriptRevision,
            request.IntentionalExceptions, token));

    [HttpPost("{stageId:guid}/dispatch")]
    public Task<ActionResult<ComicPreparationStageStatus>> Dispatch(Guid projectId, Guid stageId, CancellationToken token) =>
        ExecuteAsync(owner => preparation.RetryDispatchAsync(owner, projectId, stageId, token));

    private async Task<ActionResult<ComicPreparationStageStatus>> ExecuteAsync(
        Func<string, Task<ComicPreparationStageStatus?>> execute)
    {
        var owner = httpContext.GetUserId();
        if (string.IsNullOrWhiteSpace(owner))
            return Unauthorized();
        try
        {
            var status = await execute(owner);
            return status?.State switch
            {
                null => NotFound(),
                ComicPreparationState.DispatchUnconfirmed => StatusCode(StatusCodes.Status503ServiceUnavailable, status),
                ComicPreparationState.Dispatching or ComicPreparationState.Queued or ComicPreparationState.Running => Accepted(value: status),
                _ => Ok(status)
            };
        }
        catch (ArgumentException error)
        {
            return BadRequest(new ProblemDetails { Detail = error.Message });
        }
        catch (ComicPreparationConflictException error)
        {
            return Conflict(new ProblemDetails { Detail = error.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails { Detail = "Reload the project and its preparation state." });
        }
    }
}

public sealed record ComicPreparationReviewRequest(
    [property: JsonRequired] int SchemaVersion, [property: JsonRequired] int ScriptRevision, string? IntentionalExceptions);
