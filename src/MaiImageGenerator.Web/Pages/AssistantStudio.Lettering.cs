using System.Text.Json;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace MaiImageGenerator.Web.Pages;

public partial class AssistantStudio
{
    private bool letteringOpen, letteringDirty;
    private int? letteringPanelRequest;
    private int letteringInstance, minimumLetteringRevision;
    private IReadOnlyList<string> letteringWarnings = [];
    private ElementReference letteringElement;

    private string LetteringContentVersion => $"{board?.Revision}/{board?.LetteringRevision}";

    // The spatial lettering editor is retained: chat does not place text spatially (decision D4).
    private (int Number, int Slot)? SelectedLetteringPanel
    {
        get
        {
            var selected = CanvasPanels.Where(item => selections.Contains(item.Panel.Id.ToString("D"))).ToArray();
            return selected.Length == 1 && ArtworkFor(selected[0].Panel.Id) is { } artwork
                ? (artwork.Number, selected[0].Slot) : null;
        }
    }

    private string? LetteringPanelImage(int number) =>
        panelImages.TryGetValue(number, out var image) ? image.Data : null;

    private Task OpenLetteringAsync(int? panelNumber)
    {
        if (project is null || board is null || busy) return Task.CompletedTask;
        if (!letteringDirty)
        {
            letteringPanelRequest = panelNumber;
            letteringInstance++;
        }
        letteringOpen = true;
        focusSection = "lettering";
        return Task.CompletedTask;
    }

    private void CloseLettering()
    {
        if (letteringDirty) return;
        letteringOpen = false;
        letteringPanelRequest = null;
    }

    private void LetteringDirtyChanged(bool dirty) => letteringDirty = dirty;

    private void ResetLettering()
    {
        letteringOpen = letteringDirty = false;
        letteringPanelRequest = null;
        letteringWarnings = [];
        minimumLetteringRevision = 0;
    }

    private async Task ObserveLetteringRevisionAsync(int revision)
    {
        if (board is not { } current || revision <= current.LetteringRevision || project is not { } owner) return;
        var boardId = current.GenerationId;
        minimumLetteringRevision = Math.Max(minimumLetteringRevision, revision);
        artworkCancellation?.Cancel();
        artworkCancellation = null;
        boardImage = null;
        boardImageUri = null;
        letteringWarnings = [];
        try
        {
            var updated = await Generation.GetAsync(boardId, lifetime.Token);
            if (disposed || selectedBoard != boardId || ProjectId != owner.ProjectId) return;
            board = updated;
            artworkError = null;
            StartArtworkRefresh(owner.ProjectId, boardId);
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException)
        {
            if (!disposed && selectedBoard == boardId)
                artworkError = "Le PNG actuel n’a pas pu être chargé. Actualisez la planche pour réessayer.";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    private static string LetteringWarningLabel(string warning)
    {
        var separator = warning.IndexOf(':');
        if (separator <= 0 || !int.TryParse(warning.AsSpan(0, separator), out var order))
            return "Avertissement de rendu non reconnu. Vérifiez le lettrage.";

        var message = warning[(separator + 1)..] switch
        {
            "text-overflow" => "du texte ne tient pas. Agrandissez le bloc ou réduisez la taille de police.",
            "outside-safe-area" => "le bloc dépasse la zone de texte prévue dans le storyboard accepté.",
            "font-fallback" => "les empattements ne sont pas disponibles ; une police sans empattement a été utilisée.",
            "missing-art" => "la case n’a pas d’illustration sélectionnée ; le bloc n’a pas été dessiné.",
            "unsupported-glyph" => "des caractères ne sont pas pris en charge et ont été remplacés.",
            _ => "avertissement de rendu non reconnu. Vérifiez le bloc."
        };
        return $"Bloc {order} : {message}";
    }
}
