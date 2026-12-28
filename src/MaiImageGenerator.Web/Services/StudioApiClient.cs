using System.Net.Http.Json;
using MaiImageGenerator.Web.Models;

namespace MaiImageGenerator.Web.Services;

public sealed class StudioApiClient(HttpClient http)
{
    public async Task<StudioCapabilities> CapabilitiesAsync(CancellationToken token)
    {
        using var response = await http.GetAsync("api/assistant/capabilities", token);
        await EnsureSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync<StudioCapabilities>(token)
            ?? throw new GenerationApiException("Les fonctionnalités de l'assistant sont indisponibles.");
    }

    public async Task<StudioConversation> ConversationAsync(Guid projectId, CancellationToken token)
    {
        using var response = await http.GetAsync(Path(projectId) + "/conversation", token);
        await EnsureSuccessAsync(response);
        var result = await response.Content.ReadFromJsonAsync<StudioConversation>(token);
        return result is { SchemaVersion: 1, Turns: not null } ? result :
            throw new GenerationApiException("La conversation reçue est invalide.");
    }

    public async Task DeleteConversationAsync(Guid projectId, CancellationToken token)
    {
        using var response = await http.DeleteAsync(Path(projectId) + "/conversation?confirmed=true", token);
        await EnsureSuccessAsync(response);
    }

    public async Task<StudioConversation?> ReadTurnAsync(Guid projectId, Guid turnId, CancellationToken token)
    {
        using var response = await http.GetAsync($"{Path(projectId)}/turns/{turnId:D}", token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(response);
        var result = await response.Content.ReadFromJsonAsync<StudioConversation>(token);
        return result is { SchemaVersion: 1, Turns.Count: 1 } &&
            result.Turns[0].ClientTurnId == turnId ? result :
            throw new GenerationApiException("Le tour reçu ne correspond pas à la vérification demandée.");
    }

    public async Task PreparationAsync(Guid projectId, Guid turnId, bool confirm, CancellationToken token)
    {
        using var response = await http.PostAsync($"{Path(projectId)}/turns/{turnId:D}/{(confirm ? "prepare" : "preparation")}", null, token);
        await EnsureSuccessAsync(response);
    }

    public async Task BookRecoveryAsync(Guid projectId, Guid turnId, StudioBookRecoveryRequest request, CancellationToken token)
    {
        using var response = await http.PostAsJsonAsync($"{Path(projectId)}/turns/{turnId:D}/book-recovery", request, token);
        await EnsureSuccessAsync(response);
        // The response is a job card, not a plan. The shell reloads the authoritative conversation and plan.
    }

    public async Task<IReadOnlyList<StudioChange>> ChangesAsync(Guid projectId, CancellationToken token)
    {
        using var response = await http.GetAsync(Path(projectId) + "/changes", token);
        await EnsureChangeSuccessAsync(response);
        var records = await response.Content.ReadFromJsonAsync<StudioChange[]>(token);
        return records is not null && records.Length <= 64 && records.All(record =>
            record.ProjectId == projectId && record.Target is not null && record.Diff is not null)
            ? records : throw new GenerationApiException("Le journal de retouches reçu est invalide.");
    }

    public async Task ChangeAsync(Guid projectId, Guid changeId, StudioChangeAction action, CancellationToken token)
    {
        var command = action switch
        {
            StudioChangeAction.Apply => "apply", StudioChangeAction.Reject => "reject",
            StudioChangeAction.Undo => "undo", _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        using var response = await http.PostAsync($"{Path(projectId)}/changes/{changeId:D}/{command}", null, token);
        await EnsureChangeSuccessAsync(response);
    }

    public async Task<IReadOnlyList<StudioGenerationStatus>> GenerationsAsync(Guid projectId, CancellationToken token)
    {
        using var response = await http.GetAsync(Path(projectId) + "/generation-proposals", token);
        await EnsureGenerationSuccessAsync(response);
        var records = await response.Content.ReadFromJsonAsync<StudioGenerationStatus[]>(token);
        return records is not null && records.All(item => item.Proposal is { } proposal &&
            proposal.ProjectId == projectId && proposal.PanelIds is not null && proposal.Commands is not null)
            ? records : throw new GenerationApiException("Le journal de génération reçu est invalide.");
    }

    public async Task<StudioGenerationProposal> ProposeGenerationAsync(Guid projectId, StudioGenerationRequest request, CancellationToken token)
    {
        using var response = await http.PostAsJsonAsync(Path(projectId) + "/generation-proposals", request, token);
        await EnsureGenerationSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync<StudioGenerationProposal>(token)
            ?? throw new GenerationApiException("La proposition de génération n'a pas été confirmée.");
    }

    public async Task<StudioGenerationStatus> SelectVisualEntriesAsync(
        Guid projectId, Guid proposalId, StudioVisualSelectionRequest request, CancellationToken token)
    {
        using var response = await http.PutAsJsonAsync($"{Path(projectId)}/generation-proposals/{proposalId:D}/visual-selection", request, token);
        await EnsureGenerationSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync<StudioGenerationStatus>(token)
            ?? throw new GenerationApiException("Le choix des entrées visuelles n'a pas été confirmé.");
    }

    public async Task<StudioGenerationStatus> GenerationCommandAsync(Guid projectId, Guid proposalId, bool advance, CancellationToken token)
    {
        using var response = await http.PostAsync(
            $"{Path(projectId)}/changes/{proposalId:D}/{(advance ? "advance-generation" : "confirm-generation")}", null, token);
        await EnsureGenerationSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync<StudioGenerationStatus>(token)
            ?? throw new GenerationApiException("L'état de génération n'a pas été confirmé.");
    }

    private static async Task EnsureGenerationSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        var body = response.StatusCode == System.Net.HttpStatusCode.Conflict ? await response.Content.ReadAsStringAsync() : "";
        if (body.Contains("visual_selection_required", StringComparison.Ordinal) ||
            body.Contains("visual_selection_invalid", StringComparison.Ordinal))
            throw new GenerationApiException(
                "Conflit de génération (HTTP 409) : choisissez et enregistrez les entrées visuelles de chaque case concernée avant de confirmer. Rien n'a été consenti ni lancé.",
                response.StatusCode);
        if (body.Contains("visual_reference_unavailable", StringComparison.Ordinal) ||
            body.Contains("visual_reference_limit_exceeded", StringComparison.Ordinal))
            throw new GenerationApiException(
                "Conflit de génération (HTTP 409) : une référence visuelle choisie n'est plus rattachée ou dépasse la limite de 16 références par case. Corrigez la bible visuelle ou votre choix ; rien n'a été consenti ni lancé.",
                response.StatusCode);
        throw new GenerationApiException(response.StatusCode == System.Net.HttpStatusCode.Conflict
            ? "Conflit de génération (HTTP 409) : actualisez pour vérifier. Si les révisions, la distribution ou la bible ont changé, demandez une nouvelle proposition (une planche entière pour les changements visuels). Ne renvoyez pas une opération incertaine."
            : $"L'opération de génération n'a pas été confirmée (HTTP {(int)response.StatusCode}). Vérifiez le journal ; aucun renvoi automatique.",
            response.StatusCode);
    }

    private static Task EnsureChangeSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
            throw new GenerationApiException(response.StatusCode == System.Net.HttpStatusCode.Conflict
                ? "Conflit de retouche (HTTP 409) : le projet ou ses dépendances ont changé. Consultez le journal actualisé avant toute nouvelle action."
                : $"La retouche n'a pas été confirmée (HTTP {(int)response.StatusCode}). Actualisez le journal pour vérifier son état.",
                response.StatusCode);
        return Task.CompletedTask;
    }

    private static string Path(Guid projectId) => $"api/projects/{projectId:D}/assistant";

    private static Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
            throw new GenerationApiException($"L'assistant est indisponible (HTTP {(int)response.StatusCode}).", response.StatusCode);
        return Task.CompletedTask;
    }
}
