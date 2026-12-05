using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using NR.GameLogicOptimizer;

namespace NR.RenderOptimizer;

[BepInPlugin(Id, "NR Render Optimizer", "1.3.0")]
[BepInDependency(LegacyLogicPluginId, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BasePlugin
{
    private const string Id = "nr.renderoptimizer";
    private const string LegacyLogicPluginId = "nr.gamelogicoptimizer";
    private readonly List<Harmony> patchGroups_ = new();

    internal static OptimizerOptions Options { get; private set; }

    public override void Load()
    {
        Options = new OptimizerOptions(Config);
        if (!Options.Enabled)
        {
            Log.LogInfo("Render Optimizer is disabled in the config.");
            return;
        }

        if (!Options.Quality)
            InstallGraphicsOptimizations();
        if (Options.MeshCombine && (Options.Quality || Options.MaximumFps))
            InstallMeshCombine();

        Log.LogInfo($"Graphics profile: {Options.Profile}. Active patch groups: {patchGroups_.Count}.");
    }

    private void InstallGraphicsOptimizations()
    {
        if (Options.VehicleOptimizations)
        {
            Install(typeof(HeadlightPatches));
            Install(typeof(VehiclePatches));
        }
        if (Options.WorldOptimizations)
            Install(typeof(GlobalGraphicsPatches));
        if (Options.MaximumFps && (Options.VehicleOptimizations || Options.WorldOptimizations))
        {
            Install(typeof(MaxLightPatches));
            Install(typeof(MaxModelPatches));
            if (Options.VehicleOptimizations)
                Install(typeof(VehicleUpdatePatches));
            if (Options.WorldOptimizations)
                Install(typeof(ReflectionSchedulingPatches));
        }
    }

    private void InstallMeshCombine()
    {
        var exterior = AccessTools.Method(typeof(CarMeshCombine), nameof(CarMeshCombine.meshCombineExt));
        if (exterior != null &&
            Harmony.GetPatchInfo(exterior)?.Owners.Contains($"{LegacyLogicPluginId}.{nameof(MeshCombinePatches)}") == true)
        {
            Log.LogInfo("Mesh combine is handled by the installed Game Logic Optimizer.");
            return;
        }

        Install(typeof(MeshCombinePatches), MeshCombinePatches.InstallNative);
    }

    private void Install(Type patchType, Action initialize = null)
    {
        var harmony = new Harmony($"{Id}.{patchType.Name}");
        try
        {
            var installed = harmony.CreateClassProcessor(patchType).Patch();
            if (installed.Count == 0)
                throw new InvalidOperationException("No compatible targets were found.");
            initialize?.Invoke();
            patchGroups_.Add(harmony);
            Log.LogInfo($"{patchType.Name}: {installed.Count} hooks installed.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            Log.LogError($"{patchType.Name} could not be enabled: {error}");
        }
    }
}

internal enum GraphicsProfile
{
    Balanced,
    Performance,
    MaximumFps,
    Quality,
}

internal sealed class OptimizerOptions
{
    internal bool Enabled { get; }
    internal bool VehicleOptimizations { get; }
    internal bool WorldOptimizations { get; }
    internal bool MeshCombine { get; }
    internal GraphicsProfile Profile { get; }
    internal bool Quality => Profile == GraphicsProfile.Quality;
    internal bool Performance => Profile is GraphicsProfile.Performance or GraphicsProfile.MaximumFps;
    internal bool MaximumFps => Profile == GraphicsProfile.MaximumFps;

    internal OptimizerOptions(ConfigFile config)
    {
        Enabled = config.Bind("General", "Enabled", true, "Enable the mod after restarting the game.").Value;
        Profile = config.Bind("General", "Profile", GraphicsProfile.Quality,
            "Quality retains stock graphics. Other profiles: Balanced, Performance and MaximumFps. Restart to apply.").Value;
        VehicleOptimizations = config.Bind("Rendering", "VehicleOptimizations", true,
            "Optimize car detail transitions and headlamp passes, including shadows from inactive headlamps.").Value;
        WorldOptimizations = config.Bind("Rendering", "WorldOptimizations", true,
            "Limit the rendering cost of world shadows, reflections, mirrors, ambient occlusion, clouds and volumetric fog.").Value;
        MeshCombine = config.Bind("Loading", "MeshCombine", true,
            "Skip impossible material matches in large car rebuilds in Quality and MaximumFps. Restart to apply.").Value;
    }
}
