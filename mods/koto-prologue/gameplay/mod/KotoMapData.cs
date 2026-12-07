#nullable disable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

internal readonly struct KotoMapPoint
{
    internal readonly float X;
    internal readonly float Y;
    internal readonly float Z;

    internal KotoMapPoint(float x, float y, float z) => (X, Y, Z) = (x, y, z);
}

internal readonly struct KotoMapBounds
{
    internal readonly float MinX;
    internal readonly float MinZ;
    internal readonly float MaxX;
    internal readonly float MaxZ;
    internal float Width => MaxX - MinX;
    internal float Height => MaxZ - MinZ;

    internal KotoMapBounds(float minX, float minZ, float maxX, float maxZ) =>
        (MinX, MinZ, MaxX, MaxZ) = (minX, minZ, maxX, maxZ);
}

internal sealed class KotoMapRoad
{
    internal readonly int Id;
    internal readonly string Name;
    internal readonly KotoMapPoint[] Points;
    internal readonly int[] Links;
    internal readonly bool CanSpawn;

    internal KotoMapRoad(int id, string name, KotoMapPoint[] points, int[] links, bool canSpawn) =>
        (Id, Name, Points, Links, CanSpawn) = (id, name, points, links, canSpawn);
}

internal enum KotoMapMarkerKind
{
    Garage,
    Workshop,
    Tatsumi,
    TimeTrial,
    Etc,
    RaceStart,
}

internal sealed class KotoMapMarker
{
    internal readonly KotoMapMarkerKind Kind;
    internal readonly string Key;
    internal readonly string Title;
    internal readonly KotoMapPoint Position;

    internal KotoMapMarker(KotoMapMarkerKind kind, string key, string title, KotoMapPoint position) =>
        (Kind, Key, Title, Position) = (kind, key, title, position);
}

/// <summary>Managed data for the local Prologue 1.139 map. Safe to construct on a worker.</summary>
internal sealed class KotoMapData
{
    private const string TrafficFile = "koto-traffic-graph.json";
    private const string RoadsideFile = "koto-roadside-tasks.json";
    private const string SprintsFile = "koto-original-sprints.json";
    private const int MaxLanePoints = 32000;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, MaxDepth = 16 };

    internal readonly KotoMapRoad[] Roads;
    internal readonly KotoMapMarker[] Markers;
    internal readonly KotoMapBounds Bounds;
    internal readonly string[] Warnings;

    private KotoMapData(KotoMapRoad[] roads, KotoMapMarker[] markers, KotoMapBounds bounds, string[] warnings) =>
        (Roads, Markers, Bounds, Warnings) = (roads, markers, bounds, warnings);

    internal static KotoMapData Load(string gameplayRoot) => Load(gameplayRoot, null);

    /// <param name="publishedRaceStarts">The caller's current race list as plain data. An empty list hides race markers.</param>
    internal static KotoMapData Load(string gameplayRoot, IReadOnlyList<KotoMapMarker> publishedRaceStarts)
    {
        if (string.IsNullOrWhiteSpace(gameplayRoot)) throw new ArgumentException("A local Koto cache path is required.", nameof(gameplayRoot));
        var root = Path.GetFullPath(gameplayRoot);
        var nestedGameplay = Path.Combine(root, "gameplay");
        if (File.Exists(Path.Combine(nestedGameplay, TrafficFile))) root = nestedGameplay;
        var roads = ReadRoads(Path.Combine(root, TrafficFile));
        var warnings = new List<string>();
        var markers = new List<KotoMapMarker>
        {
            new(KotoMapMarkerKind.Garage, "south-kiba", "Гараж South Kiba", new(1852.2511f, 16.27041f, -1810.3857f)),
            new(KotoMapMarkerKind.Tatsumi, "tatsumi-pa", "Tatsumi PA", new(-534.924f, 21.046f, -654.156f))
        };

        AddOptionalMarkers(markers, warnings, Path.Combine(root, RoadsideFile), ReadRoadside);
        if (publishedRaceStarts == null)
        {
            markers.Add(new(KotoMapMarkerKind.RaceStart, "race-5601", "Arakawa Bridge Drag", new(-850.075f, 9.138f, -1615.812f)));
            markers.Add(new(KotoMapMarkerKind.RaceStart, "race-5602", "Toyosu Tunnel Drag", new(1967.6155f, -28.185f, 921.3475f)));
            AddOptionalMarkers(markers, warnings, Path.Combine(root, SprintsFile), ReadSprints);
        }
        else
        {
            if (publishedRaceStarts.Count > 64) throw new InvalidDataException("Too many Koto race markers.");
            foreach (var marker in publishedRaceStarts)
            {
                if (marker == null || marker.Kind != KotoMapMarkerKind.RaceStart || !ValidPoint(marker.Position) ||
                    string.IsNullOrWhiteSpace(marker.Key) || marker.Key.Length > 64 || !ValidTitle(marker.Title))
                    throw new InvalidDataException("Invalid Koto race marker.");
                markers.Add(marker);
            }
        }

        return new KotoMapData(roads, markers.ToArray(), GetBounds(roads, markers), warnings.ToArray());
    }

    private static KotoMapRoad[] ReadRoads(string path)
    {
        var manifest = ReadDocument<TrafficDocument>(path, 4 * 1024 * 1024);
        if (manifest?.SchemaVersion != 1 || manifest.Lanes?.Length is not (>= 100 and <= 768))
            throw new InvalidDataException("The original Koto street graph did not validate.");

        var roads = new KotoMapRoad[manifest.Lanes.Length];
        var ids = new HashSet<int>();
        var pointsRead = 0;
        for (var i = 0; i < roads.Length; i++)
        {
            var lane = manifest.Lanes[i];
            if (lane == null || lane.Id <= 0 || !ids.Add(lane.Id) || !ValidTitle(lane.Name) ||
                lane.Points?.Length is not (>= 2 and <= 512) || lane.Successors == null || lane.Successors.Length > 12)
                throw new InvalidDataException("A Koto lane is missing its original road or successor data.");
            pointsRead += lane.Points.Length;
            if (pointsRead > MaxLanePoints) throw new InvalidDataException("The local Koto street graph exceeds its point budget.");

            var points = Array.ConvertAll(lane.Points, ReadPoint);
            var lengthExists = false;
            for (var j = 1; j < points.Length; j++)
            {
                var a = points[j - 1];
                var b = points[j];
                var length = Square(a.X - b.X) + Square(a.Y - b.Y) + Square(a.Z - b.Z);
                if (length > 256f * 256f) throw new InvalidDataException($"Koto lane {lane.Id} contains a discontinuity.");
                lengthExists |= length >= .0001f;
            }
            if (!lengthExists) throw new InvalidDataException($"Koto lane {lane.Id} contains no road geometry.");
            roads[i] = new KotoMapRoad(lane.Id, lane.Name, points, lane.Successors, lane.Spawn);
        }

        foreach (var road in roads)
        {
            var unique = new HashSet<int>();
            foreach (var target in road.Links)
                if (target == road.Id || !ids.Contains(target) || !unique.Add(target))
                    throw new InvalidDataException($"Koto lane {road.Id} links to an unknown or repeated successor.");
        }
        return roads;
    }

    private static KotoMapMarker[] ReadRoadside(string path)
    {
        var document = ReadDocument<RoadsideDocument>(path, 64 * 1024);
        if (document == null || document.SchemaVersion is not (1 or 2) || document.Scene != "C1_1" || document.Tasks?.Length != 10)
            throw new InvalidDataException("Expected the ten original roadside tasks.");
        var markers = new KotoMapMarker[document.Tasks.Length];
        var ids = new HashSet<int>();
        for (var i = 0; i < markers.Length; i++)
        {
            var task = document.Tasks[i];
            if (task == null || task.Id is < 1 or > 10 || !ids.Add(task.Id) || !ValidTitle(task.Name) ||
                task.Kind != (task.Id <= 5 ? "etc" : "trial"))
                throw new InvalidDataException("Invalid original roadside marker.");
            var point = ReadPoint(task.Start?.Center);
            if (document.SchemaVersion == 2)
            {
                var floor = task.RoadStart?.FloorY ?? float.NaN;
                if (!float.IsFinite(floor) || point.Y - floor is < 4f or > 8.5f)
                    throw new InvalidDataException("The original roadside marker lost its verified road height.");
                point = new KotoMapPoint(point.X, floor + .55f, point.Z);
            }
            var etc = task.Id <= 5;
            markers[i] = new KotoMapMarker(etc ? KotoMapMarkerKind.Etc : KotoMapMarkerKind.TimeTrial,
                $"{task.Kind}-{task.Id}", etc ? $"ETC · {task.Name}" : $"Заезд на время · {task.Name}", point);
        }
        return markers;
    }

    private static KotoMapMarker[] ReadSprints(string path)
    {
        var rows = ReadDocument<SprintRow[]>(path, 512 * 1024);
        if (rows?.Length is not (>= 7 and <= 16)) throw new InvalidDataException("Invalid original Koto sprint markers.");
        var markers = new List<KotoMapMarker>();
        var ids = new HashSet<int>();
        foreach (var row in rows)
        {
            if (row == null || row.RaceType != 4 || row.RaceSourcePathId <= 0 || !ids.Add(row.RaceSourcePathId) || !ValidTitle(row.Name))
                throw new InvalidDataException("An original Koto sprint marker has no source identity.");
            if (row.Rounds != 0) continue;
            if (row.StartGrid?.Length != 2) throw new InvalidDataException("An original Koto sprint has no starting grid.");
            var first = ReadPoint(row.StartGrid[0]?.Xyz);
            var second = ReadPoint(row.StartGrid[1]?.Xyz);
            markers.Add(new KotoMapMarker(KotoMapMarkerKind.RaceStart, $"sprint-{row.RaceSourcePathId}", row.Name,
                new KotoMapPoint((first.X + second.X) * .5f, (first.Y + second.Y) * .5f, (first.Z + second.Z) * .5f)));
        }
        if (markers.Count != 7) throw new InvalidDataException("Expected the seven original open sprints.");
        return markers.ToArray();
    }

    private static void AddOptionalMarkers(List<KotoMapMarker> markers, List<string> warnings, string path,
        Func<string, KotoMapMarker[]> read)
    {
        if (!File.Exists(path)) return;
        try { markers.AddRange(read(path)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            warnings.Add($"{Path.GetFileName(path)} — {error.Message}");
        }
    }

    private static T ReadDocument<T>(string path, long budget)
    {
        using var input = File.OpenRead(path);
        if (input.Length <= 0 || input.Length > budget) throw new InvalidDataException("Invalid local Koto cache file size.");
        return JsonSerializer.Deserialize<T>(input, Json);
    }

    private static KotoMapBounds GetBounds(KotoMapRoad[] roads, List<KotoMapMarker> markers)
    {
        var minX = float.PositiveInfinity;
        var minZ = float.PositiveInfinity;
        var maxX = float.NegativeInfinity;
        var maxZ = float.NegativeInfinity;
        foreach (var road in roads)
            foreach (var point in road.Points) Accumulate(point);
        if (maxX - minX < 100f || maxZ - minZ < 100f) throw new InvalidDataException("The original Koto map bounds are empty.");
        foreach (var marker in markers) Accumulate(marker.Position);
        return new KotoMapBounds(minX, minZ, maxX, maxZ);

        void Accumulate(KotoMapPoint point)
        {
            minX = MathF.Min(minX, point.X);
            minZ = MathF.Min(minZ, point.Z);
            maxX = MathF.Max(maxX, point.X);
            maxZ = MathF.Max(maxZ, point.Z);
        }
    }

    private static KotoMapPoint ReadPoint(float[] values)
    {
        if (values?.Length != 3) throw new InvalidDataException("Invalid local Koto coordinate.");
        var point = new KotoMapPoint(values[0], values[1], values[2]);
        return ValidPoint(point) ? point : throw new InvalidDataException("Koto coordinate is outside the original map limits.");
    }

    private static bool ValidPoint(KotoMapPoint point) => float.IsFinite(point.X) && float.IsFinite(point.Y) &&
        float.IsFinite(point.Z) && MathF.Abs(point.X) <= 10000f && MathF.Abs(point.Y) <= 500f && MathF.Abs(point.Z) <= 10000f;

    private static bool ValidTitle(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 160;
    private static float Square(float value) => value * value;

    private sealed class TrafficDocument
    {
        public int SchemaVersion { get; set; }
        public LaneRow[] Lanes { get; set; }
    }

    private sealed class LaneRow
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public bool Spawn { get; set; }
        public float[][] Points { get; set; }
        public int[] Successors { get; set; }
    }

    private sealed class RoadsideDocument
    {
        public int SchemaVersion { get; set; }
        public string Scene { get; set; }
        public RoadsideRow[] Tasks { get; set; }
    }

    private sealed class RoadsideRow
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
        public BoxRow Start { get; set; }
        public FloorRow RoadStart { get; set; }
    }

    private sealed class BoxRow
    {
        public float[] Center { get; set; }
    }

    private sealed class FloorRow
    {
        public float FloorY { get; set; } = float.NaN;
    }

    private sealed class SprintRow
    {
        public int RaceSourcePathId { get; set; }
        public string Name { get; set; }
        public int RaceType { get; set; }
        public int Rounds { get; set; } = -1;
        public SlotRow[] StartGrid { get; set; }
    }

    private sealed class SlotRow
    {
        public float[] Xyz { get; set; }
    }
}
