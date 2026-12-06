using Microsoft.EntityFrameworkCore;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public sealed class SettingsRepository(AppDbContext database)
{
    public Task<SystemSetting> ReadAsync(CancellationToken ct) =>
        database.SystemSettings.AsNoTracking().SingleAsync(s => s.Id == SystemSetting.NotificationPolicyId, ct);

    public Task<SystemSetting> GetForUpdateAsync(CancellationToken ct) =>
        database.SystemSettings.SingleAsync(s => s.Id == SystemSetting.NotificationPolicyId, ct);

    public async Task<bool> SaveAsync(SecurityAudit audit, CancellationToken ct)
    {
        database.SecurityAudits.Add(audit);
        try
        {
            await database.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }
}
