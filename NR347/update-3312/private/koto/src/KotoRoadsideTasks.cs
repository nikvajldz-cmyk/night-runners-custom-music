#nullable disable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using PlanetJem.Core;
using UnityEngine;

namespace NR.Koto;

/// <summary>Runs original C1 roadside tasks against a caller-owned imported map frame.</summary>
public sealed class KotoRoadsideTasks
{
    private const float OfferRadius = 34f;
    private readonly List<Site> sites;
    private readonly Dictionary<int, double> records;
    private readonly Dictionary<int, double> lastEtcCrossings = new();
    private readonly string recordPath;
    private Site runningTrial;
    private double beganAt;
    private Sample previous;
    private bool hasPrevious;

    public bool IsTrialRunning => runningTrial is not null;

    private KotoRoadsideTasks(List<Site> sites, string recordPath)
    {
        this.sites = sites;
        this.recordPath = recordPath;
        records = ReadRecords(recordPath);
    }

    /// <param name="recordPath">Optional mod-owned JSON. A null path keeps practice records in memory.</param>
    public static KotoRoadsideTasks Open(string manifestPath, string recordPath = null)
    {
        var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (manifest?.SchemaVersion != 2 || manifest.Scene != "C1_1" || manifest.Tasks?.Length != 10)
            throw new InvalidDataException("The C1 roadside manifest must contain all ten original tasks.");

        var sites = new List<Site>(manifest.Tasks.Length);
        var ids = new HashSet<int>();
        foreach (var item in manifest.Tasks)
        {
            if (item is null || item.Id < 1 || item.Id > 10 || !ids.Add(item.Id) ||
                string.IsNullOrWhiteSpace(item.Name) || item.Start?.HalfAxes?.Length != 3 ||
                item.RoadStart is null || item.RoadStart.ColliderSourceId <= 0 || item.RoadStart.MeshSourceId <= 0)
                throw new InvalidDataException("A C1 roadside task is missing its original identity or trigger box.");
            var isTrial = item.Kind == "trial";
            if (isTrial != (item.Id >= 6) || (item.Kind != "etc" && !isTrial) ||
                (!isTrial && (item.MinimumKph <= 0 || item.TargetKph <= item.MinimumKph)))
                throw new InvalidDataException($"Invalid original roadside task {item.Name}.");
            sites.Add(new Site(item, isTrial));
        }
        return new KotoRoadsideTasks(sites, string.IsNullOrWhiteSpace(recordPath) ? null : Path.GetFullPath(recordPath));
    }

    public bool TryGetOffer(drivingScene world, Transform mapFrame, out string prompt)
    {
        prompt = null;
        if (!TryReadCar(world, mapFrame, out var current))
            return false;
        if (runningTrial is not null)
        {
            prompt = $"{runningTrial.Name} time trial · {FormatTime(current.At - beganAt)} · F6 cancel";
            return true;
        }
        var site = FindNearby(current.Position);
        if (site is null)
            return false;
        if (!site.IsTrial)
        {
            prompt = $"{site.Name} ETC · drive through at speed · F6 details";
            return true;
        }
        if (!IsTrialOpen(site))
        {
            prompt = $"{site.Name} time trial · open {site.OpenHour:00}:00–{site.CloseHour:00}:00";
            return true;
        }
        prompt = site.Start.Contains(current.Position)
            ? $"F6 · {site.Name} time trial"
            : $"{site.Name} time trial · enter its start zone";
        return true;
    }

    public bool TryInteract(drivingScene world, Transform mapFrame, out string notice)
    {
        notice = null;
        if (!TryReadCar(world, mapFrame, out var current))
            return false;
        if (runningTrial is not null)
        {
            notice = $"{runningTrial.Name} time trial cancelled.";
            runningTrial = null;
            return true;
        }
        var site = FindNearby(current.Position);
        if (site is null)
            return false;
        if (!site.IsTrial)
        {
            var best = records.TryGetValue(site.Id, out var speed) ? $" · best {speed:F0} km/h" : "";
            notice = $"{site.Name} ETC · {site.MinimumKph} km/h minimum · {site.TargetKph} km/h target{best}";
            return true;
        }
        if (!site.Start.Contains(current.Position))
        {
            notice = $"Enter the {site.Name} start zone.";
            return true;
        }
        if (!IsTrialOpen(site))
        {
            notice = $"{site.Name} opens {site.OpenHour:00}:00–{site.CloseHour:00}:00.";
            return true;
        }
        runningTrial = site;
        beganAt = current.At;
        previous = current;
        hasPrevious = true;
        notice = $"{site.Name} time trial started.";
        return true;
    }

    /// <summary>Sample finished tasks and ETC crossings on Unity's main thread.</summary>
    public bool Tick(drivingScene world, Transform mapFrame, out string notice)
    {
        notice = null;
        if (!TryReadCar(world, mapFrame, out var current))
        {
            Cancel();
            return false;
        }
        var before = previous;
        var hadPrevious = hasPrevious;
        previous = current;
        hasPrevious = true;
        if (!hadPrevious)
            return false;
        var interval = current.At - before.At;
        var step = Vector3.Distance(current.Position, before.Position);
        var reachable = Math.Max(18d, Math.Max(current.MetresPerSecond, before.MetresPerSecond) * interval + 12d);
        if (!before.SameVehicle(current) || interval < 0d || interval > 3d || step > reachable)
        {
            if (runningTrial is null)
                return false;
            runningTrial = null;
            notice = "Time trial cancelled after the car or its position changed.";
            return true;
        }

        if (runningTrial is { } trial && trial.Finish.FirstIntersection(before.Position, current.Position, out var finishAt))
        {
            runningTrial = null;
            var duration = Math.Max(.001d, before.At - beganAt + finishAt * interval);
            var improved = UpdateRecord(trial, duration);
            notice = $"{trial.Name} finish · {FormatTime(duration)}" + (improved ? " · personal best" : "");
            return true;
        }

        foreach (var site in sites)
        {
            if (site.IsTrial || site.Start.Contains(before.Position) ||
                !site.Start.FirstIntersection(before.Position, current.Position, out var entry))
                continue;
            var crossedAt = before.At + interval * entry;
            if (lastEtcCrossings.TryGetValue(site.Id, out var last) && crossedAt - last < 2d)
                continue;
            lastEtcCrossings[site.Id] = crossedAt;
            var speed = Mathf.Lerp(before.MetresPerSecond, current.MetresPerSecond, entry) * 3.6d;
            var qualified = speed >= site.MinimumKph;
            var improved = qualified && UpdateRecord(site, speed);
            var result = improved ? " · personal best" : qualified ? "" : $" · minimum {site.MinimumKph} km/h";
            notice = $"{site.Name} ETC · {speed:F0} km/h{result}";
            return true;
        }
        return false;
    }

    public void Cancel()
    {
        runningTrial = null;
        hasPrevious = false;
    }

    private Site FindNearby(Vector3 position)
    {
        Site closest = null;
        var distance = OfferRadius * OfferRadius;
        foreach (var site in sites)
        {
            if (site.Start.Contains(position))
                return site;
            var offset = position - site.Start.Center;
            if (Mathf.Abs(offset.y) > 8f || offset.sqrMagnitude > distance)
                continue;
            closest = site;
            distance = offset.sqrMagnitude;
        }
        return closest;
    }

    private static bool TryReadCar(drivingScene world, Transform mapFrame, out Sample sample)
    {
        sample = default;
        var game = GodConstant.Instance;
        if (!world || !mapFrame || !mapFrame.gameObject.activeInHierarchy || !game ||
            !game.floatingPoint_drivingScene || game.floatingPoint_drivingScene.Pointer != world.Pointer ||
            game.scene_currentType != (GodConstant.Scene_currentType)GodConstant.Scene_currentType.FREEROAM ||
            game.game_currentMode != (GodConstant.Game_currentMode)GodConstant.Game_currentMode.null_type ||
            world.player_changeScene || world.race_activeRaceHost)
            return false;
        var car = world.playerCar;
        var id = game.player_currentDrivingCarSaveID;
        if (!car || !car.rigid || !car.carLocal || id < 0 || id != car.carLocal.carLocal_saveID)
            return false;
        var position = mapFrame.InverseTransformPoint(car.rigid.position);
        var speed = car.rigid.linearVelocity.magnitude;
        if (!IsFinite(position) || !float.IsFinite(speed))
            return false;
        sample = new Sample(world.Pointer, mapFrame.Pointer, car.Pointer, id, position, speed, Time.realtimeSinceStartupAsDouble);
        return true;
    }

    private static bool IsTrialOpen(Site site)
    {
        var clock = GameMaster.Clock;
        if (!clock)
            return false;
        var hour = clock.Hour;
        return site.OpenHour < site.CloseHour
            ? hour >= site.OpenHour && hour < site.CloseHour
            : hour >= site.OpenHour || hour < site.CloseHour;
    }

    private bool UpdateRecord(Site site, double value)
    {
        if (records.TryGetValue(site.Id, out var best) && (site.IsTrial ? value >= best : value <= best))
            return false;
        records[site.Id] = value;
        if (recordPath is not null)
            WriteRecords(recordPath, records);
        return true;
    }

    private static Dictionary<int, double> ReadRecords(string path)
    {
        if (path is null || !File.Exists(path))
            return new();
        try
        {
            var result = JsonSerializer.Deserialize<Dictionary<int, double>>(File.ReadAllText(path));
            if (result is not null)
                return result;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return new();
    }

    private static void WriteRecords(string path, Dictionary<int, double> values)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(temporary, JsonSerializer.Serialize(values));
            File.Move(temporary, path, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string FormatTime(double seconds) =>
        TimeSpan.FromSeconds(Math.Max(0d, seconds)).ToString(@"mm\:ss\.fff", CultureInfo.InvariantCulture);

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

    private static Vector3 ReadVector(float[] v)
    {
        if (v?.Length != 3 || !float.IsFinite(v[0]) || !float.IsFinite(v[1]) || !float.IsFinite(v[2]))
            throw new InvalidDataException("Invalid C1 roadside coordinate.");
        return new Vector3(v[0], v[1], v[2]);
    }

    private readonly record struct Sample(IntPtr World, IntPtr Frame, IntPtr Car, int SaveId, Vector3 Position,
        float MetresPerSecond, double At)
    {
        public bool SameVehicle(Sample other) =>
            World == other.World && Frame == other.Frame && Car == other.Car && SaveId == other.SaveId;
    }

    private sealed class Site
    {
        internal readonly int Id;
        internal readonly string Name;
        internal readonly bool IsTrial;
        internal readonly Box Start;
        internal readonly Sphere Finish;
        internal readonly int OpenHour;
        internal readonly int CloseHour;
        internal readonly int MinimumKph;
        internal readonly int TargetKph;

        internal Site(TaskRow row, bool isTrial)
        {
            Id = row.Id;
            Name = row.Name;
            IsTrial = isTrial;
            Start = new Box(row.Start, row.RoadStart.FloorY);
            MinimumKph = row.MinimumKph;
            TargetKph = row.TargetKph;
            if (!isTrial)
                return;
            OpenHour = row.OpenHour;
            CloseHour = row.CloseHour;
            if (OpenHour < 0 || OpenHour > 23 || CloseHour < 0 || CloseHour > 23 || OpenHour == CloseHour ||
                row.Finish is null || !float.IsFinite(row.Finish.Radius) || row.Finish.Radius <= 0f ||
                !float.IsFinite(row.Finish.AuthoredVerticalBand) || row.Finish.AuthoredVerticalBand <= 0f)
                throw new InvalidDataException($"Invalid original trial finish or schedule for {Name}.");
            Finish = new Sphere(ReadVector(row.Finish.Center), row.Finish.Radius, row.Finish.AuthoredVerticalBand);
        }
    }

    private sealed class Box
    {
        internal readonly Vector3 Center;
        private readonly Vector3 inverseX;
        private readonly Vector3 inverseY;
        private readonly Vector3 inverseZ;

        internal Box(BoxRow row, float floorY)
        {
            var authoredCenter = ReadVector(row.Center);
            var drop = authoredCenter.y - floorY;
            if (!float.IsFinite(drop) || drop < 4f || drop > 8.5f)
                throw new InvalidDataException("Roadside car interaction is missing its verified road height.");
            // The original object keeps its position above the road. The car crosses the same
            // horizontal footprint on the matching native deck, with clearance for its rigidbody.
            Center = new Vector3(authoredCenter.x, floorY + .55f, authoredCenter.z);
            var x = ReadVector(row.HalfAxes[0]);
            var y = ReadVector(row.HalfAxes[1]);
            var z = ReadVector(row.HalfAxes[2]);
            var determinant = Vector3.Dot(x, Vector3.Cross(y, z));
            if (!float.IsFinite(determinant) || Mathf.Abs(determinant) < .0001f)
                throw new InvalidDataException("Degenerate original roadside trigger box.");
            inverseX = Vector3.Cross(y, z) / determinant;
            inverseY = Vector3.Cross(z, x) / determinant;
            inverseZ = Vector3.Cross(x, y) / determinant;
        }

        private Vector3 Units(Vector3 point)
        {
            var offset = point - Center;
            return new Vector3(Vector3.Dot(offset, inverseX), Vector3.Dot(offset, inverseY), Vector3.Dot(offset, inverseZ));
        }

        internal bool Contains(Vector3 point)
        {
            var value = Units(point);
            return Mathf.Abs(value.x) <= 1f && Mathf.Abs(value.y) <= 1f && Mathf.Abs(value.z) <= 1f;
        }

        internal bool FirstIntersection(Vector3 from, Vector3 to, out float first)
        {
            first = 0f;
            var last = 1f;
            var a = Units(from);
            var delta = Units(to) - a;
            return ClipAxis(a.x, delta.x, 1f, ref first, ref last) &&
                ClipAxis(a.y, delta.y, 1f, ref first, ref last) &&
                ClipAxis(a.z, delta.z, 1f, ref first, ref last);
        }
    }

    private readonly struct Sphere
    {
        private readonly Vector3 center;
        private readonly float radius;
        private readonly float verticalBand;

        internal Sphere(Vector3 center, float radius, float verticalBand)
        {
            this.center = center;
            this.radius = radius;
            this.verticalBand = verticalBand;
        }

        internal bool FirstIntersection(Vector3 from, Vector3 to, out float first)
        {
            first = 0f;
            var last = 1f;
            var p = from - center;
            var movement = to - from;
            if (!ClipAxis(p.y, movement.y, verticalBand, ref first, ref last))
                return false;
            var a = movement.sqrMagnitude;
            var c = p.sqrMagnitude - radius * radius;
            if (a < .00001f)
                return c <= 0f;
            var b = Vector3.Dot(p, movement);
            var discriminant = b * b - a * c;
            if (discriminant < 0f)
                return false;
            var delta = Mathf.Sqrt(discriminant);
            first = Mathf.Max(first, (-b - delta) / a);
            last = Mathf.Min(last, (-b + delta) / a);
            return first <= last;
        }
    }

    private static bool ClipAxis(float origin, float delta, float extent, ref float first, ref float last)
    {
        if (Mathf.Abs(delta) < .00001f)
            return Mathf.Abs(origin) <= extent;
        var a = (-extent - origin) / delta;
        var b = (extent - origin) / delta;
        first = Mathf.Max(first, Mathf.Min(a, b));
        last = Mathf.Min(last, Mathf.Max(a, b));
        return first <= last;
    }

    private sealed class Manifest
    {
        public int SchemaVersion { get; set; }
        public string Scene { get; set; }
        public TaskRow[] Tasks { get; set; }
    }

    private sealed class TaskRow
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
        public int OpenHour { get; set; }
        public int CloseHour { get; set; }
        public int MinimumKph { get; set; }
        public int TargetKph { get; set; }
        public BoxRow Start { get; set; }
        public RoadStartRow RoadStart { get; set; }
        public SphereRow Finish { get; set; }
    }

    private sealed class RoadStartRow
    {
        public int ColliderSourceId { get; set; }
        public int MeshSourceId { get; set; }
        public float FloorY { get; set; }
    }

    private sealed class BoxRow
    {
        public float[] Center { get; set; }
        public float[][] HalfAxes { get; set; }
    }

    private sealed class SphereRow
    {
        public float[] Center { get; set; }
        public float Radius { get; set; }
        public float AuthoredVerticalBand { get; set; }
    }
}
