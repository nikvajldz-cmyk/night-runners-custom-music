#nullable disable
using System;
using BepInEx.Logging;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using PlanetJem.GameCamera;
using UnityEngine;

// The meet-spot information card is a world-space canvas on UI_3D.
internal sealed class WorldHudProtection : IDisposable
{
    private static WorldHudProtection active;
    private readonly Harmony hooks = new("nr.nighttape.studio.world-hud");
    private readonly int worldUiLayer = LayerMask.NameToLayer("UI_3D");
    private readonly Il2CppStructArray<Vector3> corners = new(4);
    private meetSpot_3DUI tracked;
    private Canvas canvas;
    private CanvasGroup opacity;
    private RectTransform cardRect;
    private int observedFrame = -1;

    internal WorldHudProtection(ManualLogSource log)
    {
        try
        {
            var update = AccessTools.DeclaredMethod(typeof(meetSpot_3DUI), "Update", Type.EmptyTypes);
            if (worldUiLayer < 0 || update == null)
            {
                log.LogWarning("Night Tape Studio could not find the 3.3.12 world HUD card.");
                return;
            }

            hooks.Patch(update, postfix: new HarmonyMethod(typeof(WorldHudProtection), nameof(ObserveCard)));
            active = this;
        }
        catch (Exception error)
        {
            hooks.UnpatchSelf();
            log.LogWarning($"Night Tape Studio could not track the world HUD card. {error.Message}");
        }
    }

    private static void ObserveCard(meetSpot_3DUI __instance) => active?.Track(__instance);

    private void Track(meetSpot_3DUI card)
    {
        if (tracked != card)
        {
            if (card.gameObject.layer != worldUiLayer ||
                card.name is not ("meetSpot_RACER_INFO" or "meetSpot_RACER_INFO(Clone)"))
                return;

            var candidate = card.GetComponent<Canvas>();
            if (!candidate || candidate.renderMode != (RenderMode)RenderMode.WorldSpace) return;
            var rect = card.GetComponent<RectTransform>();
            if (!rect) return;

            tracked = card;
            canvas = candidate;
            opacity = card.GetComponent<CanvasGroup>();
            cardRect = rect;
        }
        observedFrame = Time.frameCount;
    }

    internal TapeHudQuad ProjectCard()
    {
        if (!tracked || !tracked.isActiveAndEnabled || !canvas || !canvas.isActiveAndEnabled ||
            !cardRect || Time.frameCount - observedFrame > 1 || (opacity && opacity.alpha < .005f))
            return default;

        var camera = CameraSystem.WorldCamera;
        if (!camera || !camera.isActiveAndEnabled) return default;
        var viewport = camera.rect;
        if (viewport.width <= 0 || viewport.height <= 0) return default;
        cardRect.GetWorldCorners(corners);

        Span<TapeHudPoint> projected = stackalloc TapeHudPoint[4];
        float minX = float.PositiveInfinity;
        float minY = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float maxY = float.NegativeInfinity;
        float near = camera.nearClipPlane;
        for (int i = 0; i < projected.Length; i++)
        {
            var point = camera.WorldToViewportPoint(corners[i]);
            float x = viewport.xMin + point.x * viewport.width;
            float y = 1f - (viewport.yMin + point.y * viewport.height);
            if (point.z <= near || !float.IsFinite(x) || !float.IsFinite(y)) return default;
            projected[i] = new TapeHudPoint(x, y);
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }
        if (minX >= 1f || minY >= 1f || maxX <= 0f || maxY <= 0f) return default;
        return new TapeHudQuad(projected[0], projected[1], projected[2], projected[3]);
    }

    public void Dispose()
    {
        if (active == this) active = null;
        hooks.UnpatchSelf();
    }
}
