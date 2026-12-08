using System;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime;
using NR.DriveView;
using UnityEngine;

internal readonly record struct NativeDriveViewOptions(bool Enabled, int CockpitFovMode, float ChaseOffset,
    float CockpitOffset, float FixedCockpit, bool CockpitGear, int RenderScale, int Shadows, int Reflections,
    int AmbientOcclusion)
{
    internal static NativeDriveViewOptions Default { get; } = new(true, 0, 0f, 0f, 100f, true, 0, 0, 0, 0);

    internal NativeDriveViewOptions Normalize() => new(
        Enabled,
        Math.Clamp(CockpitFovMode, 0, 2),
        Degrees(ChaseOffset, 0f, 25f, 0f),
        Degrees(CockpitOffset, 0f, 25f, 0f),
        Degrees(FixedCockpit, 35f, 110f, 100f),
        CockpitGear,
        RenderScale is 50 or 67 or 75 or 80 or 90 or 100 ? RenderScale : 0,
        Math.Clamp(Shadows, 0, 4),
        Math.Clamp(Reflections, 0, 3),
        Math.Clamp(AmbientOcclusion, 0, 4));

    internal DriveViewOptions ToGameOptions() => Enabled
        ? new(CockpitFovMode == 2 ? CockpitOffset : 0f, ChaseOffset, CockpitGear, RenderScale,
            Shadows, Reflections, AmbientOcclusion, CockpitFovMode == 1 ? FixedCockpit : 0f)
        : default;

    private static float Degrees(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

internal sealed class NativeDriveView : IDisposable
{
    private const string Section = "DriveView";
    private const string LegacyPluginId = "nr.driveview";
    private readonly ManualLogSource log;
    private readonly Harmony harmony = new("nr.nighttape.driveview");
    private readonly NativeGraphics graphics;
    private readonly CockpitGear gear = new();
    private readonly ConfigEntry<bool> enabled;
    private readonly ConfigEntry<int> cockpitMode;
    private readonly ConfigEntry<float> chaseOffset;
    private readonly ConfigEntry<float> cockpitOffset;
    private readonly ConfigEntry<float> fixedCockpit;
    private readonly ConfigEntry<bool> cockpitGear;
    private readonly ConfigEntry<int> renderScale;
    private readonly ConfigEntry<int> shadows;
    private readonly ConfigEntry<int> reflections;
    private readonly ConfigEntry<int> ambientOcclusion;
    private DriveViewOptions applied;
    private bool initialized;
    private bool initializationAttempted;
    private bool legacyCheckComplete;
    private bool disposed;

    internal NativeDriveView(ConfigFile config, ManualLogSource log)
    {
        this.log = log;
        graphics = new NativeGraphics(log);
        var defaults = NativeDriveViewOptions.Default;
        enabled = config.Bind(Section, "Enabled", defaults.Enabled, "Enable the native camera and graphics controls.");
        cockpitMode = config.Bind(Section, "CockpitFovMode", defaults.CockpitFovMode,
            new ConfigDescription("0 game, 1 fixed angle, 2 legacy offset.", new AcceptableValueRange<int>(0, 2)));
        chaseOffset = config.Bind(Section, "ChaseOffset", defaults.ChaseOffset,
            new ConfigDescription("Degrees added to either external chase camera.", new AcceptableValueRange<float>(0f, 25f)));
        cockpitOffset = config.Bind(Section, "CockpitOffset", defaults.CockpitOffset,
            new ConfigDescription("Degrees added in legacy cockpit mode.", new AcceptableValueRange<float>(0f, 25f)));
        fixedCockpit = config.Bind(Section, "FixedCockpit", defaults.FixedCockpit,
            new ConfigDescription("Vertical cockpit field of view in degrees.", new AcceptableValueRange<float>(35f, 110f)));
        cockpitGear = config.Bind(Section, "CockpitGear", defaults.CockpitGear, "Show the current gear in the cockpit.");
        renderScale = config.Bind(Section, "RenderScale", defaults.RenderScale,
            new ConfigDescription("Render scale in percent. 0 uses the game setting.",
                new AcceptableValueList<int>(0, 50, 67, 75, 80, 90, 100)));
        shadows = config.Bind(Section, "Shadows", defaults.Shadows,
            new ConfigDescription("0 game, 1 low, 2 medium, 3 high, 4 off.", new AcceptableValueRange<int>(0, 4)));
        reflections = config.Bind(Section, "Reflections", defaults.Reflections,
            new ConfigDescription("0 game, 1 low, 2 medium, 3 high.", new AcceptableValueRange<int>(0, 3)));
        ambientOcclusion = config.Bind(Section, "AmbientOcclusion", defaults.AmbientOcclusion,
            new ConfigDescription("0 game, 1 low, 2 medium, 3 high, 4 off.", new AcceptableValueRange<int>(0, 4)));
        Options = new NativeDriveViewOptions(enabled.Value, cockpitMode.Value, chaseOffset.Value, cockpitOffset.Value,
            fixedCockpit.Value, cockpitGear.Value, renderScale.Value, shadows.Value, reflections.Value,
            ambientOcclusion.Value).Normalize();
    }

    internal NativeDriveViewOptions Options { get; private set; }

    internal void Apply(NativeDriveViewOptions settings)
    {
        if (disposed) return;
        settings = settings.Normalize();
        if (settings == Options) return;

        Options = settings;
        enabled.Value = settings.Enabled;
        cockpitMode.Value = settings.CockpitFovMode;
        chaseOffset.Value = settings.ChaseOffset;
        cockpitOffset.Value = settings.CockpitOffset;
        fixedCockpit.Value = settings.FixedCockpit;
        cockpitGear.Value = settings.CockpitGear;
        renderScale.Value = settings.RenderScale;
        shadows.Value = settings.Shadows;
        reflections.Value = settings.Reflections;
        ambientOcclusion.Value = settings.AmbientOcclusion;
        if (initialized) ApplyGameOptions();
    }

    internal void Tick()
    {
        if (disposed) return;
        if (!legacyCheckComplete)
        {
            legacyCheckComplete = true;
            // Chainloader startup is complete by the first Update. Let the original
            // component's OnDestroy restore any settings before taking control.
            if (RetireLegacyDriveView()) return;
        }
        if (!initializationAttempted)
        {
            initializationAttempted = true;
            try
            {
                DriveCamera.Install(harmony, log);
                initialized = true;
            }
            catch (Exception error)
            {
                log.LogWarning($"Native Drive View could not attach: {error.Message}");
            }
        }
        if (initialized) ApplyGameOptions();
    }

    private bool RetireLegacyDriveView()
    {
        var chainloader = IL2CPPChainloader.Instance;
        if (chainloader == null || !chainloader.Plugins.TryGetValue(LegacyPluginId, out var info) ||
            info.Instance == null)
            return false;

        var assembly = info.Instance.GetType().Assembly;
        var legacyBehaviour = assembly.GetType("NR.DriveView.DriveViewBehaviour");
        if (assembly.GetName().Name != "NR.DriveView" || legacyBehaviour == null)
        {
            initializationAttempted = true;
            log.LogWarning("Native Drive View could not take over the separately installed Drive View plugin.");
            return false;
        }

        try
        {
            foreach (var item in Resources.FindObjectsOfTypeAll(Il2CppType.From(legacyBehaviour)))
            {
                var behaviour = item?.TryCast<MonoBehaviour>();
                if (!behaviour) continue;
                behaviour.enabled = false;
                UnityEngine.Object.Destroy(behaviour);
            }
            new Harmony(LegacyPluginId).UnpatchSelf();
            log.LogInfo("Native Drive View replaced the legacy ReShade-linked controller for this session.");
            return true;
        }
        catch (Exception error)
        {
            initializationAttempted = true;
            log.LogWarning($"Native Drive View could not retire the legacy controller: {error.Message}");
            return false;
        }
    }

    private void ApplyGameOptions()
    {
        var next = Options.ToGameOptions();
        if (next != applied)
        {
            DriveCamera.Apply(next);
            applied = next;
        }
        // The graphics manager can arrive after the plugin or change between scenes.
        graphics.Apply(next);
    }

    internal void Draw()
    {
        if (initialized && !disposed) gear.Draw(applied.CockpitGear);
    }

    internal bool TryGetGearBoundsNormalized(out Rect bounds)
    {
        bounds = default;
        if (!initialized || disposed || !applied.CockpitGear || !CockpitGear.TryGetPlayer(out _)) return false;
        float width = Screen.width;
        float height = Screen.height;
        if (width <= 0f || height <= 0f) return false;

        float scale = Mathf.Clamp(height / 900f, .68f, 1.55f);
        // Matches CockpitGear.Draw, with a small fringe for font antialiasing.
        bounds = new Rect((width - 99f * scale - 1f) / width, (height - 131f * scale - 1f) / height,
            (66f * scale + 2f) / width, (67f * scale + 2f) / height);
        return true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (initialized)
        {
            DriveCamera.Apply(default);
            harmony.UnpatchSelf();
        }
        graphics.Dispose();
    }
}

namespace NR.DriveView
{
    internal readonly record struct DriveViewOptions(float CockpitFov, float ChaseFov, bool CockpitGear,
        int RenderScale, int Shadows, int Reflections, int AmbientOcclusion, float FixedCockpitFov);
}
