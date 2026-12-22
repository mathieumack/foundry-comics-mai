using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/projects/{projectId:guid}/comic-script/review")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ComicScriptReviewsController(
    IHttpContextAccessor httpContextAccessor, ProjectService projects, ComicScriptReviewService reviews) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ComicScriptReview>> Get(Guid projectId, int? scriptRevision, CancellationToken cancellationToken)
    {
        var (project, error) = await FindProjectAsync(projectId, cancellationToken);
        if (error is not null)
            return error;
        try
        {
            return reviews.ReadCurrent(project!, scriptRevision) is { } review ? Ok(review) : NoContent();
        }
        catch (ComicScriptReviewConflictException exception)
        {
            return Conflict(new ProblemDetails { Detail = exception.Message });
        }
    }

    [HttpPost]
    [RequestSizeLimit(8 * 1024)]
    public async Task<ActionResult<ComicScriptReview>> Create(
        Guid projectId, ComicScriptReviewRequest request, [FromServices] ComicScriptReviewer reviewer, CancellationToken cancellationToken)
    {
        var (project, error) = await FindProjectAsync(projectId, cancellationToken);
        if (error is not null)
            return error;
        try
        {
            return Ok(await reviews.CreateAsync(project!, request, reviewer, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid comic-script review request", Detail = exception.Message });
        }
        catch (ComicScriptReviewConflictException exception)
        {
            return Conflict(new ProblemDetails { Detail = exception.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails { Detail = "The project changed while reviewing. Reload the saved script and review." });
        }
        catch (FoundryGenerationException exception)
        {
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "Comic-script review failed", detail: exception.Message);
        }
    }

    [HttpPut("{reviewId:guid}/findings/{findingId:guid}/decision")]
    [RequestSizeLimit(8 * 1024)]
    public async Task<ActionResult<ComicScriptReview>> Decide(
        Guid projectId, Guid reviewId, Guid findingId, ComicScriptReviewDecisionRequest request, CancellationToken cancellationToken)
    {
        var (project, error) = await FindProjectAsync(projectId, cancellationToken);
        if (error is not null)
            return error;
        try
        {
            var review = await reviews.DecideAsync(project!, reviewId, findingId, request, cancellationToken);
            return review is null ? NotFound() : Ok(review);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid comic-script review decision", Detail = exception.Message });
        }
        catch (ComicScriptReviewConflictException exception)
        {
            return Conflict(new ProblemDetails { Detail = exception.Message });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails { Detail = "The project changed before saving this decision. Reload the saved script and review." });
        }
    }

    private async Task<(ProjectDocument? Project, ActionResult? Error)> FindProjectAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var ownerId = httpContextAccessor.GetUserId();
        if (string.IsNullOrWhiteSpace(ownerId))
            return (null, Unauthorized());
        var project = await projects.FindAsync(ownerId, projectId, cancellationToken);
        if (project?.Type != ProjectType.Comic)
            return (null, NotFound());
        if (project.DeletionRequestedAt is not null)
            return (null, Conflict(new ProblemDetails { Detail = "Project deletion is pending. Retry deletion from history to finish cleanup." }));
        return (project, null);
    }
}
