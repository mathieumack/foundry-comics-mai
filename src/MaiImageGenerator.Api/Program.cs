using Azure.Core;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Hubs;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Services;
using MaiImageGenerator.Shared.Generation;
using MaiImageGenerator.Shared.Telemetry;
using MaiImageGenerator.Shared.Messages;
using MDev.Dotnet.AspNetCore.Apis.Extensions;
using MDev.Dotnet.AspNetCore.OpenTelemetry.Apis.Extensions;
using MDev.Dotnet.Azure.CosmosDb.Startup;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using MDev.Dotnet.Azure.StorageAccount.Startup;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Azure.SignalR;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using ServiceCollectionHelpers.AssemblyFinder;
using System.ClientModel.Primitives;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);
var credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions
{
    ManagedIdentityClientId = builder.Configuration["AZURE_CLIENT_ID"]
});

// Register configuration
var customMeters = new List<string>
{
    ImageGenerationCoordinator.MeterName,
    AiTraceCapture.MeterName,
    SpeechTelemetry.MeterName
};

builder.RegisterConfiguration()
        .RegisterOpenTelemetry(customMeters)
        .RegisterControllers<Program>()
        .RegisterOpenApi(forceHttpsServers: true, includeServerUrls: false)
        .RegisterAzureStorage(credential)
        .RegisterCosmosDb<MaiImageGeneratorDbContext>(credential)
        .BindConfiguration<FoundryOptions>(FoundryOptions.SectionName)
        .BindConfiguration<SpeechOptions>(SpeechOptions.SectionName);

builder.Services.AddOptions<SpeechOptions>()
    .Validate(options => options.Dictation.MaxAudioSeconds is >= 1 and <= 300 &&
        options.Dictation.MaxPhrases is >= 1 and <= 500 &&
        options.Dictation.RequestsPerMinutePerUser is >= 1 and <= 60 &&
        options.Dictation.Model is "MAI-Transcribe-2.5" or "MAI-Transcribe-2" &&
        options.Dictation.ApiVersion == "2025-10-15" &&
        (!options.Dictation.Enabled || Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var uri) &&
            uri.Scheme == "https" && uri.Host.EndsWith(".cognitiveservices.azure.com", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)),
        "Speech dictation configuration is invalid.")
    .ValidateOnStart();
builder.Services.AddOptions<SpeechOptions>()
    .Validate(NarrationConfiguration.IsValid, "Speech narration configuration is invalid.")
    .ValidateOnStart();
builder.Services.AddHttpClient(MaiSpeechTranscriber.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60))
    .RemoveAllLoggers();
builder.Services.AddScoped<ISpeechTranscriber, MaiSpeechTranscriber>();
builder.Services.AddHttpClient(MaiSpeechSynthesizer.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
    .RemoveAllLoggers();
builder.Services.AddScoped<ISpeechSynthesizer, MaiSpeechSynthesizer>();
builder.Services.AddScoped<INarrationPlanSource, NarrationPlanSource>();
builder.Services.AddRateLimiter(SpeechRateLimits.Configure);
builder.Services.AddOptions<StudioOptions>()
    .Bind(builder.Configuration.GetSection("AssistantStudio"))
    .Validate(options => options.RequestsPerMinutePerUser is >= 1 and <= 60 &&
        options.MaxOutputTokens is >= 256 and <= 2048 && options.MaxInputTokens is >= 2048 and <= 13000 &&
        options.DeadlineSeconds is >= 5 and <= 60 && options.HistoryTurns is >= 0 and <= 8,
        "Assistant Studio configuration is invalid.")
    .ValidateOnStart();
builder.Services.AddRateLimiter(StudioRateLimits.Configure);
builder.Services.AddSingleton<StudioActiveTurns>();
builder.Services.AddScoped<IStudioConversationStore, StudioConversationStore>();
builder.Services.AddScoped<StudioTurnService>();
builder.Services.AddScoped<IStudioTurnModel>(services =>
{
    var foundry = services.GetRequiredService<IOptions<FoundryOptions>>().Value;
    return new StudioTurnModel(CreateFoundryClient(services, new ClientRetryPolicy(0)).GetChatClient(foundry.PromptModel),
        services.GetRequiredService<IOptions<StudioOptions>>());
});
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(
    MaiImageGenerator.Api.Controllers.SpeechController.ConfigureModelBinding);
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(
    MaiImageGenerator.Api.Controllers.NarrationControllerBase.ConfigureModelBinding);
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(
    MaiImageGenerator.Api.Controllers.StudioAssistantController.ConfigureModelBinding);

builder.Services.AddGenerationBudgetOptions(builder.Configuration);
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource(OperationTelemetry.SourceName));
builder.Services.Configure<OpenTelemetryLoggerOptions>(options => options.IncludeScopes = true);

var serviceBusNamespace = builder.Configuration["ServiceBus:FullyQualifiedNamespace"]
    ?? throw new InvalidOperationException("Configuration 'ServiceBus:FullyQualifiedNamespace' is required.");
var jobsQueueName = builder.Configuration["ServiceBus:JobsQueueName"]
    ?? throw new InvalidOperationException("Configuration 'ServiceBus:JobsQueueName' is required.");
var bookPlanJobsQueueName = builder.Configuration["ServiceBus:BookPlanJobsQueueName"]
    ?? throw new InvalidOperationException("Configuration 'ServiceBus:BookPlanJobsQueueName' is required.");

builder.Services.AddSingleton<TokenCredential>(credential);
builder.Services.AddSingleton(new ServiceBusClient(serviceBusNamespace, credential));
builder.Services.AddSingleton(serviceProvider =>
    serviceProvider.GetRequiredService<ServiceBusClient>().CreateSender(jobsQueueName));
builder.Services.AddSingleton(serviceProvider => new BookPlanGenerationQueue(
    serviceProvider.GetRequiredService<ServiceBusClient>().CreateSender(bookPlanJobsQueueName)));
builder.Services.AddSingleton<IComicPreparationQueue>(serviceProvider => new ComicPreparationQueue(
    serviceProvider.GetRequiredService<ServiceBusClient>().CreateSender(
        builder.Configuration["ServiceBus:ComicPreparationQueueName"] ?? ComicPreparationMessage.QueueName)));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IComicPreparationStore, ComicPreparationStore>();
builder.Services.AddScoped<ComicPreparationService>();
builder.Services.AddSingleton(serviceProvider => CreateFoundryClient(serviceProvider));
builder.Services.AddSingleton<AIAgent>(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value;
    return serviceProvider.GetRequiredService<OpenAIClient>()
        .GetChatClient(options.PromptModel)
        .AsAIAgent(
            instructions: MafPromptRewriter.Instructions,
            name: "PromptRewriter");
});
builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value;
    return serviceProvider.GetRequiredService<OpenAIClient>().GetImageClient(options.ImageModel);
});
builder.Services.AddScoped<IPromptRewriter, MafPromptRewriter>();
builder.Services.AddScoped<GenerationSnapshotStore>();
builder.Services.AddScoped<IImageGenerator, FoundryImageGenerator>();
builder.Services.AddSingleton(serviceProvider =>
    new ImageGenerationCoordinator(serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value,
        serviceProvider.GetRequiredService<ILogger<ImageGenerationCoordinator>>()));
builder.Services.AddHttpClient();
builder.Services.AddHttpClient(
    FoundryImageGenerator.HttpClientName,
    client => client.Timeout = TimeSpan.FromMinutes(9));
builder.Services.AddHttpClient(FoundryImageGenerator.DownloadClientName).RemoveAllLoggers();
builder.Services.AddDaprClient();
builder.Services.AddScoped<ReferenceService>();
builder.Services.AddScoped<IReferenceReader>(services => services.GetRequiredService<ReferenceService>());
builder.Services.AddScoped<IReferenceLookup>(services => services.GetRequiredService<ReferenceService>());
builder.Services.AddScoped<VisualBibleService>();
builder.Services.AddScoped<VisualBibleImpactService>();
builder.Services.AddScoped<BoardLetteringService>();
builder.Services.AddScoped<BoardArtifactService>();
builder.Services.AddScoped<ImageComposer>();
builder.Services.AddScoped<GenerationService>();
builder.Services.AddScoped<ProjectService>();
builder.Services.AddScoped<ComicScriptReviewService>();
builder.Services.AddScoped<ComicEditorialService>();
builder.Services.AddScoped<IStudioChangeJournalStore, StudioChangeJournalStore>();
builder.Services.AddScoped<IStudioChangeArtworkStore, StudioChangeArtworkStore>();
builder.Services.AddScoped<IChangeAdapter, ScriptPanelChangeAdapter>();
builder.Services.AddScoped<IChangeAdapter, ScriptDialogueChangeAdapter>();
builder.Services.AddScoped<IChangeAdapter, VisualGuidanceChangeAdapter>();
builder.Services.AddScoped<IChangeAdapter, CharacterChangeAdapter>();
builder.Services.AddScoped<IChangeAdapter, CharacterAddChangeAdapter>();
builder.Services.AddScoped<IChangeAdapter, CharacterRemoveChangeAdapter>();
builder.Services.AddScoped<IChangeAdapter, CharacterReferenceChangeAdapter>();
builder.Services.AddScoped<IChangeAdapter, ScriptEditorialChangeAdapter>();
builder.Services.AddScoped<IChangeAdapter, StoryboardLayoutChangeAdapter>();
builder.Services.AddScoped<IChangeAdapter>(services => new BookChapterChangeAdapter(
    services.GetRequiredService<IBookStudioService>(), "book.chapter.prose"));
builder.Services.AddScoped<IChangeAdapter>(services => new BookChapterChangeAdapter(
    services.GetRequiredService<IBookStudioService>(), "book.chapter.plan"));
builder.Services.AddScoped<IChangeAdapter>(services => new BookChapterChangeAdapter(
    services.GetRequiredService<IBookStudioService>(), "book.chapter.cast"));
builder.Services.AddScoped<StudioChangeEngine>();
builder.Services.AddScoped<StudioRetouchService>();
builder.Services.AddScoped<IStudioGenerationGateway, StudioGenerationGateway>();
builder.Services.AddScoped<StudioGenerationService>();
builder.Services.AddScoped<ComicPacingService>();
builder.Services.AddScoped<ComicStoryboardService>();
builder.Services.AddScoped<ComicContinuityService>();
builder.Services.AddScoped<ScaffoldTraceStore>();
builder.Services.AddScoped<IProjectDeletionRepository, CosmosProjectDeletionRepository>();
builder.Services.AddScoped<IProjectArtifactStore, BlobProjectArtifactStore>();
builder.Services.AddScoped<ProjectDeletionService>();
builder.Services.AddScoped<ProjectScaffolder>();
builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value;
    var client = CreateFoundryClient(serviceProvider, new ClientRetryPolicy(maxRetries: 0));
    return new ComicScriptCreator(client.GetChatClient(options.PromptModel), options.PromptModel);
});
builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value;
    var client = CreateFoundryClient(serviceProvider, new ClientRetryPolicy(maxRetries: 0));
    return new ComicScriptReviewer(client.GetChatClient(options.PromptModel), options.PromptModel);
});
builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<FoundryOptions>>().Value;
    var client = CreateFoundryClient(serviceProvider, new ClientRetryPolicy(maxRetries: 0));
    return new ComicEditorialProposer(client.GetChatClient(options.PromptModel), options.PromptModel);
});
builder.Services.AddScoped<BookService>();
builder.Services.AddScoped<IBookStudioService>(services => services.GetRequiredService<BookService>());
builder.Services.AddScoped<IEpubExportSource, EpubExportSource>();
builder.Services.AddScoped<EpubExportService>();
builder.Services.AddSingleton<AuthenticatedUserIdProvider>();
builder.Services.AddSingleton<IUserIdProvider>(
    serviceProvider => serviceProvider.GetRequiredService<AuthenticatedUserIdProvider>());
builder.Services.AddSignalR()
    .AddAzureSignalR(options =>
    {
        var connectionString = builder.Configuration["SignalR:ConnectionString"]
            ?? throw new InvalidOperationException("Configuration 'SignalR:ConnectionString' is required.");
        var endpoint = new ServiceEndpoint(connectionString);
        options.Endpoints = [new ServiceEndpoint(new Uri(endpoint.Endpoint), credential)];
        options.ClaimsProvider = context =>
        [
            new Claim(
                ClaimTypes.NameIdentifier,
                context.RequestServices
                    .GetRequiredService<AuthenticatedUserIdProvider>()
                    .GetRequiredUserId())
        ];
    });

// Register classes on IoC
builder.Services.AddHttpContextAccessor()
                .RegisterTypes(builder.Configuration)
                .AddCors(options =>
                {
                    options.AddPolicy("AllowFrontend", policy =>
                    {
                        policy.AllowAnyOrigin()   // Permet n'importe quel domaine d'origine
                                .AllowAnyMethod()   // Permet toutes les méthodes HTTP (GET, POST, PUT, DELETE, etc.)
                                .AllowAnyHeader()   // Permet tous les headers
                                .WithExposedHeaders("Content-Disposition", "Retry-After", MaiImageGenerator.Api.Controllers.GenerationsController.LetteringWarningsHeader);
                    });
                });

var app = builder.Build();

app.UseCors("AllowFrontend");
// Container Apps authenticates before forwarding its trusted principal header; controllers still check ownership.
app.UseRouting();
app.UseRateLimiter();

// Only use HTTPS redirection in development
if (app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.MapControllers();

// Map SignalR hub
app.MapHub<NotificationHub>("/hubs/notifications");

app.Run();

static OpenAIClient CreateFoundryClient(IServiceProvider services, ClientRetryPolicy? retryPolicy = null)
{
    var options = services.GetRequiredService<IOptions<FoundryOptions>>().Value;
    var clientOptions = new OpenAIClientOptions { Endpoint = new Uri($"{options.Endpoint.TrimEnd('/')}/openai/v1/") };
    if (retryPolicy is not null)
        clientOptions.RetryPolicy = retryPolicy;

    var authenticationPolicy = new BearerTokenPolicy(
        services.GetRequiredService<TokenCredential>(), "https://ai.azure.com/.default");
#pragma warning disable OPENAI001 // Required for Entra ID token authentication with the OpenAI v1 endpoint.
    return new OpenAIClient(authenticationPolicy, clientOptions);
#pragma warning restore OPENAI001
}