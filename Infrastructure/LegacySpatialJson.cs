using System.Text.Json;
using System.Text.Json.Serialization;
using NetTopologySuite.Geometries;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Infrastructure;

public sealed class Wgs84PointJsonConverter : JsonConverter<Point>
{
    public override Point Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("coordinates", out var coordinates) &&
                coordinates.ValueKind == JsonValueKind.Array && coordinates.GetArrayLength() == 2 &&
                TryNumber(coordinates[0], out var longitude) && TryNumber(coordinates[1], out var latitude) &&
                Wgs84.IsValidPosition(longitude, latitude))
                return Wgs84.CreatePoint(longitude, latitude);

            if (TryOrdinate(root, "x", "X", out longitude) && TryOrdinate(root, "y", "Y", out latitude) &&
                Wgs84.IsValidPosition(longitude, latitude))
                return Wgs84.CreatePoint(longitude, latitude);
        }

        throw new JsonException("Location must be a WGS84 point.");
    }

    public override void Write(Utf8JsonWriter writer, Point value, JsonSerializerOptions options)
    {
        if (value.IsEmpty || !Wgs84.IsValidPosition(value.X, value.Y))
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartObject();
        writer.WriteString("type", "Point");
        writer.WriteNumber("x", value.X);
        writer.WriteNumber("y", value.Y);
        writer.WriteNumber("srid", Wgs84.Srid);
        writer.WriteStartArray("coordinates");
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static bool TryOrdinate(JsonElement element, string name, string alternateName, out double value)
    {
        value = default;
        return (element.TryGetProperty(name, out var property) || element.TryGetProperty(alternateName, out property)) &&
            TryNumber(property, out value);
    }

    private static bool TryNumber(JsonElement element, out double value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out value);
    }
}

public sealed class Wgs84PolygonJsonConverter : JsonConverter<Polygon>
{
    public override Polygon Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Wgs84.TryPolygon(JsonSerializer.Deserialize<GeoJsonPolygon>(ref reader, options), out var boundary)
            ? boundary : throw new JsonException("Boundary must be a valid WGS84 polygon.");

    public override void Write(Utf8JsonWriter writer, Polygon value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, Wgs84.ToGeoJson(value), options);
}
