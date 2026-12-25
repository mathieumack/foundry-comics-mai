using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MaiImageGenerator.Shared.Services;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/projects")]
public sealed class ProjectsController(
    IHttpContextAccessor httpContextAccessor,
    ProjectService projectService,
    GenerationService generationService,
    ReferenceService referenceService,
    BookService bookService,
    ProjectDeletionService projectDeletionService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ProjectResponse>> Create(
        CreateProjectRequest request,
        CancellationToken cancellationToken)
    {
        var ownerId = GetOwnerId();
        if (ownerId is null)
        {
            return Unauthorized();
        }

        try
        {
            var project = await projectService.CreateAsync(ownerId, request, cancellationToken);
            return CreatedAtAction(nameof(Get), new { projectId = project.ProjectId }, project);
        }
        catch (ArgumentException exception)
        {
            return InvalidProject(exception);
        }
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ProjectResponse>>> List(CancellationToken cancellationToken)
    {
        var ownerId = GetOwnerId();
        return ownerId is null
            ? Unauthorized()
            : Ok(await projectService.ListAsync(ownerId, cancellationToken));
    }

    [HttpGet("{projectId:guid}")]
    public async Task<ActionResult<ProjectResponse>> Get(Guid projectId, CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        return result.Result ?? Ok(ProjectService.ToResponse(result.Project!));
    }

    [HttpGet("{projectId:guid}/comic-script")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ComicScriptDraft>> GetComicScript(Guid projectId, CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();

        var draft = ProjectService.ReadComicScript(result.Project);
        if (draft is null)
            return NoContent();
        if (draft.SchemaVersion != ComicScriptDraft.CurrentSchemaVersion)
            return Conflict(new ProblemDetails { Detail = "This comic script uses an unsupported schema." });
        return Ok(draft);
    }

    [HttpGet("{projectId:guid}/boards/{boardId:guid}/lettering")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<BoardLetteringWorkspace>> GetBoardLettering(
        Guid projectId, Guid boardId, [FromServices] BoardLetteringService lettering, CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;

        var board = await lettering.FindAsync(result.OwnerId!, result.Project!, boardId, cancellationToken);
        if (board is null)
            return NotFound();
        try
        {
            return BoardLetteringService.Read(result.OwnerId!, result.Project!, board) is { } workspace
                ? Ok(workspace) : NotFound();
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            return InvalidStoredLettering();
        }
    }

    [HttpPut("{projectId:guid}/boards/{boardId:guid}/lettering")]
    [RequestSizeLimit(160 * 1024)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<BoardLetteringLayer>> SaveBoardLettering(
        Guid projectId, Guid boardId, SaveBoardLetteringRequest request, [FromServices] BoardLetteringService lettering,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;

        var board = await lettering.FindAsync(result.OwnerId!, result.Project!, boardId, cancellationToken);
        if (board is null)
            return NotFound();
        try
        {
            return await lettering.SaveAsync(result.OwnerId!, result.Project!, board, request, cancellationToken) is { } layer
                ? Ok(layer) : NotFound();
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid board lettering", Detail = exception.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Board lettering conflict",
                Detail = "Wait for active artwork operations to finish or reload the saved lettering before retrying."
            });
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            return InvalidStoredLettering();
        }
    }

    private ConflictObjectResult InvalidStoredLettering() =>
        Conflict(new ProblemDetails { Title = "The saved board layout or lettering version cannot be edited." });

    [HttpPost("{projectId:guid}/comic-script/proposals")]
    [RequestSizeLimit(64 * 1024)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<IReadOnlyList<ComicScriptDraft>>> CreateComicScriptProposals(
        Guid projectId, ComicScriptProposalRequest request, [FromServices] ComicScriptCreator creator,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();

        try
        {
            return Ok(await creator.CreateAsync(result.Project, request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid comic-script proposal request", Detail = exception.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Comic script revision conflict",
                Detail = "The saved script changed or uses an unsupported schema. Reload it before requesting proposals."
            });
        }
        catch (FoundryGenerationException exception)
        {
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "Comic-script creation failed", detail: exception.Message);
        }
    }

    [HttpPut("{projectId:guid}/comic-script")]
    [RequestSizeLimit(256 * 1024)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ComicScriptDraft>> SaveComicScript(
        Guid projectId, ComicScriptDraft draft, CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();

        if (BoardSubmissionLease.IsActive(result.Project, DateTimeOffset.UtcNow))
        {
            return Conflict(new ProblemDetails
            {
                Title = "Board submission in progress",
                Detail = "Wait for the board submission to finish, then retry saving the script."
            });
        }

        try
        {
            return Ok(await projectService.SaveComicScriptAsync(result.Project, draft, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid comic script", Detail = exception.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Comic script save conflict",
                Detail = "The project changed or the draft version is unsupported. Reopen the project before saving again."
            });
        }
    }

    [HttpGet("{projectId:guid}/visual-bible")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<VisualBible>> GetVisualBible(Guid projectId, CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();
        try
        {
            return Ok(VisualBibleStorage.Read(result.Project));
        }
        catch (InvalidDataException exception)
        {
            return Conflict(new ProblemDetails { Detail = exception.Message });
        }
    }

    [HttpPut("{projectId:guid}/visual-bible")]
    [RequestSizeLimit(192 * 1024)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<VisualBible>> SaveVisualBible(
        Guid projectId, SaveVisualBibleRequest request, [FromServices] VisualBibleService service,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();
        try
        {
            return Ok(await service.SaveAsync(result.OwnerId!, result.Project, request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid visual bible", Detail = exception.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails { Detail = "The visual bible or project changed. Reload before saving." });
        }
        catch (InvalidDataException exception)
        {
            return Conflict(new ProblemDetails { Detail = exception.Message });
        }
        catch (Azure.RequestFailedException)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "The reference library could not be checked. Try saving again later.");
        }
    }

    [HttpGet("{projectId:guid}/comic-storyboard")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ComicStoryboardWorkspace>> GetComicStoryboard(Guid projectId, CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();

        try
        {
            return ComicStoryboardService.Read(result.Project) is { } workspace ? Ok(workspace) : NoContent();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails { Detail = "The saved script or storyboard uses an unsupported schema or layout." });
        }
    }

    [HttpGet("{projectId:guid}/comic-continuity")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ComicContinuityWorkspace>> GetComicContinuity(Guid projectId, CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();
        try
        {
            return ComicContinuityService.Read(result.Project) is { } workspace ? Ok(workspace) : NoContent();
        }
        catch (InvalidDataException exception)
        {
            return Conflict(new ProblemDetails { Detail = exception.Message });
        }
    }

    [HttpPut("{projectId:guid}/comic-continuity")]
    [RequestSizeLimit(ComicContinuity.MaxDocumentBytes)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<ActionResult<ComicContinuityWorkspace>> SaveComicContinuity(Guid projectId, SaveComicContinuityRequest request,
        [FromServices] ComicContinuityService continuity, CancellationToken cancellationToken) =>
        WriteComicContinuityAsync(projectId, project => continuity.SaveAsync(project, request, cancellationToken), cancellationToken);

    [HttpPut("{projectId:guid}/comic-continuity/decision")]
    [RequestSizeLimit(8 * 1024)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<ActionResult<ComicContinuityWorkspace>> DecideComicContinuity(Guid projectId, DecideComicContinuityRequest request,
        [FromServices] ComicContinuityService continuity, CancellationToken cancellationToken) =>
        WriteComicContinuityAsync(projectId, project => continuity.DecideAsync(project, request, cancellationToken), cancellationToken);

    private async Task<ActionResult<ComicContinuityWorkspace>> WriteComicContinuityAsync(Guid projectId,
        Func<ProjectDocument, Task<ComicContinuityWorkspace>> write, CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();
        try
        {
            return Ok(await write(result.Project));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid panel continuity", Detail = exception.Message });
        }
        catch (InvalidDataException exception)
        {
            return Conflict(new ProblemDetails { Detail = exception.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Detail = "Continuity, the script or the visual bible changed, or a board submission is in progress. Reload before saving."
            });
        }
    }

    [HttpPut("{projectId:guid}/comic-storyboard")]
    [RequestSizeLimit(64 * 1024)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ComicStoryboardWorkspace>> SaveComicStoryboard(
        Guid projectId, ComicStoryboardSaveRequest request, [FromServices] ComicStoryboardService storyboards,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();
        if (BoardSubmissionLease.IsActive(result.Project, DateTimeOffset.UtcNow))
            return Conflict(new ProblemDetails { Detail = "Wait for the board submission to finish before saving the storyboard." });

        try
        {
            return Ok(await storyboards.SaveAsync(result.Project, request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid comic storyboard", Detail = exception.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Storyboard save conflict",
                Detail = "The saved script or storyboard changed or is unsupported. Reload before saving."
            });
        }
    }

    [HttpPost("{projectId:guid}/comic-storyboard/approval")]
    [RequestSizeLimit(4 * 1024)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ComicStoryboardWorkspace>> ApproveComicStoryboard(
        Guid projectId, ApproveComicStoryboardRequest request, [FromServices] ComicStoryboardService storyboards,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();

        try
        {
            return Ok(await storyboards.ApproveAsync(result.Project, request, cancellationToken));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails { Detail = "Reload the saved storyboard before approving this revision." });
        }
    }

    [HttpPut("{projectId:guid}")]
    public async Task<ActionResult<ProjectResponse>> Update(
        Guid projectId,
        CreateProjectRequest request,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
        {
            return result.Result;
        }

        try
        {
            return Ok(await projectService.UpdateAsync(result.Project!, request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return InvalidProject(exception);
        }
    }

    [HttpDelete("{projectId:guid}")]
    public async Task<IActionResult> Delete(Guid projectId, CancellationToken cancellationToken)
    {
        var ownerId = GetOwnerId();
        if (ownerId is null)
        {
            return Unauthorized();
        }

        try
        {
            await projectDeletionService.DeleteAsync(ownerId, projectId, cancellationToken);
            return NoContent();
        }
        catch (ProjectDeletionException)
        {
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Project deletion incomplete",
                detail: "Some project data could not be removed. Retry deletion to finish the cleanup.");
        }
        catch (ProjectDeletionConflictException)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Project generation is still running",
                Detail = "Wait for the active generation to finish, then retry deletion."
            });
        }
    }

    [HttpPost("{projectId:guid}/characters")]
    public async Task<ActionResult<ProjectCharacterResponse>> AddCharacter(
        Guid projectId,
        ProjectCharacterRequest request,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
        {
            return result.Result;
        }

        try
        {
            var character = await projectService.AddCharacterAsync(result.Project!, request, cancellationToken);
            return CreatedAtAction(
                nameof(GetCharacter),
                new { projectId, characterId = character.CharacterId },
                character);
        }
        catch (ArgumentException exception)
        {
            return InvalidCharacter(exception);
        }
    }

    [HttpGet("{projectId:guid}/characters")]
    public async Task<ActionResult<IReadOnlyList<ProjectCharacterResponse>>> ListCharacters(
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        return result.Result ?? Ok(result.Project!.Characters.Select(ProjectService.ToResponse).ToArray());
    }

    [HttpGet("{projectId:guid}/characters/{characterId}")]
    public async Task<ActionResult<ProjectCharacterResponse>> GetCharacter(
        Guid projectId,
        string characterId,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
        {
            return result.Result;
        }

        var character = ProjectService.FindCharacter(result.Project!, characterId);
        return character is null ? NotFound() : Ok(ProjectService.ToResponse(character));
    }

    [HttpPut("{projectId:guid}/characters/{characterId}")]
    public async Task<ActionResult<ProjectCharacterResponse>> UpdateCharacter(
        Guid projectId,
        string characterId,
        ProjectCharacterRequest request,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
        {
            return result.Result;
        }

        try
        {
            var character = await projectService.UpdateCharacterAsync(
                result.Project!, characterId, request, cancellationToken);
            return character is null ? NotFound() : Ok(character);
        }
        catch (ArgumentException exception)
        {
            return InvalidCharacter(exception);
        }
    }

    [HttpDelete("{projectId:guid}/characters/{characterId}")]
    public async Task<IActionResult> DeleteCharacter(
        Guid projectId,
        string characterId,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
        {
            return result.Result;
        }

        try
        {
            return await projectService.DeleteCharacterAsync(result.Project!, characterId, cancellationToken)
                ? NoContent()
                : NotFound();
        }
        catch (ArgumentException exception)
        {
            return InvalidCharacter(exception);
        }
    }

    [HttpPost("{projectId:guid}/characters/{characterId}/references")]
    [RequestSizeLimit(ReferenceService.MaximumFileLength)]
    public async Task<ActionResult<ReferenceUploadResponse>> UploadReference(
        Guid projectId,
        string characterId,
        IFormFile file,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
        {
            return result.Result;
        }

        var character = ProjectService.FindCharacter(result.Project!, characterId);
        if (character is null)
        {
            return NotFound();
        }

        try
        {
            BookImageGenerationLease.EnsureInactive(result.Project!);
            var reference = await referenceService.UploadAsync(result.OwnerId!, file, cancellationToken);
            await projectService.AddReferenceAsync(result.Project!, character, reference, cancellationToken);
            return Ok(new ReferenceUploadResponse(reference.Id, reference.FileName));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid reference image", Detail = exception.Message });
        }
    }

    [HttpGet("{projectId:guid}/characters/{characterId}/references/{referenceId}/content")]
    public async Task<IActionResult> DownloadReference(
        Guid projectId,
        string characterId,
        string referenceId,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
        {
            return result.Result;
        }

        if (!ProjectService.HasReference(result.Project!, characterId, referenceId))
        {
            return NotFound();
        }

        var reference = await referenceService.GetAsync(result.OwnerId!, referenceId, cancellationToken);
        if (reference is null)
        {
            return NotFound();
        }

        var content = await referenceService.OpenReadAsync(result.OwnerId!, referenceId, cancellationToken);
        return content is null ? NotFound() : File(content, reference.ContentType, reference.FileName);
    }

    [HttpGet("{projectId:guid}/boards")]
    public async Task<ActionResult<IReadOnlyList<GenerationSummaryResponse>>> ListBoards(
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        return result.Result ?? Ok(await generationService.ListAsync(
            result.OwnerId!, result.Project!.Id, cancellationToken));
    }

    [HttpGet("{projectId:guid}/boards/{boardId:guid}/visual-bible-impact")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<VisualBibleImpactResponse>> GetVisualBibleImpact(
        Guid projectId, Guid boardId, [FromServices] VisualBibleImpactService service,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var report = await service.ReadAsync(result.OwnerId!, result.Project, boardId, deadline.Token);
            return report is null ? NotFound() : Ok(report);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            return Problem(statusCode: StatusCodes.Status504GatewayTimeout, title: "Visual bible comparison timed out");
        }
    }

    [HttpPost("{projectId:guid}/boards")]
    public async Task<ActionResult<GenerationResponse>> CreateBoard(
        Guid projectId,
        CreateBoardRequest request,
        CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
        {
            return result.Result;
        }

        if (result.Project!.Type != MaiImageGenerator.Shared.Data.Entities.ProjectType.Comic)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid board request", Detail = "Books do not contain comic boards." });
        }

        try
        {
            var board = await generationService.CreateBoardAsync(
                result.OwnerId!, result.Project!, request, cancellationToken);
            return CreatedAtAction(
                nameof(GenerationsController.Get),
                "Generations",
                new { generationId = board.GenerationId },
                board);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid board request", Detail = exception.Message });
        }
    }

    [HttpPost("{projectId:guid}/guided-boards")]
    [RequestSizeLimit(4 * 1024)]
    public async Task<ActionResult<GenerationResponse>> CreateGuidedBoard(
        Guid projectId, CreateGuidedBoardRequest request, CancellationToken cancellationToken)
    {
        var result = await GetProjectAsync(projectId, cancellationToken);
        if (result.Result is not null)
            return result.Result;
        if (result.Project!.Type != ProjectType.Comic)
            return NotFound();

        try
        {
            var board = await generationService.CreateGuidedBoardAsync(
                result.OwnerId!, result.Project, request, cancellationToken);
            return CreatedAtAction(nameof(GenerationsController.Get), "Generations",
                new { generationId = board.GenerationId }, board);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid guided board request", Detail = exception.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Storyboard submission conflict",
                Detail = "The approval, visual bible or panel continuity changed, the approval was already used, or a submission is in progress. Reload and review before submitting."
            });
        }
        catch (InvalidDataException) when (request.VisualBible is not null)
        {
            return Conflict(new ProblemDetails { Detail = "The selected visual guidance could not be validated. Reload the visual bible and storyboard." });
        }
        catch (Azure.RequestFailedException) when (request.VisualBible is not null)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "The selected reference bytes could not be retained. No board was queued.");
        }
    }

    [HttpGet("{projectId:guid}/book/plan")]
        public async Task<ActionResult<BookPlanResponse>> GetBookPlan(
            Guid projectId,
            CancellationToken cancellationToken)
        {
            var result = await GetProjectAsync(projectId, cancellationToken);
            if (result.Result is not null)
            {
                return result.Result;
            }

            try
            {
                return Ok(bookService.GetPlan(result.Project!));
            }
            catch (ArgumentException exception)
            {
                return InvalidBook(exception);
            }
        }

        [HttpPost("{projectId:guid}/book/plan/generate")]
        public async Task<ActionResult<BookPlanResponse>> GenerateBookPlan(
            Guid projectId,
            GenerateBookPlanRequest request,
            CancellationToken cancellationToken)
        {
            var result = await GetProjectAsync(projectId, cancellationToken);
            if (result.Result is not null)
            {
                return result.Result;
            }

            try
            {
                return Accepted(await bookService.GeneratePlanAsync(
                    result.Project!,
                    request.ChapterCount,
                    cancellationToken,
                    request.Kickoff));
            }
            catch (ArgumentException exception)
            {
                return InvalidBook(exception);
            }
            catch (DbUpdateConcurrencyException) when (request.Kickoff)
            {
                return Conflict(new ProblemDetails
                {
                    Title = "Book kickoff conflict",
                    Detail = "The book already has chapters or changed during submission. Reload before preparing it."
                });
            }
        }

        [HttpPost("{projectId:guid}/book/plan/resend")]
        public async Task<ActionResult<BookPlanResponse>> ResendBookKickoff(
            Guid projectId, CancellationToken cancellationToken)
        {
            var result = await GetProjectAsync(projectId, cancellationToken);
            if (result.Result is not null)
                return result.Result;

            try
            {
                return Accepted(await bookService.ResendKickoffAsync(result.Project!, cancellationToken));
            }
            catch (ArgumentException exception)
            {
                return InvalidBook(exception);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Conflict(new ProblemDetails
                {
                    Title = "Book kickoff conflict",
                    Detail = "The book changed before the preparation could be resent. Reload before retrying."
                });
            }
        }

        [HttpPost("{projectId:guid}/book/plan/retry-unconfirmed")]
        public async Task<ActionResult<BookPlanResponse>> RetryUnconfirmedBookKickoff(
            Guid projectId, RetryUnconfirmedBookKickoffRequest request, CancellationToken cancellationToken)
        {
            var result = await GetProjectAsync(projectId, cancellationToken);
            if (result.Result is not null)
                return result.Result;

            try
            {
                return Accepted(await bookService.RetryUnconfirmedKickoffAsync(result.Project!, request, cancellationToken));
            }
            catch (ArgumentException exception)
            {
                return InvalidBook(exception);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Conflict(new ProblemDetails
                {
                    Title = "Book kickoff conflict",
                    Detail = "The unconfirmed book kickoff has changed. Reload before retrying it."
                });
            }
        }

        [HttpPut("{projectId:guid}/book/plan")]
        public async Task<ActionResult<BookPlanResponse>> UpdateBookPlan(
            Guid projectId,
            UpdateBookPlanRequest request,
            CancellationToken cancellationToken)
        {
            var result = await GetProjectAsync(projectId, cancellationToken);
            if (result.Result is not null)
            {
                return result.Result;
            }

            try
            {
                return Ok(await bookService.UpdatePlanAsync(result.Project!, request, cancellationToken));
            }
            catch (ArgumentException exception)
            {
                return InvalidBook(exception);
            }
        }

        [HttpPost("{projectId:guid}/book/chapters/{chapterId}/prose/generate")]
        public async Task<ActionResult<BookPlanResponse>> GenerateChapterProse(
            Guid projectId,
            string chapterId,
            CancellationToken cancellationToken)
        {
            var result = await GetProjectAsync(projectId, cancellationToken);
            if (result.Result is not null)
            {
                return result.Result;
            }

            try
            {
                return Ok(await bookService.GenerateProseAsync(result.Project!, chapterId, cancellationToken));
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
            catch (ArgumentException exception)
            {
                return InvalidBook(exception);
            }
        }

        [HttpPost("{projectId:guid}/book/chapters/{chapterId}/image/generate")]
        public async Task<ActionResult<BookPlanResponse>> GenerateChapterImage(
            Guid projectId,
            string chapterId,
            CancellationToken cancellationToken)
        {
            var result = await GetProjectAsync(projectId, cancellationToken);
            if (result.Result is not null)
            {
                return result.Result;
            }

            try
            {
                return Ok(await bookService.GenerateImageAsync(result.Project!, chapterId, cancellationToken));
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
            catch (ArgumentException exception)
            {
                return InvalidBook(exception);
            }
            catch (FoundryGenerationException exception)
            {
                return Problem(
                    statusCode: StatusCodes.Status502BadGateway,
                    title: "Chapter image generation failed",
                    detail: exception.Message);
            }
        }

        [HttpPost("{projectId:guid}/book/images/generate")]
        public async Task<ActionResult<BookPlanResponse>> GenerateRemainingChapterImages(
            Guid projectId,
            CancellationToken cancellationToken)
        {
            var result = await GetProjectAsync(projectId, cancellationToken);
            if (result.Result is not null)
            {
                return result.Result;
            }

            try
            {
                return Ok(await bookService.GenerateRemainingImagesAsync(result.Project!, cancellationToken));
            }
            catch (ArgumentException exception)
            {
                return InvalidBook(exception);
            }
        }

        [HttpGet("{projectId:guid}/book/chapters/{chapterId}/image")]
        public async Task<IActionResult> GetChapterImage(
            Guid projectId,
            string chapterId,
            CancellationToken cancellationToken)
        {
            var result = await GetProjectAsync(projectId, cancellationToken);
            if (result.Result is not null)
            {
                return result.Result;
            }

            try
            {
                var content = await bookService.OpenImageAsync(result.Project!, chapterId, cancellationToken);
                return content is null ? NotFound() : File(content, "image/png");
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
            catch (ArgumentException exception)
            {
                return InvalidBook(exception);
            }
        }

    private string? GetOwnerId()
    {
        var ownerId = httpContextAccessor.GetUserId();
        return string.IsNullOrWhiteSpace(ownerId) ? null : ownerId;
    }

    private async Task<ProjectLookup> GetProjectAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var ownerId = GetOwnerId();
        if (ownerId is null)
        {
            return new(null, null, Unauthorized());
        }

        var project = await projectService.FindAsync(ownerId, projectId, cancellationToken);
        if (project?.DeletionRequestedAt is not null)
        {
            return new(ownerId, null, Conflict(new ProblemDetails
            {
                Title = "Project deletion is pending",
                Detail = "Retry deletion from history to finish the cleanup."
            }));
        }

        return project is null
            ? new(ownerId, null, NotFound())
            : new(ownerId, project, null);
    }

    private BadRequestObjectResult InvalidProject(ArgumentException exception) =>
        BadRequest(new ProblemDetails { Title = "Invalid project request", Detail = exception.Message });

    private BadRequestObjectResult InvalidCharacter(ArgumentException exception) =>
        BadRequest(new ProblemDetails { Title = "Invalid character request", Detail = exception.Message });

    private BadRequestObjectResult InvalidBook(ArgumentException exception) =>
        BadRequest(new ProblemDetails { Title = "Invalid book request", Detail = exception.Message });

    private sealed record ProjectLookup(
        string? OwnerId,
        MaiImageGenerator.Shared.Data.Entities.ProjectDocument? Project,
        ActionResult? Result);
}
