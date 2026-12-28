using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StudioTurnRequest(
    [property: JsonRequired] Guid ClientTurnId,
    [property: JsonRequired] string Message,
    string[]? Selections = null,
    bool InitialPreparationConsent = false,
    string? UploadId = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StudioBookRecoveryRequest(Guid CommandId, string RequestId, string Action, bool Confirmed);

public sealed record StudioEvent(int Sequence, string Type, JsonElement Data);
public sealed record StudioTurn(
    Guid ClientTurnId, string Message, string[] Selections, bool InitialPreparationConsent,
    DateTimeOffset StartedAt, DateTimeOffset Deadline, IReadOnlyList<StudioEvent> Events,
    bool Terminal = false, bool PreparationConsent = false, Guid? PreparationStageId = null, string? UploadId = null,
    bool BookPreparationConsent = false, Guid? BookKickoffRequestId = null);
public sealed record StudioConversation(int SchemaVersion, IReadOnlyList<StudioTurn> Turns);

public sealed class StudioSessionContext
{
    private StudioSessionContext(string ownerId, Guid projectId)
    {
        OwnerId = ownerId;
        ProjectId = projectId;
    }

    public string OwnerId { get; }
    public Guid ProjectId { get; }

    internal static StudioSessionContext FromAuthenticatedRequest(string ownerId, Guid routeProjectId)
    {
        if (string.IsNullOrWhiteSpace(ownerId) || routeProjectId == Guid.Empty)
            throw new ArgumentException("A trusted owner and project are required.");
        return new(ownerId, routeProjectId);
    }

    public void EnsureProject(ProjectDocument project)
    {
        if (!string.Equals(project.OwnerId, OwnerId, StringComparison.Ordinal) ||
            !string.Equals(project.Id, ProjectId.ToString("D"), StringComparison.Ordinal) ||
            project.Type is not (ProjectType.Comic or ProjectType.Book) || project.DeletionRequestedAt is not null)
            throw new StudioScopeViolationException();
    }
}

public interface IStudioConversationStore
{
    Task<ProjectDocument?> FindAsync(StudioSessionContext context, CancellationToken token);
    Task<bool> TrySaveAsync(StudioSessionContext context, ProjectDocument project,
        StudioConversation conversation, CancellationToken token);
}

public sealed class StudioConversationStore(MaiImageGeneratorDbContext db) : IStudioConversationStore
{
    public const int MaxTurns = 64;
    public const int MaxBytes = 256 * 1024;

    public Task<ProjectDocument?> FindAsync(StudioSessionContext context, CancellationToken token)
    {
        db.ChangeTracker.Clear();
        return db.Projects.AsTracking().WithPartitionKey(context.OwnerId).SingleOrDefaultAsync(
            project => project.Id == context.ProjectId.ToString("D") && project.OwnerId == context.OwnerId &&
                project.DeletionRequestedAt == null, token);
    }

    public async Task<bool> TrySaveAsync(StudioSessionContext context, ProjectDocument project,
        StudioConversation conversation, CancellationToken token)
    {
        context.EnsureProject(project);
        if (conversation.Turns.Count > MaxTurns)
            throw new StudioConflictException("conversation_full");
        var json = JsonSerializer.Serialize(conversation, JsonSerializerOptions.Web);
        // Reserve enough for the only routed result, terminal error and preparation refresh card.
        var reserve = conversation.Turns.Any(turn => !turn.Terminal) ? 24 * 1024 : 0;
        if (Encoding.UTF8.GetByteCount(json) + reserve > MaxBytes)
            throw new StudioConflictException("conversation_full");
        project.StudioConversationJson = json;
        try { await db.SaveChangesAsync(token); return true; }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return false; }
    }

    public static StudioConversation Read(ProjectDocument project)
    {
        if (project.StudioConversationJson is not { } json) return new(1, []);
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new StudioConflictException("conversation_invalid");
        try
        {
            var result = JsonSerializer.Deserialize<StudioConversation>(json, JsonSerializerOptions.Web);
            if (result is not { SchemaVersion: 1, Turns.Count: <= MaxTurns } ||
                result.Turns.Any(turn => turn is null || turn.ClientTurnId == Guid.Empty || turn.Message is not { Length: > 0 and <= 2000 } ||
                    turn.Selections is not { Length: <= 8 } || turn.Events is not { Count: <= 8 } ||
                    turn.Selections.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 80) ||
                    turn.UploadId is { Length: > 80 or 0 } ||
                    turn.Events.Where((item, index) => item is null || item.Sequence != index + 1).Any()) ||
                result.Turns.Select(turn => turn.ClientTurnId).Distinct().Count() != result.Turns.Count)
                throw new StudioConflictException("conversation_invalid");
            return result;
        }
        catch (JsonException) { throw new StudioConflictException("conversation_invalid"); }
    }
}

public sealed class StudioConflictException(string code) : Exception(code);
public sealed class StudioNotFoundException() : Exception("not_found");
public sealed class StudioScopeViolationException() : InvalidOperationException("Studio data escaped its authenticated project scope.");
