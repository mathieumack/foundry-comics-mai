using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Services;

public interface INarrationPlanSource
{
    Task<NarrationPlan?> BoardAsync(string ownerId, Guid projectId, Guid boardId, string? locale, CancellationToken token);
    Task<NarrationPlan?> ChapterAsync(string ownerId, Guid projectId, string chapterId, string? locale, CancellationToken token);
}

public sealed class NarrationPlanSource : INarrationPlanSource
{
    private readonly Func<string, Guid, CancellationToken, Task<ProjectDocument?>> findProject;
    private readonly Func<string, ProjectDocument, Guid, CancellationToken, Task<GenerationDocument?>> findBoard;
    private readonly IOptions<SpeechOptions> options;

    public NarrationPlanSource(ProjectService projects, BoardLetteringService boards, IOptions<SpeechOptions> options)
        : this(projects.FindAsync, boards.FindAsync, options) { }

    internal NarrationPlanSource(
        Func<string, Guid, CancellationToken, Task<ProjectDocument?>> findProject,
        Func<string, ProjectDocument, Guid, CancellationToken, Task<GenerationDocument?>> findBoard,
        IOptions<SpeechOptions> options)
    {
        this.findProject = findProject;
        this.findBoard = findBoard;
        this.options = options;
    }

    public async Task<NarrationPlan?> BoardAsync(string ownerId, Guid projectId, Guid boardId, string? locale, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(ownerId)) return null;
        var project = await findProject(ownerId, projectId, token);
        if (!Owns(project, ownerId, projectId, ProjectType.Comic)) return null;
        var board = await findBoard(ownerId, project!, boardId, token);
        if (board is null || board.Id != boardId.ToString("D")) return null;
        var workspace = BoardLetteringService.Read(ownerId, project!, board);
        if (workspace is null) return null;
        var settings = options.Value.Narration;
        var (language, voice) = NarrationConfiguration.Resolve(settings, locale);
        return NarrationPlanBuilder.Build(workspace, board, ProjectService.ReadComicScript(project!), language, voice, settings.Model);
    }

    public async Task<NarrationPlan?> ChapterAsync(string ownerId, Guid projectId, string chapterId, string? locale, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(ownerId)) return null;
        var project = await findProject(ownerId, projectId, token);
        if (!Owns(project, ownerId, projectId, ProjectType.Book)) return null;
        var chapter = project!.BookPlan?.Chapters.SingleOrDefault(item => item.Id == chapterId);
        if (chapter is null) return null;
        var settings = options.Value.Narration;
        var (language, voice) = NarrationConfiguration.Resolve(settings, locale);
        return BookNarrationPlanBuilder.Build(chapter, project.BookPlan!.Chapters.Count, language, voice,
            settings.Model, settings.MaxCharacters, settings.MaxChapterCharacters);
    }

    private static bool Owns(ProjectDocument? project, string owner, Guid id, ProjectType type) =>
        project is not null && project.OwnerId == owner && project.Id == id.ToString("D") &&
        project.Type == type && project.DeletionRequestedAt is null;
}
