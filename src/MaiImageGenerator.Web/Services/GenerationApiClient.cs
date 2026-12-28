using System.Net.Http.Json;
using MaiImageGenerator.Web.Models;
using Microsoft.AspNetCore.Components.Forms;

namespace MaiImageGenerator.Web.Services;

/// <summary>
/// Authenticated read, deletion, export and retained author-action calls. Conversational Studio changes
/// travel through <see cref="StudioApiClient"/>; the classic form-driven writes were retired with their pages.
/// </summary>
public sealed class GenerationApiClient(HttpClient httpClient)
{
    public async Task<ProjectResponse> CreateProjectAsync(
        CreateProjectRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("api/projects", request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ProjectResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no project.");
    }

    public async Task<IReadOnlyList<ProjectResponse>> ListProjectsAsync(CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync("api/projects", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ProjectResponse[]>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no projects list.");
    }

    public async Task<ProjectResponse> GetProjectAsync(Guid projectId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/projects/{projectId:D}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ProjectResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no project.");
    }

    public async Task<ComicScriptDraft?> GetComicScriptAsync(Guid projectId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/projects/{projectId:D}/comic-script", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return response.StatusCode == System.Net.HttpStatusCode.NoContent
            ? null
            : await response.Content.ReadFromJsonAsync<ComicScriptDraft>(cancellationToken)
                ?? throw new GenerationApiException("The API returned no comic script.");
    }

    public async Task<ComicStoryboardWorkspace?> GetComicStoryboardAsync(Guid projectId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/projects/{projectId:D}/comic-storyboard", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return response.StatusCode == System.Net.HttpStatusCode.NoContent
            ? null
            : await response.Content.ReadFromJsonAsync<ComicStoryboardWorkspace>(cancellationToken)
                ?? throw new GenerationApiException("The API returned no comic storyboard workspace.");
    }

    public async Task<ComicScriptReview?> GetComicScriptReviewAsync(
        Guid projectId, int scriptRevision, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            $"api/projects/{projectId:D}/comic-script/review?scriptRevision={scriptRevision}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return response.StatusCode == System.Net.HttpStatusCode.NoContent
            ? null
            : await ReadComicScriptReviewAsync(response, cancellationToken);
    }

    public async Task<ComicScriptReview> CreateComicScriptReviewAsync(
        Guid projectId, int scriptRevision, string? intentionalExceptions, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"api/projects/{projectId:D}/comic-script/review",
            new { SchemaVersion = ComicScriptReview.CurrentSchemaVersion, ScriptRevision = scriptRevision, IntentionalExceptions = intentionalExceptions },
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadComicScriptReviewAsync(response, cancellationToken);
    }

    public async Task<ComicScriptReview> DecideComicScriptFindingAsync(
        Guid projectId, ComicScriptReview review, Guid findingId, string disposition, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"api/projects/{projectId:D}/comic-script/review/{review.Id:D}/findings/{findingId:D}/decision",
            new { review.SchemaVersion, review.ScriptRevision, ReviewRevision = review.Revision, Disposition = disposition },
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadComicScriptReviewAsync(response, cancellationToken);
    }

    private static async Task<ComicScriptReview> ReadComicScriptReviewAsync(
        HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<ComicScriptReview>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no comic-script review.");

    public async Task DeleteProjectAsync(Guid projectId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.DeleteAsync($"api/projects/{projectId:D}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<HttpResponseMessage> ExportEpubAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var response = await httpClient.GetAsync(
            $"api/projects/{projectId:D}/export/epub", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        try
        {
            await EnsureSuccessAsync(response, cancellationToken);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public async Task<BookPlanResponse> GetBookPlanAsync(Guid projectId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/projects/{projectId:D}/book/plan", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BookPlanResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no book plan.");
    }

    public async Task<IReadOnlyList<GenerationSummaryResponse>> ListBoardsAsync(
        Guid projectId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/projects/{projectId:D}/boards", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GenerationSummaryResponse[]>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no boards list.");
    }

    public async Task<BoardLetteringWorkspace> ReadBoardLetteringAsync(Guid projectId, Guid boardId, CancellationToken token)
    {
        using var response = await httpClient.GetAsync($"api/projects/{projectId:D}/boards/{boardId:D}/lettering", token);
        await EnsureSuccessAsync(response, token);
        return await response.Content.ReadFromJsonAsync<BoardLetteringWorkspace>(token)
            ?? throw new GenerationApiException("The API returned no board lettering workspace.");
    }

    public async Task<BoardLetteringLayer> SaveBoardLetteringAsync(
        Guid projectId, Guid boardId, SaveBoardLetteringRequest request, CancellationToken token)
    {
        using var response = await httpClient.PutAsJsonAsync($"api/projects/{projectId:D}/boards/{boardId:D}/lettering", request, token);
        await EnsureSuccessAsync(response, token);
        return await response.Content.ReadFromJsonAsync<BoardLetteringLayer>(token)
            ?? throw new GenerationApiException("The API returned no saved board lettering.");
    }

    public async Task<ReferenceUploadResponse> UploadReferenceAsync(
        IBrowserFile file,
        CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent();
        await using var source = file.OpenReadStream(10 * 1024 * 1024, cancellationToken);
        using var content = new StreamContent(source);
        content.Headers.ContentType = new(file.ContentType);
        form.Add(content, "file", file.Name);
        using var response = await httpClient.PostAsync("api/references", form, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ReferenceUploadResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no reference metadata.");
    }

    public async Task<GenerationResponse> GetAsync(Guid generationId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/generations/{generationId:D}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GenerationResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no generation status.");
    }

    public async Task<GenerationResponse> SelectPanelVersionAsync(
        Guid generationId, int panelNumber, SelectPanelVersionRequest request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"api/generations/{generationId:D}/panels/{panelNumber}/selection", request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GenerationResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no generation status.");
    }

    public async Task<string> DownloadDataUrlAsync(Uri relativeUri, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(relativeUri, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadImageDataUrlAsync(response, cancellationToken);
    }

    public async Task<BoardPreview> ReadBoardPreviewAsync(Uri relativeUri, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(relativeUri, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var warnings = response.Headers.TryGetValues("X-Lettering-Warnings", out var values)
            ? values.SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToArray()
            : [];
        return new(await ReadImageDataUrlAsync(response, cancellationToken), warnings);
    }

    private static async Task<string> ReadImageDataUrlAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var contentType = response.Content.Headers.ContentType?.MediaType ?? "image/png";
        return $"data:{contentType};base64,{Convert.ToBase64String(bytes)}";
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var details = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new GenerationApiException(
            $"The API returned {(int)response.StatusCode} ({response.ReasonPhrase}). {details}", response.StatusCode);
    }
}

public sealed class GenerationApiException(string message, System.Net.HttpStatusCode? statusCode = null) : Exception(message)
{
    public System.Net.HttpStatusCode? StatusCode { get; } = statusCode;
}
