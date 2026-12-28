using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/projects/{projectId:guid}/assistant")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudioGenerationController(
    IHttpContextAccessor httpContext, StudioGenerationService generations) : ControllerBase
{
    [HttpGet("generation-proposals")]
    public Task<IActionResult> Read(Guid projectId, CancellationToken token) =>
        ExecuteAsync(projectId, async context => Ok(await generations.ReadAsync(context, token)));

    [HttpPost("generation-proposals")]
    [RequestSizeLimit(12 * 1024)]
    public Task<IActionResult> Propose(Guid projectId, StudioGenerationRequest request, CancellationToken token) =>
        ExecuteAsync(projectId, async context => Ok(await generations.ProposeAsync(context, request, Guid.NewGuid(), token)));

    [HttpPut("generation-proposals/{changeId:guid}/visual-selection")]
    [RequestSizeLimit(8 * 1024)]
    public Task<IActionResult> SelectVisualEntries(
        Guid projectId, Guid changeId, StudioVisualSelectionRequest request, CancellationToken token) =>
        ExecuteAsync(projectId, async context => Ok(await generations.SelectVisualEntriesAsync(context, changeId, request, token)));

    [HttpPost("changes/{changeId:guid}/confirm-generation")]
    [RequestSizeLimit(1024)]
    public Task<IActionResult> Confirm(Guid projectId, Guid changeId, CancellationToken token) =>
        ExecuteAsync(projectId, async context => Ok(await generations.ConfirmAsync(context, changeId, token)));

    [HttpPost("changes/{changeId:guid}/advance-generation")]
    [RequestSizeLimit(1024)]
    public Task<IActionResult> Advance(Guid projectId, Guid changeId, CancellationToken token) =>
        ExecuteAsync(projectId, async context => Ok(await generations.AdvanceAsync(context, changeId, token)));

    private async Task<IActionResult> ExecuteAsync(Guid projectId, Func<StudioSessionContext, Task<IActionResult>> action)
    {
        var owner = httpContext.GetUserId();
        if (string.IsNullOrWhiteSpace(owner)) return Unauthorized();
        try { return await action(StudioSessionContext.FromAuthenticatedRequest(owner, projectId)); }
        catch (StudioNotFoundException) { return NotFound(); }
        catch (StudioConflictException error) { return Conflict(new { code = error.Message }); }
        catch (ArgumentException error) { return BadRequest(new { code = "invalid_generation_proposal", detail = error.Message }); }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        { return Conflict(new { code = "project_data_invalid" }); }
    }
}
