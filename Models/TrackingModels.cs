using System.ComponentModel.DataAnnotations;
using NetTopologySuite.Geometries;

namespace VisitorTracking.Api.Models;

public sealed class WorkShift
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VisitorId { get; set; }
    public User Visitor { get; set; } = null!;
    public Guid? TeamId { get; set; }
    public Guid? SupervisorId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public Point? LatestPoint { get; set; }
    public DateTime? LatestObservedAt { get; set; }
    public DateTime? LatestReceivedAt { get; set; }
    public double? LatestAccuracy { get; set; }
    public double? LatestSpeed { get; set; }
    public double? LatestHeading { get; set; }
    public double? LatestAltitude { get; set; }
    public double? LatestBattery { get; set; }
    [MaxLength(100)]
    public string? LatestDeviceId { get; set; }
    public long? LatestSequence { get; set; }
    public DateTime? ProjectedAt { get; set; }
}

public sealed class VisitorLocation
{
    public Guid ShiftId { get; set; }
    public WorkShift Shift { get; set; } = null!;
    public DateTime BucketStart { get; set; }
    public DateTime ObservedAt { get; set; }
    public DateTime ReceivedAt { get; set; }
    public Point Location { get; set; } = null!;
    public double? Accuracy { get; set; }
    public double? Speed { get; set; }
    public double? Heading { get; set; }
    public double? Altitude { get; set; }
    public double? BatteryLevel { get; set; }
}

public sealed class ShiftSchedule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VisitorId { get; set; }
    public User Visitor { get; set; } = null!;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public DateTime? CancelledAt { get; set; }
}
