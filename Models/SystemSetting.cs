namespace VisitorTracking.Api.Models;

public sealed class SystemSetting
{
    public static readonly Guid NotificationPolicyId = new("6344ab53-e4c0-4bdb-b946-90e7b5ca390f");

    public Guid Id { get; set; }
    public int ShiftReminderMinutes { get; set; } = 15;
    public int TrackingDisconnectedMinutes { get; set; } = 5;
    public Guid Revision { get; set; }
}
