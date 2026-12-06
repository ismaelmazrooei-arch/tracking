using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.DTOs;

public sealed class LocationInput
{
    [Required, Range(-90, 90)]
    public double? Latitude { get; init; }
    [Required, Range(-180, 180)]
    public double? Longitude { get; init; }
    [Required, Range(0, 100)]
    public double? Accuracy { get; init; }
    [Range(0, 150)]
    public double? Speed { get; init; }
    [Range(0, 360)]
    public double? Heading { get; init; }
    [Range(-12000, 20000)]
    public double? Altitude { get; init; }
    [Range(0, 100)]
    public double? BatteryLevel { get; init; }
    [Required, StringLength(100)]
    public string? DeviceId { get; init; }
    [Required]
    public DateTimeOffset? Timestamp { get; init; }
    [Required, Range(typeof(long), "0", "9007199254740991")]
    public long? SequenceNumber { get; init; }
}

public sealed record ShiftSummary(Guid Id, Guid VisitorId, string VisitorName, DateTime StartedAt, DateTime? EndedAt);
public sealed record ShiftScheduleInput(Guid VisitorId, DateTimeOffset StartsAt, DateTimeOffset EndsAt);
public sealed record ShiftScheduleSummary(Guid Id, Guid VisitorId, string VisitorName, DateTime StartsAt, DateTime EndsAt);

public sealed record TrackedLocation(Guid VisitorId, double Latitude, double Longitude, DateTime RecordedAt,
    Guid? ShiftId = null, DateTime? ReceivedAt = null, bool IsOnline = false, double? Accuracy = null, double? Speed = null,
    double? Heading = null, double? BatteryLevel = null, string? VisitorName = null, string? TeamName = null,
    string? SupervisorName = null, string? ZoneName = null);

public sealed record LocationSample(double Latitude, double Longitude, DateTime RecordedAt, double? Accuracy);

public enum TrackingStatus { Success, Duplicate, Invalid, Missing, Conflict, Forbidden }
public sealed record TrackingResult(TrackingStatus Status, string? Message = null, object? Data = null);
