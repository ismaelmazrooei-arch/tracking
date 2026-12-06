using System.Text.RegularExpressions;
using NetTopologySuite.Geometries;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public sealed partial class ZoneService(IZoneRepository repository)
{
    public Task<SecurityPage<ZoneSummary>> ListAsync(
        string? search, bool? active, string sort, int page, int size, CancellationToken ct) =>
        repository.ListAsync(search, active, sort, page, size, ct);

    public async Task<ZoneDetail?> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await repository.ReadAsync(id, ct);
        return row is { } zone ? new(zone.Summary, Wgs84.ToGeoJson(zone.Boundary)) : null;
    }

    public async Task<SecurityPage<ZoneCustomer>?> GetCustomersAsync(Guid id, int page, int size, CancellationToken ct) =>
        await repository.ExistsAsync(id, ct) ? await repository.ListCustomersAsync(id, page, size, ct) : null;

    public async Task<ZoneFeatureCollection> ExportAsync(Guid? id, bool onlyActive, CancellationToken ct)
    {
        var zones = await repository.ReadBoundariesAsync(id, onlyActive, ct);
        return new("FeatureCollection", zones
            .Select(z => new ZoneFeature("Feature", new(z.Name, z.Code, z.Color, z.IsActive), Wgs84.ToGeoJson(z.Boundary)))
            .ToArray());
    }

    public async Task<ZoneWriteResult> SaveAsync(ZoneInput input, Guid? id, Guid actor, CancellationToken ct)
    {
        if (!TryDraft(input, out var draft))
            return InvalidDraft();

        await using var transaction = await repository.BeginWriteAsync(ct);
        var zone = id.HasValue ? await repository.FindAsync(id.Value, ct) : new Zone();
        if (zone is null)
            return new(ZoneWriteStatus.Missing, "Zone not found.");

        var conflict = await CheckConflictAsync(draft, id, ct);
        if (conflict is not null)
            return conflict;

        var previous = zone.Boundary;
        Update(zone, draft);
        if (!id.HasValue)
            repository.Add(zone);

        Audit(actor, zone, id.HasValue ? "zone.updated" : "zone.created");
        await repository.SaveAsync(ct);
        await repository.ReassignCustomersAsync(zone.Id, previous, draft.Boundary, ct);
        var result = await GetAsync(zone.Id, ct);
        await transaction.CommitAsync(ct);
        return new(ZoneWriteStatus.Success, Zone: result);
    }

    public async Task<ZoneWriteResult> ImportAsync(ZoneFeatureCollection collection, Guid actor, CancellationToken ct)
    {
        if (collection is not { Type: "FeatureCollection", Features.Length: > 0 and <= 100 })
            return new(ZoneWriteStatus.Invalid, "Supply a GeoJSON FeatureCollection with 1 to 100 polygon features.");
        var drafts = new List<ZoneDraft>(collection.Features.Length);
        foreach (var feature in collection.Features)
        {
            if (feature is not { Type: "Feature", Properties: { } properties } ||
                !TryDraft(new(properties.Name ?? "", properties.Code ?? "", properties.Color ?? "#3498db",
                    properties.IsActive ?? true, feature.Geometry), out var draft))
                return InvalidDraft();
            drafts.Add(draft);
        }

        await using var transaction = await repository.BeginWriteAsync(ct);
        foreach (var draft in drafts)
        {
            var conflict = await CheckConflictAsync(draft, null, ct);
            if (conflict is not null)
                return conflict;

            var zone = new Zone();
            Update(zone, draft);
            repository.Add(zone);
            Audit(actor, zone, "zone.imported");
            await repository.SaveAsync(ct);
            await repository.ReassignCustomersAsync(zone.Id, null, draft.Boundary, ct);
        }
        await transaction.CommitAsync(ct);
        return new(ZoneWriteStatus.Success, Imported: drafts.Count);
    }

    public async Task<ZoneWriteResult> DeleteAsync(Guid id, Guid actor, CancellationToken ct)
    {
        await using var transaction = await repository.BeginWriteAsync(ct);
        var zone = await repository.FindAsync(id, ct);
        if (zone is null)
            return new(ZoneWriteStatus.Missing, "Zone not found.");
        if (await repository.HasCustomersAsync(id, ct))
            return new(ZoneWriteStatus.Conflict, "Deactivate the zone or reassign its customers before deleting it.");
        if (await repository.HasAssignmentsAsync(id, ct))
            return new(ZoneWriteStatus.Conflict, "Remove the team's zone assignments before deleting this zone.");

        repository.Delete(zone);
        Audit(actor, zone, "zone.deleted");
        await repository.SaveAsync(ct);
        await transaction.CommitAsync(ct);
        return new(ZoneWriteStatus.Success);
    }

    private async Task<ZoneWriteResult?> CheckConflictAsync(ZoneDraft draft, Guid? id, CancellationToken ct)
    {
        if (await repository.CodeExistsAsync(draft.Code, id, ct))
            return new(ZoneWriteStatus.Conflict, $"Zone code {draft.Code} already exists.");
        if (await repository.OverlapsAsync(draft.Boundary, id, ct))
            return new(ZoneWriteStatus.Conflict, $"Zone {draft.Code} overlaps an existing zone.");
        return null;
    }

    private void Audit(Guid actor, Zone zone, string action) =>
        repository.AddAudit(new SecurityAudit { ActorId = actor, TargetId = zone.Id, Action = action, Detail = zone.Code });

    private static ZoneWriteResult InvalidDraft() => new(ZoneWriteStatus.Invalid,
        "Each zone needs a name, a unique code, a hex color and a valid closed WGS84 polygon.");

    private static bool TryDraft(ZoneInput input, out ZoneDraft draft)
    {
        draft = null!;
        var code = input.Code.Trim().ToUpperInvariant();
        var name = input.Name.Trim();
        if (name.Length is 0 or > 100 || !CodePattern().IsMatch(code) || !ColorPattern().IsMatch(input.Color) ||
            input.IsActive is null || !Wgs84.TryPolygon(input.Boundary, out var boundary))
            return false;
        draft = new(name, code, input.Color, input.IsActive.Value, boundary);
        return true;
    }

    private static void Update(Zone zone, ZoneDraft draft)
    {
        zone.Name = draft.Name;
        zone.Code = draft.Code;
        zone.Color = draft.Color;
        zone.IsActive = draft.IsActive;
        zone.Boundary = draft.Boundary;
    }

    [GeneratedRegex(@"\A[A-Z0-9_-]{1,48}\z")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"\A#[0-9a-fA-F]{6}\z")]
    private static partial Regex ColorPattern();

    private sealed record ZoneDraft(string Name, string Code, string Color, bool IsActive, Polygon Boundary);
}

public enum ZoneWriteStatus { Success, Invalid, Missing, Conflict }

public sealed record ZoneWriteResult(ZoneWriteStatus Status, string? Message = null, ZoneDetail? Zone = null, int Imported = 0);
