using System.Globalization;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Speech;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/speech")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SpeechController(IHttpContextAccessor context, ProjectService projects,
    ISpeechTranscriber transcriber, IOptions<SpeechOptions> options) : ControllerBase
{
    public const int MaximumRequestBytes = WavAudio.MaximumBytes;

    public static void ConfigureModelBinding(ApiBehaviorOptions options)
    {
        var existing = options.InvalidModelStateResponseFactory;
        options.InvalidModelStateResponseFactory = context =>
        {
            if (context.HttpContext.Request.Path != "/api/speech/transcriptions") return existing(context);
            if (string.IsNullOrWhiteSpace(context.HttpContext.RequestServices.GetRequiredService<IHttpContextAccessor>().GetUserId()))
                return new UnauthorizedResult();
            var tooLarge = context.HttpContext.Request.ContentLength > MaximumRequestBytes ||
                context.ModelState.Values.SelectMany(value => value.Errors)
                    .Any(error => error.Exception is BadHttpRequestException { StatusCode: 413 });
            var status = tooLarge ? 413 : 400;
            var code = tooLarge ? "audio_too_long" : "invalid_audio";
            SpeechTelemetry.Outcome(code);
            return new ObjectResult(new ProblemDetails { Status = status, Title = code, Extensions = { ["code"] = code } })
            { StatusCode = status };
        };
    }

    [HttpGet("capabilities")]
    public ActionResult<SpeechCapabilities> Capabilities() =>
        string.IsNullOrWhiteSpace(context.GetUserId()) ? Unauthorized() :
        Ok(new SpeechCapabilities(new(options.Value.Dictation.Enabled, options.Value.Dictation.MaxAudioSeconds),
            new(options.Value.Narration.Enabled, options.Value.Narration.Voices.Keys.Order(StringComparer.Ordinal).ToArray())));

    [HttpPost("transcriptions")]
    [EnableRateLimiting(SpeechRateLimits.Dictation)]
    [RequestSizeLimit(MaximumRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaximumRequestBytes, MemoryBufferThreshold = MaximumRequestBytes)]
    public async Task<ActionResult<TranscriptionResponse>> Transcribe(
        [FromForm] TranscriptionRequest request, CancellationToken cancellationToken)
    {
        var owner = context.GetUserId();
        if (string.IsNullOrWhiteSpace(owner)) return Unauthorized();
        if (!options.Value.Dictation.Enabled) return Failure(503, "dictation_unavailable");
        if (request.Audio is null) return Failure(400, "invalid_audio");
        if (request.Audio.Length > MaximumRequestBytes) return Failure(413, "audio_too_long");
        if (request.Locale is not null && !System.Text.RegularExpressions.Regex.IsMatch(request.Locale, "^[a-z]{2,3}$"))
            return Failure(400, "invalid_audio");

        var phrases = DictationPhraseBuilder.Build(null, [], options.Value.Dictation);
        if (request.ProjectId is { } projectId)
        {
            var project = await projects.FindAsync(owner, projectId, cancellationToken);
            if (project is null) return NotFound();
            phrases = DictationPhraseBuilder.Build(project, options.Value.Dictation);
        }
        await using var audio = request.Audio.OpenReadStream();
        if (!WavAudio.TryRead(audio, options.Value.Dictation.MaxAudioSeconds, out var info, out var problem))
            return Failure(problem.Status, problem.Code);
        SpeechTelemetry.AudioSeconds(info.DurationMilliseconds);
        try
        {
            var transcript = await transcriber.TranscribeAsync(audio, request.Locale, phrases, cancellationToken);
            SpeechTelemetry.Outcome("ok");
            return Ok(new TranscriptionResponse(transcript.Text, transcript.Language, info.DurationMilliseconds));
        }
        catch (SpeechException error)
        {
            if (error.RetryAfter is { } retry)
                Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(retry.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return Failure(error.Status, error.Code);
        }
    }

    private ObjectResult Failure(int status, string code)
    {
        SpeechTelemetry.Outcome(code);
        return new(new ProblemDetails { Status = status, Title = code, Extensions = { ["code"] = code } }) { StatusCode = status };
    }
}

public sealed class TranscriptionRequest
{
    public IFormFile? Audio { get; init; }
    public Guid? ProjectId { get; init; }
    public string? Locale { get; init; }
}
