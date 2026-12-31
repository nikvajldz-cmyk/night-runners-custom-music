using System;
using HarmonyLib;
using PlanetJem.Environment.Lights;
using UnityEngine;

namespace NR.RenderOptimizer;

[HarmonyPatch]
internal static class MaxLightPatches
{
    internal const float ShadowDistance = 52f;
    private const float LightPickInterval = 0.125f;

    [HarmonyPrefix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch(typeof(LightSystem), nameof(LightSystem.SetQuality))]
    private static void LimitLightBudget(ref LightQualitySettings __1)
    {
        if (Plugin.Options.VehicleOptimizations)
        {
            __1.MaxTrafficLightCars = Math.Min(__1.MaxTrafficLightCars, 3);
            __1.TrafficLightDistance = Math.Min(__1.TrafficLightDistance, 50f);
            __1.MaxActiveTrafficFlares = Math.Min(__1.MaxActiveTrafficFlares, 8);
        }

        if (Plugin.Options.WorldOptimizations)
        {
            __1.LightDistance = Math.Min(__1.LightDistance, 80f);
            __1.MaxActiveLights = Math.Min(__1.MaxActiveLights, 24);
            __1.MaxOffscreenLights = Math.Min(__1.MaxOffscreenLights, 2);
            __1.MaxActiveFlares = Math.Min(__1.MaxActiveFlares, 36);
            __1.BeamDistance = Math.Min(__1.BeamDistance, 90f);
            __1.MaxActiveBeams = Math.Min(__1.MaxActiveBeams, 8);
            __1.ParticleDistance = Math.Min(__1.ParticleDistance, 12f);
            __1.MaxActiveParticles = Math.Min(__1.MaxActiveParticles, 3);
            // Dirty light state still requests an immediate native pick. Fades tick independently.
            if (__1.MaxActiveLights > 0 && __1.UpdateInterval >= 0f && __1.UpdateInterval < LightPickInterval)
                __1.UpdateInterval = LightPickInterval;
        }
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch(typeof(LightSystem), nameof(LightSystem.SetShadows))]
    private static void LimitLightShadows(ref ShadowQualitySettings __1)
    {
        if (Plugin.Options.VehicleOptimizations)
            __1.AIHeadLampType = (LightShadows)LightShadows.None;

        if (Plugin.Options.WorldOptimizations)
        {
            // The unbudgeted player lamps reserve their own shadow passes.
            __1.MaxShadowLights = Math.Min(__1.MaxShadowLights, 4);
            __1.ShadowDistance = Math.Min(__1.ShadowDistance, ShadowDistance);
            if (__1.StreetLightType == (LightShadows)LightShadows.Soft)
                __1.StreetLightType = (LightShadows)LightShadows.Hard;
            if (__1.SceneLightType == (LightShadows)LightShadows.Soft)
                __1.SceneLightType = (LightShadows)LightShadows.Hard;
        }
    }
}
