using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public sealed class SettingsService(SettingsRepository repository)
{
    public async Task<SettingsResponse> ReadAsync(CancellationToken ct) =>
        ToResponse(await repository.ReadAsync(ct));

    public async Task<SettingsResponse?> UpdateAsync(Guid actor, UpdateSettingsRequest request, CancellationToken ct)
    {
        var setting = await repository.GetForUpdateAsync(ct);
        if (setting.Revision != request.Revision) return null;
        if (setting.ShiftReminderMinutes == request.ShiftReminderMinutes &&
            setting.TrackingDisconnectedMinutes == request.TrackingDisconnectedMinutes)
            return ToResponse(setting);

        var audit = new SecurityAudit
        {
            ActorId = actor,
            TargetId = setting.Id,
            Action = "settings_updated",
            Detail = FormattableString.Invariant(
                $"shiftReminder:{setting.ShiftReminderMinutes}->{request.ShiftReminderMinutes}; trackingDisconnected:{setting.TrackingDisconnectedMinutes}->{request.TrackingDisconnectedMinutes}")
        };
        setting.ShiftReminderMinutes = request.ShiftReminderMinutes;
        setting.TrackingDisconnectedMinutes = request.TrackingDisconnectedMinutes;
        setting.Revision = Guid.NewGuid();
        return await repository.SaveAsync(audit, ct) ? ToResponse(setting) : null;
    }

    private static SettingsResponse ToResponse(SystemSetting setting) =>
        new(setting.ShiftReminderMinutes, setting.TrackingDisconnectedMinutes, setting.Revision);
}
