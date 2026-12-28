using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public interface IStudioGenerationGateway
{
    Task<GenerationResponse?> ReadAsync(StudioSessionContext context, Guid generationId, CancellationToken token);
    Task<IReadOnlyList<GenerationSummaryResponse>> ListAsync(StudioSessionContext context, CancellationToken token);
    Task StartBoardAsync(StudioSessionContext context, ProjectDocument project,
        StudioGenerationProposal proposal, CancellationToken token);
    Task StartPanelAsync(StudioSessionContext context, StudioGenerationProposal proposal,
        StudioGenerationCommand command, CancellationToken token);
}

public sealed class StudioGenerationGateway(
    MaiImageGeneratorDbContext db, ComicStoryboardService storyboards, GenerationService generations)
    : IStudioGenerationGateway
{
    public async Task<GenerationResponse?> ReadAsync(StudioSessionContext context, Guid generationId, CancellationToken token)
    {
        var id = generationId.ToString("D");
        var projectId = context.ProjectId.ToString("D");
        var document = await db.Generations.AsNoTracking().WithPartitionKey(context.OwnerId).SingleOrDefaultAsync(
            item => item.OwnerId == context.OwnerId && item.Id == id && item.ProjectId == projectId, token);
        return document is null ? null : GenerationService.ToResponse(document, new());
    }

    public Task<IReadOnlyList<GenerationSummaryResponse>> ListAsync(StudioSessionContext context, CancellationToken token) =>
        generations.ListAsync(context.OwnerId, context.ProjectId.ToString("D"), token);

    public async Task StartBoardAsync(StudioSessionContext context, ProjectDocument project,
        StudioGenerationProposal proposal, CancellationToken token)
    {
        context.EnsureProject(project);
        var draft = ComicStoryboardService.Read(project)?.Draft ?? throw new StudioConflictException("storyboard_required");
        if (draft.ScriptRevision != proposal.Expected.Script)
        {
            var refreshed = await storyboards.SaveAsync(project,
                new(draft.SchemaVersion, draft.Revision, proposal.Expected.Script!.Value, draft.Template, draft.Placements, []), token);
            draft = refreshed.Draft!;
        }
        var workspace = await storyboards.ApproveAsync(project,
            new(proposal.Expected.Script!.Value, draft.Revision, draft.Approval?.ApprovalId), token);
        await generations.CreateGuidedBoardAsync(context.OwnerId, project,
            new(workspace.ScriptRevision, workspace.Draft!.Revision, workspace.Draft.Approval!.ApprovalId,
                Selection(project, workspace.Draft)), proposal.GenerationId, token);
    }

    public async Task StartPanelAsync(StudioSessionContext context, StudioGenerationProposal proposal,
        StudioGenerationCommand command, CancellationToken token)
    {
        // The generation route also verifies ownership. Check its project association before using it.
        if (await ReadAsync(context, proposal.GenerationId, token) is null) throw new StudioNotFoundException();
        await generations.CreatePanelAttemptAsync(context.OwnerId, proposal.GenerationId, command.PanelNumber,
            new(command.Id, command.ExpectedRevision, command.Retry, command.Prompt, command.SourceVersionId), token);
    }

    private static VisualBibleSelection? Selection(ProjectDocument project, ComicStoryboardDraft draft)
    {
        var bible = VisualBibleStorage.Read(project);
        if (bible.Entries.Count == 0) return null;
        var script = ComicScriptStorage.Read(project)!;
        var panels = draft.Placements.Select(placement =>
        {
            var panel = script.Scenes.SelectMany(scene => scene.Panels).Single(item => item.Id == placement.PanelId);
            var entries = bible.Entries.Where(entry => entry.CharacterId is null ||
                panel.Characters.Any(character => character.CharacterId == entry.CharacterId)).Select(entry => entry.Id).ToArray();
            if (entries.Length > VisualBible.MaxEntriesPerPanel)
                throw new StudioConflictException("visual_selection_requires_classic_editor");
            return new VisualBiblePanelSelection(panel.Id, entries);
        }).Where(panel => panel.EntryIds.Count > 0).ToArray();
        return panels.Length == 0 ? null : new(bible.Revision, panels);
    }
}
