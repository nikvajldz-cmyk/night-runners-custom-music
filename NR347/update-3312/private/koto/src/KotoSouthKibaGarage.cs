#nullable disable

using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Il2CppInterop.Runtime;
using PlanetJem.Core;
using PlanetJem.GameCamera;
using PlanetJem.Scenes;
using PlanetJem.UI;
using PlanetJem.Walk;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Bindings;
using UnityEngine.ResourceManagement;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using SceneOperation = UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<UnityEngine.ResourceManagement.ResourceProviders.SceneInstance>;

namespace NR.Koto;

internal static class KotoSouthKibaGarage
{
    private const int GarageScene = (int)SouthKibaGarageBinding.DonorGarageScene;
    private const int KotoScene = (int)SouthKibaGarageBinding.DonorWorldScene;
    private const float ApproachDistance = 13f;
    private const float CabinExitDistance = 3.5f;
    private const float FurnitureReach = 1.9f;
    private const float FurnitureHeightTolerance = 1.65f;
    private const float RestHours = 0.5f;
    private const float NightEndMargin = 0.75f;
    private const int DonorRoadMask = 1 << 17;
    private static readonly Vector3 Driveway = new(1852.2511f, 16.27041f, -1810.3857f);

    private enum RoomAction { None, Exit, Bed, Computer }

    private static ManualLogSource trace;
    private static bool enabled;
    private static string keyName;
    private static int virtualKey;
    private static bool keyHeld;
    private static bool prompted;
    private static bool ownershipRegistered;
    private static float nextTemplateCheck;
    private static float quoteExpires;
    private static int quotedPrice;
    private static LocalController walkTemplate;
    private static SouthKibaGarageBinding portal;
    private static Transform exteriorFrame;
    private static GameObject door;
    private static Collider blocker;
    private static GameObject exteriorInterior;
    private static drivingScene portalWorld;
    private static Room room;
    private static SouthKibaPurchase purchase;
    private static int doorRequest;
    private static homegarageSpot.HouseSaveID oldLoadingGarage;
    private static bool restoreLoadingGarage;

    internal static bool HasControl => room != null || purchase != null || doorRequest != 0;
    internal static string KeyName => keyName;

    internal static bool TryGetParkedWorldPosition(out Vector3 original)
    {
        original = room?.OutsidePosition ?? default;
        return room != null;
    }

    internal static void Initialize(ConfigFile config, ManualLogSource log)
    {
        trace = log;
        if (!config.Bind("Controls", "EnableSouthKibaGarage", true, "Enable original South Kiba garage access and purchase.").Value) return;

        var setting = config.Bind("Controls", "SouthKibaGarageKey", "F10", "South Kiba action key from F1 to F12.");
        var value = setting.Value.Trim().ToUpperInvariant();
        if (value.Length is not (2 or 3) || value[0] != 'F' || !int.TryParse(value.AsSpan(1), out var key) || key is < 1 or > 12) key = 10;
        if ($"F{key}" == PrologueSwitch.KeyName) key = key == 10 ? 11 : 10;
        keyName = $"F{key}";
        virtualKey = 0x6F + key;

        var harmony = new Harmony("nr.prologue.south-kiba");
        harmony.PatchAll(typeof(DoorDispatch));
        harmony.PatchAll(typeof(DetachBeforeBulkUnload));
        harmony.PatchAll(typeof(DetachBeforeSingleUnload));
        enabled = true;
    }

    internal static void Tick(KotoGeometryBehaviour geometry)
    {
        if (!enabled) return;
        if (keyName == PrologueSwitch.KeyName)
        {
            keyName = keyName == "F10" ? "F11" : "F10";
            virtualKey = keyName == "F10" ? 0x79 : 0x7A;
            keyHeld = false;
        }
        var held = (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
        var pressed = held && !keyHeld && Application.isFocused;
        keyHeld = held;
        try
        {
            CaptureNativeWalker();
            var game = GodConstant.Instance;
            var world = game?.floatingPoint_drivingScene;
            if (restoreLoadingGarage && game && world == portalWorld)
            {
                game.loading_currentHomegarage = oldLoadingGarage;
                restoreLoadingGarage = false;
            }

            if (room != null)
            {
                TickRoom(game, world, pressed);
                return;
            }
            if (!PrologueSwitch.IsPrologueActive || !PrologueSwitch.SaveSuspended || !geometry || !geometry.MapFrame)
            {
                ResetApproach();
                DisposePortal();
                return;
            }
            if (!CanUseDriveway(game, world, geometry.MapFrame))
            {
                doorRequest = 0;
                ResetApproach();
                if (portal != null) DisposePortal();
                return;
            }

            var owned = OwnsGarage(game);
            if (!EnsurePortal(geometry.MapFrame, world, owned))
            {
                if (pressed) Tell("Гараж South Kiba ещё загружается.");
                return;
            }
            if (doorRequest == GarageScene)
            {
                doorRequest = 0;
                if (owned) EnterRoom(game, world);
                return;
            }
            if (!prompted)
            {
                prompted = true;
                Tell(owned ? $"{keyName} · Войти в гараж South Kiba" : $"{keyName} · Узнать цену гаража South Kiba");
            }
            if (!pressed) return;
            if (!OwnsGarage(game)) ShowOrConfirmOffer(game, world);
            else game.UI_Data.StartLoadingScreen1(SouthKibaGarageBinding.DonorGarageScene, 0f, false);
        }
        catch (Exception error)
        {
            trace.LogError(error);
            RecoverFromStockChange();
            Tell("Гараж South Kiba недоступен. Машина остаётся у въезда.");
        }
    }

    internal static bool BeforeMapReturn()
    {
        if (room != null) return false;
        doorRequest = 0;
        ResetApproach();
        DisposePortal();
        return true;
    }

    internal static void OnHarunaRestored()
    {
        var confirmed = purchase;
        purchase = null;
        if (confirmed == null) return;
        try
        {
            confirmed.TryCommit(out var result);
            Tell(result);
        }
        catch (Exception error)
        {
            trace.LogError(error);
            Tell("Игра не подтвердила сохранение покупки. Проверьте баланс и владение перед новой попыткой.");
        }
    }

    internal static void OnStockHandoff() => RecoverFromStockChange();

    private static void CaptureNativeWalker()
    {
        if (walkTemplate || Time.realtimeSinceStartup < nextTemplateCheck) return;
        nextTemplateCheck = Time.realtimeSinceStartup + 0.25f;
        var native = GodConstant.Instance?.currenthomegarage?.localController_;
        if (!native || !native.VirtualCamera) return;

        var holder = new GameObject("NR_KOTO_SOUTH_KIBA_WALK_TEMPLATE");
        holder.SetActive(false);
        try
        {
            UnityEngine.Object.DontDestroyOnLoad(holder);
            var clone = UnityEngine.Object.Instantiate(native.gameObject, holder.transform, false);
            walkTemplate = clone.GetComponent<LocalController>();
            if (!walkTemplate) throw new InvalidOperationException("The stock garage walking rig was unavailable.");
        }
        catch
        {
            UnityEngine.Object.Destroy(holder);
            throw;
        }
    }

    private static bool CanUseDriveway(GodConstant game, drivingScene world, Transform frame)
    {
        if (!game || !world || !game.UI_Data || !world.playerCar || world.playerCar != game.playerCar ||
            !world.playerCar.canControl || world.playerCar.speed > 5f || game.gameIsPaused || game.quittingGame ||
            game.race_currentDetails != null || world.race_activeRaceHost || CameraSystem.cutHolds_ > 0 ||
            world.player_changeScene || (int)game.scene_currentType != GodConstant.Scene_currentType.FREEROAM ||
            !frame.gameObject.activeInHierarchy) return false;
        var delta = frame.InverseTransformPoint(world.playerCar.transform.position) - Driveway;
        return Mathf.Abs(delta.y) <= 3.2f && delta.x * delta.x + delta.z * delta.z <= ApproachDistance * ApproachDistance;
    }

    private static bool OwnsGarage(GodConstant game) => game.owned_homeGarages != null &&
        game.owned_homeGarages.Contains(SouthKibaGarageBinding.HouseId);

    private static bool EnsurePortal(Transform frame, drivingScene world, bool owned)
    {
        if (portal != null && (exteriorFrame != frame || portalWorld != world || !door || !blocker || !exteriorInterior)) DisposePortal();
        if (portal == null)
        {
            var sector = NamedChild(frame, "C1_AREA_2,3");
            door = NamedChild(sector, "GARAGE_DOOR", render: true)?.gameObject;
            blocker = NamedChild(sector, "GARAGE_DOOR", collide: true)?.GetComponent<Collider>();
            exteriorInterior = NamedChild(sector, ".PLAYER_GARAGE (1)", render: true)?.gameObject;
            if (!door || !blocker || !exteriorInterior || !File.Exists(Path.Combine(KotoGeometryProbe.GameplayContentPath,
                    "interior-caches", "Car Garage", "manifest.json"))) return false;

            portal = SouthKibaGarageBinding.Stage(frame, world, door: door, doorBlocker: blocker.gameObject,
                interiorVisibility: exteriorInterior, downwardEntryTolerance: 4.75f);
            portalWorld = world;
            exteriorFrame = frame;
        }
        if (owned && walkTemplate && !ownershipRegistered)
        {
            portal.Activate(id => (int)id is KotoScene or GarageScene, phone: null);
            ownershipRegistered = true;
        }
        return true;
    }

    private static void ShowOrConfirmOffer(GodConstant game, drivingScene world)
    {
        if (!walkTemplate)
        {
            Tell("Откройте родной гараж в Харуне перед покупкой South Kiba.");
            return;
        }
        var offer = portal.DryRun();
        if (offer.Price <= 0 || offer.ParkingSpaces != 2 || offer.AlreadyOwned)
            throw new InvalidOperationException("The native South Kiba quote was invalid.");
        if (game.player_Money < offer.Price || !game.canPlayerAffordCost(offer.Price, false))
        {
            ResetApproach();
            prompted = true;
            Tell($"South Kiba стоит ¥{offer.Price:N0}. На вашем счету ¥{game.player_Money:N0}.");
            return;
        }

        var now = Time.realtimeSinceStartup;
        if (quotedPrice != offer.Price || now > quoteExpires)
        {
            quotedPrice = offer.Price;
            quoteExpires = now + 12f;
            Tell($"South Kiba · ¥{offer.Price:N0} · {offer.ParkingSpaces} места. Нажмите {keyName} ещё раз. Для сохранения покупки игра вернёт вас в Харуну.");
            return;
        }
        purchase = new SouthKibaPurchase(game, world, offer.Price);
        if (!PrologueSwitch.TryRestoreHarunaForLocation())
        {
            purchase = null;
            Tell("Сначала остановитесь у гаража, затем подтвердите покупку.");
        }
    }

    private static void EnterRoom(GodConstant game, drivingScene world)
    {
        if (!walkTemplate || !ownershipRegistered)
        {
            Tell("Откройте родной гараж в Харуне, чтобы подготовить режим ходьбы.");
            return;
        }
        var body = world.playerCar.rigid;
        if (!body || !Room.TryFloor(exteriorFrame, body.position, DonorRoadMask, out var road))
        {
            Tell("Остановитесь на дороге у въезда в гараж South Kiba.");
            return;
        }
        room = new Room(game, world, door, blocker, exteriorFrame, road);
        room.Open(walkTemplate);
        Tell($"South Kiba · {keyName} у кровати, компьютера или ворот");
    }

    private static void TickRoom(GodConstant game, drivingScene world, bool pressed)
    {
        if (!room.SameStockContext(game, world) || !PrologueSwitch.IsPrologueActive)
        {
            RecoverFromStockChange();
            return;
        }
        if (room.Unloading)
        {
            if (!room.UnloadCompleted) return;
            ConfirmExit();
            return;
        }
        if (!room.SceneLoaded)
        {
            RecoverFromStockChange();
            return;
        }
        room.VerifyWalkingContext();
        if (doorRequest == KotoScene)
        {
            doorRequest = 0;
            room.BeginExit();
            return;
        }
        if (game.gameIsPaused || game.quittingGame) return;

        var action = room.NearbyAction;
        if (!pressed)
        {
            room.PromptFor(action);
            return;
        }
        switch (action)
        {
            case RoomAction.Exit:
                game.UI_Data.StartLoadingScreen1(SouthKibaGarageBinding.DonorWorldScene, 0f, false);
                break;
            case RoomAction.Bed:
                RestOnBed(game);
                break;
            case RoomAction.Computer:
                ShowComputerInventory(game);
                break;
            default:
                Tell("Подойдите к кровати, компьютеру или воротам гаража South Kiba.");
                break;
        }
    }

    private static void RestOnBed(GodConstant game)
    {
        var clock = GameMaster.Clock;
        if (!clock || game.nightEnd || game.loading_StayInLoadingScreen || CameraSystem.cutHolds_ > 0)
        {
            Tell("Сейчас отдохнуть нельзя.");
            return;
        }
        var before = clock.NightHours;
        var remaining = clock.NightLength - before;
        if (!float.IsFinite(before) || !float.IsFinite(remaining) || before < 0f || remaining < RestHours + NightEndMargin)
        {
            Tell("До конца ночи осталось мало времени для отдыха.");
            return;
        }

        // The native clock advances within this night. Night-end would replace the stock garage and car.
        clock.AdvanceTime(RestHours);
        var elapsed = clock.NightHours - before;
        if (!float.IsFinite(elapsed) || Mathf.Abs(elapsed - RestHours) > 0.02f)
        {
            trace.LogWarning($"South Kiba bed: expected 0.5 game hours, clock advanced {elapsed:F3}.");
            Tell("Игровые часы не подтвердили отдых.");
            return;
        }
        trace.LogInfo($"KOTO GARAGE bed advanced the stock clock by {elapsed:F3} game hours in the same room.");
        Tell("Отдых в South Kiba · прошло 30 игровых минут.");
    }

    private static void ShowComputerInventory(GodConstant game)
    {
        var owned = game.allOwnedCars;
        if (owned == null)
        {
            Tell("Компьютер South Kiba не получил список машин.");
            return;
        }

        // Stock homeGarageLoadCars reloads the owned roster and may write a fallback current-car key.
        // Read the loaded records instead, using the same garage ID and current-car/starter filters.
        var stored = 0;
        for (var i = 0; i < owned.Count; i++)
        {
            var record = owned[i];
            if (record != null && record.garage_carLocation == (int)SouthKibaGarageBinding.HouseId &&
                record.saveID != game.player_currentDrivingCarSaveID &&
                (int)record.modelType != car_carOrigin.ModelType.sannis_livisa_coupe_1999_spec_R_STARTERCAR)
                stored++;
        }
        var slots = homegarageSpot.homegarage_getParkingSpaces(SouthKibaGarageBinding.HouseId);
        Tell($"Компьютер South Kiba · занято мест хранения {stored}/{slots}.");
    }


    private static void ConfirmExit()
    {
        room.CompleteExit();
        room = null;
        ResetApproach();
        Tell("Вы вышли из гаража South Kiba. Это ваша прежняя машина.");
    }

    private static void RecoverFromStockChange()
    {
        purchase = null;
        doorRequest = 0;
        if (restoreLoadingGarage && GodConstant.Instance && GodConstant.Instance.floatingPoint_drivingScene == portalWorld)
            GodConstant.Instance.loading_currentHomegarage = oldLoadingGarage;
        restoreLoadingGarage = false;
        var oldRoom = room;
        room = null;
        try { oldRoom?.Abort(); }
        catch (Exception error) { trace.LogError(error); }
        try { DisposePortal(); }
        catch (Exception error) { trace.LogError(error); }
        ResetApproach();
    }

    private static void DisposePortal()
    {
        var old = portal;
        portal = null;
        ownershipRegistered = false;
        portalWorld = null;
        exteriorFrame = null;
        old?.Dispose();
    }

    private static void ResetApproach()
    {
        prompted = false;
        quotedPrice = 0;
        quoteExpires = 0f;
    }

    private static void Tell(string message)
    {
        trace.LogInfo(message);
        try { StatusBanner.Show(false, message, "", (StatusBannerId)StatusBannerId.Generic); }
        catch (Exception error) { trace.LogDebug(error.Message); }
    }

    private static Transform NamedChild(Transform parent, string name, bool render = false, bool collide = false)
    {
        if (!parent) return null;
        for (var i = 0; i < parent.childCount; i++)
        {
            var target = parent.GetChild(i);
            if (target.name == name && (!render || target.GetComponent<MeshRenderer>()) && (!collide || target.GetComponent<Collider>())) return target;
        }
        return null;
    }

    [HarmonyPatch(typeof(RCC_DashboardInputs), nameof(RCC_DashboardInputs.StartLoadingScreen1))]
    private static class DoorDispatch
    {
        private static bool Prefix(SceneId __0)
        {
            var id = (int)__0;
            if (id is not (KotoScene or GarageScene))
            {
                if (room != null || purchase != null || portal != null) RecoverFromStockChange();
                return true;
            }
            if (!PrologueSwitch.IsPrologueActive) return false;
            var game = GodConstant.Instance;
            if (id == GarageScene && room == null && portal != null && game && OwnsGarage(game) &&
                CanUseDriveway(game, portalWorld, exteriorFrame))
            {
                oldLoadingGarage = game.loading_currentHomegarage;
                restoreLoadingGarage = true;
                doorRequest = id;
            }
            else if (id == KotoScene && room != null && room.AtExit)
            {
                doorRequest = id;
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(SceneLoader), nameof(SceneLoader.UnloadAllAdditiveAsync))]
    private static class DetachBeforeBulkUnload
    {
        private static void Prefix(SceneLoader __instance)
        {
            if (room?.UsesLoader(__instance) == true) RecoverFromStockChange();
        }
    }

    [HarmonyPatch(typeof(SceneLoader), nameof(SceneLoader.UnloadAdditiveAsync))]
    private static class DetachBeforeSingleUnload
    {
        private static void Prefix(SceneLoader __instance, SceneId __0)
        {
            if ((int)__0 == GarageScene && room?.UsesLoader(__instance) == true) RecoverFromStockChange();
        }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private sealed class Room
    {
        private static readonly Vector3 Separation = new(128f, 64f, 128f);
        private readonly GodConstant game;
        private readonly drivingScene world;
        private readonly RCC_CarControllerV3 car;
        private readonly Rigidbody body;
        private readonly Vector3 parkedPosition;
        private readonly Quaternion parkedRotation;
        private readonly Vector3 originalVelocity;
        private readonly Vector3 originalAngularVelocity;
        private readonly float rideHeight;
        private readonly RigidbodyConstraints oldConstraints;
        private readonly bool oldControl;
        private readonly GameObject door;
        private readonly Collider blocker;
        private readonly bool oldDoor;
        private readonly bool oldBlocker;
        private readonly bool oldDrivingCamera;
        private readonly Transform mapFrame;
        private readonly int carSaveId;
        private Scene scene;
        private SceneLoader loader;
        private SceneOperation handle;
        private bool registered;
        private KotoGeometryBehaviour.ImportedInterior interior;
        private LocalController walker;
        private AsyncOperation unload;
        private float deadline;
        private bool cameraVerified;
        private Vector3? bayPosition;
        private RoomAction lastPrompt;

        internal Room(GodConstant game, drivingScene world, GameObject door, Collider blocker, Transform mapFrame, RaycastHit road)
        {
            this.game = game;
            this.world = world;
            this.door = door;
            this.blocker = blocker;
            this.mapFrame = mapFrame;
            car = world.playerCar;
            body = car.rigid;
            if (!body || body.isKinematic) throw new InvalidOperationException("The parked car had no controllable body.");
            carSaveId = game.player_currentDrivingCarSaveID;
            parkedPosition = body.position;
            parkedRotation = body.rotation;
            originalVelocity = body.linearVelocity;
            originalAngularVelocity = body.angularVelocity;
            rideHeight = Vector3.Dot(parkedPosition - road.point, road.normal);
            oldConstraints = body.constraints;
            oldControl = car.canControl;
            oldDoor = door.activeSelf;
            oldBlocker = blocker.enabled;
            oldDrivingCamera = world.player_mainCam && world.player_mainCam.virtualCamera_ && world.player_mainCam.virtualCamera_.enabled;
        }

        internal Vector3 OutsidePosition => parkedPosition;
        internal bool AtExit => interior != null && walker && cameraVerified &&
            Vector3.Distance(walker.transform.position, interior.GetPoint("exit").position) <= CabinExitDistance;

        internal RoomAction NearbyAction
        {
            get
            {
                if (interior == null || !walker || !cameraVerified || !walker.CanProcessInput) return RoomAction.None;
                if (AtExit) return RoomAction.Exit;
                var at = walker.transform.position;
                var bed = FurnitureDistance(at, interior.GetPoint("bed").position);
                var computer = FurnitureDistance(at, interior.GetPoint("computer").position);
                if (float.IsPositiveInfinity(bed) && float.IsPositiveInfinity(computer)) return RoomAction.None;
                return bed <= computer ? RoomAction.Bed : RoomAction.Computer;
            }
        }

        internal void PromptFor(RoomAction action)
        {
            if (action == lastPrompt) return;
            lastPrompt = action;
            switch (action)
            {
                case RoomAction.Exit: Tell($"{keyName} · Выйти к машине"); break;
                case RoomAction.Bed: Tell($"{keyName} · Отдохнуть 30 игровых минут"); break;
                case RoomAction.Computer: Tell($"{keyName} · Посмотреть места хранения"); break;
            }
        }

        private static float FurnitureDistance(Vector3 at, Vector3 point)
        {
            var delta = at - point;
            var lateral = delta.x * delta.x + delta.z * delta.z;
            return Mathf.Abs(delta.y) <= FurnitureHeightTolerance && lateral <= FurnitureReach * FurnitureReach
                ? lateral : float.PositiveInfinity;
        }
        internal bool SceneLoaded => scene.IsValid() && scene.isLoaded;
        internal bool Unloading => unload != null;
        internal bool UnloadCompleted
        {
            get
            {
                if (unload.isDone) return true;
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("South Kiba did not unload within its scene deadline.");
                return false;
            }
        }

        internal bool SameStockContext(GodConstant current, drivingScene currentWorld) => current && currentWorld &&
            current == game && currentWorld == world && car && body && current.playerCar == car && currentWorld.playerCar == car &&
            current.player_currentDrivingCarSaveID == carSaveId;

        internal bool UsesLoader(SceneLoader current) => registered && loader?.Pointer == current?.Pointer;

        internal void Open(LocalController template)
        {
            car.canControl = false;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.constraints = (RigidbodyConstraints)RigidbodyConstraints.FreezeAll;

            scene = CreateAdditiveScene();
            interior = KotoGeometryBehaviour.MountInteriorGeometry(scene, "garage", mapFrame.position + Separation);
            var start = interior.GetPoint("spawn");
            var handled = UnityEngine.Object.Instantiate(template.gameObject, interior.Root, false);
            walker = handled.GetComponent<LocalController>();
            if (!walker || !walker.VirtualCamera) throw new InvalidOperationException("Original walking rig could not be attached to South Kiba.");

            Register();
            door.SetActive(false);
            blocker.enabled = false;
            interior.Root.gameObject.SetActive(true);
            Physics.SyncTransforms();
            if (!TryFloor(interior.Root, start.position, ~0, out _)) throw new InvalidOperationException("Original South Kiba floor collision is missing.");
            ParkInOriginalBay();
            SetDrivingCamera(false);
            walker.SetActive(true);
            walker.Teleport(start);
            walker.SetFrozen(false);
            walker.SetVirtualCameraEnabled(true);
            deadline = Time.realtimeSinceStartup + 3f;
        }

        private void ParkInOriginalBay()
        {
            if (!interior.TryGetPoint("parkingBay", out var bay))
            {
                trace.LogInfo("South Kiba original bay anchor is missing from this local gameplay cache; the car remains outside.");
                return;
            }
            if (!TryFloor(interior.Root, bay.position, DonorRoadMask, out var floor))
                throw new InvalidOperationException("The original South Kiba car bay has no driving collider.");
            var forward = Vector3.ProjectOnPlane(bay.forward, floor.normal).normalized;
            if (forward.sqrMagnitude < 0.5f) throw new InvalidOperationException("The original South Kiba car bay has no valid heading.");
            var nativeHeight = Vector3.Dot(bay.position - floor.point, floor.normal);
            var clearance = rideHeight is >= 0.35f and <= 1.4f ? rideHeight : nativeHeight;
            var target = floor.point + floor.normal * clearance;
            var heading = Quaternion.LookRotation(forward, floor.normal);
            car.transform.SetPositionAndRotation(target, heading);
            body.position = target;
            body.rotation = heading;
            Physics.SyncTransforms();
            bayPosition = target;
            trace.LogInfo($"KOTO GARAGE parked same owned car {carSaveId} at original carSpot_1 on {floor.collider.name}; position={target}");
        }

        internal void VerifyWalkingContext()
        {
            if (cameraVerified) return;
            var activeCamera = CameraSystem.WorldCamera;
            var start = interior.GetPoint("spawn").position;
            cameraVerified = walker && walker.isActiveAndEnabled && walker.VirtualCamera.enabled && walker.CanProcessInput &&
                activeCamera && Vector3.Distance(activeCamera.transform.position, start) <= 8f &&
                (!bayPosition.HasValue || Vector3.Distance(body.position, bayPosition.Value) < .2f);
            if (!cameraVerified && Time.realtimeSinceStartup > deadline)
                throw new InvalidOperationException("The stock walking camera did not acquire the South Kiba player.");
        }

        internal void BeginExit()
        {
            if (!AtExit) return;
            ShutOffWalker();
            Deregister();
            unload = SceneManager.UnloadSceneAsync(scene);
            if (unload == null) throw new InvalidOperationException("Unity refused to unload South Kiba.");
            interior.Dispose();
            interior = null;
            deadline = Time.realtimeSinceStartup + 10f;
        }

        internal void CompleteExit()
        {
            if ((scene.IsValid() && scene.isLoaded) || GameMaster.Scenes.IsSceneLoaded(SouthKibaGarageBinding.DonorGarageScene))
                throw new InvalidOperationException("South Kiba is still registered after unload.");
            ReleaseHandle();
            RestoreVehicle();
        }

        internal void Abort()
        {
            try
            {
                ShutOffWalker();
                Deregister();
                if (unload == null && scene.IsValid() && scene.isLoaded) SceneManager.UnloadSceneAsync(scene);
                interior?.Dispose();
                interior = null;
            }
            finally
            {
                try { ReleaseHandle(); }
                finally { RestoreVehicle(); }
            }
        }

        private void ShutOffWalker()
        {
            if (!walker) return;
            walker.SetVirtualCameraEnabled(false);
            walker.SetActive(false);
        }

        private void RestoreVehicle()
        {
            if (door) door.SetActive(oldDoor);
            if (blocker) blocker.enabled = oldBlocker;
            if (!SameStockContext(GodConstant.Instance, GodConstant.Instance?.floatingPoint_drivingScene)) return;
            SetDrivingCamera(oldDrivingCamera);
            car.transform.SetPositionAndRotation(parkedPosition, parkedRotation);
            body.position = parkedPosition;
            body.rotation = parkedRotation;
            body.constraints = oldConstraints;
            body.linearVelocity = originalVelocity;
            body.angularVelocity = originalAngularVelocity;
            car.canControl = oldControl;
            Physics.SyncTransforms();
        }

        private void SetDrivingCamera(bool active)
        {
            if (world && world.player_mainCam && world.player_mainCam.virtualCamera_)
                world.player_mainCam.virtualCamera_.enabled = active;
        }

        private unsafe void Register()
        {
            var id = SouthKibaGarageBinding.DonorGarageScene;
            var service = GameMaster.Scenes;
            loader = service?.Loader ?? throw new InvalidOperationException("The stock scene registry is unavailable.");
            var registry = loader.additiveHandles_;
            if (service.IsSceneLoaded(id) || registry.ContainsKey(id)) throw new InvalidOperationException("South Kiba's scene ID is already occupied.");

            // Il2CppInterop projects these native generic value arguments as boxed references.
            var result = new SceneInstance { Scene = scene, ReleaseSceneOnSceneUnloaded = false };
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            const string factory = "MethodInfoStoreGeneric_CreateCompletedOperation_Public_AsyncOperationHandle_1_TObject_TObject_String_0`1";
            var holder = typeof(ResourceManager).GetNestedType(factory, BindingFlags.NonPublic | BindingFlags.Public)?.MakeGenericType(typeof(SceneInstance));
            var factoryPointer = RequireMethodPointer(holder, "Pointer", flags);
            var args = stackalloc void*[2];
            args[0] = (void*)IL2CPP.il2cpp_object_unbox(result.Pointer);
            args[1] = null;
            var exception = IntPtr.Zero;
            var native = IL2CPP.il2cpp_runtime_invoke(factoryPointer, Addressables.ResourceManager.Pointer, args, ref exception);
            Il2CppException.RaiseExceptionIfNecessary(exception);
            if (native == IntPtr.Zero) throw new InvalidOperationException("The native scene registry did not produce an operation.");
            handle = new SceneOperation(native);
            if (!handle.IsValid() || !handle.IsDone || !handle.Result.Scene.handle.Equals(scene.handle))
                throw new InvalidOperationException("The native scene registry returned the wrong Unity scene.");

            var add = RequireMethodPointer(registry.GetType(), "NativeMethodInfoPtr_Add_Public_Virtual_Final_New_Void_TKey_TValue_0", flags);
            args[0] = &id;
            args[1] = (void*)IL2CPP.il2cpp_object_unbox(handle.Pointer);
            exception = IntPtr.Zero;
            IL2CPP.il2cpp_runtime_invoke(add, registry.Pointer, args, ref exception);
            Il2CppException.RaiseExceptionIfNecessary(exception);
            registered = true;
            if (!service.TryGetLoadedAdditiveScene(id, out var mapped) || !mapped.handle.Equals(scene.handle))
                throw new InvalidOperationException("Stock SceneService did not find the loaded South Kiba scene.");
        }

        private void Deregister()
        {
            if (!registered) return;
            loader.additiveHandles_.Remove(SouthKibaGarageBinding.DonorGarageScene);
            registered = false;
        }

        private void ReleaseHandle()
        {
            if (handle == null) return;
            if (handle.IsValid()) handle.Release();
            handle = null;
        }

        private static IntPtr RequireMethodPointer(Type type, string name, BindingFlags flags) =>
            type?.GetField(name, flags)?.GetValue(null) is IntPtr pointer && pointer != IntPtr.Zero ? pointer :
            throw new MissingMethodException(type?.FullName ?? "Native scene registry", name);

        private static unsafe Scene CreateAdditiveScene()
        {
            const string name = "NR_KOTO_SOUTH_KIBA_GARAGE";
            CreateSceneParameters parameters = default;
            fixed (char* chars = name)
            {
                var span = new ManagedSpanWrapper(chars, name.Length);
                SceneManager.CreateScene_Injected(ref span, ref parameters, out var result);
                if (!result.IsValid() || !result.isLoaded) throw new InvalidOperationException("Unity did not create the additive South Kiba scene.");
                return result;
            }
        }

        internal static bool TryFloor(Transform root, Vector3 position, int layers, out RaycastHit floor)
        {
            var hits = Physics.RaycastAll(position + Vector3.up, Vector3.down, 4f, layers, (QueryTriggerInteraction)QueryTriggerInteraction.Ignore);
            var distance = float.PositiveInfinity;
            floor = default;
            foreach (var hit in hits)
            {
                if (hit.distance >= distance || !hit.collider || hit.normal.y < 0.35f || !hit.collider.transform.IsChildOf(root)) continue;
                distance = hit.distance;
                floor = hit;
            }
            return !float.IsPositiveInfinity(distance);
        }
    }
}
