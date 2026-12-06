using System.ComponentModel.DataAnnotations;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.DTOs;

public sealed record VisitPlanInput(Guid VisitorId, DateOnly Date, [Required, MinLength(1), MaxLength(100)] Guid[] CustomerIds);
public sealed record VisitProgressInput(Guid RequestId, [Required, Range(-90, 90)] double? Latitude,
    [Required, Range(-180, 180)] double? Longitude, [Required, Range(0, 100)] double? Accuracy,
    DateTimeOffset Timestamp, bool Failed, [StringLength(1000)] string? Notes);
public sealed record VisitStopSummary(Guid Id, Guid CustomerId, string CustomerName, string Status,
    double Latitude, double Longitude, DateTime? StartedAt, DateTime? EndedAt, double? CheckInDistanceMetres,
    double? CheckOutDistanceMetres, string? Notes, double? CheckInLatitude, double? CheckInLongitude);
public sealed record VisitPlanSummary(Guid Id, Guid VisitorId, string VisitorName, DateOnly Date,
    double ApproximateDistanceMetres, IReadOnlyList<VisitStopSummary> Stops);
public sealed record VisitRoutePoint(double Latitude, double Longitude, string Label);
public sealed record VisitRouteSummary(Guid PlanId, double ApproximateDistanceMetres,
    IReadOnlyList<VisitRoutePoint> Planned, IReadOnlyList<VisitRoutePoint> Actual);
public sealed record VisitDisposition(VisitStatus Status);
public sealed record CustomerVisitSummary(Guid Id, string VisitorName, string Status, DateTime StartedAt, DateTime? EndedAt);
public sealed record CustomerVisitHistory(DateTime? LastVisitedAt, SecurityPage<CustomerVisitSummary> Visits);
