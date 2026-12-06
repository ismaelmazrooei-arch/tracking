using System.ComponentModel.DataAnnotations;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public sealed class TrackingService(TrackingRepository repository, VisitRepository visits)
{
    public Task<IReadOnlyList<TrackedLocation>> SnapshotAsync(FieldScope scope, CancellationToken ct) =>
        repository.SnapshotAsync(scope, ct);

    public Task<SecurityPage<ShiftSummary>> ShiftsAsync(FieldScope scope, Guid? visitor, bool? active, int page, int size, CancellationToken ct) =>
        repository.ShiftsAsync(scope, visitor, active, page, size, ct);

    public Task<IReadOnlyList<LocationSample>?> HistoryAsync(FieldScope scope, Guid shiftId, CancellationToken ct) =>
        repository.HistoryAsync(scope, shiftId, ct);

    public async Task<TrackingResult> SetShiftAsync(FieldScope scope, bool start, CancellationToken ct)
    {
        if (scope.Role != "Visitor") return new(TrackingStatus.Forbidden);
        await using var tx = await repository.BeginVisitorWriteAsync(scope.ActorId, ct);
        var account = await repository.AccountAsync(scope.ActorId, ct);
        if (account is null) return new(TrackingStatus.Forbidden);
        var shift = await repository.ActiveAsync(scope.ActorId, ct);
        var now = ToMicrosecond(DateTime.UtcNow);
        if (start)
        {
            if (shift is not null) return new(TrackingStatus.Conflict, "A work shift is already active.");
            if (account.Team is { IsActive: false }) return new(TrackingStatus.Conflict, "The visitor's team is inactive.");
            shift = new WorkShift
            {
                VisitorId = account.Id, TeamId = account.TeamId,
                SupervisorId = account.Team?.SupervisorId, StartedAt = now
            };
            repository.Add(shift);
        }
        else
        {
            if (shift is null) return new(TrackingStatus.Missing, "No active shift exists.");
            if (await visits.HasOpenVisitAsync(shift.Id, ct))
                return new(TrackingStatus.Conflict, "Finish the open visit before ending the work shift.");
            var lastChange = shift.LatestReceivedAt ?? shift.StartedAt;
            shift.EndedAt = now > lastChange ? now : lastChange.AddTicks(10);
        }
        repository.Audit(account.Id, shift.Id, start ? "shift.started" : "shift.ended");
        await repository.SaveAsync(ct);
        await tx.CommitAsync(ct);
        return new(TrackingStatus.Success, Data: new ShiftSummary(shift.Id, account.Id,
            string.IsNullOrEmpty(account.FullName) ? account.Username : account.FullName, shift.StartedAt, shift.EndedAt));
    }

    public Task<TrackingResult> SubmitAsync(FieldScope scope, LocationInput input, CancellationToken ct)
    {
        var validations = new List<ValidationResult>();
        if (!Validator.TryValidateObject(input, new ValidationContext(input), validations, true))
            return Task.FromResult(new TrackingResult(TrackingStatus.Invalid, "Invalid GPS payload."));
        return RecordAsync(scope, input.Latitude!.Value, input.Longitude!.Value, input, ct);
    }

    public Task<TrackingResult> SubmitLegacyAsync(FieldScope scope, double latitude, double longitude, CancellationToken ct) =>
        RecordAsync(scope, latitude, longitude, null, ct);

    private async Task<TrackingResult> RecordAsync(
        FieldScope scope, double latitude, double longitude, LocationInput? input, CancellationToken ct)
    {
        if (scope.Role != "Visitor") return new(TrackingStatus.Forbidden);
        if (!Wgs84.IsValidPosition(longitude, latitude) || input is not null && !Finite(input))
            return new(TrackingStatus.Invalid, "Invalid GPS coordinates or measurements.");

        await using var tx = await repository.BeginVisitorWriteAsync(scope.ActorId, ct);
        var now = ToMicrosecond(DateTime.UtcNow);
        var observed = ToMicrosecond(input?.Timestamp?.UtcDateTime ?? now);
        if (observed < now.AddMinutes(-2) || observed > now.AddSeconds(30))
            return new(TrackingStatus.Invalid, "The GPS timestamp is outside the allowed window.");
        var shift = await repository.ActiveAsync(scope.ActorId, ct);
        var account = await repository.AccountAsync(scope.ActorId, ct);
        if (shift is null || account is null || account.TeamId != shift.TeamId ||
            account.Team?.SupervisorId != shift.SupervisorId || account.Team is { IsActive: false })
            return new(TrackingStatus.Conflict, "Start a work shift under the current team before sending locations.");
        if (observed < shift.StartedAt)
            return new(TrackingStatus.Invalid, "The position predates the active shift.");

        var sameDevice = input is not null && shift.LatestDeviceId == input.DeviceId;
        if (sameDevice && shift.LatestSequence == input!.SequenceNumber && shift.LatestObservedAt == observed)
            return new(TrackingStatus.Duplicate);
        if (shift.LatestObservedAt >= observed || sameDevice && shift.LatestSequence >= input!.SequenceNumber)
            return new(TrackingStatus.Conflict, "The position is older than the accepted location.");

        var point = Wgs84.CreatePoint(longitude, latitude);
        shift.LatestPoint = point;
        shift.LatestObservedAt = observed;
        shift.LatestReceivedAt = shift.LatestReceivedAt >= now ? shift.LatestReceivedAt.Value.AddTicks(10) : now;
        shift.LatestDeviceId = input?.DeviceId;
        shift.LatestSequence = input?.SequenceNumber;
        shift.LatestAccuracy = input?.Accuracy;
        shift.LatestSpeed = input?.Speed;
        shift.LatestHeading = input?.Heading;
        shift.LatestAltitude = input?.Altitude;
        shift.LatestBattery = input?.BatteryLevel;
        var bucketSize = TimeSpan.FromMinutes(5).Ticks;
        var bucket = new DateTime(observed.Ticks - observed.Ticks % bucketSize, DateTimeKind.Utc);
        if (!await repository.BucketExistsAsync(shift.Id, bucket, ct))
        {
            repository.Add(new VisitorLocation
            {
                ShiftId = shift.Id, BucketStart = bucket, ObservedAt = observed, ReceivedAt = now, Location = point,
                Accuracy = input?.Accuracy, Speed = input?.Speed, Heading = input?.Heading,
                Altitude = input?.Altitude, BatteryLevel = input?.BatteryLevel
            });
        }
        await repository.SaveAsync(ct);
        await tx.CommitAsync(ct);
        return new(TrackingStatus.Success, Data: TrackingRepository.ToLocation(shift, now));
    }

    private static bool Finite(LocationInput input) =>
        new[] { input.Accuracy, input.Speed, input.Heading, input.Altitude, input.BatteryLevel }
            .All(value => value is null || double.IsFinite(value.Value));
    internal static DateTime ToMicrosecond(DateTime date) => new(date.Ticks - date.Ticks % 10, DateTimeKind.Utc);
}
