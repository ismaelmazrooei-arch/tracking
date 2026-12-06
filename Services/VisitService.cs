using Microsoft.EntityFrameworkCore;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public sealed class VisitService(VisitRepository visits, TrackingRepository tracking, IRouteEstimator route,
    NotificationRepository notifications)
{
    public Task<CustomerVisitHistory?> CustomerHistoryAsync(
        FieldScope scope, Guid customerId, int page, int pageSize, CancellationToken ct) =>
        visits.CustomerHistoryAsync(scope, customerId, page, pageSize, ct);

    public async Task<VisitRouteSummary?> RouteAsync(FieldScope scope, Guid planId, CancellationToken ct)
    {
        var plan = await visits.Visible(scope).AsNoTracking().Include(p => p.Stops)
            .SingleOrDefaultAsync(p => p.Id == planId, ct);
        if (plan is null) return null;
        var planned = plan.Stops.OrderBy(s => s.Position).ToArray();
        var actual = plan.Stops.Where(s => s.CheckInLocation != null).OrderBy(s => s.StartedAt).ThenBy(s => s.Position);
        return new VisitRouteSummary(plan.Id, route.ApproximateDistanceMetres(planned.Select(s => s.PlannedLocation)),
            planned.Select(s => new VisitRoutePoint(s.PlannedLocation.Y, s.PlannedLocation.X, s.CustomerName)).ToArray(),
            actual.Select(s => new VisitRoutePoint(s.CheckInLocation!.Y, s.CheckInLocation.X, s.CustomerName)).ToArray());
    }

    public async Task<SecurityPage<VisitPlanSummary>> ListAsync(
        FieldScope scope, DateOnly from, DateOnly to, int page, int pageSize, CancellationToken ct)
    {
        var query = visits.Visible(scope).AsNoTracking().Where(p => p.Date >= from && p.Date <= to);
        var count = await query.CountAsync(ct);
        var plans = await query.OrderBy(p => p.Date).ThenBy(p => p.Id).Skip((page - 1) * pageSize)
            .Take(pageSize).Include(p => p.Visitor).Include(p => p.Stops).ToListAsync(ct);
        return new(plans.Select(ToPlan).ToArray(), count, page, pageSize);
    }

    public async Task<TrackingResult> SaveAsync(FieldScope scope, Guid? id, VisitPlanInput input, CancellationToken ct)
    {
        if (scope.Role == "Visitor") return new(TrackingStatus.Forbidden);
        if (input.VisitorId == Guid.Empty || input.Date == default || input.CustomerIds.Distinct().Count() != input.CustomerIds.Length)
            return new(TrackingStatus.Invalid, "Provide a visitor, a date and distinct customer IDs.");
        await using var tx = await tracking.BeginVisitorWriteAsync(input.VisitorId, ct);
        var visitor = await tracking.AccountAsync(input.VisitorId, ct);
        if (visitor?.Team is not { IsActive: true } team ||
            scope.Role == "Supervisor" && team.SupervisorId != scope.ActorId)
            return new(TrackingStatus.Missing, "The visitor is outside the managed roster.");
        var plan = id.HasValue
            ? await visits.Visible(scope).Include(p => p.Stops).SingleOrDefaultAsync(p => p.Id == id && p.VisitorId == input.VisitorId, ct)
            : new VisitPlan { VisitorId = visitor.Id };
        if (plan is null) return new(TrackingStatus.Missing);
        if (plan.Stops.Any(s => s.Status != VisitStatus.Pending))
            return new(TrackingStatus.Conflict, "A plan with recorded activity cannot be changed.");
        if (await visits.IsScheduledAsync(visitor.Id, input.Date, id, ct))
            return new(TrackingStatus.Conflict, "A plan already exists for this visitor and date.");
        var eligible = await visits.EligibleAsync(scope, visitor.Id, input.CustomerIds, ct);
        if (eligible.Count != input.CustomerIds.Length)
            return new(TrackingStatus.Invalid, "Each customer must be active and eligible for the visitor.");
        plan.Date = input.Date;
        plan.TeamId = team.Id;
        plan.SupervisorId = team.SupervisorId;
        plan.Stops.RemoveAll(stop => !eligible.ContainsKey(stop.CustomerId));
        var existing = plan.Stops.ToDictionary(stop => stop.CustomerId);
        for (var index = 0; index < input.CustomerIds.Length; index++)
        {
            var customer = eligible[input.CustomerIds[index]];
            if (!existing.TryGetValue(customer.Id, out var stop))
            {
                stop = new PlannedVisit { CustomerId = customer.Id };
                plan.Stops.Add(stop);
            }
            stop.CustomerName = customer.Name;
            stop.ZoneId = customer.ZoneId!.Value;
            stop.PlannedLocation = customer.Location!;
            stop.Position = index + 1;
        }
        if (!id.HasValue) visits.Add(plan);
        await visits.SaveAsync(ct);
        if (!id.HasValue)
            await notifications.QueueAsync([plan.VisitorId], null, plan.Id, NotificationType.NewVisitPlan,
                "برنامهٔ ویزیت جدید", "یک برنامهٔ ویزیت برای شما ثبت شد.", ct);
        await tx.CommitAsync(ct);
        return new(TrackingStatus.Success, Data: ToPlan(plan, visitor.FullName.Length == 0 ? visitor.Username : visitor.FullName));
    }

    public async Task<TrackingResult> ProgressAsync(
        FieldScope scope, Guid id, bool checkIn, VisitProgressInput input, CancellationToken ct)
    {
        if (scope.Role != "Visitor") return new(TrackingStatus.Forbidden);
        if (input.RequestId == Guid.Empty || !Wgs84.IsValidPosition(input.Longitude!.Value, input.Latitude!.Value) ||
            !double.IsFinite(input.Accuracy!.Value))
            return new(TrackingStatus.Invalid, "A request ID and valid GPS measurements are required.");
        await using var tx = await tracking.BeginVisitorWriteAsync(scope.ActorId, ct);
        var stop = await visits.Visible(scope).SelectMany(p => p.Stops)
            .Include(v => v.Plan).SingleOrDefaultAsync(v => v.Id == id, ct);
        if (stop is null) return new(TrackingStatus.Missing);
        if ((checkIn ? stop.CheckInRequestId : stop.CheckOutRequestId) == input.RequestId)
            return new(TrackingStatus.Success, Data: ToStop(stop));
        var now = TrackingService.ToMicrosecond(DateTime.UtcNow);
        if (input.Timestamp.UtcDateTime < now.AddMinutes(-2) || input.Timestamp.UtcDateTime > now.AddSeconds(30))
            return new(TrackingStatus.Invalid, "The position is outside the allowed time window.");
        if (!checkIn && input.Failed && string.IsNullOrWhiteSpace(input.Notes))
            return new(TrackingStatus.Invalid, "A failure reason is required.");
        var shift = await tracking.ActiveAsync(scope.ActorId, ct);
        if (shift is null || shift.TeamId != stop.Plan.TeamId || shift.SupervisorId != stop.Plan.SupervisorId ||
            input.Timestamp.UtcDateTime < shift.StartedAt)
            return new(TrackingStatus.Conflict, "An active shift for this plan is required.");
        if (checkIn && (stop.Status != VisitStatus.Pending || await visits.HasOpenVisitAsync(shift.Id, ct)) ||
            !checkIn && (stop.Status != VisitStatus.InProgress || stop.ShiftId != shift.Id))
            return new(TrackingStatus.Conflict, "The visit cannot move to the requested status.");
        var position = Wgs84.CreatePoint(input.Longitude.Value, input.Latitude.Value);
        if (checkIn)
        {
            var visitor = await tracking.AccountAsync(scope.ActorId, ct);
            var customer = await visits.ActiveCustomerAsync(stop.CustomerId, scope.ActorId, ct);
            if (visitor?.TeamId != shift.TeamId || visitor?.Team?.SupervisorId != shift.SupervisorId || customer?.Location is null)
                return new(TrackingStatus.Forbidden, "The customer or team is no longer eligible for this visitor.");
            var distance = await visits.DistanceAsync(customer.Location, position, ct);
            if (!distance.WithinRange)
                return new(TrackingStatus.Invalid, "Check-in requires a position within 100 metres of the customer.");
            stop.ShiftId = shift.Id;
            stop.StartedAt = now;
            stop.CheckInLocation = position;
            stop.CheckInAccuracy = input.Accuracy;
            stop.CheckInDistanceMetres = distance.Metres;
            stop.CheckInRequestId = input.RequestId;
            stop.Status = VisitStatus.InProgress;
        }
        else
        {
            var distance = await visits.DistanceAsync(stop.PlannedLocation, position, ct);
            stop.EndedAt = now >= stop.StartedAt ? now : stop.StartedAt;
            stop.CheckOutLocation = position;
            stop.CheckOutAccuracy = input.Accuracy;
            stop.CheckOutDistanceMetres = distance.Metres;
            stop.CheckOutRequestId = input.RequestId;
            stop.Notes = input.Notes?.Trim();
            stop.Status = input.Failed ? VisitStatus.Failed : VisitStatus.Completed;
        }
        tracking.Audit(scope.ActorId, id, checkIn ? "visit.checked-in" : "visit.checked-out");
        await visits.SaveAsync(ct);
        if (!checkIn && stop.Plan.SupervisorId is { } supervisorId)
            await notifications.QueueAsync([supervisorId], null, stop.Id, NotificationType.VisitCompleted,
                "نتیجهٔ ویزیت", "نتیجهٔ یکی از ویزیت‌های تیم ثبت شد.", ct);
        await tx.CommitAsync(ct);
        return new(TrackingStatus.Success, Data: ToStop(stop));
    }

    public async Task<TrackingResult> DisposeAsync(FieldScope scope, Guid id, VisitStatus status, CancellationToken ct)
    {
        if (scope.Role == "Visitor") return new(TrackingStatus.Forbidden);
        if (status is not (VisitStatus.Cancelled or VisitStatus.Skipped))
            return new(TrackingStatus.Invalid, "Choose Cancelled or Skipped.");
        var query = visits.Visible(scope).SelectMany(p => p.Stops).Where(v => v.Id == id);
        var owner = await query.Select(v => (Guid?)v.Plan.VisitorId).SingleOrDefaultAsync(ct);
        if (!owner.HasValue) return new(TrackingStatus.Missing);
        await using var tx = await tracking.BeginVisitorWriteAsync(owner.Value, ct);
        var stop = await query.SingleOrDefaultAsync(ct);
        if (stop is null) return new(TrackingStatus.Missing);
        if (stop.Status != VisitStatus.Pending && stop.Status != status)
            return new(TrackingStatus.Conflict, "Only pending visits can be cancelled or skipped.");
        stop.Status = status;
        await visits.SaveAsync(ct);
        await tx.CommitAsync(ct);
        return new(TrackingStatus.Success, Data: ToStop(stop));
    }

    private VisitPlanSummary ToPlan(VisitPlan plan) => ToPlan(plan,
        string.IsNullOrEmpty(plan.Visitor.FullName) ? plan.Visitor.Username : plan.Visitor.FullName);

    private VisitPlanSummary ToPlan(VisitPlan plan, string visitorName)
    {
        var stops = plan.Stops.OrderBy(s => s.Position).ToArray();
        return new(plan.Id, plan.VisitorId, visitorName, plan.Date,
            route.ApproximateDistanceMetres(stops.Select(s => s.PlannedLocation)), stops.Select(ToStop).ToArray());
    }

    private static VisitStopSummary ToStop(PlannedVisit v) => new(v.Id, v.CustomerId, v.CustomerName, v.Status.ToString(),
        v.PlannedLocation.Y, v.PlannedLocation.X, v.StartedAt, v.EndedAt, v.CheckInDistanceMetres, v.CheckOutDistanceMetres,
        v.Notes, v.CheckInLocation?.Y, v.CheckInLocation?.X);
}
