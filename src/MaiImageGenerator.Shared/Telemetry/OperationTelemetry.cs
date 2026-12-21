using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace MaiImageGenerator.Shared.Telemetry;

public sealed class OperationTelemetry
{
    public const string SourceName = "MaiImageGenerator.Operations";
    private static readonly ActivitySource Source = new(SourceName);
    private readonly ILogger _logger;
    private readonly string _name;
    private readonly string _stage;
    private readonly string _dependency;
    private readonly long _started = Stopwatch.GetTimestamp();

    public OperationTelemetry(ILogger logger, string name, string stage, string dependency)
    {
        _logger = logger;
        _name = name;
        _stage = stage;
        _dependency = dependency;
        logger.LogInformation("Operation {OperationName} started at {GenerationStage} ({DependencyType}).",
            name, stage, dependency);
    }

    public static string? CurrentTraceParent =>
        Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity ? activity.Id : null;

    public static Activity StartConsumerActivity(string name, string? traceParent)
    {
        var parent = traceParent is { Length: 55 } &&
            ActivityContext.TryParse(traceParent, null, isRemote: true, out var context)
            ? context
            : Activity.Current?.Context ?? default;
        if (Source.StartActivity(name, ActivityKind.Consumer, parent) is { } activity)
            return activity;

        var fallback = new Activity(name).SetIdFormat(ActivityIdFormat.W3C);
        if (parent.TraceId != default)
            fallback.SetParentId(parent.TraceId, parent.SpanId, parent.TraceFlags);
        return fallback.Start();
    }

    public static string? Id(string? value) => Guid.TryParse(value, out var id) ? id.ToString("D") : null;

    public static string? Token(string? value) =>
        value is { Length: > 0 and <= 128 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
            ? value
            : null;

    public static string? Endpoint(Uri endpoint) =>
        endpoint.Scheme is "http" or "https"
            ? new UriBuilder(endpoint.Scheme, endpoint.Host, endpoint.Port).Uri.GetLeftPart(UriPartial.Authority)
            : null;

    public static string FailureOutcome(Exception exception, CancellationToken caller) => exception switch
    {
        OperationCanceledException => caller.IsCancellationRequested ? "Canceled" : "TimedOut",
        TimeoutException => "TimedOut",
        _ => "TerminalFailure"
    };

    public void Complete(string outcome = "Succeeded") => Finish(LogLevel.Information, outcome);

    public void Fail(Exception exception, CancellationToken caller, string? outcome = null, int? status = null,
        string? requestId = null, string? errorCode = null)
    {
        outcome ??= FailureOutcome(exception, caller);
        Finish(outcome == "TerminalFailure" ? LogLevel.Error : LogLevel.Warning, outcome, exception,
            status, Token(requestId), errorCode);
    }

    public static async Task<T> TrackAsync<T>(ILogger logger, string name, string stage, string dependency,
        Func<Task<T>> action, CancellationToken cancellationToken)
    {
        var operation = new OperationTelemetry(logger, name, stage, dependency);
        try
        {
            var result = await action();
            operation.Complete();
            return result;
        }
        catch (Exception exception)
        {
            operation.Fail(exception, cancellationToken);
            throw;
        }
    }

    public static Task TrackAsync(ILogger logger, string name, string stage, string dependency, Func<Task> action,
        CancellationToken cancellationToken) =>
        TrackAsync(logger, name, stage, dependency, async () => { await action(); return true; }, cancellationToken);

    private void Finish(LogLevel level, string outcome, Exception? exception = null, int? status = null,
        string? requestId = null, string? errorCode = null)
    {
        // Exception messages, Data and file paths may contain prompts, URLs or SDK response bodies.
        var exceptionFrames = exception is null ? null : DescribeException(exception);
        _logger.Log(level,
            "Operation {OperationName} ended at {GenerationStage} ({DependencyType}) with {Outcome} after {ElapsedMs} ms. HTTP {UpstreamStatus}; request {ProviderRequestId}; code {SafeErrorCode}; exception {ExceptionFrames}",
            _name, _stage, _dependency, outcome, Stopwatch.GetElapsedTime(_started).TotalMilliseconds,
            status, requestId, Token(errorCode) ?? exception?.GetType().Name, exceptionFrames);
    }

    private static string DescribeException(Exception exception)
    {
        var pending = new Queue<Exception>();
        var frames = new List<string>();
        pending.Enqueue(exception);
        while (pending.TryDequeue(out var current) && frames.Count < 4)
        {
            frames.Add($"{current.GetType().FullName}\n{new StackTrace(current, fNeedFileInfo: false)}");
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.Take(4))
                    pending.Enqueue(inner);
            }
            else if (current.InnerException is { } inner)
            {
                pending.Enqueue(inner);
            }
        }
        return string.Join("\n", frames);
    }
}
