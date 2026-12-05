using System;
using HarmonyLib;
using PlanetJem.Environment.Reflections;
using PlanetJem.GameSettings;
using PlanetJem.GFX;
using PlanetJem.Rendering;
using PlanetJem.Rendering.Mirrors;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NR.RenderOptimizer;

[HarmonyPatch]
internal static class GlobalGraphicsPatches
{
    [HarmonyPostfix]
    [HarmonyPatch(typeof(GraphicsManager), nameof(GraphicsManager.ApplyShadows))]
    private static void WorldShadows(GraphicsManager __instance)
    {
        var pipeline = __instance.Pipeline;
        if (pipeline == null)
            return;
        float cap = Plugin.Options.MaximumFps ? MaxLightPatches.ShadowDistance : Plugin.Options.Performance ? 80f : 115f;
        if (pipeline.shadowDistance > cap)
            pipeline.shadowDistance = cap;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ReflectionGraphicsProfile), nameof(ReflectionGraphicsProfile.GetSettings))]
    private static void Reflections(ref ReflectionQualitySettings __result)
    {
        bool performance = Plugin.Options.Performance;
        bool maximum = Plugin.Options.MaximumFps;
        int resolution = maximum ? 64 : performance ? 128 : 256;
        var player = __result.Player;
        player.Resolution = Math.Min(player.Resolution, resolution);
        player.CubeCars = Math.Min(player.CubeCars, performance ? 1 : 3);
        player.CubeLights = Math.Min(player.CubeLights, maximum ? 1 : performance ? 2 : 4);
        __result.Player = player;

        var map = __result.Map;
        map.Resolution = Math.Min(map.Resolution, resolution);
        __result.Map = map;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ReflectionSystem), nameof(ReflectionSystem.RefreshMirrorSettings))]
    private static void Mirrors(ReflectionSystem __instance)
    {
        __instance.mirrorSettings_ = CapMirror(__instance.mirrorSettings_);
        __instance.raceMirrorSettings_ = CapMirror(__instance.raceMirrorSettings_);
    }

    private static MirrorViewSettings CapMirror(MirrorViewSettings settings)
    {
        if (!settings.Enabled)
            return settings;

        bool performance = Plugin.Options.Performance;
        bool maximum = Plugin.Options.MaximumFps;
        int bound = maximum ? 256 : performance ? 320 : 448;
        int longest = Math.Max(settings.Size.x, settings.Size.y);
        if (longest > bound && settings.Size.x > 0 && settings.Size.y > 0)
        {
            float ratio = (float)bound / longest;
            settings.Size = new Vector2Int(Math.Max(1, (int)(settings.Size.x * ratio)),
                Math.Max(1, (int)(settings.Size.y * ratio)));
        }
        settings.UpdateHz = Math.Min(settings.UpdateHz, maximum ? 14f : performance ? 18f : 25f);
        settings.PassengerUpdateHz = Math.Min(settings.PassengerUpdateHz, maximum ? 9f : performance ? 12f : 16f);
        return settings;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(FogGraphicsProfile), nameof(FogGraphicsProfile.GetSettings))]
    private static void VolumetricFog(ref FogQualitySettings __result)
    {
        if (!__result.Volumetric)
            return;

        bool performance = Plugin.Options.Performance;
        bool maximum = Plugin.Options.MaximumFps;
        __result.MaxScreenResolution *= maximum ? 0.54f : performance ? 0.68f : 0.82f;
        __result.MaxSlices = Math.Min(__result.MaxSlices, maximum ? 32 : performance ? 48 : 64);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(AmbientOcclusionGraphicsProfile), nameof(AmbientOcclusionGraphicsProfile.GetSettings))]
    private static void AmbientOcclusion(ref AmbientOcclusionQualitySettings __result)
    {
        if (!__result.Enabled)
            return;

        __result.Downsample = true;
        bool maximum = Plugin.Options.MaximumFps;
        bool performance = Plugin.Options.Performance;
        __result.Directions = Math.Min(__result.Directions, maximum ? 2 : performance ? 3 : 4);
        __result.Steps = Math.Min(__result.Steps, maximum ? 2 : performance ? 3 : 5);
        if (maximum)
            __result.Samples = (ScreenSpaceAmbientOcclusionSampleCount)ScreenSpaceAmbientOcclusionSampleCount.Low;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CloudGraphicsProfile), nameof(CloudGraphicsProfile.GetSettings))]
    private static void Clouds(ref CloudQualitySettings __result)
    {
        bool performance = Plugin.Options.Performance;
        bool maximum = Plugin.Options.MaximumFps;
        __result.LightingSteps = Math.Min(__result.LightingSteps, maximum ? 3 : performance ? 5 : 8);
        int shadowCap = maximum ? CloudShadowsResolution.VeryLow :
            performance ? CloudShadowsResolution.Low : CloudShadowsResolution.Medium;
        if ((int)__result.ShadowResolution > shadowCap)
            __result.ShadowResolution = (CloudShadowsResolution)shadowCap;
        if (performance)
            __result.HalfResolutionAtmosphere = true;
        if (maximum && (int)__result.TextureResolution > CloudResolution.CloudResolution1024)
            __result.TextureResolution = (CloudResolution)CloudResolution.CloudResolution1024;
    }
}
