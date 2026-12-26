using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public interface IStudioChangeArtworkStore
{
    Task<IReadOnlyList<GenerationDocument>> ReadAsync(string ownerId, string projectId, CancellationToken token);
}

public sealed class StudioChangeArtworkStore(MaiImageGeneratorDbContext db) : IStudioChangeArtworkStore
{
    public async Task<IReadOnlyList<GenerationDocument>> ReadAsync(string ownerId, string projectId, CancellationToken token) =>
        await db.Generations.AsNoTracking().WithPartitionKey(ownerId)
            .Where(board => board.OwnerId == ownerId && board.ProjectId == projectId).Take(26).ToListAsync(token);
}
