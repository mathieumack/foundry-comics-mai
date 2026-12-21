using System.Diagnostics;
using System.Text.Json;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Services;
using MaiImageGenerator.Shared.Telemetry;
using Microsoft.Extensions.Logging;

namespace MaiImageGenerator.Tests;

public sealed class OperationTelemetryTests
{
    [Fact]
    public async Task AwaitedSuccessEmitsStructuredStartAndTerminalEvents()
    {
        var logger = new RecordingLogger();
        var result = await OperationTelemetry.TrackAsync(logger, "TestOperation", "Read", "Database",
            () => Task.FromResult(42), CancellationToken.None);

        Assert.Equal(42, result);
        Assert.Collection(logger.Events,
            start => Assert.False(start.ContainsKey("Outcome")),
            terminal =>
            {
                Assert.Equal("TestOperation", terminal["OperationName"]);
                Assert.Equal("Read", terminal["GenerationStage"]);
                Assert.Equal("Database", terminal["DependencyType"]);
                Assert.Equal("Succeeded", terminal["Outcome"]);
                Assert.InRange(Assert.IsType<double>(terminal["ElapsedMs"]), 0, double.MaxValue);
            });
    }

    [Theory]
    [InlineData("Canceled")]
    [InlineData("TimedOut")]
    [InlineData("TerminalFailure")]
    public async Task AwaitedFailuresAreObservedAndLoggedWithoutExceptionContents(string outcome)
    {
        var logger = new RecordingLogger();
        using var caller = new CancellationTokenSource();
        if (outcome == "Canceled")
            caller.Cancel();

        const string privateData = "private-prompt https://example.test/download?sig=private-value";
        var inner = new HttpRequestException(privateData);
        Exception original = outcome == "TerminalFailure"
            ? new InvalidOperationException(privateData, inner)
            : new OperationCanceledException(privateData, inner);
        var thrown = await Record.ExceptionAsync(() =>
            OperationTelemetry.TrackAsync(logger, "TestOperation", "Send", "Queue",
                () => Task.FromException(original), caller.Token));

        Assert.Same(original, thrown);
        var terminal = Assert.Single(logger.Events, item => item.ContainsKey("Outcome"));
        Assert.Equal(outcome, terminal["Outcome"]);
        Assert.Contains(nameof(HttpRequestException), Assert.IsType<string>(terminal["ExceptionFrames"]));
        Assert.DoesNotContain("private-", JsonSerializer.Serialize(terminal));
    }

    [Fact]
    public async Task RetrySchedulingIsVisibleWithoutLoggingProviderPayload()
    {
        var logger = new RecordingLogger();
        var coordinator = new ImageGenerationCoordinator(new FoundryOptions
        {
            ImageRetryCount = 1,
            ImageRetryBaseDelayMilliseconds = 1
        }, logger);
        var attempt = 0;
        var result = await coordinator.ExecuteWithRetryAsync("panel",
            _ => ++attempt == 1
                ? Task.FromException<int>(new HttpRequestException("private-provider-response"))
                : Task.FromResult(42),
            exception => exception is HttpRequestException, _ => false, CancellationToken.None);

        Assert.Equal(42, result);
        Assert.Equal(2, attempt);
        var retry = Assert.Single(logger.Events);
        Assert.Equal("RetryScheduled", retry["Outcome"]);
        Assert.Equal(1d, retry["RetryDelayMs"]);
        Assert.DoesNotContain("private-provider-response", JsonSerializer.Serialize(retry));
    }

    [Fact]
    public void NotificationActivityKeepsTheProducerTraceThroughSerializedMessages()
    {
        string? traceParent;
        ActivityTraceId traceId;
        ActivitySpanId producerSpan;
        using (var producer = new Activity("API").SetIdFormat(ActivityIdFormat.W3C).Start())
        {
            traceParent = OperationTelemetry.CurrentTraceParent;
            traceId = producer.TraceId;
            producerSpan = producer.SpanId;
        }

        var queued = BinaryData.FromObjectAsJson(new BoardGenerationRequestMessage { TraceParent = traceParent });
        PanelGenerationCompleted notification;
        ActivitySpanId workerSpan;
        using (var worker = OperationTelemetry.StartConsumerActivity(
                   "Worker", queued.ToObjectFromJson<BoardGenerationRequestMessage>()!.TraceParent))
        {
            Assert.Equal(producerSpan, worker.ParentSpanId);
            workerSpan = worker.SpanId;
            notification = new PanelGenerationCompleted("not-logged", Guid.NewGuid().ToString("D"), 1,
                OperationTelemetry.CurrentTraceParent);
        }

        var delivered = BinaryData.FromObjectAsJson(notification).ToObjectFromJson<PanelGenerationCompleted>()!;
        using var callback = OperationTelemetry.StartConsumerActivity("Callback", delivered.TraceParent);
        Assert.Equal(traceId, callback.TraceId);
        Assert.Equal(workerSpan, callback.ParentSpanId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-w3c-trace-with-private-data")]
    [InlineData("00-00000000000000000000000000000000-0000000000000000-01")]
    public void MissingOrMalformedCorrelationDoesNotReplaceTheCurrentTrace(string? traceParent)
    {
        using var current = new Activity("Transport").SetIdFormat(ActivityIdFormat.W3C).Start();
        using var worker = OperationTelemetry.StartConsumerActivity("Worker", traceParent);

        Assert.Equal(current.TraceId, worker.TraceId);
        Assert.Equal(current.SpanId, worker.ParentSpanId);
        Assert.Equal(worker.Id, OperationTelemetry.CurrentTraceParent);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<Dictionary<string, object?>> Events { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Assert.Null(exception);
            Events.Add(Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(state)
                .ToDictionary(item => item.Key, item => item.Value));
        }
    }
}
