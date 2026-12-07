using System;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using Il2CppSystem.Threading;
using PlanetJem.Core;
using PlanetJem.Core.FloatingOrigin;
using PlanetJem.GameCamera;
using PlanetJem.Scenes;
using PlanetJem.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

[BepInPlugin("nr.prologue.switch", "Koto Prologue Switch", "0.4.0")]
public sealed class PrologueSwitch : BasePlugin
{
    internal static ManualLogSource Trace;
    internal static int VirtualKey;
    internal static KeyCode UnityKey;
    internal static string KeyName;
    internal static bool SaveSuspended;
    private static PrologueSwitchBehaviour behaviour;

    public static bool IsPrologueActive { get; private set; }

    public static event Action<bool> PrologueVisitChanged;

    internal static bool CanMountPrologueGeometry => behaviour && behaviour.CanMountPrologueGeometry;

    public static bool TryGetProloguePlayerPosition(out Vector3 originalPosition)
    {
        originalPosition = default;
        return behaviour != null && behaviour.TryGetOriginalPosition(out originalPosition);
    }

    internal static bool TryRestoreHarunaForLocation() => behaviour && behaviour.TryRestoreForLocation();

    public override void Load()
    {
        if (!OperatingSystem.IsWindows()) return;

        Trace = Log;
        var setting = Config.Bind("Controls", "SwitchKey", "F7", "Set a function key from F1 to F12.");
        var text = setting.Value.Trim().ToUpperInvariant();
        if (text.Length is 2 or 3 && text[0] == 'F' && int.TryParse(text.AsSpan(1), out var number) && number is >= 1 and <= 12)
        {
            VirtualKey = 0x6F + number;
            UnityKey = (KeyCode)(KeyCode.F1 + number - 1);
            KeyName = $"F{number}";
        }
        else
        {
            VirtualKey = 0x76;
            UnityKey = (KeyCode)KeyCode.F7;
            KeyName = "F7";
            Log.LogWarning("Invalid function-key setting. Using F7.");
        }

        new Harmony("nr.prologue.switch").PatchAll(typeof(PrologueSaveGuard));
        ClassInjector.RegisterTypeInIl2Cpp<PrologueSwitchBehaviour>();
        behaviour = AddComponent<PrologueSwitchBehaviour>();
        Log.LogInfo($"{KeyName} switches maps while stopped in free roam.");
    }

    internal static void PublishVisit(bool active)
    {
        if (IsPrologueActive == active) return;
        IsPrologueActive = active;
        var handlers = PrologueVisitChanged;
        if (handlers == null) return;
        foreach (Action<bool> handler in handlers.GetInvocationList())
        {
            try { handler(active); }
            catch (Exception error) { Trace.LogWarning(error); }
        }
    }
}

[HarmonyPatch(typeof(GodConstant), nameof(GodConstant.saveGame))]
internal static class PrologueSaveGuard
{
    private static bool Prefix() => !PrologueSwitch.SaveSuspended;
}

public sealed class PrologueSwitchBehaviour : MonoBehaviour
{
    private enum Phase { Haruna, PreparingDonor, HidingHaruna, SettlingDonor, Prologue, CoveringReturn, RestoringHaruna, Recovery, StockHandoff }

    private sealed class Transfer
    {
        public GodConstant Game;
        public drivingScene World;
        public RCC_CarControllerV3 Car;
        public Rigidbody Body;
        public FloatingOriginManager Origin;
        public Vector3 HarunaPosition;
        public Quaternion HarunaRotation;
        public float HarunaGroundHeight;
        public int HarunaGroundLayer;
        public RigidbodyConstraints Constraints;
        public bool CarControl;
        public bool WasChangingScene;
        public bool LocationLock;
        public bool AutoShift;
        public int SaveId;
        public SceneId StockScene;
    }

    private const string DonorRoot = "NR_PROLOGUE_IMPORTED_WORLD";
    private const string DonorStart = "NR_PROLOGUE_DRIVE_START";
    private const float SwitchSpeed = 5f;
    private const int RoadPhysicsLayer = 17;
    private static readonly Vector3 DonorSeparation = new(16384f, 0f, 16384f);
    private Phase phase;
    private Transfer transfer;
    private Transform donor;
    private Transform start;
    private Vector3 donorOrigin;
    private float nextDiscovery;
    private float deadline;
    private float offRoadSince = -1f;
    private float nextGroundCheck;
    private bool keyWasDown;
    private bool useUnityInput = true;
    private float nextKeyPress;
    private bool cancelRequested;
    private bool sceneHidden;
    private bool raceLocksSet;
    private CancellationTokenSource hideCancellation;
    private UniTask<bool> hide;
    private float coverStarted;
    private int coverFrame;
    private int readyFrame = -1;
    private bool donorUnavailable;
    private readonly KotoTransitionOverlay curtain = new();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    public PrologueSwitchBehaviour(IntPtr pointer) : base(pointer) { }

    internal bool CanMountPrologueGeometry => (phase == Phase.PreparingDonor && CurtainReady(Time.realtimeSinceStartup)) ||
        phase is Phase.HidingHaruna or Phase.SettlingDonor or Phase.Prologue;

    private void OnGUI()
    {
        if (phase == Phase.Prologue) KotoNavigation.Draw();
        curtain.Draw();
    }

    private void Update()
    {
        var state = GetAsyncKeyState(PrologueSwitch.VirtualKey);
        var held = (state & 0x8000) != 0;
        var downEdge = !keyWasDown && (held || (state & 1) != 0);
        var pressed = Application.isFocused && (downEdge || ReadUnityKey());
        keyWasDown = held;

        try
        {
            var now = Time.realtimeSinceStartup;
            pressed = pressed && now >= nextKeyPress;
            if (pressed) nextKeyPress = now + 0.25f;
            if (transfer != null && phase != Phase.StockHandoff && StockContextChanged())
                BeginStockHandoff(now);

            switch (phase)
            {
                case Phase.Haruna:
                    if (pressed) RequestEntry();
                    break;
                case Phase.PreparingDonor:
                    PrepareEntry(now);
                    break;
                case Phase.HidingHaruna:
                    CompleteEntry(now);
                    break;
                case Phase.SettlingDonor:
                    SettleEntry(now);
                    break;
                case Phase.Prologue:
                    if (pressed)
                    {
                        if (transfer.Car != null && transfer.Car.speed > SwitchSpeed)
                            Notify("Stop the car to return to Mount Haruna.");
                        else
                            RequestReturn();
                    }
                    else if (now >= nextGroundCheck)
                    {
                        nextGroundCheck = now + 0.3f;
                        ReturnIfFalling(now);
                    }
                    break;
                case Phase.CoveringReturn:
                    BeginReturn(now);
                    break;
                case Phase.RestoringHaruna:
                    CompleteReturn(now);
                    break;
                case Phase.Recovery:
                    if (pressed) RequestReturn();
                    break;
                case Phase.StockHandoff:
                    FinishStockHandoff(now);
                    break;
            }
        }
        catch (Exception error)
        {
            PrologueSwitch.Trace.LogError(error);
            if (phase == Phase.StockHandoff) return;
            if (transfer != null && phase is (Phase.PreparingDonor or Phase.HidingHaruna or Phase.SettlingDonor))
                donorUnavailable = true;
            if (transfer != null && phase is not (Phase.CoveringReturn or Phase.RestoringHaruna or Phase.Recovery))
            {
                try { RequestReturn(); return; }
                catch (Exception recoveryError) { PrologueSwitch.Trace.LogError(recoveryError); }
            }
            if (transfer != null) EnterRecovery();
        }
    }

    private bool ReadUnityKey()
    {
        if (!useUnityInput) return false;
        try { return Input.GetKeyDown(PrologueSwitch.UnityKey); }
        catch (Il2CppInterop.Runtime.Il2CppException)
        {
            useUnityInput = false;
            return false;
        }
    }

    private bool DiscoverDonor()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded) continue;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null || root.name != DonorRoot) continue;
                var rootTransform = root.transform;
                for (int child = 0; child < rootTransform.childCount; child++)
                {
                    var marker = rootTransform.GetChild(child);
                    if (marker.name != DonorStart) continue;
                    donor = rootTransform;
                    start = marker;
                    donorOrigin = donor.position;
                    donor.gameObject.SetActive(false);
                    PrologueSwitch.Trace.LogInfo("Original Prologue road is available.");
                    return true;
                }
            }
        }
        return false;
    }

    private void RequestEntry()
    {
        if (!KotoGeometryBehaviour.Current)
        {
            Notify("Кото недоступен. Подготовьте файлы карты по инструкции к моду.");
            return;
        }
        var game = GodConstant.Instance;
        var world = game?.floatingPoint_drivingScene;
        var car = world?.playerCar;
        var origin = FloatingOriginManager.Instance;
        var service = GameMaster.Scenes;
        if (game == null || (int)game.scene_currentType != GodConstant.Scene_currentType.FREEROAM ||
            service == null || (int)service.CurrentSceneId != SceneId.MountHaruna ||
            game.gameIsPaused || game.loading_StayInLoadingScreen || game.noEntryToLocationsOrPause || game.quittingGame || world == null ||
            world.player_changeScene || world.race_activeRaceHost != null || car == null || !car.canControl ||
            car.speed > SwitchSpeed || CameraSystem.cutHolds_ > 0 || (origin != null && origin.IsShifting))
        {
            Notify("Stop the car in Mount Haruna free roam before switching.");
            return;
        }

        var body = car.GetComponent<Rigidbody>();
        if (body == null || body.isKinematic || !TryGround(body.position, car, false, out var stockGround))
        {
            Notify("Park on the road before switching maps.");
            return;
        }


        transfer = new Transfer
        {
            Game = game,
            World = world,
            Car = car,
            Body = body,
            Origin = origin,
            HarunaPosition = body.position,
            HarunaRotation = body.rotation,
            HarunaGroundHeight = stockGround.point.y,
            HarunaGroundLayer = stockGround.collider.gameObject.layer,
            Constraints = body.constraints,
            CarControl = car.canControl,
            WasChangingScene = world.player_changeScene,
            LocationLock = game.noEntryToLocationsOrPause,
            AutoShift = origin != null && origin.autoShiftEnabled_,
            SaveId = game.player_currentDrivingCarSaveID,
            StockScene = service.CurrentSceneId
        };

        phase = Phase.PreparingDonor;
        deadline = Time.realtimeSinceStartup + 35f;
        nextDiscovery = 0f;
        OpenCurtain("КОТО", "Подготовка карты", 0.15f);
        PrologueSwitch.SaveSuspended = true;
        Freeze();
        raceLocksSet = true;
        game.noEntryToLocationsOrPause = true;
        world.player_changeScene = true;
        if (origin != null) origin.autoShiftEnabled_ = false;
        PrologueSwitch.Trace.LogInfo("F7 requested: preparing the original Prologue road while retaining the stock Haruna car.");
    }

    private void PrepareEntry(float now)
    {
        if (!CurtainReady(now)) return;
        if (!SameVehicle()) throw new InvalidOperationException("The transition lost the preserved Mount Haruna car.");
        KotoPlayable.BeginArrivalPreparation();
        if (donor == null || start == null)
        {
            if (now >= deadline) throw new TimeoutException("The original Prologue geometry is unavailable.");
            if (now < nextDiscovery) return;
            nextDiscovery = now + 0.15f;
            if (!DiscoverDonor()) return;
        }
        KotoPlayable.CaptureHarunaTraffic();
        SetCurtainStage("Переключение карты", 0.40f);
        hideCancellation = new CancellationTokenSource();
        phase = Phase.HidingHaruna;
        deadline = now + 20f;
        sceneHidden = true;
        hide = transfer.World.HideMapForInstanceAsync(hideCancellation.Token);
    }

    private void CompleteEntry(float now)
    {
        var pending = hide.GetAwaiter();
        if (!pending.IsCompleted)
        {
            if (now < deadline) return;
            if (cancelRequested) throw new TimeoutException("Mount Haruna map hiding did not stop.");
            cancelRequested = true;
            hideCancellation.Cancel();
            deadline = now + 5f;
            return;
        }

        bool hidden;
        try { hidden = pending.GetResult(); }
        finally
        {
            // The native UniTask source can be recycled immediately after GetResult.
            // Never inspect its token again during a stock scene handoff.
            hide = null;
            DisposeHideCancellation();
        }
        if (!hidden) throw new InvalidOperationException("The game could not hide the active map.");
        if (!SameVehicle() || donor == null || start == null) throw new InvalidOperationException("The transition lost its car or target road.");

        donor.position += transfer.HarunaPosition + DonorSeparation - start.position;
        donor.gameObject.SetActive(true);
        Physics.SyncTransforms();
        SetCurtainStage("Загрузка дороги", 0.65f);
        readyFrame = -1;
        phase = Phase.SettlingDonor;
        deadline = now + 20f;
    }

    private float arrivalLightingDeadline;

    private void SettleEntry(float now)
    {
        if (!SameVehicle() || donor == null || start == null)
            throw new InvalidOperationException("The transition lost its car or target road.");
        if (now >= deadline) throw new TimeoutException("The original Prologue arrival did not settle.");
        if (readyFrame < 0)
        {
            if (!KotoGeometryBehaviour.Current || !KotoGeometryBehaviour.Current.TryPrepareArrival(donor.InverseTransformPoint(start.position))) return;
            if (!TryGround(start.position, transfer.Car, true, out var ground))
                throw new InvalidOperationException("The original Prologue start lacks a drivable collider.");
            if (TryGround(start.position, transfer.Car, false, out var overlap) && overlap.point.y >= ground.point.y - 0.15f)
                throw new InvalidOperationException($"Stock collider {overlap.collider.name} overlaps the Prologue start.");

            var forward = Vector3.ProjectOnPlane(start.forward, ground.normal).normalized;
            if (forward.sqrMagnitude < 0.1f) throw new InvalidOperationException("The original Prologue road heading is invalid.");
            transfer.Body.position = ground.point + ground.normal * 0.85f;
            transfer.Body.rotation = Quaternion.LookRotation(forward, ground.normal);
            Physics.SyncTransforms();
            GameMaster.Replay?.ClearBuffer();
            readyFrame = Time.frameCount + 2;
            SetCurtainStage("Проверка покрытия", 0.89f);
            PrologueSwitch.Trace.LogInfo("F7 arrival footprint ready; checking original Prologue collision with controls held.");
            return;
        }

        if (Time.frameCount < readyFrame || !TryGround(transfer.Body.position, transfer.Car, true, out _)) return;
        if (!PrologueSwitch.IsPrologueActive)
        {
            SetCurtainStage("Карта и локации Кото", .92f);
            if (!KotoPlayable.PrepareArrivalContent()) return;
            PrologueSwitch.PublishVisit(true);
            readyFrame = Time.frameCount + 2;
            arrivalLightingDeadline = Math.Min(deadline - .2f, now + 4.5f);
            SetCurtainStage("Подготовка освещения", .95f);
            return;
        }
        if (now < arrivalLightingDeadline && !KotoBakedLighting.ArrivalLightingReady) return;
        PrologueSwitch.Trace.LogInfo($"F7 arrival lighting: {KotoBakedLighting.AppliedAtlases} native lightmaps loaded; ready={KotoBakedLighting.ArrivalLightingReady}.");
        transfer.World.player_changeScene = transfer.WasChangingScene;
        transfer.Game.noEntryToLocationsOrPause = transfer.LocationLock;
        Unfreeze();
        phase = Phase.Prologue;
        offRoadSince = -1f;
        CloseCurtain();
        if (KotoNavigation.IsReady)
            Notify($"Кото · {KotoNavigation.MapKeyLabel} карта · {PrologueSwitch.KeyName} назад");
        else
            Notify($"Кото загружен · {PrologueSwitch.KeyName} назад");
    }

    private void RequestReturn()
    {
        AdoptSettledRaceCar();
        if (!KotoPlayable.BeforeMapReturn()) return;
        if (!SameVehicle())
            throw new InvalidOperationException("The original Mount Haruna car is missing. A return would be unsafe.");
        Freeze();
        transfer.World.player_changeScene = true;
        transfer.Game.noEntryToLocationsOrPause = true;
        phase = Phase.CoveringReturn;
        deadline = Time.realtimeSinceStartup + 8f;
        OpenCurtain("ХАРУНА", "Возврат на карту", 0.15f);
        if (hide != null && !cancelRequested)
        {
            cancelRequested = true;
            hideCancellation.Cancel();
        }
    }

    private void BeginReturn(float now)
    {
        if (!CurtainReady(now)) return;
        if (!SameVehicle()) throw new InvalidOperationException("Original Mount Haruna vehicle is unavailable.");
        if (hide != null)
        {
            var pending = hide.GetAwaiter();
            if (!pending.IsCompleted)
            {
                if (now < deadline) return;
                throw new TimeoutException("The stock map hide is still cancelling.");
            }
            try { _ = pending.GetResult(); }
            catch (Exception error) { PrologueSwitch.Trace.LogDebug(error.Message); }
            finally
            {
                hide = null;
                DisposeHideCancellation();
            }
        }
        KotoPlayable.OnMapReturnStarted();
        if (donor != null)
        {
            donor.gameObject.SetActive(false);
            donor.position = donorOrigin;
        }
        transfer.Body.position = transfer.HarunaPosition;
        transfer.Body.rotation = transfer.HarunaRotation;
        if (sceneHidden)
        {
            transfer.World.ShowMapAfterInstance();
            sceneHidden = false;
        }
        Physics.SyncTransforms();
        phase = Phase.RestoringHaruna;
        deadline = now + 20f;
        readyFrame = -1;
        SetCurtainStage("Восстановление дороги", 0.55f);
        PrologueSwitch.PublishVisit(false);
        PrologueSwitch.Trace.LogInfo("Returning to Mount Haruna.");
    }

    private void CompleteReturn(float now)
    {
        if (!SameVehicle()) throw new InvalidOperationException("Original Mount Haruna vehicle is unavailable.");
        if (!TryGround(transfer.HarunaPosition, transfer.Car, false, out var ground) ||
            ground.collider.gameObject.layer != transfer.HarunaGroundLayer ||
            Mathf.Abs(ground.point.y - transfer.HarunaGroundHeight) > 0.85f)
        {
            readyFrame = -1;
            if (now < deadline) return;
            throw new TimeoutException("The original Mount Haruna road did not reload beneath the car.");
        }
        if (readyFrame < 0)
        {
            readyFrame = Time.frameCount + 2;
            SetCurtainStage("Харуна готова", 1f);
            return;
        }
        if (Time.frameCount < readyFrame) return;

        transfer.Game.noEntryToLocationsOrPause = transfer.LocationLock;
        transfer.World.player_changeScene = transfer.WasChangingScene;
        if (transfer.Origin != null) transfer.Origin.autoShiftEnabled_ = transfer.AutoShift;
        GameMaster.Replay?.ClearBuffer();
        Unfreeze();
        var failedEntry = donorUnavailable;
        ResetTransfer();
        Notify("Back on Mount Haruna.");
        if (failedEntry) Notify("Кото не загрузился. Машина осталась на исходной дороге Харуны.");
        KotoPlayable.OnHarunaRestored();
    }

    internal bool TryRestoreForLocation()
    {
        if (phase != Phase.Prologue || !SameVehicle() || transfer.Car.speed > SwitchSpeed) return false;
        RequestReturn();
        return phase == Phase.CoveringReturn;
    }

    private void AdoptSettledRaceCar()
    {
        if (transfer == null || SameVehicle() || !KotoPlayable.TryGetSettledPlayer(out var player) || !player || !player.rigid ||
            transfer.World.playerCar != player || transfer.Game.player_currentDrivingCarSaveID != transfer.SaveId) return;
        transfer.Car = player;
        transfer.Body = player.rigid;
    }

    internal bool TryGetOriginalPosition(out Vector3 originalPosition)
    {
        originalPosition = default;
        if (phase != Phase.Prologue || donor == null || transfer == null) return false;
        if (NR.Koto.KotoSouthKibaGarage.TryGetParkedWorldPosition(out var garageParked))
        {
            originalPosition = donor.InverseTransformPoint(garageParked);
            return true;
        }
        if (NR.Koto.KotoTatsumiMeetspot.HasControl && NR.Koto.KotoTatsumiMeetspot.TryGetParkedWorldPosition(out var parked))
        {
            originalPosition = donor.InverseTransformPoint(parked);
            return true;
        }
        if (KotoPlayable.OwnsRacePlayer(transfer.World, transfer.SaveId))
        {
            if (!KotoPlayable.TryGetRacePlayerWorldPosition(transfer.World, transfer.SaveId, out var position)) return false;
            originalPosition = donor.InverseTransformPoint(position);
            return true;
        }
        if (!SameVehicle()) return false;
        originalPosition = donor.InverseTransformPoint(transfer.Body.position);
        return true;
    }

    private bool StockContextChanged()
    {
        var game = GodConstant.Instance;
        var service = GameMaster.Scenes;
        return game == null || game != transfer.Game || (int)game.scene_currentType != GodConstant.Scene_currentType.FREEROAM ||
               game.floatingPoint_drivingScene != transfer.World ||
               (service != null && service.CurrentSceneId != transfer.StockScene);
    }

    private void BeginStockHandoff(float now)
    {
        phase = Phase.StockHandoff;
        deadline = now + 8f;
        CloseCurtain();
        KotoPlayable.OnStockHandoff();
        if (donor != null)
        {
            donor.gameObject.SetActive(false);
            donor.position = donorOrigin;
        }
        PrologueSwitch.PublishVisit(false);
        if (hide != null && !hide.GetAwaiter().IsCompleted) hideCancellation?.Cancel();
        PrologueSwitch.Trace.LogInfo("Stock scene changed; relinquishing the Prologue visit to the game's loader.");
    }

    private void FinishStockHandoff(float now)
    {
        var game = GodConstant.Instance;
        if (!StockDestinationReady(game)) return;
        if (now < deadline && hide != null && !hide.GetAwaiter().IsCompleted) return;

        if (transfer.Origin != null && FloatingOriginManager.Instance == transfer.Origin)
            transfer.Origin.autoShiftEnabled_ = transfer.AutoShift;
        if (game == transfer.Game && game.noEntryToLocationsOrPause == true)
            game.noEntryToLocationsOrPause = transfer.LocationLock;

        // Here the stock loader owns the destination world, car and map presentation.
        ResetTransfer();
        PrologueSwitch.Trace.LogInfo("Stock scene ready; normal game saving restored.");
    }

    private static bool StockDestinationReady(GodConstant game)
    {
        if (game == null || game.quittingGame || game.loading_StayInLoadingScreen || CameraSystem.cutHolds_ > 0) return false;
        var world = game.floatingPoint_drivingScene;
        switch ((int)game.scene_currentType)
        {
            case GodConstant.Scene_currentType.START:
                return GameMaster.Scenes != null && (int)GameMaster.Scenes.CurrentSceneId == SceneId.MainMenu;
            case GodConstant.Scene_currentType.GARAGE:
                return game.currenthomegarage != null && !game.currenthomegarage.IsSpawningGarageCars;
            case GodConstant.Scene_currentType.FREEROAM:
                return world != null && !world.player_changeScene && world.playerCar != null;
            case GodConstant.Scene_currentType.MEETSPOT:
            case GodConstant.Scene_currentType.STORAGE:
                return world != null && !world.player_changeScene;
            default:
                return false;
        }
    }

    private void ResetTransfer()
    {
        DisposeHideCancellation();
        hide = null;
        cancelRequested = false;
        raceLocksSet = false;
        sceneHidden = false;
        donorUnavailable = false;
        readyFrame = -1;
        transfer = null;
        phase = Phase.Haruna;
        CloseCurtain();
        PrologueSwitch.SaveSuspended = false;
        PrologueSwitch.PublishVisit(false);
    }

    private bool SameVehicle()
    {
        return transfer?.Game != null && transfer.World != null && transfer.Car != null && transfer.Body != null &&
               transfer.Game.floatingPoint_drivingScene == transfer.World && transfer.World.playerCar == transfer.Car &&
               transfer.Game.player_currentDrivingCarSaveID == transfer.SaveId;
    }

    private void ReturnIfFalling(float now)
    {
        if (NR.Koto.KotoSouthKibaGarage.TryGetParkedWorldPosition(out _) || NR.Koto.KotoTatsumiMeetspot.HasControl ||
            KotoPlayable.OwnsRacePlayer(transfer.World, transfer.SaveId)) return;
        AdoptSettledRaceCar();
        if (!SameVehicle()) throw new InvalidOperationException("The preserved Mount Haruna car changed during the Prologue visit.");
        if (donor == null || start == null)
        {
            RequestReturn();
            return;
        }
        if (transfer.Body.linearVelocity.y > -3f || TryGround(transfer.Body.position, transfer.Car, true, out _))
        {
            offRoadSince = -1f;
            return;
        }
        if (offRoadSince < 0f) offRoadSince = now;
        if (now - offRoadSince >= 1.2f) RequestReturn();
    }

    private bool TryGround(Vector3 at, RCC_CarControllerV3 car, bool useDonor, out RaycastHit nearest)
    {
        nearest = default;
        float closest = float.PositiveInfinity;
        var hits = Physics.RaycastAll(at + Vector3.up * 3f, Vector3.down, 12f, -1, (QueryTriggerInteraction)QueryTriggerInteraction.Ignore);
        foreach (var hit in hits)
        {
            var collider = hit.collider;
            if (collider == null || collider.transform.IsChildOf(car.transform) || hit.normal.y < 0.45f)
                continue;
            bool isDonor = donor != null && (collider.transform == donor || collider.transform.IsChildOf(donor));
            if (isDonor != useDonor || (isDonor && collider.gameObject.layer != RoadPhysicsLayer) || hit.distance >= closest) continue;
            nearest = hit;
            closest = hit.distance;
        }
        return closest != float.PositiveInfinity;
    }

    private void Freeze()
    {
        transfer.Car.gasInput = 0f;
        transfer.Car.canControl = false;
        transfer.Body.linearVelocity = Vector3.zero;
        transfer.Body.angularVelocity = Vector3.zero;
        transfer.Body.constraints = (RigidbodyConstraints)RigidbodyConstraints.FreezeAll;
    }

    private void Unfreeze()
    {
        transfer.Body.constraints = transfer.Constraints;
        transfer.Car.canControl = transfer.CarControl;
    }

    private void EnterRecovery()
    {
        phase = Phase.Recovery;
        CloseCurtain();
        PrologueSwitch.PublishVisit(false);
        if (transfer.Body != null) transfer.Body.constraints = (RigidbodyConstraints)RigidbodyConstraints.FreezeAll;
        if (transfer.Car != null) transfer.Car.canControl = false;
        if (raceLocksSet && transfer.Game != null) transfer.Game.noEntryToLocationsOrPause = true;
        Notify($"Return is waiting for a safe road. Press {PrologueSwitch.KeyName} to retry.");
    }

    private void DisposeHideCancellation()
    {
        hideCancellation?.Dispose();
        hideCancellation = null;
    }

    private void OpenCurtain(string destination, string message, float progress)
    {
        coverStarted = Time.realtimeSinceStartup;
        coverFrame = Time.frameCount;
        curtain.Show(destination, message, progress);
    }

    private bool CurtainReady(float now)
    {
        if (Time.frameCount < coverFrame + 2 || now - coverStarted < 0.20f) return false;
        return curtain.HasPainted || Application.isBatchMode || now - coverStarted >= 0.9f;
    }

    private void SetCurtainStage(string message, float progress)
    {
        curtain.SetStage(message, progress);
    }

    private void CloseCurtain()
    {
        curtain.Hide();
    }

    private static void Notify(string message)
    {
        PrologueSwitch.Trace.LogInfo(message);
        try { StatusBanner.Show(false, message, "", (StatusBannerId)StatusBannerId.Generic); }
        catch (Exception error) { PrologueSwitch.Trace.LogDebug(error.Message); }
    }
}
