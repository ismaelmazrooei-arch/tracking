using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;
using VisitorTracking.Api.Data;

namespace VisitorTracking.Api.Infrastructure;

public sealed class PostgresHealthCheck(AppDbContext database) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!await database.Database.CanConnectAsync(cancellationToken))
            return HealthCheckResult.Unhealthy("PostgreSQL connection failed.");
        if (!database.Database.IsRelational())
            return HealthCheckResult.Healthy();

        var pending = await database.Database.GetPendingMigrationsAsync(cancellationToken);
        if (pending.Any())
            return HealthCheckResult.Unhealthy("PostgreSQL schema migrations are pending.");
        var postgis = await database.Database.SqlQueryRaw<string>("SELECT PostGIS_Lib_Version() AS \"Value\"")
            .SingleAsync(cancellationToken);
        return string.IsNullOrEmpty(postgis)
            ? HealthCheckResult.Unhealthy("PostGIS is unavailable.") : HealthCheckResult.Healthy();
    }
}

public sealed class ValkeyHealthCheck(IServiceProvider services) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var connection = services.GetRequiredService<IConnectionMultiplexer>();
        await connection.GetDatabase().PingAsync().WaitAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}
