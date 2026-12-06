using NetTopologySuite.Algorithm;
using System.Text.Json;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Services;
using Xunit;

namespace VisitorTracking.Api.Tests;

public sealed class Wgs84Tests
{
    [Fact]
    public void PolygonWithHole_RoundTripsLongitudeLatitudeAndRingOrientation()
    {
        var source = new GeoJsonPolygon("Polygon",
            [
                [[50, 35], [50, 36], [51, 36], [51, 35], [50, 35]],
                [[50.2, 35.2], [50.8, 35.2], [50.8, 35.8], [50.2, 35.8], [50.2, 35.2]]
            ]);

        Assert.True(Wgs84.TryPolygon(source, out var polygon));
        Assert.Equal(4326, polygon.SRID);
        Assert.Equal(1, polygon.NumInteriorRings);
        Assert.True(Orientation.IsCCW(polygon.ExteriorRing.Coordinates));
        Assert.False(Orientation.IsCCW(polygon.GetInteriorRingN(0).Coordinates));
        var result = Wgs84.ToGeoJson(polygon);
        Assert.Equal(new double[] { 50, 35 }, result!.Coordinates![0][0]);
    }

    [Fact]
    public void InvalidRings_AreRejected()
    {
        double[][][] invalidRings =
        [
            [[50, 35], [51, 35], [51, 36], [50, 36]],
            [[50, 35], [51, 36], [51, 35], [50, 36], [50, 35]],
            [[180, 95], [179, 95], [179, 94], [180, 95]],
            [[179, 35], [-179, 35], [-179, 36], [179, 35]],
            [[50, 35], [51, 35], [52, 35], [50, 35]]
        ];

        foreach (var ring in invalidRings)
            Assert.False(Wgs84.TryPolygon(new GeoJsonPolygon("Polygon", [ring]), out _));
    }

    [Fact]
    public void LegacyCustomerWithZone_ReturnsFiniteGeometryWithoutAnInverseCycle()
    {
        Assert.True(Wgs84.TryPolygon(new GeoJsonPolygon("Polygon",
            [[[50, 35], [51, 35], [51, 36], [50, 35]]]), out var boundary));
        var zone = new Zone { Name = "Known zone", Boundary = boundary };
        var customer = new Customer { Name = "Known customer", Location = Wgs84.CreatePoint(50.6, 35.2), Zone = zone };
        zone.Customers.Add(customer);

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var json = JsonSerializer.SerializeToElement(customer, options);
        Assert.Equal(50.6, json.GetProperty("location").GetProperty("x").GetDouble());
        Assert.Equal("Polygon", json.GetProperty("zone").GetProperty("boundary").GetProperty("type").GetString());
        Assert.False(json.GetProperty("zone").TryGetProperty("customers", out _));
        Assert.Equal(4326, JsonSerializer.Deserialize<Customer>("""{"location":{"x":50.6,"y":35.2}}""", options)!.Location!.SRID);
    }
}
