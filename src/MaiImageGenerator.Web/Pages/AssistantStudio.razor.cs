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
    [SupplyParameterFromQuery(Name = "type")] public string? RequestedType { get; set; }
    [SupplyParameterFromQuery(Name = "inspire")] public bool Inspired { get; set; }
    [SupplyParameterFromQuery(Name = "board")] public Guid? RequestedBoardId { get; set; }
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
    private ComicStoryboardWorkspace? storyboard;
    private GenerationResponse? board;
    private readonly Dictionary<int, (Uri Uri, string Data)> panelImages = [];
    private string? boardImage, artworkError;
    private Uri? boardImageUri;
    private CancellationTokenSource? artworkCancellation;
    private Task? progressTask, artworkTask;
    private Guid? selectedBoard;
    private NarrationSource? narrationSource;
    private ElementReference exportsElement, narrationElement, messageElement;
    private ProjectResponse? project;
    private ComicScriptDraft? script;
    private BookPlanResponse? bookPlan;
    private string? selectedChapterId;
    private readonly Dictionary<string, (Uri Uri, string Data)> bookImages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> bookImageErrors = new(StringComparer.Ordinal);
    private CancellationTokenSource? bookImageCancellation;
    private string? loadingBookImageChapterId;
    private int bookImageVersion;
    private readonly Dictionary<(Guid Project, Guid Turn, Guid Request), StudioBookRecoveryRequest> bookRecoveryCommands = [];
    private readonly HashSet<(Guid Project, Guid Turn, Guid Request)> bookRecoveryUnverified = [];
    private StudioConversation? conversation;
    private StudioTurnRequest? pendingTurn;
    private IJSObjectReference? stream;
    private DotNetObjectReference<AssistantStudio>? callback;
    private CancellationTokenSource? progressCancellation;
    private Guid? loadedProject;
    private int runVersion, loadVersion;
    private string idea = "", message = "";
    private ProjectType newProjectType = ProjectType.Comic;
    private string? error, announcement;
    private bool loading = true, available, busy, disposed, mobileExpanded, exportOpen, narrationOpen;
    private string? focusSection;
    private IReadOnlyList<StudioChange> changes = [];
    private string? journalError, uploadId;
    private Guid? focusChange;
    private bool journalLoading;
    private ComicScriptReview? savedReview;
    private bool showReview;
    private string? appliedCreationQuery;
    private int inspirationIndex = -1;
    private Guid? pendingRequestedBoard;

    private void ApplyCreationQuery()
    {
        if (ProjectId is not null) return;
        var key = $"{RequestedType}|{Inspired}";
        if (key == appliedCreationQuery) return;
        appliedCreationQuery = key;
        if (string.Equals(RequestedType, "book", StringComparison.OrdinalIgnoreCase)) newProjectType = ProjectType.Book;
        else if (string.Equals(RequestedType, "comic", StringComparison.OrdinalIgnoreCase)) newProjectType = ProjectType.Comic;
        if (Inspired && string.IsNullOrWhiteSpace(idea)) Inspire();
    }

    private void Inspire()
    {
        if (busy) return;
        inspirationIndex = (inspirationIndex + 1) % StudioInspirations.Count;
        idea = StudioInspirations.At(inspirationIndex);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        var section = focusSection;
        focusSection = null;
        var change = focusChange;
        focusChange = null;
        if (disposed) return;
        if (change is { } changeId)
        {
            stream ??= await JS.InvokeAsync<IJSObjectReference>("import", "./js/assistant-stream.js");
            await stream.InvokeVoidAsync("focusChange", changeId.ToString("N"));
        }
        if (focusGeneration is { } proposalId)
        {
            focusGeneration = null;
            stream ??= await JS.InvokeAsync<IJSObjectReference>("import", "./js/assistant-stream.js");
            await stream.InvokeVoidAsync("focusGeneration", proposalId.ToString("N"));
        }
        if (section is null) return;
        if (section == "exports") await exportsElement.FocusAsync();
        else if (section == "narration") await narrationElement.FocusAsync();
        else if (section == "composer") await messageElement.FocusAsync();
        else if (section == "lettering") await letteringElement.FocusAsync();
    }

    protected override async Task OnParametersSetAsync()
    {
        ApplyCreationQuery();
        if (loadedProject == ProjectId && !loading) return;
        var target = ProjectId;
        var currentLoad = ++loadVersion;
        pendingRequestedBoard = RequestedBoardId;
        CancelBookImageDownload();
        if (loadedProject != ProjectId)
        {
            runVersion++;
            progressCancellation?.Cancel();
            progressCancellation = null;
            artworkCancellation?.Cancel();
            artworkCancellation = null;
            generationCancellation?.Cancel();
            generationCancellation = null;
            if (stream is not null) await stream.InvokeVoidAsync("stop", streamId);
            if (disposed || currentLoad != loadVersion) return;
            pendingTurn = null;
            busy = false;
            message = "";
            uploadId = null;
            reformulationDrafts.Clear();
            boardToFollow = null;
            confirmedBoardToTrack = null;
        }
        loadedProject = target;
        project = null;
        script = null;
        bookPlan = null;
        selectedChapterId = null;
        bookImages.Clear();
        bookImageErrors.Clear();
        conversation = null;
        changes = [];
        generationProposals = [];
        generationError = null;
        generationLoading = false;
        focusGeneration = null;
        announcedImages.Clear();
        journalError = null;
        savedReview = null;
        showReview = false;
        focusChange = null;
        boards = [];
        storyboard = null;
        board = null;
        panelImages.Clear();
        selectedBoard = null;
        boardImage = null;
        boardImageUri = null;
        artworkError = null;
        narrationSource = null;
        focusSection = null;
        exportOpen = narrationOpen = false;
        ResetLettering();
        toolsDirty = false;
        selections.Clear();
        loading = true;
        available = false;
        error = null;
        try
        {
            await Studio.CapabilitiesAsync(lifetime.Token);
            if (disposed || currentLoad != loadVersion) return;
            available = true;
            if (target is not { } id) return;
            await ReloadProjectAsync(id);
            await ReloadChangesAsync(id);
            await ReloadGenerationProposalsAsync(id);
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
            var defaults = StudioIdeaDefaults.From(authorIdea);
            var created = await Generation.CreateProjectAsync(
                new(defaults.Title, defaults.Style, newProjectType, authorIdea), lifetime.Token);
            if (disposed) return;
            InitialTurn.ProjectId = created.ProjectId;
            InitialTurn.Idea = authorIdea;
            InitialTurn.TurnId = Guid.NewGuid();
            idea = "";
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
        if (disposed || ProjectId != id || currentLoad != loadVersion) return;
        if (loaded.ProjectId != id) throw new GenerationApiException("Le projet reçu ne correspond pas au Studio ouvert.");
        if (loaded.Type == ProjectType.Book)
        {
            var loadedPlan = await Generation.GetBookPlanAsync(id, lifetime.Token);
            if (disposed || ProjectId != id || currentLoad != loadVersion) return;
            project = loaded;
            bookPlan = loadedPlan;
            script = null;
            storyboard = null;
            boards = [];
            var chapter = loadedPlan.Chapters.SingleOrDefault(item => item.Id == selectedChapterId)
                ?? loadedPlan.Chapters.OrderBy(item => item.Number).FirstOrDefault();
            selectedChapterId = chapter?.Id;
            await ReloadBookChapterImageAsync(chapter);
            return;
        }
        bookPlan = null;
        var loadedScript = await Generation.GetComicScriptAsync(id, lifetime.Token);
        if (disposed || ProjectId != id || currentLoad != loadVersion) return;
        var loadedStoryboard = await Generation.GetComicStoryboardAsync(id, lifetime.Token);
        var loadedBoards = await Generation.ListBoardsAsync(id, lifetime.Token);
        if (disposed || ProjectId != id || currentLoad != loadVersion) return;
        project = loaded;
        script = loadedScript;
        storyboard = loadedStoryboard;
        boards = loadedBoards;
        var requestedBoard = pendingRequestedBoard;
        pendingRequestedBoard = null;
        var requestedBoardMissing = false;
        if (requestedBoard is { } requested)
        {
            if (loadedBoards.Any(item => item.GenerationId == requested)) selectedBoard = requested;
            else requestedBoardMissing = true;
        }
        await ReloadArtworkAsync(id);
        if (requestedBoardMissing && !disposed && ProjectId == id && currentLoad == loadVersion)
            artworkError = "La planche demandée n'appartient pas à cette histoire. La planche la plus récente est affichée.";
    }

    private async Task ReloadConversationAsync(Guid id)
    {
        var currentLoad = loadVersion;
        var loaded = await Studio.ConversationAsync(id, lifetime.Token);
        if (!disposed && ProjectId == id && currentLoad == loadVersion)
        {
            conversation = loaded;
            RestoreReview();
        }
    }

    private Task SendAsync() => SendMessageAsync(message);
    private Task AskCapabilitiesAsync() => SendMessageAsync("Que peux-tu faire ?");
    private async Task RetryAsync()
    {
        if (project is null || busy || pendingTurn is not { } retry) return;
        var id = project.ProjectId;
        var currentRun = ++runVersion;
        busy = true;
        error = null;
        announcement = "Vérification du tour enregistré…";
        try
        {
            var recorded = await Studio.ReadTurnAsync(id, retry.ClientTurnId, lifetime.Token);
            if (disposed || currentRun != runVersion || ProjectId != id) return;
            if (recorded is null)
            {
                if (string.IsNullOrWhiteSpace(message)) message = retry.Message;
                error = "Aucune réservation trouvée pour ce tour. Aucun nouvel appel n'a été lancé. " +
                    "Votre message est conservé ; choisissez Envoyer pour une nouvelle demande.";
                announcement = "Réservation introuvable. Aucun nouvel appel.";
                return;
            }
            var turn = recorded.Turns[0];
            conversation ??= new(1, []);
            conversation = conversation with
            {
                Turns = conversation.Turns.Any(t => t.ClientTurnId == retry.ClientTurnId)
                    ? conversation.Turns.Select(t => t.ClientTurnId == retry.ClientTurnId ? turn : t).ToArray()
                    : conversation.Turns.Append(turn).ToArray()
            };
            RestoreReview();
            await ReloadGenerationProposalsAsync(id);
            if (disposed || currentRun != runVersion || ProjectId != id) return;
            if (turn.Terminal) pendingTurn = null;
            ConfirmSent(retry, turn);
            // Verification only restores recorded state; it must not start a stream or preparation polling.
            announcement = turn.Terminal ? "Tour enregistré restauré. Aucun nouvel appel." :
                "Tour enregistré encore en cours. Aucun nouvel appel.";
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException)
        {
            if (currentRun == runVersion && !disposed)
                error = "La vérification du tour a échoué. Aucun nouvel appel n'a été lancé. " + exception.Message;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { if (currentRun == runVersion) busy = false; }
    }
    private Task ResumeIdeaAsync() => project?.SourceIdea is { Length: > 0 } source &&
        CanResumeIdea ? RunTurnAsync(new(Guid.NewGuid(), source, [], true)) : Task.CompletedTask;
    private bool CanResumeIdea => project is { Characters.Count: 0, SourceIdea.Length: > 0 } &&
        script is null && storyboard is null && boards.Count == 0 &&
        (project.Type != ProjectType.Book || bookPlan?.Chapters.Count is null or 0) &&
        conversation?.Turns.Count == 0 && pendingTurn is null;

    private async Task SendMessageAsync(string text)
    {
        if (project is null || busy || string.IsNullOrWhiteSpace(text)) return;
        var request = new StudioTurnRequest(Guid.NewGuid(), text.Trim(), selections.ToArray(), false, uploadId);
        await RunTurnAsync(request);
    }

    private async Task RunTurnAsync(StudioTurnRequest request)
    {
        if (project is null || busy) return;
        var projectId = project.ProjectId;
        var currentRun = ++runVersion;
        var journalRefreshed = false;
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
            if (disposed || currentRun != runVersion || ProjectId != projectId) return;
            callback ??= DotNetObjectReference.Create(this);
            var api = Configuration["ApiBaseUrl"] ?? throw new InvalidOperationException("ApiBaseUrl is required.");
            var url = new Uri(new Uri(api), $"api/projects/{projectId:D}/assistant/turns").AbsoluteUri;
            var result = await stream.InvokeAsync<StreamResult>("start", lifetime.Token, streamId, url, token.Value, request, callback);
            if (disposed || currentRun != runVersion || project?.ProjectId != projectId) return;
            if (!result.Cancelled && result.Status is not (>= 200 and < 300))
                error = result.Status == 429 ? "Trop de demandes. Réessayez dans un instant." :
                    result.Code == "turn_active" ? "Un tour est déjà en cours. Actualisez la conversation avant de réessayer." :
                    $"Le tour n'a pas été confirmé (HTTP {result.Status}).";
            await ReloadConversationAsync(projectId);
            if (conversation?.Turns.SingleOrDefault(turn => turn.ClientTurnId == request.ClientTurnId && turn.Terminal) is { } recorded)
            {
                pendingTurn = null;
                ConfirmSent(request, recorded);
            }
            await ReloadChangesAsync(projectId);
            journalRefreshed = true;
            if (disposed || currentRun != runVersion || ProjectId != projectId) return;
            await ReloadProjectAsync(projectId);
            StartProgress();
            announcement = "Conversation actualisée.";
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JSException or JsonException)
        { if (currentRun == runVersion && !disposed) error = "Le tour n'a pas été confirmé. Rechargez la conversation avant de réessayer."; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            if (!disposed && currentRun == runVersion && ProjectId == projectId && !journalRefreshed)
                await ReloadChangesAsync(projectId);
            if (!disposed && currentRun == runVersion && ProjectId == projectId)
                await ReloadGenerationProposalsAsync(projectId);
            if (currentRun == runVersion) busy = false;
        }
    }

    [JSInvokable]
    public Task OnStudioEvent(string eventId, string type, string data) => InvokeAsync(async () =>
    {
        if (disposed || project is null || pendingTurn is null ||
            !eventId.StartsWith(pendingTurn.ClientTurnId.ToString("D") + ":", StringComparison.OrdinalIgnoreCase)) return;
        var request = pendingTurn;
        var currentRun = runVersion;
        if (type == "ui.action")
        {
            using var value = JsonDocument.Parse(data);
            await OpenActionAsync(value.RootElement);
        }
        if (disposed || runVersion != currentRun || pendingTurn != request) return;
        // Events are already persisted by the server. Avoid a database round trip for every SSE event.
        var parts = eventId.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var sequence) || sequence <= 0) return;
        using var payload = JsonDocument.Parse(data);
        if (conversation?.Turns.SingleOrDefault(t => t.ClientTurnId == request.ClientTurnId) is null && type == "turn.started")
        {
            var now = DateTimeOffset.UtcNow;
            conversation ??= new(1, []);
            conversation = conversation with { Turns = conversation.Turns.Append(
                new(request.ClientTurnId, request.Message, request.Selections, request.InitialPreparationConsent,
                    now, now.AddMinutes(1), [], false, false, UploadId: request.UploadId)).ToArray() };
        }
        if (conversation?.Turns.SingleOrDefault(t => t.ClientTurnId == request.ClientTurnId) is { } turn)
        {
            if (turn.Events.Any(e => e.Sequence == sequence)) return;
            conversation = conversation with { Turns = conversation.Turns.Select(t => t == turn
                ? t with { Events = t.Events.Append(new(sequence, type, payload.RootElement.Clone())).OrderBy(e => e.Sequence).ToArray(),
                    PreparationStageId = type == "preparation.reserved" &&
                        payload.RootElement.TryGetProperty("stageId", out var stageId) && stageId.TryGetGuid(out var reservedId)
                        ? reservedId : t.PreparationStageId,
                    BookKickoffRequestId = type == "book.preparation.reserved" &&
                        payload.RootElement.TryGetProperty("requestId", out var bookRequestId) && bookRequestId.TryGetGuid(out var bookId)
                        ? bookId : t.BookKickoffRequestId,
                    BookPreparationConsent = t.BookPreparationConsent || type == "book.preparation.reserved",
                    Terminal = type is "turn.completed" or "turn.error" || t.Terminal }
                : t).ToArray() };
        }
        if (type == "review.result") RestoreReview();
        announcement = type == "job.updated" ? "Préparation actualisée." : "Conversation actualisée.";
        StateHasChanged();
    });

    private async Task ConfirmPreparationAsync(Guid turnId)
    {
        if (project is null || busy) return;
        var id = project.ProjectId;
        var version = loadVersion;
        if (await Dialogs.Confirm("Lancer la préparation de cette histoire ?", "Confirmer", new ConfirmOptions
            { OkButtonText = "Préparer", CancelButtonText = "Annuler" }) != true) return;
        if (disposed || project?.ProjectId != id || version != loadVersion) return;
        busy = true;
        try
        {
            await Studio.PreparationAsync(id, turnId, true, lifetime.Token);
            await ReloadConversationAsync(id);
            await ReloadProjectAsync(id);
            if (version == loadVersion) StartProgress();
        }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException) { if (version == loadVersion) error = exception.Message; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { if (version == loadVersion) busy = false; }
    }

    private async Task ClearAsync()
    {
        if (project is null || busy) return;
        var id = project.ProjectId;
        var version = loadVersion;
        if (await Dialogs.Confirm("Effacer toute la conversation ? Les préparations ne seront pas annulées.",
            "Effacer la conversation", new ConfirmOptions { OkButtonText = "Effacer", CancelButtonText = "Annuler" }) != true) return;
        if (disposed || project?.ProjectId != id || version != loadVersion) return;
        busy = true;
        try { await Studio.DeleteConversationAsync(id, lifetime.Token); await ReloadConversationAsync(id); }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException) { if (version == loadVersion) error = exception.Message; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { if (version == loadVersion) busy = false; }
    }

    private void ToggleSelection(string id)
    {
        if (selections.Contains(id)) selections.Remove(id);
        else if (selections.Count < 8) selections.Add(id);
        else error = "Huit éléments au maximum peuvent être sélectionnés.";
    }
    private void SelectMention(ChangeEventArgs args)
    {
        if (args.Value is string { Length: > 0 } id && !selections.Contains(id))
        {
            ToggleSelection(id);
            var character = project?.Characters.FirstOrDefault(c => c.CharacterId == id);
            if (character is not null) message = (message.TrimEnd() + " @" + character.Name + " ").TrimStart();
        }
    }
    private void MessageChanged(ChangeEventArgs args)
    {
        message = args.Value?.ToString() ?? "";
        foreach (var character in project?.Characters ?? [])
        {
            var mention = "@" + character.Name;
            if (System.Text.RegularExpressions.Regex.IsMatch(message,
                System.Text.RegularExpressions.Regex.Escape(mention) + @"(?=$|[\s,.!?;:])",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant) &&
                !selections.Contains(character.CharacterId))
                ToggleSelection(character.CharacterId);
        }
    }

    private async Task RefreshAsync()
    {
        if (project is null || busy) return;
        var id = project.ProjectId;
        var version = loadVersion;
        busy = true;
        error = artworkError = null;
        try
        {
            await ReloadChangesAsync(id);
            await ReloadGenerationProposalsAsync(id);
            if (version != loadVersion || disposed) return;
            await ReloadConversationAsync(id);
            await ReloadProjectAsync(id);
            if (version != loadVersion || disposed) return;
            bookRecoveryUnverified.RemoveWhere(key => key.Project == id);
            StartProgress();
            announcement = "Conversation actualisée.";
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException)
        { if (version == loadVersion && !disposed) error = exception.Message; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { if (version == loadVersion) busy = false; }
    }

    private void StartProgress()
    {
        if (progressCancellation is not null || project is null || conversation is null) return;
        var turn = conversation.Turns.LastOrDefault(item =>
            (item.InitialPreparationConsent || item.PreparationConsent || item.BookPreparationConsent) &&
            item.Events.LastOrDefault(e => e.Type is "job.updated" or "book.job.updated") is { } job &&
            NeedsPreparationRefresh(job.Data));
        if (turn is null) return;
        progressCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        progressTask = PollProgressAsync(project.ProjectId, turn.ClientTurnId, progressCancellation);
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
                    if (disposed || cancellation.IsCancellationRequested || progressCancellation != cancellation ||
                        project?.ProjectId != projectId) return;
                    await ReloadConversationAsync(projectId);
                    var state = conversation?.Turns.SingleOrDefault(t => t.ClientTurnId == turnId)?
                        .Events.LastOrDefault(e => e.Type is "job.updated" or "book.job.updated");
                    if (state is null || !NeedsPreparationRefresh(state.Data))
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
            if (!disposed && project?.ProjectId == projectId && progressCancellation == cancellation)
                await InvokeAsync(() => { error = "Le suivi de la préparation a échoué. Actualisez pour réessayer."; StateHasChanged(); });
        }
        finally
        {
            if (progressCancellation == cancellation) progressCancellation = null;
            cancellation.Dispose();
        }
    }
    private string Selected(string id) => selections.Contains(id) ? "true" : "false";
    private string SelectionLabel(string id)
    {
        if (project?.Characters.FirstOrDefault(c => c.CharacterId == id) is { } character) return character.Name;
        if (script?.Scenes.FirstOrDefault(scene => scene.Id.ToString("D") == id) is { } scene) return $"Scène {scene.Order}";
        if (bookPlan?.Chapters.FirstOrDefault(chapter => chapter.Id == id) is { } chapter)
            return $"Chapitre {chapter.Number} · {chapter.Title}";
        var panel = CanvasPanels.FirstOrDefault(p => p.Panel.Id.ToString("D") == id);
        return panel.Panel is not null ? $"Case {panel.Slot}" : id;
    }
    private void Announce(string? value) { if (!disposed && value is not null) announcement = value; }
    private static string Text(JsonElement data, string key) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value) ? value.ToString() : "";
    private static string JobState(JsonElement data) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty("stage", out var stage) ? Text(stage, "state") : "État indisponible";
    private static bool NeedsPreparationRefresh(JsonElement data) =>
        JobState(data) is "Queued" or "Running" or "Dispatching" ||
        JobState(data) == "Completed" && data.TryGetProperty("stage", out var stage) &&
        (!stage.TryGetProperty("appliedAt", out var applied) || applied.ValueKind == JsonValueKind.Null) ||
        Text(data, "status") is "Pending" or "Processing";
    private static string JobLabel(JsonElement data) => JobState(data) switch
    {
        "Queued" => "En attente", "Dispatching" => "Envoi en cours", "Running" => "Préparation en cours",
        "Completed" => "Préparation terminée", "Failed" => "Préparation échouée",
        "NeedsIntervention" => "Intervention nécessaire", _ => JobState(data)
    };
    private async Task ReloadArtworkAsync(Guid id)
    {
        IncludeTrackedBoard();
        if (selectedBoard is null || !boards.Any(b => b.GenerationId == selectedBoard))
            selectedBoard = boards.OrderByDescending(b => b.CreatedAt).FirstOrDefault()?.GenerationId;
        if (selectedBoard is not { } boardId) return;
        var version = loadVersion;
        var loaded = await Generation.GetAsync(boardId, lifetime.Token);
        if (disposed || ProjectId != id || version != loadVersion || selectedBoard != boardId) return;
        board = loaded;
        StartArtworkRefresh(id, boardId);
    }
    private void StartArtworkRefresh(Guid id, Guid boardId)
    {
        if (artworkCancellation is not null) return;
        artworkCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        artworkTask = RefreshArtworkAsync(id, boardId, artworkCancellation);
    }
    private async Task RefreshArtworkAsync(Guid id, Guid boardId, CancellationTokenSource cancellation)
    {
        try
        {
            do
            {
                var current = board;
                if (current is null) return;
                // Publish each downloaded panel independently, before waiting for pending artwork.
                await Task.WhenAll(current.Panels.Where(p => p.ImageUri is not null).Select(async panel =>
                {
                    if (panelImages.TryGetValue(panel.Number, out var image) && image.Uri == panel.ImageUri) return;
                    try
                    {
                        var data = await Generation.DownloadDataUrlAsync(panel.ImageUri!, cancellation.Token);
                        if (!IsCurrent()) return;
                        await InvokeAsync(async () =>
                        {
                            panelImages[panel.Number] = (panel.ImageUri!, data);
                            await ImageAvailableAsync(panel.ImageUri!.ToString());
                            StateHasChanged();
                        });
                    }
                    catch (Exception e) when (e is GenerationApiException or HttpRequestException)
                    {
                        if (!IsCurrent()) return;
                        await InvokeAsync(() => { artworkError = "Une image n'a pas pu être chargée. Actualisez pour réessayer."; StateHasChanged(); });
                    }
                }));
                if (current.BoardUri is { } uri && boardImageUri != uri)
                {
                    try
                    {
                        var preview = await Generation.ReadBoardPreviewAsync(uri, cancellation.Token);
                        if (!IsCurrent() || current.LetteringRevision < minimumLetteringRevision) return;
                        await InvokeAsync(() =>
                        {
                            boardImage = preview.DataUrl;
                            boardImageUri = uri;
                            letteringWarnings = preview.LetteringWarnings;
                            StateHasChanged();
                        });
                    }
                    catch (Exception e) when (e is GenerationApiException or HttpRequestException)
                    {
                        if (!IsCurrent()) return;
                        await InvokeAsync(() => { artworkError = "La planche n'a pas pu être chargée. Actualisez pour réessayer."; StateHasChanged(); });
                    }
                }
                if (current.Status is not (GenerationStatus.Pending or GenerationStatus.Processing)) return;
                await Task.Delay(TimeSpan.FromSeconds(5), cancellation.Token);
                var updated = await Generation.GetAsync(boardId, cancellation.Token);
                if (!IsCurrent()) return;
                await InvokeAsync(() => { board = updated; StateHasChanged(); });
            } while (IsCurrent());
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (AccessTokenNotAvailableException e) { if (IsCurrent()) e.Redirect(); }
        catch (Exception e) when (e is GenerationApiException or HttpRequestException or JsonException)
        {
            if (IsCurrent()) await InvokeAsync(() => { artworkError = "Le suivi des images a échoué. Actualisez pour réessayer."; StateHasChanged(); });
        }
        finally
        {
            if (artworkCancellation == cancellation) artworkCancellation = null;
            cancellation.Dispose();
        }
        bool IsCurrent() => !disposed && !cancellation.IsCancellationRequested && ProjectId == id && selectedBoard == boardId;
    }
    private async Task SelectBoardAsync(ChangeEventArgs args)
    {
        if (project is null || busy || !Guid.TryParse(args.Value?.ToString(), out var id) || !boards.Any(b => b.GenerationId == id)) return;
        if (selectedBoard == id) return;
        boardToFollow = null;
        confirmedBoardToTrack = null;
        ResetSelectedBoard(id);
        await RefreshAsync();
    }
    private void ResetSelectedBoard(Guid id)
    {
        artworkCancellation?.Cancel();
        artworkCancellation = null;
        selectedBoard = id;
        panelImages.Clear();
        boardImage = null;
        boardImageUri = null;
        board = null;
        artworkError = null;
        narrationOpen = false;
        ResetLettering();
    }
    private IReadOnlyList<(ComicScriptPanel Panel, int Slot)> CanvasPanels =>
        storyboard?.Draft is { } draft && script is not null
            ? draft.Placements.OrderBy(p => p.Slot).Select(p =>
                (Panel: script.Scenes.SelectMany(s => s.Panels).SingleOrDefault(s => s.Id == p.PanelId), p.Slot))
                .Where(p => p.Panel is not null).Select(p => (p.Panel!, p.Slot)).ToArray()
            : script?.Scenes.OrderBy(s => s.Order).SelectMany(s => s.Panels.OrderBy(p => p.Order))
                .Select((p, i) => (p, i + 1)).ToArray() ?? [];
    private BoardTemplateDefinition CanvasLayout => storyboard?.Draft is { } draft
        ? BoardTemplateDefinitions.Get(draft.Template)
        : BoardTemplateDefinitions.Resolve(BoardTemplate.Standard, Math.Max(1, CanvasPanels.Count));
    private string PanelStyle(int slot)
    {
        var layout = CanvasLayout;
        if (slot < 1 || slot > layout.Slots.Count) return "";
        var cell = layout.Slots[slot - 1];
        return $"grid-row:{cell.Row + 1}/span {cell.RowSpan};grid-column:{cell.Column + 1}/span {cell.ColumnSpan}";
    }
    private PanelGenerationResponse? ArtworkFor(Guid panelId)
    {
        var placement = board?.Run?.StoryboardApproval?.Placements.SingleOrDefault(p => p.PanelId == panelId);
        return placement is null ? null : board?.Panels.SingleOrDefault(p => p.Number == placement.Slot);
    }
    private static string ImageLabel(PanelGenerationResponse? panel) => panel?.Status switch
    {
        PanelGenerationStatus.Completed => "Illustration disponible", PanelGenerationStatus.Processing => "Illustration en cours",
        PanelGenerationStatus.Failed => "Illustration échouée", PanelGenerationStatus.Pending => "Illustration en attente",
        _ => "Aucune illustration générée"
    };
    private async Task OpenActionAsync(JsonElement data)
    {
        if (Text(data, "name") == "export") await OpenExportsAsync();
        else if (Text(data, "name") == "open_narration" && data.TryGetProperty("result", out var result))
            await OpenNarrationAsync(Text(result, "targetId"));
    }
    private async Task OpenNarrationAsync(string? targetId = null)
    {
        if (project?.Type == ProjectType.Book)
        {
            var chapter = bookPlan?.Chapters.SingleOrDefault(item => item.Id == (targetId ?? selectedChapterId));
            if (chapter?.Prose is not { Length: > 0 })
            { error = "La narration sera disponible lorsqu'un chapitre contient du texte enregistré."; return; }
            var narrationProject = project.ProjectId;
            var narrationLoad = loadVersion;
            if (selectedChapterId != chapter.Id)
            {
                selectedChapterId = chapter.Id;
                await ReloadBookChapterImageAsync(chapter);
            }
            if (disposed || narrationLoad != loadVersion || project?.ProjectId != narrationProject || selectedChapterId != chapter.Id) return;
            narrationSource = new(project.ProjectId, ChapterId: chapter.Id);
        }
        else
        {
            if (project is null || board is null)
            { error = "La narration sera disponible lorsqu'une planche sera sauvegardée."; return; }
            var target = targetId is not null && Guid.TryParse(targetId, out var panelId) ? panelId : (Guid?)null;
            var panel = target is { } id ? ArtworkFor(id) : null;
            if (targetId is not null && (target is null || panel is null))
            { error = "Cette case n'est pas présente dans la planche sélectionnée."; return; }
            narrationSource = new(project.ProjectId, board.GenerationId, PanelNumber: panel?.Number);
        }
        narrationOpen = true;
        focusSection = "narration";
        StateHasChanged();
        await Task.CompletedTask;
    }

    private async Task SelectBookChapterAsync(string chapterId)
    {
        var chapter = bookPlan?.Chapters.SingleOrDefault(item => item.Id == chapterId);
        if (chapter is null) return;
        selectedChapterId = chapterId;
        narrationOpen = false;
        narrationSource = null;
        artworkError = null;
        selections.RemoveAll(id => bookPlan!.Chapters.Any(item => item.Id == id));
        ToggleSelection(chapterId);
        await ReloadBookChapterImageAsync(chapter);
    }

    private async Task ReloadBookChapterImageAsync(BookChapterResponse? chapter)
    {
        CancelBookImageDownload();
        if (chapter?.ImageUri is not { } uri || project is null) return;
        var id = project.ProjectId;
        var currentLoad = loadVersion;
        var version = bookImageVersion;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        bookImageCancellation = cancellation;
        loadingBookImageChapterId = chapter.Id;
        bookImageErrors.Remove(chapter.Id);
        try
        {
            // Book image URIs are stable across replacements, and older plans have no image-version contract.
            // Revalidate via the authenticated client on each load/selection/Verify, bypassing browser URI caching.
            var downloadUri = new Uri($"{uri}{(uri.OriginalString.Contains('?') ? "&" : "?")}studioImageRefresh={Guid.NewGuid():N}",
                uri.IsAbsoluteUri ? UriKind.Absolute : UriKind.Relative);
            var data = await Generation.DownloadDataUrlAsync(downloadUri, cancellation.Token);
            if (!IsCurrent()) return;
            var changed = !bookImages.TryGetValue(chapter.Id, out var previous) || previous.Data != data;
            bookImages[chapter.Id] = (uri, data);
            if (changed) announcement = $"Illustration enregistrée du chapitre {chapter.Number} actualisée.";
        }
        catch (AccessTokenNotAvailableException exception) { if (IsCurrent()) exception.Redirect(); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException)
        {
            if (IsCurrent())
                bookImageErrors[chapter.Id] = "L’illustration du chapitre n’a pas pu être chargée. Actualisez pour réessayer. L’image déjà affichée, si présente, est conservée.";
        }
        finally
        {
            if (bookImageCancellation == cancellation)
            {
                bookImageCancellation = null;
                loadingBookImageChapterId = null;
            }
            cancellation.Dispose();
        }
        bool IsCurrent() => !disposed && !cancellation.IsCancellationRequested &&
            currentLoad == loadVersion && version == bookImageVersion && ProjectId == id &&
            project?.ProjectId == id && project.Type == ProjectType.Book && selectedChapterId == chapter.Id &&
            bookPlan?.Chapters.SingleOrDefault(item => item.Id == chapter.Id)?.ImageUri == uri;
    }

    private void CancelBookImageDownload()
    {
        bookImageVersion++;
        bookImageCancellation?.Cancel();
        bookImageCancellation = null;
        loadingBookImageChapterId = null;
    }

    private Task ProposeBookChapterImageAsync(BookChapterResponse chapter) =>
        ProposeBookGenerationAsync(new("book_chapter", [], "Illustration du chapitre demandée par l’auteur.", ChapterId: chapter.Id));

    private Task ProposeBookProseRewriteAsync(BookChapterResponse chapter) =>
        ProposeBookGenerationAsync(new("book_prose", [], "Réécriture complète du chapitre demandée par l’auteur.", ChapterId: chapter.Id));

    private Task ProposeBookRemainingImagesAsync() =>
        ProposeBookGenerationAsync(new("book_remaining", [], "Illustrations restantes du livre demandées par l’auteur."));

    private async Task ProposeBookGenerationAsync(StudioGenerationRequest request)
    {
        if (project is null || busy || generationLoading || generationError is not null) return;
        var version = loadVersion;
        await ProposeGenerationAsync(request);
        if (!disposed && version == loadVersion && error is null &&
            generationProposals.SingleOrDefault(item => item.Proposal.Id == focusGeneration &&
                item.Proposal.Scope == request.Scope && item.Proposal.ConfirmedAt is null)?.Proposal is { } proposal)
            announcement = $"Proposition payante : {BookOperationLabel(proposal)}. Rien n’a démarré ; une confirmation séparée est nécessaire.";
    }

    private async Task ConfirmStudioGenerationAsync(StudioGenerationStatus status)
    {
        if (project is null || busy || generationLoading || generationError is not null ||
            generationProposals.SingleOrDefault(item => item.Proposal.Id == status.Proposal.Id) is not { Status: "Proposed" } current ||
            current.Proposal.ConfirmedAt is not null || GenerationVerifyOnly(current)) return;
        var version = loadVersion;
        await GenerationCommandAsync(status.Proposal.Id, false);
        if (!disposed && version == loadVersion && error is null && focusGeneration == status.Proposal.Id &&
            status.Proposal.Scope.StartsWith("book_", StringComparison.Ordinal))
            announcement = $"Confirmation enregistrée : {BookOperationLabel(status.Proposal)}. En cas de réussite, le contenu enregistré est remplacé, sans sélection de version.";
    }

    private static string BookOperationLabel(StudioGenerationProposal proposal) =>
        $"{proposal.Images} {(proposal.Scope == "book_prose" ? "réécriture(s)" : "illustration(s)")} · chapitres : " +
        string.Join(", ", proposal.ChapterIds ?? (proposal.ChapterId is { } chapterId ? [chapterId] : []));

    private StudioGenerationStatus? BookGenerationJob(JsonElement data)
    {
        var id = Text(data, "generationProposalId");
        if (string.IsNullOrEmpty(id)) id = Text(data, "proposalId");
        return Guid.TryParse(id, out var proposalId)
            ? generationProposals.SingleOrDefault(item => item.Proposal.Id == proposalId &&
                item.Proposal.Scope.StartsWith("book_", StringComparison.Ordinal)) : null;
    }

    private string StudioGenerationJobLabel(JsonElement data) => BookGenerationJob(data) is { } job
        ? $"{job.Status} · {BookOperationLabel(job.Proposal)} · {job.Completed} terminée(s) · {job.Failed} échec(s)."
        : GenerationJobLabel(data);

    // The book's export button is keyed by the same project id, and keys must be unique among siblings.
    private (Guid? ProjectId, string Tool) AuthorToolsKey => (project?.ProjectId, "author-tools");

    private bool BookExportDisabled => busy || bookPlan is null || bookPlan.IsGenerating ||
        bookPlan.Status != GenerationStatus.Completed || bookPlan.Chapters.Count == 0 ||
        bookPlan.Chapters.Any(chapter => string.IsNullOrWhiteSpace(chapter.Prose) ||
            chapter.ProseStatus == GenerationStatus.Processing || chapter.ImageStatus == GenerationStatus.Processing);

    private static bool Flag(JsonElement data, string key) => data.ValueKind == JsonValueKind.Object &&
        data.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;

    private static Guid? BookJobRequestId(JsonElement data) =>
        Guid.TryParse(Text(data, "requestId"), out var id) && id != Guid.Empty ? id : null;

    private bool BookRecoveryUnconfirmed(Guid turnId, JsonElement data) =>
        Flag(data, "recoveryUnconfirmed") || ProjectId is { } id && BookJobRequestId(data) is { } requestId &&
            bookRecoveryUnverified.Contains((id, turnId, requestId));

    private bool CanRecoverBook(Guid turnId, JsonElement data, string action) =>
        project?.Type == ProjectType.Book && BookJobRequestId(data) is { } requestId &&
        !BookRecoveryUnconfirmed(turnId, data) && (action switch
        {
            "resend" => Flag(data, "canResendKickoff"),
            "retry" => Flag(data, "kickoffOutcomeUnconfirmed") &&
                Guid.TryParse(Text(data, "retriableKickoffRequestId"), out var retryId) && retryId == requestId,
            _ => false
        });

    private JsonElement? CurrentBookJob(Guid turnId) => conversation?.Turns.SingleOrDefault(turn => turn.ClientTurnId == turnId)?
        .Events.LastOrDefault(item => item.Type == "book.job.updated")?.Data;

    private async Task RecoverBookAsync(Guid turnId, string action, Guid expectedRequestId)
    {
        if (project is null || busy || CurrentBookJob(turnId) is not { } card ||
            BookJobRequestId(card) != expectedRequestId || !CanRecoverBook(turnId, card, action)) return;
        var id = project.ProjectId;
        var version = loadVersion;
        var key = (Project: id, Turn: turnId, Request: expectedRequestId);
        busy = true; // Also suppresses repeated clicks while either confirmation dialog is open.
        error = null;
        try
        {
            if (await Dialogs.Confirm(action == "resend"
                ? $"Renvoyer le message de préparation enregistré pour {Text(card, "requestedChapterCount")} chapitre(s), demande {expectedRequestId:N} ? Aucun nouvel identifiant de préparation n’est créé."
                : $"Autoriser une nouvelle préparation pour {Text(card, "requestedChapterCount")} chapitre(s), à partir de la demande {expectedRequestId:N} ?",
                "Confirmer la reprise du livre", new ConfirmOptions { OkButtonText = "Continuer", CancelButtonText = "Annuler" }) != true) return;
            if (!IsCurrent()) return;
            if (action == "retry" && await Dialogs.Confirm(
                "Le résultat de l’ancien appel au fournisseur est inconnu. Une nouvelle préparation peut entraîner un coût supplémentaire, même si l’ancienne demande a abouti. Autoriser cet appel supplémentaire ?",
                "Résultat fournisseur inconnu", new ConfirmOptions { OkButtonText = "Autoriser l’appel supplémentaire", CancelButtonText = "Annuler" }) != true) return;
            if (!IsCurrent() || CurrentBookJob(turnId) is not { } current ||
                BookJobRequestId(current) != expectedRequestId || !CanRecoverBook(turnId, current, action)) return;
            if (!bookRecoveryCommands.TryGetValue(key, out var command) || command.Action != action)
                bookRecoveryCommands[key] = command = new(Guid.NewGuid(), expectedRequestId.ToString("N"), action, true);
            bookRecoveryUnverified.Add(key);
            await Studio.BookRecoveryAsync(id, turnId, command, lifetime.Token);
            if (!IsCurrent()) return;
            await ReloadConversationAsync(id);
            if (!IsCurrent()) return;
            await ReloadProjectAsync(id);
            if (!IsCurrent()) return;
            bookRecoveryUnverified.Remove(key);
            StartProgress();
            announcement = "État de la préparation du livre actualisé après votre commande. Aucun renvoi automatique.";
        }
        catch (AccessTokenNotAvailableException exception) { if (IsCurrent()) exception.Redirect(); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        {
            if (IsCurrent())
            {
                error = "Reprise non confirmée. Vérification uniquement : actualisez les états sauvegardés, sans renvoi automatique. " + exception.Message;
                if (bookRecoveryUnverified.Contains(key))
                {
                    try
                    {
                        await ReloadConversationAsync(id);
                        if (IsCurrent()) await ReloadProjectAsync(id);
                    }
                    catch (AccessTokenNotAvailableException unavailable) { if (IsCurrent()) unavailable.Redirect(); }
                    catch (Exception refreshError) when (refreshError is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
                    {
                        if (IsCurrent()) error += " Les états sauvegardés n’ont pas pu être vérifiés. " + refreshError.Message;
                    }
                }
            }
        }
        finally { if (IsCurrent()) busy = false; }
        bool IsCurrent() => !disposed && version == loadVersion && ProjectId == id && project?.ProjectId == id;
    }
    private async Task OpenExportsAsync()
    {
        exportOpen = true;
        focusSection = "exports";
        StateHasChanged();
        await Task.CompletedTask;
    }
    private Task ToggleThemeAsync() => JS.InvokeVoidAsync("maiStudio.toggleTheme").AsTask();

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        runVersion++;
        loadVersion++;
        CancelBookImageDownload();
        lifetime.Cancel();
        if (progressTask is not null) await progressTask;
        if (artworkTask is not null) await artworkTask;
        if (generationTask is not null) await generationTask;
        if (stream is not null)
        {
            try { await stream.InvokeVoidAsync("stop", streamId); await stream.DisposeAsync(); }
            catch (JSDisconnectedException) { }
        }
        callback?.Dispose();
        lifetime.Dispose();
    }

    private sealed record StreamResult(int? Status = null, bool Cancelled = false, string? Code = null);
}
