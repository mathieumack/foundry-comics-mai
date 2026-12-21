using Dapr.Client;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Telemetry;
using Microsoft.AspNetCore.Mvc;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
public sealed class PanelGenerationNotificationsController(
    DaprClient daprClient,
    ILogger<PanelGenerationNotificationsController> logger) : ControllerBase
{
    private const string SignalRBindingName = "signalr";

    [HttpPost(PanelGenerationNotifications.Started)]
    public async Task<IActionResult> Started(
        PanelGenerationStarted notification,
        CancellationToken cancellationToken)
    {
        if (!IsValid(notification.OwnerId, notification.BoardId, notification.PanelNumber))
        {
            return BadRequest();
        }

        await SendToUserAsync(
            notification.OwnerId,
            nameof(PanelGenerationStarted),
            new { notification.OwnerId, notification.BoardId, notification.PanelNumber },
            notification.BoardId,
            notification.PanelNumber,
            notification.TraceParent,
            cancellationToken);
        return Ok();
    }

    [HttpPost(PanelGenerationNotifications.Completed)]
    public async Task<IActionResult> Completed(
        PanelGenerationCompleted notification,
        CancellationToken cancellationToken)
    {
        if (!IsValid(notification.OwnerId, notification.BoardId, notification.PanelNumber))
        {
            return BadRequest();
        }

        await SendToUserAsync(
            notification.OwnerId,
            nameof(PanelGenerationCompleted),
            new { notification.OwnerId, notification.BoardId, notification.PanelNumber },
            notification.BoardId,
            notification.PanelNumber,
            notification.TraceParent,
            cancellationToken);
        return Ok();
    }

    private static bool IsValid(string ownerId, string boardId, int panelNumber) =>
        !string.IsNullOrWhiteSpace(ownerId) &&
        Guid.TryParse(boardId, out _) &&
        panelNumber > 0;

    private async Task SendToUserAsync(
        string ownerId,
        string target,
        object notification,
        string boardId,
        int panelNumber,
        string? traceParent,
        CancellationToken cancellationToken)
    {
        using var activity = OperationTelemetry.StartConsumerActivity(target, traceParent);
        using var scope = logger.BeginScope("GenerationId:{GenerationId} PanelNumber:{PanelNumber}",
            OperationTelemetry.Id(boardId), panelNumber);
        var message = new
        {
            Target = target,
            Arguments = new[] { notification }
        };

        await OperationTelemetry.TrackAsync(logger, target, "DeliverSignalR", "Notification",
            () => daprClient.InvokeBindingAsync(
            SignalRBindingName,
            "create",
            message,
            new Dictionary<string, string> { ["user"] = ownerId },
            cancellationToken), cancellationToken);
    }
}
