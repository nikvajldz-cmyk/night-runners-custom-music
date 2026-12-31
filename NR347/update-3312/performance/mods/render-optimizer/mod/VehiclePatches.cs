using HarmonyLib;
using PlanetJem.Roads.Traffic;

namespace NR.RenderOptimizer;

[HarmonyPatch]
internal static class VehiclePatches
{
    private const float ExteriorDetailThreshold = 0.14f;
    private const float InteriorDetailThreshold = 0.28f;
    private const float TrafficFlareDistance = 80f;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CarMeshCombine), nameof(CarMeshCombine.setup_LOD), new[] { typeof(CarMeshCombine.ObjType) })]
    private static void UseSimplerCarMeshesSooner(CarMeshCombine __instance, CarMeshCombine.ObjType __0)
    {
        if (!Plugin.Options.VehicleOptimizations)
            return;

        float minimum = (int)__0 switch
        {
            CarMeshCombine.ObjType.exterior => ExteriorDetailThreshold,
            CarMeshCombine.ObjType.interior => InteriorDetailThreshold,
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

        var group = __instance.LODgroup;
        if (group == null || group.lodCount < 2)
            return;

        var levels = group.GetLODs();
        if (levels == null || levels.Length < 2)
            return;

        var detail = levels[0];
        var lower = levels[1];
        if (detail == null || lower == null || detail.screenRelativeTransitionHeight <= 0f ||
            detail.screenRelativeTransitionHeight >= minimum || lower.screenRelativeTransitionHeight >= minimum)
            return;

        var lowerRenderers = lower.renderers;
        if (lowerRenderers == null || lowerRenderers.Length == 0 || lowerRenderers[0] == null)
            return;

        // Raise only the detail boundary. The game's final cull distance stays in the last level.
        detail.screenRelativeTransitionHeight = minimum;
        levels[0] = detail;
        group.SetLODs(levels);
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(TrafficVehicleVisual), nameof(TrafficVehicleVisual.Awake))]
    private static void ShortenDecorativeTrafficFlares(TrafficVehicleVisual __instance)
    {
        // Awake caches this value for decorative flare sprites. The traffic lights and emission use other controls.
        if (Plugin.Options.VehicleOptimizations && __instance.flareMaxDistance_ > TrafficFlareDistance)
            __instance.flareMaxDistance_ = TrafficFlareDistance;
    }
}
