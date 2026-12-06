using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Infrastructure;
using VisitorTracking.Api.Repositories;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
[Route(ApiResponse.RoutePrefix + "/notifications")]
[ResponseCache(NoStore = true)]
public sealed class NotificationsController(NotificationRepository notifications, FieldVisibility visibility) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = Permissions.NotificationsView)]
    public async Task<IActionResult> Read(CancellationToken ct, [FromQuery] bool unread = false,
        [FromQuery, Range(1, 100000)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 20) =>
        Ok(await notifications.ReadAsync(visibility.Current.ActorId, unread, page, pageSize, ct));

    [HttpPut("{id:guid}/read")]
    [Authorize(Policy = Permissions.NotificationsView)]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct) =>
        await notifications.MarkReadAsync(visibility.Current.ActorId, id, ct) ? NoContent() : NotFound();

    [HttpPut("read-all")]
    [Authorize(Policy = Permissions.NotificationsView)]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        await notifications.MarkReadAsync(visibility.Current.ActorId, null, ct);
        return NoContent();
    }

    [HttpPost]
    [Authorize(Policy = Permissions.NotificationsSend)]
    public async Task<IActionResult> Send(NotificationInput input, CancellationToken ct)
    {
        var scope = visibility.Current;
        if (scope.Role == "Visitor" || scope.Role == "Supervisor" && input.Role is not null) return Forbid();
        var targets = (input.UserId.HasValue ? 1 : 0) + (input.TeamId.HasValue ? 1 : 0) + (input.Role is null ? 0 : 1);
        if (targets != 1 || input.RequestId == Guid.Empty || !Enum.IsDefined(input.Type) ||
            input.Role is not null && !Permissions.Roles.Contains(input.Role))
            return BadRequest(new ProblemDetails { Title = "Supply a request ID, notification type and one valid audience." });
        var recipients = await notifications.RecipientsAsync(scope, input, ct);
        if (recipients.Length == 0) return NotFound();
        var count = await notifications.QueueAsync(recipients, scope.ActorId, input.RequestId, input.Type,
            input.Title.Trim(), input.Message.Trim(), ct);
        return Ok(new { createdCount = count });
    }
}
