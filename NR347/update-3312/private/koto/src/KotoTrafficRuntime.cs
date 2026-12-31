using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BepInEx.Logging;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using PlanetJem.Roads;
using PlanetJem.Roads.Traffic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NR.Koto;

internal sealed class KotoTrafficRuntime : IDisposable
{
    private const string GraphName = "koto-traffic-graph.json";
    private const int RoadPhysicsMask = 1 << 17;
    private const int VehicleBudget = 12;
    private const float GroundProbeInterval = .3f;

    private readonly ManualLogSource log;
    private readonly Lane[] lanes;
    private readonly Dictionary<int, (float Since, int Checks)> unsupported = new();
    private readonly HashSet<int> observed = new();
    private readonly Dictionary<int, Vector3> groundedPositions = new();
    private readonly HashSet<int> activeIds = new();
    private readonly List<TrafficVehicle> toRecycle = new();
    private TrafficCoordinator stock;
    private RoadNetwork stockNetwork;
    private RCC_CarControllerV3 stockFocus;
    private RoadNetwork network;
    private RoadType mainRoad;
    private RoadType linkRoad;
    private bool captured;
    private bool stockEnabled;
    private bool stockAutoSpawn;
    private int stockDesired;
    private int stockMaximum;
    private float stockSpawnMin;
    private float stockSpawnMax;
    private bool installed;
    private bool paused;
    private bool unavailable;
    private float nextGroundProbe;
    private float nextReport;
    private int activeLaneCount;
    private int activeVehicleCount;
    private int lastMovingId;
    private Vector3 lastMovingDonorPosition;
    private Vector3 lastMovingDonorDirection;
    private Vector3 lastMovingGroundPosition;
    private int lastMovingLane = -1;
    private float lastMovingSpeed;

    private sealed class SerializedGraph
    {
        public int SchemaVersion { get; set; }
        public SerializedLane[] Lanes { get; set; }
    }

    private sealed class SerializedLane
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public bool Spawn { get; set; }
        public float[][] Points { get; set; }
        public int[] Successors { get; set; }
    }

    private sealed class Lane
    {
        public Lane(int id, bool spawn, Vector3[] points, int[] successors)
        {
            Id = id;
            Spawn = spawn;
            Points = points;
            Successors = successors;
        }

        public int Id { get; }
        public bool Spawn { get; }
        public Vector3[] Points { get; }
        public int[] Successors { get; }
    }

    internal int ObservedCars { get; private set; }
    internal int OncomingCars { get; private set; }

    internal readonly struct KotoTrafficHealth
    {
        internal KotoTrafficHealth(int laneCount, int activeCars, int groundedMovingCars, int oncomingMovingCars,
            int lastMovingId, Vector3 lastMovingDonorPosition, Vector3 lastMovingDonorDirection,
            Vector3 lastMovingGroundPosition, int lastMovingLane, float lastMovingSpeedMps)
        {
            LaneCount = laneCount;
            ActiveCars = activeCars;
            GroundedMovingCars = groundedMovingCars;
            OncomingMovingCars = oncomingMovingCars;
            LastMovingId = lastMovingId;
            LastMovingDonorPosition = lastMovingDonorPosition;
            LastMovingDonorDirection = lastMovingDonorDirection;
            LastMovingGroundPosition = lastMovingGroundPosition;
            LastMovingLane = lastMovingLane;
            LastMovingSpeedMps = lastMovingSpeedMps;
        }

        public int LaneCount { get; }
        public int ActiveCars { get; }
        public int GroundedMovingCars { get; }
        public int OncomingMovingCars { get; }
        public int LastMovingId { get; }
        public Vector3 LastMovingDonorPosition { get; }
        public Vector3 LastMovingDonorDirection { get; }
        public Vector3 LastMovingGroundPosition { get; }
        public int LastMovingLane { get; }
        public float LastMovingSpeedMps { get; }
    }

    internal KotoTrafficHealth Snapshot() => new(activeLaneCount, activeVehicleCount, ObservedCars, OncomingCars,
        lastMovingId, lastMovingDonorPosition, lastMovingDonorDirection, lastMovingGroundPosition, lastMovingLane, lastMovingSpeed);

    internal static KotoTrafficRuntime Create(string contentDirectory, ManualLogSource log)
    {
        var path = Path.Combine(contentDirectory, GraphName);
        if (!File.Exists(path))
        {
            log.LogInfo("KOTO TRAFFIC: the traffic graph is missing from Content. Rebuild the cache from the original Prologue ZIP.");
            return null;
        }

        try
        {
            var graph = JsonSerializer.Deserialize<SerializedGraph>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (graph?.SchemaVersion != 1 || graph.Lanes is not { Length: 287 })
                throw new InvalidDataException("Expected the 287-lane Prologue road graph.");
            var decoded = new List<Lane>(graph.Lanes.Length);
            var ids = new HashSet<int>();
            foreach (var row in graph.Lanes)
            {
                if (row is null || row.Id <= 0 || !ids.Add(row.Id) || string.IsNullOrWhiteSpace(row.Name) ||
                    row.Points is not { Length: >= 2 and <= 160 } || row.Successors is not { Length: <= 12 })
                    throw new InvalidDataException("Invalid lane in the Prologue road graph.");

                var points = new List<Vector3>(row.Points.Length);
                foreach (var point in row.Points)
                {
                    if (point is not { Length: 3 } || point.Any(v => !float.IsFinite(v) || Math.Abs(v) > 10000f))
                        throw new InvalidDataException($"Invalid position in Koto traffic lane {row.Id}.");
                    var current = new Vector3(point[0], point[1], point[2]);
                    if (points.Count == 0 || (points[^1] - current).sqrMagnitude > .04f)
                        points.Add(current);
                }
                if (points.Count < 2) throw new InvalidDataException($"Koto traffic lane {row.Id} does not move.");
                for (int i = 1; i < points.Count; i++)
                    if ((points[i] - points[i - 1]).sqrMagnitude > 70f * 70f)
                        throw new InvalidDataException($"Koto traffic lane {row.Id} has an unsupported discontinuity.");
                decoded.Add(new Lane(row.Id, row.Spawn, points.ToArray(), row.Successors));
            }
            foreach (var lane in decoded)
                if (lane.Successors.Any(id => id == lane.Id || !ids.Contains(id)))
                    throw new InvalidDataException($"Invalid successor in Koto traffic lane {lane.Id}.");
            log.LogInfo($"KOTO TRAFFIC: read {decoded.Count} directed original lanes from local Content.");
            return new KotoTrafficRuntime(decoded.ToArray(), log);
        }
        catch (Exception error)
        {
            log.LogError($"KOTO TRAFFIC: could not read the local traffic graph: {error.Message}");
            return null;
        }
    }

    private KotoTrafficRuntime(Lane[] lanes, ManualLogSource log)
    {
        this.lanes = lanes;
        this.log = log;
    }

    // Capture before HideMapForInstanceAsync mutates the coordinator.
    internal void CaptureHaruna()
    {
        var current = TrafficCoordinator.Instance;
        if (unavailable || !current || !current.Network || captured) return;

        stock = current;
        stockNetwork = current.Network;
        stockFocus = current.FocusOverride;
        stockEnabled = current.IsTrafficEnabled;
        stockAutoSpawn = current.autoSpawn_;
        stockDesired = current.desiredNearbyTraffic_;
        stockMaximum = current.maxActiveTraffic_;
        stockSpawnMin = current.spawnRadiusMin_;
        stockSpawnMax = current.spawnRadiusMax_;
        captured = true;
    }

    internal void Tick(Transform mapFrame, RCC_CarControllerV3 player)
    {
        if (unavailable || !mapFrame || !mapFrame.gameObject.activeInHierarchy || !player) return;
        if (!captured) CaptureHaruna();
        if (!captured || !stock || !stock.trafficPool_ || !stockEnabled || !stockAutoSpawn || stockDesired <= 0) return;
        if (stock != TrafficCoordinator.Instance)
        {
            Suspend();
            return;
        }

        try
        {
            if (!installed)
                InstallNetwork(mapFrame, player);
            else if (paused || !stock.IsTrafficEnabled)
            {
                stock.FocusOverride = player;
                stock.SetTrafficEnabled(true, false);
                paused = false;
            }
            else if (stock.FocusOverride != player)
                stock.FocusOverride = player;

            var now = Time.unscaledTime;
            if (now < nextGroundProbe) return;
            nextGroundProbe = now + GroundProbeInterval;
            CheckVehicles(mapFrame, player, now);
        }
        catch (Exception error)
        {
            log.LogError($"KOTO TRAFFIC: native traffic suspended after an error: {error}");
            unavailable = true;
            Suspend();
        }
    }

    internal void Pause()
    {
        if (!installed || !stock || stock.Network != network || paused && !stock.IsTrafficEnabled) return;
        stock.SetTrafficEnabled(false, true);
        paused = true;
        activeVehicleCount = 0;
        unsupported.Clear();
        groundedPositions.Clear();
    }

    internal void Suspend()
    {
        try
        {
            if (installed && stock && stock.Network == network)
            {
                stock.SetTrafficEnabled(false, true);
                stock.network_ = stockNetwork;
                stock.FocusOverride = stockFocus ? stockFocus : null;
                stock.autoSpawn_ = stockAutoSpawn;
                stock.desiredNearbyTraffic_ = stockDesired;
                stock.maxActiveTraffic_ = stockMaximum;
                stock.spawnRadiusMin_ = stockSpawnMin;
                stock.spawnRadiusMax_ = stockSpawnMax;
                stock.EnsureSnapshot(true);
                stock.SetTrafficEnabled(stockEnabled, false);
                log.LogInfo("KOTO TRAFFIC: restored the stock Haruna traffic network and settings.");
            }
        }
        catch (Exception error)
        {
            log.LogError($"KOTO TRAFFIC: could not restore the native traffic snapshot: {error}");
        }
        finally
        {
            if (network) network.gameObject.SetActive(false);
            stock = null;
            stockNetwork = null;
            stockFocus = null;
            captured = false;
            installed = false;
            paused = false;
            activeLaneCount = 0;
            activeVehicleCount = 0;
            unsupported.Clear();
            groundedPositions.Clear();
        }
    }

    public void Dispose()
    {
        Suspend();
        if (network) Object.Destroy(network.gameObject);
        if (mainRoad) Object.Destroy(mainRoad);
        if (linkRoad) Object.Destroy(linkRoad);
    }

    private void InstallNetwork(Transform mapFrame, RCC_CarControllerV3 player)
    {
        if (!network || network.transform.parent != mapFrame)
        {
            if (network) Object.Destroy(network.gameObject);
            if (mainRoad) Object.Destroy(mainRoad);
            if (linkRoad) Object.Destroy(linkRoad);
            network = BuildNetwork(mapFrame);
        }
        network.gameObject.SetActive(true);
        stock.SetTrafficEnabled(false, true);
        installed = true;
        stock.network_ = network;
        stock.FocusOverride = player;
        stock.desiredNearbyTraffic_ = Math.Clamp(stockDesired, 1, VehicleBudget);
        stock.maxActiveTraffic_ = Math.Clamp(stockMaximum, stock.desiredNearbyTraffic_, VehicleBudget);
        stock.spawnRadiusMin_ = Mathf.Clamp(stockSpawnMin, 44f, 86f);
        stock.spawnRadiusMax_ = Mathf.Clamp(stockSpawnMax, 185f, 320f);
        stock.EnsureSnapshot(true);
        if (stock.Snapshot == null || stock.Snapshot.LaneCount < lanes.Length || stock.Network != network)
            throw new InvalidOperationException("The native coordinator rejected the Koto road graph.");
        stock.SetTrafficEnabled(true, false);
        ObservedCars = 0;
        OncomingCars = 0;
        activeLaneCount = stock.Snapshot.LaneCount;
        lastMovingId = 0;
        lastMovingDonorPosition = Vector3.zero;
        lastMovingDonorDirection = Vector3.zero;
        lastMovingGroundPosition = Vector3.zero;
        lastMovingLane = -1;
        lastMovingSpeed = 0f;
        nextGroundProbe = 0f;
        nextReport = Time.unscaledTime + 5f;
        observed.Clear();
        log.LogInfo($"KOTO TRAFFIC: native coordinator is using {stock.Snapshot.LaneCount} lane paths and a {stock.maxActiveTraffic_}-car limit.");
    }

    private RoadNetwork BuildNetwork(Transform mapFrame)
    {
        var root = new GameObject("NR Koto Traffic Roads");
        root.SetActive(false);
        root.transform.SetParent(mapFrame, false);
        try
        {
            var result = root.AddComponent<RoadNetwork>();
            result.networkId_ = "nr.koto.authored.traffic";
            result.drivingSide_ = (RoadDrivingSide)RoadDrivingSide.LeftHand;
            result.nodeSnapRadius_ = 0.5f;
            mainRoad = CreateRoadType("Koto one-way lane", 74f);
            linkRoad = CreateRoadType("Koto one-way link", 55f);

            var byId = lanes.ToDictionary(lane => lane.Id);
            var ends = new Dictionary<int, (RoadNode Start, RoadNode End)>();
            var nodes = new List<RoadNode>();
            var segments = new List<RoadSegment>();
            foreach (var lane in lanes)
            {
                var start = CreateNode(root.transform, lane.Id + " start", lane.Points[0]);
                var end = CreateNode(root.transform, lane.Id + " end", lane.Points[^1]);
                nodes.Add(start);
                nodes.Add(end);
                ends.Add(lane.Id, (start, end));
                segments.Add(CreateSegment(root.transform, $"lane-{lane.Id}", mainRoad, start, end, lane.Points, lane.Spawn));
            }

            var links = 0;
            foreach (var lane in lanes)
            {
                foreach (var successor in lane.Successors)
                {
                    var following = byId[successor];
                    // Join only short, forward-facing gaps. The other endpoints terminate and can recycle traffic.
                    if (!TryBuildLink(lane, following, out var path)) continue;
                    segments.Add(CreateSegment(root.transform, $"link-{lane.Id}-{successor}", linkRoad,
                        ends[lane.Id].End, ends[successor].Start, path, false));
                    links++;
                }
            }

            result.nodes_ = new Il2CppReferenceArray<RoadNode>(nodes.ToArray());
            result.segments_ = new Il2CppReferenceArray<RoadSegment>(segments.ToArray());
            root.SetActive(true);
            result.RebuildAll();
            if (result.segments_.Length != segments.Count || result.nodes_.Length != nodes.Count)
                throw new InvalidOperationException("The stock road network changed the registered Koto lanes.");
            log.LogInfo($"KOTO TRAFFIC: adapted {lanes.Length} authored lane splines and {links} short authored links.");
            return result;
        }
        catch
        {
            Object.Destroy(root);
            if (mainRoad) Object.Destroy(mainRoad);
            if (linkRoad) Object.Destroy(linkRoad);
            throw;
        }
    }

    private static RoadType CreateRoadType(string label, float limit)
    {
        var type = ScriptableObject.CreateInstance<RoadType>();
        if (!type) throw new InvalidOperationException("Unity did not create the native one-way road type.");
        type.name = label;
        type.forwardLanes_ = 1;
        type.backwardLanes_ = 0;
        type.laneWidth_ = 3.4f;
        type.speedLimitKmh_ = limit;
        type.allowLaneChangeByDefault_ = false;
        return type;
    }

    private static RoadNode CreateNode(Transform network, string id, Vector3 local)
    {
        var node = new GameObject(id).AddComponent<RoadNode>();
        node.transform.SetParent(network, false);
        node.transform.localPosition = local;
        node.id_ = id;
        node.connectionMode_ = (NodeConnectionMode)NodeConnectionMode.Auto;
        node.allowUTurn_ = false;
        node.allowLeft_ = true;
        node.allowRight_ = true;
        node.allowStraight_ = true;
        return node;
    }

    private static RoadSegment CreateSegment(Transform network, string id, RoadType type, RoadNode start,
        RoadNode end, Vector3[] local, bool spawn)
    {
        var segment = new GameObject(id).AddComponent<RoadSegment>();
        segment.transform.SetParent(network, false);
        segment.id_ = id;
        segment.roadType_ = type;
        segment.startNode_ = start;
        segment.endNode_ = end;
        segment.bakedStepMeters_ = 4f;
        segment.desiredTrafficCount_ = 3;
        if (!spawn)
        {
            var exclusion = new SegmentTrafficRestriction();
            exclusion.Configure(0f, 10000f, (SegmentRestriction)SegmentRestriction.NoSpawn);
            var restrictions = new Il2CppSystem.Collections.Generic.List<SegmentTrafficRestriction>();
            restrictions.Add(exclusion);
            segment.trafficRestrictions_ = restrictions;
        }
        var points = new Il2CppSystem.Collections.Generic.List<Vector3>();
        for (int i = 1; i + 1 < local.Length; i++) points.Add(local[i]);
        segment.controlPoints_ = points;
        return segment;
    }

    private static bool TryBuildLink(Lane from, Lane to, out Vector3[] path)
    {
        path = null;
        Vector3 a = from.Points[^1], b = to.Points[0];
        Vector3 delta = b - a;
        float gap = delta.magnitude;
        if (gap < .5f || gap > 26f || Mathf.Abs(delta.y) > gap * .13f) return false;
        Vector3 tail = (a - from.Points[^2]).normalized;
        Vector3 lead = (to.Points[1] - b).normalized;
        if (Vector3.Dot(tail, delta.normalized) < .8f || Vector3.Dot(lead, delta.normalized) < .8f || Vector3.Dot(tail, lead) < .78f)
            return false;
        path = new[] { a, a + tail * (gap / 3f), b - lead * (gap / 3f), b };
        return true;
    }

    private void CheckVehicles(Transform mapFrame, RCC_CarControllerV3 player, float now)
    {
        var live = stock.activeVehicles_;
        if (live == null) return;
        var count = live.Count;
        var playerPosition = player.transform.position;
        var playerDirection = player.transform.forward;
        activeIds.Clear();
        toRecycle.Clear();
        for (int i = 0; i < count; i++)
        {
            var car = live[i];
            if (!car || !car.gameObject.activeInHierarchy) continue;
            var id = car.GetInstanceID();
            activeIds.Add(id);
            var position = car.transform.position;
            var hasRoad = OnDonorRoad(mapFrame, position, out var groundPosition);
            if (hasRoad)
            {
                unsupported.Remove(id);
                if (groundedPositions.TryGetValue(id, out var previousPosition) &&
                    (position - previousPosition).sqrMagnitude is > .09f and < 400f &&
                    car.Driver && car.Driver.SpeedMps > 1f)
                {
                    var direction = (position - previousPosition).normalized;
                    lastMovingId = id;
                    lastMovingDonorPosition = mapFrame.InverseTransformPoint(position);
                    lastMovingDonorDirection = mapFrame.InverseTransformDirection(direction);
                    lastMovingGroundPosition = mapFrame.InverseTransformPoint(groundPosition);
                    lastMovingLane = car.Driver.LaneIndex;
                    lastMovingSpeed = car.Driver.SpeedMps;
                    if (observed.Add(id))
                    {
                        ObservedCars++;
                        var opposing = Vector3.Dot(playerDirection, direction) < -.55f &&
                            Mathf.Abs(position.y - playerPosition.y) < 8f;
                        if (opposing) OncomingCars++;
                        if (ObservedCars == 1 || opposing && OncomingCars == 1)
                            log.LogInfo($"KOTO TRAFFIC: native car {id} is moving on donor road at {lastMovingSpeed:F1} m/s, oncoming={opposing}.");
                    }
                }
                groundedPositions[id] = position;
                continue;
            }
            groundedPositions.Remove(id);
            if (!unsupported.TryGetValue(id, out var previous))
                unsupported.Add(id, (now, 1));
            else if (now - previous.Since >= .36f && previous.Checks >= 2)
                toRecycle.Add(car);
            else
                unsupported[id] = (previous.Since, previous.Checks + 1);
        }

        foreach (var id in unsupported.Keys.Where(id => !activeIds.Contains(id)).ToArray()) unsupported.Remove(id);
        foreach (var id in groundedPositions.Keys.Where(id => !activeIds.Contains(id)).ToArray()) groundedPositions.Remove(id);
        foreach (var vehicle in toRecycle) if (vehicle) stock.RecycleVehicle(vehicle);
        activeVehicleCount = live.Count;
        if (now < nextReport) return;
        nextReport = now + 15f;
        log.LogInfo($"KOTO TRAFFIC: {live.Count} native cars active; {ObservedCars} drove on the original road, {OncomingCars} seen in the opposing direction.");
    }

    private static bool OnDonorRoad(Transform mapFrame, Vector3 position, out Vector3 groundPosition)
    {
        groundPosition = Vector3.zero;
        var bestGap = float.PositiveInfinity;
        var hits = Physics.RaycastAll(position + Vector3.up * 3.5f, Vector3.down, 8.5f,
            RoadPhysicsMask, (QueryTriggerInteraction)QueryTriggerInteraction.Ignore);
        foreach (var hit in hits)
        {
            if (!hit.collider || hit.normal.y <= .4f || !hit.collider.transform.IsChildOf(mapFrame)) continue;
            var gap = Mathf.Abs(hit.point.y - position.y);
            if (gap >= 3.6f || gap >= bestGap) continue;
            bestGap = gap;
            groundPosition = hit.point;
        }
        return float.IsFinite(bestGap);
    }
}
