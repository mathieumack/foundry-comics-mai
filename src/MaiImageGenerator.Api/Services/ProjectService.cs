using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed class ProjectService(MaiImageGeneratorDbContext dbContext, ScaffoldTraceStore scaffoldTraceStore)
{
    public async Task<ProjectResponse> CreateAsync(
        string ownerId,
        CreateProjectRequest request,
        CancellationToken cancellationToken)
    {
        Validate(request);
        var scaffoldTraces = await scaffoldTraceStore.ReadAsync(ownerId, request.ScaffoldId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var project = new ProjectDocument
        {
            Id = Guid.NewGuid().ToString("D"),
            OwnerId = ownerId,
            SchemaVersion = 3,
            ScaffoldId = request.ScaffoldId,
            ScaffoldTraces = scaffoldTraces,
            Type = request.Type,
            Title = request.Title.Trim(),
            Context = request.Context?.Trim(),
            SourceIdea = request.SourceIdea?.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };
        dbContext.Projects.Add(project);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ToResponse(project);
    }

    public Task<ProjectDocument?> FindAsync(string ownerId, Guid projectId, CancellationToken cancellationToken)
    {
        var id = projectId.ToString("D");
        return dbContext.Projects
            .WithPartitionKey(ownerId)
            .SingleOrDefaultAsync(item => item.Id == id && item.OwnerId == ownerId, cancellationToken);
    }

    public static ComicScriptDraft? ReadComicScript(ProjectDocument project) =>
        ComicScriptStorage.Read(project);

    public async Task<ComicScriptDraft> SaveComicScriptAsync(
        ProjectDocument project,
        ComicScriptDraft draft,
        CancellationToken cancellationToken)
    {
        EnsureComicScriptRevision(project, draft.Revision);

        if (ComicScriptValidator.FindError(draft, project.Characters.Select(character => character.Id)) is { } error)
            throw new ArgumentException(error);

        var saved = draft with { Revision = checked(draft.Revision + 1) };
        project.ComicScriptJson = SerializeComicScript(saved);
        project.ComicEditorialUndoJson = null;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        return saved;
    }

    internal static void EnsureComicScriptRevision(ProjectDocument project, int revision) =>
        ComicScriptStorage.EnsureRevision(project, revision);

    internal static string SerializeComicScript(ComicScriptDraft draft) => ComicScriptStorage.Serialize(draft);

    public async Task<IReadOnlyList<ProjectResponse>> ListAsync(
        string ownerId,
        CancellationToken cancellationToken)
    {
        var projects = await dbContext.Projects
            .WithPartitionKey(ownerId)
            .Where(item => item.OwnerId == ownerId)
            .OrderByDescending(item => item.UpdatedAt)
            .ToListAsync(cancellationToken);
        return projects.Select(ToResponse).ToArray();
    }

    public async Task<ProjectResponse> UpdateAsync(
        ProjectDocument project,
        CreateProjectRequest request,
        CancellationToken cancellationToken)
    {
        BookImageGenerationLease.EnsureInactive(project);
        Validate(request, project.Type, project.SourceIdea);
        project.Title = request.Title.Trim();
        project.Context = request.Context?.Trim();
        project.SourceIdea = request.SourceIdea?.Trim() ?? project.SourceIdea;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveAsync(project, cancellationToken);
        return ToResponse(project);
    }

    public async Task<ProjectCharacterResponse> AddCharacterAsync(
        ProjectDocument project,
        ProjectCharacterRequest request,
        CancellationToken cancellationToken)
        => await AddCharacterAsync(project, request, Guid.NewGuid().ToString("N"), cancellationToken);

    internal async Task<ProjectCharacterResponse> AddCharacterAsync(
        ProjectDocument project, ProjectCharacterRequest request, string characterId, CancellationToken cancellationToken)
    {
        BookImageGenerationLease.EnsureInactive(project);
        Validate(request);
        if (!Guid.TryParseExact(characterId, "N", out _) || project.Characters.Any(item => item.Id == characterId))
            throw new ArgumentException("A new server-generated character identity is required.");
        var character = new ProjectCharacter
        {
            Id = characterId,
            Name = request.Name.Trim()
        };
        project.Characters.Add(character);
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveAsync(project, cancellationToken);
        return ToResponse(character);
    }

    public async Task<ProjectCharacterResponse?> UpdateCharacterAsync(
        ProjectDocument project,
        string characterId,
        ProjectCharacterRequest request,
        CancellationToken cancellationToken)
    {
        BookImageGenerationLease.EnsureInactive(project);
        Validate(request);
        var character = FindCharacter(project, characterId);
        if (character is null)
        {
            return null;
        }

        character.Name = request.Name.Trim();
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveAsync(project, cancellationToken);
        return ToResponse(character);
    }

    public async Task<bool> DeleteCharacterAsync(
        ProjectDocument project,
        string characterId,
        CancellationToken cancellationToken)
    {
        BookImageGenerationLease.EnsureInactive(project);
        var character = FindCharacter(project, characterId);
        if (character is null)
        {
            return false;
        }

        if (ReadComicScript(project) is { } script &&
            (script.SchemaVersion != ComicScriptDraft.CurrentSchemaVersion ||
             script.Scenes.SelectMany(scene => scene.Panels).Any(panel =>
                 panel.Characters.Any(item => item.CharacterId == characterId) ||
                 panel.Dialogue?.Any(line => line.SpeakerId == characterId) == true)))
            throw new ArgumentException("This character is used by a comic script or the script version is unsupported. Update the script first.");

        project.Characters.Remove(character);
        if (project.BookPlan is { } book)
        {
            foreach (var chapter in book.Chapters)
                chapter.CharacterIds.RemoveAll(id => string.Equals(id, characterId, StringComparison.Ordinal));
        }
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveAsync(project, cancellationToken);
        return true;
    }

    public async Task<ProjectCharacterResponse> AddReferenceAsync(
        ProjectDocument project,
        ProjectCharacter character,
        ReferenceDocument reference,
        CancellationToken cancellationToken)
    {
        BookImageGenerationLease.EnsureInactive(project);
        character.References.Add(new ProjectCharacterReference
        {
            Id = reference.Id,
            FileName = reference.FileName
        });
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveAsync(project, cancellationToken);
        return ToResponse(character);
    }

    private async Task SaveAsync(ProjectDocument project, CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            var current = await dbContext.Projects
                .AsNoTracking()
                .WithPartitionKey(project.OwnerId)
                .SingleOrDefaultAsync(
                    item => item.Id == project.Id && item.OwnerId == project.OwnerId,
                    cancellationToken);
            if (current is not null && BookImageGenerationLease.IsActive(current, DateTimeOffset.UtcNow))
            {
                throw new ArgumentException(
                    "Chapter images are currently being generated. Retry after the image batch completes.");
            }

            throw;
        }
    }

    public static ProjectCharacter? FindCharacter(ProjectDocument project, string characterId) =>
        project.Characters.SingleOrDefault(character =>
            string.Equals(character.Id, characterId, StringComparison.Ordinal));

    public static bool HasReference(ProjectDocument project, string characterId, string referenceId) =>
        FindCharacter(project, characterId)?.References.Any(reference =>
            string.Equals(reference.Id, referenceId, StringComparison.Ordinal)) == true;

    public static ProjectResponse ToResponse(ProjectDocument project) => new(
        Guid.Parse(project.Id),
        project.Title,
        project.Context,
        project.Type,
        project.SourceIdea,
        project.CreatedAt,
        project.UpdatedAt,
        project.Characters.Select(ToResponse).ToArray(),
        project.ScaffoldTraces.ToArray());

    public static ProjectCharacterResponse ToResponse(ProjectCharacter character) => new(
        character.Id,
        character.Name,
        character.References.Select(reference =>
            new CharacterReferenceResponse(reference.Id, reference.FileName)).ToArray());

    private static void Validate(CreateProjectRequest request) =>
        Validate(request, request.Type, null);

    private static void Validate(
        CreateProjectRequest request,
        ProjectType projectType,
        string? existingSourceIdea)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            throw new ArgumentException("A project title is required.");
        }

        if (projectType == ProjectType.Book &&
            string.IsNullOrWhiteSpace(request.SourceIdea) &&
            string.IsNullOrWhiteSpace(existingSourceIdea))
        {
            throw new ArgumentException("A source idea is required for a book.");
        }
    }

    private static void Validate(ProjectCharacterRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new ArgumentException("A character name is required.");
        }
    }
}
