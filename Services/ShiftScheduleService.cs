using Microsoft.EntityFrameworkCore;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public sealed class ShiftScheduleService(AppDbContext database, FieldVisibility visibility, TrackingRepository tracking)
{
    private IQueryable<ShiftSchedule> Visible(FieldScope scope)
    {
        var roster = visibility.Visitors(scope);
        return database.ShiftSchedules.Where(s => s.CancelledAt == null && roster.Any(u => u.Id == s.VisitorId));
    }

    public async Task<SecurityPage<ShiftScheduleSummary>> ListAsync(FieldScope scope, DateTime from, DateTime to,
        int page, int pageSize, CancellationToken ct)
    {
        var query = Visible(scope).AsNoTracking().Where(s => s.EndsAt > from && s.StartsAt < to);
        var count = await query.CountAsync(ct);
        var items = await query.OrderBy(s => s.StartsAt).ThenBy(s => s.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(s => new ShiftScheduleSummary(s.Id, s.VisitorId,
                s.Visitor.FullName == "" ? s.Visitor.Username : s.Visitor.FullName, s.StartsAt, s.EndsAt)).ToListAsync(ct);
        return new(items, count, page, pageSize);
    }

    public async Task<TrackingResult> SaveAsync(FieldScope scope, Guid? id, ShiftScheduleInput input, CancellationToken ct)
    {
        if (scope.Role == "Visitor") return new(TrackingStatus.Forbidden);
        var start = TrackingService.ToMicrosecond(input.StartsAt.UtcDateTime);
        var end = TrackingService.ToMicrosecond(input.EndsAt.UtcDateTime);
        if (input.VisitorId == Guid.Empty || start <= DateTime.UtcNow || end <= start || end - start > TimeSpan.FromDays(1))
            return new(TrackingStatus.Invalid, "Schedule a future shift of at most 24 hours.");
        await using var tx = await tracking.BeginVisitorWriteAsync(input.VisitorId, ct);
        var visitor = await visibility.Visitors(scope).SingleOrDefaultAsync(u => u.Id == input.VisitorId && u.IsActive, ct);
        if (visitor is null) return new(TrackingStatus.Missing);
        var schedule = id.HasValue ? await Visible(scope)
            .SingleOrDefaultAsync(s => s.Id == id && s.VisitorId == input.VisitorId, ct) : new ShiftSchedule { VisitorId = visitor.Id };
        if (schedule is null) return new(TrackingStatus.Missing);
        if (id.HasValue && schedule.StartsAt <= DateTime.UtcNow)
            return new(TrackingStatus.Conflict, "The scheduled shift has already started.");
        if (await database.ShiftSchedules.AnyAsync(s => s.CancelledAt == null && s.VisitorId == visitor.Id && s.Id != id &&
            s.StartsAt < end && s.EndsAt > start, ct))
            return new(TrackingStatus.Conflict, "The visitor already has a schedule during those hours.");
        schedule.StartsAt = start;
        schedule.EndsAt = end;
        if (!id.HasValue) database.ShiftSchedules.Add(schedule);
        tracking.Audit(scope.ActorId, schedule.Id, id.HasValue ? "shift.schedule_updated" : "shift.schedule_created");
        await database.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(TrackingStatus.Success, Data: new ShiftScheduleSummary(schedule.Id, visitor.Id,
            string.IsNullOrEmpty(visitor.FullName) ? visitor.Username : visitor.FullName, start, end));
    }

    public async Task<TrackingResult> CancelAsync(FieldScope scope, Guid id, CancellationToken ct)
    {
        if (scope.Role == "Visitor") return new(TrackingStatus.Forbidden);
        var query = Visible(scope).Where(s => s.Id == id);
        var owner = await query.Select(s => (Guid?)s.VisitorId).SingleOrDefaultAsync(ct);
        if (!owner.HasValue) return new(TrackingStatus.Missing);
        await using var tx = await tracking.BeginVisitorWriteAsync(owner.Value, ct);
        var schedule = await query.SingleOrDefaultAsync(ct);
        if (schedule is null) return new(TrackingStatus.Missing);
        if (schedule.StartsAt <= DateTime.UtcNow) return new(TrackingStatus.Conflict, "The scheduled shift has already started.");
        schedule.CancelledAt = DateTime.UtcNow;
        tracking.Audit(scope.ActorId, schedule.Id, "shift.schedule_cancelled");
        await database.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(TrackingStatus.Success);
    }
}
