#nullable disable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace NR.Koto;

/// <summary>Selects donor C1 sectors using Koto-local map coordinates.</summary>
public sealed class KotoSectorIndex
{
    // Same tolerance as the donor index exporter, in map-space metres.
    private const double BoundaryTolerance = 0.15;

    private readonly Sector[] _sectors;
    private readonly Dictionary<string, Sector> _byId;
    private readonly string _sourceArchive;

    private KotoSectorIndex(string sourceArchive, Sector[] sectors, Dictionary<string, Sector> byId)
    {
        _sourceArchive = sourceArchive;
        _sectors = sectors;
        _byId = byId;
    }

    public static KotoSectorIndex Open(string path)
    {
        using var input = File.OpenRead(path);
        using var document = JsonDocument.Parse(input);
        var root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1)
            throw new InvalidDataException("Unsupported Koto sector index schema.");
        string archiveName = root.GetProperty("sourceArchiveName").GetString();
        if (string.IsNullOrWhiteSpace(archiveName))
            throw new InvalidDataException("The donor archive is missing from the Koto sector index.");

        var nodes = root.GetProperty("sectors");
        var sectors = new Sector[nodes.GetArrayLength()];
        if (sectors.Length == 0)
            throw new InvalidDataException("The Koto sector index has no sectors.");

        var byId = new Dictionary<string, Sector>(sectors.Length, StringComparer.Ordinal);
        int index = 0;
        foreach (var node in nodes.EnumerateArray())
        {
            string id = node.GetProperty("id").GetString();
            if (!IsSectorId(id))
                throw new InvalidDataException($"Invalid Koto sector ID '{id}'.");

            var trigger = node.GetProperty("trigger");
            if (!trigger.GetProperty("convex").GetBoolean() || !trigger.GetProperty("isTrigger").GetBoolean())
                throw new InvalidDataException($"Sector '{id}' does not define a convex trigger.");
            var min = ReadCoordinates(trigger.GetProperty("min"), 3);
            var max = ReadCoordinates(trigger.GetProperty("max"), 3);
            for (int axis = 0; axis < 3; ++axis)
                if (min[axis] >= max[axis])
                    throw new InvalidDataException($"Invalid bounds for sector '{id}'.");

            var planes = ReadRows(trigger.GetProperty("planes"), 4);
            var footprint = ReadRows(trigger.GetProperty("footprintXZ"), 2);
            if (planes.Length == 0 || footprint.Length < 3)
                throw new InvalidDataException($"Incomplete trigger for sector '{id}'.");
            foreach (var plane in planes)
            {
                double squaredNormal = plane[0] * plane[0] + plane[1] * plane[1] + plane[2] * plane[2];
                if (Math.Abs(squaredNormal - 1d) > 1e-4)
                    throw new InvalidDataException($"Nonunit trigger plane for sector '{id}'.");
            }

            var neighborsNode = node.GetProperty("neighborIds");
            var neighborIds = new string[neighborsNode.GetArrayLength()];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int neighborIndex = 0;
            foreach (var neighbor in neighborsNode.EnumerateArray())
            {
                string neighborId = neighbor.GetString();
                if (!IsSectorId(neighborId) || neighborId == id || !seen.Add(neighborId))
                    throw new InvalidDataException($"Invalid neighbor '{neighborId}' for sector '{id}'.");
                neighborIds[neighborIndex++] = neighborId;
            }

            var sector = new Sector(id, min, max, footprint, planes, neighborIds);
            if (!byId.TryAdd(id, sector))
                throw new InvalidDataException($"Duplicate Koto sector '{id}'.");
            sectors[index++] = sector;
        }

        foreach (var sector in sectors)
            foreach (string neighbor in sector.Neighbors)
                if (!byId.ContainsKey(neighbor))
                    throw new InvalidDataException($"Sector '{sector.Id}' refers to missing neighbor '{neighbor}'.");

        return new KotoSectorIndex(archiveName, sectors, byId);
    }

    /// <summary>
    /// Returns the containing sector or null outside the authored triggers.
    /// A current containing sector is retained across boundaries. When it ends, prefer an
    /// authored neighboring trigger, then consider all containing sectors.
    /// </summary>
    public string Find(double x, double y, double z, string currentId = null)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
            return null;

        if (currentId is not null && _byId.TryGetValue(currentId, out var current))
        {
            if (current.Contains(x, y, z))
                return current.Id;

            Sector next = null;
            double nearest = double.PositiveInfinity;
            foreach (string neighbor in current.Neighbors)
                Consider(_byId[neighbor], x, y, z, ref next, ref nearest);
            if (next is not null)
                return next.Id;
        }

        Sector best = null;
        double score = double.PositiveInfinity;
        foreach (var sector in _sectors)
            Consider(sector, x, y, z, ref best, ref score);
        return best?.Id;
    }

    /// <summary>Returns the original directed preload neighbors of a known sector.</summary>
    public IReadOnlyList<string> GetNeighbors(string id) =>
        id is not null && _byId.TryGetValue(id, out var sector) ? sector.Neighbors : Array.Empty<string>();

    /// <summary>
    /// Checks the per-sector cache path and manifest identity before loading mesh data.
    /// Call when staging a sector rather than once per frame.
    /// </summary>
    public bool TryGetCacheManifestPath(string cacheRoot, string id, out string path)
    {
        path = null;
        if (string.IsNullOrWhiteSpace(cacheRoot) || id is null || !_byId.ContainsKey(id))
            return false;

        try
        {
            // Sector IDs were constrained to a single safe path component when the index was read.
            string root = Path.GetFullPath(cacheRoot);
            string folder = Path.Combine(root, id);
            string manifest = Path.Combine(folder, "manifest.json");
            if (!File.Exists(manifest) ||
                (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(manifest) & FileAttributes.ReparsePoint) != 0)
                return false;

            using var stream = File.OpenRead(manifest);
            using var document = JsonDocument.Parse(stream);
            var header = document.RootElement;
            if (!header.TryGetProperty("schemaVersion", out var schema) ||
                schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out int version) || version != 1 ||
                !HasString(header, "sectorId", id) ||
                !HasString(header, "sourceArchiveName", _sourceArchive))
                return false;

            path = manifest;
            return true;
        }
        catch (Exception error) when (
            error is IOException or UnauthorizedAccessException or JsonException or
                InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool HasString(JsonElement element, string name, string expected) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        string.Equals(value.GetString(), expected, StringComparison.Ordinal);

    private static void Consider(Sector sector, double x, double y, double z, ref Sector best, ref double score)
    {
        if (!sector.Contains(x, y, z))
            return;
        double candidate = sector.CenterScore(x, y, z);
        if (candidate >= score)
            return;
        best = sector;
        score = candidate;
    }

    private static bool IsSectorId(string id)
    {
        const string prefix = "C1_AREA_";
        if (id is null || !id.StartsWith(prefix, StringComparison.Ordinal) || id.Length == prefix.Length)
            return false;
        foreach (char c in id)
            if (c is not (>= 'A' and <= 'Z') and not (>= '0' and <= '9') and not ('_' or ',' or '-'))
                return false;
        return true;
    }

    private static double[][] ReadRows(JsonElement rows, int columns)
    {
        var values = new double[rows.GetArrayLength()][];
        int index = 0;
        foreach (var row in rows.EnumerateArray())
            values[index++] = ReadCoordinates(row, columns);
        return values;
    }

    private static double[] ReadCoordinates(JsonElement row, int columns)
    {
        if (row.GetArrayLength() != columns)
            throw new InvalidDataException("Invalid coordinate vector in the Koto sector index.");
        var values = new double[columns];
        int index = 0;
        foreach (var coordinate in row.EnumerateArray())
        {
            double value = coordinate.GetDouble();
            if (!double.IsFinite(value))
                throw new InvalidDataException("Nonfinite coordinate in the Koto sector index.");
            values[index++] = value;
        }
        return values;
    }

    private sealed class Sector
    {
        private readonly double[] _min;
        private readonly double[] _max;
        private readonly double[][] _footprint;
        private readonly double[][] _planes;

        public Sector(string id, double[] min, double[] max, double[][] footprint, double[][] planes, string[] neighbors)
        {
            Id = id;
            _min = min;
            _max = max;
            _footprint = footprint;
            _planes = planes;
            Neighbors = Array.AsReadOnly(neighbors);
        }

        public string Id { get; }
        public IReadOnlyList<string> Neighbors { get; }

        public bool Contains(double x, double y, double z)
        {
            if (x < _min[0] - BoundaryTolerance || x > _max[0] + BoundaryTolerance ||
                y < _min[1] - BoundaryTolerance || y > _max[1] + BoundaryTolerance ||
                z < _min[2] - BoundaryTolerance || z > _max[2] + BoundaryTolerance)
                return false;

            // The exporter uses both the original convex planes and the projected outer footprint.
            for (int i = 0; i < _footprint.Length; ++i)
            {
                var a = _footprint[i];
                var b = _footprint[(i + 1) % _footprint.Length];
                double dx = b[0] - a[0], dz = b[1] - a[1];
                double outsidePadding = BoundaryTolerance * Math.Sqrt(dx * dx + dz * dz);
                if (dx * (z - a[1]) - dz * (x - a[0]) < -outsidePadding)
                    return false;
            }

            foreach (var plane in _planes)
                if (plane[0] * x + plane[1] * y + plane[2] * z > plane[3] + BoundaryTolerance)
                    return false;
            return true;
        }

        // Normalize each axis by its bounds to avoid favoring long tunnel volumes at an overlap.
        public double CenterScore(double x, double y, double z)
        {
            double rx = (x - _min[0]) / (_max[0] - _min[0]) - 0.5;
            double ry = (y - _min[1]) / (_max[1] - _min[1]) - 0.5;
            double rz = (z - _min[2]) / (_max[2] - _min[2]) - 0.5;
            return rx * rx + ry * ry + rz * rz;
        }
    }
}
