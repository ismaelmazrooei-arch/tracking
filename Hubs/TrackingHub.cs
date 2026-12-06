using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Repositories;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Hubs;

[Authorize]
public sealed class TrackingHub(TrackingService tracking) : Hub
{
    [Authorize(Policy = Permissions.TrackingSubmit)]
    public async Task SendLocation(double latitude, double longitude)
    {
        var result = await tracking.SubmitLegacyAsync(FieldScope.FromPrincipal(Context.User), latitude, longitude,
            Context.ConnectionAborted);
        EnsureAccepted(result);
    }

    [Authorize(Policy = Permissions.TrackingSubmit)]
    public async Task<TrackingResult> ReportLocation(LocationInput location)
    {
        var result = await tracking.SubmitAsync(FieldScope.FromPrincipal(Context.User), location, Context.ConnectionAborted);
        EnsureAccepted(result);
        return result;
    }

    [Authorize(Policy = Permissions.TrackingView)]
    public Task<IReadOnlyList<TrackedLocation>> GetTrackedLocations() =>
        tracking.SnapshotAsync(FieldScope.FromPrincipal(Context.User), Context.ConnectionAborted);

    private static void EnsureAccepted(TrackingResult result)
    {
        if (result.Status is not (TrackingStatus.Success or TrackingStatus.Duplicate))
            throw new HubException(result.Message ?? "Location submission was rejected.");
    }
}
