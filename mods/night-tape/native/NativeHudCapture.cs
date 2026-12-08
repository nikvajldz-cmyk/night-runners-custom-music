using System;
using System.Runtime.InteropServices;
using System.Threading;
using BepInEx.Logging;
using HarmonyLib;
using PlanetJem.Rendering;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;

// The Unity render graph owns the mask's contents. The native Present hook acquires a
// separate COM reference so a resize or toggle cannot invalidate an in-flight frame.
internal sealed class NativeHudCapture : IDisposable
{
    private static readonly Guid Texture2DInterface = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
    private static NativeHudCapture active;
    private readonly ManualLogSource log;
    private readonly object textureGate = new();
    private Harmony hooks;
    private RTHandle target;
    private TextureHandle destination;
    private nint captureGraph;
    private nint captureContext;
    private int captureFrame;
    private int width;
    private int height;
    private nint texture;
    private bool textureExpected;
    private bool enabled;
    private bool replaying;
    private bool reportedLateDraw;
    private bool reportedTexture;
    private bool failed;

    internal NativeHudCapture(ManualLogSource log)
    {
        this.log = log;
        try
        {
            var compositeType = AccessTools.Inner(typeof(ScreenCompositeFeature), "CompositePass");
            var composite = compositeType == null ? null : AccessTools.DeclaredMethod(compositeType,
                "RecordRenderGraph", new[] { typeof(RenderGraph), typeof(ContextContainer) });
            var lateHud = AccessTools.DeclaredMethod(typeof(ScreenCompositeFeature.NoPostUiPass),
                nameof(ScreenCompositeFeature.NoPostUiPass.Record),
                new[] { typeof(RenderGraph), typeof(ContextContainer), typeof(TextureHandle), typeof(Rect) });
            if (composite == null || lateHud == null)
            {
                log.LogWarning("Night Tape Studio could not find the 3.3.12 screen compositor for HUD protection.");
                return;
            }

            hooks = new Harmony("nr.nighttape.studio.hud");
            hooks.Patch(composite, prefix: new HarmonyMethod(typeof(NativeHudCapture), nameof(CompositePrefix)));
            hooks.Patch(lateHud, postfix: new HarmonyMethod(typeof(NativeHudCapture), nameof(LateHudPostfix)));
            Volatile.Write(ref active, this);
        }
        catch (Exception ex)
        {
            hooks?.UnpatchSelf();
            hooks = null;
            log.LogWarning($"Night Tape Studio could not initialize HUD protection. {ex.Message}");
        }
    }

    internal void SetEnabled(bool value)
    {
        bool next = value && hooks != null && !failed;
        if (enabled == next)
            return;

        enabled = next;
        if (!enabled)
        {
            SetExpected(false);
            ReleaseTarget();
        }
    }

    // Ownership transfers to the caller, which must release it after drawing.
    internal nint AcquireTexture(out bool expected)
    {
        lock (textureGate)
        {
            expected = textureExpected;
            if (texture != 0)
                Marshal.AddRef(texture);
            return texture;
        }
    }

    private static void CompositePrefix(RenderGraph __0, ContextContainer __1) =>
        Volatile.Read(ref active)?.RecordMask(__0, __1);

    private static void LateHudPostfix(RenderGraph __0, ContextContainer __1, Rect __3) =>
        Volatile.Read(ref active)?.RecordLateHud(__0, __1, __3);

    private void RecordMask(RenderGraph graph, ContextContainer context)
    {
        if (!enabled || (int)SystemInfo.graphicsDeviceType != (int)GraphicsDeviceType.Direct3D11)
            return;

        captureGraph = 0;
        try
        {
            var source = ScreenCompositeFeature.UiTexture(context);
            bool hasSource = source.IsValid();
            SetExpected(hasSource);
            var screen = ScreenCompositeFeature.screenSize_;
            if (screen.x < 1 || screen.y < 1)
            {
                Publish(0);
                return;
            }

            EnsureTarget(screen.x, screen.y);
            destination = graph.ImportTexture(target, new ImportResourceParams
            {
                clearOnFirstUse = true,
                clearColor = new Color(0, 0, 0, 0)
            });
            captureGraph = graph.Pointer;
            captureContext = context.Pointer;
            captureFrame = Time.frameCount;
            if (hasSource)
            {
                RenderGraphUtils.AddBlitPass(graph, source, destination, new Vector2(1, 1), new Vector2(0, 0),
                    passName: "Night Tape HUD mask");
                PublishTarget();
            }
            else
            {
                // An imported target is cleared only when a pass uses it. Retire a
                // previously published mask if this frame has no stock UI pass.
                Publish(0);
            }
        }
        catch (Exception ex) { Disable(ex); }
    }

    private void RecordLateHud(RenderGraph graph, ContextContainer context, Rect viewport)
    {
        if (!enabled || replaying || captureFrame != Time.frameCount ||
            captureGraph != graph.Pointer || captureContext != context.Pointer)
            return;

        try
        {
            SetExpected(true);
            replaying = true;
            ScreenCompositeFeature.NoPostUiPass.Record(graph, context, destination, viewport);
            PublishTarget();
            if (!reportedLateDraw)
            {
                reportedLateDraw = true;
                log.LogInfo("Night Tape Studio captured the game's late HUD draw.");
            }
        }
        catch (Exception ex) { Disable(ex); }
        finally { replaying = false; }
    }

    private void EnsureTarget(int nextWidth, int nextHeight)
    {
        if (target != null && width == nextWidth && height == nextHeight && target.rt.IsCreated())
            return;

        ReleaseTarget();
        target = RTHandles.Alloc(nextWidth, nextHeight, (GraphicsFormat)GraphicsFormat.R8G8B8A8_UNorm,
            filterMode: (FilterMode)FilterMode.Bilinear, wrapMode: (TextureWrapMode)TextureWrapMode.Clamp,
            dimension: (TextureDimension)TextureDimension.Tex2D, autoGenerateMips: false,
            msaaSamples: (MSAASamples)MSAASamples.None, name: "Night Tape HUD mask");
        width = nextWidth;
        height = nextHeight;
        log.LogInfo($"Night Tape Studio allocated the HUD mask at {width}x{height}.");
    }

    private void PublishTarget()
    {
        if (texture != 0)
            return;

        nint resource = target.rt.GetNativeTexturePtr();
        if (resource == 0)
            return;

        var interfaceId = Texture2DInterface;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(resource, ref interfaceId, out nint texture2D));
        Publish(texture2D);
        if (!reportedTexture)
        {
            reportedTexture = true;
            log.LogInfo("Night Tape Studio published the native HUD texture.");
        }
    }

    private void SetExpected(bool value)
    {
        lock (textureGate)
            textureExpected = value;
    }

    private void Publish(nint next)
    {
        nint previous;
        lock (textureGate)
        {
            previous = texture;
            texture = next;
        }
        if (previous != 0)
            Marshal.Release(previous);
    }

    private void ReleaseTarget()
    {
        captureGraph = 0;
        Publish(0);
        if (target != null)
        {
            RTHandles.Release(target);
            target = null;
        }
    }

    private void Disable(Exception ex)
    {
        failed = true;
        enabled = false;
        // A graph may already contain the imported target. Preserve that resource
        // until shutdown even when a later step in the same frame fails.
        Publish(0);
        log.LogWarning($"Night Tape Studio stopped capturing the HUD. {ex.GetType().Name}: {ex.Message}");
    }

    public void Dispose()
    {
        enabled = false;
        if (ReferenceEquals(Volatile.Read(ref active), this))
            Volatile.Write(ref active, null);
        hooks?.UnpatchSelf();
        hooks = null;
        ReleaseTarget();
    }
}
