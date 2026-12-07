#nullable disable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PlanetJem.Races;
using UnityEngine;

namespace NR.Koto;

/// <summary>Reads original local Prologue sprint metadata. Reading never enables a race.</summary>
internal sealed class KotoOriginalSprintCatalog
{
    internal const int CityEastLoopSourceId = 40817;
    internal const int CityEastLoopRaceId = 5608;
    private static readonly HashSet<int> SourceIds = new() { 43123, 40242, 40241, 41200, 41644, 40817, 41806, 41808, 41807, 41805 };
    private readonly Dictionary<int, SprintRow> rows;

    private KotoOriginalSprintCatalog(Dictionary<int, SprintRow> rows) => this.rows = rows;

    internal static KotoOriginalSprintCatalog Read(string path)
    {
        using var stream = File.OpenRead(path);
        var input = JsonSerializer.Deserialize<SprintRow[]>(stream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (input?.Length != SourceIds.Count)
            throw new InvalidDataException("The local Prologue sprint export must contain all ten original rows.");
        var catalog = new Dictionary<int, SprintRow>();
        foreach (var row in input)
        {
            if (row is null || !SourceIds.Contains(row.RaceSourcePathId) || row.RaceType != 4 ||
                string.IsNullOrWhiteSpace(row.Name) || !catalog.TryAdd(row.RaceSourcePathId, row))
                throw new InvalidDataException("The local sprint export contains an unexpected source race.");
        }
        return new KotoOriginalSprintCatalog(catalog);
    }

    internal KotoRaceCourse Create(int sourceId, RaceId runtimeId, string routeId, string displayName)
    {
        if (!rows.TryGetValue(sourceId, out var row))
            throw new ArgumentOutOfRangeException(nameof(sourceId));
        if ((int)runtimeId <= 0 || string.IsNullOrWhiteSpace(routeId) || string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("A reserved race ID, route ID and visible race name are required.");
        if (row.Rounds != 0)
            throw new InvalidDataException($"The original {row.Name} is not exported as an ordinary open sprint.");
        if (row.StartGrid?.Length != 2 || row.Waypoints?.Length is not (>= 2 and <= 512) ||
            row.IntermediateGates?.Length is not (>= 1 and <= 16) || row.SectorIds?.Length is not (>= 1 and <= 32) ||
            row.Presentation is null || !float.IsFinite(row.AuthoredColliderWidth) || row.AuthoredColliderWidth is < 3f or > 80f ||
            !float.IsFinite(row.RacerPlayerPower) || row.RacerPlayerPower is <= 0f or > 2f ||
            row.UncoveredTriggerSamples?.Length != 0)
            throw new InvalidDataException($"The original {row.Name} export has an incomplete practice layout.");

        var sectors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sector in row.SectorIds)
            if (string.IsNullOrWhiteSpace(sector) || !sector.StartsWith("C1_AREA_", StringComparison.Ordinal) ||
                sector.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || !sectors.Add(sector))
                throw new InvalidDataException($"Invalid original sector in {row.Name}.");
        var waypoints = Array.ConvertAll(row.Waypoints, Vector);
        var gates = Array.ConvertAll(row.IntermediateGates, gate => Pose(gate).Position);
        return new KotoRaceCourse(runtimeId, displayName, routeId, Pose(row.StartStage), Pose(row.StartGrid[0]),
            Pose(row.StartGrid[1]), Pose(row.ReturnToDrive), Pose(row.Finish), Pose(row.FlybyPlacement),
            Pose(row.FlybyEnd), Pose(row.Presentation.Player), Pose(row.Presentation.Opponent),
            Pose(row.Presentation.DriveAway), Pose(row.Presentation.Outro), row.AuthoredColliderWidth * .5f,
            waypoints, row.SectorIds, gates, (RaceId)RaceId.MH_SprintTakaneDownhill,
            (car_AIRacer.RaceType)car_AIRacer.RaceType.sprint, 1, row.RacerPlayerPower);
    }

    internal KotoRaceCourse[] CreateOrdinaryRaces() => new[]
    {
        Create(40242, (RaceId)5603, "C1_Arakawa_Kiba_East", "Arakawa Bridge to Kiba East"),
        Create(43123, (RaceId)5604, "C1_Yumenoshima_Kiba_Tunnel", "Yumenoshima Park to Kiba Tunnel"),
        Create(40241, (RaceId)5605, "C1_Tomioka_Tatsumi", "Tomioka to Tatsumi"),
        Create(41200, (RaceId)5606, "C1_Toyosu_Tomioka", "Toyosu to Tomioka"),
        Create(41644, (RaceId)5607, "C1_Kiba_Ariake_Reverse", "Kiba to Ariake (Reverse)"),
        Create(CityEastLoopSourceId, (RaceId)CityEastLoopRaceId, "C1_City_East_Loop", "Koto City East Loop"),
        Create(41806, (RaceId)5609, "C1_Toyosu_Sumida", "Toyosu to Sumida Connection"),
    };

    /// <summary>Require the original imported collider at one of City East Loop's missing road samples.</summary>
    internal static bool HasCityEastRoad(Transform mapFrame)
    {
        if (!mapFrame || !mapFrame.gameObject.activeInHierarchy)
            return false;
        var original = mapFrame.Find("master-road/_COLLIDER.045 (1)");
        if (!original || original.gameObject.layer != 17 || !original.gameObject.activeInHierarchy)
            return false;
        var collider = original.GetComponent<MeshCollider>();
        if (!collider || !collider.enabled || collider.isTrigger || !collider.sharedMesh ||
            collider.sharedMesh.vertexCount != 1204 || collider.sharedMesh.subMeshCount != 1 ||
            collider.sharedMesh.GetIndexCount(0) != 2688)
            return false;

        // This point is on native mesh 700 and has no hits in the sector-only collision cache.
        var ray = new Ray(mapFrame.TransformPoint(new Vector3(-298.00866f, 7f, -2054.3027f)),
            mapFrame.TransformDirection(Vector3.down));
        return collider.Raycast(ray, out var hit, 5f) &&
            Mathf.Abs(mapFrame.InverseTransformPoint(hit.point).y - 4.383414f) <= .15f;
    }

    private static KotoRacePose Pose(PoseRow row)
    {
        if (row is null || !float.IsFinite(row.Yaw) || MathF.Abs(row.Yaw) > 360f)
            throw new InvalidDataException("Invalid original sprint stage pose.");
        return new KotoRacePose(Vector(row.Xyz), row.Yaw);
    }

    private static Vector3 Vector(float[] row)
    {
        if (row?.Length != 3 || !float.IsFinite(row[0]) || !float.IsFinite(row[1]) || !float.IsFinite(row[2]) ||
            MathF.Abs(row[0]) > 10000f || MathF.Abs(row[1]) > 500f || MathF.Abs(row[2]) > 10000f)
            throw new InvalidDataException("A local sprint coordinate is outside the C1 map.");
        return new Vector3 { x = row[0], y = row[1], z = row[2] };
    }

    private sealed class PoseRow
    {
        public float[] Xyz { get; set; }
        [JsonPropertyName("yaw_degrees")]
        public float Yaw { get; set; } = float.NaN;
    }

    private sealed class PresentationRow
    {
        public PoseRow Outro { get; set; }
        public PoseRow Player { get; set; }
        public PoseRow Opponent { get; set; }
        public PoseRow DriveAway { get; set; }
    }

    private sealed class SprintRow
    {
        public string Name { get; set; }
        public int RaceSourcePathId { get; set; }
        public int RaceType { get; set; }
        public int Rounds { get; set; } = -1;
        public PoseRow StartStage { get; set; }
        public PoseRow[] StartGrid { get; set; }
        public PoseRow ReturnToDrive { get; set; }
        public PoseRow Finish { get; set; }
        public PoseRow FlybyPlacement { get; set; }
        public PoseRow FlybyEnd { get; set; }
        public PresentationRow Presentation { get; set; }
        public float[][] Waypoints { get; set; }
        public PoseRow[] IntermediateGates { get; set; }
        public string[] SectorIds { get; set; }
        public float[][] UncoveredTriggerSamples { get; set; }
        public float AuthoredColliderWidth { get; set; }
        public float RacerPlayerPower { get; set; }
    }
}
