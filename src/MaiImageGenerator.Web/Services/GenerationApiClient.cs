using System.Net;
using System.Net.Http.Json;
using MaiImageGenerator.Web.Models;
using Microsoft.AspNetCore.Components.Forms;

namespace MaiImageGenerator.Web.Services;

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

    public async Task<ComicScriptDraft> SaveComicScriptAsync(
        Guid projectId, ComicScriptDraft draft, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync($"api/projects/{projectId:D}/comic-script", draft, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ComicScriptDraft>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no saved comic script.");
    }

    public Task<ComicEditorialProposal> ProposeEditorialAsync(Guid projectId, ComicEditorialScope scope, CancellationToken token) =>
        PostEditorialAsync<ComicEditorialProposal>(projectId, "proposals", scope, token);

    public Task<ComicEditorialPreview> PreviewEditorialAsync(Guid projectId, ComicEditorialProposal proposal, CancellationToken token) =>
        PostEditorialAsync<ComicEditorialPreview>(projectId, "preview", proposal, token);

    public Task<ComicScriptDraft> ApplyEditorialAsync(Guid projectId, ComicEditorialProposal proposal, string previewVersion,
        CancellationToken token) =>
        PostEditorialAsync<ComicScriptDraft>(projectId, "apply", new { Proposal = proposal, PreviewVersion = previewVersion }, token);

    public Task<ComicScriptDraft> UndoEditorialAsync(Guid projectId, int scriptRevision, CancellationToken token) =>
        PostEditorialAsync<ComicScriptDraft>(projectId, "undo", new { ScriptRevision = scriptRevision }, token);

    public async Task<ComicContinuityWorkspace> CheckEditorialContinuityAsync(Guid projectId, int scriptRevision,
        Guid sceneId, CancellationToken token)
    {
        using var response = await httpClient.GetAsync(
            $"api/projects/{projectId:D}/comic-script/editorial/continuity?scriptRevision={scriptRevision}&sceneId={sceneId:D}", token);
        return await ReadComicContinuityAsync(response, token);
    }

    public async Task<ComicPacingOptions> GetPacingOptionsAsync(Guid projectId, int scriptRevision,
        int storyboardRevision, CancellationToken token)
    {
        using var response = await httpClient.GetAsync(
            $"api/projects/{projectId:D}/comic-script/editorial/pacing?scriptRevision={scriptRevision}&storyboardRevision={storyboardRevision}", token);
        await EnsureSuccessAsync(response, token);
        return await response.Content.ReadFromJsonAsync<ComicPacingOptions>(token)
            ?? throw new GenerationApiException("Le serveur n’a pas renvoyé de variantes de rythme.");
    }

    private async Task<T> PostEditorialAsync<T>(Guid projectId, string action, object input, CancellationToken token)
    {
        using var response = await httpClient.PostAsJsonAsync($"api/projects/{projectId:D}/comic-script/editorial/{action}", input, token);
        await EnsureSuccessAsync(response, token);
        return await response.Content.ReadFromJsonAsync<T>(token)
            ?? throw new GenerationApiException("Le serveur n’a pas renvoyé le résultat de l’action éditoriale.");
    }

    public async Task<ComicStoryboardWorkspace?> GetComicStoryboardAsync(Guid projectId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/projects/{projectId:D}/comic-storyboard", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return response.StatusCode == System.Net.HttpStatusCode.NoContent
            ? null
            : await ReadComicStoryboardAsync(response, cancellationToken);
    }

    public Task<ComicStoryboardWorkspace> ApplyPacingAsync(Guid projectId, ApplyComicPacingRequest request, CancellationToken token) =>
        PostEditorialAsync<ComicStoryboardWorkspace>(projectId, "pacing/apply", request, token);

    public Task<ComicStoryboardWorkspace> UndoPacingAsync(Guid projectId, ComicPacingRevision revision, CancellationToken token) =>
        PostEditorialAsync<ComicStoryboardWorkspace>(projectId, "pacing/undo", revision, token);

    public async Task<ComicContinuityWorkspace?> GetComicContinuityAsync(Guid projectId, CancellationToken token)
    {
        using var response = await httpClient.GetAsync($"api/projects/{projectId:D}/comic-continuity", token);
        if (response.StatusCode == HttpStatusCode.NoContent)
            return null;
        return await ReadComicContinuityAsync(response, token);
    }

    public async Task<ComicContinuityWorkspace> SaveComicContinuityAsync(Guid projectId, ContinuityVersion version,
        IEnumerable<PanelContinuity> states, CancellationToken token)
    {
        using var response = await httpClient.PutAsJsonAsync($"api/projects/{projectId:D}/comic-continuity",
            new { Version = version, States = states }, token);
        return await ReadComicContinuityAsync(response, token);
    }

    public async Task<ComicContinuityWorkspace> DecideComicContinuityAsync(Guid projectId, ContinuityVersion version,
        ContinuityWarningKey warning, ContinuityExplanation? explanation, CancellationToken token)
    {
        using var response = await httpClient.PutAsJsonAsync($"api/projects/{projectId:D}/comic-continuity/decision",
            new { Version = version, Warning = warning, Explanation = explanation }, token);
        return await ReadComicContinuityAsync(response, token);
    }

    private static async Task<ComicContinuityWorkspace> ReadComicContinuityAsync(HttpResponseMessage response, CancellationToken token)
    {
        await EnsureSuccessAsync(response, token);
        var workspace = await response.Content.ReadFromJsonAsync<ComicContinuityWorkspace>(token);
        return workspace is { Version.SchemaVersion: 1 } ? workspace
            : throw new GenerationApiException("Le serveur n’a pas renvoyé un état de continuité valide.");
    }

    public async Task<VisualBible> GetVisualBibleAsync(Guid projectId, CancellationToken token)
    {
        using var response = await httpClient.GetAsync($"api/projects/{projectId:D}/visual-bible", token);
        return await ReadVisualBibleAsync(response, token);
    }

    public async Task<VisualBibleImpact> GetVisualBibleImpactAsync(Guid projectId, Guid boardId, CancellationToken token)
    {
        using var response = await httpClient.GetAsync($"api/projects/{projectId:D}/boards/{boardId:D}/visual-bible-impact", token);
        await EnsureSuccessAsync(response, token);
        return await response.Content.ReadFromJsonAsync<VisualBibleImpact>(token)
            ?? throw new GenerationApiException("The API returned no visual bible comparison.");
    }

    public async Task<VisualBible> SaveVisualBibleAsync(Guid projectId, SaveVisualBibleRequest request, CancellationToken token)
    {
        using var response = await httpClient.PutAsJsonAsync($"api/projects/{projectId:D}/visual-bible", request, token);
        return await ReadVisualBibleAsync(response, token);
    }

    private static async Task<VisualBible> ReadVisualBibleAsync(HttpResponseMessage response, CancellationToken token)
    {
        await EnsureSuccessAsync(response, token);
        var bible = await response.Content.ReadFromJsonAsync<VisualBible>(token);
        return bible is { SchemaVersion: 1, Revision: >= 0, Entries: not null } ? bible :
            throw new GenerationApiException("Le serveur n’a pas renvoyé une bible visuelle valide.");
    }

    public async Task<ComicStoryboardWorkspace> SaveComicStoryboardAsync(
        Guid projectId, ComicStoryboardWorkspace workspace, ComicStoryboardDraft draft, CancellationToken cancellationToken)
    {
        var assigned = draft.Placements.Select(panel => panel.PanelId).ToHashSet();
        using var response = await httpClient.PutAsJsonAsync($"api/projects/{projectId:D}/comic-storyboard",
            new
            {
                draft.SchemaVersion, draft.Revision, draft.ScriptRevision, draft.Template, draft.Placements,
                ConfirmedDiscardedPanelIds = workspace.RetainedPanelIds.Where(id => !assigned.Contains(id)).ToArray()
            }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadComicStoryboardAsync(response, cancellationToken);
    }

    private static async Task<ComicStoryboardWorkspace> ReadComicStoryboardAsync(
        HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<ComicStoryboardWorkspace>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no comic storyboard workspace.");

    public async Task<ComicStoryboardWorkspace> ApproveComicStoryboardAsync(
        Guid projectId, ComicStoryboardDraft draft, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"api/projects/{projectId:D}/comic-storyboard/approval",
            new { draft.ScriptRevision, StoryboardRevision = draft.Revision, PreviousApprovalId = draft.Approval?.ApprovalId },
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadComicStoryboardAsync(response, cancellationToken);
    }

    public async Task<GenerationResponse> CreateGuidedBoardAsync(
        Guid projectId, GuidedBoardRequest request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"api/projects/{projectId:D}/guided-boards", request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GenerationResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no guided board.");
    }

    public async Task<GenerationResponse> ApproveAndIllustrateAsync(
        Guid projectId, ComicStoryboardDraft draft, CancellationToken token,
        VisualBibleSelection? selection = null, Action<ComicStoryboardWorkspace>? approved = null)
    {
        var current = draft;
        if (current.Approval is null || current.SubmittedApprovalId == current.Approval.ApprovalId)
        {
            var workspace = await ApproveComicStoryboardAsync(projectId, current, token);
            approved?.Invoke(workspace);
            current = workspace.Draft
                ?? throw new GenerationApiException("Le storyboard approuvé est absent.");
        }
        if (current.Approval is not { } approval || approval.ScriptRevision != draft.ScriptRevision ||
            approval.StoryboardRevision != draft.Revision)
            throw new GenerationApiException("L’approbation ne correspond plus au storyboard affiché.", HttpStatusCode.Conflict);
        return await CreateGuidedBoardAsync(projectId,
            new(draft.ScriptRevision, draft.Revision, approval.ApprovalId, selection), token);
    }

    public async Task<ComicScriptDraft[]> CreateComicScriptProposalsAsync(
        Guid projectId, ComicScriptProposalRequest request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"api/projects/{projectId:D}/comic-script/proposals", request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var proposals = await response.Content.ReadFromJsonAsync<ComicScriptDraft[]>(cancellationToken);
        if (proposals is null || proposals.Length != (request.AlternativeTo is null ? 1 : 2) ||
            proposals.Any(proposal => proposal is null || proposal.SchemaVersion != request.SchemaVersion ||
                proposal.Revision != request.Revision || string.IsNullOrWhiteSpace(proposal.StoryPromise) ||
                string.IsNullOrWhiteSpace(proposal.Ending)))
            throw new GenerationApiException("The API returned invalid comic-script proposals.");
        return proposals;
    }

    internal async Task<ComicPreparationStageStatus?> GetComicPreparationAsync(Guid projectId, CancellationToken token)
        => (await ReadComicPreparationAsync(projectId, token)).Creator;

    internal async Task<ComicPreparationStageStatus?> GetComicKickoffAsync(Guid projectId, CancellationToken token)
        => (await ReadComicPreparationAsync(projectId, token)).Kickoff;

    private async Task<ComicPreparationStatus> ReadComicPreparationAsync(Guid projectId, CancellationToken token)
    {
        using var response = await httpClient.GetAsync(ComicPreparationPath(projectId), token);
        await EnsureSuccessAsync(response, token);
        var status = await response.Content.ReadFromJsonAsync<ComicPreparationStatus>(token);
        if (status is not { SchemaVersion: 1 })
            throw new GenerationApiException("The API returned an unsupported comic preparation status.");
        if (status.Creator is { } creator) ValidatePreparationStage(creator);
        if (status.Kickoff is { } kickoff) ValidatePreparationStage(kickoff);
        return status;
    }

    internal async Task<ComicPreparationStageStatus> StartComicKickoffAsync(
        Guid projectId, ComicKickoffRequest request, CancellationToken token)
    {
        using var response = await httpClient.PostAsJsonAsync($"{ComicPreparationPath(projectId)}/kickoff", request, token);
        if (response.StatusCode == HttpStatusCode.BadRequest &&
            response.Content.Headers.ContentType?.MediaType == "application/problem+json")
        {
            try
            {
                var problem = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(token);
                if (problem.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    problem.TryGetProperty("detail", out var detail) &&
                    detail.ValueKind == System.Text.Json.JsonValueKind.String &&
                    detail.GetString() == Shared.Comics.ComicKickoffBudget.SizeError)
                    throw new GenerationApiException(ComicKickoffBudgetPreview.SizeMessage, response.StatusCode);
            }
            catch (System.Text.Json.JsonException)
            {
                await EnsureSuccessAsync(response, token);
                throw;
            }
        }
        return await ReadPreparationCommandAsync(response, token);
    }

    internal async Task<ComicKickoffApplied> ApplyComicKickoffAsync(Guid projectId, Guid stageId, CancellationToken token)
    {
        using var response = await httpClient.PostAsync($"{ComicPreparationPath(projectId)}/kickoff/{stageId:D}/apply", null, token);
        await EnsureSuccessAsync(response, token);
        var result = await response.Content.ReadFromJsonAsync<ComicKickoffApplied>(token);
        return result is { ScriptRevision: 1, StoryboardRevision: 1, Characters: not null } ? result
            : throw new GenerationApiException("La préparation appliquée n’a pas été confirmée.");
    }

    internal async Task<ComicPreparationStageStatus> StartComicPreparationAsync(
        Guid projectId, ComicScriptProposalRequest request, CancellationToken token)
    {
        using var response = await httpClient.PostAsJsonAsync($"{ComicPreparationPath(projectId)}/creator", request, token);
        return await ReadPreparationCommandAsync(response, token);
    }

    internal async Task<ComicPreparationStageStatus> RetryComicPreparationDispatchAsync(
        Guid projectId, Guid stageId, CancellationToken token)
    {
        using var response = await httpClient.PostAsync($"{ComicPreparationPath(projectId)}/{stageId:D}/dispatch", null, token);
        return await ReadPreparationCommandAsync(response, token);
    }

    private static string ComicPreparationPath(Guid projectId) => $"api/projects/{projectId:D}/comic-preparation";

    private static async Task<ComicPreparationStageStatus> ReadPreparationCommandAsync(
        HttpResponseMessage response, CancellationToken token)
    {
        var unconfirmed = response.StatusCode == HttpStatusCode.ServiceUnavailable
            && response.Content.Headers.ContentType?.MediaType == "application/json";
        if (!unconfirmed)
            await EnsureSuccessAsync(response, token);
        var stage = ValidatePreparationStage(await response.Content.ReadFromJsonAsync<ComicPreparationStageStatus>(token));
        if (unconfirmed && stage.State != ComicPreparationState.DispatchUnconfirmed)
            throw new GenerationApiException("The API did not confirm comic preparation dispatch.", response.StatusCode);
        return stage;
    }

    private static ComicPreparationStageStatus ValidatePreparationStage(ComicPreparationStageStatus? stage)
    {
        if (stage is null || stage.Id == Guid.Empty || stage.ScriptRevision < 0 ||
            stage.Deadline == default || !Enum.IsDefined(stage.State) ||
            (stage.State == ComicPreparationState.Completed && (stage.Proposal is not { SchemaVersion: 1 } proposal ||
                proposal.Revision != stage.ScriptRevision || string.IsNullOrWhiteSpace(proposal.StoryPromise) ||
                string.IsNullOrWhiteSpace(proposal.Ending) || proposal.Scenes is not { Count: > 0 })))
            throw new GenerationApiException("The API returned an invalid comic preparation stage.");
        return stage;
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

    public async Task<ProjectResponse> UpdateProjectAsync(
        Guid projectId,
        CreateProjectRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"api/projects/{projectId:D}",
            request,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ProjectResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no project.");
    }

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

    public async Task<ProjectCharacterResponse> AddCharacterAsync(
        Guid projectId, string name, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"api/projects/{projectId:D}/characters", new ProjectCharacterRequest(name), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ProjectCharacterResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no character.");
    }

    public async Task<ProjectCharacterResponse> UpdateCharacterAsync(
        Guid projectId, string characterId, string name, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"api/projects/{projectId:D}/characters/{Uri.EscapeDataString(characterId)}",
            new ProjectCharacterRequest(name), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ProjectCharacterResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no character.");
    }

    public async Task DeleteCharacterAsync(Guid projectId, string characterId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.DeleteAsync(
            $"api/projects/{projectId:D}/characters/{Uri.EscapeDataString(characterId)}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<ReferenceUploadResponse> UploadCharacterReferenceAsync(
        Guid projectId, string characterId, IBrowserFile file, CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent();
        await using var source = file.OpenReadStream(10 * 1024 * 1024, cancellationToken);
        using var content = new StreamContent(source);
        content.Headers.ContentType = new(file.ContentType);
        form.Add(content, "file", file.Name);
        using var response = await httpClient.PostAsync(
            $"api/projects/{projectId:D}/characters/{Uri.EscapeDataString(characterId)}/references", form, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ReferenceUploadResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no reference metadata.");
    }

    public async Task<BookPlanResponse> GenerateBookPlanAsync(
        Guid projectId,
        GenerateBookPlanRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"api/projects/{projectId:D}/book/plan/generate",
            request,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BookPlanResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no book plan.");
    }

    public async Task<BookPlanResponse> ResendBookKickoffAsync(Guid projectId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsync($"api/projects/{projectId:D}/book/plan/resend", null, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BookPlanResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no book plan.");
    }

    public async Task<BookPlanResponse> RetryUnconfirmedBookKickoffAsync(
        Guid projectId, RetryUnconfirmedBookKickoffRequest request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"api/projects/{projectId:D}/book/plan/retry-unconfirmed", request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BookPlanResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no book plan.");
    }

    public async Task<BookPlanResponse> UpdateBookPlanAsync(
        Guid projectId,
        UpdateBookPlanRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"api/projects/{projectId:D}/book/plan",
            request,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BookPlanResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no book plan.");
    }

    public Task<BookPlanResponse> GenerateChapterProseAsync(
        Guid projectId,
        string chapterId,
        CancellationToken cancellationToken) =>
        GenerateBookPartAsync(
            $"api/projects/{projectId:D}/book/chapters/{Uri.EscapeDataString(chapterId)}/prose/generate",
            cancellationToken);

    public Task<BookPlanResponse> GenerateChapterImageAsync(
        Guid projectId,
        string chapterId,
        CancellationToken cancellationToken) =>
        GenerateBookPartAsync(
            $"api/projects/{projectId:D}/book/chapters/{Uri.EscapeDataString(chapterId)}/image/generate",
            cancellationToken);

    public Task<BookPlanResponse> GenerateRemainingChapterImagesAsync(
        Guid projectId,
        CancellationToken cancellationToken) =>
        GenerateBookPartAsync(
            $"api/projects/{projectId:D}/book/images/generate",
            cancellationToken);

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

    public async Task<GenerationResponse> CreateBoardAsync(
        Guid projectId,
        CreateBoardRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"api/projects/{projectId:D}/boards",
            request,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GenerationResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no generation result.");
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

    public async Task<GenerationResponse> CreateAsync(
        CreateGenerationRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("api/generations", request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GenerationResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no generation result.");
    }

    public async Task<ProjectScaffoldResponse> CreateScaffoldAsync(
        CreateProjectScaffoldRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("api/generations/scaffold", request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ProjectScaffoldResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no project scaffold.");
    }

    public async Task<GenerationResponse> GetAsync(Guid generationId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/generations/{generationId:D}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GenerationResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no generation status.");
    }

    public async Task<GenerationResponse> CreatePanelAttemptAsync(
        Guid generationId, int panelNumber, CreatePanelAttemptRequest request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"api/generations/{generationId:D}/panels/{panelNumber}/attempts", request, cancellationToken);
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

    public async Task<GenerationResponse> ResumePanelCommandAsync(
        Guid generationId, Guid commandId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsync(
            $"api/generations/{generationId:D}/commands/{commandId:D}/resume", null, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GenerationResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no generation status.");
    }

    public async Task<IReadOnlyList<GenerationSummaryResponse>> ListAsync(CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync("api/generations", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GenerationSummaryResponse[]>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no generations list.");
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

    private async Task<BookPlanResponse> GenerateBookPartAsync(
        string relativeUri,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsync(relativeUri, null, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BookPlanResponse>(cancellationToken)
            ?? throw new GenerationApiException("The API returned no book plan.");
    }
}

public sealed class GenerationApiException(string message, System.Net.HttpStatusCode? statusCode = null) : Exception(message)
{
    public System.Net.HttpStatusCode? StatusCode { get; } = statusCode;
}