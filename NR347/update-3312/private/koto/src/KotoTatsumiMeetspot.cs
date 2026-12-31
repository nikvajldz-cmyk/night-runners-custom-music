#nullable disable

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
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

internal static class KotoTatsumiMeetspot
{
    internal const SceneId TatsumiScene = (SceneId)60003;
    private static readonly Vector3 Approach = new(-534.924f, 21.046f, -654.156f);
    private const int RoadLayer = 1 << 17;
    private static readonly Vector3 SeparateInterior = new(-256f, 72f, 256f);
    private static ManualLogSource trace;
    private static bool enabled;
    private static string keyName;
    private static int keyCode;
    private static bool keyHeld;
    private static bool prompted;
    private static LocalController template;
    private static float nextTemplateCheck;
    private static Visit visit;

    internal static bool HasControl => visit != null;
    internal static meetSpot CurrentMeetSpot => visit?.NativeSpot;
    internal static string KeyName => keyName;

    internal static void Initialize(ConfigFile config, ManualLogSource log)
    {
        trace = log;
        if (!config.Bind("Controls", "EnableTatsumiMeetspot", true, "Enable original Tatsumi PA parking and walking.").Value) return;
        var setting = config.Bind("Controls", "TatsumiMeetspotKey", "F11", "Tatsumi PA action key from F1 to F12.");
        var value = setting.Value.Trim().ToUpperInvariant();
        ConfigureKey(value.Length is 2 or 3 && value[0] == 'F' && int.TryParse(value.AsSpan(1), out var key) && key is >= 1 and <= 12 ? key : 11);

        var harmony = new Harmony("nr.prologue.tatsumi");
        harmony.PatchAll(typeof(DetachBeforeBulkUnload));
        harmony.PatchAll(typeof(DetachBeforeSingleUnload));
        enabled = true;
    }

    internal static bool BeforeMapReturn() => visit == null;

    internal static bool TryGetParkedWorldPosition(out Vector3 original)
    {
        original = visit?.OutsidePosition ?? default;
        return visit != null;
    }

    internal static void OnStockHandoff() => ClearVisit();

    internal static void Tick(KotoGeometryBehaviour geometry)
    {
        if (!enabled) return;
        if (keyName == PrologueSwitch.KeyName || keyName == KotoSouthKibaGarage.KeyName)
        {
            for (var alternative = 12; alternative >= 1; alternative--)
            {
                if ($"F{alternative}" == PrologueSwitch.KeyName || $"F{alternative}" == KotoSouthKibaGarage.KeyName) continue;
                ConfigureKey(alternative);
                break;
            }
        }
        var held = (GetAsyncKeyState(keyCode) & 0x8000) != 0;
        var pressed = held && !keyHeld && Application.isFocused;
        keyHeld = held;

        try
        {
            CaptureTemplate();
            var game = GodConstant.Instance;
            var world = game?.floatingPoint_drivingScene;
            if (visit != null)
            {
                if (!visit.IsCurrent(game, world) || !PrologueSwitch.IsPrologueActive)
                {
                    ClearVisit();
                    return;
                }
                if (visit.Tick(pressed && !game.gameIsPaused))
                {
                    visit = null;
                    Tell("Вы выехали из Tatsumi PA на прежней машине.");
                }
                return;
            }
            if (!CanEnter(game, world, geometry?.MapFrame))
            {
                prompted = false;
                return;
            }
            if (!prompted)
            {
                prompted = true;
                Tell($"{keyName} · Заехать на встречу в Tatsumi PA");
            }
            if (!pressed) return;
            if (!template)
            {
                Tell("Сначала откройте родной гараж в Харуне, чтобы подготовить режим ходьбы.");
                return;
            }
            if (!Visit.TryFloor(geometry.MapFrame, world.playerCar.rigid.position, RoadLayer, out _))
            {
                Tell("Остановитесь на верхней дороге у въезда в Tatsumi PA.");
                return;
            }
            var layout = LoadOriginalLayout();
            visit = new Visit(game, world);
            visit.Open(geometry.MapFrame, template, layout);
            Tell($"Tatsumi PA · {keyName} у своей машины — выехать");
        }
        catch (Exception error)
        {
            trace.LogError(error);
            ClearVisit();
            Tell("Tatsumi PA недоступна. Машина остаётся на исходной дороге.");
        }
    }

    private static void ConfigureKey(int key)
    {
        keyName = $"F{key}";
        keyCode = 0x6F + key;
        keyHeld = false;
    }

    private static bool CanEnter(GodConstant game, drivingScene world, Transform frame)
    {
        if (!PrologueSwitch.IsPrologueActive || !PrologueSwitch.SaveSuspended || KotoSouthKibaGarage.HasControl ||
            !frame || !frame.gameObject.activeInHierarchy || !game || !world || game.gameIsPaused || game.quittingGame ||
            !world.playerCar || !world.playerCar.rigid || world.playerCar != game.playerCar || !world.playerCar.canControl ||
            world.playerCar.speed > 5f || world.player_changeScene || world.race_activeRaceHost || game.race_currentDetails != null ||
            CameraSystem.cutHolds_ > 0 || (int)game.scene_currentType != GodConstant.Scene_currentType.FREEROAM) return false;
        var difference = frame.InverseTransformPoint(world.playerCar.rigid.position) - Approach;
        return Mathf.Abs(difference.y) < 4f && difference.x * difference.x + difference.z * difference.z < 32f * 32f;
    }

    private static void CaptureTemplate()
    {
        if (template || Time.realtimeSinceStartup < nextTemplateCheck) return;
        nextTemplateCheck = Time.realtimeSinceStartup + 0.25f;
        var native = GodConstant.Instance?.currenthomegarage?.localController_;
        if (!native || !native.VirtualCamera) return;
        var root = new GameObject("NR_TATSUMI_STOCK_WALK_TEMPLATE");
        root.SetActive(false);
        try
        {
            UnityEngine.Object.DontDestroyOnLoad(root);
            var clone = UnityEngine.Object.Instantiate(native.gameObject, root.transform, false);
            template = clone.GetComponent<LocalController>();
            if (!template) throw new InvalidOperationException("The native walking template could not be retained for Tatsumi.");
        }
        catch
        {
            UnityEngine.Object.Destroy(root);
            throw;
        }
    }

    private static void ClearVisit()
    {
        var active = visit;
        visit = null;
        prompted = false;
        try { active?.Abort(); }
        catch (Exception error) { trace.LogError(error); }
    }

    private static PlacementLayout LoadOriginalLayout()
    {
        var directory = Path.Combine(KotoGeometryProbe.GameplayContentPath, "interior-caches", "C1_TATSUMI");
        var path = Path.Combine(directory, "tatsumi-placement.json");
        var layout = JsonSerializer.Deserialize<PlacementLayout>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "manifest.json")));
        var hash = manifest.RootElement.GetProperty("scenes")[0].GetProperty("sourceSha256").GetString();
        if (layout == null || layout.SchemaVersion != 1 || layout.Parking?.Length != 42 || layout.Characters?.Length != 7 ||
            !string.Equals(layout.SourceSceneSha256, hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The parking and NPC layout does not match the original Tatsumi scene cache.");
        var ids = new HashSet<int>();
        foreach (var slot in layout.Parking)
        {
            if (slot?.Type is < 0 or > 4 || slot == null || !ids.Add(slot.SourceTransform))
                throw new InvalidDataException("Invalid or duplicate original Tatsumi parking-space pose.");
            slot.Validate();
            slot.Racer?.Validate();
        }
        foreach (var anchor in layout.Characters) anchor.Validate();
        return layout;
    }

    private static void Tell(string title)
    {
        trace.LogInfo(title);
        try { StatusBanner.Show(false, title, "", (StatusBannerId)StatusBannerId.Generic); }
        catch (Exception error) { trace.LogDebug(error.Message); }
    }

    [HarmonyPatch(typeof(SceneLoader), nameof(SceneLoader.UnloadAllAdditiveAsync))]
    private static class DetachBeforeBulkUnload
    {
        private static void Prefix(SceneLoader __instance)
        {
            if (visit?.UsesLoader(__instance) == true) ClearVisit();
        }
    }

    [HarmonyPatch(typeof(SceneLoader), nameof(SceneLoader.UnloadAdditiveAsync))]
    private static class DetachBeforeSingleUnload
    {
        private static void Prefix(SceneLoader __instance, SceneId __0)
        {
            if (__0 == TatsumiScene && visit?.UsesLoader(__instance) == true) ClearVisit();
        }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private sealed class PlacementLayout
    {
        public int SchemaVersion { get; set; }
        public string SourceSceneSha256 { get; set; }
        public Placement[] Parking { get; set; }
        public Placement[] Characters { get; set; }
    }

    private sealed class Placement
    {
        public int SourceTransform { get; set; }
        public string Name { get; set; }
        public int Type { get; set; }
        public float[] Position { get; set; }
        public float[] Rotation { get; set; }
        public float TrafficSpawn { get; set; }
        public Placement Racer { get; set; }

        internal void Validate()
        {
            if (SourceTransform <= 0 || string.IsNullOrWhiteSpace(Name) || Position?.Length != 3 || Rotation?.Length != 4 ||
                Array.Exists(Position, value => !float.IsFinite(value) || MathF.Abs(value) > 5000f) ||
                Array.Exists(Rotation, value => !float.IsFinite(value) || MathF.Abs(value) > 1.01f) || !float.IsFinite(TrafficSpawn))
                throw new InvalidDataException("Invalid original Tatsumi anchor transform.");
        }

        internal Transform Add(Transform parent)
        {
            var target = new GameObject(Name).transform;
            target.SetParent(parent, false);
            target.localPosition = new Vector3(Position[0], Position[1], Position[2]);
            target.localRotation = new Quaternion(Rotation[0], Rotation[1], Rotation[2], Rotation[3]);
            return target;
        }
    }

    private sealed class Visit
    {
        private const BindingFlags MethodFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly GodConstant game;
        private readonly drivingScene world;
        private readonly RCC_CarControllerV3 car;
        private readonly Rigidbody body;
        private readonly Quaternion outsideRotation;
        private readonly RigidbodyConstraints constraints;
        private readonly bool oldControl;
        private readonly bool oldCamera;
        private readonly int saveId;
        private readonly List<character_animController> characters = new();
        private Scene scene;
        private SceneLoader loader;
        private SceneOperation handle;
        private KotoGeometryBehaviour.ImportedInterior interior;
        private Transform start;
        private LocalController walker;
        private AsyncOperation unload;
        private bool registered;
        private bool cameraReady;
        private float deadline;
        private float nextConversation;

        internal Vector3 OutsidePosition { get; }
        internal meetSpot NativeSpot { get; private set; }

        internal Visit(GodConstant game, drivingScene world)
        {
            this.game = game;
            this.world = world;
            car = world.playerCar;
            body = car.rigid;
            if (!body || body.isKinematic) throw new InvalidOperationException("The player car cannot be parked for Tatsumi.");
            OutsidePosition = body.position;
            outsideRotation = body.rotation;
            saveId = game.player_currentDrivingCarSaveID;
            constraints = body.constraints;
            oldControl = car.canControl;
            oldCamera = world.player_mainCam && world.player_mainCam.virtualCamera_ && world.player_mainCam.virtualCamera_.enabled;
        }

        internal bool IsCurrent(GodConstant current, drivingScene currentWorld) => current && currentWorld &&
            current == game && currentWorld == world && car && body && current.playerCar == car && currentWorld.playerCar == car &&
            current.player_currentDrivingCarSaveID == saveId;

        internal bool UsesLoader(SceneLoader current) => registered && loader?.Pointer == current?.Pointer;

        internal void Open(Transform worldFrame, LocalController template, PlacementLayout layout)
        {
            car.canControl = false;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.constraints = (RigidbodyConstraints)RigidbodyConstraints.FreezeAll;

            scene = NewScene();
            interior = KotoGeometryBehaviour.MountInteriorGeometry(scene, "tatsumi", worldFrame.position + SeparateInterior);
            start = interior.GetPoint("spawn");
            var actor = UnityEngine.Object.Instantiate(template.gameObject, interior.Root, false);
            walker = actor.GetComponent<LocalController>();
            if (!walker || !walker.VirtualCamera) throw new InvalidOperationException("The stock walk rig did not attach to Tatsumi.");
            var nativeAnchors = BuildNativeParking(layout);
            Register();

            interior.Root.gameObject.SetActive(true);
            Physics.SyncTransforms();
            if (!TryFloor(interior.Root, start.position, ~0, out _))
                throw new InvalidOperationException("Tatsumi's original walking spawn has no floor.");
            ParkPlayer();
            SetDrivingCamera(false);
            walker.SetActive(true);
            walker.Teleport(start);
            walker.SetFrozen(false);
            walker.SetVirtualCameraEnabled(true);
            deadline = Time.realtimeSinceStartup + 3f;
            SpawnCharacters(nativeAnchors);
            trace.LogInfo($"Tatsumi PA mounted original scene ID {(int)TatsumiScene}; same car {saveId}, parking={layout.Parking.Length}, native characters={characters.Count}.");
        }

        internal bool Tick(bool pressed)
        {
            if (unload != null)
            {
                if (!unload.isDone)
                {
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("Unity did not close the Tatsumi scene.");
                    return false;
                }
                if ((scene.IsValid() && scene.isLoaded) || GameMaster.Scenes.IsSceneLoaded(TatsumiScene))
                    throw new InvalidOperationException("Tatsumi remained registered after Unity unload.");
                ReleaseHandle();
                RestoreCar();
                return true;
            }
            if (!scene.IsValid() || !scene.isLoaded || !walker)
                throw new InvalidOperationException("The active Tatsumi scene lost its walking rig.");
            if (!cameraReady)
            {
                var camera = CameraSystem.WorldCamera;
                cameraReady = walker.isActiveAndEnabled && walker.CanProcessInput && walker.VirtualCamera.enabled && camera &&
                    Vector3.Distance(camera.transform.position, start.position) < 8f;
                if (!cameraReady && Time.realtimeSinceStartup > deadline)
                    throw new InvalidOperationException("The stock walking camera did not acquire Tatsumi.");
            }
            if (!cameraReady) return false;
            if (walker.transform.position.y < start.position.y - 12f) walker.Teleport(start);
            if (!pressed) return false;
            if (Vector3.Distance(walker.transform.position, car.transform.position) <= 4.5f)
                BeginExit();
            else if (!TalkToNearest())
                Tell($"Подойдите к своей машине, чтобы выехать по {keyName}.");
            return false;
        }

        private Transform[] BuildNativeParking(PlacementLayout layout)
        {
            var parked = new GameObject("Tatsumi PA original parking anchors").transform;
            parked.SetParent(interior.Root, false);
            var nativeObject = new GameObject("Tatsumi PA native role data");
            nativeObject.transform.SetParent(interior.Root, false);
            nativeObject.SetActive(false);
            NativeSpot = nativeObject.AddComponent<meetSpot>();
            NativeSpot.meetSpot_ID = (GodConstant.MeetSpots_All)GodConstant.MeetSpots_All.tatsumiPA;
            NativeSpot.meetSpot_Name = "TATSUMI PA";
            NativeSpot.meetSpotNameENG = "Tatsumi PA, Koto City";
            NativeSpot.meetSpot_ownership = (GodConstant.Race_Crews)GodConstant.Race_Crews.neutral;
            NativeSpot.localController_ = walker;
            NativeSpot.startPoint = start;
            NativeSpot.race_general = new();
            NativeSpot.race_subboss = new();
            NativeSpot.race_boss = new();
            NativeSpot.meetSpot_characters = new();
            NativeSpot.meetSpot_ParkingSpaces = new();
            NativeSpot.meetSpot_ParkingSpacesOG = new();
            foreach (var original in layout.Parking)
            {
                var parking = original.Add(parked).gameObject.AddComponent<meetSpot_ParkingSpace>();
                parking.parent = parked;
                parking.carType = (meetSpot_ParkingSpace.CarType)original.Type;
                parking.parkingSpace_racerSpawn = original.Racer?.Add(parked);
                parking.traffic_SpawnPx = original.TrafficSpawn;
                NativeSpot.meetSpot_ParkingSpaces.Add(parking);
                NativeSpot.meetSpot_ParkingSpacesOG.Add(parking);
            }
            var anchors = Array.ConvertAll(layout.Characters, placement => placement.Add(interior.Root));
            NativeSpot.meetSpot_characterSpots = new Il2CppReferenceArray<Transform>(anchors);
            return anchors;
        }

        private void ParkPlayer()
        {
            meetSpot_ParkingSpace parking = null;
            var nearest = float.PositiveInfinity;
            var ground = default(RaycastHit);
            foreach (var slot in NativeSpot.meetSpot_ParkingSpaces)
            {
                if ((int)slot.carType != meetSpot_ParkingSpace.CarType.racer_and_car || !TryFloor(interior.Root, slot.transform.position, ~0, out var hit)) continue;
                var distance = Vector3.Distance(slot.transform.position, start.position);
                if (distance >= nearest) continue;
                nearest = distance;
                ground = hit;
                parking = slot;
            }
            if (!parking) throw new InvalidOperationException("None of the original Tatsumi car spots had a solid parking surface.");
            var direction = Vector3.ProjectOnPlane(parking.transform.forward, ground.normal).normalized;
            if (direction.sqrMagnitude < 0.5f) throw new InvalidOperationException("Original Tatsumi parking heading was invalid.");
            var position = ground.point + ground.normal * 0.85f;
            var rotation = Quaternion.LookRotation(direction, ground.normal);
            car.transform.SetPositionAndRotation(position, rotation);
            body.position = position;
            body.rotation = rotation;
            NativeSpot.playerParkingSpace_ = parking;
            NativeSpot.player_parkingSpot = parking.transform;
            NativeSpot.parking_playerCar = car.carLocal;
            Physics.SyncTransforms();
        }

        private void SpawnCharacters(Transform[] anchors)
        {
            for (var i = 0; i < anchors.Length; i++)
            {
                var anchor = anchors[i];
                character_animController actor;
                try { actor = RentCharacter(i, anchor); }
                catch (Exception error)
                {
                    trace.LogWarning(error);
                    break;
                }
                if (!actor || characters.Exists(other => other.Pointer == actor.Pointer)) continue;
                characters.Add(actor);
                NativeSpot.meetSpot_characters.Add(actor);
            }
        }

        private static unsafe character_animController RentCharacter(int slot, Transform anchor)
        {
            const string name = "NativeMethodInfoPtr_TryGetCharacterAt_Public_Static_Boolean_Race_Crews_Int32_Vector3_Quaternion_Transform_byref_character_animController_0";
            var method = MethodPointer(typeof(CharacterCrewPoolRegistry), name);
            var crew = (GodConstant.Race_Crews)GodConstant.Race_Crews.neutral;
            var pos = anchor.position;
            var rot = anchor.rotation;
            var npc = IntPtr.Zero;
            var args = stackalloc void*[6];
            args[0] = &crew;
            args[1] = &slot;
            args[2] = &pos;
            args[3] = &rot;
            args[4] = (void*)anchor.Pointer;
            args[5] = &npc;
            var error = IntPtr.Zero;
            var found = IL2CPP.il2cpp_runtime_invoke(method, IntPtr.Zero, args, ref error);
            Il2CppException.RaiseExceptionIfNecessary(error);
            if (found != IntPtr.Zero && *(byte*)IL2CPP.il2cpp_object_unbox(found) != 0 && npc != IntPtr.Zero)
                return new character_animController(npc);

            const string fallback = "NativeMethodInfoPtr_TryGetRaceCrowdCharacter_Public_Static_Boolean_Race_Crews_Vector3_Quaternion_Transform_byref_character_animController_0";
            args[1] = &pos;
            args[2] = &rot;
            args[3] = (void*)anchor.Pointer;
            args[4] = &npc;
            error = IntPtr.Zero;
            found = IL2CPP.il2cpp_runtime_invoke(MethodPointer(typeof(CharacterCrewPoolRegistry), fallback), IntPtr.Zero, args, ref error);
            Il2CppException.RaiseExceptionIfNecessary(error);
            return found != IntPtr.Zero && *(byte*)IL2CPP.il2cpp_object_unbox(found) != 0 && npc != IntPtr.Zero ? new character_animController(npc) : null;
        }

        private bool TalkToNearest()
        {
            character_animController closest = null;
            var distance = 3f;
            foreach (var actor in characters)
            {
                if (!actor || !actor.isActiveAndEnabled) continue;
                var current = Vector3.Distance(walker.transform.position, actor.transform.position);
                if (current >= distance) continue;
                distance = current;
                closest = actor;
            }
            if (!closest) return false;
            if (Time.realtimeSinceStartup < nextConversation) return true;
            nextConversation = Time.realtimeSinceStartup + 5f;
            if (closest.character_audioSource && closest.character_audioClips is { Length: > 0 })
            {
                var audio = closest.playAudio();
                if (audio != null) closest.StartCoroutine(audio);
            }
            closest.anim_setState((character_animController.CharacterMode)character_animController.CharacterMode.idle, false);
            Tell("Участник встречи Tatsumi PA.");
            return true;
        }

        private void BeginExit()
        {
            CloseRoom();
            unload = SceneManager.UnloadSceneAsync(scene);
            if (unload == null) throw new InvalidOperationException("Unity declined the Tatsumi unload request.");
            deadline = Time.realtimeSinceStartup + 10f;
        }

        internal void Abort()
        {
            try
            {
                CloseRoom();
                if (unload == null && scene.IsValid() && scene.isLoaded) SceneManager.UnloadSceneAsync(scene);
            }
            finally
            {
                try { ReleaseHandle(); }
                finally { RestoreCar(); }
            }
        }

        private void CloseRoom()
        {
            if (registered)
            {
                loader.additiveHandles_.Remove(TatsumiScene);
                registered = false;
            }
            if (walker)
            {
                walker.SetVirtualCameraEnabled(false);
                walker.SetActive(false);
            }
            foreach (var character in characters)
            {
                if (!character) continue;
                try { CharacterCrewPoolRegistry.RecycleCharacter(character); }
                catch (Exception error) { trace.LogWarning(error); }
            }
            characters.Clear();
            interior?.Dispose();
            interior = null;
            NativeSpot = null;
        }

        private void RestoreCar()
        {
            if (!IsCurrent(GodConstant.Instance, GodConstant.Instance?.floatingPoint_drivingScene)) return;
            car.transform.SetPositionAndRotation(OutsidePosition, outsideRotation);
            body.position = OutsidePosition;
            body.rotation = outsideRotation;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.constraints = constraints;
            car.canControl = oldControl;
            SetDrivingCamera(oldCamera);
            Physics.SyncTransforms();
        }

        private void SetDrivingCamera(bool active)
        {
            if (world && world.player_mainCam && world.player_mainCam.virtualCamera_)
                world.player_mainCam.virtualCamera_.enabled = active;
        }

        internal static bool TryFloor(Transform owner, Vector3 position, int layers, out RaycastHit nearest)
        {
            nearest = default;
            var distance = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(position + Vector3.up, Vector3.down, 4.5f, layers, (QueryTriggerInteraction)QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= distance || hit.normal.y < 0.35f || !hit.collider || !hit.collider.transform.IsChildOf(owner)) continue;
                distance = hit.distance;
                nearest = hit;
            }
            return !float.IsPositiveInfinity(distance);
        }

        private static unsafe Scene NewScene()
        {
            const string name = "NR_KOTO_TATSUMI_PA";
            CreateSceneParameters parameters = default;
            fixed (char* chars = name)
            {
                var span = new ManagedSpanWrapper(chars, name.Length);
                SceneManager.CreateScene_Injected(ref span, ref parameters, out var result);
                if (!result.IsValid() || !result.isLoaded) throw new InvalidOperationException("Unity did not mount the additive Tatsumi scene.");
                return result;
            }
        }

        private unsafe void Register()
        {
            var id = TatsumiScene;
            var service = GameMaster.Scenes;
            loader = service?.Loader ?? throw new InvalidOperationException("Stock SceneService is unavailable.");
            var registry = loader.additiveHandles_;
            if (service.IsSceneLoaded(id) || registry.ContainsKey(id)) throw new InvalidOperationException("The reserved Tatsumi scene ID is occupied.");
            var result = new SceneInstance { Scene = scene, ReleaseSceneOnSceneUnloaded = false };
            const string factory = "MethodInfoStoreGeneric_CreateCompletedOperation_Public_AsyncOperationHandle_1_TObject_TObject_String_0`1";
            var holder = typeof(ResourceManager).GetNestedType(factory, BindingFlags.NonPublic | BindingFlags.Public)?.MakeGenericType(typeof(SceneInstance));
            var args = stackalloc void*[2];
            args[0] = (void*)IL2CPP.il2cpp_object_unbox(result.Pointer);
            args[1] = null;
            var error = IntPtr.Zero;
            var output = IL2CPP.il2cpp_runtime_invoke(MethodPointer(holder, "Pointer"), Addressables.ResourceManager.Pointer, args, ref error);
            Il2CppException.RaiseExceptionIfNecessary(error);
            if (output == IntPtr.Zero) throw new InvalidOperationException("ResourceManager returned no Tatsumi scene operation.");
            handle = new SceneOperation(output);
            if (!handle.IsValid() || !handle.IsDone || !handle.Result.Scene.handle.Equals(scene.handle))
                throw new InvalidOperationException("ResourceManager returned a different Tatsumi scene.");

            var add = MethodPointer(registry.GetType(), "NativeMethodInfoPtr_Add_Public_Virtual_Final_New_Void_TKey_TValue_0");
            args[0] = &id;
            args[1] = (void*)IL2CPP.il2cpp_object_unbox(handle.Pointer);
            error = IntPtr.Zero;
            IL2CPP.il2cpp_runtime_invoke(add, registry.Pointer, args, ref error);
            Il2CppException.RaiseExceptionIfNecessary(error);
            registered = true;
            if (!service.TryGetLoadedAdditiveScene(id, out var found) || !found.handle.Equals(scene.handle))
                throw new InvalidOperationException("Stock SceneService did not resolve the loaded Tatsumi scene ID.");
        }

        private void ReleaseHandle()
        {
            if (handle == null) return;
            if (handle.IsValid()) handle.Release();
            handle = null;
        }

        private static IntPtr MethodPointer(Type owner, string name) =>
            owner?.GetField(name, MethodFlags)?.GetValue(null) is IntPtr pointer && pointer != IntPtr.Zero ? pointer :
                throw new MissingMethodException(owner?.FullName ?? "Native additive scene", name);
    }
}
