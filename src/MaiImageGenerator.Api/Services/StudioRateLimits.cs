using System.Globalization;
using System.Threading.RateLimiting;
using MaiImageGenerator.Api.Configuration;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Services;

public static class StudioRateLimits
{
    public const string Policy = "studio-turns";
    public static void Configure(RateLimiterOptions limiter)
    {
        limiter.AddPolicy(Policy, context =>
        {
            var options = context.RequestServices.GetRequiredService<IOptions<StudioOptions>>().Value;
            var owner = context.RequestServices.GetRequiredService<IHttpContextAccessor>().GetUserId();
            return !options.Enabled || string.IsNullOrWhiteSpace(owner)
                ? RateLimitPartition.GetNoLimiter("disabled")
                : RateLimitPartition.GetFixedWindowLimiter(owner, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = options.RequestsPerMinutePerUser, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                });
        });
        var previous = limiter.OnRejected;
        limiter.OnRejected = async (context, token) =>
        {
            if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName != Policy)
            {
                if (previous is not null) await previous(context, token);
                return;
            }
            context.HttpContext.Response.StatusCode = 429;
            context.HttpContext.Response.Headers.CacheControl = "private, no-store";
            var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry) ? retry.TotalSeconds : 60;
            context.HttpContext.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(seconds)).ToString(CultureInfo.InvariantCulture);
            await context.HttpContext.Response.WriteAsJsonAsync(new { code = "rate_limited" }, token);
        };
    }
}
