#nullable disable

using System;
using HarmonyLib;
using PlanetJem.Core;
using PlanetJem.Core.FloatingOrigin;
using PlanetJem.GameCamera;
using PlanetJem.Races;
using UnityEngine;

namespace NR.Koto;

/// <summary>Roadside, zero-wager race practice while an additive C1 visit owns the car.</summary>
public sealed class KotoArakawaRace : IDisposable
{
    private const float StartRadius = 55f;
    private const float StartLevelTolerance = 5f;
    private const float StartSpeed = 1.5f;
    private static KotoArakawaRace current;
    private static bool patchesInstalled;

    private readonly GodConstant game;
    private readonly drivingScene world;
    private readonly int saveId;
    private readonly int startingMoney;
    private readonly int startingRep;
    private readonly float startingNightRep;
    private readonly Func<bool> visitActive;
    private readonly Action<string> trace;
    private readonly KotoNativeRaceLab native;
    private readonly DriverState street;
    private readonly float beganAt;
    private float returnAt;
    private bool warnedAboutReturn;
    private bool sawStaging;
    private bool disposed;
    private bool exitScheduled;
    private Rigidbody countdownBody;
    private RigidbodyConstraints countdownConstraints;
    private bool reportedCountdownHold;
    private RaceHost exitingHost;
    private RCC_CarControllerV3 exitingCar;
    private Vector3 exitPosition;
    private Quaternion exitRotation;

    private sealed class DriverState
    {
        internal Transform Parent;
        internal RigidbodyConstraints Constraints;
        internal bool CanControl;
        internal bool Engine;
        internal bool PlayerChangingScene;
        internal bool FloatingWait;
        internal bool Returning;
        internal bool NoPause;
        internal bool NoLocations;
        internal bool Cinematic;
        internal bool HideCinematicHint;
        internal bool DriverCinematic;
        internal GodConstant.Game_currentMode Mode;
    }

    public bool ReturningToKoto { get; private set; }
    public bool Settled { get; private set; }
    public RacePhase Phase { get; private set; }
    public string CourseName => native.Course.Name;
    internal KotoRaceCourse NavigationCourse => native.Course;
    public RaceId RaceId => native.Course.Id;
    public string OpponentName => native.OpponentName;
    public string Status { get; private set; }
    public int SaveId => saveId;

    private KotoArakawaRace(GodConstant game, drivingScene world, Func<bool> visitActive, Action<string> trace,
        KotoNativeRaceLab native, DriverState street)
    {
        this.game = game;
        this.world = world;
        this.visitActive = visitActive;
        this.trace = trace;
        this.native = native;
        this.street = street;
        saveId = game.player_currentDrivingCarSaveID;
        startingMoney = game.player_Money;
        startingRep = game.player_gameRep;
        startingNightRep = game.player_NightRep;
        beganAt = Time.realtimeSinceStartup;
        Status = $"Putting both cars on the {native.Course.Name} grid.";
    }

    public static void InstallNativePatches(Harmony harmony)
    {
        ArgumentNullException.ThrowIfNull(harmony);
        if (patchesInstalled)
            return;
        harmony.PatchAll(typeof(KeepOriginPatch));
        harmony.PatchAll(typeof(PlacePlayerPatch));
        harmony.PatchAll(typeof(PlaceOpponentPatch));
        harmony.PatchAll(typeof(LineUpPatch));
        harmony.PatchAll(typeof(TakeStakesPatch));
        harmony.PatchAll(typeof(RewardPatch));
        harmony.PatchAll(typeof(MoneyRepPatch));
        harmony.PatchAll(typeof(UnlockPatch));
        harmony.PatchAll(typeof(UnlockCheckPatch));
        harmony.PatchAll(typeof(RaceTutorialPatch));
        harmony.PatchAll(typeof(NightEndPatch));
        harmony.PatchAll(typeof(ReturnToGamePatch));
        harmony.PatchAll(typeof(ReturnToMeetspotPatch));
        patchesInstalled = true;
    }

    public static bool TryGetStartOffer(drivingScene world, Transform mapFrame, out string prompt)
    {
        prompt = null;
        if (!TryFindCourse(world, mapFrame, out var course))
            return false;
        prompt = world.playerCar.rigid.linearVelocity.sqrMagnitude > StartSpeed * StartSpeed
            ? $"Stop to join {course.Name}." : $"F9 · {course.Name} (practice)";
        return true;
    }

    private static bool TryFindCourse(drivingScene world, Transform mapFrame, out KotoRaceCourse course)
    {
        course = null;
        if (current is { Settled: false } || !world || !mapFrame || !mapFrame.gameObject.activeInHierarchy)
            return false;
        var game = GodConstant.Instance;
        var car = world.playerCar;
        if (!game || game.scene_currentType != (GodConstant.Scene_currentType)GodConstant.Scene_currentType.FREEROAM ||
            game.game_currentMode != (GodConstant.Game_currentMode)GodConstant.Game_currentMode.null_type ||
            !car || !car.rigid || !car.carLocal || !Same(world, game.floatingPoint_drivingScene) ||
            car.carLocal.carLocal_saveID != game.player_currentDrivingCarSaveID || world.player_changeScene ||
            world.race_activeRaceHost || game.race_currentDetails is not null)
            return false;
        var here = mapFrame.InverseTransformPoint(car.rigid.position);
        var nearest = StartRadius * StartRadius;
        foreach (var candidate in KotoRaceCourse.Enabled)
        {
            var offset = here - candidate.Approach;
            if (Mathf.Abs(offset.y) > StartLevelTolerance || offset.sqrMagnitude > nearest)
                continue;
            course = candidate;
            nearest = offset.sqrMagnitude;
        }
        return course is not null;
    }

    // visitActive must require the caller's C1 visit and native save suspension.
    public static KotoArakawaRace Begin(drivingScene world, Transform mapFrame, Func<bool> visitActive,
        Func<string, bool> pinSector, Action<string> trace = null)
    {
        ArgumentNullException.ThrowIfNull(visitActive);
        if (!patchesInstalled || !visitActive())
            throw new InvalidOperationException("Race practice needs an active C1 visit with the save suspended.");
        if (!TryFindCourse(world, mapFrame, out var course) ||
            world.playerCar.rigid.linearVelocity.sqrMagnitude > StartSpeed * StartSpeed)
            throw new InvalidOperationException("Stop by an original C1 race start to join.");
        if ((int)course.Id == KotoOriginalSprintCatalog.CityEastLoopRaceId && !KotoOriginalSprintCatalog.HasCityEastRoad(mapFrame))
            throw new InvalidOperationException("Koto City East Loop needs the restored original road collider.");

        var game = GodConstant.Instance;
        var car = world.playerCar;
        var street = new DriverState
        {
            Parent = car.transform.parent, Constraints = car.rigid.constraints, CanControl = car.canControl, Engine = car.engineRunning,
            PlayerChangingScene = world.player_changeScene, FloatingWait = world.waitForFloatingPoint,
            Returning = game.drivingScene_returningToGame, NoPause = game.no_pauseGame, NoLocations = game.noEntryToLocationsOrPause,
            Cinematic = game.cinematic_playing, HideCinematicHint = game.cinematic_playing_overwriteHideHint,
            DriverCinematic = world.cinematic_play, Mode = game.game_currentMode
        };
        var lease = KotoNativeRaceLab.BeginCourse(course, world, mapFrame, visitActive, pinSector, trace: trace, practice: true);
        var race = new KotoArakawaRace(game, world, visitActive, trace, lease, street);
        current = race;
        return race;
    }

    /// <summary>Drive the native lifecycle from Unity's main thread until Settled becomes true.</summary>
    public void Tick()
    {
        if (disposed || Settled)
            return;
        if (!InCurrentVisit())
            throw new InvalidOperationException($"{CourseName} lost the active C1 world and suspended-save context.");
        if (ReturningToKoto)
        {
            if (TryRestoreRoadDriver())
            {
                Settled = true;
                Status = "Back on the Koto road.";
                trace?.Invoke($"{Status} Practice economy: money {startingMoney}->{game.player_Money}, "
                    + $"rep {startingRep}->{game.player_gameRep}, night rep {startingNightRep}->{game.player_NightRep}.");
                native.Dispose();
            }
            else if (!warnedAboutReturn && Time.realtimeSinceStartup - returnAt > 20f)
            {
                warnedAboutReturn = true;
                Status = "Waiting for the game to release the car back onto Koto.";
                trace?.Invoke(Status);
            }
            return;
        }

        native.StabilizePracticeStaging();
        if (native.TrySample(out var sample))
        {
            StabilizeSprintCountdown(sample.Phase);
            var changedPhase = Phase != sample.Phase;
            Phase = sample.Phase;
            if (Phase != (RacePhase)RacePhase.None)
                sawStaging = true;
            if (changedPhase)
            {
                Status = Phase switch
                {
                    (RacePhase)RacePhase.Intro => $"{CourseName} vs {OpponentName}",
                    (RacePhase)RacePhase.Burnout => "Flash the headlights when prompted.",
                    (RacePhase)RacePhase.Countdown => $"{CourseName} · countdown",
                    (RacePhase)RacePhase.Racing => CourseName,
                    (RacePhase)RacePhase.Results => $"{CourseName} results · follow the game's continue prompt.",
                    _ => Status
                };
                trace?.Invoke($"{CourseName} practice {Phase}: player={sample.PlayerInstanceId}, opponent={sample.OpponentInstanceId}.");
            }
        }
        else ReleaseCountdownHold();
        if (!sawStaging && Time.realtimeSinceStartup - beganAt > 30f)
            throw new TimeoutException($"The native {CourseName} race did not enter staging.");
    }

    /// <summary>Ask the native host to restore its driver to the authored Koto exit. Poll Tick before switching maps.</summary>
    public void RequestReturnToKoto()
    {
        if (disposed || Settled || ReturningToKoto)
            return;
        if (!InCurrentVisit())
            throw new InvalidOperationException("The C1 visit is unavailable for race return.");
        MarkReturning();
    }

    private bool TryRestoreRoadDriver()
    {
        if (!exitScheduled)
        {
            if (!native.TryPreparePracticeExit(out exitingHost, out exitingCar, out exitPosition, out exitRotation)) return false;
            var body = exitingCar.rigid;
            exitingCar.canControl = false;
            body.constraints = (RigidbodyConstraints)RigidbodyConstraints.FreezeAll;
            if (exitingHost)
            {
                exitingHost.CancelRace();
                if (exitingCar.transform.IsChildOf(exitingHost.transform))
                    exitingCar.transform.SetParent(street.Parent, true);
                exitingHost.playerCar_ = null;
                exitingHost.handedPlayerCar_ = null;
                exitingHost.DestroyRaceCars(false);
                world.race_activeRaceHost = null;
                UnityEngine.Object.Destroy(exitingHost.gameObject);
            }
            exitScheduled = true;
            return false;
        }
        if (exitingHost || !exitingCar || !Same(exitingCar, world.playerCar) || !Same(exitingCar, game.playerCar) || !exitingCar.rigid)
            return false;

        game.EndRaceResults();
        drivingScene.ClearRaceStateFromCar(exitingCar);
        var bodyAfter = exitingCar.rigid;
        bodyAfter.position = exitPosition;
        bodyAfter.rotation = exitRotation;
        bodyAfter.linearVelocity = Vector3.zero;
        bodyAfter.angularVelocity = Vector3.zero;
        bodyAfter.constraints = street.Constraints;
        Physics.SyncTransforms();
        RCC_SceneManager.Instance.RegisterPlayer(exitingCar, street.CanControl, street.Engine);
        if (!world.player_mainCam) world.spawnMainCamera();
        world.player_mainCam?.SetTarget(exitingCar.gameObject);
        DrivingCamera.SetActive(exitingCar.gameObject, true);
        game.game_currentMode = street.Mode;
        game.drivingScene_returningToGame = street.Returning;
        game.no_pauseGame = street.NoPause;
        game.noEntryToLocationsOrPause = street.NoLocations;
        game.cinematic_playing = street.Cinematic;
        game.cinematic_playing_overwriteHideHint = street.HideCinematicHint;
        world.cinematic_play = street.DriverCinematic;
        world.waitForFloatingPoint = street.FloatingWait;
        world.player_changeScene = street.PlayerChangingScene;
        if (game.race_currentDetails is { } details && details.raceId == RaceId) game.race_currentDetails = null;
        GameMaster.Replay?.ClearBuffer();
        exitingCar.canControl = street.CanControl;
        trace?.Invoke($"Native host and opponent released; same car {exitingCar.GetInstanceID()} restored at the original {CourseName} exit.");
        return true;
    }

    public bool OwnsRacePlayer(drivingScene requestedWorld, int requestedSave) =>
        !disposed && InCurrentVisit() && Same(requestedWorld, world) && requestedSave == saveId &&
        (ReturningToKoto && !Settled || native.OwnsRacePlayer(requestedWorld, requestedSave));

    public bool TryGetRacePlayerWorldPosition(drivingScene requestedWorld, int requestedSave, out Vector3 worldPosition) =>
        native.TryGetRacePlayerWorldPosition(requestedWorld, requestedSave, out worldPosition);

    public bool TryGetSettledPlayer(out RCC_CarControllerV3 player) =>
        native.TryGetSettledPlayer(out player);

    public void Dispose()
    {
        if (disposed)
            return;
        ReleaseCountdownHold();
        disposed = true;
        if (ReferenceEquals(current, this))
            current = null;
        if (InCurrentVisit())
            native.Dispose();
        else
            native.ReleaseAfterExternalTransition();
    }

    private void MarkReturning()
    {
        if (ReturningToKoto)
            return;
        ReleaseCountdownHold();
        ReturningToKoto = true;
        returnAt = Time.realtimeSinceStartup;
        Status = "Returning the race car to the Koto road.";
        trace?.Invoke(Status);
    }

    private bool InCurrentVisit() => visitActive() && game && world &&
        Same(GodConstant.Instance, game) && Same(game.floatingPoint_drivingScene, world) &&
        game.player_currentDrivingCarSaveID == saveId;

    private static bool IsPracticeEconomy(GodConstant requestedGame) =>
        current is { disposed: false } race && Same(race.game, requestedGame) &&
        race.game.race_currentDetails is { } details && details.raceId == race.RaceId &&
        details.race_moneyBet == 0;

    private static bool Same(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase first,
        Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase second) =>
        first is not null && second is not null && first.Pointer == second.Pointer;

    internal static bool OwnsPracticeHost(RaceHost host) => current is { disposed: false } practice &&
        practice.InCurrentVisit() && practice.native.TryGetActiveHost(out var active) && Same(active, host);

    private void StabilizeSprintCountdown(RacePhase phase)
    {
        if (native.Course.RaceType != (car_AIRacer.RaceType)car_AIRacer.RaceType.sprint ||
            phase is not ((RacePhase)RacePhase.Intro or (RacePhase)RacePhase.Countdown) ||
            !native.TryGetActiveHost(out var host))
        {
            ReleaseCountdownHold();
            return;
        }

        var car = host.playerCar_;
        var body = car ? car.rigid : null;
        if (!body || !Same(car, world.playerCar) || Mathf.Abs(car.gasInput) > .035f ||
            body.linearVelocity.sqrMagnitude > .25f)
        {
            ReleaseCountdownHold();
            return;
        }

        if (countdownBody != body)
        {
            ReleaseCountdownHold();
            countdownBody = body;
            countdownConstraints = body.constraints;
            body.constraints |= (RigidbodyConstraints)(RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ);
        }
        if (!reportedCountdownHold)
        {
            reportedCountdownHold = true;
            trace?.Invoke($"{CourseName} countdown holds the stationary player's car on the original grade.");
        }
    }

    private void ReleaseCountdownHold()
    {
        if (countdownBody) countdownBody.constraints = countdownConstraints;
        countdownBody = null;
    }

    [HarmonyPatch(typeof(FloatingOriginManager), nameof(FloatingOriginManager.ShiftToPlayer))]
    private static class KeepOriginPatch
    {
        private static bool Prefix(ref bool __result)
        {
            if (current is not { disposed: false } race || !race.InCurrentVisit() ||
                !race.native.KeepCurrentOriginDuringNativeIntro())
                return true;
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(RaceHost), nameof(RaceHost.PlacePlayerCar))]
    private static class PlacePlayerPatch
    {
        private static void Postfix(RaceHost __instance, RCC_CarControllerV3 __0) =>
            current?.native.RepairStockPlacement(__instance, __0);
    }

    [HarmonyPatch(typeof(RaceHost), nameof(RaceHost.PlaceOpponentCar))]
    private static class PlaceOpponentPatch
    {
        private static void Postfix(RaceHost __instance, RCC_CarControllerV3 __0) =>
            current?.native.RepairStockPlacement(__instance, __0);
    }

    [HarmonyPatch(typeof(RaceHost), nameof(RaceHost.PlaceCarsOnStartLine))]
    private static class LineUpPatch
    {
        private static void Postfix(RaceHost __instance)
        {
            if (current is not { disposed: false } race)
                return;
            race.native.RepairStockPlacement(__instance, __instance.playerCar_);
            race.native.RepairStockPlacement(__instance, __instance.opponentCar_);
        }
    }

    [HarmonyPatch(typeof(RaceEconomy), nameof(RaceEconomy.TakeMoneyAtStart))]
    private static class TakeStakesPatch
    {
        private static bool Prefix(GodConstant __0) => !IsPracticeEconomy(__0);
    }

    [HarmonyPatch(typeof(GodConstant), nameof(GodConstant.raceRewards))]
    private static class RewardPatch
    {
        private static bool Prefix(GodConstant __instance) => !IsPracticeEconomy(__instance);
    }

    [HarmonyPatch(typeof(GodConstant), nameof(GodConstant.changeMoneyRep))]
    private static class MoneyRepPatch
    {
        private static bool Prefix(GodConstant __instance) => !IsPracticeEconomy(__instance);
    }

    [HarmonyPatch(typeof(GodConstant), nameof(GodConstant.addNewUnlock))]
    private static class UnlockPatch
    {
        private static bool Prefix(GodConstant __instance) => !IsPracticeEconomy(__instance);
    }

    [HarmonyPatch(typeof(GodConstant), nameof(GodConstant.check_forPlayerUnlock_CHECKONLY))]
    private static class UnlockCheckPatch
    {
        private static bool Prefix(GodConstant __instance, ref bool __result)
        {
            if (!IsPracticeEconomy(__instance))
                return true;
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(GodConstant), nameof(GodConstant.PublishRaceTutorialProgress))]
    private static class RaceTutorialPatch
    {
        private static bool Prefix(GodConstant __instance) => !IsPracticeEconomy(__instance);
    }

    [HarmonyPatch(typeof(GodConstant), nameof(GodConstant.checkForNightEnd))]
    private static class NightEndPatch
    {
        private static bool Prefix(GodConstant __instance, ref bool __result)
        {
            if (!IsPracticeEconomy(__instance))
                return true;
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(drivingScene), nameof(drivingScene.start_race_returnToGame))]
    private static class ReturnToGamePatch
    {
        private static bool Prefix(drivingScene __instance)
        {
            if (current is not { disposed: false } race || !Same(race.world, __instance) || !IsPracticeEconomy(race.game)) return true;
            race.MarkReturning();
            return false;
        }
    }

    [HarmonyPatch(typeof(drivingScene), nameof(drivingScene.start_race_returnToMeetspot))]
    private static class ReturnToMeetspotPatch
    {
        private static bool Prefix(drivingScene __instance)
        {
            if (current is not { disposed: false } race || !Same(race.world, __instance) || !IsPracticeEconomy(race.game))
                return true;
            race.MarkReturning();
            return false;
        }
    }
}
