using System;
using HarmonyLib;
using PlanetJem.Environment.Vegetation;
using PlanetJem.Roads.Traffic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NR.RenderOptimizer;

[HarmonyPatch]
internal static class MaxModelPatches
{
    private const float NpcExteriorDetail = 0.22f;
    private const float NpcInteriorDetail = 0.42f;
    private const float TrafficExteriorDetail = 0.23f;
    private const float TrafficFlareDistance = 52f;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CarMeshCombine), nameof(CarMeshCombine.setup_LOD), new[] { typeof(CarMeshCombine.ObjType) })]
    private static void RaiseNpcDetailTransitions(CarMeshCombine __instance, CarMeshCombine.ObjType __0)
    {
        if (!Plugin.Options.VehicleOptimizations)
            return;

        float minimum = (int)__0 switch
        {
            CarMeshCombine.ObjType.exterior => NpcExteriorDetail,
            CarMeshCombine.ObjType.interior => NpcInteriorDetail,
            _ => 0f,
        };
        if (minimum <= 0f)
            return;

        var custom = __instance.carLocalData;
        if (custom == null)
            return;
        var car = custom.rcc;
        if (car == null || car.isStillCar || car.IsPlayerVehicle)
            return;

        RaiseFirstTransition(__instance.LODgroup, minimum, false);
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(TrafficVehicleVisual), nameof(TrafficVehicleVisual.Awake))]
    private static void CapDecorativeTrafficFlareDistance(TrafficVehicleVisual __instance)
    {
        if (Plugin.Options.VehicleOptimizations && __instance.flareMaxDistance_ > TrafficFlareDistance)
            __instance.flareMaxDistance_ = TrafficFlareDistance;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(TrafficVehicleVisual), nameof(TrafficVehicleVisual.Awake))]
    private static void RaiseTrafficMeshTransitions(TrafficVehicleVisual __instance)
    {
        if (!Plugin.Options.VehicleOptimizations)
            return;

        var groups = __instance.GetComponentsInChildren<LODGroup>(true);
        if (groups == null)
            return;
        foreach (var group in groups)
        {
            if (group != null)
                RaiseFirstTransition(group, TrafficExteriorDetail, group.name.StartsWith("Wheel_", StringComparison.Ordinal));
        }
    }

    private static void RaiseFirstTransition(LODGroup group, float minimum, bool wheel)
    {
        if (group == null || group.lodCount < 2)
            return;

        var levels = group.GetLODs();
        if (levels == null || levels.Length < 2)
            return;
        var detail = levels[0];
        var lower = levels[1];
        if (detail == null || lower == null)
            return;

        float threshold = detail.screenRelativeTransitionHeight;
        if (wheel)
            minimum = threshold <= 0.06f ? 0.045f : 0.135f;
        var lowerRenderers = lower.renderers;
        if (threshold <= 0f || threshold >= minimum || lower.screenRelativeTransitionHeight >= minimum ||
            lowerRenderers == null || lowerRenderers.Length == 0 || lowerRenderers[0] == null)
            return;

        // Only advance the switch to an existing lower mesh. Keep the last level's cull boundary.
        detail.screenRelativeTransitionHeight = minimum;
        levels[0] = detail;
        group.SetLODs(levels);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ChunkedVegetationStreamer), nameof(ChunkedVegetationStreamer.Initialize))]
    private static void ReduceDecorativeFoliageShadowPasses(ChunkedVegetationStreamer __instance)
    {
        if (!Plugin.Options.WorldOptimizations)
            return;

        var prototypes = __instance.prototypes_;
        if (prototypes == null)
            return;
        foreach (var prototype in prototypes)
        {
            if (prototype == null)
                continue;
            int mode = (int)prototype.ShadowMode;
            if (mode == ShadowCastingMode.On || mode == ShadowCastingMode.TwoSided)
                prototype.ShadowMode = ShadowCastingMode.Off;
        }
    }
}
