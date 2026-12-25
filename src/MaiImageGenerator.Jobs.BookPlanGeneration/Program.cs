using Azure.Core;
using Azure.Messaging.ServiceBus;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Jobs.BoardGeneration.Hosting;
using MaiImageGenerator.Jobs.BookPlanGeneration.Services;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Services;
using MaiImageGenerator.Shared.Telemetry;
using MDev.Dotnet.AspNetCore.Apis.Extensions;
using MDev.Dotnet.Azure.CosmosDb.Startup;
using MDev.Dotnet.Azure.StorageAccount.Startup;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenAI;
using System.ClientModel.Primitives;

const int maximumDeliveryCount = 5;

var builder = Host.CreateApplicationBuilder(args);
var credential = builder.Services.GetManagedIdentity(builder.Configuration);
var preparationMode = builder.Configuration.GetValue<bool>("ServiceBus:ComicPreparationWorker");
var workerName = preparationMode ? "ComicPreparationJob" : "BookPlanGenerationJob";

builder.RegisterConfiguration()
    .RegisterCosmosDb<MaiImageGeneratorDbContext>(credential)
    .RegisterAzureStorage(credential)
    .BindConfiguration<FoundryOptions>(FoundryOptions.SectionName);

builder.Services.AddLogging(builder.Configuration, workerName);
builder.Services.AddSingleton<TokenCredential>(credential);
var serviceBusNamespace = builder.Configuration["ServiceBus:FullyQualifiedNamespace"]
    ?? throw new InvalidOperationException("Configuration 'ServiceBus:FullyQualifiedNamespace' is required.");
var serviceBusClient = new ServiceBusClient(serviceBusNamespace, credential);
builder.Services.AddSingleton(serviceBusClient);
OpenAIClient CreateFoundryClient(IServiceProvider serviceProvider, bool disableRetries)
{
    var options = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value;
    var endpoint = new Uri($"{options.Endpoint.TrimEnd('/')}/openai/v1/");
    var authenticationPolicy = new BearerTokenPolicy(
        serviceProvider.GetRequiredService<TokenCredential>(),
        "https://ai.azure.com/.default");
#pragma warning disable OPENAI001 // Required for Entra ID token authentication with the OpenAI v1 endpoint.
    var clientOptions = new OpenAIClientOptions { Endpoint = endpoint };
    if (disableRetries)
        clientOptions.RetryPolicy = new ClientRetryPolicy(maxRetries: 0);
    return new OpenAIClient(authenticationPolicy, clientOptions);
#pragma warning restore OPENAI001
}
builder.Services.AddSingleton(serviceProvider => CreateFoundryClient(serviceProvider, preparationMode));
builder.Services.AddKeyedSingleton<OpenAIClient>("book-kickoff",
    (serviceProvider, _) => CreateFoundryClient(serviceProvider, disableRetries: true));
builder.Services.AddScoped<IBookPlanGenerationStore, BookPlanGenerationStore>();
builder.Services.AddScoped<BookPlanGenerationService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IComicPreparationStore, ComicPreparationStore>();
builder.Services.AddScoped<ComicPreparationWorker>();
builder.Services.AddSingleton(serviceProvider =>
{
    var model = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value.PromptModel;
    return new ComicScriptCreator(serviceProvider.GetRequiredService<OpenAIClient>().GetChatClient(model), model);
});
builder.Services.AddSingleton(serviceProvider =>
{
    var model = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value.PromptModel;
    return new ComicScriptReviewer(serviceProvider.GetRequiredService<OpenAIClient>().GetChatClient(model), model);
});

using var host = builder.Build();

await host.StartAsync();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger($"MaiImageGenerator.{workerName}");
var jobsQueueName = builder.Configuration["ServiceBus:JobsQueueName"] ??
    (preparationMode ? ComicPreparationMessage.QueueName : "book-plan-jobs");
var operation = preparationMode ? "ComicPreparation" : "BookPlan";
await using var jobsQueue = serviceBusClient.CreateReceiver(
    jobsQueueName,
    new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.PeekLock });

var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
var queueMessage = await OperationTelemetry.TrackAsync(logger, $"Receive{operation}", "Receive", "Queue",
    () => jobsQueue.ReceiveMessageAsync(TimeSpan.FromSeconds(30), stopping), stopping);
if (queueMessage is null)
{
    logger.LogInformation("No {Operation} message is available.", operation);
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
    using var scope = host.Services.CreateScope();
    if (preparationMode)
    {
        var request = queueMessage.Body.ToObjectFromJson<ComicPreparationMessage>()
            ?? throw new InvalidDataException("The queue message body is empty.");
        activity = OperationTelemetry.StartConsumerActivity("Process comic preparation message", request.TraceParent);
        operationScope = logger.BeginScope("OperationId:{OperationId} ProjectId:{ProjectId}", request.StageId, request.ProjectId);
        processing = new OperationTelemetry(logger, $"Process{operation}Message", "Dispatch", "Queue");
        renewalTask = RenewMessageLockAsync(jobsQueue, queueMessage, processingCancellation, renewalCancellation.Token, logger);
        await scope.ServiceProvider.GetRequiredService<ComicPreparationWorker>().ProcessAsync(request, processingCancellation.Token);
    }
    else
    {
        var request = queueMessage.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()
            ?? throw new InvalidDataException("The queue message body is empty.");
        activity = OperationTelemetry.StartConsumerActivity("Process book plan generation message", request.TraceParent);
        operationScope = logger.BeginScope("OperationId:{OperationId} ProjectId:{ProjectId}",
            OperationTelemetry.Id(request.RequestId), OperationTelemetry.Id(request.ProjectId));
        processing = new OperationTelemetry(logger, $"Process{operation}Message", "Dispatch", "Queue");
        renewalTask = RenewMessageLockAsync(jobsQueue, queueMessage, processingCancellation, renewalCancellation.Token, logger);
        await scope.ServiceProvider.GetRequiredService<BookPlanGenerationService>().ProcessAsync(request, processingCancellation.Token);
    }
    renewalCancellation.Cancel();
    await ObserveRenewalAsync(renewalTask);
    await OperationTelemetry.TrackAsync(logger, $"Settle{operation}Delivery", "Complete", "Queue",
        () => jobsQueue.CompleteMessageAsync(queueMessage, CancellationToken.None), CancellationToken.None);
    processing.Complete("Acknowledged");
}
catch (OperationCanceledException exception) when (stopping.IsCancellationRequested)
{
    renewalCancellation.Cancel();
    await ObserveRenewalAsync(renewalTask);
    processing?.Fail(exception, stopping);
    await OperationTelemetry.TrackAsync(logger, $"Settle{operation}Delivery", "Abandon", "Queue",
        () => jobsQueue.AbandonMessageAsync(queueMessage, cancellationToken: CancellationToken.None), CancellationToken.None);
    return 0;
}
catch (Exception exception)
{
    renewalCancellation.Cancel();
    await ObserveRenewalAsync(renewalTask);
    var deadLetter = queueMessage.DeliveryCount >= maximumDeliveryCount;
    processing ??= new OperationTelemetry(logger, $"Process{operation}Message", "Decode", "Queue");
    processing.Fail(exception, processingCancellation.Token, deadLetter ? "TerminalFailure" : "RetryScheduled",
        errorCode: exception is OperationCanceledException
            ? OperationTelemetry.FailureOutcome(exception, processingCancellation.Token) : null);
    if (deadLetter)
    {
        await OperationTelemetry.TrackAsync(logger, $"Settle{operation}Delivery", "DeadLetter", "Queue",
            () => jobsQueue.DeadLetterMessageAsync(queueMessage, "MaximumDeliveryCountExceeded",
                exception.GetType().Name, CancellationToken.None), CancellationToken.None);
    }
    else
    {
        await OperationTelemetry.TrackAsync(logger, $"Settle{operation}Delivery", "Abandon", "Queue",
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
