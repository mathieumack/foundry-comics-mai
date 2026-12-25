using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Jobs.BookPlanGeneration.Services;

public interface IBookPlanGenerationStore
{
    Task<ProjectDocument?> FindAsync(string ownerId, string projectId, CancellationToken token);
    Task<bool> TrySaveAsync(ProjectDocument project, CancellationToken token);
}

public sealed class BookPlanGenerationStore(MaiImageGeneratorDbContext db) : IBookPlanGenerationStore
{
    public Task<ProjectDocument?> FindAsync(string ownerId, string projectId, CancellationToken token)
    {
        db.ChangeTracker.Clear();
        return db.Projects.AsTracking().WithPartitionKey(ownerId)
            .SingleOrDefaultAsync(project => project.Id == projectId && project.OwnerId == ownerId, token);
    }

    public async Task<bool> TrySaveAsync(ProjectDocument project, CancellationToken token)
    {
        try
        {
            await db.SaveChangesAsync(token);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }
}
