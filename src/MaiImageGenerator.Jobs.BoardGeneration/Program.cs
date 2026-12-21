using Azure.Core;
using Azure.Messaging.ServiceBus;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Jobs.BoardGeneration.Hosting;
using MaiImageGenerator.Jobs.BoardGeneration.Services;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Telemetry;
using MaiImageGenerator.Shared.Services;
using MDev.Dotnet.AspNetCore.Apis.Extensions;
using MDev.Dotnet.Azure.CosmosDb.Startup;
using MDev.Dotnet.Azure.StorageAccount.Startup;
using Microsoft.Agents.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;
using OpenAI.Images;
using System.ClientModel.Primitives;

const int maximumDeliveryCount = 5;

var builder = Host.CreateApplicationBuilder(args);

// Managed Identity credential (uses AZURE_CLIENT_ID env var for user-assigned identity)
var credential = builder.Services.GetManagedIdentity(builder.Configuration);

// Register configuration
var customMeters = new List<string>
{
    ImageGenerationCoordinator.MeterName
};

builder.RegisterConfiguration()
        .RegisterCosmosDb<MaiImageGeneratorDbContext>(credential)
        .RegisterAzureStorage(credential)
        .BindConfiguration<FoundryOptions>(FoundryOptions.SectionName)
        .BindConfiguration<GenerationBudgetOptions>(GenerationBudgetOptions.SectionName);

builder.Services.AddLogging(builder.Configuration, "BoardGenerationJob");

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
    return new OpenAIClient(authenticationPolicy, new OpenAIClientOptions
    {
        Endpoint = endpoint,
        RetryPolicy = new ClientRetryPolicy(maxRetries: 0)
    });
#pragma warning restore OPENAI001
});
builder.Services.AddSingleton<AIAgent>(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value;
    return serviceProvider.GetRequiredService<OpenAIClient>()
        .GetChatClient(options.PromptModel)
        .AsAIAgent(
            instructions: FoundryImageClient.RewriteInstructions,
            name: "BoardGenerationJob");
});
builder.Services.AddSingleton<ImageClient>(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value;
    var authenticationPolicy = new BearerTokenPolicy(
        serviceProvider.GetRequiredService<TokenCredential>(),
        "https://cognitiveservices.azure.com/.default");
#pragma warning disable OPENAI001 // Required for Entra ID token authentication with the MAI v1 endpoint.
    var client = new OpenAIClient(authenticationPolicy, new OpenAIClientOptions
    {
        Endpoint = GetMaiImageEndpoint(options.Endpoint),
        RetryPolicy = new ClientRetryPolicy(maxRetries: 0)
    });
#pragma warning restore OPENAI001
    return client.GetImageClient(options.ImageModel);
});
builder.Services.AddHttpClient<FoundryImageClient>(client => client.Timeout = TimeSpan.FromMinutes(10)).RemoveAllLoggers();
builder.Services.AddSingleton(serviceProvider =>
    new ImageGenerationCoordinator(serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value,
        serviceProvider.GetRequiredService<ILogger<ImageGenerationCoordinator>>()));

builder.Services.AddSingleton(new PanelGenerationNotifier(
    serviceBusClient.CreateSender(PanelGenerationNotifications.Started),
    serviceBusClient.CreateSender(PanelGenerationNotifications.Completed)));
builder.Services.AddScoped<ReferenceService>();
builder.Services.AddScoped<ImageComposer>();
builder.Services.AddScoped<GenerationService>();

using var host = builder.Build();

await host.StartAsync();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("MaiImageGenerator.BoardGenerationJob");

var jobsQueueName = builder.Configuration["ServiceBus:JobsQueueName"] ?? "generation-jobs";
await using var jobsQueue = serviceBusClient.CreateReceiver(
    jobsQueueName,
    new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.PeekLock });

var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
var queueMessage = await OperationTelemetry.TrackAsync(logger, "ReceiveBoard", "Receive", "Queue",
    () => jobsQueue.ReceiveMessageAsync(TimeSpan.FromSeconds(30), stopping), stopping);
if (queueMessage is null)
{
    logger.LogInformation("No board generation message is available.");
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
    var request = queueMessage.Body.ToObjectFromJson<BoardGenerationRequestMessage>()
        ?? throw new InvalidDataException("The queue message body is empty.");
    activity = OperationTelemetry.StartConsumerActivity("Process board generation message", request.TraceParent);
    operationScope = logger.BeginScope(
        "OperationId:{OperationId} GenerationId:{GenerationId} ProjectId:{ProjectId} PanelNumber:{PanelNumber}",
        OperationTelemetry.Id(request.CommandId ?? request.RunId ?? request.BoardId),
        OperationTelemetry.Id(request.BoardId), OperationTelemetry.Id(request.ProjectId), request.PanelNumber);
    processing = new OperationTelemetry(logger, "ProcessBoardMessage", "Dispatch", "Queue");
    renewalTask = RenewMessageLockAsync(jobsQueue, queueMessage, processingCancellation, renewalCancellation.Token, logger);
    using var scope = host.Services.CreateScope();
    var wakeupScheduled = false;
    try
    {
        await scope.ServiceProvider.GetRequiredService<GenerationService>()
            .ProcessAsync(request, processingCancellation.Token);
    }
    catch (PanelCommandBusyException exception)
    {
        await using var sender = serviceBusClient.CreateSender(jobsQueueName);
        await OperationTelemetry.TrackAsync(logger, "SchedulePanelWakeup", "Schedule", "Queue",
            () => PanelCommandWakeup.ScheduleAsync(sender, queueMessage, request.CommandId ?? request.BoardId,
                exception.RetryAt, processingCancellation.Token), processingCancellation.Token);
        wakeupScheduled = true;
        // Complete below only after scheduling succeeds. Scheduling failures take the normal
        // abandonment path, never acknowledge work with no recovery delivery.
    }
    renewalCancellation.Cancel();
    await ObserveRenewalAsync(renewalTask);
    await OperationTelemetry.TrackAsync(logger, "SettleBoardDelivery", "Complete", "Queue",
        () => jobsQueue.CompleteMessageAsync(queueMessage, CancellationToken.None), CancellationToken.None);
    processing.Complete(wakeupScheduled ? "RetryScheduled" : "Acknowledged");
}
catch (OperationCanceledException exception) when (stopping.IsCancellationRequested)
{
    renewalCancellation.Cancel();
    await ObserveRenewalAsync(renewalTask);
    processing?.Fail(exception, stopping);
    await OperationTelemetry.TrackAsync(logger, "SettleBoardDelivery", "Abandon", "Queue",
        () => jobsQueue.AbandonMessageAsync(queueMessage, cancellationToken: CancellationToken.None), CancellationToken.None);
    return 0;
}
catch (Exception exception)
{
    renewalCancellation.Cancel();
    await ObserveRenewalAsync(renewalTask);
    var deadLetter = queueMessage.DeliveryCount >= maximumDeliveryCount;
    processing ??= new OperationTelemetry(logger, "ProcessBoardMessage", "Decode", "Queue");
    processing.Fail(exception, processingCancellation.Token, deadLetter ? "TerminalFailure" : "RetryScheduled",
        errorCode: exception is OperationCanceledException
            ? OperationTelemetry.FailureOutcome(exception, processingCancellation.Token) : null);
    if (deadLetter)
    {
        await OperationTelemetry.TrackAsync(logger, "SettleBoardDelivery", "DeadLetter", "Queue",
            () => jobsQueue.DeadLetterMessageAsync(queueMessage, "MaximumDeliveryCountExceeded",
                exception.GetType().Name, CancellationToken.None), CancellationToken.None);
    }
    else
    {
        await OperationTelemetry.TrackAsync(logger, "SettleBoardDelivery", "Abandon", "Queue",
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

static Uri GetMaiImageEndpoint(string endpoint)
{
    var builder = new UriBuilder(endpoint);
    const string cognitiveServicesSuffix = ".cognitiveservices.azure.com";
    if (builder.Host.EndsWith(cognitiveServicesSuffix, StringComparison.OrdinalIgnoreCase))
    {
        builder.Host = $"{builder.Host[..^cognitiveServicesSuffix.Length]}.services.ai.azure.com";
    }

    builder.Path = "/mai/v1";
    builder.Query = string.Empty;
    return builder.Uri;
}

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