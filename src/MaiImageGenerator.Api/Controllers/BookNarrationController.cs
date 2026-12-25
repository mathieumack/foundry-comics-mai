using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Speech;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/projects/{projectId:guid}/book/chapters/{chapterId}/narration")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class BookNarrationController(IHttpContextAccessor context, INarrationPlanSource source,
    ISpeechSynthesizer synthesizer, IOptions<SpeechOptions> options)
    : NarrationControllerBase(context, synthesizer, options)
{
    [HttpGet]
    public Task<ActionResult<NarrationPlanResponse>> Get(Guid projectId, string chapterId,
        [FromQuery] string? locale, CancellationToken cancellationToken) =>
        ReadPlan(owner => source.ChapterAsync(owner, projectId, chapterId, locale, cancellationToken));

    [HttpPost("audio")]
    [EnableRateLimiting(SpeechRateLimits.Narration)]
    [RequestSizeLimit(MaximumRequestBytes)]
    public Task<IActionResult> Audio(Guid projectId, string chapterId, NarrationAudioRequest request, CancellationToken cancellationToken) =>
        ReadAudio(request, owner => source.ChapterAsync(owner, projectId, chapterId, request.Locale, cancellationToken), cancellationToken);
}
