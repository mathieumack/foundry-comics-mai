using System.Text.Json;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.JSInterop;
using Radzen;

namespace MaiImageGenerator.Web.Pages;

public partial class AssistantStudio
{
    [Parameter] public Guid? ProjectId { get; set; }
    [Inject] private StudioApiClient Studio { get; set; } = default!;
    [Inject] private GenerationApiClient Generation { get; set; } = default!;
    [Inject] private StudioInitialTurn InitialTurn { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private IAccessTokenProvider Tokens { get; set; } = default!;
    [Inject] private IConfiguration Configuration { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private DialogService Dialogs { get; set; } = default!;

    private readonly CancellationTokenSource lifetime = new();
    private readonly string streamId = Guid.NewGuid().ToString("N");
    private readonly List<string> selections = [];
    private IReadOnlyList<GenerationSummaryResponse> boards = [];
    private ProjectResponse? project;
    private ComicScriptDraft? script;
    private StudioConversation? conversation;
    private StudioTurnRequest? pendingTurn;
    private IJSObjectReference? stream;
    private DotNetObjectReference<AssistantStudio>? callback;
    private CancellationTokenSource? progressCancellation;
    private Guid? loadedProject;
    private int runVersion, loadVersion;
    private string idea = "", message = "";
    private string? error, announcement;
    private bool loading = true, enabled, busy, disposed, mobileExpanded;

    protected override async Task OnParametersSetAsync()
    {
        if (loadedProject == ProjectId && !loading) return;
        var target = ProjectId;
        var currentLoad = ++loadVersion;
        if (loadedProject != ProjectId)
        {
            runVersion++;
            progressCancellation?.Cancel();
            progressCancellation = null;
            if (stream is not null) await stream.InvokeVoidAsync("stop", streamId);
            if (disposed || currentLoad != loadVersion) return;
            pendingTurn = null;
            busy = false;
        }
        loadedProject = target;
        project = null;
        script = null;
        conversation = null;
        boards = [];
        selections.Clear();
        loading = true;
        error = null;
        try
        {
            var capabilities = await Studio.CapabilitiesAsync(lifetime.Token);
            if (disposed || currentLoad != loadVersion) return;
            enabled = capabilities.Enabled;
            if (!enabled) return;
            if (target is not { } id) return;
            await ReloadProjectAsync(id);
            await ReloadConversationAsync(id);
            if (disposed || currentLoad != loadVersion) return;
            StartProgress();
            if (InitialTurn.ProjectId == id && InitialTurn.Idea is { } authorIdea)
            {
                var request = new StudioTurnRequest(InitialTurn.TurnId, authorIdea, [], true);
                InitialTurn.Idea = null;
                loading = false;
                StateHasChanged();
                await RunTurnAsync(request);
            }
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or JSException)
        {
            if (currentLoad == loadVersion && !disposed) error = exception.Message;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { if (currentLoad == loadVersion) loading = false; }
    }

    private async Task CreateAsync()
    {
        if (busy || string.IsNullOrWhiteSpace(idea)) return;
        busy = true;
        error = null;
        try
        {
            var authorIdea = idea.Trim();
            var title = authorIdea.Length <= 80 ? authorIdea : authorIdea[..80].TrimEnd() + "…";
            var created = await Generation.CreateProjectAsync(
                new(title, "Ligne claire", ProjectType.Comic, authorIdea), lifetime.Token);
            InitialTurn.ProjectId = created.ProjectId;
            InitialTurn.Idea = authorIdea;
            InitialTurn.TurnId = Guid.NewGuid();
            busy = false;
            Navigation.NavigateTo($"/studio/{created.ProjectId:D}");
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException)
        { error = exception.Message; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { busy = false; }
    }

    private async Task ReloadProjectAsync(Guid id)
    {
        var currentLoad = loadVersion;
        var loaded = await Generation.GetProjectAsync(id, lifetime.Token);
        if (loaded.Type != ProjectType.Comic) throw new GenerationApiException("Le Studio prend uniquement en charge les BD.");
        var loadedScript = await Generation.GetComicScriptAsync(id, lifetime.Token);
        var loadedBoards = await Generation.ListBoardsAsync(id, lifetime.Token);
        if (disposed || ProjectId != id || currentLoad != loadVersion) return;
        project = loaded;
        script = loadedScript;
        boards = loadedBoards;
    }

    private async Task ReloadConversationAsync(Guid id)
    {
        var currentLoad = loadVersion;
        var loaded = await Studio.ConversationAsync(id, lifetime.Token);
        if (!disposed && ProjectId == id && currentLoad == loadVersion) conversation = loaded;
    }

    private Task SendAsync() => SendMessageAsync(message);
    private Task AskCapabilitiesAsync() => SendMessageAsync("Que peux-tu faire ?");
    private Task RetryAsync() => pendingTurn is { } retry ? RunTurnAsync(retry) : Task.CompletedTask;

    private async Task SendMessageAsync(string text)
    {
        if (project is null || busy || string.IsNullOrWhiteSpace(text)) return;
        var request = new StudioTurnRequest(Guid.NewGuid(), text.Trim(), selections.ToArray(), false);
        message = "";
        await RunTurnAsync(request);
    }

    private async Task RunTurnAsync(StudioTurnRequest request)
    {
        if (project is null || busy) return;
        var projectId = project.ProjectId;
        var currentRun = ++runVersion;
        busy = true;
        error = null;
        pendingTurn = request;
        announcement = "L'assistant réfléchit…";
        try
        {
            var tokenResult = await Tokens.RequestAccessToken(new AccessTokenRequestOptions
            {
                Scopes = [Configuration["AzureAd:DefaultAccessTokenScopes:0"] ?? throw new InvalidOperationException("The API scope is required.")]
            });
            if (!tokenResult.TryGetToken(out var token))
                throw new AccessTokenNotAvailableException(Navigation, tokenResult, []);
            stream ??= await JS.InvokeAsync<IJSObjectReference>("import", lifetime.Token, "./js/assistant-stream.js");
            callback ??= DotNetObjectReference.Create(this);
            var api = Configuration["ApiBaseUrl"] ?? throw new InvalidOperationException("ApiBaseUrl is required.");
            var url = new Uri(new Uri(api), $"api/projects/{projectId:D}/assistant/turns").AbsoluteUri;
            var result = await stream.InvokeAsync<StreamResult>("start", lifetime.Token, streamId, url, token.Value, request, callback);
            if (disposed || currentRun != runVersion || project?.ProjectId != projectId) return;
            if (!result.Cancelled && result.Status is not (>= 200 and < 300))
                error = result.Status == 429 ? "Trop de demandes. Réessayez dans un instant." :
                    $"Le tour n'a pas été confirmé (HTTP {result.Status}).";
            await ReloadConversationAsync(projectId);
            if (conversation?.Turns.Any(turn => turn.ClientTurnId == request.ClientTurnId && turn.Terminal) == true)
                pendingTurn = null;
            StartProgress();
            announcement = "Conversation actualisée.";
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JSException or JsonException)
        { if (currentRun == runVersion && !disposed) error = "Le tour n'a pas été confirmé. Rechargez la conversation avant de réessayer."; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { if (currentRun == runVersion) busy = false; }
    }

    [JSInvokable]
    public Task OnStudioEvent(string eventId, string type, string data) => InvokeAsync(async () =>
    {
        if (disposed || project is null || pendingTurn is null ||
            !eventId.StartsWith(pendingTurn.ClientTurnId.ToString("D") + ":", StringComparison.OrdinalIgnoreCase)) return;
        await ReloadConversationAsync(project.ProjectId);
        StartProgress();
        announcement = type == "job.updated" ? "Préparation actualisée." : "Conversation actualisée.";
        StateHasChanged();
    });

    private async Task ConfirmPreparationAsync(Guid turnId)
    {
        if (project is null || busy) return;
        if (await Dialogs.Confirm("Lancer la préparation de cette histoire ?", "Confirmer", new ConfirmOptions
            { OkButtonText = "Préparer", CancelButtonText = "Annuler" }) != true) return;
        busy = true;
        try { await Studio.PreparationAsync(project.ProjectId, turnId, true, lifetime.Token); await ReloadConversationAsync(project.ProjectId); StartProgress(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException) { error = exception.Message; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { busy = false; }
    }

    private async Task ClearAsync()
    {
        if (project is null || busy || await Dialogs.Confirm("Effacer toute la conversation ? Les préparations ne seront pas annulées.",
            "Effacer la conversation", new ConfirmOptions { OkButtonText = "Effacer", CancelButtonText = "Annuler" }) != true) return;
        try { await Studio.DeleteConversationAsync(project.ProjectId, lifetime.Token); await ReloadConversationAsync(project.ProjectId); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException) { error = exception.Message; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    private void ToggleSelection(string id)
    {
        if (selections.Contains(id)) selections.Remove(id);
        else if (selections.Count < 8) selections.Add(id);
        else error = "Huit éléments au maximum peuvent être sélectionnés.";
    }
    private void SelectMention(ChangeEventArgs args)
    {
        if (args.Value is string { Length: > 0 } id && !selections.Contains(id)) ToggleSelection(id);
    }

    private async Task RefreshAsync()
    {
        if (project is null || busy) return;
        try
        {
            await ReloadConversationAsync(project.ProjectId);
            await ReloadProjectAsync(project.ProjectId);
            StartProgress();
            announcement = "Conversation actualisée.";
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException)
        { error = exception.Message; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    private void StartProgress()
    {
        if (progressCancellation is not null || project is null || conversation is null) return;
        var turn = conversation.Turns.LastOrDefault(item =>
            (item.InitialPreparationConsent || item.PreparationConsent) &&
            item.Events.Any(e => e.Type == "job.updated" && JobState(e.Data) is "Queued" or "Running" or "Dispatching" or "Completed"));
        if (turn is null) return;
        progressCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _ = PollProgressAsync(project.ProjectId, turn.ClientTurnId, progressCancellation);
    }

    private async Task PollProgressAsync(Guid projectId, Guid turnId, CancellationTokenSource cancellation)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            while (await timer.WaitForNextTickAsync(cancellation.Token))
            {
                await InvokeAsync(async () =>
                {
                    if (disposed || project?.ProjectId != projectId) return;
                    await Studio.PreparationAsync(projectId, turnId, false, cancellation.Token);
                    await ReloadConversationAsync(projectId);
                    var state = conversation?.Turns.SingleOrDefault(t => t.ClientTurnId == turnId)?
                        .Events.LastOrDefault(e => e.Type == "job.updated");
                    if (state is null || JobState(state.Data) is not ("Queued" or "Running" or "Dispatching"))
                    {
                        await ReloadProjectAsync(projectId);
                        cancellation.Cancel();
                    }
                    announcement = "Préparation actualisée.";
                    StateHasChanged();
                });
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException)
        {
            if (!disposed)
                await InvokeAsync(() => { error = "Le suivi de la préparation a échoué. Actualisez pour réessayer."; StateHasChanged(); });
        }
        finally
        {
            if (progressCancellation == cancellation) progressCancellation = null;
            cancellation.Dispose();
        }
    }
    private string Selected(string id) => selections.Contains(id) ? "true" : "false";
    private string SelectionLabel(string id) => project?.Characters.FirstOrDefault(c => c.CharacterId == id)?.Name ?? id;
    private static string Text(JsonElement data, string key) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value) ? value.ToString() : "";
    private static string JobState(JsonElement data) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty("stage", out var stage) ? Text(stage, "state") : "État indisponible";
    private Task ToggleThemeAsync() => JS.InvokeVoidAsync("maiStudio.toggleTheme").AsTask();

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        runVersion++;
        loadVersion++;
        lifetime.Cancel();
        if (stream is not null)
        {
            try { await stream.InvokeVoidAsync("stop", streamId); await stream.DisposeAsync(); }
            catch (JSDisconnectedException) { }
        }
        callback?.Dispose();
        lifetime.Dispose();
    }

    private sealed record StreamResult(int? Status = null, bool Cancelled = false);
}
