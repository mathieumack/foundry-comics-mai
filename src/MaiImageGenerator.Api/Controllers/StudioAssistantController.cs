using System.Text.Json;
using MaiImageGenerator.Api.Services;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/projects/{projectId:guid}/assistant")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudioAssistantController(IHttpContextAccessor httpContext, StudioTurnService turns) : ControllerBase
{
    public static void ConfigureModelBinding(ApiBehaviorOptions options)
    {
        var previous = options.InvalidModelStateResponseFactory;
        options.InvalidModelStateResponseFactory = context =>
        {
            var path = context.HttpContext.Request.Path.Value ?? "";
            if (!path.EndsWith("/assistant/turns", StringComparison.Ordinal) &&
                !path.Contains("/assistant/turns/", StringComparison.Ordinal) &&
                !path.EndsWith("/assistant/conversation", StringComparison.Ordinal))
                return previous(context);
            if (string.IsNullOrWhiteSpace(context.HttpContext.RequestServices.GetRequiredService<IHttpContextAccessor>().GetUserId()))
                return new UnauthorizedResult();
            var tooLarge = context.HttpContext.Request.ContentLength > 12 * 1024 ||
                context.ModelState.Values.SelectMany(value => value.Errors)
                    .Any(error => error.Exception is BadHttpRequestException { StatusCode: 413 });
            return new ObjectResult(new { code = tooLarge ? "request_too_large" : "invalid_turn" })
            { StatusCode = tooLarge ? 413 : 400 };
        };
    }

    [HttpGet("conversation")]
    public Task<IActionResult> Read(Guid projectId, CancellationToken token) =>
        ExecuteAsync(projectId, async context => Ok(await turns.ReadAsync(context, token)));

    [HttpGet("turns/{clientTurnId:guid}")]
    public Task<IActionResult> ReadTurn(Guid projectId, Guid clientTurnId, CancellationToken token) =>
        ExecuteAsync(projectId, async context => Ok(await turns.ReadTurnAsync(context, clientTurnId, token)));

    [HttpDelete("conversation")]
    [RequestSizeLimit(1024)]
    public Task<IActionResult> Delete(Guid projectId, [FromQuery] bool confirmed, CancellationToken token) =>
        ExecuteAsync(projectId, async context =>
        {
            if (!confirmed) return BadRequest(new { code = "confirmation_required" });
            await turns.DeleteAsync(context, token);
            return NoContent();
        });

    [HttpPost("turns")]
    [RequestSizeLimit(12 * 1024)]
    [EnableRateLimiting(StudioRateLimits.Policy)]
    public Task<IActionResult> Turn(Guid projectId, StudioTurnRequest request, CancellationToken token) =>
        ExecuteAsync(projectId, async context =>
        {
            await turns.RunAsync(context, request, async (item, cancellation) =>
            {
                if (!Response.HasStarted)
                {
                    Response.ContentType = "text/event-stream";
                    Response.Headers.CacheControl = "private, no-store";
                    Response.Headers["X-Accel-Buffering"] = "no";
                }
                await Response.WriteAsync($"id: {request.ClientTurnId:D}:{item.Sequence}\nevent: {item.Type}\ndata: {JsonSerializer.Serialize(item.Data, JsonSerializerOptions.Web)}\n\n", cancellation);
                await Response.Body.FlushAsync(cancellation);
            }, token);
            return new EmptyResult();
        });

    [HttpPost("turns/{clientTurnId:guid}/preparation")]
    [RequestSizeLimit(1024)]
    public Task<IActionResult> Refresh(Guid projectId, Guid clientTurnId, CancellationToken token) =>
        ExecuteAsync(projectId, async context => Ok(await turns.RefreshPreparationAsync(context, clientTurnId, token)));

    [HttpPost("turns/{clientTurnId:guid}/prepare")]
    [RequestSizeLimit(1024)]
    public Task<IActionResult> ConfirmPreparation(Guid projectId, Guid clientTurnId, CancellationToken token) =>
        ExecuteAsync(projectId, async context => Ok(await turns.ConfirmPreparationAsync(context, clientTurnId, token)));

    [HttpPost("turns/{clientTurnId:guid}/book-recovery")]
    [RequestSizeLimit(1024)]
    public Task<IActionResult> RecoverBookPreparation(Guid projectId, Guid clientTurnId, StudioBookRecoveryRequest request,
        CancellationToken token) =>
        ExecuteAsync(projectId, async context => Ok(await turns.RecoverBookPreparationAsync(context, clientTurnId, request, token)));

    private async Task<IActionResult> ExecuteAsync(Guid projectId, Func<StudioSessionContext, Task<IActionResult>> action)
    {
        var owner = httpContext.GetUserId();
        if (string.IsNullOrWhiteSpace(owner)) return Unauthorized();
        try { return await action(StudioSessionContext.FromAuthenticatedRequest(owner, projectId)); }
        catch (StudioNotFoundException) when (!Response.HasStarted) { return NotFound(); }
        catch (StudioConflictException error) when (!Response.HasStarted) { return Conflict(new { code = error.Message }); }
        catch (ArgumentException) when (!Response.HasStarted) { return BadRequest(new { code = "invalid_turn" }); }
        catch (Exception error) when (!Response.HasStarted && error is JsonException or InvalidDataException)
        {
            return Conflict(new { code = "project_data_invalid" });
        }
    }
}
