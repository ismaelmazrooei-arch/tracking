using System.ComponentModel.DataAnnotations;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.DTOs;

public sealed record NotificationInput(Guid RequestId, NotificationType Type,
    [Required, StringLength(120)] string Title, [Required, StringLength(1000)] string Message,
    Guid? UserId, Guid? TeamId, [StringLength(32)] string? Role);
public sealed record NotificationSummary(Guid Id, string Type, string Title, string Message, DateTime CreatedAt, DateTime? ReadAt);
public sealed record NotificationFeed(IReadOnlyList<NotificationSummary> Items, int UnreadCount, int TotalCount);
