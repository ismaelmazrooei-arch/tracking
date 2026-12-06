using Microsoft.EntityFrameworkCore;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public sealed record ReportFilter(DateOnly? From, DateOnly? To, Guid? TeamId, Guid? VisitorId, Guid? SupervisorId,
    Guid? ZoneId, Guid? CustomerId, VisitStatus? Status);
public sealed record VisitReportRow(Guid Id, DateOnly Date, Guid VisitorId, string VisitorName, Guid TeamId,
    Guid? SupervisorId, Guid ZoneId, Guid CustomerId, string CustomerName, string Status, DateTime? StartedAt,
    DateTime? EndedAt, double? CheckInDistanceMetres, string? Notes);
public sealed record ReportGroup(string Key, int Planned, int Completed, int Failed, double? AverageMinutes)
{
    public double CompletionPercent => Planned == 0 ? 0 : 100d * Completed / Planned;
}

public sealed record ZoneCoverage(string Name, int Customers);
public sealed record CustomerVisitReportRow(Guid Id, string Name, Guid? ZoneId, int CompletedVisits, DateTime? LastVisitAt,
    double? Latitude, double? Longitude);
public sealed record DashboardSummary(int Visitors, int Online, int Offline, int ActiveShifts, int Customers, int Zones,
    ReportGroup Today, IReadOnlyList<ReportGroup> Daily, IReadOnlyList<ReportGroup> Teams,
    IReadOnlyList<ReportGroup> VisitorPerformance, IReadOnlyList<ReportGroup> SupervisorPerformance,
    IReadOnlyList<ReportGroup> ZonePerformance, IReadOnlyList<ZoneCoverage> Coverage, IReadOnlyList<NotificationSummary> Recent);

public sealed class ReportRepository(AppDbContext database, FieldVisibility visibility, VisitRepository visits,
    TrackingRepository tracking, NotificationRepository notifications)
{
    private IQueryable<PlannedVisit> Filtered(FieldScope scope, ReportFilter filter)
    {
        var plans = visits.Visible(scope).AsNoTracking().Where(p => p.Date >= filter.From && p.Date <= filter.To);
        if (filter.TeamId.HasValue) plans = plans.Where(p => p.TeamId == filter.TeamId);
        if (filter.VisitorId.HasValue) plans = plans.Where(p => p.VisitorId == filter.VisitorId);
        if (filter.SupervisorId.HasValue) plans = plans.Where(p => p.SupervisorId == filter.SupervisorId);
        var stops = plans.SelectMany(p => p.Stops);
        if (filter.ZoneId.HasValue) stops = stops.Where(v => v.ZoneId == filter.ZoneId);
        if (filter.CustomerId.HasValue) stops = stops.Where(v => v.CustomerId == filter.CustomerId);
        if (filter.Status.HasValue) stops = stops.Where(v => v.Status == filter.Status);
        return stops;
    }

    public async Task<SecurityPage<VisitReportRow>> VisitRowsAsync(
        FieldScope scope, ReportFilter filter, int page, int pageSize, CancellationToken ct)
    {
        var query = Filtered(scope, filter);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(v => v.Plan.Date).ThenBy(v => v.PlanId).ThenBy(v => v.Position)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(v => new VisitReportRow(v.Id, v.Plan.Date, v.Plan.VisitorId,
                v.Plan.Visitor.FullName == "" ? v.Plan.Visitor.Username : v.Plan.Visitor.FullName,
                v.Plan.TeamId, v.Plan.SupervisorId, v.ZoneId, v.CustomerId, v.CustomerName, v.Status.ToString(),
                v.StartedAt, v.EndedAt, v.CheckInDistanceMetres, v.Notes)).ToListAsync(ct);
        return new(rows, total, page, pageSize);
    }

    public async Task<SecurityPage<CustomerVisitReportRow>> CustomerRowsAsync(FieldScope scope, ReportFilter filter,
        bool? visited, int page, int pageSize, CancellationToken ct)
    {
        var completed = Filtered(scope, filter with { Status = VisitStatus.Completed });
        var customers = visibility.Customers(database.Customers.AsNoTracking(), scope).Where(c => c.IsActive);
        if (filter.CustomerId.HasValue) customers = customers.Where(c => c.Id == filter.CustomerId);
        if (filter.ZoneId.HasValue) customers = customers.Where(c => c.ZoneId == filter.ZoneId);
        if (filter.VisitorId.HasValue) customers = customers.Where(c => c.AssignedVisitorId == filter.VisitorId);
        if (filter.TeamId.HasValue) customers = customers.Where(c => c.AssignedVisitor != null && c.AssignedVisitor.TeamId == filter.TeamId);
        if (filter.SupervisorId.HasValue) customers = customers.Where(c => c.AssignedVisitor != null &&
            c.AssignedVisitor.Team != null && c.AssignedVisitor.Team.SupervisorId == filter.SupervisorId);
        if (visited.HasValue) customers = customers.Where(c => completed.Any(v => v.CustomerId == c.Id) == visited);
        var count = await customers.CountAsync(ct);
        var rows = await customers.OrderBy(c => c.Name).ThenBy(c => c.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(c => new
            {
                c.Id, c.Name, c.ZoneId, c.Location,
                Completed = completed.Count(v => v.CustomerId == c.Id),
                Last = completed.Where(v => v.CustomerId == c.Id).Max(v => v.EndedAt)
            }).ToListAsync(ct);
        return new(rows.Select(c => new CustomerVisitReportRow(c.Id, c.Name, c.ZoneId, c.Completed, c.Last,
            c.Location?.Y, c.Location?.X)).ToArray(), count, page, pageSize);
    }

    public async Task<DashboardSummary> DashboardAsync(FieldScope scope, DateOnly today, bool includeNotifications, CancellationToken ct)
    {
        var roster = visibility.Visitors(scope).Where(v => v.IsActive);
        var count = await roster.CountAsync(ct);
        var onShift = tracking.Visible(scope).Where(s => s.EndedAt == null &&
            roster.Any(v => v.Id == s.VisitorId && v.TeamId == s.TeamId && (v.TeamId == null || v.Team!.IsActive)));
        var active = await onShift.CountAsync(ct);
        var now = DateTime.UtcNow.AddMinutes(-2);
        var online = await onShift.CountAsync(s => s.LatestReceivedAt >= now, ct);
        var customers = visibility.Customers(database.Customers.AsNoTracking(), scope).Where(c => c.IsActive);
        var customerCount = await customers.CountAsync(ct);
        var zones = visibility.Zones(database.Zones.AsNoTracking(), scope).Where(z => z.IsActive);
        var zoneCount = await zones.CountAsync(ct);
        var coverage = await customers.GroupBy(c => new { c.ZoneId, Name = c.Zone == null ? "" : c.Zone.Name })
            .Select(g => new ZoneCoverage(g.Key.Name, g.Count())).Take(100).ToListAsync(ct);
        var start = today.DayNumber < 6 ? DateOnly.MinValue : today.AddDays(-6);
        var rows = Filtered(scope, new(start, today, null, null, null, null, null, null));
        var daily = await Summarize(rows.GroupBy(v => v.Plan.Date), 7, ct);
        var days = Enumerable.Range(0, today.DayNumber - start.DayNumber + 1)
            .Select(start.AddDays).Select(date =>
            {
                var name = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                return daily.SingleOrDefault(group => group.Key == date)?.WithName(name) ?? new(name, 0, 0, 0, null);
            }).ToArray();
        var teams = await Named(rows.GroupBy(v => v.Plan.TeamId),
            visibility.Teams(scope).Select(t => new ReportName { Id = t.Id, Name = t.Name }), ct);
        var visitors = await Named(rows.GroupBy(v => v.Plan.VisitorId), visibility.Visitors(scope)
            .Select(u => new ReportName { Id = u.Id, Name = u.FullName == "" ? u.Username : u.FullName }), ct);
        var supervisors = await Named(rows.Where(v => v.Plan.SupervisorId != null).GroupBy(v => v.Plan.SupervisorId!.Value),
            visibility.Supervisors(scope).Select(u => new ReportName { Id = u.Id, Name = u.FullName == "" ? u.Username : u.FullName }), ct);
        var zoneBuckets = await Named(rows.GroupBy(v => v.ZoneId), zones.Select(z => new ReportName { Id = z.Id, Name = z.Name }), ct);
        var recent = includeNotifications ? (await notifications.ReadAsync(scope.ActorId, false, 1, 5, ct)).Items : [];
        return new(count, online, count - online, active, customerCount, zoneCount,
            days[^1], days, teams, visitors, supervisors, zoneBuckets, coverage, recent);
    }

    private static async Task<ReportGroup[]> Named(IQueryable<IGrouping<Guid, PlannedVisit>> groups,
        IQueryable<ReportName> names, CancellationToken ct)
    {
        var counts = await Summarize(groups, 50, ct);
        var ids = counts.Select(count => count.Key).ToArray();
        var labels = await names.Where(name => ids.Contains(name.Id)).ToDictionaryAsync(name => name.Id, name => name.Name, ct);
        return counts.Select(count => count.WithName(labels.GetValueOrDefault(count.Key) ?? "")).ToArray();
    }

    private static async Task<List<Aggregate<TKey>>> Summarize<TKey>(IQueryable<IGrouping<TKey, PlannedVisit>> groups,
        int limit, CancellationToken ct)
    {
        var rows = await groups.Select(g => new
        {
            g.Key,
            Planned = g.Count(v => v.Status != VisitStatus.Cancelled),
            Completed = g.Count(v => v.Status == VisitStatus.Completed),
            Failed = g.Count(v => v.Status == VisitStatus.Failed),
            Duration = g.Average(v => v.EndedAt.HasValue && v.StartedAt.HasValue
                ? (v.EndedAt.Value - v.StartedAt.Value).TotalMinutes : (double?)null)
        }).OrderByDescending(g => g.Planned).ThenBy(g => g.Key).Take(limit).ToListAsync(ct);
        return rows.Select(g => new Aggregate<TKey>(g.Key, g.Planned, g.Completed, g.Failed, g.Duration)).ToList();
    }

    private sealed record Aggregate<TKey>(TKey Key, int Planned, int Completed, int Failed, double? Duration)
    {
        public ReportGroup WithName(string name) => new(name, Planned, Completed, Failed, Duration);
    }

    private sealed class ReportName
    {
        public Guid Id { get; init; }
        public required string Name { get; init; }
    }
}
