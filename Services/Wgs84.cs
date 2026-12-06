using NetTopologySuite;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using VisitorTracking.Api.DTOs;

namespace VisitorTracking.Api.Services;

public static class Wgs84
{
    public const int Srid = 4326;
    private const int MaxPositions = 10000;
    private static readonly GeometryFactory Factory = NtsGeometryServices.Instance.CreateGeometryFactory(Srid);

    public static bool IsValidPosition(double longitude, double latitude) =>
        double.IsFinite(longitude) && longitude is >= -180 and <= 180 &&
        double.IsFinite(latitude) && latitude is >= -90 and <= 90;

    public static Point CreatePoint(double longitude, double latitude) =>
        Factory.CreatePoint(new Coordinate(longitude, latitude));

    public static bool TryPolygon(GeoJsonPolygon? source, out Polygon polygon)
    {
        polygon = null!;
        if (source is not { Type: "Polygon", Coordinates.Length: > 0 })
            return false;

        var rings = new List<LinearRing>();
        var positionCount = 0;
        foreach (var ring in source.Coordinates)
        {
            if (ring is null || ring.Length < 4 || ring.Length > MaxPositions - positionCount ||
                !TryRing(ring, rings.Count == 0, out var line))
                return false;

            positionCount += ring.Length;
            rings.Add(line);
        }

        polygon = Factory.CreatePolygon(rings[0], rings.Skip(1).ToArray());
        return polygon.IsValid && polygon.Area > 0;
    }

    private static bool TryRing(double[][] ring, bool exterior, out LinearRing line)
    {
        line = null!;
        var coordinates = new Coordinate[ring.Length];
        for (var i = 0; i < ring.Length; i++)
        {
            var position = ring[i];
            if (position is not { Length: 2 } || !IsValidPosition(position[0], position[1]) ||
                (i > 0 && Math.Abs(position[0] - coordinates[i - 1].X) >= 180))
                return false;
            coordinates[i] = new Coordinate(position[0], position[1]);
        }

        if (!coordinates[0].Equals2D(coordinates[^1]))
            return false;

        if (Orientation.IsCCW(coordinates) != exterior)
            Array.Reverse(coordinates);

        line = Factory.CreateLinearRing(coordinates);
        return true;
    }

    public static GeoJsonPolygon? ToGeoJson(Polygon? polygon)
    {
        if (polygon is null)
            return null;

        var coordinates = new double[polygon.NumInteriorRings + 1][][];
        coordinates[0] = ToRing(polygon.ExteriorRing, true);
        for (var i = 0; i < polygon.NumInteriorRings; i++)
            coordinates[i + 1] = ToRing(polygon.GetInteriorRingN(i), false);
        return new("Polygon", coordinates);
    }

    private static double[][] ToRing(LineString ring, bool exterior)
    {
        var coordinates = ring.Coordinates;
        var ordered = Orientation.IsCCW(coordinates) == exterior ? coordinates.AsEnumerable() : coordinates.Reverse();
        return ordered.Select(point => new[] { point.X, point.Y }).ToArray();
    }
}
