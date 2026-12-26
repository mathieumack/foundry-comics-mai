using System.Text.Json;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/projects/{projectId:guid}/assistant/changes")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudioChangesController(
    IHttpContextAccessor httpContext, StudioChangeEngine engine, ILogger<StudioChangesController> logger) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(8 * 1024)]
    public Task<ActionResult<ChangeRecord>> Propose(Guid projectId, ChangeRequest request, CancellationToken token) =>
        ExecuteAsync(owner => engine.ProposeAsync(owner, projectId, request, token));

    [HttpGet]
    public Task<ActionResult<IReadOnlyList<ChangeRecord>>> List(Guid projectId, CancellationToken token) =>
        ExecuteAsync(owner => engine.ListAsync(owner, projectId, token));

    [HttpPost("{changeId:guid}/apply")]
    [RequestSizeLimit(1024)]
    public Task<ActionResult<ChangeRecord>> Apply(Guid projectId, Guid changeId, CancellationToken token) =>
        ExecuteAsync(owner => engine.ApplyAsync(owner, projectId, changeId, token));

    [HttpPost("{changeId:guid}/reject")]
    [RequestSizeLimit(1024)]
    public Task<ActionResult<ChangeRecord>> Reject(Guid projectId, Guid changeId, CancellationToken token) =>
        ExecuteAsync(owner => engine.RejectAsync(owner, projectId, changeId, token));

    [HttpPost("{changeId:guid}/undo")]
    [RequestSizeLimit(1024)]
    public Task<ActionResult<ChangeRecord>> Undo(Guid projectId, Guid changeId, CancellationToken token) =>
        ExecuteAsync(owner => engine.UndoAsync(owner, projectId, changeId, token));

    private async Task<ActionResult<T>> ExecuteAsync<T>(Func<string, Task<T>> action)
    {
        var owner = httpContext.GetUserId();
        if (string.IsNullOrWhiteSpace(owner))
            return Unauthorized();
        try
        {
            var value = await action(owner);
            return value is ChangeRecord { State: ChangeState.Stale }
                ? Conflict(value) : Ok(value);
        }
        catch (StudioChangeNotFoundException)
        {
            return NotFound();
        }
        catch (StudioChangeConflictException error)
        {
            return Conflict(new ProblemDetails { Title = "Change conflict", Detail = error.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails { Title = "Change conflict", Detail = "The project changed. Reload the journal before retrying." });
        }
        catch (ArgumentException error)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid change", Detail = error.Message });
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            logger.LogWarning("Saved data for a Studio change is unsupported or invalid.");
            return Conflict(new ProblemDetails { Title = "Change conflict", Detail = "The saved data for this change is unsupported or invalid." });
        }
    }
}
