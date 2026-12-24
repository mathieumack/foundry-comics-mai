using MaiImageGenerator.Shared.Services;

namespace MaiImageGenerator.Shared.Generation;

public enum FoundryGenerationFailureKind { Unspecified, ContentSafetyRejected, InvalidOutput }

public sealed class FoundryGenerationException : Exception, IImageGenerationRetryAfter
{
    public FoundryGenerationException(string message, int? upstreamStatusCode = null)
        : base(message)
    {
        UpstreamStatusCode = upstreamStatusCode;
    }

    public FoundryGenerationException(
        string message,
        Exception innerException,
        int? upstreamStatusCode = null)
        : base(message, innerException)
    {
        UpstreamStatusCode = upstreamStatusCode;
    }

    public int? UpstreamStatusCode { get; }
    public FoundryGenerationFailureKind FailureKind { get; init; }
    public TimeSpan? RetryAfter { get; init; }
}
