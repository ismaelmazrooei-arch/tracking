using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.Models;

public enum NotificationType { General, Assignment, NewVisitPlan, ZoneChanged, ShiftReminder, TrackingDisconnected, VisitCompleted, SystemAlert }

public sealed class Notification
{
    public Guid Id { get; set; }
    public Guid RecipientId { get; set; }
    public User Recipient { get; set; } = null!;
    public Guid? SenderId { get; set; }
    public Guid DeduplicationKey { get; set; }
    public NotificationType Type { get; set; }
    [MaxLength(120)]
    public string Title { get; set; } = "";
    [MaxLength(1000)]
    public string Message { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTime? SignalAttemptedAt { get; set; }
}
