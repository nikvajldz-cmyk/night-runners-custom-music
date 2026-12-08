using System;
using BepInEx.Logging;
using HarmonyLib;
using PlanetJem.GameSettings;
using UnityEngine;

namespace NR.NativeHud;

internal static class NativeOutput
{
    private static ManualLogSource log;
    private static bool mapWindowed;
    private static bool warnedMissingNativeRow;
    private static DisplayPlan lastDisplay;

    internal static void Install(Harmony harmony, ManualLogSource source, bool includeWindowed)
    {
        log = source;
        mapWindowed = includeWindowed;
        var display = AccessTools.DeclaredMethod(typeof(GraphicsManager), nameof(GraphicsManager.ApplyDisplay),
            new[] { typeof(FullScreenMode), typeof(int), typeof(string) });
        var scale = AccessTools.DeclaredMethod(typeof(GraphicsManager), nameof(GraphicsManager.ApplyRenderScale), Type.EmptyTypes);
        if (display == null || scale == null)
        {
            log.LogWarning("The 3.3.12 display settings methods were not found.");
            return;
        }

        harmony.Patch(display,
            prefix: new HarmonyMethod(typeof(NativeOutput), nameof(ChooseNativeOutput)),
            postfix: new HarmonyMethod(typeof(NativeOutput), nameof(ApplySceneScaleAfterDisplay)));
        harmony.Patch(scale, postfix: new HarmonyMethod(typeof(NativeOutput), nameof(ApplySceneScaleAfterSetting)));
        log.LogInfo("Native HUD display mapping is ready.");
    }

    private static void ChooseNativeOutput(GraphicsManager __instance, FullScreenMode __0, ref int __1, out DisplayPlan __state)
    {
        __state = default;
        if (TryPlan(__instance, __0, __1, out __state))
            __1 = __state.OutputRow;
    }

    private static void ApplySceneScaleAfterDisplay(GraphicsManager __instance, DisplayPlan __state)
    {
        if (!__state.Valid)
        {
            if (lastDisplay.Valid) SetScale(__instance, 1f);
            lastDisplay = default;
            return;
        }

        float effective = SetScale(__instance, __state.Limit);
        if (__state != lastDisplay)
        {
            lastDisplay = __state;
            log.LogInfo($"Requested {__state.RequestWidth}x{__state.RequestHeight}, output {__state.OutputWidth}x{__state.OutputHeight}, world scale {effective:P0}.");
        }
    }

    private static void ApplySceneScaleAfterSetting(GraphicsManager __instance)
    {
        var mode = (FullScreenMode)__instance.GetValue((SettingId)SettingId.Graphics_Fullscreen);
        if (TryPlan(__instance, mode, __instance.ResolutionIndex, out var plan) && plan.Limit < 1f)
            SetScale(__instance, plan.Limit);
    }

    private static bool TryPlan(GraphicsManager manager, FullScreenMode mode, int requestedRow, out DisplayPlan plan)
    {
        plan = default;
        if (!mapWindowed && mode == (FullScreenMode)FullScreenMode.Windowed) return false;

        var rows = manager.resolutions_;
        if (rows == null || requestedRow < 0 || requestedRow >= rows.Count) return false;
        var request = rows[requestedRow];
        var output = GraphicsManager.NativeResolution();
        if (request.width < 1 || request.height < 1 || output.x < 1 || output.y < 1) return false;

        for (int i = 0; i < rows.Count; i++)
        {
            var candidate = rows[i];
            if (candidate.width != output.x || candidate.height != output.y) continue;
            float limit = ScaleLimit(request.width, request.height, output.x, output.y);
            plan = new DisplayPlan(true, i, request.width, request.height, output.x, output.y, limit);
            return true;
        }

        if (!warnedMissingNativeRow)
        {
            warnedMissingNativeRow = true;
            log.LogWarning($"The game did not list the native {output.x}x{output.y} mode. Using its display settings as supplied.");
        }
        return false;
    }

    internal static float ScaleLimit(int requestWidth, int requestHeight, int outputWidth, int outputHeight) =>
        Math.Clamp(Math.Min((float)requestWidth / outputWidth, (float)requestHeight / outputHeight), .1f, 1f);

    private static float SetScale(GraphicsManager manager, float limit)
    {
        float savedScale = manager.RenderScale;
        float effective = limit < 1f ? Math.Min(savedScale, limit) : savedScale;
        var pipeline = manager.Pipeline;
        if (pipeline != null && Math.Abs(pipeline.renderScale - effective) > .0001f)
            pipeline.renderScale = effective;
        return effective;
    }

    private readonly record struct DisplayPlan(bool Valid, int OutputRow, int RequestWidth, int RequestHeight,
        int OutputWidth, int OutputHeight, float Limit);
}
