using NetTopologySuite.Geometries;

namespace VisitorTracking.Api.Services;

public interface IRouteEstimator
{
    double ApproximateDistanceMetres(IEnumerable<Point> stops);
}

public sealed class GeographicRouteEstimator : IRouteEstimator
{
    public double ApproximateDistanceMetres(IEnumerable<Point> stops)
    {
        var total = 0d;
        Point? previous = null;
        foreach (var stop in stops)
        {
            if (previous is not null)
            {
                var halfLatitude = Math.Sin((stop.Y - previous.Y) * Math.PI / 360);
                var halfLongitude = Math.Sin((stop.X - previous.X) * Math.PI / 360);
                var haversine = halfLatitude * halfLatitude + halfLongitude * halfLongitude *
                    Math.Cos(previous.Y * Math.PI / 180) * Math.Cos(stop.Y * Math.PI / 180);
                total += 12_742_000 * Math.Asin(Math.Sqrt(Math.Clamp(haversine, 0, 1)));
            }
            previous = stop;
        }
        return total;
    }
}
