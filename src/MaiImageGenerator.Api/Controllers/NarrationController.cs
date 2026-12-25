using System.Globalization;
using System.Text.Json;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Speech;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/projects/{projectId:guid}/boards/{boardId:guid}/narration")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class NarrationController(IHttpContextAccessor context, INarrationPlanSource source,
    ISpeechSynthesizer synthesizer, IOptions<SpeechOptions> options)
    : NarrationControllerBase(context, synthesizer, options)
{
    [HttpGet]
    public Task<ActionResult<NarrationPlanResponse>> Get(Guid projectId, Guid boardId,
        [FromQuery] string? locale, CancellationToken cancellationToken) =>
        ReadPlan(owner => source.BoardAsync(owner, projectId, boardId, locale, cancellationToken));

    [HttpPost("audio")]
    [EnableRateLimiting(SpeechRateLimits.Narration)]
    [RequestSizeLimit(MaximumRequestBytes)]
    public Task<IActionResult> Audio(Guid projectId, Guid boardId, NarrationAudioRequest request, CancellationToken cancellationToken) =>
        ReadAudio(request, owner => source.BoardAsync(owner, projectId, boardId, request.Locale, cancellationToken), cancellationToken);
}

public abstract class NarrationControllerBase(IHttpContextAccessor context, ISpeechSynthesizer synthesizer,
    IOptions<SpeechOptions> options) : ControllerBase
{
    public const int MaximumRequestBytes = 1024;

    public static void ConfigureModelBinding(ApiBehaviorOptions options)
    {
        var existing = options.InvalidModelStateResponseFactory;
        options.InvalidModelStateResponseFactory = action =>
        {
            if (action.ActionDescriptor is not Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor descriptor ||
                !typeof(NarrationControllerBase).IsAssignableFrom(descriptor.ControllerTypeInfo))
                return existing(action);
            action.HttpContext.Response.Headers.CacheControl = "private, no-store";
            if (string.IsNullOrWhiteSpace(action.HttpContext.RequestServices.GetRequiredService<IHttpContextAccessor>().GetUserId()))
                return new UnauthorizedResult();
            var tooLarge = action.HttpContext.Request.ContentLength > MaximumRequestBytes ||
                action.ModelState.Values.SelectMany(value => value.Errors)
                    .Any(error => error.Exception is BadHttpRequestException { StatusCode: 413 });
            return ProblemResult(tooLarge ? 413 : 400, "narration_invalid_request");
        };
    }

    protected async Task<ActionResult<NarrationPlanResponse>> ReadPlan(Func<string, Task<NarrationPlan?>> load)
    {
        var owner = context.GetUserId();
        if (string.IsNullOrWhiteSpace(owner)) return Unauthorized();
        Response.Headers.CacheControl = "private, no-store";
        try
        {
            // Transcript-only: deliberately available when synthesis is disabled.
            var plan = await load(owner);
            return plan is null ? NotFound() :
                Ok(new NarrationPlanResponse(plan.Locale, plan.Hash,
                    plan.Units.Select(unit => new NarrationUnitResponse(unit.Number, unit.Text, unit.Hash)).ToArray()));
        }
        catch (SpeechException error) { return Failure(error); }
        catch (Exception error) when (error is InvalidDataException or JsonException or ArgumentException)
        { return ProblemResult(503, "narration_unavailable"); }
    }

    protected async Task<IActionResult> ReadAudio(NarrationAudioRequest request, Func<string, Task<NarrationPlan?>> load, CancellationToken token)
    {
        var owner = context.GetUserId();
        if (string.IsNullOrWhiteSpace(owner)) return Unauthorized();
        Response.Headers.CacheControl = "private, no-store";
        if (request is null || request.UnitNumber < 1 || string.IsNullOrWhiteSpace(request.Locale) ||
            request.Locale.Length > 16 || string.IsNullOrWhiteSpace(request.PlanHash) || request.PlanHash.Length > 128)
            return ProblemResult(400, "narration_invalid_request");
        try
        {
            var plan = await load(owner);
            if (plan is null) return NotFound();
            var unit = plan.Units.SingleOrDefault(item => item.Number == request.UnitNumber);
            if (unit is null) return NotFound();
            if (!options.Value.Narration.Enabled) return ProblemResult(503, "narration_unavailable");
            // Entire plan identity, not unit.Hash: changes anywhere invalidate an old playlist.
            if (!string.Equals(plan.Hash, request.PlanHash, StringComparison.Ordinal)) return ProblemResult(409, "narration_stale");
            if (unit.Text.Length > options.Value.Narration.MaxCharacters) return ProblemResult(422, "narration_too_long");
            var (_, voice) = NarrationConfiguration.Resolve(options.Value.Narration, plan.Locale);
            var audio = await synthesizer.SynthesizeAsync(
                NarrationSsml.Build(unit, voice, options.Value.Narration.Model, plan.Locale), token);
            return File(audio.Content, "audio/mpeg");
        }
        catch (SpeechException error) when (!options.Value.Narration.Enabled &&
            error.Code is "narration_empty" or "narration_too_long")
        { return ProblemResult(503, "narration_unavailable"); }
        catch (SpeechException error) { return Failure(error); }
        catch (Exception error) when (error is InvalidDataException or JsonException or ArgumentException)
        { return ProblemResult(503, "narration_unavailable"); }
    }

    private ObjectResult Failure(SpeechException error)
    {
        if (error.RetryAfter is { } retry)
            Response.Headers.RetryAfter = Math.Ceiling(MaiSpeechSynthesizer.BoundRetryAfter(retry).TotalSeconds)
                .ToString(CultureInfo.InvariantCulture);
        return ProblemResult(error.Status, error.Code);
    }

    private static ObjectResult ProblemResult(int status, string code)
    {
        SpeechTelemetry.NarrationOutcome(code);
        return new(new ProblemDetails { Status = status, Title = code, Extensions = { ["code"] = code } }) { StatusCode = status };
    }
}
