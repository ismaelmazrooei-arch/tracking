using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NetTopologySuite.Geometries;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public sealed class ZoneRepository(AppDbContext database, FieldVisibility visibility) : IZoneRepository
{
    private IQueryable<Zone> VisibleZones => visibility.Zones(database.Zones, visibility.Current);
    private IQueryable<Customer> VisibleCustomers => visibility.Customers(database.Customers, visibility.Current);
    public async Task<SecurityPage<ZoneSummary>> ListAsync(
        string? search, bool? active, string sort, int page, int size, CancellationToken ct)
    {
        var query = VisibleZones.AsNoTracking();
        var customers = VisibleCustomers;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var escaped = search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            var pattern = $"%{escaped}%";
            query = query.Where(z => EF.Functions.ILike(z.Name, pattern) || EF.Functions.ILike(z.Code, pattern));
        }
        if (active.HasValue)
            query = query.Where(z => z.IsActive == active.Value);

        var total = await query.CountAsync(ct);
        var ordered = sort switch
        {
            "name" => query.OrderBy(z => z.Name).ThenBy(z => z.Code),
            "-name" => query.OrderByDescending(z => z.Name).ThenBy(z => z.Code),
            "-code" => query.OrderByDescending(z => z.Code),
            _ => query.OrderBy(z => z.Code)
        };
        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(z => new ZoneSummary(z.Id, z.Name, z.Code, z.Color, z.IsActive,
                z.Boundary == null ? null : z.Boundary.Area, customers.Count(c => c.ZoneId == z.Id))).ToListAsync(ct);
        return new(items, total, page, size);
    }

    public async Task<(ZoneSummary Summary, Polygon? Boundary)?> ReadAsync(Guid id, CancellationToken ct)
    {
        var customers = VisibleCustomers;
        var row = await VisibleZones.AsNoTracking().Where(z => z.Id == id)
            .Select(z => new
            {
                Summary = new ZoneSummary(z.Id, z.Name, z.Code, z.Color, z.IsActive,
                    z.Boundary == null ? null : z.Boundary.Area, customers.Count(c => c.ZoneId == z.Id)),
                z.Boundary
            }).SingleOrDefaultAsync(ct);
        return row is null ? null : (row.Summary, row.Boundary);
    }

    public async Task<SecurityPage<ZoneCustomer>> ListCustomersAsync(Guid id, int page, int size, CancellationToken ct)
    {
        var query = VisibleCustomers.AsNoTracking().Where(c => c.ZoneId == id);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(c => c.Name).ThenBy(c => c.Id).Skip((page - 1) * size).Take(size)
            .Select(c => new { c.Id, c.Name, c.Location }).ToListAsync(ct);
        var items = rows.Select(c => new ZoneCustomer(c.Id, c.Name,
            c.Location is { IsEmpty: false } ? c.Location.Y : null,
            c.Location is { IsEmpty: false } ? c.Location.X : null)).ToList();
        return new(items, total, page, size);
    }

    public Task<List<Zone>> ReadBoundariesAsync(Guid? id, bool onlyActive, CancellationToken ct) =>
        VisibleZones.AsNoTracking().Where(z => z.Boundary != null && (!id.HasValue || z.Id == id) &&
            (!onlyActive || z.IsActive))
            .OrderBy(z => z.Code).ToListAsync(ct);

    public Task<bool> ExistsAsync(Guid id, CancellationToken ct) =>
        VisibleZones.AnyAsync(z => z.Id == id, ct);

    public async Task<IDbContextTransaction> BeginWriteAsync(CancellationToken ct)
    {
        var transaction = await database.Database.BeginTransactionAsync(ct);
        try
        {
            // These locks serialize zone topology changes and customer reassignment across API instances.
            await database.Database.ExecuteSqlRawAsync("""LOCK TABLE "Zones", "Customers" IN SHARE ROW EXCLUSIVE MODE""", ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public Task<Zone?> FindAsync(Guid id, CancellationToken ct) =>
        database.Zones.SingleOrDefaultAsync(z => z.Id == id, ct);

    public Task<bool> CodeExistsAsync(string code, Guid? except, CancellationToken ct) =>
        database.Zones.AnyAsync(z => z.Id != except && z.Code == code, ct);

    public Task<bool> OverlapsAsync(Polygon boundary, Guid? except, CancellationToken ct) =>
        database.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT 1 FROM "Zones" z CROSS JOIN (SELECT ST_GeomFromText({boundary.AsText()}, 4326) AS g) candidate
                WHERE z."Id" IS DISTINCT FROM {except}::uuid
                  AND z."Boundary"::geometry && candidate.g
                  AND ST_Relate(z."Boundary"::geometry, candidate.g, '2********')
            ) AS "Value"
            """).SingleAsync(ct);

    public Task<bool> HasCustomersAsync(Guid id, CancellationToken ct) =>
        database.Customers.AnyAsync(c => c.ZoneId == id, ct);

    public async Task<bool> HasAssignmentsAsync(Guid id, CancellationToken ct) =>
        await database.TeamZones.AnyAsync(a => a.ZoneId == id, ct) ||
        await database.VisitorZones.AnyAsync(a => a.ZoneId == id, ct);

    public Task ReassignCustomersAsync(Guid id, Polygon? previous, Polygon boundary, CancellationToken ct) =>
        database.Database.ExecuteSqlInterpolatedAsync($"""
            WITH affected AS (
                SELECT c."Id", find_customer_zone(c."Location"::geometry) AS zone_id
                FROM "Customers" c
                WHERE c."DeletedAt" IS NULL AND (c."ZoneId" = {id}
                   OR ST_Covers(ST_GeomFromText({boundary.AsText()}, 4326), c."Location"::geometry)
                   OR ST_Covers(ST_GeomFromText({previous?.AsText()}, 4326), c."Location"::geometry))
            )
            UPDATE "Customers" c SET "ZoneId" = affected.zone_id,
                "AssignedVisitorId" = CASE WHEN visitor_can_serve_zone(c."AssignedVisitorId", affected.zone_id)
                    THEN c."AssignedVisitorId" ELSE NULL END
            FROM affected
            WHERE c."Id" = affected."Id" AND (c."ZoneId" IS DISTINCT FROM affected.zone_id
                OR (c."AssignedVisitorId" IS NOT NULL AND NOT visitor_can_serve_zone(c."AssignedVisitorId", affected.zone_id)))
            """, ct);

    public void Add(Zone zone) => database.Zones.Add(zone);

    public void Delete(Zone zone) => database.Zones.Remove(zone);

    public void AddAudit(SecurityAudit audit) => database.SecurityAudits.Add(audit);

    public Task SaveAsync(CancellationToken ct) => database.SaveChangesAsync(ct);
}
