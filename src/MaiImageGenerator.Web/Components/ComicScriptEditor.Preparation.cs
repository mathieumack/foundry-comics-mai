using System.Net;
using System.Text.Json;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace MaiImageGenerator.Web.Components;

public partial class ComicScriptEditor
{
    private ComicPreparationStageStatus? preparation;
    private string? preparationReadError, preparationActionError;
    private bool wasStoryActive, preparationKnown, preparationCommand, pollingPreparation, confirmPreparationReplacement;
    private int preparationReadVersion, draftChangeVersion;
    private int? preparedDraftVersion;
    private DateTimeOffset checkUnconfirmedUntil;
    private int ScriptRevision => draft?.Revision ?? 0;
    private string? PreparationIdea => draft is null ? Idea : draft.Brief.Idea;
    private bool PreparationIsPending => preparationCommand ||
        preparation is { IsPending: true } stage && stage.ScriptRevision == ScriptRevision;
    private bool PreparationUsesDifferentRevision => preparation is { } stage &&
        stage.ScriptRevision != ScriptRevision && stage.State != ComicPreparationState.Stale;
    private bool MayStartNewPreparation => preparation is null ||
        preparation.State == ComicPreparationState.Stale && preparation.ScriptRevision < ScriptRevision;
    private bool CanStartPreparation => Active && preparationKnown && !preparationCommand && !DraftLocked &&
        !reloadRequired && MayStartNewPreparation && DateTimeOffset.UtcNow >= checkUnconfirmedUntil &&
        !string.IsNullOrWhiteSpace(PreparationIdea);
    private bool CanRetryPreparation => preparationKnown && !reloadRequired &&
        preparation is { IsPending: true } stage && stage.ScriptRevision == ScriptRevision &&
        stage.RetryDispatchAt is { } retryAt && DateTimeOffset.UtcNow >= retryAt &&
        DateTimeOffset.UtcNow < stage.Deadline;
    private ComicScriptDraft? PreparedProposal => preparation is { State: ComicPreparationState.Completed } stage &&
        stage.ScriptRevision == ScriptRevision ? stage.Proposal : null;
    private bool CanUsePreparedProposal => Active && preparationKnown && !preparationCommand && !DraftLocked &&
        !reloadRequired && PreparedProposal is not null;

    private string PreparationMessage
    {
        get
        {
            if (preparationCommand) return "Vérification de la préparation…";
            if (preparedDraftVersion == draftChangeVersion && dirty)
                return "Proposition chargée dans le brouillon. Enregistrez le scénario pour continuer.";
            if (preparation is null)
                return DateTimeOffset.UtcNow < checkUnconfirmedUntil ? "Recherche d’une préparation enregistrée…" :
                    preparationKnown ? "Aucune préparation enregistrée." : "État de la préparation non vérifié.";
            if (PreparationUsesDifferentRevision)
                return "Cette préparation correspond à une autre version du scénario. Rechargez le scénario enregistré.";
            var message = preparation.State switch
            {
                ComicPreparationState.Dispatching => "Envoi de la préparation en cours.",
                ComicPreparationState.DispatchUnconfirmed => "L’envoi n’a pas été confirmé. Vérifiez l’état avant de réessayer l’envoi.",
                ComicPreparationState.Queued => "Préparation en attente.",
                ComicPreparationState.Running => "Préparation du scénario en cours.",
                ComicPreparationState.Completed => "La proposition est prête à être relue.",
                ComicPreparationState.Failed => "La préparation a échoué. Votre scénario n’a pas été modifié.",
                ComicPreparationState.Unknown => "La préparation a pu s’exécuter, mais aucun résultat n’a été confirmé.",
                ComicPreparationState.Expired => "Le délai de préparation est dépassé. Aucun résultat n’est disponible.",
                ComicPreparationState.Stale => "Cette préparation est obsolète : les données du projet ou le scénario ont changé.",
                _ => "État de préparation non pris en charge."
            };
            if (!preparation.IsPending && preparation.State != ComicPreparationState.Completed && !MayStartNewPreparation)
                message += " Vous pouvez continuer à écrire ou enregistrer une nouvelle révision avant de préparer à nouveau.";
            return preparationKnown ? message : $"Dernier état connu : {message}";
        }
    }

    private async Task RefreshPreparationAsync()
    {
        if (preparationCommand || lifetime.IsCancellationRequested) return;
        await ReadPreparationAsync(lifetime.Token);
        SchedulePreparationPolling();
    }

    private async Task<bool> ReadPreparationAsync(CancellationToken token)
    {
        var version = ++preparationReadVersion;
        try
        {
            var stage = await GenerationClient.GetComicPreparationAsync(ProjectId, token);
            if (token.IsCancellationRequested || version != preparationReadVersion) return false;
            SetPreparation(stage);
            if (stage?.ScriptRevision == ScriptRevision && checkUnconfirmedUntil != default)
            {
                checkUnconfirmedUntil = default;
                preparationActionError = null;
            }
            return true;
        }
        catch (AccessTokenNotAvailableException exception)
        {
            if (!token.IsCancellationRequested && version == preparationReadVersion) exception.Redirect();
        }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        {
            if (!token.IsCancellationRequested && version == preparationReadVersion)
            {
                preparationKnown = false;
                preparationReadError = "Impossible de vérifier l’état enregistré de la préparation. Actualisez pour réessayer.";
            }
        }
        return false;
    }

    private void SetPreparation(ComicPreparationStageStatus? stage)
    {
        if (preparation?.Id != stage?.Id || preparation?.State != stage?.State)
            confirmPreparationReplacement = false;
        preparation = stage;
        preparationKnown = true;
        preparationReadError = null;
    }

    private Task StartPreparationAsync()
    {
        if (!CanStartPreparation) return Task.CompletedTask;
        var brief = draft is null ? ComicScriptDraft.Start(Idea, Template, null, []).Brief
            : JsonSerializer.SerializeToElement(draft.Brief, JsonSerializerOptions.Web).Deserialize<ComicScriptBrief>(JsonSerializerOptions.Web)!;
        var request = new ComicScriptProposalRequest(1, ScriptRevision, brief, creatorCharacterIds.ToArray());
        return SendPreparationCommandAsync(request.Revision, null,
            token => GenerationClient.StartComicPreparationAsync(ProjectId, request, token));
    }

    private Task RetryPreparationDispatchAsync()
    {
        if (!Active || DraftLocked || preparationCommand || !CanRetryPreparation || preparation is not { } stage)
            return Task.CompletedTask;
        return SendPreparationCommandAsync(stage.ScriptRevision, stage.Id,
            token => GenerationClient.RetryComicPreparationDispatchAsync(ProjectId, stage.Id, token));
    }

    private async Task SendPreparationCommandAsync(
        int revision, Guid? stageId, Func<CancellationToken, Task<ComicPreparationStageStatus>> send)
    {
        preparationCommand = true;
        preparationReadVersion++;
        preparationActionError = null;
        var token = lifetime.Token;
        try
        {
            var stage = await send(token);
            token.ThrowIfCancellationRequested();
            if (stage.ScriptRevision != revision || (stageId is { } id && stage.Id != id))
                throw new GenerationApiException("The response did not match the requested preparation.");
            SetPreparation(stage);
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (GenerationApiException exception) when (exception.StatusCode is HttpStatusCode.BadRequest or
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            preparationActionError = $"La demande de préparation a été refusée (HTTP {(int)exception.StatusCode.Value}). Vérifiez le brief et le projet.";
        }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        {
            if (token.IsCancellationRequested) return;
            preparationActionError = exception is GenerationApiException { StatusCode: HttpStatusCode.Conflict }
                ? "La demande est en conflit avec le scénario ou une préparation existante. Vérifiez l’état sans relancer la préparation."
                : "La demande n’a pas été confirmée. L’atelier vérifie si elle a été enregistrée sans la renvoyer.";
            checkUnconfirmedUntil = DateTimeOffset.UtcNow.AddSeconds(35);
            await ReadPreparationAsync(token);
        }
        finally
        {
            preparationCommand = false;
            SchedulePreparationPolling();
        }
    }

    private Task SelectPreparedProposalAsync()
    {
        if (!CanUsePreparedProposal) return Task.CompletedTask;
        if (!dirty) return ApplyPreparedProposalAsync();
        confirmPreparationReplacement = true;
        return Task.CompletedTask;
    }

    private async Task ApplyPreparedProposalAsync()
    {
        if (!CanUsePreparedProposal || dirty && !confirmPreparationReplacement) return;
        var id = preparation!.Id;
        var version = draftChangeVersion;
        preparationCommand = true;
        preparationActionError = null;
        var token = lifetime.Token;
        try
        {
            if (!await ReadPreparationAsync(token) || !Active || token.IsCancellationRequested) return;
            if (preparation?.Id != id || PreparedProposal is not { } proposal)
            {
                preparationActionError = "Cette proposition n’est plus disponible pour le scénario affiché. Votre brouillon n’a pas été modifié.";
                return;
            }
            if (version != draftChangeVersion || DraftLocked || reloadRequired)
            {
                preparationActionError = "Le brouillon a changé pendant la vérification. Vos modifications ont été conservées.";
                return;
            }
            await SetDraftFromProposalAsync(proposal);
            preparedDraftVersion = draftChangeVersion;
        }
        finally
        {
            preparationCommand = false;
            confirmPreparationReplacement = false;
            SchedulePreparationPolling();
        }
    }

    private void DraftChanged()
    {
        draftChangeVersion++;
        confirmPreparationReplacement = false;
    }

    private void SchedulePreparationPolling()
    {
        if (Active && !pollingPreparation && !lifetime.IsCancellationRequested && ShouldPollPreparation())
            _ = PollPreparationAsync(lifetime.Token);
    }

    private bool ShouldPollPreparation() => DateTimeOffset.UtcNow < checkUnconfirmedUntil ||
        preparation is { IsPending: true } stage && (preparationKnown || DateTimeOffset.UtcNow < stage.Deadline);

    private async Task PollPreparationAsync(CancellationToken token)
    {
        pollingPreparation = true;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            while (await timer.WaitForNextTickAsync(token) && Active && ShouldPollPreparation())
            {
                await InvokeAsync(async () =>
                {
                    if (!preparationCommand)
                    {
                        await ReadPreparationAsync(token);
                        if (!token.IsCancellationRequested && Active) StateHasChanged();
                    }
                });
            }
            if (!token.IsCancellationRequested && Active) await InvokeAsync(StateHasChanged);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { pollingPreparation = false; }
    }
}
