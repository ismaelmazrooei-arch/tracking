using StackExchange.Redis;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;

namespace VisitorTracking.Api.Hubs;

[Authorize(Roles = "Admin,Supervisor")]
public class TrackingHub : Hub
{
    private readonly IConnectionMultiplexer _redis;

    public TrackingHub(IConnectionMultiplexer redis)
    {
        _redis = redis;
    }

    public async Task SendLocation(double latitude, double longitude)
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userId, out var visitorId))
            throw new HubException("Authenticated user identifier is missing.");
        var db = _redis.GetDatabase();
        
        // ذخیره موقعیت در Valkey با کلید userId
        var locationData = $"{latitude},{longitude},{DateTime.UtcNow}";
        await db.StringSetAsync($"visitor:{visitorId}:location", locationData, TimeSpan.FromHours(8));
    }
}
