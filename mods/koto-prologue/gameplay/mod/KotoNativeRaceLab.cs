#nullable disable

using System;
using PlanetJem.Core;
using PlanetJem.Races;
using PlanetJem.Scenes;
using UnityEngine;

namespace NR.Koto;

/// <summary>Runs one native C1 race session. Keep the authoring sectors pinned until the lease ends.</summary>
public sealed class KotoNativeRaceLab : IDisposable
{
    private const SceneId C1WorldScene = (SceneId)60001;
    private const int DonorRoadMask = 1 << 17;
    private const float HostReadyTimeout = 8f;

    private readonly GodConstant game;
    private readonly drivingScene world;
    private readonly Transform mapFrame;
    private readonly KotoRaceRegistration registration;
    private readonly RCC_CarControllerV3 player;
    private readonly int playerSaveId;
    private readonly bool practice;
    private readonly Vector3 authoredRootPosition;
    private readonly Quaternion authoredRootRotation;
    private readonly Vector3 authoredPlayerPosition;
    private readonly Quaternion authoredPlayerRotation;
    private readonly Vector3 authoredOpponentPosition;
    private readonly Quaternion authoredOpponentRotation;
    private readonly Vector3 authoredReturnPosition;
    private readonly Quaternion authoredReturnRotation;
    private readonly Action<string> trace;
    private readonly float hostReadyDeadline;
    private RaceHost host;
    private bool hostPlaced;
    private bool raceGridChecked;
    private bool practiceReturnRepaired;
    private float nextHostLog;
    private bool disposed;
    private float stoppedAt;

    public readonly record struct Snapshot(
        RacePhase Phase,
        bool SamePlayer,
        int PlayerSaveId,
        int PlayerInstanceId,
        int PlayerLocalSaveId,
        bool SamePlayerInstance,
        int Opponents,
        bool NativeAiReady,
        bool OpponentOnDonorRoad,
        int OpponentInstanceId,
        Vector3 OpponentMapPosition,
        float OpponentMetersPerSecond,
        float OpponentRouteProgress,
        bool OpponentFinished,
        bool RaceOver);

    public string OpponentName { get; }
    internal KotoRaceCourse Course => registration.Course;
    public float RouteLength => registration.RouteLength;
    internal IntPtr OwnedHostHandle => Handle(host);

    private KotoNativeRaceLab(GodConstant game, drivingScene world, Transform mapFrame,
        KotoRaceRegistration registration, RCC_CarControllerV3 player, string opponentName, Action<string> trace,
        Vector3 playerAt, Quaternion playerRotation, Vector3 opponentAt, Quaternion opponentRotation, bool practice)
    {
        this.game = game;
        this.world = world;
        this.mapFrame = mapFrame;
        this.registration = registration;
        this.player = player;
        playerSaveId = game.player_currentDrivingCarSaveID;
        this.practice = practice;
        var prototype = registration.Prototype.transform;
        var mapInverse = Quaternion.Inverse(mapFrame.rotation);
        authoredRootPosition = mapFrame.InverseTransformPoint(prototype.position);
        authoredRootRotation = mapInverse * prototype.rotation;
        authoredPlayerPosition = mapFrame.InverseTransformPoint(playerAt);
        authoredPlayerRotation = mapInverse * playerRotation;
        authoredOpponentPosition = mapFrame.InverseTransformPoint(opponentAt);
        authoredOpponentRotation = mapInverse * opponentRotation;
        var roadReturn = registration.Prototype.returnToGameSpot_;
        authoredReturnPosition = mapFrame.InverseTransformPoint(roadReturn.position);
        authoredReturnRotation = mapInverse * roadReturn.rotation;
        this.trace = trace;
        hostReadyDeadline = Time.realtimeSinceStartup + HostReadyTimeout;
        OpponentName = opponentName;
    }

    /// <param name="activeLabVisit">True only while the caller's disposable profile is driving on C1.</param>
    /// <param name="pinSector">Mounts and retains the named original sector through the test.</param>
    /// <param name="preparedRacer">Optional native meetspot NPC. Otherwise pick a stock crew member.</param>
    public static KotoNativeRaceLab Begin(drivingScene world, Transform mapFrame,
        Func<bool> activeLabVisit, Func<string, bool> pinSector, car_AIRacer preparedRacer = null,
        Action<string> trace = null, bool practice = false)
        => BeginCourse(KotoRaceCourse.Arakawa, world, mapFrame, activeLabVisit, pinSector, preparedRacer, trace, practice);

    internal static KotoNativeRaceLab BeginCourse(KotoRaceCourse course, drivingScene world, Transform mapFrame,
        Func<bool> activeVisit, Func<string, bool> pinSector, car_AIRacer preparedRacer = null,
        Action<string> trace = null, bool practice = false)
    {
        ArgumentNullException.ThrowIfNull(activeVisit);
        ArgumentNullException.ThrowIfNull(pinSector);
        var game = GodConstant.Instance;
        if (!activeVisit() || !world || !world.isActiveAndEnabled || !mapFrame ||
            !mapFrame.gameObject.activeInHierarchy || !game)
            throw new InvalidOperationException($"{course.Name} requires an active suspended-save C1 visit.");
        if (game.scene_currentType != (GodConstant.Scene_currentType)GodConstant.Scene_currentType.FREEROAM ||
            game.game_currentMode != (GodConstant.Game_currentMode)GodConstant.Game_currentMode.null_type ||
            game.race_currentDetails is not null || world.race_activeRaceHost)
            throw new InvalidOperationException($"Idle free roam is required before starting {course.Name}.");
        var player = world.playerCar;
        if (!player || !player.rigid || player != game.playerCar || game.player_currentDrivingCarSaveID < 0 ||
            player.rigid.linearVelocity.sqrMagnitude > 2.25f)
            throw new InvalidOperationException($"Stop the current owned car before starting {course.Name}.");
        trace?.Invoke($"begin: stockScene={GameMaster.Scenes?.CurrentSceneId} gameScene={game.scene_currentType} "
            + $"mode={game.game_currentMode} player={Handle(player)} worldCar={Handle(world.playerCar)} gameCar={Handle(game.playerCar)}");

        trace?.Invoke($"begin: pin {course.CorridorSectors.Length} corridor sectors for {course.Name}");
        foreach (string sector in course.CorridorSectors)
            if (!pinSector(sector))
                throw new InvalidOperationException($"The donor race sector {sector} could not be pinned.");
        trace?.Invoke("begin: synchronize corridor colliders");
        Physics.SyncTransforms();

        var registration = KotoRaceRegistration.Attach(course, C1WorldScene, mapFrame, trace);
        bool detailsAssigned = false;
        try
        {
            trace?.Invoke("begin: check live road beneath the player and opponent slots");
            var grid = registration.Prototype.StartGrid;
            if (!KotoRaceRegistration.TryGetGridWorldPose(grid, 0, out var playerStart, out var playerRotation) ||
                !KotoRaceRegistration.TryGetGridWorldPose(grid, 1, out var opponentStart, out var opponentRotation) ||
                !HasDonorRoad(mapFrame, playerStart) || !HasDonorRoad(mapFrame, opponentStart))
                throw new InvalidOperationException($"Both original {course.Name} start slots require C1 road collision.");
            trace?.Invoke("begin: check live road beneath the canonical finish");
            if (!KotoRaceRegistration.TryGetFinishWorldPoints(registration.Prototype.Checkpoints, out var left, out var right, out _))
                throw new InvalidOperationException($"The native finish gate for {course.Name} was not resolved.");
            if (!HasDonorRoad(mapFrame, (left + right) * .5f))
                throw new InvalidOperationException($"The {course.Name} finish gate requires C1 road collision.");
            for (var index = 0; index < course.IntermediateGates.Length; index++)
            {
                if (!KotoRaceRegistration.TryGetGateWorldPoints(registration.Prototype.Checkpoints, index, false,
                    out left, out right, out _) || !HasDonorRoad(mapFrame, (left + right) * .5f))
                    throw new InvalidOperationException($"Gate {index + 1} on {course.Name} requires C1 road collision.");
            }

            trace?.Invoke("begin: find a compatible stock opponent through RaceHost.CanStart");
            var (profile, car, rep, lowestRep) = SelectStockOpponent(course.Id, preparedRacer);
            trace?.Invoke($"begin: NativeCanStart=true; assign native zero-wager details for {profile.aiRacer_characterName}");
            game.race_assignDetails(car, rep, course.Id, 0, false,
                (GodConstant.Race_RaceType)GodConstant.Race_RaceType.cashBet,
                practice ? (GodConstant.MeetSpots_All)GodConstant.MeetSpots_All.not_assigned :
                    (GodConstant.MeetSpots_All)GodConstant.MeetSpots_All.tatsumiPA,
                (GodConstant.Race_Crews)GodConstant.Race_Crews.neutral, lowestRep);
            detailsAssigned = true;
            var details = game.race_currentDetails;
            if (details is null || details.raceId != course.Id ||
                details.RaceSpotSceneId != C1WorldScene || details.race_moneyBet != 0)
                throw new InvalidOperationException("Native race details did not select the zero-wager C1 event.");

            trace?.Invoke("begin: invoke stock SpawnActiveRace");
            world.SpawnActiveRace();
            trace?.Invoke($"begin: stock SpawnActiveRace returned host={Handle(world.race_activeRaceHost)} "
                + $"prototype={Handle(registration.Prototype)} stockScene={GameMaster.Scenes?.CurrentSceneId} gameScene={game.scene_currentType}");
            return new KotoNativeRaceLab(game, world, mapFrame, registration, player, profile.aiRacer_characterName, trace,
                playerStart, playerRotation, opponentStart, opponentRotation, practice);
        }
        catch
        {
            try
            {
                if (detailsAssigned)
                    ReleaseOwnedRace(game, world, registration, player, false);
            }
            finally
            {
                registration.Dispose();
            }
            throw;
        }
    }

    public bool TrySample(out Snapshot snapshot)
    {
        snapshot = default;
        if (disposed || !mapFrame)
            throw new ObjectDisposedException(nameof(KotoNativeRaceLab));
        if (!PrepareHost())
            return false;
        if (!host)
            throw new InvalidOperationException($"The live {Course.Name} host was released by the game.");

        var opponent = host.opponentCar_;
        var ai = host.opponentAi_;
        var boundPlayer = host.playerCar_;
        var sameSavedPlayer = TryGetVerifiedRacePlayer(out var verifiedPlayer);
        var nativeAiReady = opponent && ai && SameObject(ai.car_, opponent) &&
            !SameObject(opponent, boundPlayer) && ai.isActiveAndEnabled;
        if (host.Phase == (RacePhase)RacePhase.Racing && sameSavedPlayer && nativeAiReady)
            CheckRaceGridOnce(verifiedPlayer, opponent);
        // The stock getter refreshes this scratch list from opponentCar_.
        var activeRace = world.race_activeRace;
        if (activeRace is not null)
            _ = activeRace.Opponents;
        var nativeOpponents = host.opponents_;
        var opponentCount = nativeOpponents?.Count ?? 0;
        nativeAiReady = nativeAiReady && opponentCount == 1 && SameObject(nativeOpponents[0], opponent);
        snapshot = new Snapshot(
            host.Phase,
            sameSavedPlayer,
            game.player_currentDrivingCarSaveID,
            boundPlayer ? boundPlayer.GetInstanceID() : 0,
            ReadLocalSaveId(boundPlayer),
            SameObject(boundPlayer, player),
            opponentCount,
            nativeAiReady,
            opponent && opponent.rigid && !opponent.carIsNotGrounded && HasDonorRoad(mapFrame, opponent.rigid.position),
            opponent ? opponent.GetInstanceID() : 0,
            opponent ? mapFrame.InverseTransformPoint(opponent.transform.position) : Vector3.zero,
            opponent && opponent.rigid ? opponent.rigid.linearVelocity.magnitude : 0f,
            ai ? ai.Progress : 0f,
            opponent && opponent.racer_isFinished,
            host.RaceOver);
        return true;
    }

    private void CheckRaceGridOnce(RCC_CarControllerV3 racePlayer, RCC_CarControllerV3 raceOpponent)
    {
        if (raceGridChecked || !racePlayer.rigid || !raceOpponent.rigid)
            return;
        Physics.SyncTransforms();
        var expectedHost = mapFrame.TransformPoint(authoredRootPosition);
        var expectedRotation = mapFrame.rotation * authoredRootRotation;
        var playerAt = mapFrame.TransformPoint(authoredPlayerPosition);
        var opponentAt = mapFrame.TransformPoint(authoredOpponentPosition);
        var playerRotation = mapFrame.rotation * authoredPlayerRotation;
        var opponentRotation = mapFrame.rotation * authoredOpponentRotation;
        var playerGround = HasDonorRoad(mapFrame, playerAt);
        var opponentGround = HasDonorRoad(mapFrame, opponentAt);
        var grid = host.StartGrid;
        var gridHasBoth = TryGetBothSlots(host, out var nativePlayerAt, out var nativeOpponentAt);
        var hostDelta = Vector3.Distance(host.transform.position, expectedHost);
        var angleDelta = Quaternion.Angle(host.transform.rotation, expectedRotation);
        trace?.Invoke(FormattableString.Invariant(
            $"grid: donor={mapFrame.position:F2} host={host.transform.position:F2} expectedHost={expectedHost:F2} drift={hostDelta:F2}m/{angleDelta:F2}deg liveSlots={gridHasBoth} nativePlayer={nativePlayerAt:F2} nativeBot={nativeOpponentAt:F2} authoredPlayer={playerAt:F2} authoredBot={opponentAt:F2} playerRoad={playerGround} botRoad={opponentGround}"));
        if (!playerGround || !opponentGround)
            throw new InvalidOperationException($"{Course.Name} donor road missing at grid: player={playerGround}, opponent={opponentGround}.");
        if (!grid || !gridHasBoth)
            throw new InvalidOperationException($"The {Course.Name} host lost its two native start slots.");

        if (hostDelta > .5f || angleDelta > 1f)
        {
            if (!IsOwnedClone(world.race_activeRaceHost, registration) ||
                !SameObject(host, world.race_activeRaceHost))
                throw new InvalidOperationException("Refusing to realign a race host outside the owned lab event.");
            host.transform.SetPositionAndRotation(expectedHost, expectedRotation);
            Physics.SyncTransforms();
            trace?.Invoke($"grid: realigned the owned {Course.Name} host to donor origin; host={host.transform.position:F2}");
        }
        if (!TryGetBothSlots(host, out nativePlayerAt, out nativeOpponentAt) ||
            Vector3.Distance(nativePlayerAt, playerAt) > .5f || Vector3.Distance(nativeOpponentAt, opponentAt) > .5f)
            throw new InvalidOperationException($"Live {Course.Name} grid differs from the authored anchors: {nativePlayerAt:F2}/{nativeOpponentAt:F2}.");

        var playerBody = racePlayer.rigid;
        var opponentBody = raceOpponent.rigid;
        var playerDistance = Vector3.Distance(playerBody.position, playerAt);
        var opponentDistance = Vector3.Distance(opponentBody.position, opponentAt);
        var repairPlayer = playerDistance > 65f && !HasDonorRoad(mapFrame, playerBody.position);
        var repairOpponent = opponentDistance > 65f && !HasDonorRoad(mapFrame, opponentBody.position);
        raceGridChecked = true;
        if (repairPlayer)
            PlaceOnGrid(playerBody, playerAt, playerRotation);
        if (repairOpponent)
            PlaceOnGrid(opponentBody, opponentAt, opponentRotation);
        if (repairPlayer || repairOpponent)
            Physics.SyncTransforms();
        trace?.Invoke(FormattableString.Invariant(
            $"grid: checked native Racing cars, player delta={playerDistance:F2} m, opponent delta={opponentDistance:F2} m, corrected player={repairPlayer}, corrected opponent={repairOpponent}"));
    }

    private static void PlaceOnGrid(Rigidbody body, Vector3 point, Quaternion rotation)
    {
        body.position = point;
        body.rotation = rotation;
        if (body.isKinematic)
            return;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        body.WakeUp();
    }

    internal bool OwnsRacePlayer(drivingScene requestedWorld, int saveId)
    {
        if (!IsSameVisit(requestedWorld, saveId))
            return false;
        if (!disposed)
        {
            var details = game.race_currentDetails;
            return details is not null && details.raceId == Course.Id &&
                details.RaceSpotSceneId == C1WorldScene &&
                (IsOwnedClone(world.race_activeRaceHost, registration) ||
                    Time.realtimeSinceStartup <= hostReadyDeadline);
        }

        // Native teardown can reload the owned car as a new controller.
        if (!hostPlaced || game.player_currentDrivingCarSaveID != playerSaveId || SameObject(world.playerCar, player))
            return false;
        var active = world.race_activeRaceHost;
        return active && SameObject(active, host) || HasSavedIdentity(world.playerCar) ||
            Time.realtimeSinceStartup - stoppedAt <= 12f;
    }

    internal bool KeepCurrentOriginDuringNativeIntro() => !disposed && hostPlaced && host &&
        (host.Phase == (RacePhase)RacePhase.None || host.Phase == (RacePhase)RacePhase.Intro) &&
        OwnsRacePlayer(world, playerSaveId) && SameObject(world.race_activeRaceHost, host);

    internal bool TryGetActiveHost(out RaceHost active)
    {
        active = !disposed && world ? world.race_activeRaceHost : null;
        return active && IsOwnedClone(active, registration);
    }

    internal bool TryGetSettledPlayer(out RCC_CarControllerV3 car)
    {
        car = world ? world.playerCar : null;
        return IsSameVisit(world, playerSaveId) && !world.race_activeRaceHost && HasSavedIdentity(car) &&
            !world.player_changeScene && car.rigid && HasDonorRoad(mapFrame, car.rigid.position);
    }

    internal void RecoverPracticeReturnPose()
    {
        if (!practice || practiceReturnRepaired || !IsSameVisit(world, playerSaveId) ||
            world.race_activeRaceHost || world.player_changeScene)
            return;
        var car = world.playerCar;
        if (!HasSavedIdentity(car) || !car.canControl || !car.rigid || HasDonorRoad(mapFrame, car.rigid.position))
            return;
        var target = mapFrame.TransformPoint(authoredReturnPosition);
        if (!HasDonorRoad(mapFrame, target))
            return;
        PlaceOnGrid(car.rigid, target, mapFrame.rotation * authoredReturnRotation);
        Physics.SyncTransforms();
        practiceReturnRepaired = true;
        trace?.Invoke("Stock teardown finished; recovered the same owned car at the authored Koto return point.");
    }

    internal void ReleaseAfterExternalTransition()
    {
        if (disposed)
            return;
        disposed = true;
        registration.Dispose();
    }

    internal bool TryGetRacePhase(out RacePhase phase)
    {
        phase = (RacePhase)RacePhase.None;
        if (!TryGetActiveHost(out var active))
            return false;
        phase = active.Phase;
        return true;
    }

    internal void RepairStockPlacement(RaceHost candidate, RCC_CarControllerV3 car)
    {
        if (!practice || !hostPlaced || !SameObject(candidate, host) || !IsSameVisit(world, playerSaveId) ||
            !car || !car.rigid)
            return;
        var playerSlot = SameObject(car, host.playerCar_) && SameObject(car, world.playerCar) && HasSavedIdentity(car);
        if (!playerSlot && !SameObject(car, host.opponentCar_))
            return;

        var body = car.rigid;
        var position = mapFrame.TransformPoint(playerSlot ? authoredPlayerPosition : authoredOpponentPosition);
        var rotation = mapFrame.rotation * (playerSlot ? authoredPlayerRotation : authoredOpponentRotation);
        if (Vector3.Distance(body.position, position) <= 35f ||
            HasDonorRoad(mapFrame, body.position) || !HasDonorRoad(mapFrame, position))
            return;
        PlaceOnGrid(body, position, rotation);
        Physics.SyncTransforms();
        trace?.Invoke($"stock staging reconciled {(playerSlot ? "the owned player" : "the native opponent")} to donor grid.");
    }

    internal void StabilizePracticeStaging()
    {
        if (!practice || !hostPlaced || !TryGetActiveHost(out var active) ||
            active.Phase is not ((RacePhase)RacePhase.Intro or (RacePhase)RacePhase.Burnout or (RacePhase)RacePhase.Countdown))
            return;
        var expected = mapFrame.TransformPoint(authoredRootPosition);
        var rotation = mapFrame.rotation * authoredRootRotation;
        var frame = active.transform;
        if (Vector3.Distance(frame.position, expected) > .65f || Quaternion.Angle(frame.rotation, rotation) > 1f)
        {
            frame.SetPositionAndRotation(expected, rotation);
            Physics.SyncTransforms();
            trace?.Invoke($"Reattached the native {Course.Name} staging frame to the original C1 road.");
        }
        RepairStockPlacement(active, active.playerCar_);
        RepairStockPlacement(active, active.opponentCar_);
    }

    internal bool TryPreparePracticeExit(out RaceHost active, out RCC_CarControllerV3 car, out Vector3 position, out Quaternion rotation)
    {
        active = null;
        car = world ? world.playerCar : null;
        position = mapFrame ? mapFrame.TransformPoint(authoredReturnPosition) : default;
        rotation = mapFrame ? mapFrame.rotation * authoredReturnRotation : default;
        if (!practice || !IsSameVisit(world, playerSaveId) || !HasSavedIdentity(car) || !SameObject(car, game.playerCar) ||
            !car.rigid || !HasDonorRoad(mapFrame, position)) return false;
        if (!world.race_activeRaceHost) return true;
        return TryGetActiveHost(out active) && (!active.playerCar_ || SameObject(active.playerCar_, car));
    }

    internal bool TryGetRacePlayerWorldPosition(drivingScene requestedWorld, int saveId, out Vector3 worldPosition)
    {
        worldPosition = default;
        if (!OwnsRacePlayer(requestedWorld, saveId))
            return false;

        RCC_CarControllerV3 car;
        if (disposed && !world.race_activeRaceHost)
        {
            car = world.playerCar;
            if (!HasSavedIdentity(car))
                return false;
        }
        else if (!TryGetVerifiedRacePlayer(out car))
            return false;

        if (!car.rigid)
            return false;
        worldPosition = car.rigid.position;
        return true;
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        stoppedAt = Time.realtimeSinceStartup;
        try
        {
            ReleaseOwnedRace(game, world, registration, player, hostPlaced, playerSaveId);
        }
        finally
        {
            registration.Dispose();
        }
    }

    private static (character_carPrefab, car_overwrite, int, bool) SelectStockOpponent(RaceId race, car_AIRacer prepared)
    {
        if (prepared)
        {
            var profile = prepared.aiRacer_prefab;
            if (TryStockCar(race, profile, prepared.aiRacer_rep, out var car))
                return (profile, car, Mathf.RoundToInt(prepared.aiRacer_rep), prepared.lowestRep_AI);
            throw new InvalidOperationException("The prepared native NPC lacks a compatible stock race car.");
        }

        var catalog = GameMaster.RaceCrews;
        if (!catalog || catalog.crews_ is not { } crews)
            throw new InvalidOperationException("The game's native racer catalog is unavailable.");
        for (var c = 0; c < crews.Count; c++)
        {
            var crew = crews[c];
            if (crew?.Members is not { } members)
                continue;
            for (var i = 0; i < members.Count; i++)
            {
                var profile = members[i];
                if (TryStockCar(race, profile, 0f, out var car))
                    return (profile, car, 0, true);
            }
        }
        throw new InvalidOperationException("No native crew member and stock car passed RaceHost.CanStart.");
    }

    private static bool TryStockCar(RaceId race, character_carPrefab profile, float rep, out car_overwrite car)
    {
        car = profile ? profile.getCharacterCar(rep) : null;
        return car is not null && car.ai_characterParent && RaceHost.CanStart(race, car);
    }

    private static bool HasDonorRoad(Transform mapFrame, Vector3 point)
    {
        var hits = Physics.RaycastAll(point + Vector3.up * 4f, Vector3.down, 9f, DonorRoadMask,
            (QueryTriggerInteraction)QueryTriggerInteraction.Ignore);
        foreach (var hit in hits)
            if (hit.collider && hit.collider.transform.IsChildOf(mapFrame) && hit.normal.y > .45f)
                return true;
        return false;
    }

    private bool PrepareHost()
    {
        if (hostPlaced)
            return true;

        var prototype = registration.Prototype;
        var active = world ? world.race_activeRaceHost : null;
        var now = Time.realtimeSinceStartup;
        var nativeDetails = game ? game.race_currentDetails : null;
        var possession = world && SameObject(world.playerCar, player) && SameObject(game.playerCar, player);
        if (now >= nextHostLog)
        {
            nextHostLog = now + 1f;
            trace?.Invoke($"host: wait active={Handle(active)} prototype={Handle(prototype)} activeSelf={(active ? active.gameObject.activeSelf : false)} "
                + $"stockScene={GameMaster.Scenes?.CurrentSceneId} gameScene={game.scene_currentType} mode={game.game_currentMode} "
                + $"details={nativeDetails?.raceId} preservedPossession={possession} worldCar={Handle(world?.playerCar)} "
                + $"gameCar={Handle(game.playerCar)} hostCar={Handle(active?.playerCar_)}");
        }
        if (now > hostReadyDeadline)
            throw new TimeoutException($"The game's {Course.Name} clone did not produce a verified C1 grid within eight seconds.");
        if (!possession || nativeDetails is null || nativeDetails.raceId != Course.Id ||
            !IsOwnedClone(active, registration))
            return false;

        host = active;
        if (!TryGetBothSlots(host, out var actualFirst, out var actualSecond) ||
            !TryGetBothSlots(prototype, out var expectedFirst, out var expectedSecond))
            return false;

        var firstDelta = Vector3.Distance(actualFirst, expectedFirst);
        var secondDelta = Vector3.Distance(actualSecond, expectedSecond);
        trace?.Invoke($"host: grid actual={actualFirst:F2}/{actualSecond:F2}, expected={expectedFirst:F2}/{expectedSecond:F2}, "
            + $"deltas={firstDelta:F2}/{secondDelta:F2} m");
        if (firstDelta > .5f || secondDelta > .5f)
        {
            var activeTransform = host.transform;
            var prototypeTransform = prototype.transform;
            var firstLocalError = Vector3.Distance(activeTransform.InverseTransformPoint(actualFirst),
                prototypeTransform.InverseTransformPoint(expectedFirst));
            var secondLocalError = Vector3.Distance(activeTransform.InverseTransformPoint(actualSecond),
                prototypeTransform.InverseTransformPoint(expectedSecond));
            trace?.Invoke($"host: root active={activeTransform.position:F2}, prototype={prototypeTransform.position:F2}, "
                + $"local slot deltas={firstLocalError:F3}/{secondLocalError:F3} m");
            if (host.gameObject.activeInHierarchy || firstLocalError > .1f || secondLocalError > .1f)
                return false;

            activeTransform.SetPositionAndRotation(prototypeTransform.position, prototypeTransform.rotation);
            Physics.SyncTransforms();
            if (!TryGetBothSlots(host, out actualFirst, out actualSecond) ||
                Vector3.Distance(actualFirst, expectedFirst) > .5f ||
                Vector3.Distance(actualSecond, expectedSecond) > .5f)
                return false;
            trace?.Invoke($"host: corrected owned clone root; grid={actualFirst:F2}/{actualSecond:F2}");
        }

        if (!HasDonorRoad(mapFrame, actualFirst) || !HasDonorRoad(mapFrame, actualSecond))
            return false;
        hostPlaced = true;
        if (!host.gameObject.activeSelf)
        {
            // Native SwitchToRaceFromMeetspotAsync hands its current owned car to the stock host.
            // The lab enters directly from free roam, so make the same handoff before Start.
            if (!SameObject(world.playerCar, player) || !HasSavedIdentity(player))
                throw new InvalidOperationException("The original owned car changed before stock race handoff.");
            host.UsePlayerCar(player);
            if (!SameObject(host.handedPlayerCar_, player) || !SameObject(host.playerCar_, player))
                throw new InvalidOperationException("The native host did not retain the handed player car.");
            trace?.Invoke($"host: stock UsePlayerCar attached native handle={Handle(player)} saveId={playerSaveId}");
            host.gameObject.SetActive(true);
        }
        trace?.Invoke($"host: activated verified clone={Handle(host)}, phase={host.Phase}, possession={Handle(world.playerCar)}");
        return true;
    }

    private static bool TryGetBothSlots(RaceHost racer, out Vector3 first, out Vector3 second)
    {
        first = second = default;
        var grid = racer.StartGrid;
        return grid && KotoRaceRegistration.TryGetGridWorldPosition(grid, 0, out first) &&
            KotoRaceRegistration.TryGetGridWorldPosition(grid, 1, out second);
    }

    private static bool IsOwnedClone(RaceHost candidate, KotoRaceRegistration registration)
    {
        var prototype = registration.Prototype;
        if (!candidate || !prototype || SameObject(candidate, prototype))
            return false;
        var route = candidate.Route;
        var grid = candidate.StartGrid;
        return route && grid && route.id_ == registration.Course.RouteId &&
            route.transform.IsChildOf(candidate.transform) && grid.transform.IsChildOf(candidate.transform);
    }

    private static bool SameObject(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase first,
        Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase second) =>
        first is not null && second is not null && first.Pointer == second.Pointer;

    private static IntPtr Handle(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase instance) =>
        instance?.Pointer ?? IntPtr.Zero;

    private bool IsSameVisit(drivingScene requestedWorld, int saveId) =>
        saveId == playerSaveId && game && world && mapFrame && mapFrame.gameObject.activeInHierarchy &&
        SameObject(requestedWorld, world) && SameObject(GodConstant.Instance, game) &&
        SameObject(game.floatingPoint_drivingScene, world) &&
        game.scene_currentType == (GodConstant.Scene_currentType)GodConstant.Scene_currentType.FREEROAM;

    private bool TryGetVerifiedRacePlayer(out RCC_CarControllerV3 car)
    {
        car = host ? host.playerCar_ : null;
        return world && host && SameObject(world.race_activeRaceHost, host) &&
            SameObject(car, world.playerCar) && HasSavedIdentity(car);
    }

    private bool HasSavedIdentity(RCC_CarControllerV3 car) =>
        car && game.player_currentDrivingCarSaveID == playerSaveId && ReadLocalSaveId(car) == playerSaveId;

    private static int ReadLocalSaveId(RCC_CarControllerV3 car) =>
        car && car.carLocal ? car.carLocal.carLocal_saveID : -1;

    private static void ReleaseOwnedRace(GodConstant game, drivingScene world, KotoRaceRegistration registration,
        RCC_CarControllerV3 player, bool wasPlaced, int playerSaveId = -1)
    {
        if (!game || game.race_currentDetails is not { } details || details.raceId != registration.Course.Id)
            return;

        var active = world ? world.race_activeRaceHost : null;
        if (!active)
        {
            game.race_cancel();
            return;
        }
        if (!IsOwnedClone(active, registration))
            return;
        var boundPlayer = active.playerCar_;
        var ownsBoundPlayer = SameObject(boundPlayer, world.playerCar) &&
            (SameObject(boundPlayer, player) || (playerSaveId >= 0 && ReadLocalSaveId(boundPlayer) == playerSaveId &&
                game.player_currentDrivingCarSaveID == playerSaveId));
        if (wasPlaced && ownsBoundPlayer && active.Phase != (RacePhase)RacePhase.None)
        {
            if (SameObject(world, game.floatingPoint_drivingScene) &&
                game.scene_currentType == (GodConstant.Scene_currentType)GodConstant.Scene_currentType.FREEROAM)
                world.AbortRaceToFreeRoam();
            return;
        }

        world.race_activeRaceHost = null;
        UnityEngine.Object.Destroy(active.gameObject);
        game.race_cancel();
    }
}
