using System.ComponentModel.DataAnnotations;

namespace VisitorTracking.Api.DTOs;

public sealed record GeoJsonPolygon(string Type, double[][][]? Coordinates);

public sealed record ZoneInput(
    [Required, StringLength(100)] string Name,
    [Required, StringLength(48)] string Code,
    [Required, RegularExpression("^#[0-9a-fA-F]{6}$")] string Color,
    [Required] bool? IsActive,
    [Required] GeoJsonPolygon? Boundary);

public sealed record ZoneSummary(
    Guid Id, string Name, string Code, string Color, bool IsActive, double? AreaSquareMeters, int CustomerCount);

public sealed record ZoneDetail(ZoneSummary Zone, GeoJsonPolygon? Boundary);

public sealed record ZoneCustomer(Guid Id, string Name, double? Latitude, double? Longitude);

public sealed record ZoneFeatureProperties(string? Name, string? Code, string? Color, bool? IsActive);

public sealed record ZoneFeature(string? Type, ZoneFeatureProperties? Properties, GeoJsonPolygon? Geometry);

public sealed record ZoneFeatureCollection(string? Type, ZoneFeature?[]? Features);
