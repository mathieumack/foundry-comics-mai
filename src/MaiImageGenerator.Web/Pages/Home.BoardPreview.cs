using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;

namespace MaiImageGenerator.Web.Pages;

public partial class Home
{
    private int minimumLetteringRevision;
    private IReadOnlyList<string> letteringWarnings = [];
    private readonly Dictionary<int, Uri> artworkReviewFlags = [];

    private string? CurrentBoardImage => generationResult is { } current &&
        current.LetteringRevision >= minimumLetteringRevision &&
        (current.LetteringRevision == 0 || current.BoardUri == loadedBoardUri)
        ? boardDataUrl : null;

    private Task ObserveLetteringRevisionAsync(int revision)
    {
        if (generationResult is not { } current || revision <= current.LetteringRevision)
            return Task.CompletedTask;

        minimumLetteringRevision = Math.Max(minimumLetteringRevision, revision);
        InvalidateBoardPreview();
        return RefreshGenerationAsync();
    }

    private void InvalidateBoardPreview()
    {
        if (boardDataUrl is not null && viewerImageUrl == boardDataUrl)
            _ = CloseImageViewer(); // The close path observes interop failures and stops audio before removing the viewer.
        boardDataUrl = null;
        loadedBoardUri = null;
        letteringWarnings = [];
    }

    private async Task LoadBoardPreviewAsync(GenerationResponse generation, Uri uri, CancellationToken token)
    {
        try
        {
            var preview = await GenerationClient.ReadBoardPreviewAsync(uri, token);
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(generationResult, generation) || generation.LetteringRevision < minimumLetteringRevision)
                return;
            boardDataUrl = preview.DataUrl;
            loadedBoardUri = uri;
            letteringWarnings = preview.LetteringWarnings;
        }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException)
        {
            if (ReferenceEquals(generationResult, generation) && generation.LetteringRevision >= minimumLetteringRevision)
                workspaceError = generation.LetteringRevision == 0
                    ? ImageDownloadError
                    : "Le PNG actuel n’a pas pu être chargé. Actualisez la planche pour réessayer.";
        }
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

    private bool IsArtworkFlagged(PanelGenerationResponse panel) =>
        panel.ImageUri is not null && artworkReviewFlags.GetValueOrDefault(panel.Number) == panel.ImageUri;

    private void FlagArtwork(PanelGenerationResponse panel, ChangeEventArgs change)
    {
        if (generationResult?.Panels.Any(item => item.Number == panel.Number && item.ImageUri == panel.ImageUri) != true)
            return;
        if (change.Value is true && panel.ImageUri is { } image)
            artworkReviewFlags[panel.Number] = image;
        else
            artworkReviewFlags.Remove(panel.Number);
    }
}
