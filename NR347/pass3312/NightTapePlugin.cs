#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using PlanetJem.GameCamera;
using PlanetJem.UI.Hints;
using UnityEngine;
using UnityEngine.Rendering;

[assembly: SupportedOSPlatform("windows6.1")]

[BepInPlugin("nr.nighttape.studio", "Night Tape Studio (BepInEx)", "2.3.6")]
public sealed class NightTapePlugin : BasePlugin
{
    public override void Load()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
        {
            Log.LogWarning("Night Tape Studio requires Windows x64 with a Direct3D 11 renderer.");
            return;
        }
        if (HasReShadeProxy())
        {
            Log.LogInfo("ReShade owns the post-processing path. Night Tape Studio's native renderer is idle.");
            return;
        }
#if NIGHT_TAPE_LAB
        NightTapeLab.Prepare();
#endif
        var runtime = new TapeStudioRuntime(Config, Log);
        ClassInjector.RegisterTypeInIl2Cpp<NightTapeStudioBehaviour>();
        AddComponent<NightTapeStudioBehaviour>().Initialize(runtime);
    }

    private static bool HasReShadeProxy()
    {
        foreach (string file in new[] { "dxgi.dll", "d3d11.dll" })
        {
            string proxy = Path.Combine(Paths.GameRootPath, file);
            if (File.Exists(proxy) &&
                string.Equals(FileVersionInfo.GetVersionInfo(proxy).ProductName, "ReShade", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}

public sealed class NightTapeStudioBehaviour : MonoBehaviour
{
    private TapeStudioRuntime runtime;

    public NightTapeStudioBehaviour(IntPtr pointer) : base(pointer) { }

    [HideFromIl2Cpp]
    internal void Initialize(TapeStudioRuntime value) => runtime = value;

    private void Update()
    {
        runtime?.Tick();
#if NIGHT_TAPE_LAB
        if (runtime != null) NightTapeLab.Tick(runtime);
#endif
    }

    private void LateUpdate() => runtime?.RefreshWorldHud();
    private void OnGUI() => runtime?.Draw();
    private void OnApplicationFocus(bool focus) { if (!focus) runtime?.FocusLost(); }
    private void OnApplicationQuit() => runtime?.Dispose();
    private void OnDestroy() => runtime?.Dispose();
}

internal sealed class TapeStudioRuntime : IDisposable
{
    private const int DeleteKey = 0x2E;
    private const int PresetCycleKey = 0x77;
    private readonly ConfigFile config;
    private readonly ManualLogSource log;
    private readonly ConfigEntry<TapeEffect> selectedEffectEntry;
    private readonly ConfigEntry<bool> bottomVhsLinesEntry;
    private readonly ConfigEntry<bool> protectHudEntry;
    private readonly ConfigEntry<string> effectOrderEntry;
    private readonly TapeLayerState[] layers;
    private readonly bool[] enabledEffects;
    private readonly TapeEffect[] effectOrder;
    private readonly NativeDriveView driveView;
    private readonly bool blockDriver;
    private readonly NightTapeStudioPanel panel = new();
    private D3D11TapeRenderer renderer;
    private NativeHudCapture hudCapture;
    private WorldHudProtection worldHud;
    private TapeStackFrame published;
    private TapeStackPreset? stackPreset;
    private bool frameDirty = true;
    private int climateKey;
    private bool roadScenePublished;
    private TapePanelBounds publishedBounds;
    private TapePanelBounds publishedPreview;
    private TapePanelBounds publishedGear;
    private TapeHudQuad publishedWorldHud;
    private bool startAttempted;
    private bool rendererInstalled;
    private bool disposed;
    private bool dirty;
    private bool deleteHeld;
    private bool cycleHeld;
    private bool warnedUi;
    private bool cursorOwned;
    private bool priorCursorVisible;
    private CursorLockMode priorLock;
    private RCC_CarControllerV3 driverOwned;

    internal TapeStudioRuntime(ConfigFile config, ManualLogSource log)
    {
        this.config = config;
        this.log = log;
        config.SaveOnConfigSet = false;
        selectedEffectEntry = config.Bind("Studio", "SelectedEffect", TapeEffect.Studio, "Effect shown in the controls panel.");
        if (!Enum.IsDefined(typeof(TapeEffect), selectedEffectEntry.Value)) selectedEffectEntry.Value = TapeEffect.Studio;
        bottomVhsLinesEntry = config.Bind("Studio", "BottomVhsLines", false,
            "Show the fixed band and intermittent horizontal VHS tearing at the bottom of the frame.");
        protectHudEntry = config.Bind("Studio", "ProtectHUD", true,
            "Keep the original stock HUD, meet-spot racer card and Drive View gear indicator when applying effects.");
        blockDriver = config.Bind("Studio", "BlockDrivingControls", true, "Pause driving input while the Delete panel is open.").Value;
        var effects = Enum.GetValues<TapeEffect>();
        effectOrderEntry = config.Bind("Studio", "EffectOrder", string.Join(",", effects), "Effect order, from input to output.");
        effectOrder = ReadEffectOrder(effectOrderEntry.Value, effects);
        layers = new TapeLayerState[effects.Length];
        enabledEffects = new bool[effects.Length];
        foreach (var effect in effects)
        {
            var layer = new TapeLayerState(config, effect);
            layers[(int)effect] = layer;
            enabledEffects[(int)effect] = layer.Enabled;
        }
        driveView = new NativeDriveView(config, log);
        mountain=new MountainDetail(config);
        panel.Mountain=mountain;
        panel.MountainChanged=MountainChanged;
        panel.Weather = new HarunaWeather(config, log, () => dirty = true){Mountain=mountain};
        UpdatePanel();
        panel.PresetSelected = Select;
        panel.SettingsChanged = Change;
        panel.EffectSelected = SelectEffect;
        panel.EffectEnabledChanged = SetEffectEnabled;
        panel.ExtraChanged = value => Change(Selected.Current.WithExtra(value));
        panel.BottomVhsLinesChanged = SetBottomVhsLines;
        panel.ProtectHudChanged = SetProtectHud;
        panel.EffectMoved = MoveEffect;
        panel.StackPresetSelected = SelectStackPreset;
        panel.DriveOptionsChanged = SetDriveOptions;
        panel.SaveRequested = Save;
        panel.VisibilityChanged = OnVisibilityChanged;
        PublishFrame();
        dirty = true;
        Save();
        log.LogInfo("Night Tape Studio: F5 toggles Mountain Pass, Delete opens the effect stack and F8 cycles presets for the selected effect.");
    }

    private readonly MountainDetail mountain;
    private bool mpHeld,mpRebuild,mpQueued,mpEventHeld,mpPreviewOnly;
    private int lastF5=-100;
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    private static bool MountainFocused(){
        if(Application.isFocused)return true;
        GetWindowThreadProcessId(GetForegroundWindow(),out var pid);
        return pid==Environment.ProcessId;
    }
    private void PollMountain(){
        bool down=(GetAsyncKeyState(0x74)&0x8000)!=0;
        bool edge=down&&!mpHeld;
        mpHeld=down;
        bool queued=mpQueued;
        mpQueued=false;
        if((!edge&&!queued)||!MountainFocused()||Time.frameCount-lastF5<2)return;
        lastF5=Time.frameCount;
        panel.SelectGarageMountain();
        panel.ToggleMountain();
        var game=GodConstant.Instance;
        string where=game && (int)game.scene_currentType==GodConstant.Scene_currentType.GARAGE?"garage":"world";
        log.LogInfo($"Mountain Pass F5 {(mountain.enabled.Value?"ON":"OFF")} / {where} / Grade={mountain.grade.Value} Amount={mountain.color[0].Value}");
        PublishFrame();
        panel.ShowMountainNotice(!mpPreviewOnly&&!roadScenePublished);
    }
    private void MountainChanged(bool rebuild){
        dirty=frameDirty=true;
        mpRebuild|=rebuild;
        if(!panel.IsAdjusting)Save();
    }
    private int lastSeason=-1;
    private TapeLayerState Selected => layers[(int)selectedEffectEntry.Value];

    internal void Tick()
    {
        if (disposed) return;
        if (!startAttempted && Time.frameCount >= 8) StartRenderer();
        driveView.Tick();
        PollMountain();
        if(mpRebuild && !panel.IsAdjusting){
            mpRebuild=false;
            mountain.Clear();

        }
        mountain.Prepare(panel.Weather.Mode);
        panel.Weather.Tick(panel.IsAdjusting);
        mountain.Tick(panel.Weather.Mode);

        bool focused = Application.isFocused;
        if (Press(DeleteKey, ref deleteHeld, focused)) panel.Toggle();
        if (Press(PresetCycleKey, ref cycleHeld, focused) && !panel.IsDriveSelected && Selected.Effect != TapeEffect.Detail)
            Select((TapePreset)(((int)Selected.Preset + 1) % 5));
        if (!panel.IsOpen) return;

        var nowDriving = GodConstant.Instance?.floatingPoint_drivingScene?.playerCar;
        if (driverOwned && nowDriving != driverOwned) panel.SetVisible(false);
        if (panel.IsOpen && cursorOwned)
        {
            Cursor.lockState = (CursorLockMode)CursorLockMode.None;
            Cursor.visible = true;
            PublishFrame();
        }
    }

    internal void Draw()
    {
        if (disposed) return;
        try
        {
            var keyEvent=Event.current;
            if(keyEvent!=null && (int)keyEvent.keyCode==KeyCode.F5){
                if((int)keyEvent.type==EventType.KeyUp)mpEventHeld=false;
                if((int)keyEvent.type==EventType.KeyDown&&!mpEventHeld){
                    mpEventHeld=true;
                    if(!mpHeld && MountainFocused())mpQueued=true;
                }
            }
            driveView.Draw();
            if (panel.IsOpen) panel.Draw();
            panel.DrawMountainNotice();
        }
        catch (Exception error)
        {
            if (!warnedUi)
            {
                warnedUi = true;
                log.LogWarning($"Night Tape Studio panel: {error}");
            }
            panel.SetVisible(false);
        }
    }

    internal void Select(TapePreset target)
    {
        var layer = Selected;
        if (disposed || !Enum.IsDefined(typeof(TapePreset), target)) return;
        bool enable = target != TapePreset.Original && !layer.Enabled;
        if (target == layer.Preset && !enable) return;
        if (target != layer.Preset) layer.Select(target);
        if (enable) layer.Enabled = enabledEffects[(int)layer.Effect] = true;
        stackPreset = null;
        UpdateEffects(save: true);
        log.LogInfo($"Night Tape {layer.Effect} preset: {target}");
    }

    private void SelectEffect(TapeEffect effect)
    {
        if (disposed || !Enum.IsDefined(typeof(TapeEffect), effect) || Selected.Effect == effect) return;
        selectedEffectEntry.Value = effect;
        UpdatePanel();
        dirty = true;
        Save();
        PublishFrame();
    }

    private void SetEffectEnabled(TapeEffect effect, bool enabled)
    {
        if (disposed || !Enum.IsDefined(typeof(TapeEffect), effect)) return;
        var layer = layers[(int)effect];
        if (layer.Enabled == enabled) return;
        layer.Enabled = enabledEffects[(int)effect] = enabled;
        stackPreset = null;
        UpdateEffects(save: true);
    }

    private void Change(TapeFrameSettings settings)
    {
        if (disposed || settings == null || settings.Effect != Selected.Effect || ReferenceEquals(settings, Selected.Current)) return;
        var layer = Selected;
        layer.Edit(settings);
        if (!layer.Enabled) layer.Enabled = enabledEffects[(int)layer.Effect] = true;
        stackPreset = null;
        UpdateEffects(save: false);
    }

    private void SetBottomVhsLines(bool enabled)
    {
        if (disposed || bottomVhsLinesEntry.Value == enabled) return;
        bottomVhsLinesEntry.Value = enabled;
        UpdateEffects(save: true);
    }

    private void SetProtectHud(bool enabled)
    {
        if (disposed || protectHudEntry.Value == enabled) return;
        protectHudEntry.Value = enabled;
        UpdateEffects(save: true);
    }

    private void SetDriveOptions(NativeDriveViewOptions options)
    {
        if (disposed || driveView.Options == options) return;
        driveView.Apply(options);
        UpdateEffects(save: !panel.IsAdjusting);
    }

    private void MoveEffect(TapeEffect effect, int offset)
    {
        if (disposed || (offset != -1 && offset != 1)) return;
        int from = Array.IndexOf(effectOrder, effect);
        int to = from + offset;
        if (from < 0 || to < 0 || to >= effectOrder.Length) return;
        (effectOrder[from], effectOrder[to]) = (effectOrder[to], effectOrder[from]);
        effectOrderEntry.Value = string.Join(",", effectOrder);
        stackPreset = null;
        UpdateEffects(save: true);
    }

    private void SelectStackPreset(TapeStackPreset preset)
    {
        if (disposed || !Enum.IsDefined(typeof(TapeStackPreset), preset)) return;
        var (effect, layerPreset) = preset switch
        {
            TapeStackPreset.Handycam => (TapeEffect.Studio, TapePreset.Handycam),
            TapeStackPreset.WornTape => (TapeEffect.Studio, TapePreset.WornTape),
            TapeStackPreset.Camcorder => (TapeEffect.Camcorder, TapePreset.StreetVhs),
            TapeStackPreset.Midnight => (TapeEffect.Midnight, TapePreset.StreetVhs),
            TapeStackPreset.NightTrip => (TapeEffect.NightTrip, TapePreset.StreetVhs),
            _ => (TapeEffect.Studio, TapePreset.StreetVhs)
        };
        foreach (var layer in layers)
            layer.Enabled = enabledEffects[(int)layer.Effect] = preset != TapeStackPreset.Original && layer.Effect == effect;
        if (preset != TapeStackPreset.Original)
        {
            selectedEffectEntry.Value = effect;
            layers[(int)effect].Select(layerPreset);
        }
        stackPreset = preset;
        UpdateEffects(save: true);
    }

    private static TapeEffect[] ReadEffectOrder(string configured, TapeEffect[] available)
    {
        var order = new List<TapeEffect>(available.Length);
        foreach (string token in configured.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Enum.TryParse(token, true, out TapeEffect effect) &&
                Array.IndexOf(available, effect) >= 0 && !order.Contains(effect))
                order.Add(effect);
        }
        foreach (var effect in available)
            if (!order.Contains(effect)) order.Add(effect);
        return order.ToArray();
    }

    private void UpdatePanel()
    {
        var layer = Selected;
        panel.SetOptions(layer.Current.WithBottomVhsLines(bottomVhsLinesEntry.Value), layer.Preset, layer.Effect, enabledEffects);
        panel.SetGlobalOptions(protectHudEntry.Value, effectOrder);
        panel.SetDriveOptions(driveView.Options);
        panel.SetStackPreset(stackPreset);
    }

    private void UpdateEffects(bool save)
    {
        UpdatePanel();
        dirty = true;
        frameDirty = true;
        PublishFrame();
        if (save) Save();
    }

    private void StartRenderer()
    {
        startAttempted = true;
        if (SystemInfo.graphicsDeviceType != (GraphicsDeviceType)GraphicsDeviceType.Direct3D11)
        {
            log.LogWarning($"Night Tape Studio detected {SystemInfo.graphicsDeviceType}. Use -force-d3d11 for the effect.");
            return;
        }
        hudCapture = new NativeHudCapture(log);
        renderer = new D3D11TapeRenderer(log, () => Volatile.Read(ref published), hudCapture);
        rendererInstalled = renderer.Install();
        if (rendererInstalled)
        {
            worldHud = new WorldHudProtection(log);
            log.LogInfo("Night Tape Studio attached to the D3D11 presentation path.");
        }
        else
        {
            hudCapture.Dispose();
            hudCapture = null;
        }
        frameDirty = true;
        PublishFrame();
    }

    private void PublishFrame()
    {
        var game = GodConstant.Instance;
        var blockedBy = PresentationBlock(game);
        bool sceneReady = blockedBy == null;
        bool roadScene = sceneReady && IsRoadScene(game);
        bool garagePreview = sceneReady &&
            (int)game.scene_currentType == GodConstant.Scene_currentType.GARAGE &&
            game.currenthomegarage && !game.currenthomegarage.IsSpawningGarageCars && !UIHints.IsWarnActive;
        panel.SetGaragePreview(garagePreview);
        var bounds = panel.TryGetPanelRectNormalized(out var rectangle) ? Bounds(rectangle) : default;
        bool onlyMountain=garagePreview && (!panel.IsOpen || panel.MountainSelected);
        if(onlyMountain!=mpPreviewOnly){mpPreviewOnly=onlyMountain;frameDirty=true;}
        bool gradeActive=mountain.enabled.Value && mountain.grade.Value && mountain.color[0].Value>0;
        var preview = garagePreview && panel.TryGetPreviewRectNormalized(out var previewRect) ? Bounds(previewRect) : default;
        if(garagePreview && !panel.IsOpen && gradeActive)preview=new TapePanelBounds(0,0,1,1);
        if(onlyMountain&&!gradeActive)preview=default;
        var gear = roadScene && protectHudEntry.Value && driveView.TryGetGearBoundsNormalized(out var gearRect) ? Bounds(gearRect) : default;
        int climate=roadScene ? panel.Weather?.ClimateKey ?? 0 : 0;
        if(lastSeason!=panel.Weather.Mode){lastSeason=panel.Weather.Mode;frameDirty=true;}
        if (climate!=climateKey) {climateKey=climate; frameDirty=true;}
        if (!frameDirty && roadScenePublished == roadScene && publishedBounds.Equals(bounds) &&
            publishedPreview.Equals(preview) && publishedGear.Equals(gear)) return;
        frameDirty = false;
        if (roadScenePublished != roadScene && rendererInstalled)
            log.LogInfo(roadScene ? "Night Tape Studio resumed the road effect." :
                $"Night Tape Studio suspended the road effect ({blockedBy ?? "leaving the road scene"}).");
        roadScenePublished = roadScene;
        publishedBounds = bounds;
        publishedPreview = preview;
        publishedGear = gear;
        if (!roadScene && !preview.HasArea)
        {
            hudCapture?.SetEnabled(false);
            publishedWorldHud = default;
            Volatile.Write(ref published, new TapeStackFrame(Array.Empty<TapeFrameSettings>()));
            return;
        }

        var active = new List<TapeFrameSettings>(layers.Length+1);
        if(climateKey!=0) active.Add(TapeFrameSettings.Climate(climateKey).WithPanel(bounds));
        if((roadScene||onlyMountain) && gradeActive) active.Add(TapeFrameSettings.Mountain(lastSeason,mountain).WithPanel(bounds));
        if(!onlyMountain)foreach (var effect in effectOrder)
        {
            var layer = layers[(int)effect];
            if (!layer.Enabled || !layer.Current.Enabled) continue;
            active.Add(layer.Current.WithBottomVhsLines(bottomVhsLinesEntry.Value).WithPanel(roadScene ? bounds : default));
        }
        bool protectHud = roadScene && protectHudEntry.Value;
        hudCapture?.SetEnabled(protectHud && active.Count > 0);
        // The render thread sees one immutable snapshot for the entire frame.
        Volatile.Write(ref published, new TapeStackFrame(active.ToArray(), protectHud, gear,
            protectHud ? publishedWorldHud : default, preview));
    }

    internal void RefreshWorldHud()
    {
        if (disposed) return;
        panel.Weather?.RefreshVehicleLight();
        // The game can change scenes or show the loading screen after our Update.
        PublishFrame();
        var current = published;
        if (worldHud == null || current == null) return;
        var projected = current.Enabled && current.ProtectHud ? worldHud.ProjectCard() : default;
        if (publishedWorldHud.Equals(projected)) return;
        publishedWorldHud = projected;
        Volatile.Write(ref published, new TapeStackFrame(current.Layers, current.ProtectHud, current.GearBounds,
            projected, current.PreviewBounds));
    }

    private string PresentationBlock(GodConstant game)
    {
        if (!game || game.quittingGame) return "game unavailable";
        if (game.gameIsPaused) return "pause menu";
        if (game.loading_StayInLoadingScreen) return "loading screen";

        var dashboard = game.UI_Data;
        // uiLoadingScreen can stay true after an actual garage-to-road load.
        if (dashboard && dashboard.uiLoadingScreen && (dashboard.loading_fadingToBlack || dashboard.loading_screenIsBlack))
            return "loading fade";
        if (dashboard)
        {
            var loadingClock = dashboard.loading_tickingClockText_parent;
            var dawnNotice = dashboard.loading_timeRemainingText;
            // These overlays can survive the road scene switch and finish fading later.
            if ((loadingClock && loadingClock.activeInHierarchy) ||
                (dawnNotice && dawnNotice.gameObject.activeInHierarchy))
                return "loading clock or dawn notice";
        }

        // A stock garage exit can leave the cinematic flag set well into normal driving.
        if (game.cinematic_playing && !IsParking(game) && !(IsRoadScene(game) && HasDrivingView(game)))
            return "cinematic view";
        return null;
    }

    private bool HasDrivingView(GodConstant game)
    {
        var camera = DrivingCamera.Current;
        if (!camera || !camera.isActiveAndEnabled || camera.UpdatesSuspended || camera.cinematicViewForced_ ||
            CameraSystem.cutHolds_ != 0)
            return false;

        var car = camera.PlayerCar;
        if (!car || car != game.playerCar || (!car.canControl && driverOwned != car)) return false;

        var view = camera.worldView_;
        var applied = CameraSystem.instance_?.appliedView_;
        return view != null && applied != null && view.Pointer == applied.Pointer &&
               !applied.HoldFrame && !applied.HasFixedPose;
    }

    internal static bool IsParking(GodConstant game)
    {
        var world=game.floatingPoint_drivingScene;
        if(!world || world.leavingMeetspot) return false;
        int scene=(int)game.scene_currentType;
        // A meet uses its own camera and can keep the driving transition flag set.
        return scene==GodConstant.Scene_currentType.MEETSPOT ||
            (scene==GodConstant.Scene_currentType.FREEROAM && world.IsInMeetspot);
    }

    private static bool IsRoadScene(GodConstant game)
    {
        if(IsParking(game)) return true;
        var world=game.floatingPoint_drivingScene;
        return (int)game.scene_currentType==GodConstant.Scene_currentType.FREEROAM &&
            world && !world.player_changeScene;
    }

    private static TapePanelBounds Bounds(Rect rect) => new(rect.xMin, rect.yMin, rect.xMax, rect.yMax);

    private void OnVisibilityChanged(bool visible)
    {
        if (visible)
        {
            priorLock = Cursor.lockState;
            priorCursorVisible = Cursor.visible;
            cursorOwned = true;
            Cursor.lockState = (CursorLockMode)CursorLockMode.None;
            Cursor.visible = true;
            var car = GodConstant.Instance?.floatingPoint_drivingScene?.playerCar;
            if (blockDriver && car && car.canControl)
            {
                driverOwned = car;
                car.canControl = false;
            }
        }
        else
        {
            if (driverOwned && GodConstant.Instance?.floatingPoint_drivingScene?.playerCar == driverOwned)
                driverOwned.canControl = true;
            driverOwned = null;
            if (cursorOwned)
            {
                Cursor.lockState = priorLock;
                Cursor.visible = priorCursorVisible;
                cursorOwned = false;
            }
            Save();
        }
        PublishFrame();
    }

    internal void FocusLost()
    {
        mpQueued=mpEventHeld=false;
        if (!disposed && panel.IsOpen) panel.SetVisible(false);
    }

    private void Save()
    {
        if (!dirty) return;
        try
        {
            config.Save();
            dirty = false;
        }
        catch (Exception error) { log.LogWarning($"Night Tape Studio could not save settings: {error.Message}"); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        panel.SetVisible(false);
        Save();
        renderer?.Dispose();
        hudCapture?.Dispose();
        worldHud?.Dispose();
        driveView.Dispose();
        mountain.Clear();
        panel.Weather.Dispose();
    }

#if NIGHT_TAPE_LAB
    internal void LabMidnight()=>SelectStackPreset(TapeStackPreset.Midnight);
    internal bool LabReady => rendererInstalled;
    internal NightTapeStudioPanel LabPanel => panel;
    internal void LabChange(TapeParameter key, float value) => Change(Selected.Current.With(key, value));
    internal void LabSave() => Save();
#endif

    private static bool Press(int virtualKey, ref bool wasHeld, bool focused)
    {
        bool held = (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
        bool pressed = focused && held && !wasHeld;
        wasHeld = held;
        return pressed;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);
}







