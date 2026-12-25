using System.Globalization;
using System.Threading.RateLimiting;
using MaiImageGenerator.Api.Configuration;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Services;

public static class SpeechRateLimits
{
    public const string Dictation = "dictation";
    public const string Narration = "narration";

    public static void Configure(RateLimiterOptions limiter)
    {
        limiter.RejectionStatusCode = 429;
        limiter.AddPolicy(Dictation, context =>
        {
            var owner = context.RequestServices.GetRequiredService<IHttpContextAccessor>().GetUserId();
            return string.IsNullOrWhiteSpace(owner) ? RateLimitPartition.GetNoLimiter("anonymous") :
            RateLimitPartition.GetFixedWindowLimiter(owner,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = context.RequestServices.GetRequiredService<IOptions<SpeechOptions>>().Value.Dictation.RequestsPerMinutePerUser,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });
        });
        // Both board and chapter audio share this owner partition and quota.
        limiter.AddPolicy(Narration, context =>
        {
            var owner = context.RequestServices.GetRequiredService<IHttpContextAccessor>().GetUserId();
            return string.IsNullOrWhiteSpace(owner) ? RateLimitPartition.GetNoLimiter("anonymous") :
                RateLimitPartition.GetFixedWindowLimiter(owner, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = context.RequestServices.GetRequiredService<IOptions<SpeechOptions>>().Value.Narration.RequestsPerMinutePerUser,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });
        });
        limiter.OnRejected = async (context, token) =>
        {
            var delay = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry) ? retry : TimeSpan.FromMinutes(1);
            context.HttpContext.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(delay.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == Narration)
            {
                context.HttpContext.Response.Headers.CacheControl = "private, no-store";
                SpeechTelemetry.NarrationOutcome("rate_limited");
            }
            else SpeechTelemetry.Outcome("rate_limited");
            await context.HttpContext.Response.WriteAsJsonAsync(
                new Microsoft.AspNetCore.Mvc.ProblemDetails
                {
                    Status = 429, Title = "rate_limited", Extensions = { ["code"] = "rate_limited" }
                }, token);
        };
    }
}
