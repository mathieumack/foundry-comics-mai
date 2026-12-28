using System.Text.Json;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Radzen;

namespace MaiImageGenerator.Web.Pages;

public partial class AssistantStudio
{
    private async Task ReloadChangesAsync(Guid id)
    {
        var version = loadVersion;
        if (disposed || ProjectId != id) return;
        journalLoading = true;
        journalError = null;
        try
        {
            var loaded = await Studio.ChangesAsync(id, lifetime.Token);
            if (!disposed && ProjectId == id && version == loadVersion) changes = loaded;
        }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException)
        {
            if (!disposed && ProjectId == id && version == loadVersion)
                journalError = "Le journal n'a pas pu être actualisé. Les états affichés peuvent être anciens. " + exception.Message;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (OperationCanceledException)
        {
            if (!disposed && ProjectId == id && version == loadVersion)
                journalError = "Le chargement du journal a été interrompu. Actualisez pour vérifier les états enregistrés.";
        }
        finally { if (version == loadVersion) journalLoading = false; }
    }

    private async Task ChangeAsync(Guid changeId, StudioChangeAction action)
    {
        if (project is null || busy || journalLoading || journalError is not null) return;
        var id = project.ProjectId;
        var version = loadVersion;
        busy = true;
        error = null;
        try
        {
            await Studio.ChangeAsync(id, changeId, action, lifetime.Token);
            if (disposed || ProjectId != id || version != loadVersion) return;
            if (action is StudioChangeAction.Apply or StudioChangeAction.Undo) focusChange = changeId;
            announcement = action switch
            {
                StudioChangeAction.Apply => "Retouche appliquée. Aucune image générée ni sélectionnée.",
                StudioChangeAction.Undo => "Retouche annulée. Les illustrations restent inchangées.",
                _ => "Proposition refusée."
            };
        }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException)
        { if (!disposed && version == loadVersion) error = exception.Message; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (OperationCanceledException)
        {
            if (!disposed && version == loadVersion)
                error = "La retouche n'a pas été confirmée. Vérifiez le journal avant toute nouvelle action.";
        }
        finally
        {
            if (!disposed && ProjectId == id && version == loadVersion)
            {
                // Even a lost response or a conflict can hide a committed transition.
                await ReloadChangesAsync(id);
                try { await ReloadProjectAsync(id); }
                catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
                catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException)
                { if (version == loadVersion) error = "Le contenu n'a pas pu être actualisé. " + exception.Message; }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
                catch (OperationCanceledException)
                { if (version == loadVersion) error = "Le contenu n'a pas pu être actualisé. Actualisez pour vérifier la retouche."; }
                if (version == loadVersion) busy = false;
            }
        }
    }

    private string? ArtworkReviewLabel(Guid panelId)
    {
        var artwork = ArtworkFor(panelId);
        if (artwork?.ImageUri is null) return null;
        var sourceRevision = board?.Run?.StoryboardApproval?.ScriptRevision;
        var knownRevisions = sourceRevision is > 0 && script?.Revision is > 0;
        var uncertain = !knownRevisions;
        foreach (var change in changes.Where(change => change.State == StudioChangeState.Applied &&
            (change.Target.Type == "panel" && string.Equals(change.Target.Id, panelId.ToString("D"), StringComparison.OrdinalIgnoreCase) ||
             change.Impact?.OutdatedPanels.Contains(artwork.Number) == true)))
        {
            if (change.Kind.StartsWith("script.", StringComparison.Ordinal))
            {
                // A proposal's impact is historical, not a verdict on every later board.
                if (knownRevisions && sourceRevision == script!.Revision) continue;
                if (sourceRevision is > 0 && change.Expected?.Script is > 0)
                {
                    if (sourceRevision > change.Expected.Script) continue;
                    return "Illustration à vérifier · données modifiées";
                }
            }
            if (board?.CreatedAt is { } created && created != default && change.CreatedAt != default &&
                created < change.CreatedAt)
                return "Illustration à vérifier · données modifiées";
            // CreatedAt dates the proposal, not its application. A newer board alone
            // cannot prove that a non-script edit was incorporated.
            uncertain = true;
        }
        if (knownRevisions && sourceRevision != script!.Revision)
            return "Illustration à vérifier · révision du scénario différente";
        return uncertain ? "Illustration · provenance incertaine, impact à vérifier" : null;
    }

    private void ConfirmSent(StudioTurnRequest request, StudioConversationTurn turn)
    {
        if (!turn.Terminal || turn.Events.Any(item => item.Type == "turn.error")) return;
        if (message.Trim() == request.Message) message = "";
        if (uploadId == request.UploadId) uploadId = null;
    }

    private async Task UploadAsync(InputFileChangeEventArgs args)
    {
        if (project is null || busy) return;
        var id = project.ProjectId;
        var version = loadVersion;
        busy = true;
        error = null;
        try
        {
            var uploaded = await Generation.UploadReferenceAsync(args.File, lifetime.Token);
            if (disposed || version != loadVersion || ProjectId != id) return;
            uploadId = uploaded.ReferenceId;
            announcement = "Référence téléversée. Sélectionnez un personnage puis proposez son association.";
        }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or IOException or InvalidOperationException)
        { if (!disposed && version == loadVersion) error = "La référence n'a pas pu être téléversée. " + exception.Message; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (OperationCanceledException)
        {
            if (!disposed && version == loadVersion)
                error = "Le téléversement n'a pas été confirmé. Votre référence précédente est conservée.";
        }
        finally { if (version == loadVersion) busy = false; }
    }

    private ProjectCharacterResponse? ReferenceCharacter =>
        project?.Characters.Where(character => selections.Contains(character.CharacterId)).ToArray() is { Length: 1 } selected
            ? selected[0] : null;

    private void SuggestReference()
    {
        if (busy || uploadId is null || ReferenceCharacter is not { } character) return;
        message = (message.TrimEnd() + $" Associe la référence jointe au personnage @{character.Name}.").TrimStart();
        announcement = "Message proposé. Vérifiez-le puis choisissez Envoyer ; l'association reste à appliquer dans le journal.";
    }

    private void QuickReply(string text, string? contextId)
    {
        if (busy || project is null) return;
        if (contextId is not null)
        {
            if (!project.Characters.Any(character => character.CharacterId == contextId) &&
                !CanvasPanels.Any(panel => panel.Panel.Id.ToString("D") == contextId)) return;
            if (!selections.Contains(contextId))
            {
                ToggleSelection(contextId);
                if (!selections.Contains(contextId)) return;
            }
        }
        message = (message.TrimEnd() + " " + text).TrimStart();
        mobileExpanded = true;
        focusSection = "composer";
        announcement = "Message et contexte préparés. Complétez le message puis choisissez Envoyer.";
    }

    private void RestoreReview()
    {
        var result = conversation?.Turns.SelectMany(turn => turn.Events).LastOrDefault(item => item.Type == "review.result");
        showReview = result is not null;
        savedReview = null;
        if (result?.Data is { ValueKind: JsonValueKind.Object } data &&
            data.TryGetProperty("review", out var review) && review.ValueKind == JsonValueKind.Object)
            savedReview = review.Deserialize<ComicScriptReview>(JsonSerializerOptions.Web);
    }

    private void ReviewBusyChanged(Guid id, bool value)
    {
        if (!disposed && ProjectId == id) busy = value;
    }

    private void ReviewAnnounce(Guid id, string value)
    {
        if (!disposed && ProjectId == id) announcement = value;
    }

    private bool HasUnsavedWork => busy || letteringDirty || toolsDirty || !string.IsNullOrWhiteSpace(message) || uploadId is not null ||
        reformulationDrafts.Values.Any(value => !string.IsNullOrWhiteSpace(value)) ||
        ProjectId is null && !string.IsNullOrWhiteSpace(idea);

    private async Task BeforeNavigationAsync(LocationChangingContext context)
    {
        if (HasUnsavedWork && await Dialogs.Confirm(
            busy ? "Une opération est en cours. Quitter interrompt son suivi, sans annuler une action déjà enregistrée. Quitter ?"
                : "Votre message, référence, reformulation de case, brouillon d'un outil de l'auteur ou lettrage est encore en brouillon. Quitter le Studio et abandonner ces brouillons ?",
            "Quitter le Studio", new ConfirmOptions { OkButtonText = "Quitter", CancelButtonText = "Rester" }) != true)
            context.PreventNavigation();
    }
}
