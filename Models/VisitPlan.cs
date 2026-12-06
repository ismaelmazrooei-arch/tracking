using System.ComponentModel.DataAnnotations;
using NetTopologySuite.Geometries;

namespace VisitorTracking.Api.Models;

public enum VisitStatus { Pending, InProgress, Completed, Failed, Cancelled, Skipped }

public sealed class VisitPlan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VisitorId { get; set; }
    public User Visitor { get; set; } = null!;
    public Guid TeamId { get; set; }
    public Guid? SupervisorId { get; set; }
    public DateOnly Date { get; set; }
    public List<PlannedVisit> Stops { get; set; } = [];
}

public sealed class PlannedVisit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PlanId { get; set; }
    public VisitPlan Plan { get; set; } = null!;
    public Guid CustomerId { get; set; }
    [MaxLength(200)]
    public string CustomerName { get; set; } = "";
    public Guid ZoneId { get; set; }
    public Point PlannedLocation { get; set; } = null!;
    public int Position { get; set; }
    public VisitStatus Status { get; set; }
    public Guid? ShiftId { get; set; }
    public WorkShift? Shift { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public Point? CheckInLocation { get; set; }
    public Point? CheckOutLocation { get; set; }
    public double? CheckInDistanceMetres { get; set; }
    public double? CheckOutDistanceMetres { get; set; }
    public double? CheckInAccuracy { get; set; }
    public double? CheckOutAccuracy { get; set; }
    public Guid? CheckInRequestId { get; set; }
    public Guid? CheckOutRequestId { get; set; }
    [MaxLength(1000)]
    public string? Notes { get; set; }
}
