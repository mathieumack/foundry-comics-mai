using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using System.Text.Json;

namespace MaiImageGenerator.Web.Pages;

public partial class AssistantStudio
{
    // Focused author tools mounted in the Studio (scenario, storyboard, continuity, visual bible, free board, book plan, traces).
    // They call the same owner-scoped APIs as before and are not a fallback editor for the whole project.
    private bool toolsDirty;

    private void ToolsDirtyChanged(bool dirty) => toolsDirty = dirty;

    private async Task ToolsChangedAsync()
    {
        if (project is not { } owner || busy || disposed) return;
        var id = owner.ProjectId;
        var version = loadVersion;
        try
        {
            await ReloadProjectAsync(id);
            if (disposed || ProjectId != id || version != loadVersion) return;
            await ReloadChangesAsync(id);
            await ReloadGenerationProposalsAsync(id);
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        {
            if (!disposed && ProjectId == id && version == loadVersion)
                error = "Les données enregistrées n'ont pas pu être relues après la modification. Actualisez avant de continuer. " + exception.Message;
        }
    }

    // A board submitted from a focused tool is persisted by the API before it is shown here. Select it explicitly.
    private async Task ToolBoardSubmittedAsync(GenerationResponse created)
    {
        if (project is not { } owner || disposed) return;
        var id = owner.ProjectId;
        if (created.ProjectId is { } createdProject && createdProject != id) return;
        var version = loadVersion;
        boardToFollow = null;
        confirmedBoardToTrack = created.GenerationId;
        ResetSelectedBoard(created.GenerationId);
        board = created;
        IncludeTrackedBoard();
        announcement = "Planche enregistrée. Suivez les images ; votre sélection de versions reste la vôtre.";
        try
        {
            pendingRequestedBoard = created.GenerationId;
            await ReloadProjectAsync(id);
            if (disposed || ProjectId != id || version != loadVersion) return;
            await ReloadChangesAsync(id);
            await ReloadGenerationProposalsAsync(id);
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        {
            if (!disposed && ProjectId == id && version == loadVersion)
                error = "La planche est enregistrée, mais la liste n'a pas pu être actualisée. Actualisez le Studio. " + exception.Message;
        }
        StartArtworkRefresh(id, created.GenerationId);
    }
}
