using System.ClientModel;
using System.Text.Json;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MaiImageGenerator.Shared.Telemetry;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;
using OpenAI.Chat;

namespace MaiImageGenerator.Api.Services;

public sealed class ProjectScaffolder
{
    internal const string Instructions = """
        You are a comic project editor. Expand a story description into a coherent storyboard.
        Return only one JSON object with this exact shape:
        {"title":"...","description":"...","context":"...","panelPrompts":["..."]}
        The description summarizes the complete project. The context is a shared visual style and art direction prompt.
        Each panel prompt must independently describe its framing, setting, characters, action, and any dialogue or
        displayed text while advancing the story in reading order. Return exactly the requested number of panel prompts.
        Do not include Markdown, code fences, commentary, or properties other than those specified.
        """;

    private readonly ChatClient _client;
    private readonly string _model;
    private readonly ILogger _logger;

    public ProjectScaffolder(OpenAIClient client, IOptions<FoundryOptions> options,
        ILogger<ProjectScaffolder>? logger = null)
    {
        _model = options.Value.PromptModel;
        _client = client.GetChatClient(_model);
        _logger = logger ?? NullLogger<ProjectScaffolder>.Instance;
    }

    public async Task<ProjectScaffoldResponse> CreateAsync(
        CreateProjectScaffoldRequest request,
        CancellationToken cancellationToken,
        AiGenerationTrace? trace = null)
    {
        if (string.IsNullOrWhiteSpace(request.StoryDescription) || request.StoryDescription.Length > 10_000)
        {
            throw new ArgumentException("A story description between 1 and 10,000 characters is required.");
        }

        if (request.PanelCount is < 1 or > 8)
        {
            throw new ArgumentException("A project scaffold requires between 1 and 8 panels.");
        }

        trace ??= new AiGenerationTrace();
        using var capture = AiTraceCapture.Begin(trace, "project-scaffold", _model);
        using var provider = _logger.BeginScope("Provider:{Provider} Model:{Model}",
            "AzureFoundry", OperationTelemetry.Token(_model));
        var operation = new OperationTelemetry(_logger, "ScaffoldComic", "WriteScaffold", "AI");
        try
        {
            var agent = new FoundryChatTraceClient(_client, trace).AsAIAgent(
                instructions: Instructions, name: "ProjectScaffolder");
            var response = await agent.RunAsync(
                $"Panel count: {request.PanelCount}\n\nStory description:\n{request.StoryDescription.Trim()}",
                cancellationToken: cancellationToken);
            var scaffold = Parse(response.ToString(), request.PanelCount);
            capture.Complete();
            operation.Complete();
            return scaffold with { Traces = [trace], ScaffoldId = null };
        }
        catch (OperationCanceledException exception)
        {
            operation.Fail(exception, cancellationToken, requestId: trace.RequestId);
            capture.Cancel();
            throw;
        }
        catch (ClientResultException exception)
        {
            operation.Fail(exception, cancellationToken, status: exception.Status, requestId: trace.RequestId);
            throw new FoundryGenerationException(
                $"Project scaffolding failed with HTTP status {exception.Status}.",
                exception);
        }
        catch (JsonException exception)
        {
            operation.Fail(exception, cancellationToken, requestId: trace.RequestId);
            throw new FoundryGenerationException("The prompt model returned an invalid project scaffold.", exception);
        }
        catch (Exception exception)
        {
            operation.Fail(exception, cancellationToken, requestId: trace.RequestId);
            throw;
        }
    }

    private static ProjectScaffoldResponse Parse(string content, int panelCount)
    {
        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            throw new JsonException("The response did not contain a JSON object.");
        }

        var scaffold = JsonSerializer.Deserialize<ScaffoldContent>(
            content[start..(end + 1)],
            JsonSerializerOptions.Web);
        if (scaffold is null ||
            string.IsNullOrWhiteSpace(scaffold.Title) ||
            string.IsNullOrWhiteSpace(scaffold.Description) ||
            string.IsNullOrWhiteSpace(scaffold.Context) ||
            scaffold.PanelPrompts is null ||
            scaffold.PanelPrompts.Count != panelCount ||
            scaffold.PanelPrompts.Any(string.IsNullOrWhiteSpace))
        {
            throw new JsonException("The response did not contain all required scaffold values.");
        }

        return new ProjectScaffoldResponse(
            scaffold.Title.Trim(),
            scaffold.Description.Trim(),
            scaffold.Context.Trim(),
            scaffold.PanelPrompts.Select(prompt => prompt.Trim()).ToArray());
    }

    private sealed record ScaffoldContent(
        string Title, string Description, string Context, IReadOnlyList<string> PanelPrompts);
}
