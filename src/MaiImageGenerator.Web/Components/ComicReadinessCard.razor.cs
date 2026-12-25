using System.Net;
using System.Text.Json;
using MaiImageGenerator.Web.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace MaiImageGenerator.Web.Components;

public partial class ComicReadinessCard
{
    [Parameter] public Guid ProjectId { get; set; }
    [Parameter] public string? Idea { get; set; }
    [Parameter] public BoardTemplate Template { get; set; }
    [Parameter] public IReadOnlyList<CharacterDraft> Characters { get; set; } = [];
    [Parameter] public bool Locked { get; set; }
    [Parameter] public bool Generating { get; set; }
    [Parameter] public bool EditorsDirty { get; set; }
    [Parameter] public bool UnsavedNames { get; set; }
    [Parameter] public EventCallback<CharacterDraft> SaveCharacter { get; set; }
    [Parameter] public EventCallback NamesChanged { get; set; }
    [Parameter] public EventCallback<(CharacterDraft Character, InputFileChangeEventArgs Args)> Upload { get; set; }
    [Parameter] public EventCallback Applied { get; set; }
    [Parameter] public EventCallback<bool> BusyChanged { get; set; }
    [Parameter] public EventCallback OpenStory { get; set; }
    [Parameter] public EventCallback OpenStoryboard { get; set; }
    [Parameter] public EventCallback<GenerationResponse> BoardSubmitted { get; set; }

    private readonly CancellationTokenSource lifetime = new();
    private Task polling = Task.CompletedTask;
    private ComicPreparationStageStatus? stage;
    private ComicScriptDraft? script;
    private ComicStoryboardWorkspace? workspace;
    private readonly Dictionary<string, ReadinessCharacterRow> photoInputs = [];
    private ElementReference heading, confirmation, illustrateButton;
    private string? error, confirmMissing;
    private bool busy, initialized, needsReload;
    private FocusTarget? moveFocus;
    private Guid? loadedStage;
    private enum FocusTarget { Heading, Confirmation, Photos }
    private string MissingPhotoMessage => $"{confirmMissing} {(Characters.Count(character => character.References.Count == 0) == 1 ? "n’a pas de photo : son" : "n’ont pas de photo : leur")} apparence pourra varier d’une case à l’autre. Illustrer quand même ?";
    private IEnumerable<string> DisabledReasons
    {
        get
        {
            if (UnsavedNames) yield return "Enregistrez les noms modifiés avant d’illustrer.";
            if (EditorsDirty) yield return "Enregistrez les modifications du scénario ou du storyboard, puis rechargez les révisions.";
            if (Generating) yield return "Une génération est déjà en cours.";
            if (needsReload) yield return "Le projet a changé ou l’envoi n’est pas confirmé. Rechargez les révisions avant d’illustrer.";
            if (busy || Locked && !Generating) yield return "Une opération est en cours ; patientez avant d’illustrer.";
        }
    }
    private bool CanIllustrate => !DisabledReasons.Any() && workspace?.Draft is { Revision: > 0 } draft &&
        draft.ScriptRevision == script?.Revision && workspace.ScriptRevision == script.Revision;
    private string StageMessage => stage?.State switch
    {
        ComicPreparationState.Dispatching => "Envoi de la préparation en cours.",
        ComicPreparationState.DispatchUnconfirmed => "L’envoi n’a pas été confirmé. Vérifiez l’état avant de réessayer l’envoi.",
        ComicPreparationState.Queued => "Préparation en attente.",
        ComicPreparationState.Running => "Écriture du scénario et préparation du casting en cours.",
        ComicPreparationState.Completed when stage.AppliedAt is null => "La préparation est prête. Elle sera appliquée sans remplacer votre travail.",
        ComicPreparationState.Completed => "Chargement de la préparation enregistrée.",
        ComicPreparationState.Unknown => "La tentative précédente a peut-être été facturée, mais son résultat n’a pas été confirmé. Réessayer démarre une nouvelle tentative bornée.",
        ComicPreparationState.Expired => "Le délai de préparation est dépassé. Le projet n’a pas été modifié.",
        ComicPreparationState.Stale => "Le projet a changé : cette préparation ne peut plus être appliquée. Votre travail est conservé.",
        ComicPreparationState.Failed when stage.Reason is "content-safety" or "content-safety-rejected" or "refusal" => "La préparation a été refusée par la sécurité du contenu. Le projet n’a pas été modifié.",
        ComicPreparationState.Failed when stage.Reason is "invalid-output" => "La réponse est invalide après la réparation autorisée. Le projet n’a pas été modifié.",
        ComicPreparationState.Failed when stage.Reason is "provider-timeout" or "deadline" => "Le délai de préparation est dépassé. Le projet n’a pas été modifié.",
        ComicPreparationState.Failed => "La préparation a échoué. Le projet n’a pas été modifié.",
        _ => "L’état de préparation n’a pas pu être vérifié."
    };

    protected override async Task OnParametersSetAsync()
    {
        if (EditorsDirty) needsReload = true;
        if (initialized) return;
        initialized = true;
        await RefreshAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (moveFocus is not { } target) return;
        moveFocus = null;
        var element = target switch
        {
            FocusTarget.Confirmation => confirmation,
            FocusTarget.Photos => FirstMissingPhotoInput() ?? (CanIllustrate ? illustrateButton : heading),
            _ => heading
        };
        await element.FocusAsync();
    }

    private ElementReference? FirstMissingPhotoInput() =>
        Characters.FirstOrDefault(character => character.References.Count == 0) is { } missing &&
        photoInputs.TryGetValue(missing.Id, out var input) && !busy && !Locked ? input.PhotoElement : null;

    private void DismissPhotoConfirmation()
    {
        confirmMissing = null;
        moveFocus = FocusTarget.Photos;
    }

    private async Task RefreshAsync()
    {
        if (busy) return;
        await RunAsync(async token =>
        {
            stage = await GenerationClient.GetComicKickoffAsync(ProjectId, token);
            if (stage is { State: ComicPreparationState.Completed, AppliedAt: null } && !EditorsDirty && !UnsavedNames && !Locked)
                await ApplyCoreAsync(token);
            else if (stage?.AppliedAt is not null)
                await LoadReadyAsync(token);
        });
        SchedulePolling();
    }

    private Task ApplyAsync() => busy || Locked || EditorsDirty || UnsavedNames ? Task.CompletedTask
        : RunAsync(ApplyCoreAsync);

    private async Task ApplyCoreAsync(CancellationToken token)
    {
        if (stage is not { State: ComicPreparationState.Completed } completed) return;
        await GenerationClient.ApplyComicKickoffAsync(ProjectId, completed.Id, token);
        stage = completed with { AppliedAt = DateTimeOffset.UtcNow };
        await LoadReadyAsync(token);
    }

    private async Task LoadReadyAsync(CancellationToken token)
    {
        if (EditorsDirty || UnsavedNames)
        {
            needsReload = true;
            return;
        }
        var savedScript = await GenerationClient.GetComicScriptAsync(ProjectId, token);
        var savedStoryboard = await GenerationClient.GetComicStoryboardAsync(ProjectId, token);
        if (savedScript is null || savedStoryboard?.Draft is not { } draft ||
            draft.ScriptRevision != savedScript.Revision || savedStoryboard.ScriptRevision != savedScript.Revision)
            throw new Services.GenerationApiException("Le scénario et le storyboard ne correspondent plus. Ajustez le storyboard avant d’illustrer.", HttpStatusCode.Conflict);
        script = savedScript;
        workspace = savedStoryboard;
        needsReload = false;
        await Applied.InvokeAsync();
        if (loadedStage != stage?.Id)
        {
            loadedStage = stage?.Id;
            moveFocus = FocusTarget.Heading;
        }
    }

    private Task NameChangedAsync()
    {
        confirmMissing = null;
        return NamesChanged.InvokeAsync();
    }

    private async Task RetryAsync()
    {
        if (busy || Locked || EditorsDirty || UnsavedNames || stage?.IsPending == true) return;
        await RunAsync(async token =>
        {
            stage = await GenerationClient.StartComicKickoffAsync(ProjectId,
                new(1, Idea ?? string.Empty, stage?.Template ?? Template), token);
        });
        SchedulePolling();
    }

    private async Task DispatchAsync()
    {
        if (busy || Locked || stage is not { IsPending: true } current) return;
        await RunAsync(async token => stage = await GenerationClient.RetryComicPreparationDispatchAsync(ProjectId, current.Id, token));
        SchedulePolling();
    }

    private async Task IllustrateAsync(bool confirmed)
    {
        if (!CanIllustrate || workspace?.Draft is not { } displayed || script is null) return;
        var missing = Characters.Where(character => character.References.Count == 0).Select(character => character.Name).ToArray();
        var missingNames = string.Join(" et ", missing);
        if (missing.Length > 0 && (!confirmed || confirmMissing != missingNames))
        {
            confirmMissing = missingNames;
            moveFocus = FocusTarget.Confirmation;
            return;
        }
        confirmMissing = null;
        if (confirmed) moveFocus = FocusTarget.Heading;
        await RunAsync(async token =>
        {
            var board = await GenerationClient.ApproveAndIllustrateAsync(ProjectId, displayed, token,
                approved: saved => workspace = saved);
            await BoardSubmitted.InvokeAsync(board);
        }, submitting: true);
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, bool submitting = false)
    {
        busy = true;
        error = null;
        await BusyChanged.InvokeAsync(true);
        try { await action(lifetime.Token); }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Services.GenerationApiException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            needsReload = true;
            error = "Le projet ou les révisions ont changé. Votre travail est conservé. Vérifiez les données enregistrées avant de continuer.";
        }
        catch (Exception exception) when (exception is Services.GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        {
            if (!lifetime.IsCancellationRequested)
            {
                needsReload |= submitting;
                error = submitting
                    ? "L’envoi de la planche n’a pas été confirmé. Vérifiez les planches et rechargez les révisions avant de réessayer."
                    : "Impossible de confirmer la préparation. Actualisez l’état pour réessayer ; votre travail est conservé.";
            }
        }
        finally
        {
            busy = false;
            await BusyChanged.InvokeAsync(false);
        }
    }

    private void SchedulePolling()
    {
        if (stage?.IsPending == true && polling.IsCompleted && !lifetime.IsCancellationRequested)
            polling = PollAsync();
    }

    private async Task PollAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            while (await timer.WaitForNextTickAsync(lifetime.Token))
            {
                if (stage?.IsPending != true || error is not null) break;
                await InvokeAsync(async () => { await RefreshAsync(); StateHasChanged(); });
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    private string UsageLabel(string characterId)
    {
        var panels = script!.Scenes.OrderBy(scene => scene.Order).SelectMany(scene => scene.Panels.OrderBy(panel => panel.Order));
        var numbers = panels.Select((panel, index) => (panel, number: index + 1))
            .Where(item => item.panel.Characters.Any(character => character.CharacterId == characterId) ||
                item.panel.Dialogue?.Any(line => line.SpeakerId == characterId) == true)
            .Select(item => item.number).ToArray();
        return numbers.Length == 0 ? "N’apparaît dans aucune case" : $"Apparaît dans les cases {string.Join(", ", numbers)}";
    }

    private static string TemplateLabel(BoardTemplate template) => template switch
    {
        BoardTemplate.Storyline => "Strip",
        BoardTemplate.Dynamic1 => "Dynamique",
        BoardTemplate.Dynamic2 => "Ouverture cinéma",
        _ => "Standard"
    };

    public async ValueTask DisposeAsync()
    {
        lifetime.Cancel();
        await polling;
        lifetime.Dispose();
    }
}
