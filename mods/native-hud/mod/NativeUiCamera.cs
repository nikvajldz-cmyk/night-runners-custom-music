using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using PlanetJem.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace NR.NativeHud;

internal static class NativeUiCamera
{
    private static ConfigEntry<int> hudPercent;
    private static ConfigEntry<bool> lowResolution;

    internal static bool Install(Harmony harmony, ManualLogSource log, ConfigEntry<int> percent, ConfigEntry<bool> readability)
    {
        var prepare = AccessTools.DeclaredMethod(typeof(ScreenUiFeature), nameof(ScreenUiFeature.Prepare),
            new[] { typeof(Camera), typeof(Camera), typeof(VolumeStack), typeof(Vector2Int) });
        if (prepare == null)
        {
            log.LogWarning("The 3.3.12 screen UI render pass was not found.");
            return false;
        }

        hudPercent = percent;
        lowResolution = readability;
        harmony.Patch(prepare, prefix: new HarmonyMethod(typeof(NativeUiCamera), nameof(SetNativeUiScale)));
        log.LogInfo($"Independent HUD resolution is ready at {hudPercent.Value}%.");
        return true;
    }

    private static void SetNativeUiScale(ref Vector2Int __3)
    {
        if (__3.x <= 0 || __3.y <= 0) return;
        float scale = HudResolution.Scale(hudPercent.Value, __3.x, __3.y, lowResolution.Value);
        if (scale == 1f) return;

        // The compositor keeps the original output size. Only the separate UI pass receives this size.
        __3 = new Vector2Int(Mathf.FloorToInt(__3.x * scale), Mathf.FloorToInt(__3.y * scale));
    }
}
