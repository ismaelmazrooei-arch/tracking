using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using StackExchange.Redis;
using VisitorTracking.Api.Hubs;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public sealed class TrackingProjectionWorker(
    IServiceScopeFactory scopes, IHubContext<TrackingHub> hub, IConfiguration configuration,
    ILogger<TrackingProjectionWorker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Project = """
        local previous = redis.call('GET', KEYS[1])
        if previous and previous >= ARGV[1] then return 0 end
        redis.call('SET', KEYS[1], ARGV[1], 'EX', 28800)
        if ARGV[2] == 'ended' then
            redis.call('DEL', KEYS[2], KEYS[3], KEYS[4], KEYS[5])
            return 1
        end
        redis.call('SET', KEYS[3], ARGV[3], 'EX', 28800)
        redis.call('SET', KEYS[5], ARGV[2], 'EX', 28800)
        if ARGV[4] ~= '' then
            redis.call('SET', KEYS[2], ARGV[4], 'EX', 28800)
            redis.call('SET', KEYS[4], ARGV[5], 'EX', 28800)
        else
            redis.call('DEL', KEYS[2], KEYS[4])
        end
        return 1
        """;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        var nextRetention = DateTime.UtcNow;
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<TrackingRepository>();
                var retentionDays = configuration.GetValue<int>("Tracking:HistoryRetentionDays");
                if (retentionDays is > 0 and <= 3650 && DateTime.UtcNow >= nextRetention)
                {
                    await store.PurgeHistoryAsync(DateTime.UtcNow.AddDays(-retentionDays), stoppingToken);
                    nextRetention = DateTime.UtcNow.AddHours(1);
                }

                var entries = await store.PendingAsync(stoppingToken);
                if (entries.Count == 0) continue;
                var cache = scope.ServiceProvider.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
                foreach (var shift in entries)
                {
                    var stamp = shift.EndedAt ?? shift.LatestReceivedAt ?? shift.StartedAt;
                    var prefix = $"visitor:{shift.VisitorId}:";
                    var location = shift.LatestPoint is null ? "" : JsonSerializer.Serialize(TrackingRepository.ToLocation(shift, DateTime.UtcNow), Json);
                    await cache.ScriptEvaluateAsync(Project,
                        [prefix + "projection-version", prefix + "location", prefix + "shift", prefix + "lastseen", prefix + "status"],
                        [stamp.Ticks.ToString("D19", CultureInfo.InvariantCulture),
                            shift.EndedAt.HasValue ? "ended" : shift.LatestPoint is null ? "on-shift" : "tracking",
                            shift.Id.ToString(), location, shift.LatestReceivedAt?.ToString("O", CultureInfo.InvariantCulture) ?? ""])
                        .WaitAsync(stoppingToken);
                    await store.MarkProjectedAsync(shift.Id, stamp, stoppingToken);

                    // This is a refresh signal. The authenticated snapshot method returns the sensitive payload.
                    var audience = await store.SnapshotAudienceAsync(shift, stoppingToken);
                    if (audience.Count > 0)
                    {
                        var @event = shift.EndedAt.HasValue ? "ShiftEnded" : shift.LatestPoint is null ? "ShiftStarted" : "VisitorLocationUpdated";
                        await hub.Clients.Users(audience.Select(id => id.ToString()))
                            .SendAsync(@event, stoppingToken);
                    }
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Tracking projections are pending and will be retried.");
            }
        }
    }
}
