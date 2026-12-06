using Microsoft.EntityFrameworkCore;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public sealed class NotificationRepository(AppDbContext database, FieldVisibility visibility, SettingsRepository settings)
{
    public async Task<NotificationFeed> ReadAsync(Guid user, bool unreadOnly, int page, int size, CancellationToken ct)
    {
        var feed = database.Notifications.AsNoTracking().Where(n => n.RecipientId == user);
        var unread = await feed.CountAsync(n => n.ReadAt == null, ct);
        if (unreadOnly) feed = feed.Where(n => n.ReadAt == null);
        var count = unreadOnly ? unread : await feed.CountAsync(ct);
        var rows = await feed.OrderByDescending(n => n.CreatedAt).ThenBy(n => n.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new(rows.Select(n => new NotificationSummary(n.Id, n.Type.ToString(), n.Title, n.Message, n.CreatedAt, n.ReadAt)).ToArray(), unread, count);
    }

    public async Task<bool> MarkReadAsync(Guid user, Guid? id, CancellationToken ct)
    {
        var query = database.Notifications.Where(n => n.RecipientId == user);
        if (id.HasValue) query = query.Where(n => n.Id == id);
        var now = DateTime.UtcNow;
        var affected = await query.Where(n => n.ReadAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.ReadAt, now), ct);
        return !id.HasValue || affected != 0 || await query.AnyAsync(ct);
    }

    public Task<Guid[]> RecipientsAsync(FieldScope scope, NotificationInput input, CancellationToken ct)
    {
        var recipients = scope.Role == "Supervisor" ? visibility.Visitors(scope) : database.Users.AsQueryable();
        recipients = recipients.Where(u => u.IsActive);
        if (input.UserId.HasValue) recipients = recipients.Where(u => u.Id == input.UserId);
        if (input.TeamId.HasValue) recipients = recipients.Where(u => u.TeamId == input.TeamId && u.Team!.IsActive);
        if (input.Role is not null) recipients = recipients.Where(u => u.Role == input.Role);
        return recipients.Select(u => u.Id).ToArrayAsync(ct);
    }

    public Task<int> QueueAsync(Guid[] users, Guid? sender, Guid key, NotificationType type, string title,
        string message, CancellationToken ct) =>
        database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Notifications" ("Id", "RecipientId", "SenderId", "DeduplicationKey", "Type", "Title", "Message", "CreatedAt")
            SELECT gen_random_uuid(), u."Id", {sender}, {key}, {type.ToString()}, {title}, {message}, CURRENT_TIMESTAMP
            FROM "Users" u WHERE u."IsActive" AND u."Id" = ANY({users})
            ON CONFLICT ("RecipientId", "DeduplicationKey") DO NOTHING
            """, ct);

    public Task<List<Notification>> PendingAsync(CancellationToken ct) =>
        database.Notifications.AsNoTracking().Where(n => n.SignalAttemptedAt == null)
            .OrderBy(n => n.CreatedAt).ThenBy(n => n.Id).Take(100).ToListAsync(ct);

    public async Task QueueOperationalAlertsAsync(CancellationToken ct)
    {
        if (!database.Database.IsRelational()) return;
        var policy = await settings.ReadAsync(ct);
        var reminderWindow = TimeSpan.FromMinutes(policy.ShiftReminderMinutes);
        var staleWindow = TimeSpan.FromMinutes(policy.TrackingDisconnectedMinutes);
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Notifications" ("Id", "RecipientId", "DeduplicationKey", "Type", "Title", "Message", "CreatedAt")
            SELECT gen_random_uuid(), u."Id", s."Id", 'ShiftReminder', 'یادآوری شیفت',
                   'زمان شروع شیفت برنامه‌ریزی‌شده نزدیک است.', CURRENT_TIMESTAMP
            FROM "ShiftSchedules" s
            JOIN "Users" u ON u."Id" = s."VisitorId" AND u."IsActive" AND u."Role" = 'Visitor'
            WHERE s."CancelledAt" IS NULL AND s."StartsAt" BETWEEN CURRENT_TIMESTAMP AND CURRENT_TIMESTAMP + {reminderWindow}
              AND NOT EXISTS (SELECT 1 FROM "WorkShifts" w WHERE w."VisitorId" = u."Id" AND w."EndedAt" IS NULL)
            ON CONFLICT ("RecipientId", "DeduplicationKey") DO NOTHING
            """, ct);
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Notifications" ("Id", "RecipientId", "DeduplicationKey", "Type", "Title", "Message", "CreatedAt")
            SELECT gen_random_uuid(), owner."Id", s."Id", 'TrackingDisconnected', 'قطع رهگیری',
                   'موقعیت یکی از ویزیتورهای تیم در بازهٔ تعیین‌شده به‌روز نشده است.', CURRENT_TIMESTAMP
            FROM "WorkShifts" s
            JOIN "Teams" t ON t."Id" = s."TeamId" AND t."IsActive" AND t."SupervisorId" = s."SupervisorId"
            JOIN "Users" owner ON owner."Id" = t."SupervisorId" AND owner."IsActive" AND owner."Role" = 'Supervisor'
            JOIN "Users" visitor ON visitor."Id" = s."VisitorId" AND visitor."TeamId" = t."Id" AND visitor."IsActive"
            WHERE s."EndedAt" IS NULL AND s."LatestReceivedAt" < CURRENT_TIMESTAMP - {staleWindow}
            ON CONFLICT ("RecipientId", "DeduplicationKey") DO NOTHING
            """, ct);
    }

    public Task MarkSignalledAsync(Guid[] ids, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return database.Notifications.Where(n => ids.Contains(n.Id) && n.SignalAttemptedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.SignalAttemptedAt, now), ct);
    }
}
