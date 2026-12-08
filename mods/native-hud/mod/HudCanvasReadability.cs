using System;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using PlanetJem.GameCamera;
using UnityEngine;
using UnityEngine.UI;

namespace NR.NativeHud;

internal static class HudCanvasReadability
{
    private static ConfigEntry<bool> enabled;

    internal static void Install(Harmony harmony, ManualLogSource log, ConfigEntry<bool> readability)
    {
        var method = AccessTools.DeclaredMethod(typeof(CanvasScaler), nameof(CanvasScaler.HandleScaleWithScreenSize), Type.EmptyTypes);
        if (method == null)
        {
            log.LogWarning("The 3.3.12 canvas scaler was not found.");
            return;
        }

        enabled = readability;
        harmony.Patch(method,
            prefix: new HarmonyMethod(typeof(HudCanvasReadability), nameof(AdjustReferenceResolution)),
            finalizer: new HarmonyMethod(typeof(HudCanvasReadability), nameof(RestoreReferenceResolution)));
    }

    private static void AdjustReferenceResolution(CanvasScaler __instance, out CanvasScaleOverride __state)
    {
        __state = default;
        if (!enabled.Value) return;
        float weight = HudResolution.SmallScreenWeight(Screen.height);
        if (weight == 0f) return;

        var canvas = __instance.m_Canvas;
        if (!canvas || !canvas.isRootCanvas || canvas.renderMode != (RenderMode)RenderMode.ScreenSpaceCamera) return;
        var camera = canvas.worldCamera;
        var uiCamera = CameraSystem.UICamera;
        if (!camera || !uiCamera || camera.Pointer != uiCamera.Pointer) return;
        var owner = canvas.transform.parent;
        if (!owner || owner.name is not ("_PLAYER_UI(Clone)" or "_PLAYER_UI")) return;

        // Scale only the driving HUD through the game's own anchor and scaling rules.
        Vector2 reference = __instance.m_ReferenceResolution;
        __state = new CanvasScaleOverride(true, reference);
        __instance.m_ReferenceResolution = reference / (1f + .20f * weight);
    }

    private static void RestoreReferenceResolution(CanvasScaler __instance, CanvasScaleOverride __state)
    {
        if (__state.Changed) __instance.m_ReferenceResolution = __state.Reference;
    }

    private readonly record struct CanvasScaleOverride(bool Changed, Vector2 Reference);
}
