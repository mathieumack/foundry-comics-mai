using System.Text.Json;

namespace MaiImageGenerator.Web.Models;

public sealed record StudioCapabilities(bool ComicsOnly, bool CanSeeImages);
public sealed record StudioConversation(int SchemaVersion, IReadOnlyList<StudioConversationTurn> Turns);
public sealed record StudioConversationTurn(
    Guid ClientTurnId, string Message, string[] Selections, bool InitialPreparationConsent,
    DateTimeOffset StartedAt, DateTimeOffset Deadline, IReadOnlyList<StudioConversationEvent> Events,
    bool Terminal, bool PreparationConsent, Guid? PreparationStageId = null, string? UploadId = null,
    bool BookPreparationConsent = false, Guid? BookKickoffRequestId = null);
public sealed record StudioConversationEvent(int Sequence, string Type, JsonElement Data);
public sealed record StudioTurnRequest(Guid ClientTurnId, string Message, string[] Selections, bool InitialPreparationConsent,
    string? UploadId = null);
public sealed record StudioBookRecoveryRequest(Guid CommandId, string RequestId, string Action, bool Confirmed);
