using System;
using System.Collections.Generic;
using HarmonyLib;
using PlanetJem.PhotoMode;
using PlanetJem.Replay;
using PlanetJem.Roads.Traffic;

namespace NR.RenderOptimizer;

[HarmonyPatch]
internal static class VehicleUpdatePatches
{
    private const int StockFlareInterval = 2;
    private const int MaximumFpsFlareInterval = 3;
    private static readonly Dictionary<IntPtr, TrafficVehicleVisual> TrafficVisuals = new();
    private static bool replayActive_;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(TrafficVehicleVisual), nameof(TrafficVehicleVisual.Awake))]
    private static void TrackTrafficFlares(TrafficVehicleVisual __instance)
    {
        if (!Plugin.Options.MaximumFps || !Plugin.Options.VehicleOptimizations ||
            __instance.flareUpdateInterval_ != StockFlareInterval)
            return;

        TrafficVisuals[__instance.Pointer] = __instance;
        if (!replayActive_ && !PhotomodeController.IsActive)
            __instance.flareUpdateInterval_ = MaximumFpsFlareInterval;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(TrafficVehicleVisual), nameof(TrafficVehicleVisual.OnDestroy))]
    private static void ForgetTrafficFlares(TrafficVehicleVisual __instance)
        => TrafficVisuals.Remove(__instance.Pointer);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ReplayPhotomodeSession), nameof(ReplayPhotomodeSession.OnPhotomodeActiveChanged))]
    private static void RestoreStockBeforeReplay(bool __0)
    {
        if (!__0 || replayActive_)
            return;

        // Replay uses the same field for its own flare cadence and interpolation.
        replayActive_ = true;
        SetInterval(MaximumFpsFlareInterval, StockFlareInterval);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ReplayPhotomodeSession), nameof(ReplayPhotomodeSession.OnPhotomodeActiveChanged))]
    private static void ResumeOptimizedTrafficAfterReplay(bool __0)
    {
        if (__0 || !replayActive_)
            return;

        replayActive_ = false;
        SetInterval(StockFlareInterval, MaximumFpsFlareInterval);
    }

    private static void SetInterval(int previous, int next)
    {
        foreach (var visual in TrafficVisuals.Values)
        {
            if (visual != null && visual.flareUpdateInterval_ == previous)
                visual.flareUpdateInterval_ = next;
        }
    }
}
