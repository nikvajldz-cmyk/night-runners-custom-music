using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace NR.GameLogicOptimizer;

[BepInPlugin(Id, "NR Game Logic Optimizer", "1.0.0")]
public sealed class Plugin : BasePlugin
{
    private const string Id = "nr.gamelogicoptimizer";

    internal static LogicOptions Options { get; private set; }

    public override void Load()
    {
        Options = new LogicOptions(Config);
        if (!Options.Enabled)
        {
            Log.LogInfo("Game Logic Optimizer is disabled in the config.");
            return;
        }

        if (Options.MeshCombine)
            Install(typeof(MeshCombinePatches));
    }

    private void Install(Type patchType)
    {
        var harmony = new Harmony($"{Id}.{patchType.Name}");
        try
        {
            var installed = harmony.CreateClassProcessor(patchType).Patch();
            if (installed.Count == 0)
                throw new InvalidOperationException("No compatible targets were found.");
            MeshCombinePatches.InstallNative();
            Log.LogInfo($"{patchType.Name}: {installed.Count} scope hooks installed and native filter enabled.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            Log.LogError($"{patchType.Name} could not be enabled: {error}");
        }
    }
}

internal sealed class LogicOptions
{
    internal bool Enabled { get; }
    internal bool MeshCombine { get; }

    internal LogicOptions(ConfigFile config)
    {
        Enabled = config.Bind("General", "Enabled", true, "Enable this add-on after restarting the game.").Value;
        MeshCombine = config.Bind("Optimizations", "MeshCombine", true,
            "Skip mesh/material lookups with no possible match in rebuilds with many material groups.").Value;
    }
}
