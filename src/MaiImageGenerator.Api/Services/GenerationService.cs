using Azure.Storage.Blobs;
using Azure.Messaging.ServiceBus;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Telemetry;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed partial class GenerationService(
    MaiImageGeneratorDbContext dbContext,
    IReferenceLookup referenceService,
    BlobServiceClient blobServiceClient,
    ServiceBusSender jobsQueue,
    ScaffoldTraceStore scaffoldTraceStore,
    GenerationSnapshotStore snapshotStore,
    ILogger<GenerationService> logger,
    Microsoft.Extensions.Options.IOptions<GenerationBudgetOptions>? budgetOptions = null)
{
    private readonly BlobContainerClient _container = blobServiceClient.GetBlobContainerClient("generations");

    public Task<GenerationResponse> CreateBoardAsync(
        string ownerId,
        ProjectDocument project,
        CreateBoardRequest request,
        CancellationToken cancellationToken) =>
        CreateBoardAsync(ownerId, project, request, null, null, null, cancellationToken);

    public Task<GenerationResponse> CreateGuidedBoardAsync(
        string ownerId,
        ProjectDocument project,
        CreateGuidedBoardRequest request,
        CancellationToken cancellationToken) =>
        CreateGuidedBoardAsync(ownerId, project, request, Guid.NewGuid(), cancellationToken);

    internal Task<GenerationResponse> CreateGuidedBoardAsync(
        string ownerId, ProjectDocument project, CreateGuidedBoardRequest request,
        Guid reservedGenerationId, CancellationToken cancellationToken)
    {
        if (project.OwnerId != ownerId || BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow))
            throw new DbUpdateConcurrencyException();
        var (draft, panels) = ComicStoryboardService.ResolveSubmission(project, request);
        var bible = VisualBibleService.Resolve(ownerId, project, request.VisualBible, draft.Approval!, panels);
        var continuity = ComicContinuityService.ResolveSubmission(project, draft.Approval!);
        return CreateBoardAsync(ownerId, project, new CreateBoardRequest(
            project.Title, null, false, draft.Template, panels), draft, bible, continuity, cancellationToken, reservedGenerationId);
    }

    private async Task<GenerationResponse> CreateBoardAsync(
        string ownerId,
        ProjectDocument project,
        CreateBoardRequest request,
        ComicStoryboardDraft? approvedDraft,
        ResolvedVisualBible? bible,
        GenerationInputContinuity? continuity,
        CancellationToken cancellationToken,
        Guid? reservedGenerationId = null)
    {
        var validationErrors = GenerationRequestValidator.Validate(
            request,
            project.Characters.Select(character => character.Id).ToHashSet(StringComparer.Ordinal),
            guided: approvedDraft is not null);
        if (validationErrors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", validationErrors.SelectMany(item => item.Value)));
        }
        var context = approvedDraft is null ? project.Context : null;
        if (context?.Length > BoardContextBuilder.MaxContextCharacters)
            throw new ArgumentException("Board context supports at most 16000 characters.");
        foreach (var panel in request.Panels)
        {
            var selected = project.Characters.Where(character => panel.CharacterIds.Contains(character.Id)).ToArray();
            if (selected.Any(character => character.Name.Length > BoardContextBuilder.MaxIdentityCharacters) ||
                selected.SelectMany(character => character.References).DistinctBy(reference => reference.Id).Count() >
                BoardContextBuilder.MaxSelectedReferences)
                throw new ArgumentException("Selected identities support at most 2000 characters and 16 reference images per panel.");
        }

        var scaffoldTraces = await scaffoldTraceStore.ReadAsync(ownerId, request.ScaffoldId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var document = new GenerationDocument
        {
            Id = (reservedGenerationId ?? Guid.NewGuid()).ToString("D"),
            OwnerId = ownerId,
            ProjectId = project.Id,
            SchemaVersion = 4,
            ScaffoldId = request.ScaffoldId,
            ScaffoldTraces = scaffoldTraces,
            Title = request.Title.Trim(),
            Description = request.Description?.Trim(),
            Context = context,
            RewritePrompt = request.RewritePrompt,
            Template = request.Template ?? BoardTemplate.Standard,
            Status = GenerationStatus.Pending,
            CreatedAt = now,
            UpdatedAt = now,
            Panels = request.Panels.Select((panel, index) => new GenerationPanel
            {
                Number = index + 1,
                Prompt = panel.Prompt.Trim(),
                CharacterIds = panel.CharacterIds.Distinct().ToList(),
                Status = PanelGenerationStatus.Pending
            }).ToList()
        };

        await SubmitAsync(document, project, cancellationToken, approvedDraft, bible, continuity);
        return ToResponse(document, project);
    }

    public async Task<GenerationResponse> GenerateAsync(
        string ownerId,
        CreateGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var validationErrors = GenerationRequestValidator.Validate(request);
        if (validationErrors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", validationErrors.SelectMany(item => item.Value)));
        }

        var references = await LoadReferencesAsync(ownerId, request, cancellationToken);
        var scaffoldTraces = await scaffoldTraceStore.ReadAsync(ownerId, request.ScaffoldId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var project = new ProjectDocument
        {
            Id = Guid.NewGuid().ToString("D"),
            OwnerId = ownerId,
            Title = request.Title.Trim(),
            Context = request.Context?.Trim(),
            Characters = request.Characters.Select(character => new ProjectCharacter
            {
                Id = character.Id,
                Name = character.Name.Trim(),
                References = character.ReferenceIds.Select(referenceId => new ProjectCharacterReference
                {
                    Id = referenceId,
                    FileName = references[referenceId].FileName
                }).ToList()
            }).ToList(),
            CreatedAt = now,
            UpdatedAt = now
        };
        var document = new GenerationDocument
        {
            Id = Guid.NewGuid().ToString("D"),
            OwnerId = ownerId,
            ProjectId = project.Id,
            SchemaVersion = 4,
            ScaffoldId = request.ScaffoldId,
            ScaffoldTraces = scaffoldTraces,
            Title = request.Title.Trim(),
            Description = request.Description?.Trim(),
            Context = request.Context?.Trim(),
            RewritePrompt = request.RewritePrompt,
            Template = request.Template ?? BoardTemplate.Standard,
            Status = GenerationStatus.Pending,
            CreatedAt = now,
            UpdatedAt = now,
            Panels = request.Panels.Select((panel, index) => new GenerationPanel
            {
                Number = index + 1,
                Prompt = panel.Prompt.Trim(),
                CharacterIds = panel.CharacterIds.Distinct().ToList(),
                Status = PanelGenerationStatus.Pending
            }).ToList()
        };

        dbContext.Projects.Add(project);
        await SubmitAsync(document, project, cancellationToken);

        return ToResponse(document, project);
    }

    public async Task<GenerationResponse?> GetAsync(
        string ownerId,
        Guid generationId,
        CancellationToken cancellationToken)
    {
        var id = generationId.ToString("D");
        var document = await dbContext.Generations
            .WithPartitionKey(ownerId)
            .SingleOrDefaultAsync(item => item.Id == id && item.OwnerId == ownerId, cancellationToken);
        if (document is null)
        {
            return null;
        }

        if (document.InputSnapshot is not null)
        {
            return ToResponse(document, new ProjectDocument());
        }

        var project = await dbContext.Projects
            .WithPartitionKey(ownerId)
            .SingleAsync(
                item => item.Id == document.ProjectId && item.OwnerId == ownerId,
                cancellationToken);
        return ToResponse(document, project);
    }

    public async Task<IReadOnlyList<GenerationSummaryResponse>> ListAsync(
        string ownerId,
        CancellationToken cancellationToken)
    {
        var documents = await dbContext.Generations
            .WithPartitionKey(ownerId)
            .Where(item => item.OwnerId == ownerId)
            .OrderByDescending(item => item.CreatedAt)
            .ToListAsync(cancellationToken);
        return documents.Select(ToSummaryResponse).ToArray();
    }

    public async Task<IReadOnlyList<GenerationSummaryResponse>> ListAsync(
        string ownerId,
        string projectId,
        CancellationToken cancellationToken)
    {
        var documents = await dbContext.Generations
            .WithPartitionKey(ownerId)
            .Where(item => item.OwnerId == ownerId && item.ProjectId == projectId)
            .OrderByDescending(item => item.CreatedAt)
            .ToListAsync(cancellationToken);
        return documents.Select(ToSummaryResponse).ToArray();
    }

    public async Task<(Stream Content, string ContentType)?> OpenArtifactAsync(
        string ownerId,
        Guid generationId,
        int? panelNumber,
        CancellationToken cancellationToken)
    {
        var id = generationId.ToString("D");
        var document = await dbContext.Generations
            .WithPartitionKey(ownerId)
            .SingleOrDefaultAsync(item => item.Id == id && item.OwnerId == ownerId, cancellationToken);
        var blobName = panelNumber is null
            ? document?.BoardBlobName
            : document?.Panels.SingleOrDefault(panel => panel.Number == panelNumber)?.ImageBlobName;
        if (blobName is not null && !blobName.StartsWith(
                ArtifactPathBuilder.GetGenerationBlobName(ownerId, generationId, string.Empty), StringComparison.Ordinal))
            throw new InvalidDataException("The generation has an invalid artifact path.");
        return blobName is null
            ? null
            : (await _container.GetBlobClient(blobName).OpenReadAsync(cancellationToken: cancellationToken), "image/png");
    }

    public async Task<(Stream Content, string ContentType)?> OpenReferenceAsync(
        string ownerId,
        Guid generationId,
        string referenceId,
        CancellationToken cancellationToken)
    {
        var id = generationId.ToString("D");
        var document = await dbContext.Generations
            .WithPartitionKey(ownerId)
            .SingleOrDefaultAsync(item => item.Id == id && item.OwnerId == ownerId, cancellationToken);
        var reference = document?.InputSnapshot?.GetReferences()
            .FirstOrDefault(item => item.Id == referenceId);
        return reference is null ? null :
            (await snapshotStore.OpenReferenceAsync(ownerId, generationId, reference, cancellationToken), reference.ContentType);
    }

    private async Task<IReadOnlyDictionary<string, ReferenceDocument>> LoadReferencesAsync(
        string ownerId,
        CreateGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var references = new Dictionary<string, ReferenceDocument>(StringComparer.Ordinal);
        foreach (var referenceId in request.Characters.SelectMany(character => character.ReferenceIds).Distinct())
        {
            var reference = await referenceService.GetAsync(ownerId, referenceId, cancellationToken)
                ?? throw new ArgumentException($"Reference '{referenceId}' was not found.");
            references[referenceId] = reference;
        }

        return references;
    }

    private async Task SubmitAsync(
        GenerationDocument document,
        ProjectDocument project,
        CancellationToken cancellationToken,
        ComicStoryboardDraft? approvedDraft = null,
        ResolvedVisualBible? bible = null,
        GenerationInputContinuity? continuity = null)
    {
        if (project.OwnerId != document.OwnerId)
        {
            throw new ArgumentException("The generation does not belong to this owner.");
        }
        using var operationScope = logger.BeginScope("OperationId:{OperationId} GenerationId:{GenerationId} ProjectId:{ProjectId}",
            OperationTelemetry.Id(document.Id), OperationTelemetry.Id(document.Id), OperationTelemetry.Id(project.Id));
        var letteringSource = approvedDraft is null ? null : BoardLetteringService.Capture(project, approvedDraft);
        var submissionId = BoardSubmissionLease.Acquire(project, DateTimeOffset.UtcNow);
        // The project ETag fences the accepted editorial inputs and consumption of the approval.
        if (approvedDraft is not null)
            ComicStoryboardService.ConsumeApproval(project, approvedDraft);
        await OperationTelemetry.TrackAsync(logger, "SubmitBoard", "AcquireSubmissionLease", "Database",
            () => dbContext.SaveChangesAsync(cancellationToken), cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(BoardSubmissionLease.SubmissionTimeout);
        try
        {
            document.Budget = (budgetOptions?.Value ?? new GenerationBudgetOptions()).Create(DateTimeOffset.UtcNow);
            dbContext.Generations.Add(document);
            await OperationTelemetry.TrackAsync(logger, "SubmitBoard", "PersistPendingBoard", "Database",
                () => dbContext.SaveChangesAsync(timeout.Token), cancellationToken);
            var selectedIds = document.Panels.SelectMany(panel => panel.CharacterIds).ToHashSet(StringComparer.Ordinal);
            var references = new Dictionary<string, ReferenceDocument>(StringComparer.Ordinal);
            foreach (var referenceId in project.Characters.Where(character => selectedIds.Contains(character.Id))
                         .SelectMany(character => character.References).Select(reference => reference.Id)
                         .Union(bible?.Entries.SelectMany(entry => entry.References).Select(reference => reference.Id) ?? [],
                             StringComparer.Ordinal))
            {
                references[referenceId] = await referenceService.GetAsync(document.OwnerId, referenceId, timeout.Token)
                    ?? throw ReferenceService.MissingVisualReference();
            }
            document.InputSnapshot = await OperationTelemetry.TrackAsync(logger, "SubmitBoard", "RetainInputs", "Storage",
                () => snapshotStore.CaptureAsync(document, project, references, timeout.Token, approvedDraft?.Approval, bible, continuity), cancellationToken);
            document.LetteringSourceJson = letteringSource;
            CreativeExecutionControl.GetOrCreate(document, document.Id, "board", DateTimeOffset.UtcNow);
            await OperationTelemetry.TrackAsync(logger, "SubmitBoard", "PersistRetainedInputs", "Database",
                () => dbContext.SaveChangesAsync(timeout.Token), cancellationToken);
            var message = new BoardGenerationRequestMessage
            {
                SchemaVersion = 3,
                BoardId = document.Id,
                OwnerId = document.OwnerId,
                ProjectId = project.Id,
                RewritePrompt = document.InputSnapshot.RewritePrompt,
                RunId = document.InputSnapshot.RunId,
                TraceParent = OperationTelemetry.CurrentTraceParent
            };
            await OperationTelemetry.TrackAsync(logger, "SubmitBoard", "Enqueue", "Queue", () => jobsQueue.SendMessageAsync(
                new ServiceBusMessage(BinaryData.FromObjectAsJson(message))
                {
                    MessageId = document.Id,
                    ContentType = "application/json"
                },
                timeout.Token), cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning("Persisting board submission failure: {SafeErrorCode}.", exception.GetType().Name);
            document.Status = GenerationStatus.Failed;
            document.Error = document.InputSnapshot is null
                ? "The generation inputs could not be retained."
                : "The generation could not be queued.";
            document.UpdatedAt = DateTimeOffset.UtcNow;
            await OperationTelemetry.TrackAsync(logger, "SubmitBoard", "PersistFailure", "Database",
                () => dbContext.SaveChangesAsync(CancellationToken.None), CancellationToken.None);
            throw;
        }
        finally
        {
            BoardSubmissionLease.Release(project, submissionId);
            try
            {
                await dbContext.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception exception)
            {
                // Never overwrite concurrent project edits to clear a lease; it will expire.
                logger.LogWarning("Could not release the board submission lease; deletion remains protected until expiry ({SafeErrorCode}).",
                    exception.GetType().Name);
            }
        }
    }

    public static GenerationResponse ToResponse(GenerationDocument document, ProjectDocument project)
    {
        var result = GenerationResult.From(document);
        var snapshot = document.InputSnapshot;
        var layer = BoardLetteringService.ReadLayer(document);
        var boardUri = document.BoardBlobName is null ||
            layer is { Blocks.Count: > 0 } && document.SelectedRevision > document.ComposedRevision
            ? null
            : new Uri($"api/generations/{document.Id}/board?revision={document.ComposedRevision}" +
                (layer is null ? string.Empty : $"&letteringRevision={layer.Revision}"), UriKind.Relative);
        var characters = snapshot is null
            ? project.Characters.Select(character => new CharacterGenerationResponse(
                character.Id, character.Name, character.References.Select(reference =>
                    new CharacterReferenceResponse(reference.Id, reference.FileName)).ToArray())).ToArray()
            : snapshot.Characters.Select(character => new CharacterGenerationResponse(
                character.Id, character.Name, character.References.Select(reference =>
                    new CharacterReferenceResponse(reference.Id, reference.FileName,
                        new Uri($"api/generations/{document.Id}/references/{reference.Id}/content", UriKind.Relative)))
                    .ToArray())).ToArray();
        return new(
        Guid.Parse(document.Id),
        snapshot?.Title ?? document.Title,
        snapshot is null ? document.Description : snapshot.Description,
        snapshot is null ? document.Context : snapshot.Context,
        document.CreatedAt,
        snapshot?.RewritePrompt ?? document.RewritePrompt,
        snapshot?.Template ?? document.Template,
        characters,
        document.Status,
        result.PanelCount,
        result.CompletedPanelCount,
        document.Panels.Select(panel => new PanelGenerationResponse(
            panel.Number,
            panel.Versions.SingleOrDefault(version => version.Id == panel.SelectedVersionId)?.Prompt ??
                snapshot?.Panels.Single(input => input.Number == panel.Number).Prompt ?? panel.Prompt,
            (snapshot?.Panels.Single(input => input.Number == panel.Number).CharacterIds ?? panel.CharacterIds)
                .Where(characterId => characters.Any(character => character.Id == characterId))
                .ToArray(),
            panel.Status,
            panel.EffectivePrompt,
            panel.ImageBlobName is null ? null : PanelImageUri(document, panel),
            GenerationResult.GetPanelError(panel),
            panel.Traces.ToArray(),
            GenerationResult.GetIssue(panel),
            panel.SelectedVersionId,
            panel.Versions.Select(version => new PanelVersionResponse(
                version.Id, version.Prompt, version.EffectivePrompt, version.Status,
                version.ImageBlobName is null ? null : VersionImageUri(document, panel.Number, version.Id),
                version.Issue, version.Traces.ToArray(), version.CreatedAt)).ToArray())).ToArray(),
        boardUri,
        document.Error,
        document.ScaffoldTraces.ToArray(),
        result.FailedPanelCount,
        result.Completeness,
        snapshot is null ? null : new GenerationRunResponse(
            snapshot.RunId, snapshot.Version, snapshot.AcceptedAt,
            snapshot.PromptTemplateVersion, snapshot.LayoutVersion, snapshot.Settings,
            document.Attempts.ToArray(),
            snapshot.GetReferences()
                .DistinctBy(reference => reference.Id)
                .Select(reference => new GenerationReferenceVersionResponse(reference.Id, reference.ContentSha256))
                .ToArray(), snapshot.StoryboardApproval, snapshot.VisualBible is { } bible
                ? new GenerationVisualBibleResponse(bible.Revision, snapshot.Panels.Where(panel => panel.VisualEntryIds.Count > 0)
                    .Select(panel => new GenerationPanelVisualEntriesResponse(panel.Number, panel.VisualEntryIds.Select(Guid.Parse).ToArray())).ToArray(),
                    bible.Entries.Select(entry => new GenerationVisualEntryResponse(Guid.Parse(entry.Id), entry.Version, entry.Kind,
                        entry.CharacterId, entry.Name, entry.Guidance, entry.Outfit, entry.Expression,
                        entry.References.Select(reference => reference.Id).ToArray())).ToArray())
                : null),
        document.Revision,
        snapshot is not null,
        document.PendingCommandId,
        document.Executions.ToArray(),
        document.Budget,
        layer?.Revision ?? 0,
        Guid.TryParse(document.ProjectId, out var projectId) ? projectId : null);
    }

    private static Uri PanelImageUri(GenerationDocument document, GenerationPanel panel) =>
        panel.SelectedVersionId is null
            ? new Uri($"api/generations/{document.Id}/panels/{panel.Number}", UriKind.Relative)
            : VersionImageUri(document, panel.Number, panel.SelectedVersionId);

    private static Uri VersionImageUri(GenerationDocument document, int panelNumber, string versionId) =>
        new($"api/generations/{document.Id}/panels/{panelNumber}/versions/{versionId}/image", UriKind.Relative);

    public static GenerationSummaryResponse ToSummaryResponse(GenerationDocument document)
    {
        var result = GenerationResult.From(document);
        var thumbnailPanel = document.Panels
            .Where(panel => panel.ImageBlobName is not null)
            .OrderBy(panel => panel.Number)
            .FirstOrDefault();
        return new(
            Guid.Parse(document.Id),
            document.Title,
            document.CreatedAt,
            document.Status,
            thumbnailPanel is null
                ? null
                : new Uri($"api/generations/{document.Id}/panels/{thumbnailPanel.Number}", UriKind.Relative),
            result.PanelCount,
            result.CompletedPanelCount,
            result.FailedPanelCount,
            result.Completeness);
    }
}