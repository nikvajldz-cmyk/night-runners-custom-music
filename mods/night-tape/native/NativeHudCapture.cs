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
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule.Util;

internal sealed class NativeHudCapture : IDisposable
{
    private const int WorldPass = 1;
    private const int CompositePass = 0;
    private const int UiOverPass = 2;
    private static readonly Guid Texture2DInterface = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
    private static NativeHudCapture active;
    private readonly ManualLogSource log;
    private readonly object textureGate = new();
    private Harmony hooks;
    private RTHandle hudTarget;
    private RTHandle hudWhiteTarget;
    private RTHandle worldTarget;
    private TextureHandle hudDestination;
    private TextureHandle hudWhiteDestination;
    private nint captureGraph;
    private nint captureContext;
    private int captureFrame;
    private int width;
    private int height;
    private nint hudTexture;
    private nint hudWhiteTexture;
    private nint worldTexture;
    private bool frameReady;
    private bool textureExpected;
    private bool requested;
    private bool replaying;
    private bool screenUiRecorded;
    private bool lateHudRecorded;
    private bool reportedLateDraw;
    private bool reportedUiOver;
    private bool reportedTextures;
    private bool failed;
    internal static volatile bool RainEnabled;
    internal static readonly float[] RainData=new float[27];
    private RTHandle depthTarget;
    private nint depthPtr;
    private bool depthReady,depthFailed,depthLogged;
    internal static nint TakeDepth(){
        var owner=Volatile.Read(ref active);
        if(owner==null)return 0;
        lock(owner.textureGate){
            if(!owner.depthReady)return 0;
            owner.depthReady=false;
            if(owner.depthPtr!=0) Marshal.AddRef(owner.depthPtr);
            return owner.depthPtr;
        }
    }
    private void DropDepth(){
        lock(textureGate){
            depthReady=false;
            if(depthPtr!=0)Marshal.Release(depthPtr);
            depthPtr=0;
        }
        if(depthTarget!=null)RTHandles.Release(depthTarget);
        depthTarget=null;
    }
    private void ExportDepth(RenderGraph graph,ContextContainer context,int w,int h){
        lock(textureGate)depthReady=false;
        if(!RainEnabled || depthFailed)return;
        try{
            var data=context.Get<UniversalResourceData>();
            var depth=data.cameraDepthTexture;
            if(!depth.IsValid())depth=data.activeDepthTexture;
            if(!depth.IsValid())return;
            var desc=graph.GetTextureDesc(ref depth);
            if(desc.width<64 || desc.height<64)return;
            if(depthTarget==null || depthTarget.rt.width!=w || depthTarget.rt.height!=h || !depthTarget.rt.IsCreated()){
                DropDepth();
                depthTarget=Allocate(w,h,(GraphicsFormat)GraphicsFormat.R32_SFloat,"Rain depth");
                depthPtr=GetTexture(depthTarget);
            }
            var dst=graph.ImportTexture(depthTarget,new ImportResourceParams());
            UnityEngine.Rendering.RenderGraphModule.Util.RenderGraphUtils.AddBlitPass(graph,depth,dst,new Vector2(1,1),new Vector2(0,0),passName:"Rain depth export");
            lock(textureGate)depthReady=depthPtr!=0;
            if(!depthLogged){depthLogged=true;log.LogInfo($"Rain depth {desc.name} {desc.width}x{desc.height} -> {w}x{h} ptr={depthPtr!=0}");}
        }catch(Exception e){depthFailed=true;log.LogWarning("Rain SSR disabled: "+e.Message);}
    }

    internal NativeHudCapture(ManualLogSource log)
    {
        this.log = log;
        try
        {
            var composite = AccessTools.DeclaredMethod(typeof(ScreenCompositeFeature.CompositePass),
                nameof(ScreenCompositeFeature.CompositePass.RecordRenderGraph), new[] { typeof(RenderGraph), typeof(ContextContainer) });
            var lateHud = AccessTools.DeclaredMethod(typeof(ScreenCompositeFeature.NoPostUiPass),
                nameof(ScreenCompositeFeature.NoPostUiPass.Record),
                new[] { typeof(RenderGraph), typeof(ContextContainer), typeof(TextureHandle), typeof(Rect) });
            var blit = AccessTools.DeclaredMethod(typeof(ScreenCompositeFeature), nameof(ScreenCompositeFeature.AddBlit),
                new[] { typeof(RenderGraph), typeof(Material), typeof(string), typeof(TextureHandle), typeof(TextureHandle),
                    typeof(TextureHandle), typeof(int), typeof(Rect) });
            if (composite == null || lateHud == null || blit == null)
            {
                log.LogWarning("Night Tape Studio could not find the 3.3.12 screen compositor for HUD protection.");
                return;
            }

            hooks = new Harmony("nr.nighttape.studio.hud");
            hooks.Patch(composite, prefix: new HarmonyMethod(typeof(NativeHudCapture), nameof(CompositePrefix)));
            hooks.Patch(lateHud, postfix: new HarmonyMethod(typeof(NativeHudCapture), nameof(LateHudPostfix)));
            hooks.Patch(blit, postfix: new HarmonyMethod(typeof(NativeHudCapture), nameof(BlitPostfix)));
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
        if (requested == value) return;
        requested = value;
        SetFrameState(value);
        if (!value) ReleaseTargets();
    }

    // The refs live for the whole frame, even if Unity replaces its RTHandles.
    internal void AcquireFrameTextures(out nint hud, out nint hudWhite, out nint world, out bool expected)
    {
        lock (textureGate)
        {
            expected = textureExpected;
            hud = frameReady ? hudTexture : 0;
            hudWhite = frameReady ? hudWhiteTexture : 0;
            world = frameReady ? worldTexture : 0;
            // A presentation without a subsequent stock graph must not reuse an
            // earlier frame's HUD when the game renders a menu or a video.
            frameReady = false;
            if (hud != 0) Marshal.AddRef(hud);
            if (hudWhite != 0) Marshal.AddRef(hudWhite);
            if (world != 0) Marshal.AddRef(world);
        }
    }

    private static void CompositePrefix(ScreenCompositeFeature.CompositePass __instance,
        RenderGraph __0, ContextContainer __1) => Volatile.Read(ref active)?.BeginFrame(__instance, __0, __1);

    private static void LateHudPostfix(RenderGraph __0, ContextContainer __1, Rect __3) =>
        Volatile.Read(ref active)?.RecordLateHud(__0, __1, __3);

    private static void BlitPostfix(RenderGraph __0, Material __1, TextureHandle __4, int __6, Rect __7) =>
        Volatile.Read(ref active)?.RecordScreenUi(__0, __1, __4, __6, __7);

    private void BeginFrame(ScreenCompositeFeature.CompositePass compositor, RenderGraph graph, ContextContainer context)
    {
        if ((!requested && !RainEnabled) || failed || SystemInfo.graphicsDeviceType != (GraphicsDeviceType)GraphicsDeviceType.Direct3D11)
            return;

        try
        {
            var ui = ScreenCompositeFeature.UiTexture(context);
            if (!ui.IsValid() && !compositor.NoPostUi)
                return;
            var source = context.Get<UniversalResourceData>()?.activeColorTexture ?? default;
            int screenWidth = compositor.ScreenWidth;
            int screenHeight = compositor.ScreenHeight;
            if (!source.IsValid() || screenWidth < 1 || screenHeight < 1 || !compositor.Material) return;

            // Extra Unity cameras may record another compositor before Present. An
            // incomplete capture must not cancel the main camera's completed pair.
            captureGraph = 0;
            screenUiRecorded = lateHudRecorded = false;

            // Mirror CompositePass's viewport choice. A reduced-size scene is filtered
            // and upscaled by the game's own world-only pass before the HUD is drawn.
            var scene = graph.GetTextureDesc(ref source);
            bool scaled = compositor.Windowed || scene.width < screenWidth || scene.height < screenHeight;
            Rect viewport = scaled || compositor.UiLater ? compositor.Window : default;
            if(!requested){ExportDepth(graph,context,screenWidth,screenHeight);return;}
            EnsureTargets(screenWidth, screenHeight);
            ExportDepth(graph,context,screenWidth,screenHeight);
            var clear = new ImportResourceParams { clearOnFirstUse = true, clearColor = Color.clear };
            var worldDestination = graph.ImportTexture(worldTarget, clear);
            hudDestination = graph.ImportTexture(hudTarget, clear);
            hudWhiteDestination = graph.ImportTexture(hudWhiteTarget, new ImportResourceParams
            {
                clearOnFirstUse = true,
                clearColor = Color.white
            });
            replaying = true;
            ScreenCompositeFeature.AddBlit(graph, compositor.Material, "Night Tape clean world",
                source, default, worldDestination, WorldPass, viewport);
            captureGraph = graph.Pointer;
            captureContext = context.Pointer;
            captureFrame = Time.frameCount;
        }
        catch (Exception ex) { Disable(ex); }
        finally { replaying = false; }
    }

    private void RecordScreenUi(RenderGraph graph, Material material, TextureHandle ui, int pass, Rect viewport)
    {
        if (screenUiRecorded || pass is not (CompositePass or UiOverPass) || !IsCapturing(graph) || !ui.IsValid()) return;
        try
        {
            replaying = true;
            ScreenCompositeFeature.AddBlit(graph, material, "Night Tape screen UI on black",
                default, ui, hudDestination, UiOverPass, viewport);
            ScreenCompositeFeature.AddBlit(graph, material, "Night Tape screen UI on white",
                default, ui, hudWhiteDestination, UiOverPass, viewport);
            screenUiRecorded = true;
            PublishTextures();
            if (!reportedUiOver)
            {
                reportedUiOver = true;
                log.LogInfo("Night Tape Studio replayed the stock screen UI above the isolated world.");
            }
        }
        catch (Exception ex) { Disable(ex); }
        finally { replaying = false; }
    }

    private void RecordLateHud(RenderGraph graph, ContextContainer context, Rect viewport)
    {
        if (lateHudRecorded || !IsCapturing(graph) || captureContext != context.Pointer) return;
        try
        {
            replaying = true;
            ScreenCompositeFeature.NoPostUiPass.Record(graph, context, hudDestination, viewport);
            ScreenCompositeFeature.NoPostUiPass.Record(graph, context, hudWhiteDestination, viewport);
            lateHudRecorded = true;
            PublishTextures();
            if (!reportedLateDraw)
            {
                reportedLateDraw = true;
                log.LogInfo("Night Tape Studio captured the game's late HUD draw.");
            }
        }
        catch (Exception ex) { Disable(ex); }
        finally { replaying = false; }
    }

    private bool IsCapturing(RenderGraph graph) =>
        requested && !failed && !replaying && captureGraph != 0 &&
        captureFrame == Time.frameCount && captureGraph == graph.Pointer;

    private void EnsureTargets(int nextWidth, int nextHeight)
    {
        if (width == nextWidth && height == nextHeight && hudTarget?.rt.IsCreated() == true && hudWhiteTarget?.rt.IsCreated() == true &&
            worldTarget?.rt.IsCreated() == true)
            return;

        ReleaseTargets();
        // Stock UI passes preserve the destination alpha. A black matte carries
        // the HUD's color and the difference from white gives its transmission.
        // Float mattes preserve additive highlights above one during this step.
        var packed = (GraphicsFormat)GraphicsFormat.B10G11R11_UFloatPack32;
        var usage = (GraphicsFormatUsage)(GraphicsFormatUsage.Render | GraphicsFormatUsage.Blend | GraphicsFormatUsage.Sample);
        var matte = SystemInfo.IsFormatSupported(packed, usage) ? packed : (GraphicsFormat)GraphicsFormat.R16G16B16A16_SFloat;
        worldTarget = Allocate(nextWidth, nextHeight, (GraphicsFormat)GraphicsFormat.R8G8B8A8_SRGB, "Night Tape clean world");
        hudTarget = Allocate(nextWidth, nextHeight, matte, "Night Tape HUD on black");
        hudWhiteTarget = Allocate(nextWidth, nextHeight, matte, "Night Tape HUD on white");
        width = nextWidth;
        height = nextHeight;
        log.LogInfo($"Night Tape Studio allocated clean world and HUD mattes at {width}x{height} ({matte}).");
    }

    private static RTHandle Allocate(int width, int height, GraphicsFormat format, string name) =>
        RTHandles.Alloc(width, height, format, filterMode: (FilterMode)FilterMode.Bilinear,
            wrapMode: (TextureWrapMode)TextureWrapMode.Clamp, dimension: (TextureDimension)TextureDimension.Tex2D,
            autoGenerateMips: false, msaaSamples: (MSAASamples)MSAASamples.None, name: name);

    private void PublishTextures()
    {
        if (worldTexture == 0 || hudTexture == 0 || hudWhiteTexture == 0)
        {
            nint world = 0;
            nint hud = 0;
            nint hudWhite = 0;
            try
            {
                world = GetTexture(worldTarget);
                hud = GetTexture(hudTarget);
                hudWhite = GetTexture(hudWhiteTarget);
                if (world == 0 || hud == 0 || hudWhite == 0) return;
                lock (textureGate)
                {
                    worldTexture = world;
                    hudTexture = hud;
                    hudWhiteTexture = hudWhite;
                }
                (world, hud, hudWhite) = (0, 0, 0);
            }
            finally
            {
                if (world != 0) Marshal.Release(world);
                if (hud != 0) Marshal.Release(hud);
                if (hudWhite != 0) Marshal.Release(hudWhite);
            }
        }
        lock (textureGate) frameReady = true;
        if (!reportedTextures)
        {
            reportedTextures = true;
            log.LogInfo("Night Tape Studio published clean world and separate black/white HUD mattes.");
        }
    }

    private static nint GetTexture(RTHandle target)
    {
        nint resource = target.rt.GetNativeTexturePtr();
        if (resource == 0) return 0;
        var interfaceId = Texture2DInterface;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(resource, ref interfaceId, out nint texture));
        return texture;
    }

    private void SetFrameState(bool expected)
    {
        lock (textureGate)
        {
            frameReady = false;
            textureExpected = expected;
        }
    }

    private void ReleaseTargets()
    {
        DropDepth();
        captureGraph = 0;
        nint world;
        nint hud;
        nint hudWhite;
        lock (textureGate)
        {
            (world, hud, hudWhite) = (worldTexture, hudTexture, hudWhiteTexture);
            (worldTexture, hudTexture, hudWhiteTexture) = (0, 0, 0);
            frameReady = false;
        }
        if (world != 0) Marshal.Release(world);
        if (hud != 0) Marshal.Release(hud);
        if (hudWhite != 0) Marshal.Release(hudWhite);
        if (worldTarget != null) RTHandles.Release(worldTarget);
        if (hudTarget != null) RTHandles.Release(hudTarget);
        if (hudWhiteTarget != null) RTHandles.Release(hudWhiteTarget);
        worldTarget = hudTarget = hudWhiteTarget = null;
    }

    private void Disable(Exception ex)
    {
        failed = true;
        // Imported targets still belong to the current graph if a replay fails.
        // Keep their refs until the next toggle or shutdown.
        SetFrameState(true);
        log.LogWarning($"Night Tape Studio stopped capturing the HUD. {ex.GetType().Name}: {ex.Message}");
    }

    public void Dispose()
    {
        requested = false;
        if (ReferenceEquals(Volatile.Read(ref active), this))
            Volatile.Write(ref active, null);
        hooks?.UnpatchSelf();
        hooks = null;
        ReleaseTargets();
    }
}
