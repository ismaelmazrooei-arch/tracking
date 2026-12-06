using Microsoft.EntityFrameworkCore.Storage;
using NetTopologySuite.Geometries;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public interface IZoneRepository
{
    Task<SecurityPage<ZoneSummary>> ListAsync(string? search, bool? active, string sort, int page, int size, CancellationToken ct);
    Task<(ZoneSummary Summary, Polygon? Boundary)?> ReadAsync(Guid id, CancellationToken ct);
    Task<SecurityPage<ZoneCustomer>> ListCustomersAsync(Guid id, int page, int size, CancellationToken ct);
    Task<List<Zone>> ReadBoundariesAsync(Guid? id, bool onlyActive, CancellationToken ct);
    Task<bool> ExistsAsync(Guid id, CancellationToken ct);
    Task<IDbContextTransaction> BeginWriteAsync(CancellationToken ct);
    Task<Zone?> FindAsync(Guid id, CancellationToken ct);
    Task<bool> CodeExistsAsync(string code, Guid? except, CancellationToken ct);
    Task<bool> OverlapsAsync(Polygon boundary, Guid? except, CancellationToken ct);
    Task<bool> HasCustomersAsync(Guid id, CancellationToken ct);
    Task<bool> HasAssignmentsAsync(Guid id, CancellationToken ct);
    Task ReassignCustomersAsync(Guid id, Polygon? previous, Polygon boundary, CancellationToken ct);
    void Add(Zone zone);
    void Delete(Zone zone);
    void AddAudit(SecurityAudit audit);
    Task SaveAsync(CancellationToken ct);
}
