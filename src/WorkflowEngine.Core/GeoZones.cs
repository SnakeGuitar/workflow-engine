using System.Collections.Immutable;
using System.Globalization;

namespace WorkflowEngine.Core;

/// <summary>A circle on the map: a center and a radius in meters (RF-103).</summary>
public sealed record Zone(string Name, double Latitude, double Longitude, double RadiusMeters);

/// <summary>Where a point falls, as stored under <c>nodes.&lt;id&gt;.response</c>.</summary>
public sealed record ZoneMatch(string Zone, bool Inside, string Nearest, long DistanceMeters, string MapUrl);

/// <summary>Finds the zone that holds a point. Pure, so the validator and the action share it.</summary>
public static class GeoZones
{
    public const string Outside = "outside";
    private const double EarthRadiusMeters = 6_371_000;

    /// <summary>One zone per line: name, latitude, longitude, radius in meters.</summary>
    public static ImmutableArray<Zone> Parse(string text)
    {
        var zones = ImmutableArray.CreateBuilder<Zone>();
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < lines.Length; i++)
        {
            var parts = lines[i].Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length != 4 || parts[0].Length == 0 || parts[0].Equals(Outside, StringComparison.OrdinalIgnoreCase)
                || !TryCoordinate(parts[1], 90, out var latitude) || !TryCoordinate(parts[2], 180, out var longitude)
                || !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var radius)
                || radius <= 0 || radius > 1_000_000)
                throw new FormatException($"Zone line {i + 1} must be: name, latitude, longitude, radius in meters.");
            zones.Add(new(parts[0], latitude, longitude, radius));
        }
        if (zones.Count == 0) throw new FormatException("Write at least one zone.");
        return zones.ToImmutable();
    }

    /// <summary>Latitude goes from -90 to 90 and longitude from -180 to 180.</summary>
    public static bool TryCoordinate(string text, double limit, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value) && Math.Abs(value) <= limit;

    /// <summary>The first zone that holds the point wins, so list the most specific zones first.</summary>
    public static ZoneMatch Locate(double latitude, double longitude, IReadOnlyList<Zone> zones)
    {
        var distances = zones.Select(zone => (Zone: zone, Meters: Distance(latitude, longitude, zone.Latitude, zone.Longitude))).ToList();
        var nearest = distances.MinBy(item => item.Meters);
        var holder = distances.FirstOrDefault(item => item.Meters <= item.Zone.RadiusMeters);
        var point = string.Create(CultureInfo.InvariantCulture, $"{latitude:0.######},{longitude:0.######}");
        return new(holder.Zone?.Name ?? Outside, holder.Zone != null, nearest.Zone.Name, (long)Math.Round(nearest.Meters),
            $"https://www.google.com/maps?q={point}");
    }

    /// <summary>Great-circle distance with the haversine formula.</summary>
    public static double Distance(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        static double Radians(double degrees) => degrees * Math.PI / 180;
        var dLatitude = Radians(latitude2 - latitude1);
        var dLongitude = Radians(longitude2 - longitude1);
        var a = Math.Pow(Math.Sin(dLatitude / 2), 2)
            + Math.Cos(Radians(latitude1)) * Math.Cos(Radians(latitude2)) * Math.Pow(Math.Sin(dLongitude / 2), 2);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
