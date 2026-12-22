using System.Text.Json;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Shared.Services;

public interface IComicPreparationStore
{
    Task<ProjectDocument?> FindAsync(string ownerId, Guid projectId, CancellationToken token);
    Task<bool> TrySaveAsync(ProjectDocument project, ComicPreparationCheckpoint checkpoint, CancellationToken token);
}

public sealed class ComicPreparationStore(MaiImageGeneratorDbContext db) : IComicPreparationStore
{
    public Task<ProjectDocument?> FindAsync(string ownerId, Guid projectId, CancellationToken token)
    {
        db.ChangeTracker.Clear();
        return db.Projects.AsTracking().WithPartitionKey(ownerId)
            .SingleOrDefaultAsync(project => project.Id == projectId.ToString("D") &&
                project.OwnerId == ownerId && project.Type == ProjectType.Comic, token);
    }

    public async Task<bool> TrySaveAsync(
        ProjectDocument project, ComicPreparationCheckpoint checkpoint, CancellationToken token)
    {
        project.ComicPreparationJson = JsonSerializer.Serialize(checkpoint, JsonSerializerOptions.Web);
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
