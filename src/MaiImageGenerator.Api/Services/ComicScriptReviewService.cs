using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed class ComicScriptReviewService(MaiImageGeneratorDbContext dbContext)
{
    private const int MaxStoredReviews = 20;
    private const int MaxExceptionLength = 800;

    public ComicScriptReview? ReadCurrent(ProjectDocument project, int? scriptRevision)
    {
        var script = ProjectService.ReadComicScript(project);
        if (script is null && scriptRevision is null)
            return null;
        if (script is null || script.SchemaVersion != ComicScriptDraft.CurrentSchemaVersion ||
            scriptRevision is { } revision && script.Revision != revision)
            throw new ComicScriptReviewConflictException("The saved script changed or uses an unsupported schema. Reload it before reviewing.");

        return ReadHistory(project).Find(review => review.ScriptRevision == script.Revision);
    }

    public async Task<ComicScriptReview> CreateAsync(
        ProjectDocument project, ComicScriptReviewRequest request, ComicScriptReviewer reviewer, CancellationToken cancellationToken)
    {
        ValidateVersion(request.SchemaVersion, request.ScriptRevision);
        if (request.IntentionalExceptions?.Length > MaxExceptionLength)
            throw new ArgumentException("Intentional exceptions may contain up to 800 characters.");
        var exceptions = string.IsNullOrWhiteSpace(request.IntentionalExceptions) ? null : request.IntentionalExceptions.Trim();
        var script = RequireValidScript(project, request.ScriptRevision);
        var reviews = ReadHistory(project);
        if (reviews.Find(review => review.ScriptRevision == script.Revision) is { } existing)
        {
            if (existing.IntentionalExceptions != exceptions)
                throw new ComicScriptReviewConflictException("This script revision already has a review with different exception notes.");
            return existing;
        }
        if (reviews.Count >= MaxStoredReviews)
            throw new ComicScriptReviewConflictException("This project has reached its review history limit of 20. Continue editing without review.");

        var review = await reviewer.ReviewAsync(script, exceptions, cancellationToken);
        reviews.Add(review);
        await SaveAsync(project, reviews, cancellationToken);
        return review;
    }

    public async Task<ComicScriptReview?> DecideAsync(
        ProjectDocument project, Guid reviewId, Guid findingId, ComicScriptReviewDecisionRequest request,
        CancellationToken cancellationToken)
    {
        ValidateVersion(request.SchemaVersion, request.ScriptRevision);
        if (request.ReviewRevision <= 0 || request.Disposition is not ("accepted" or "rejected"))
            throw new ArgumentException("Provide the current review revision and an explicit accepted or rejected decision.");
        RequireValidScript(project, request.ScriptRevision);
        var reviews = ReadHistory(project);
        var index = reviews.FindIndex(review => review.ScriptRevision == request.ScriptRevision);
        if (index < 0 || reviews[index].Id != reviewId || reviews[index].Revision != request.ReviewRevision)
            throw new ComicScriptReviewConflictException("The review changed. Reload it before deciding on a finding.");
        var current = reviews[index];
        var findings = current.Findings.ToArray();
        var findingIndex = Array.FindIndex(findings, finding => finding.Id == findingId);
        if (findingIndex < 0)
            return null;
        var finding = findings[findingIndex];
        if (finding.Decision is not null)
            throw new ComicScriptReviewConflictException("A decision is already recorded for this finding.");

        findings[findingIndex] = finding with { Decision = new(request.Disposition, DateTimeOffset.UtcNow) };
        var updated = current with { Revision = current.Revision + 1, Findings = findings };
        reviews[index] = updated;
        await SaveAsync(project, reviews, cancellationToken);
        return updated;
    }

    private static ComicScriptDraft RequireValidScript(ProjectDocument project, int revision)
    {
        if (BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow))
            throw new ComicScriptReviewConflictException("Wait for board submission to finish before changing the review.");
        var script = ProjectService.ReadComicScript(project);
        if (script is null || script.Revision != revision || script.SchemaVersion != ComicScriptDraft.CurrentSchemaVersion)
            throw new ComicScriptReviewConflictException("The saved script changed or uses an unsupported schema. Reload it before reviewing.");

        if (ComicScriptValidator.FindError(script, project.Characters.Select(character => character.Id)) is { } error)
            throw new ArgumentException(error);
        return script;
    }

    private static void ValidateVersion(int schemaVersion, int scriptRevision)
    {
        if (schemaVersion != ComicScriptReview.CurrentSchemaVersion || scriptRevision <= 0)
            throw new ArgumentException("Provide a supported review schema and a positive saved script revision.");
    }

    private static List<ComicScriptReview> ReadHistory(ProjectDocument project)
    {
        if (project.ComicScriptReviewsJson is not { } json)
            return [];
        var reviews = JsonSerializer.Deserialize<List<ComicScriptReview>>(json, JsonSerializerOptions.Web);
        if (reviews is null || reviews.Any(review => review.SchemaVersion != ComicScriptReview.CurrentSchemaVersion))
            throw new ComicScriptReviewConflictException("This project's review history uses an unsupported schema.");
        return reviews;
    }

    private async Task SaveAsync(ProjectDocument project, List<ComicScriptReview> reviews, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // The tracked project's ETag covers the script and review history in the same conditional write.
        project.ComicScriptReviewsJson = JsonSerializer.Serialize(reviews, JsonSerializerOptions.Web);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

public sealed class ComicScriptReviewConflictException(string message) : Exception(message);
