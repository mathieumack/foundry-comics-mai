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

    private static string Path(Guid projectId) => $"api/projects/{projectId:D}/assistant";

    private static Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
            throw new GenerationApiException($"L'assistant est indisponible (HTTP {(int)response.StatusCode}).", response.StatusCode);
        return Task.CompletedTask;
    }
}
