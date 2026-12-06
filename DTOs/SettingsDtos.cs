using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.DTOs;

public sealed record UpdateSettingsRequest(
    [Range(1, 120)] int ShiftReminderMinutes,
    [Range(1, 120)] int TrackingDisconnectedMinutes,
    [Required] Guid? Revision);

public sealed record SettingsResponse(int ShiftReminderMinutes, int TrackingDisconnectedMinutes, Guid Revision);
