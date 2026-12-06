using Microsoft.AspNetCore.SignalR;
using VisitorTracking.Api.Hubs;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public sealed class NotificationSignalWorker(IServiceScopeFactory scopes, IHubContext<NotificationHub> hub,
    IHubContext<TrackingHub> legacyHub,
    ILogger<NotificationSignalWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        var refreshAlertsAt = DateTime.UtcNow;
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<NotificationRepository>();
                if (DateTime.UtcNow >= refreshAlertsAt)
                {
                    await store.QueueOperationalAlertsAsync(stoppingToken);
                    refreshAlertsAt = DateTime.UtcNow.AddMinutes(1);
                }
                var pending = await store.PendingAsync(stoppingToken);
                if (pending.Count == 0) continue;
                var recipients = pending.Select(n => n.RecipientId.ToString()).Distinct().ToArray();
                await Task.WhenAll(
                    hub.Clients.Users(recipients).SendAsync("NotificationsChanged", stoppingToken),
                    legacyHub.Clients.Users(recipients).SendAsync("NotificationsChanged", stoppingToken));
                await store.MarkSignalledAsync(pending.Select(n => n.Id).ToArray(), stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Pending notification refresh signals will be retried.");
            }
        }
    }
}
