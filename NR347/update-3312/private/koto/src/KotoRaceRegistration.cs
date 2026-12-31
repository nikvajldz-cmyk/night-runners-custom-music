#nullable disable

using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using PlanetJem.Core;
using PlanetJem.Races;
using PlanetJem.Scenes;
using UnityEngine;
using Object = UnityEngine.Object;
using RegistryLookup = Il2CppSystem.Collections.Generic.Dictionary<PlanetJem.Races.RaceId, PlanetJem.Races.RaceHost>;

namespace NR.Koto;

internal readonly record struct KotoRacePose(Vector3 Position, float Yaw);

internal sealed class KotoRaceCourse
{
    internal readonly RaceId Id;
    internal readonly string Name;
    internal readonly string RouteId;
    internal readonly RaceId TemplateId;
    internal readonly car_AIRacer.RaceType RaceType;
    internal readonly int Rounds;
    internal readonly float PlayerPower;
    internal readonly KotoRacePose Stage;
    internal readonly KotoRacePose PlayerStart;
    internal readonly KotoRacePose OpponentStart;
    internal readonly KotoRacePose ReturnToDrive;
    internal readonly KotoRacePose Finish;
    internal readonly KotoRacePose FlybyPlacement;
    internal readonly KotoRacePose FlybyEnd;
    internal readonly KotoRacePose OutroPlayer;
    internal readonly KotoRacePose OutroOpponent;
    internal readonly KotoRacePose OutroDriveAway;
    internal readonly KotoRacePose? OutroCinematic;
    internal readonly float FinishHalfWidth;
    internal readonly Vector3[] Waypoints;
    internal readonly Vector3[] IntermediateGates;
    internal readonly string[] CorridorSectors;

    internal KotoRaceCourse(RaceId id, string name, string routeId, KotoRacePose stage, KotoRacePose playerStart,
        KotoRacePose opponentStart, KotoRacePose returnToDrive, KotoRacePose finish, KotoRacePose flybyPlacement,
        KotoRacePose flybyEnd, KotoRacePose outroPlayer, KotoRacePose outroOpponent, KotoRacePose outroDriveAway,
        KotoRacePose? outroCinematic, float finishHalfWidth, Vector3[] waypoints, string[] corridorSectors,
        Vector3[] intermediateGates = null, RaceId templateId = (RaceId)RaceId.MH_DragYaseonePass,
        car_AIRacer.RaceType raceType = (car_AIRacer.RaceType)car_AIRacer.RaceType.drag,
        int rounds = 3, float playerPower = .8f)
    {
        Id = id;
        Name = name;
        RouteId = routeId;
        TemplateId = templateId;
        RaceType = raceType;
        Rounds = rounds;
        PlayerPower = playerPower;
        Stage = stage;
        PlayerStart = playerStart;
        OpponentStart = opponentStart;
        ReturnToDrive = returnToDrive;
        Finish = finish;
        FlybyPlacement = flybyPlacement;
        FlybyEnd = flybyEnd;
        OutroPlayer = outroPlayer;
        OutroOpponent = outroOpponent;
        OutroDriveAway = outroDriveAway;
        OutroCinematic = outroCinematic;
        FinishHalfWidth = finishHalfWidth;
        Waypoints = waypoints;
        IntermediateGates = intermediateGates ?? Array.Empty<Vector3>();
        CorridorSectors = corridorSectors;
    }

    internal Vector3 Approach => (PlayerStart.Position + OpponentStart.Position) * .5f;

    internal static readonly KotoRaceCourse Arakawa = new(
        (RaceId)5601, "Arakawa Bridge Drag", "C1_Arakawa_Drag",
        new(new(-848.502f, 8.165f, -1612.829f), -152.2f),
        new(new(-848.833f, 9.138f, -1616.467f), -152.2f),
        new(new(-851.317f, 9.138f, -1615.157f), -152.2f),
        new(new(-844.690f, 8.564f, -1614.848f), -152.2f),
        new(new(-1585.332f, 17.302f, -2799.144f), -142.5f),
        new(new(-1594.100f, 17.793f, -2815.901f), -26.63781f),
        new(new(-1589.966f, 16.810f, -2811.295f), -52.61826f),
        new(new(-1594.100f, 17.793f, -2815.901f), -142.5f),
        new(new(-1589.966f, 16.810f, -2811.295f), -142.5f),
        new(new(-1597.271f, 16.810f, -2820.815f), -142.5f),
        null, 7.5f,
        new Vector3[]
        {
            new(-1017.181f, 0.715f, -1941.981f), new(-1180.089f, 1.332f, -2252.991f),
            new(-1249.813f, 5.981f, -2360.414f), new(-1367.864f, 16.237f, -2516.749f),
            new(-1583.430f, 17.103f, -2796.367f), new(-1677.877f, 13.602f, -2920.888f),
        },
        new[] { "C1_AREA_3", "C1_AREA_1,3", "C1_AREA_6,3" });

    // Legacy sharedassets0 race 40341. Its empty checkpoint array defers to the
    // actual final collider 42751 in race_checkpoints, which also holds both flyby references.
    internal static readonly KotoRaceCourse Toyosu = new(
        (RaceId)5602, "Toyosu Tunnel Drag", "C1_Toyosu_Drag",
        new(new(1970.957f, -29.257f, 921.283f), -88.89999f),
        new(new(1967.588f, -28.185f, 919.944f), -88.89999f),
        new(new(1967.643f, -28.185f, 922.751f), -88.89999f),
        new(new(1967.533f, -28.543f, 918.562f), -88.89999f),
        new(new(13.759f, 18.641f, 926.737f), -89.69998f),
        new(new(-5.044f, 19.132f, 923.015f), 26.1622f),
        new(new(1.125f, 18.149f, 922.508f), .18174f),
        new(new(1968.121f, -28.387f, 920.106f), -88.89999f),
        new(new(1970.408f, -28.387f, 922.525f), 91.10001f),
        new(new(2003.927f, -28.399f, 923.081f), 90.12118f),
        new KotoRacePose(new(1969.521f, -29.257f, 921.311f), -88.89999f), 8.2188f,
        new Vector3[]
        {
            new(1851.587f, -29.152f, 925.199f), new(1617.857f, -29.117f, 926.555f),
            new(1505.097f, -29.152f, 929.904f), new(1444.690f, -29.151f, 933.246f),
            new(1382.119f, -29.152f, 936.505f), new(1268.804f, -30.803f, 944.874f),
            new(1189.210f, -31.877f, 950.873f), new(1128.128f, -31.683f, 954.287f),
            new(1081.970f, -30.538f, 955.454f), new(1026.922f, -27.570f, 955.055f),
            new(951.940f, -22.827f, 953.749f), new(860.736f, -16.999f, 951.462f),
            new(711.645f, -7.353f, 944.526f), new(609.505f, -1.288f, 938.334f),
            new(457.256f, 5.715f, 929.218f), new(337.264f, 10.162f, 924.333f),
            new(241.032f, 13.035f, 922.506f), new(181.780f, 14.462f, 922.418f),
            new(104.806f, 15.867f, 923.449f), new(-15.877f, 18.092f, 927.579f),
            new(-67.460f, 18.943f, 925.823f),
        },
        new[] { "C1_AREA_TUNNEL_LOWER_CORNER_2", "C1_AREA_TUNNEL_LOWER_JCT", "C1_AREA_0,8", "C1_AREA_0" });

    internal static KotoRaceCourse[] Enabled { get; private set; } = new[] { Arakawa, Toyosu };

    internal static void UseOriginalSprints(KotoRaceCourse[] sprints)
    {
        var available = new KotoRaceCourse[sprints.Length + 2];
        available[0] = Arakawa;
        available[1] = Toyosu;
        sprints.CopyTo(available, 2);
        Enabled = available;
    }
}

/// <summary>
/// Registers an authored donor course in a caller-owned C1 map session.
/// Call on Unity's main thread. The caller retains C1 mapSpace while this lease is active.
/// </summary>
public sealed class KotoRaceRegistration : IDisposable
{
    public static readonly RaceId Id = KotoRaceCourse.Arakawa.Id;
    private const float PrototypeHalfWidth = 7.5f;

    private readonly RegistryLookup _lookup;
    private readonly GameObject _shelf;
    private readonly RaceDefinition _definition;
    private meetSpot _meetSpot;
    private bool _disposed;

    private KotoRaceRegistration(KotoRaceCourse course, RegistryLookup lookup, GameObject shelf, RaceDefinition definition, RaceHost prototype,
        float routeLength, float finishDistance, float finishError)
    {
        Course = course;
        _lookup = lookup;
        _shelf = shelf;
        _definition = definition;
        Prototype = prototype;
        RouteLength = routeLength;
        FinishDistance = finishDistance;
        FinishError = finishError;
    }

    // Exposed for diagnostics and the isolated caller's CanStart test.
    public RaceHost Prototype { get; }
    internal KotoRaceCourse Course { get; }
    public float RouteLength { get; }
    public float FinishDistance { get; }
    public float FinishError { get; }

    /// <summary>
    /// Installs a staged one-race definition. Does not start a race or edit a player save.
    /// </summary>
    public static KotoRaceRegistration Attach(SceneId sceneId, Transform kotoMapSpace, Action<string> trace = null)
        => Attach(KotoRaceCourse.Arakawa, sceneId, kotoMapSpace, trace);

    internal static KotoRaceRegistration Attach(KotoRaceCourse course, SceneId sceneId, Transform kotoMapSpace, Action<string> trace)
    {
        var id = course.Id;
        if ((int)sceneId == 0)
            throw new ArgumentException("A logical C1 scene ID is required.", nameof(sceneId));
        if (!kotoMapSpace)
            throw new ArgumentNullException(nameof(kotoMapSpace));

        trace?.Invoke($"attach: find the stock {course.RaceType} template");
        var registry = GameMaster.RaceRegistry;
        if (!registry || !registry.TryGetPrefab(course.TemplateId, out var stock) || !stock)
            throw new InvalidOperationException($"The stock {course.RaceType} template {course.TemplateId} is unavailable.");
        var definitions = RaceCatalog.definitions_;
        var lookup = registry.lookup_;
        if (definitions is null || lookup is null)
            throw new InvalidOperationException("The live native race catalogs are unavailable.");
        if (definitions.ContainsKey(id) || lookup.ContainsKey(id))
            throw new InvalidOperationException("The C1 race ID is already registered.");

        trace?.Invoke("attach: create the inactive donor prototype root");
        var shelf = new GameObject("C1 race prototype");
        shelf.SetActive(false);
        shelf.transform.SetParent(kotoMapSpace, false);

        bool definitionAdded = false;
        bool prefabAdded = false;
        try
        {
            trace?.Invoke($"attach: clone the stock {course.RaceType} host");
            var prototype = Object.Instantiate(stock, shelf.transform, false);
            if (!prototype)
                throw new InvalidOperationException("The stock race template could not be instantiated.");

            // The lab positions the native clone before allowing its normal Awake/Start sequence.
            prototype.gameObject.SetActive(false);
            trace?.Invoke("attach: relocate the stock staging and camera transforms");
            BindPlacement(course, prototype, kotoMapSpace);
            var (length, finishDistance, finishError) = BindCourse(course, prototype, kotoMapSpace, trace);
            prototype.roundCount_ = course.Rounds;

            trace?.Invoke("attach: publish the race definition");
            var definition = new RaceDefinition
            {
                Id = id,
                SceneId = sceneId,
                RaceType = course.RaceType,
                Name = course.Name,
                RacerPlayerPower = course.PlayerPower,
            };
            AddCatalogDefinition(definitions, id, definition);
            definitionAdded = true;

            var nativeScene = RaceCatalog.GetSceneId(id);
            var nativeType = RaceCatalog.GetRaceType(id);
            var nativeName = RaceCatalog.GetDisplayName(id);
            var nativePower = RaceCatalog.GetRacerPlayerPower(id);
            trace?.Invoke($"attach: native catalog id={(int)id} scene={(int)nativeScene} type={nativeType} name='{nativeName}' power={nativePower:F2}");
            if (nativeScene != sceneId || nativeType != definition.RaceType ||
                !string.Equals(nativeName, course.Name, StringComparison.Ordinal) ||
                Mathf.Abs(nativePower - definition.RacerPlayerPower) > .001f)
                throw new InvalidOperationException($"The native race catalog rejected {course.Name}.");

            trace?.Invoke("attach: add the prefab to the live registry lookup");
            lookup.Add(id, prototype);
            prefabAdded = true;
            var found = registry.TryGetPrefab(id, out var installed);
            trace?.Invoke($"attach: native prefab lookup found={found} handle={installed?.Pointer} expected={prototype.Pointer}");
            if (!found || installed is null || installed.Pointer != prototype.Pointer)
                throw new InvalidOperationException($"The native race registry did not return the staged prefab for {course.Name}.");

            trace?.Invoke("attach: finished");
            return new KotoRaceRegistration(course, lookup, shelf, definition, prototype, length, finishDistance, finishError);
        }
        catch
        {
            if (prefabAdded)
                lookup.Remove(id);
            if (definitionAdded)
                definitions.Remove(id);
            Object.Destroy(shelf);
            throw;
        }
    }

    /// <summary>Expose this one race in the current C1 Tatsumi PA.</summary>
    public void BindTatsumi(meetSpot tatsumi)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(KotoRaceRegistration));
        if (!tatsumi || (int)tatsumi.meetSpot_ID != (int)GodConstant.MeetSpots_All.tatsumiPA)
            throw new ArgumentException("The current meetspot must be Tatsumi PA.", nameof(tatsumi));

        RemoveMeetspotReference();
        if (tatsumi.race_general is null)
            tatsumi.race_general = new();
        if (!tatsumi.race_general.Contains(Course.Id))
            tatsumi.race_general.Add(Course.Id);
        _meetSpot = tatsumi;
    }

    /// <summary>
    /// Remove the prototype after leaving the race and before destroying C1 mapSpace.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        RemoveMeetspotReference();
        var id = Course.Id;
        if (_lookup.TryGetValue(id, out var prefab) && prefab?.Pointer == Prototype.Pointer)
            _lookup.Remove(id);
        var definitions = RaceCatalog.definitions_;
        if (definitions.ContainsKey(id) && RaceCatalog.GetSceneId(id) == _definition.SceneId &&
            RaceCatalog.GetRaceType(id) == _definition.RaceType &&
            string.Equals(RaceCatalog.GetDisplayName(id), _definition.Name, StringComparison.Ordinal))
            definitions.Remove(id);
        Object.Destroy(_shelf);
        _disposed = true;
    }

    // RaceDefinition is a boxed wrapper in the v111 interop assembly, but a 40-byte native struct.
    // The generated generic Add passes the box header. Supply the verified payload instead.
    private static unsafe void AddCatalogDefinition(
        Il2CppSystem.Collections.Generic.Dictionary<RaceId, RaceDefinition> definitions, RaceId id, RaceDefinition definition)
    {
        var nativeClass = definition.ObjectClass;
        var first = IL2CPP.GetIl2CppField(nativeClass, "Id");
        var scene = IL2CPP.GetIl2CppField(nativeClass, "SceneId");
        var last = IL2CPP.GetIl2CppField(nativeClass, "Name");
        if (first == IntPtr.Zero || scene == IntPtr.Zero || last == IntPtr.Zero ||
            IL2CPP.il2cpp_field_get_offset(first) != 16 || IL2CPP.il2cpp_field_get_offset(scene) != 20 ||
            IL2CPP.il2cpp_field_get_offset(last) != 48)
            throw new InvalidOperationException("Unexpected native RaceDefinition payload layout.");

        var method = IL2CPP.il2cpp_class_get_method_from_name(definitions.ObjectClass, "Add", 2);
        if (method == IntPtr.Zero)
            throw new InvalidOperationException("The live native race dictionary Add method is unavailable.");
        int key = (int)id;
        var payload = definition.Pointer + 16;
        if (Marshal.ReadInt32(payload) != key || Marshal.ReadInt32(payload, 4) != (int)definition.SceneId)
            throw new InvalidOperationException("The boxed race definition failed inline payload readback.");
        void** args = stackalloc void*[2] { &key, (void*)payload };
        IntPtr exception = IntPtr.Zero;
        IL2CPP.il2cpp_runtime_invoke(method, definitions.Pointer, args, ref exception);
        GC.KeepAlive(definition);
        Il2CppException.RaiseExceptionIfNecessary(exception);
    }

    private void RemoveMeetspotReference()
    {
        if (_meetSpot && _meetSpot.race_general is not null)
            _meetSpot.race_general.Remove(Course.Id);
        _meetSpot = null;
    }

    private static void BindPlacement(KotoRaceCourse course, RaceHost host, Transform map)
    {
        if (!host.route_ || !host.startGrid_ || !host.checkpoints_ ||
            !host.startObject_ || !host.returnToGameSpot_ || !host.finishFlybyPlacement_ ||
            !host.finishFlybyEnd_)
            throw new InvalidOperationException("The stock drag template lacks a required component.");

        var staging = host.startObject_;
        var spaces = staging.race_startSpaces;
        if (spaces is null || spaces.Length != 2 || !spaces[0] || !spaces[1])
            throw new InvalidOperationException("The stock drag template does not contain two start marks.");

        // Moving the staging hierarchy carries its intro cameras and crowd with it.
        Place(host, staging.transform, map, course.Stage);
        Place(host, spaces[0], map, course.PlayerStart);
        Place(host, spaces[1], map, course.OpponentStart);
        host.playerStartTarget_ = spaces[0];
        host.opponentStartTarget_ = spaces[1];
        Place(host, host.returnToGameSpot_, map, course.ReturnToDrive);
        if (host.finishMarker_)
            Place(host, host.finishMarker_.transform, map, course.Finish);
        Place(host, host.finishFlybyPlacement_, map, course.FlybyPlacement);
        Place(host, host.finishFlybyEnd_.transform, map, course.FlybyEnd);

        // These frames can be separate from the starting camera hierarchy.
        if (staging.finishCinematic)
            Place(host, staging.finishCinematic.transform, map, course.FlybyPlacement);
        if (staging.outroCinematic_1 && course.OutroCinematic is { } outro)
            Place(host, staging.outroCinematic_1.transform, map, outro);
        if (staging.outro_playerSpot)
            Place(host, staging.outro_playerSpot, map, course.OutroPlayer);
        if (staging.outro_opponentTargetSpot)
            Place(host, staging.outro_opponentTargetSpot.transform, map, course.OutroOpponent);
        if (staging.outro_opponentTargetSpot_DriveAway)
            Place(host, staging.outro_opponentTargetSpot_DriveAway, map, course.OutroDriveAway);

        if (!host.finishFlybyEnd_.GetComponent<Collider>())
            throw new InvalidOperationException("The cloned flyby end lacks a native collider.");
    }

    private static void Place(RaceHost owner, Transform target, Transform map, KotoRacePose pose)
    {
        if (!target.IsChildOf(owner.transform))
            throw new InvalidOperationException($"The stock transform {target.name} is shared outside the race template.");
        target.SetPositionAndRotation(map.TransformPoint(pose.Position), map.rotation * Quaternion.Euler(0f, pose.Yaw, 0f));
    }

    private static (float length, float distance, float gateError) BindCourse(
        KotoRaceCourse course, RaceHost host, Transform map, Action<string> trace)
    {
        var route = host.route_;
        var grid = host.startGrid_;
        var gates = host.checkpoints_;
        // The native gate resolver projects anchors in the race route frame.
        trace?.Invoke("course: align gate and route frames");
        gates.transform.SetPositionAndRotation(route.transform.position, route.transform.rotation);

        trace?.Invoke("course: fill stock route control lists");
        route.id_ = course.RouteId;
        route.controlPoints_ = new();
        route.controlLeftWidths_ = new();
        route.controlRightWidths_ = new();
        route.loop_ = false;
        route.bakedStepMeters_ = 2f;

        var midpoint = course.Approach;
        var halfWidth = course.RaceType == (car_AIRacer.RaceType)car_AIRacer.RaceType.sprint
            ? ((int)course.Id == KotoOriginalSprintCatalog.CityEastLoopRaceId ? 1.8f : 2f) : PrototypeHalfWidth;
        AppendPoint(route, map.TransformPoint(midpoint), halfWidth);
        AppendPoint(route, map.TransformPoint(Vector3.Lerp(midpoint, course.Waypoints[0], 0.05f)), halfWidth);
        foreach (var point in course.Waypoints)
            AppendPoint(route, map.TransformPoint(point), halfWidth);
        trace?.Invoke("course: rebuild the stock route");
        route.Rebuild();
        if (!route.HasBakedPath || route.Length * route.transform.lossyScale.x < 1200f)
            throw new InvalidOperationException($"The native spline failed to bake for {course.Name}.");

        trace?.Invoke($"course: route rebuilt, {route.Length:F1} m; prepare the stock grid list");
        grid.route_ = route;
        grid.points_ = new();
        AddSlot(grid, map, course.PlayerStart, (RaceStartSlotMask)RaceStartSlotMask.Player, trace);
        AddSlot(grid, map, course.OpponentStart, (RaceStartSlotMask)RaceStartSlotMask.Ai, trace);
        trace?.Invoke("course: read back both grid points and role masks");
        VerifySlot(grid, 0, map.TransformPoint(course.PlayerStart.Position));
        VerifySlot(grid, 1, map.TransformPoint(course.OpponentStart.Position));
        if (grid.points_.Count != 2 ||
            grid.points_[0].slotMask_ != (RaceStartSlotMask)RaceStartSlotMask.Player ||
            grid.points_[1].slotMask_ != (RaceStartSlotMask)RaceStartSlotMask.Ai)
            throw new InvalidOperationException("The native grid did not retain one player slot and one AI slot.");

        trace?.Invoke("course: project the donor finish onto the baked path");
        var worldFinish = map.TransformPoint(course.Finish.Position);
        var (distance, drift) = ProjectOntoBake(route, worldFinish);
        if (drift > 4f || distance < route.Length * 0.7f || distance >= route.Length)
            throw new InvalidOperationException($"The finish does not lie near the expected race spline ({drift:F2} m).");

        trace?.Invoke($"course: finish projection at {distance:F1} m, anchor drift {drift:F2} m; stage the ordered gates");
        gates.route_ = route;
        gates.checkpoints_ = new();
        var previousGate = 0f;
        foreach (var gate in course.IntermediateGates)
        {
            var anchor = map.TransformPoint(gate);
            var (gateDistance, gateDrift) = ProjectOntoBake(route, anchor);
            if (gateDrift > 4f || gateDistance <= previousGate + 1f || gateDistance >= distance - 1f)
                throw new InvalidOperationException($"An intermediate {course.Name} gate is displaced or out of order.");
            AddGate(gates, route, anchor, gateDistance, PrototypeHalfWidth, false, trace);
            previousGate = gateDistance;
        }
        AddGate(gates, route, worldFinish, distance, course.FinishHalfWidth, true, trace);

        trace?.Invoke("course: read back finish fields and compute the canonical gate");
        if (!TryGetFinishWorldPoints(gates, out var left, out var right, out var forward))
            throw new InvalidOperationException("The native checkpoint system did not resolve the finish.");
        var gateError = Vector3.Distance((left + right) * 0.5f, worldFinish);
        var firstBend = map.TransformDirection(Quaternion.Euler(0f, course.Finish.Yaw, 0f) * Vector3.forward);
        if (gateError > 5f || Vector3.Dot(firstBend, forward.normalized) < 0.8f)
            throw new InvalidOperationException($"The native finish was displaced or reversed ({gateError:F2} m).");
        return (route.Length, distance, gateError);
    }

    private static void AddGate(RaceCheckpoints gates, RaceRoute route, Vector3 anchor, float distance,
        float halfWidth, bool finish, Action<string> trace)
    {
        var checkpoint = new RaceCheckpoint();
        SetInlineVector(checkpoint, "anchor_", "distance_", route.transform.InverseTransformPoint(anchor), trace);
        checkpoint.distance_ = distance;
        checkpoint.leftWidth_ = halfWidth;
        checkpoint.rightWidth_ = halfWidth;
        checkpoint.kind_ = finish ? (RaceCheckpointKind)RaceCheckpointKind.Finish : (RaceCheckpointKind)RaceCheckpointKind.Checkpoint;
        gates.checkpoints_.Add(checkpoint);
    }

    private static void AppendPoint(RaceRoute route, Vector3 point, float halfWidth)
    {
        route.controlPoints_.Add(route.transform.InverseTransformPoint(point));
        route.controlLeftWidths_.Add(halfWidth);
        route.controlRightWidths_.Add(halfWidth);
    }

    private static void AddSlot(RaceStartGrid grid, Transform map, KotoRacePose pose, RaceStartSlotMask slot, Action<string> trace)
    {
        Vector3 worldForward = map.TransformDirection(Quaternion.Euler(0f, pose.Yaw, 0f) * Vector3.forward);
        Vector3 localForward = grid.transform.InverseTransformDirection(worldForward);
        trace?.Invoke($"course: construct the {slot} grid point");
        var point = new RaceStartGridPoint();
        SetInlineVector(point, "localPosition_", "localYawDegrees_",
            grid.transform.InverseTransformPoint(map.TransformPoint(pose.Position)), trace);
        trace?.Invoke($"course: write {slot} rotation and mask");
        point.localYawDegrees_ = Mathf.Atan2(localForward.x, localForward.z) * Mathf.Rad2Deg;
        point.slotMask_ = slot;
        grid.points_.Add(point);
        trace?.Invoke($"course: added the {slot} grid point");
    }

    private static void VerifySlot(RaceStartGrid grid, int index, Vector3 location)
    {
        if (!TryGetGridWorldPosition(grid, index, out var pose) || Vector3.Distance(pose, location) > 0.2f)
            throw new InvalidOperationException($"The native grid altered the donor position of slot {index}.");
    }

    // The v111 bindings treat these inline vectors as references. Both verified native layouts
    // place three Single fields at object offsets 16, 20 and 24, immediately before another Single.
    private static void SetInlineVector(Il2CppObjectBase owner, string name, string nextField, Vector3 value, Action<string> trace)
    {
        trace?.Invoke($"course: resolve native field offsets for {name}/{nextField}");
        var address = GetInlineVectorAddress(owner, name, nextField);
        trace?.Invoke($"course: write three IEEE-754 cells for {name}");
        Marshal.WriteInt32(address, 0, BitConverter.SingleToInt32Bits(value.x));
        Marshal.WriteInt32(address, 4, BitConverter.SingleToInt32Bits(value.y));
        Marshal.WriteInt32(address, 8, BitConverter.SingleToInt32Bits(value.z));
        var actual = ReadVector(address);
        if (actual.x != value.x || actual.y != value.y || actual.z != value.z)
            throw new InvalidOperationException($"The native vector write did not round-trip for {name}.");
        trace?.Invoke($"course: field {name} round-tripped {actual:F3}");
    }

    internal static bool TryGetGridWorldPosition(RaceStartGrid grid, int index, out Vector3 position)
        => TryGetGridWorldPose(grid, index, out position, out _);

    internal static bool TryGetGridWorldPose(RaceStartGrid grid, int index, out Vector3 position, out Quaternion rotation)
    {
        position = default;
        rotation = default;
        var points = grid.points_;
        if (points is null || index < 0 || index >= points.Count || points[index] is not { } point)
            return false;
        var local = ReadVector(GetInlineVectorAddress(point, "localPosition_", "localYawDegrees_"));
        position = grid.transform.TransformPoint(local);
        rotation = grid.transform.rotation * Quaternion.Euler(0f, point.localYawDegrees_, 0f);
        return IsFinite(position) && float.IsFinite(point.localYawDegrees_);
    }

    internal static bool TryGetFinishWorldPoints(RaceCheckpoints gates, out Vector3 left, out Vector3 right, out Vector3 forward)
        => TryGetGateWorldPoints(gates, gates.checkpoints_?.Count - 1 ?? -1, true, out left, out right, out forward);

    internal static bool TryGetGateWorldPoints(RaceCheckpoints gates, int gateIndex, bool mustBeFinish,
        out Vector3 left, out Vector3 right, out Vector3 forward)
    {
        left = right = forward = default;
        var checkpoints = gates.checkpoints_;
        var expectedKind = mustBeFinish ? (RaceCheckpointKind)RaceCheckpointKind.Finish : (RaceCheckpointKind)RaceCheckpointKind.Checkpoint;
        if (checkpoints is null || gateIndex < 0 || gateIndex >= checkpoints.Count ||
            checkpoints[gateIndex] is not { } gate || gate.kind_ != expectedKind)
            return false;

        var anchor = ReadVector(GetInlineVectorAddress(gate, "anchor_", "distance_"));
        var route = gates.route_;
        var bake = route.bake_;
        var distances = bake.Distances;
        var positions = bake.Positions;
        var sampleDistances = distances._items;
        var samples = positions._items;
        var widthLeft = gate.leftWidth_;
        var widthRight = gate.rightWidth_;
        var desired = gate.distance_;
        if (!IsFinite(anchor) || !float.IsFinite(desired) || widthLeft <= 0f || widthRight <= 0f ||
            distances.Count != positions.Count || distances.Count < 2)
            return false;

        for (var index = 1; index < positions.Count; index++)
        {
            var before = sampleDistances[index - 1];
            var after = sampleDistances[index];
            if (desired > after || after <= before)
                continue;
            var a = route.transform.TransformPoint(samples[index - 1]);
            var b = route.transform.TransformPoint(samples[index]);
            forward = (b - a).normalized;
            var sideways = Vector3.Cross(Vector3.up, forward).normalized;
            var center = Vector3.Lerp(a, b, Mathf.InverseLerp(before, after, desired));
            if (Vector3.Distance(center, route.transform.TransformPoint(anchor)) > 4f ||
                sideways.sqrMagnitude < .5f)
                return false;
            left = center - sideways * widthLeft;
            right = center + sideways * widthRight;
            return IsFinite(left) && IsFinite(right);
        }
        return false;
    }

    private static IntPtr GetInlineVectorAddress(Il2CppObjectBase owner, string name, string nextField)
    {
        var ownerClass = owner.ObjectClass;
        var field = IL2CPP.GetIl2CppField(ownerClass, name);
        var following = IL2CPP.GetIl2CppField(ownerClass, nextField);
        if (field == IntPtr.Zero || following == IntPtr.Zero ||
            IL2CPP.il2cpp_field_get_offset(field) != 16 || IL2CPP.il2cpp_field_get_offset(following) != 28)
            throw new InvalidOperationException($"Unexpected native inline vector layout for {name}.");
        return owner.Pointer + 16;
    }

    private static Vector3 ReadVector(IntPtr address) => new(
        BitConverter.Int32BitsToSingle(Marshal.ReadInt32(address, 0)),
        BitConverter.Int32BitsToSingle(Marshal.ReadInt32(address, 4)),
        BitConverter.Int32BitsToSingle(Marshal.ReadInt32(address, 8)));

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

    private static (float distance, float drift) ProjectOntoBake(RaceRoute route, Vector3 world)
    {
        var offsets = route.bake_.Distances;
        var positions = route.bake_.Positions;
        var samples = positions._items;
        var distances = offsets._items;
        float nearestSqr = float.PositiveInfinity;
        float nearestDistance = 0f;
        for (int i = 0; i + 1 < positions.Count; ++i)
        {
            var a = route.transform.TransformPoint(samples[i]);
            var b = route.transform.TransformPoint(samples[i + 1]);
            var segment = b - a;
            if (segment.sqrMagnitude < 0.0001f)
                continue;
            float along = Mathf.Clamp01(Vector3.Dot(world - a, segment) / segment.sqrMagnitude);
            float squared = (world - (a + along * segment)).sqrMagnitude;
            if (squared >= nearestSqr)
                continue;
            nearestSqr = squared;
            nearestDistance = Mathf.Lerp(distances[i], distances[i + 1], along);
        }

        return (nearestDistance, Mathf.Sqrt(nearestSqr));
    }
}
