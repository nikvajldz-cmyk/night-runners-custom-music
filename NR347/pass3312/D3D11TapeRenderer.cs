using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP.Hook;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

[SupportedOSPlatform("windows6.1")]
internal sealed unsafe class D3D11TapeRenderer : IDisposable
{
    private const string ShaderResource = "NR.NightTape.NightTapeStudio.hlsl";
    private const int PresentSlot = 8;
    private const int Present1Slot = 22;
    private static readonly object HookGate = new();
    private static D3D11TapeRenderer activeRenderer;
    private static INativeDetour presentHook;
    private static INativeDetour present1Hook;
    private static readonly PresentCall PresentCallback = Present;
    private static readonly Present1Call Present1Callback = Present1;

    [ThreadStatic]
    private static bool insidePresent;

    private readonly ManualLogSource log;
    private readonly Func<TapeStackFrame> readSettings;
    private readonly NativeHudCapture hudCapture;
    private readonly object renderGate = new();
    private readonly HashSet<string> hudWaitReasons = new(StringComparer.Ordinal);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private byte[] vertexBytecode = Array.Empty<byte>();
    private byte[] pixelBytecode = Array.Empty<byte>();
    private byte[] hudBytecode = Array.Empty<byte>();
    private byte[] worldBytecode = Array.Empty<byte>();
    private byte[] captureBytecode = Array.Empty<byte>();
    private byte[] assembleBytecode = Array.Empty<byte>();
    private DeviceResources graphics;
    private ID3D11Device* unsupportedDevice;
    private nint lastChain;
    private int lastLoggedStack;
    private bool failed;
    private bool announced;
    private (uint Width, uint Height) announcedHudSize;
    private bool announcedWorldHud;
    private bool announcedGaragePreview;
    private bool announcedMountainPreview;
    private bool warnedFormat;
    private bool disposed;

    internal D3D11TapeRenderer(ManualLogSource log, Func<TapeStackFrame> read, NativeHudCapture hudCapture = null)
    {
        this.log = log;
        readSettings = read;
        this.hudCapture = hudCapture;
    }

    internal bool Install()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
        {
            log.LogWarning("Night Tape Studio needs a 64-bit Windows D3D11 game.");
            return false;
        }

        try
        {
            lock (HookGate)
            {
                if (disposed)
                    return false;
                if (activeRenderer == this)
                    return true;
                if (activeRenderer != null)
                    throw new InvalidOperationException("Another Night Tape renderer is active.");

                using Stream source = typeof(D3D11TapeRenderer).Assembly.GetManifestResourceStream(ShaderResource)
                    ?? throw new InvalidOperationException($"Missing embedded resource {ShaderResource}.");
                using var shader = new MemoryStream();
                source.CopyTo(shader);
                byte[] shaderSource = shader.ToArray();
                vertexBytecode = Compile(shaderSource, "VSMain", "vs_5_0");
                pixelBytecode = Compile(shaderSource, "PSMain", "ps_5_0");
                hudBytecode = Compile(shaderSource, "PSCompositeHud", "ps_5_0");
                worldBytecode = Compile(shaderSource, "PSCopyCleanWorld", "ps_5_0");
                captureBytecode = Compile(shaderSource, "PSCaptureCamcorder", "ps_5_0");
                assembleBytecode = Compile(shaderSource, "PSAssembleCamcorder", "ps_5_0");

                if (presentHook == null)
                    InstallHooks();

                Volatile.Write(ref activeRenderer, this);
                return true;
            }
        }
        catch (Exception ex)
        {
            log.LogWarning($"Night Tape Studio could not start its D3D11 renderer. {ex.Message}");
            return false;
        }
    }

    public void Dispose()
    {
        lock (HookGate)
        {
            lock (renderGate)
            {
                disposed = true;
                if (activeRenderer == this)
                    Volatile.Write(ref activeRenderer, null);
                graphics?.Dispose();
                graphics = null;
                Release(ref unsupportedDevice);
            }
        }
        // Keep the process-wide trampolines alive. Unity can still be in Present on
        // its render thread when BepInEx unloads the plugin on the main thread.
    }

    private void InstallHooks()
    {
        nint hwnd = CreateWindowEx(0, "STATIC", "Night Tape probe", 0x80000000,
            0, 0, 2, 2, 0, 0, 0, 0);
        if (hwnd == 0)
            throw new InvalidOperationException($"Could not create a hidden DXGI probe window ({Marshal.GetLastWin32Error()}).");

        IDXGISwapChain* swap = null;
        IDXGISwapChain1* swap1 = null;
        try
        {
            var desc = new DXGI_SWAP_CHAIN_DESC
            {
                BufferDesc = new DXGI_MODE_DESC
                {
                    Width = 2,
                    Height = 2,
                    Format = DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM
                },
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
                BufferUsage = DXGI.DXGI_USAGE_RENDER_TARGET_OUTPUT,
                BufferCount = 1,
                OutputWindow = (HWND)hwnd,
                Windowed = true,
                SwapEffect = DXGI_SWAP_EFFECT.DXGI_SWAP_EFFECT_DISCARD
            };

            HRESULT status = CreateProbeSwapChain(D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, &desc, &swap);
            if (status.FAILED)
            {
                Release(ref swap);
                status = CreateProbeSwapChain(D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP, &desc, &swap);
            }
            Check(status, "Creating the hidden D3D11 probe swap chain");

            nint presentAddress = (nint)swap->lpVtbl[PresentSlot];
            presentHook = INativeDetour.Create(presentAddress, PresentCallback);
            presentHook.Apply();

            Guid swap1Id = IID.IID_IDXGISwapChain1;
            if (!swap->QueryInterface(&swap1Id, (void**)&swap1).FAILED)
            {
                nint present1Address = (nint)swap1->lpVtbl[Present1Slot];
                if (present1Address != presentAddress)
                {
                    try
                    {
                        INativeDetour candidate = INativeDetour.Create(present1Address, Present1Callback);
                        if (candidate.OriginalMethodPtr == presentHook.OriginalMethodPtr)
                        {
                            candidate.Dispose();
                        }
                        else
                        {
                            present1Hook = candidate;
                            candidate.Apply();
                        }
                    }
                    catch (Exception ex)
                    {
                        log.LogWarning($"DXGI Present1 is unavailable. The ordinary Present hook remains active. {ex.Message}");
                    }
                }
            }
        }
        finally
        {
            Release(ref swap1);
            Release(ref swap);
            DestroyWindow(hwnd);
        }
    }

    private static HRESULT CreateProbeSwapChain(D3D_DRIVER_TYPE driver, DXGI_SWAP_CHAIN_DESC* desc, IDXGISwapChain** swap)
    {
        return DirectX.D3D11CreateDeviceAndSwapChain(null, driver, default, 0, null, 0,
            (uint)D3D11.D3D11_SDK_VERSION, desc, swap, null, null, null);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PresentCall(IDXGISwapChain* chain, uint interval, uint flags);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Present1Call(IDXGISwapChain1* chain, uint interval, uint flags, DXGI_PRESENT_PARAMETERS* parameters);

    private static int Present(IDXGISwapChain* chain, uint interval, uint flags)
    {
        var originalPresent = (delegate* unmanaged[Stdcall]<IDXGISwapChain*, uint, uint, int>)presentHook.TrampolinePtr;
        if (insidePresent)
            return originalPresent(chain, interval, flags);

        insidePresent = true;
        try
        {
            if ((flags & DXGI.DXGI_PRESENT_TEST) == 0)
                Volatile.Read(ref activeRenderer)?.Render(chain);
            return originalPresent(chain, interval, flags);
        }
        finally
        {
            insidePresent = false;
        }
    }

    private static int Present1(IDXGISwapChain1* chain, uint interval, uint flags, DXGI_PRESENT_PARAMETERS* parameters)
    {
        var originalPresent1 = (delegate* unmanaged[Stdcall]<IDXGISwapChain1*, uint, uint, DXGI_PRESENT_PARAMETERS*, int>)present1Hook.TrampolinePtr;
        if (insidePresent)
            return originalPresent1(chain, interval, flags, parameters);

        insidePresent = true;
        try
        {
            if ((flags & DXGI.DXGI_PRESENT_TEST) == 0 &&
                (parameters == null || (parameters->DirtyRectsCount == 0 && parameters->pScrollRect == null)))
            {
                Volatile.Read(ref activeRenderer)?.Render((IDXGISwapChain*)chain);
            }
            return originalPresent1(chain, interval, flags, parameters);
        }
        finally
        {
            insidePresent = false;
        }
    }

    private void Render(IDXGISwapChain* chain)
    {
        lock (renderGate)
        {
            if (disposed || failed)
                return;

            try
            {
                TapeStackFrame settings = readSettings();
                if (!settings.Enabled)
                {
                    graphics?.ForgetHistory();
                    lastLoggedStack = 0;
                    return;
                }

                DXGI_SWAP_CHAIN_DESC chainDesc;
                if (chain->GetDesc(&chainDesc).FAILED || !IsUnityWindow(chainDesc.OutputWindow))
                    return;

                RenderBackbuffer(chain, settings);
            }
            catch (Exception ex)
            {
                failed = true;
                graphics?.Dispose();
                graphics = null;
                log.LogWarning($"Night Tape Studio disabled its renderer after a D3D11 error. {ex.Message}");
            }
        }
    }

    private void RenderBackbuffer(IDXGISwapChain* chain, TapeStackFrame settings)
    {
        ID3D11Device* device = null;
        ID3D11Texture2D* backbuffer = null;
        ID3D11Texture2D* hudBlack = null;
        ID3D11Texture2D* hudWhite = null;
        ID3D11Texture2D* cleanWorld = null;
        ID3D11RenderTargetView* target = null;
        try
        {
            Guid deviceId = IID.IID_ID3D11Device;
            if (chain->GetDevice(&deviceId, (void**)&device).FAILED || device == unsupportedDevice)
                return;

            Guid textureId = IID.IID_ID3D11Texture2D;
            if (chain->GetBuffer(0, &textureId, (void**)&backbuffer).FAILED)
                return;

            D3D11_TEXTURE2D_DESC desc;
            backbuffer->GetDesc(&desc);
            if (desc.Width < 64 || desc.Height < 64)
                return;
            if (!IsSupportedBackbuffer(desc))
            {
                graphics?.ForgetHistory();
                if (!warnedFormat)
                {
                    warnedFormat = true;
                    log.LogWarning($"Night Tape Studio skipped unsupported D3D11 backbuffer {desc.Format}, {desc.SampleDesc.Count} samples.");
                }
                return;
            }

            if (graphics == null || graphics.Device != device)
            {
                graphics?.Dispose();
                graphics = null;
                Release(ref unsupportedDevice);
                if (!DeviceResources.TryCreate(device, vertexBytecode, pixelBytecode, out graphics,
                    hudBytecode, captureBytecode, assembleBytecode, worldBytecode))
                {
                    device->AddRef();
                    unsupportedDevice = device;
                    log.LogWarning("Night Tape Studio needs a shader-model-5 D3D11 device with context-state support.");
                    return;
                }
            }

            DeviceResources current = graphics;
            if (lastChain != (nint)chain)
            {
                lastChain = (nint)chain;
                current.ForgetHistory();
            }
            var layers = settings.Layers;
            // Encode the ordered list of active effect IDs. A changed input stack
            // invalidates the history of the effects using earlier layers as input.
            int stack = 0;
            foreach (TapeFrameSettings layer in layers)
                stack = (stack << 4) | ((int)layer.Effect + 1);
            float elapsed = (float)clock.Elapsed.TotalSeconds;
            if (settings.PreviewBounds.HasArea)
            {
                if (current.DrawGaragePreview(backbuffer, desc, settings.PreviewBounds, layers, stack, elapsed))
                {
                    if(!announcedMountainPreview && layers.Length==1 && layers[0].Effect==TapeFrameSettings.MountainPass){
                        announcedMountainPreview=true;
                        log.LogInfo("Mountain Pass garage color pass rendered on D3D11.");
                    }
                    if (!announcedGaragePreview)
                        log.LogInfo("Night Tape Studio rendered the garage preview on D3D11.");
                    announcedGaragePreview = true;
                }
                return;
            }
            current.Resize(desc);
            if (device->CreateRenderTargetView((ID3D11Resource*)backbuffer, null, &target).FAILED)
                return;

            bool hudExpected = settings.ProtectHud;
            if (settings.ProtectHud && hudCapture != null)
            {
                hudCapture.AcquireFrameTextures(out nint blackTexture, out nint whiteTexture, out nint worldTexture, out hudExpected);
                hudBlack = (ID3D11Texture2D*)blackTexture;
                hudWhite = (ID3D11Texture2D*)whiteTexture;
                cleanWorld = (ID3D11Texture2D*)worldTexture;
            }
            if (!current.Draw(backbuffer, target, layers, stack, elapsed,
                hudBlack, settings.ProtectHud ? settings.GearBounds : default, hudExpected,
                settings.ProtectHud ? settings.WorldHudQuad : default, cleanWorld, hudWhite))
            {
                string reason = current.HudCaptureFailure ?? "Waiting for the game's separate world and HUD textures.";
                if (hudWaitReasons.Add(reason))
                    log.LogWarning($"Night Tape Studio left a frame unchanged to protect the HUD. {reason}");
                return;
            }
            if (current.HasCapturedHud && announcedHudSize != (desc.Width, desc.Height))
            {
                announcedHudSize = (desc.Width, desc.Height);
                log.LogInfo($"Night Tape Studio is compositing the stock HUD over the filtered world at {desc.Width}x{desc.Height}.");
            }
            if (!announcedWorldHud && settings.ProtectHud && settings.WorldHudQuad.IsValid)
            {
                announcedWorldHud = true;
                log.LogInfo("Night Tape Studio is restoring the meet-spot racer card after the effects.");
            }
            if (stack != lastLoggedStack)
            {
                lastLoggedStack = stack;
                var names = Array.ConvertAll(layers, layer => layer.Effect==TapeFrameSettings.MountainPass?"Mountain Pass":layer.Effect==TapeFrameSettings.WeatherPass?"Weather":layer.Effect.ToString());
                log.LogInfo($"Night Tape Studio rendering {layers.Length} effect layer(s) in order: {string.Join(", ", names)}.");
            }
            if (!announced)
            {
                announced = true;
                log.LogInfo($"Night Tape Studio rendered its first D3D11 frame at {desc.Width}x{desc.Height} ({desc.Format}).");
            }
        }
        finally
        {
            // Neither the texture nor the RTV may outlive this Present. Unity is
            // free to resize or recreate the swap chain at its next opportunity.
            Release(ref target);
            Release(ref cleanWorld);
            Release(ref hudWhite);
            Release(ref hudBlack);
            Release(ref backbuffer);
            Release(ref device);
        }
    }

    private static bool IsSupportedBackbuffer(D3D11_TEXTURE2D_DESC desc)
    {
        if (desc.SampleDesc.Count != 1 || desc.MipLevels != 1 || desc.ArraySize != 1)
            return false;

        return desc.Format is DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM
            or DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB
            or DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM
            or DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB
            or DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM
            or DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM_SRGB;
    }

    private static bool IsUnityWindow(HWND window)
    {
        nint hwnd = window;
        if (hwnd == 0)
            return false;

        GetWindowThreadProcessId(hwnd, out uint processId);
        if (processId != (uint)Environment.ProcessId)
            return false;

        Span<char> name = stackalloc char[48];
        fixed (char* buffer = name)
        {
            int length = GetClassName(hwnd, buffer, name.Length);
            return length > 0 && name[..length].SequenceEqual("UnityWndClass");
        }
    }

    private static byte[] Compile(byte[] source, string entry, string profile)
    {
        ID3DBlob* code = null;
        ID3DBlob* errors = null;
        byte[] entryBytes = Encoding.ASCII.GetBytes(entry + "\0");
        byte[] profileBytes = Encoding.ASCII.GetBytes(profile + "\0");
        try
        {
            fixed (byte* text = source)
            fixed (byte* method = entryBytes)
            fixed (byte* target = profileBytes)
            {
                HRESULT status = DirectX.D3DCompile(text, (nuint)source.Length, null, null, null,
                    (sbyte*)method, (sbyte*)target, 1u << 15, 0, &code, &errors);
                if (status.FAILED)
                {
                    string details = errors == null
                        ? $"HRESULT 0x{status.Value:X8}"
                        : (Marshal.PtrToStringAnsi((nint)errors->GetBufferPointer()) ?? "").Trim();
                    throw new InvalidOperationException($"{entry} ({profile}) failed to compile. {details}");
                }
            }
            return new ReadOnlySpan<byte>(code->GetBufferPointer(), checked((int)code->GetBufferSize())).ToArray();
        }
        finally
        {
            Release(ref errors);
            Release(ref code);
        }
    }

    private static void Check(HRESULT status, string operation)
    {
        if (status.FAILED)
            throw new InvalidOperationException($"{operation} failed (0x{status.Value:X8}).");
    }

    private static void Release<T>(ref T* value) where T : unmanaged
    {
        if (value == null)
            return;

        ((IUnknown*)value)->Release();
        value = null;
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateWindowEx(uint extendedStyle, string className, string windowName,
        uint style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint parameters);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", ExactSpelling = true)]
    private static extern int GetClassName(nint window, char* name, int capacity);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    private sealed class DeviceResources : IDisposable
    {
        private ID3D11Device* device;
        private ID3D11DeviceContext1* context;
        private ID3DDeviceContextState* privateState;
        private ID3D11VertexShader* vertexShader;
        private ID3D11PixelShader* pixelShader;
        private ID3D11PixelShader* hudShader;
        private ID3D11PixelShader* worldShader;
        private ID3D11PixelShader* captureShader;
        private ID3D11PixelShader* assembleShader;
        private ID3D11ShaderResourceView* hudBlackView;
        private ID3D11ShaderResourceView* hudWhiteView;
        private ID3D11ShaderResourceView* worldView;
        private ID3D11ShaderResourceView* rainView;
        private nint rainTexture;
        private void BindRain(Span<float> constants,ID3D11ShaderResourceView** views){
            var data=NativeHudCapture.RainData;
            lock(data){
                data.AsSpan(0,7).CopyTo(constants[10..]);
                data.AsSpan(7,4).CopyTo(constants[32..]);
                data.AsSpan(11,16).CopyTo(constants[44..]);
                data.AsSpan(27,4).CopyTo(constants[36..]);
                data.AsSpan(31,24).CopyTo(constants[60..]);
            }
            nint ptr=NativeHudCapture.TakeDepth();
            try{
                if(ptr!=rainTexture){
                    Release(ref rainView);
                    rainTexture=ptr;
                    if(ptr!=0){
                        var texture=(ID3D11Texture2D*)ptr;
                        D3D11_TEXTURE2D_DESC desc;
                        texture->GetDesc(&desc);
                        if(desc.Width==width && desc.Height==height && desc.SampleDesc.Count==1){
                            var view=new D3D11_SHADER_RESOURCE_VIEW_DESC{Format=DXGI_FORMAT.DXGI_FORMAT_R32_FLOAT,ViewDimension=D3D_SRV_DIMENSION.D3D_SRV_DIMENSION_TEXTURE2D};
                            view.Texture2D.MipLevels=1;
                            ID3D11ShaderResourceView* srv=null;
                            if(!device->CreateShaderResourceView((ID3D11Resource*)texture,&view,&srv).FAILED)rainView=srv;
                        }
                    }
                }
#if NIGHT_TAPE_LAB
                if(rainView!=null)NativeLayerOrientationProbe.Depth(device,context,(ID3D11Texture2D*)ptr,constants);
#endif
                views[2]=rainView;
                constants[40]=rainView==null?0:1;
                if(rainView==null)constants[10]=0;
            }finally{if(ptr!=0)Marshal.Release(ptr);}
        }
        private nint hudBlackTexture;
        private nint hudWhiteTexture;
        private nint worldTexture;
        private bool worldViewDecodesSrgb;
        private bool usingCleanWorld;
        private ID3D11SamplerState* sampler;
        private ID3D11RasterizerState* rasterizer;
        private ID3D11Buffer* constants;
        private readonly FrameCopy transientInput = new();
        private readonly FrameCopy originalInput = new();
        private readonly FrameCopy filteredOutput = new();
        private readonly FrameCopy garagePreview = new();
        private readonly FrameCopy cameraSignal = new();
        private readonly FrameCopy[] fields = { new(), new() };
        private readonly LayerHistory[] histories = new LayerHistory[Enum.GetValues<TapeEffect>().Length];
        private D3D11_TEXTURE2D_DESC copyDescription;
        private D3D11_TEXTURE2D_DESC cameraDescription;
        private D3D11_TEXTURE2D_DESC fieldDescription;
        private uint width;
        private uint height;
        private DXGI_FORMAT format;
        private int currentStack;
        private D3D11_BOX previewSource;
        private int nextField;
        private bool haveField;
        private float previousFrameSeconds = -1;

        internal ID3D11Device* Device => device;
        internal bool HasCapturedHud => hudBlackView != null && hudWhiteView != null && worldView != null;
        internal string HudCaptureFailure { get; private set; }

        internal static bool TryCreate(ID3D11Device* device, byte[] vertex, byte[] pixel,
            out DeviceResources resources, byte[] hud, byte[] capture, byte[] assemble, byte[] world)
        {
            resources = null;
            ID3D11Device1* device1 = null;
            ID3D11DeviceContext* immediate = null;
            ID3D11DeviceContext1* context = null;
            ID3DDeviceContextState* state = null;
            try
            {
                D3D_FEATURE_LEVEL level = device->GetFeatureLevel();
                if (level < D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_0)
                    return false;
                Guid device1Id = IID.IID_ID3D11Device1;
                if (device->QueryInterface(&device1Id, (void**)&device1).FAILED)
                    return false;

                device->GetImmediateContext(&immediate);
                Guid contextId = IID.IID_ID3D11DeviceContext1;
                if (immediate == null || immediate->QueryInterface(&contextId, (void**)&context).FAILED)
                    return false;

                Guid emulated = IID.IID_ID3D11Device;
                uint flags = device->GetCreationFlags() & (uint)D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_SINGLETHREADED;
                if (device1->CreateDeviceContextState(flags, &level, 1, (uint)D3D11.D3D11_SDK_VERSION,
                    &emulated, null, &state).FAILED)
                {
                    return false;
                }

                var created = new DeviceResources();
                device->AddRef();
                created.device = device;
                created.context = context;
                created.privateState = state;
                context = null;
                state = null;
                try
                {
                    created.CreatePipeline(vertex, pixel, hud, capture, assemble, world);
                    resources = created;
                    return true;
                }
                catch
                {
                    created.Dispose();
                    throw;
                }
            }
            finally
            {
                Release(ref state);
                Release(ref context);
                Release(ref immediate);
                Release(ref device1);
            }
        }

        private void CreatePipeline(byte[] vertex, byte[] pixel, byte[] hud, byte[] capture, byte[] assemble, byte[] world)
        {
            fixed (byte* data = vertex)
            fixed (ID3D11VertexShader** output = &vertexShader)
                Check(device->CreateVertexShader(data, (nuint)vertex.Length, null, output), "Creating the tape vertex shader");

            fixed (byte* data = pixel)
            fixed (ID3D11PixelShader** output = &pixelShader)
                Check(device->CreatePixelShader(data, (nuint)pixel.Length, null, output), "Creating the tape pixel shader");

            fixed (byte* data = hud)
            fixed (ID3D11PixelShader** output = &hudShader)
                Check(device->CreatePixelShader(data, (nuint)hud.Length, null, output), "Creating the HUD composition shader");

            fixed (byte* data = world)
            fixed (ID3D11PixelShader** output = &worldShader)
                Check(device->CreatePixelShader(data, (nuint)world.Length, null, output), "Creating the clean world input shader");

            fixed (byte* data = capture)
            fixed (ID3D11PixelShader** output = &captureShader)
                Check(device->CreatePixelShader(data, (nuint)capture.Length, null, output), "Creating the SD capture shader");

            fixed (byte* data = assemble)
            fixed (ID3D11PixelShader** output = &assembleShader)
                Check(device->CreatePixelShader(data, (nuint)assemble.Length, null, output), "Creating the field assembly shader");

            var samplerDesc = new D3D11_SAMPLER_DESC
            {
                Filter = D3D11_FILTER.D3D11_FILTER_MIN_MAG_MIP_LINEAR,
                AddressU = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressV = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressW = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
                MaxAnisotropy = 1,
                ComparisonFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_NEVER,
                MaxLOD = float.MaxValue
            };
            fixed (ID3D11SamplerState** output = &sampler)
                Check(device->CreateSamplerState(&samplerDesc, output), "Creating the tape sampler");

            var rasterizerDesc = new D3D11_RASTERIZER_DESC
            {
                FillMode = D3D11_FILL_MODE.D3D11_FILL_SOLID,
                CullMode = D3D11_CULL_MODE.D3D11_CULL_NONE,
                DepthClipEnable = true
            };
            fixed (ID3D11RasterizerState** output = &rasterizer)
                Check(device->CreateRasterizerState(&rasterizerDesc, output), "Creating the tape rasterizer");

            var constantDesc = new D3D11_BUFFER_DESC
            {
                ByteWidth = TapeFrameSettings.ConstantCount * sizeof(float),
                Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
                BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_CONSTANT_BUFFER
            };
            fixed (ID3D11Buffer** output = &constants)
                Check(device->CreateBuffer(&constantDesc, null, output), "Creating the tape constants buffer");
        }

        internal void Resize(D3D11_TEXTURE2D_DESC target)
        {
            if (width == target.Width && height == target.Height && format == target.Format)
                return;

            DisposeFrameCopies();

            copyDescription = new D3D11_TEXTURE2D_DESC
            {
                Width = target.Width,
                Height = target.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = target.Format,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
                Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
                BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE
            };
            width = target.Width;
            height = target.Height;
            format = target.Format;
            cameraDescription = copyDescription;
            cameraDescription.Height = Math.Min(height, 480);
            cameraDescription.Width = Math.Max(1, (width * cameraDescription.Height + height / 2) / height);
            cameraDescription.Format = DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT;
            cameraDescription.BindFlags |= (uint)D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET;
            fieldDescription = cameraDescription;
            fieldDescription.Format = DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT;
        }

        internal void ForgetHistory()
        {
            if (currentStack == 0)
                return;

            foreach (LayerHistory history in histories)
                history?.Reset();
            haveField = false;
            previousFrameSeconds = -1;
            currentStack = 0;
        }

        internal bool DrawGaragePreview(ID3D11Texture2D* backbuffer, D3D11_TEXTURE2D_DESC target,
            TapePanelBounds bounds, ReadOnlySpan<TapeFrameSettings> layers, int stack, float elapsed)
        {
            var source = new D3D11_BOX
            {
                left = PixelEdge(bounds.Left, target.Width),
                top = PixelEdge(bounds.Top, target.Height),
                right = PixelEdge(bounds.Right, target.Width),
                bottom = PixelEdge(bounds.Bottom, target.Height),
                back = 1
            };
            if (source.right <= source.left || source.bottom <= source.top) return false;

            target.Width = source.right - source.left;
            target.Height = source.bottom - source.top;
            Resize(target);
            if (previewSource.left != source.left || previewSource.top != source.top)
                ForgetHistory();
            previewSource = source;
            var description = copyDescription;
            description.BindFlags |= (uint)D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET;
            garagePreview.EnsureCreated(device, description);

            // Filter only the selected preview pixels. The game UI and the
            // editor outside this rectangle stay on the original backbuffer.
            var input = (ID3D11Resource*)backbuffer;
            var region = (ID3D11Resource*)garagePreview.Texture;
            context->CopySubresourceRegion(region, 0, 0, 0, 0, input, 0, &source);
            if (!Draw(garagePreview.Texture, garagePreview.Target, layers, stack, elapsed)) return false;
            context->CopySubresourceRegion(input, 0, source.left, source.top, 0, region, 0, null);
            return true;
        }

        private static uint PixelEdge(float fraction, uint size) => (uint)MathF.Round(Math.Clamp(fraction, 0f, 1f) * size);

        internal bool Draw(ID3D11Texture2D* backbuffer, ID3D11RenderTargetView* target,
            ReadOnlySpan<TapeFrameSettings> layers, int stack, float elapsed,
            ID3D11Texture2D* hudBlack = null, TapePanelBounds gear = default, bool hudExpected = false,
            TapeHudQuad worldHud = default, ID3D11Texture2D* cleanWorld = null, ID3D11Texture2D* hudWhite = null)
        {
            UpdateCaptureViews(hudBlack, hudWhite, cleanWorld);
            bool useCleanWorld = HasCapturedHud;
            if (hudExpected && !useCleanWorld)
            {
                ForgetHistory();
                return false;
            }

            if (currentStack != stack || usingCleanWorld != useCleanWorld)
            {
                ForgetHistory();
                currentStack = stack;
                usingCleanWorld = useCleanWorld;
            }

            ID3DDeviceContextState* gameState = null;
            context->SwapDeviceContextState(privateState, &gameState);
            try
            {
#if NIGHT_TAPE_LAB
                string probe = useCleanWorld ? NativeLayerOrientationProbe.Begin(device, context,
                    backbuffer, cleanWorld, hudBlack, hudWhite) : null;
#endif
                TapePanelBounds studioPanel = useCleanWorld ? layers[0].PanelBounds : default;
                bool restoreRaw = worldHud.IsValid || HasArea(gear) || HasArea(studioPanel);
                bool compositeHud = useCleanWorld || restoreRaw;
                if (restoreRaw)
                {
                    originalInput.EnsureCreated(device, copyDescription);
                    context->CopyResource((ID3D11Resource*)originalInput.Texture, (ID3D11Resource*)backbuffer);
                }

                var viewport = new D3D11_VIEWPORT { Width = width, Height = height, MaxDepth = 1f };
                float frameTime = previousFrameSeconds >= 0 ? elapsed - previousFrameSeconds : 1;
                previousFrameSeconds = elapsed;
                ID3D11Buffer* buffer = constants;
                ID3D11SamplerState* linearClamp = sampler;
                context->RSSetState(rasterizer);
                context->RSSetViewports(1, &viewport);
                context->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
                context->VSSetShader(vertexShader, null, 0);
                context->PSSetSamplers(0, 1, &linearClamp);
                context->PSSetConstantBuffers(0, 1, &buffer);

                Span<float> shaderSettings = stackalloc float[TapeFrameSettings.ConstantCount];
                const uint inputs = 6;
                ID3D11ShaderResourceView** views = stackalloc ID3D11ShaderResourceView*[(int)inputs];
                for (int i = 0; i < inputs; i++) views[i] = null;
                if (compositeHud)
                {
                    var filteredDescription = copyDescription;
                    filteredDescription.BindFlags |= (uint)D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET;
                    filteredOutput.EnsureCreated(device, filteredDescription);
                }

                if (useCleanWorld)
                    CopyCleanWorld(target, shaderSettings);

                for (int index = 0; index < layers.Length; index++)
                {
                    TapeFrameSettings layer = layers[index];
                    GetLayerInputs(layer.Effect, out FrameCopy current, out FrameCopy previous);
                    context->CopyResource((ID3D11Resource*)current.Texture, (ID3D11Resource*)backbuffer);

                    layer.WriteShaderConstants(elapsed, (int)width, (int)height, shaderSettings);
                    shaderSettings[3] = frameTime;
                    if(layer.Effect==TapeFrameSettings.WeatherPass && shaderSettings[5]==0)BindRain(shaderSettings,views);
                    fixed (float* data = shaderSettings)
                        context->UpdateSubresource((ID3D11Resource*)constants, 0, null, data, 0, 0);

                    views[0] = current.View;
                    views[1] = previous.View;
                    if (layer.Effect == TapeEffect.Camcorder)
                    {
                        CaptureCamcorder(views);
                        context->RSSetViewports(1, &viewport);
                    }
                    context->PSSetShader(pixelShader, null, 0);
                    context->PSSetShaderResources(0, inputs, views);
                    var layerTarget = compositeHud && index == layers.Length - 1 ? filteredOutput.Target : target;
                    context->OMSetRenderTargets(1, &layerTarget, null);
                    context->Draw(3, 0);

                    // Both resources can be used for copies in the next layer.
                    context->OMSetRenderTargets(0, null, null);
                    for (int i = 0; i < inputs; i++) views[i] = null;
                    context->PSSetShaderResources(0, inputs, views);
                }
                if (compositeHud)
                    CompositeHud(target, shaderSettings, useCleanWorld, restoreRaw, gear, worldHud, studioPanel);
#if NIGHT_TAPE_LAB
                if(layers[0].Effect==TapeFrameSettings.WeatherPass)NativeLayerOrientationProbe.RecordClimate(device,context,backbuffer);
                if (probe != null) NativeLayerOrientationProbe.Finish(probe, device, context, backbuffer);
#endif
            }
            finally
            {
                // Clear only the private pipeline. Otherwise its saved state can
                // keep the RTV alive across Unity's next ResizeBuffers call.
                context->ClearState();
                context->SwapDeviceContextState(gameState, null);
                Release(ref gameState);
            }
            return true;
        }

        private void CaptureCamcorder(ID3D11ShaderResourceView** views)
        {
            cameraSignal.EnsureCreated(device, cameraDescription);
            FrameCopy currentField = fields[nextField];
            currentField.EnsureCreated(device, fieldDescription);
            FrameCopy previousField = haveField ? fields[1 - nextField] : null;
            var viewport = new D3D11_VIEWPORT
            {
                Width = cameraDescription.Width, Height = cameraDescription.Height, MaxDepth = 1f
            };
            context->RSSetViewports(1, &viewport);
            context->PSSetShader(captureShader, null, 0);
            context->PSSetShaderResources(0, 1, views);
            var target = cameraSignal.Target;
            context->OMSetRenderTargets(1, &target, null);
            context->Draw(3, 0);
            context->OMSetRenderTargets(0, null, null);

            context->PSSetShader(assembleShader, null, 0);
            views[3] = cameraSignal.View;
            views[5] = previousField == null ? null : previousField.View;
            context->PSSetShaderResources(3, 3, &views[3]);
            target = currentField.Target;
            context->OMSetRenderTargets(1, &target, null);
            context->Draw(3, 0);
            context->OMSetRenderTargets(0, null, null);

            views[4] = currentField.View;
            haveField = true;
            nextField = 1 - nextField;
        }

        private static bool HasArea(TapePanelBounds bounds) => bounds.Right > bounds.Left && bounds.Bottom > bounds.Top;

        private static bool IsSrgb(DXGI_FORMAT value) => value is DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB
            or DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB or DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM_SRGB;

        private void UpdateCaptureViews(ID3D11Texture2D* hudBlack, ID3D11Texture2D* hudWhite, ID3D11Texture2D* world)
        {
            if ((nint)hudBlack == hudBlackTexture && (nint)hudWhite == hudWhiteTexture && (nint)world == worldTexture)
                return;

            Release(ref hudBlackView);
            Release(ref hudWhiteView);
            Release(ref worldView);
            hudBlackTexture = (nint)hudBlack;
            hudWhiteTexture = (nint)hudWhite;
            worldTexture = (nint)world;
            HudCaptureFailure = null;
            if (hudBlack == null || hudWhite == null || world == null)
                return;

            hudBlackView = CreateCaptureView(hudBlack, "HUD black matte", out _);
            if (hudBlackView != null)
                hudWhiteView = CreateCaptureView(hudWhite, "HUD white matte", out _);
            if (hudWhiteView != null)
                worldView = CreateCaptureView(world, "Clean world", out worldViewDecodesSrgb);
        }

        private ID3D11ShaderResourceView* CreateCaptureView(ID3D11Texture2D* texture, string label, out bool decodesSrgb)
        {
            decodesSrgb = false;
            D3D11_TEXTURE2D_DESC resource;
            texture->GetDesc(&resource);
            if (resource.Width != width || resource.Height != height || resource.SampleDesc.Count != 1 || resource.ArraySize != 1)
            {
                HudCaptureFailure = $"{label} texture {resource.Width}x{resource.Height} does not match output {width}x{height}.";
                return null;
            }

            // Unity can allocate a format family shared by linear and sRGB views.
            // D3D11 cannot infer a shader view for a typeless resource.
            var view = new D3D11_SHADER_RESOURCE_VIEW_DESC
            {
                Format = resource.Format switch
                {
                    DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_TYPELESS => DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM,
                    DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_TYPELESS => DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                    DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_TYPELESS => DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM,
                    DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_TYPELESS => DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT,
                    _ => resource.Format,
                },
                ViewDimension = D3D_SRV_DIMENSION.D3D_SRV_DIMENSION_TEXTURE2D
            };
            view.Texture2D.MipLevels = 1;
            ID3D11ShaderResourceView* output = null;
            HRESULT result = device->CreateShaderResourceView((ID3D11Resource*)texture, &view, &output);
            if (result.FAILED)
                HudCaptureFailure = $"{label} texture view creation failed for {resource.Width}x{resource.Height} {resource.Format} as {view.Format} (0x{(uint)result.Value:X8}).";
            decodesSrgb = IsSrgb(view.Format);
            return output;
        }

        private void CopyCleanWorld(ID3D11RenderTargetView* target, Span<float> shaderSettings)
        {
            shaderSettings.Clear();
            shaderSettings[1] = height;
            shaderSettings[4] = IsSrgb(format) ? 1 : 0;
            shaderSettings[5] = worldViewDecodesSrgb ? 1 : 0;
            fixed (float* data = shaderSettings)
                context->UpdateSubresource((ID3D11Resource*)constants, 0, null, data, 0, 0);

            ID3D11ShaderResourceView* source = worldView;
            context->PSSetShaderResources(0, 1, &source);
            context->PSSetShader(worldShader, null, 0);
            context->OMSetRenderTargets(1, &target, null);
            context->Draw(3, 0);
            context->OMSetRenderTargets(0, null, null);
            source = null;
            context->PSSetShaderResources(0, 1, &source);
        }

        private void CompositeHud(ID3D11RenderTargetView* target, Span<float> shaderSettings, bool useCleanWorld,
            bool restoreRaw, TapePanelBounds gear, TapeHudQuad worldHud, TapePanelBounds studioPanel)
        {
            shaderSettings.Clear();
            shaderSettings[0] = width;
            shaderSettings[1] = height;
            shaderSettings[3] = useCleanWorld ? 1 : 0;
            shaderSettings[4] = IsSrgb(format) ? 1 : 0;
            shaderSettings[24] = gear.Left;
            shaderSettings[25] = gear.Top;
            shaderSettings[26] = gear.Right;
            shaderSettings[27] = gear.Bottom;
            if (worldHud.IsValid)
            {
                shaderSettings[31] = 1;
                shaderSettings[32] = worldHud.BottomLeft.X;
                shaderSettings[33] = worldHud.BottomLeft.Y;
                shaderSettings[34] = worldHud.TopLeft.X;
                shaderSettings[35] = worldHud.TopLeft.Y;
                shaderSettings[36] = worldHud.TopRight.X;
                shaderSettings[37] = worldHud.TopRight.Y;
                shaderSettings[38] = worldHud.BottomRight.X;
                shaderSettings[39] = worldHud.BottomRight.Y;
            }
            shaderSettings[40] = studioPanel.Left;
            shaderSettings[41] = studioPanel.Top;
            shaderSettings[42] = studioPanel.Right;
            shaderSettings[43] = studioPanel.Bottom;
            fixed (float* data = shaderSettings)
                context->UpdateSubresource((ID3D11Resource*)constants, 0, null, data, 0, 0);

            ID3D11ShaderResourceView** views = stackalloc ID3D11ShaderResourceView*[3];
            views[0] = filteredOutput.View;
            views[1] = restoreRaw ? originalInput.View : null;
            views[2] = useCleanWorld ? hudBlackView : null;
            context->PSSetShaderResources(0, 3, views);
            ID3D11ShaderResourceView* whiteMatte = useCleanWorld ? hudWhiteView : null;
            context->PSSetShaderResources(6, 1, &whiteMatte);
            context->PSSetShader(hudShader, null, 0);
            context->OMSetRenderTargets(1, &target, null);
            context->Draw(3, 0);
        }

        private void GetLayerInputs(TapeEffect effect, out FrameCopy current, out FrameCopy previous)
        {
            if (effect is TapeEffect.NightTrip or TapeEffect.Detail or TapeEffect.Camcorder or TapeFrameSettings.WeatherPass or TapeFrameSettings.MountainPass)
            {
                transientInput.EnsureCreated(device, copyDescription);
                current = previous = transientInput;
                return;
            }

            var history = histories[(int)effect] ??= new LayerHistory();
            history.Capture(device, copyDescription, out current, out previous);
        }

        private void DisposeFrameCopies()
        {
            transientInput.Dispose();
            originalInput.Dispose();
            filteredOutput.Dispose();
            garagePreview.Dispose();
            cameraSignal.Dispose();
            foreach (FrameCopy field in fields) field.Dispose();
            nextField = 0;
            haveField = false;
            previousFrameSeconds = -1;
            Release(ref worldView);
            Release(ref hudWhiteView);
            Release(ref hudBlackView);
            hudBlackTexture = 0;
            hudWhiteTexture = 0;
            worldTexture = 0;
            usingCleanWorld = false;
            foreach (LayerHistory history in histories)
                history?.Dispose();
            currentStack = 0;
        }

        public void Dispose()
        {
            DisposeFrameCopies();
            Release(ref constants);
            Release(ref rasterizer);
            Release(ref sampler);
            Release(ref rainView);
            rainTexture=0;
            Release(ref worldShader);
            Release(ref hudShader);
            Release(ref assembleShader);
            Release(ref captureShader);
            Release(ref pixelShader);
            Release(ref vertexShader);
            Release(ref privateState);
            Release(ref context);
            Release(ref device);
        }

        private sealed class LayerHistory : IDisposable
        {
            private readonly FrameCopy[] inputs = { new(), new() };
            private int nextInput;
            private bool haveHistory;

            internal void Capture(ID3D11Device* device, D3D11_TEXTURE2D_DESC description,
                out FrameCopy current, out FrameCopy previous)
            {
                current = inputs[nextInput];
                current.EnsureCreated(device, description);
                previous = haveHistory ? inputs[1 - nextInput] : current;
                haveHistory = true;
                nextInput = 1 - nextInput;
            }

            internal void Reset()
            {
                nextInput = 0;
                haveHistory = false;
            }

            public void Dispose()
            {
                foreach (FrameCopy input in inputs)
                    input.Dispose();
                Reset();
            }
        }

        private sealed class FrameCopy : IDisposable
        {
            internal ID3D11Texture2D* Texture;
            internal ID3D11ShaderResourceView* View;
            internal ID3D11RenderTargetView* Target;

            internal void EnsureCreated(ID3D11Device* device, D3D11_TEXTURE2D_DESC desc)
            {
                if (Texture != null)
                    return;

                fixed (ID3D11Texture2D** output = &Texture)
                    Check(device->CreateTexture2D(&desc, null, output), "Creating the tape frame texture");
                fixed (ID3D11ShaderResourceView** output = &View)
                    Check(device->CreateShaderResourceView((ID3D11Resource*)Texture, null, output), "Creating the tape frame view");
                if ((desc.BindFlags & (uint)D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET) != 0)
                    fixed (ID3D11RenderTargetView** output = &Target)
                        Check(device->CreateRenderTargetView((ID3D11Resource*)Texture, null, output), "Creating the tape frame target");
            }

            public void Dispose()
            {
                Release(ref Target);
                Release(ref View);
                Release(ref Texture);
            }
        }
    }
}
