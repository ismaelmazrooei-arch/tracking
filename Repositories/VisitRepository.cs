using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public sealed class VisitRepository(AppDbContext database, FieldVisibility visibility)
{
    public IQueryable<VisitPlan> Visible(FieldScope scope)
    {
        var plans = database.VisitPlans;
        return scope.Role switch
        {
            "Visitor" => plans.Where(p => p.VisitorId == scope.ActorId),
            "Supervisor" => plans.Where(p => p.SupervisorId == scope.ActorId &&
                database.Teams.Any(t => t.Id == p.TeamId && t.IsActive && t.SupervisorId == scope.ActorId)),
            _ => plans
        };
    }

    public async Task<CustomerVisitHistory?> CustomerHistoryAsync(
        FieldScope scope, Guid customerId, int page, int pageSize, CancellationToken ct)
    {
        var visits = Visible(scope).AsNoTracking().SelectMany(plan => plan.Stops)
            .Where(visit => visit.CustomerId == customerId && visit.StartedAt != null);
        var result = await visibility.Customers(database.Customers.AsNoTracking(), scope)
            .Where(customer => customer.Id == customerId)
            .Select(customer => new
            {
                LastVisitedAt = visits.Max(visit => visit.StartedAt),
                Count = visits.Count(),
                Items = visits.OrderByDescending(visit => visit.StartedAt).ThenByDescending(visit => visit.Id)
                    .Skip((page - 1) * pageSize).Take(pageSize)
                    .Select(visit => new
                    {
                        visit.Id,
                        VisitorName = visit.Plan.Visitor.FullName == "" ? visit.Plan.Visitor.Username : visit.Plan.Visitor.FullName,
                        visit.Status,
                        visit.StartedAt,
                        visit.EndedAt
                    }).ToList()
            }).SingleOrDefaultAsync(ct);

        return result is null ? null : new(result.LastVisitedAt, new(
            result.Items.Select(visit => new CustomerVisitSummary(
                visit.Id, visit.VisitorName, visit.Status.ToString(), visit.StartedAt!.Value, visit.EndedAt)).ToList(),
            result.Count, page, pageSize));
    }

    public async Task<Dictionary<Guid, Customer>> EligibleAsync(FieldScope scope, Guid visitorId, Guid[] ids, CancellationToken ct) =>
        await visibility.Customers(database.Customers.AsNoTracking(), scope)
            .Where(c => ids.Contains(c.Id) && c.IsActive && c.Location != null &&
                (!c.AssignedVisitorId.HasValue || c.AssignedVisitorId == visitorId) &&
                AppDbContext.VisitorCanServeZone(visitorId, c.ZoneId))
            .ToDictionaryAsync(c => c.Id, ct);

    public Task<Customer?> ActiveCustomerAsync(Guid id, Guid visitor, CancellationToken ct) =>
        database.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.IsActive && c.Location != null &&
            (!c.AssignedVisitorId.HasValue || c.AssignedVisitorId == visitor) &&
            AppDbContext.VisitorCanServeZone(visitor, c.ZoneId), ct);

    public Task<bool> IsScheduledAsync(Guid visitor, DateOnly date, Guid? except, CancellationToken ct) =>
        database.VisitPlans.AnyAsync(p => p.VisitorId == visitor && p.Date == date && p.Id != except, ct);

    public Task<bool> HasOpenVisitAsync(Guid shift, CancellationToken ct) =>
        database.PlannedVisits.AnyAsync(v => v.ShiftId == shift && v.Status == VisitStatus.InProgress, ct);

    public Task<VisitDistance> DistanceAsync(Point customer, Point position, CancellationToken ct) =>
        database.Database.SqlQuery<VisitDistance>($"""
            SELECT ST_DWithin(a, b, 100) AS "WithinRange", ST_Distance(a, b) AS "Metres"
            FROM (VALUES (ST_SetSRID(ST_MakePoint({customer.X}, {customer.Y}), 4326)::geography,
                          ST_SetSRID(ST_MakePoint({position.X}, {position.Y}), 4326)::geography)) AS gps(a, b)
            """).SingleAsync(ct);

    public void Add(VisitPlan plan) => database.VisitPlans.Add(plan);
    public Task SaveAsync(CancellationToken ct) => database.SaveChangesAsync(ct);
}

public sealed record VisitDistance(bool WithinRange, double Metres);
