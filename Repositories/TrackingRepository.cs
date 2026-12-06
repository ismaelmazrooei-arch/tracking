using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Repositories;

public sealed class TrackingRepository(AppDbContext database, FieldVisibility visibility)
{
    public async Task<IDbContextTransaction> BeginVisitorWriteAsync(Guid visitorId, CancellationToken ct)
    {
        var transaction = await database.Database.BeginTransactionAsync(ct);
        try
        {
            await database.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({visitorId.ToString("D")}, 0))", ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public Task<User?> AccountAsync(Guid id, CancellationToken ct) =>
        database.Users.AsNoTracking().Include(u => u.Team)
            .SingleOrDefaultAsync(u => u.Id == id && u.IsActive && u.Role == "Visitor", ct);

    public Task<WorkShift?> ActiveAsync(Guid id, CancellationToken ct) =>
        database.WorkShifts.SingleOrDefaultAsync(s => s.VisitorId == id && s.EndedAt == null, ct);

    public IQueryable<WorkShift> Visible(FieldScope scope)
    {
        var query = database.WorkShifts.AsNoTracking();
        return scope.Role switch
        {
            "Visitor" => query.Where(s => s.VisitorId == scope.ActorId),
            "Supervisor" => query.Where(s => s.SupervisorId == scope.ActorId && s.TeamId != null &&
                database.Teams.Any(t => t.Id == s.TeamId && t.IsActive && t.SupervisorId == scope.ActorId)),
            _ => query
        };
    }

    public async Task<IReadOnlyList<TrackedLocation>> SnapshotAsync(FieldScope scope, CancellationToken ct)
    {
        var visitors = visibility.Visitors(scope);
        var zones = visibility.Zones(database.Zones.AsNoTracking(), scope).Where(z => z.IsActive && z.Boundary != null);
        var shifts = await Visible(scope).Where(s => s.EndedAt == null && s.LatestPoint != null &&
                visitors.Any(u => u.Id == s.VisitorId && u.IsActive && u.TeamId == s.TeamId &&
                    (u.TeamId == null || u.Team!.IsActive)))
            .Include(s => s.Visitor).ThenInclude(u => u.Team).ThenInclude(t => t!.Supervisor)
            .Select(s => new
            {
                Shift = s,
                Zone = zones.Where(z => z.Boundary!.Covers(s.LatestPoint!)).OrderBy(z => z.Code).Select(z => z.Name).FirstOrDefault()
            }).ToListAsync(ct);
        return shifts.Select(s => ToLocation(s.Shift, DateTime.UtcNow) with { ZoneName = s.Zone }).ToList();
    }

    public async Task<SecurityPage<ShiftSummary>> ShiftsAsync(
        FieldScope scope, Guid? visitor, bool? active, int page, int size, CancellationToken ct)
    {
        var query = Visible(scope);
        if (visitor.HasValue) query = query.Where(s => s.VisitorId == visitor);
        if (active.HasValue) query = query.Where(s => (s.EndedAt == null) == active);
        var count = await query.CountAsync(ct);
        var items = await query.OrderByDescending(s => s.StartedAt).ThenBy(s => s.Id).Skip((page - 1) * size).Take(size)
            .Select(s => new ShiftSummary(s.Id, s.VisitorId, s.Visitor.FullName == "" ? s.Visitor.Username : s.Visitor.FullName,
                s.StartedAt, s.EndedAt)).ToListAsync(ct);
        return new(items, count, page, size);
    }

    public async Task<IReadOnlyList<LocationSample>?> HistoryAsync(FieldScope scope, Guid shiftId, CancellationToken ct)
    {
        if (!await Visible(scope).AnyAsync(s => s.Id == shiftId, ct))
            return null;
        var rows = await database.VisitorLocations.AsNoTracking().Where(p => p.ShiftId == shiftId)
            .OrderByDescending(p => p.BucketStart).Take(1000).ToListAsync(ct);
        return rows.AsEnumerable().Reverse().Select(p => new LocationSample(p.Location.Y, p.Location.X, p.ObservedAt, p.Accuracy))
            .ToArray();
    }

    public Task<bool> BucketExistsAsync(Guid id, DateTime bucket, CancellationToken ct) =>
        database.VisitorLocations.AnyAsync(p => p.ShiftId == id && p.BucketStart == bucket, ct);

    public Task<List<WorkShift>> PendingAsync(CancellationToken ct) =>
        database.WorkShifts.AsNoTracking().Where(s => s.ProjectedAt == null ||
                (s.EndedAt ?? s.LatestReceivedAt ?? s.StartedAt) > s.ProjectedAt)
            .OrderBy(s => s.EndedAt ?? s.LatestReceivedAt ?? s.StartedAt).Take(100).ToListAsync(ct);

    public Task<List<Guid>> SnapshotAudienceAsync(WorkShift shift, CancellationToken ct)
    {
        var defaults = Permissions.Roles.Where(role => Permissions.IsAllowedByDefault(role, Permissions.TrackingView)).ToArray();
        return database.Users.AsNoTracking().Where(u => u.IsActive &&
            (u.Role != "Visitor" || u.Id == shift.VisitorId) &&
            (u.Role != "Supervisor" || u.Id == shift.SupervisorId && database.Teams.Any(t =>
                t.Id == shift.TeamId && t.SupervisorId == u.Id && t.IsActive)) &&
            (database.RolePermissions.Any(p => p.Role == u.Role && p.Permission == Permissions.TrackingView && p.Allowed) ||
             defaults.Contains(u.Role) && !database.RolePermissions.Any(p =>
                 p.Role == u.Role && p.Permission == Permissions.TrackingView && !p.Allowed)))
            .Select(u => u.Id).ToListAsync(ct);
    }

    public Task MarkProjectedAsync(Guid id, DateTime stamp, CancellationToken ct) =>
        database.WorkShifts.Where(s => s.Id == id && (s.ProjectedAt == null || s.ProjectedAt < stamp))
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.ProjectedAt, stamp), ct);

    public async Task PurgeHistoryAsync(DateTime before, CancellationToken ct)
    {
        await database.VisitorLocations.Where(s => s.ObservedAt < before).ExecuteDeleteAsync(ct);
        await database.WorkShifts.Where(s => s.EndedAt < before && s.LatestPoint != null)
            .ExecuteUpdateAsync(change => change.SetProperty(s => s.LatestPoint, (NetTopologySuite.Geometries.Point?)null)
                .SetProperty(s => s.LatestDeviceId, (string?)null), ct);
    }

    public void Add(WorkShift shift) => database.WorkShifts.Add(shift);
    public void Add(VisitorLocation sample) => database.VisitorLocations.Add(sample);
    public void Audit(Guid visitor, Guid shift, string action) =>
        database.SecurityAudits.Add(new SecurityAudit { ActorId = visitor, TargetId = shift, Action = action });
    public Task SaveAsync(CancellationToken ct) => database.SaveChangesAsync(ct);

    public static TrackedLocation ToLocation(WorkShift shift, DateTime now) =>
        new(shift.VisitorId, shift.LatestPoint!.Y, shift.LatestPoint.X, shift.LatestObservedAt!.Value, shift.Id,
            shift.LatestReceivedAt, shift.LatestReceivedAt >= now.AddMinutes(-2),
            shift.LatestAccuracy, shift.LatestSpeed, shift.LatestHeading, shift.LatestBattery,
            shift.Visitor?.FullName, shift.Visitor?.Team?.Name, shift.Visitor?.Team?.Supervisor?.FullName);
}
