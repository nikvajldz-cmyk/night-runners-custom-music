using BepInEx.Logging;
using HarmonyLib;
using PlanetJem.GameCamera;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NR.NativeHud;

internal static class NativeUiCamera
{
    internal static void Install(Harmony harmony, ManualLogSource log)
    {
        var initialize = AccessTools.DeclaredMethod(typeof(UniversalRenderPipeline),
            nameof(UniversalRenderPipeline.InitializeStackedCameraData),
            new[] { typeof(Camera), typeof(UniversalAdditionalCameraData), typeof(UniversalCameraData) });
        if (initialize == null)
        {
            log.LogWarning("The 3.3.8 camera initialization method was not found.");
            return;
        }

        harmony.Patch(initialize,
            prefix: new HarmonyMethod(typeof(NativeUiCamera), nameof(SetNativeUiScale)),
            finalizer: new HarmonyMethod(typeof(NativeUiCamera), nameof(RestoreWorldScale)));
        log.LogInfo("Native HUD render scale is ready for the stock UI camera.");
    }

    private static void SetNativeUiScale(Camera __0, out UiScaleOverride __state)
    {
        __state = default;
        if (__0 is null) return;

        var uiCamera = CameraSystem.UICamera;
        if (uiCamera is null || uiCamera.Pointer != __0.Pointer) return;

        var system = CameraSystem.instance_;
        if (system is null) return;
        var uiTarget = system.uiTexture_;
        var target = uiCamera.targetTexture;
        if (uiTarget == null || target is null || target.Pointer != uiTarget.Pointer) return;

        var asset = UniversalRenderPipeline.asset;
        if (asset == null) return;
        float worldScale = asset.m_RenderScale;
        if (worldScale == 1f) return;

        // Initialization snapshots renderScale and the matching upscaling state for this camera.
        // Let URP use that snapshot without keeping the shared asset changed during rendering.
        __state = new UiScaleOverride(asset, worldScale);
        asset.m_RenderScale = 1f;
    }

    private static void RestoreWorldScale(UiScaleOverride __state)
    {
        if (__state.Asset is not null)
            __state.Asset.m_RenderScale = __state.WorldScale;
    }

    private readonly record struct UiScaleOverride(UniversalRenderPipelineAsset Asset, float WorldScale);
}
