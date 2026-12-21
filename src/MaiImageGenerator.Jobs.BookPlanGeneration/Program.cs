using Azure.Core;
using Azure.Messaging.ServiceBus;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Jobs.BoardGeneration.Hosting;
using MaiImageGenerator.Jobs.BookPlanGeneration.Services;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Telemetry;
using MDev.Dotnet.AspNetCore.Apis.Extensions;
using MDev.Dotnet.Azure.CosmosDb.Startup;
using MDev.Dotnet.Azure.StorageAccount.Startup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenAI;
using System.ClientModel.Primitives;

const int maximumDeliveryCount = 5;

var builder = Host.CreateApplicationBuilder(args);
var credential = builder.Services.GetManagedIdentity(builder.Configuration);

builder.RegisterConfiguration()
    .RegisterCosmosDb<MaiImageGeneratorDbContext>(credential)
    .RegisterAzureStorage(credential)
    .BindConfiguration<FoundryOptions>(FoundryOptions.SectionName);

builder.Services.AddLogging(builder.Configuration, "BookPlanGenerationJob");
builder.Services.AddSingleton<TokenCredential>(credential);
var serviceBusNamespace = builder.Configuration["ServiceBus:FullyQualifiedNamespace"]
    ?? throw new InvalidOperationException("Configuration 'ServiceBus:FullyQualifiedNamespace' is required.");
var serviceBusClient = new ServiceBusClient(serviceBusNamespace, credential);
builder.Services.AddSingleton(serviceBusClient);
builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value;
    var endpoint = new Uri($"{options.Endpoint.TrimEnd('/')}/openai/v1/");
    var authenticationPolicy = new BearerTokenPolicy(
        serviceProvider.GetRequiredService<TokenCredential>(),
        "https://ai.azure.com/.default");
#pragma warning disable OPENAI001 // Required for Entra ID token authentication with the OpenAI v1 endpoint.
    return new OpenAIClient(authenticationPolicy, new OpenAIClientOptions { Endpoint = endpoint });
#pragma warning restore OPENAI001
});
builder.Services.AddScoped<BookPlanGenerationService>();

using var host = builder.Build();

await host.StartAsync();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("MaiImageGenerator.BookPlanGenerationJob");
var jobsQueueName = builder.Configuration["ServiceBus:JobsQueueName"] ?? "book-plan-jobs";
await using var jobsQueue = serviceBusClient.CreateReceiver(
    jobsQueueName,
    new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.PeekLock });

var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
var queueMessage = await OperationTelemetry.TrackAsync(logger, "ReceiveBookPlan", "Receive", "Queue",
    () => jobsQueue.ReceiveMessageAsync(TimeSpan.FromSeconds(30), stopping), stopping);
if (queueMessage is null)
{
    logger.LogInformation("No book plan generation message is available.");
    await host.StopAsync();
    return 0;
}

using var processingCancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping);
using var renewalCancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping);
using var deliveryScope = logger.BeginScope("QueueSequenceNumber:{QueueSequenceNumber} DeliveryCount:{DeliveryCount}",
    queueMessage.SequenceNumber, queueMessage.DeliveryCount);
Task renewalTask = Task.CompletedTask;
System.Diagnostics.Activity? activity = null;
IDisposable? operationScope = null;
OperationTelemetry? processing = null;
try
{
    var request = queueMessage.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()
        ?? throw new InvalidDataException("The queue message body is empty.");
    activity = OperationTelemetry.StartConsumerActivity("Process book plan generation message", request.TraceParent);
    operationScope = logger.BeginScope("OperationId:{OperationId} ProjectId:{ProjectId}",
        OperationTelemetry.Id(request.RequestId), OperationTelemetry.Id(request.ProjectId));
    processing = new OperationTelemetry(logger, "ProcessBookPlanMessage", "Dispatch", "Queue");
    renewalTask = RenewMessageLockAsync(jobsQueue, queueMessage, processingCancellation, renewalCancellation.Token, logger);
    using var scope = host.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<BookPlanGenerationService>()
        .ProcessAsync(request, processingCancellation.Token);
    renewalCancellation.Cancel();
    await ObserveRenewalAsync(renewalTask);
    await OperationTelemetry.TrackAsync(logger, "SettleBookPlanDelivery", "Complete", "Queue",
        () => jobsQueue.CompleteMessageAsync(queueMessage, CancellationToken.None), CancellationToken.None);
    processing.Complete("Acknowledged");
}
catch (OperationCanceledException exception) when (stopping.IsCancellationRequested)
{
    renewalCancellation.Cancel();
    await ObserveRenewalAsync(renewalTask);
    processing?.Fail(exception, stopping);
    await OperationTelemetry.TrackAsync(logger, "SettleBookPlanDelivery", "Abandon", "Queue",
        () => jobsQueue.AbandonMessageAsync(queueMessage, cancellationToken: CancellationToken.None), CancellationToken.None);
    return 0;
}
catch (Exception exception)
{
    renewalCancellation.Cancel();
    await ObserveRenewalAsync(renewalTask);
    var deadLetter = queueMessage.DeliveryCount >= maximumDeliveryCount;
    processing ??= new OperationTelemetry(logger, "ProcessBookPlanMessage", "Decode", "Queue");
    processing.Fail(exception, processingCancellation.Token, deadLetter ? "TerminalFailure" : "RetryScheduled",
        errorCode: exception is OperationCanceledException
            ? OperationTelemetry.FailureOutcome(exception, processingCancellation.Token) : null);
    if (deadLetter)
    {
        await OperationTelemetry.TrackAsync(logger, "SettleBookPlanDelivery", "DeadLetter", "Queue",
            () => jobsQueue.DeadLetterMessageAsync(queueMessage, "MaximumDeliveryCountExceeded",
                exception.GetType().Name, CancellationToken.None), CancellationToken.None);
    }
    else
    {
        await OperationTelemetry.TrackAsync(logger, "SettleBookPlanDelivery", "Abandon", "Queue",
            () => jobsQueue.AbandonMessageAsync(queueMessage, cancellationToken: CancellationToken.None), CancellationToken.None);
    }

    return 1;
}
finally
{
    operationScope?.Dispose();
    activity?.Dispose();
    await host.StopAsync(CancellationToken.None);
}
return 0;

static async Task RenewMessageLockAsync(
    ServiceBusReceiver receiver,
    ServiceBusReceivedMessage message,
    CancellationTokenSource processingCancellation,
    CancellationToken renewalCancellation,
    ILogger logger)
{
    var delay = TimeSpan.FromMinutes(2);
    while (!renewalCancellation.IsCancellationRequested)
    {
        try
        {
            await Task.Delay(delay, renewalCancellation);
            await receiver.RenewMessageLockAsync(message, renewalCancellation);
            delay = TimeSpan.FromMinutes(2);
        }
        catch (OperationCanceledException) when (renewalCancellation.IsCancellationRequested)
        {
            return;
        }
        catch (ServiceBusException exception) when (
            exception.IsTransient &&
            message.LockedUntil > DateTimeOffset.UtcNow.AddSeconds(15))
        {
            logger.LogWarning("Transient failure renewing the lock for delivery {QueueSequenceNumber}: {SafeErrorCode}.",
                message.SequenceNumber, exception.Reason);
            delay = TimeSpan.FromSeconds(5);
        }
        catch (Exception exception)
        {
            logger.LogError("Lost the lock for delivery {QueueSequenceNumber}; cancelling generation ({SafeErrorCode}).",
                message.SequenceNumber, exception.GetType().Name);
            processingCancellation.Cancel();
            return;
        }
    }
}

static async Task ObserveRenewalAsync(Task renewalTask)
{
    try
    {
        await renewalTask;
    }
    catch (OperationCanceledException)
    {
    }
}
