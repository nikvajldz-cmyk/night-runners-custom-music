#if NIGHT_TAPE_LAB
using System;
using System.IO;
using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;

internal static unsafe class NativeLayerOrientationProbe
{
    private static bool captured;
    private static int climateCount;
    private static int rainCount;
    internal static void Depth(ID3D11Device* device,ID3D11DeviceContext1* context,ID3D11Texture2D* depth,Span<float> constants){
        if(++rainCount!=80)return;
        var run=Environment.GetEnvironmentVariable("NR_MAP_DRIVE_FIXTURE");
        if(run==null)return;
        Save(run,"depth",device,context,depth);
        File.WriteAllText(Path.Combine(run,"rain.txt"),string.Join(" ",constants.ToArray()));
        climateCount=24;
    }
    internal static void RecordClimate(ID3D11Device* device, ID3D11DeviceContext1* context, ID3D11Texture2D* result)
    {
        if(Environment.GetEnvironmentVariable("NR_WEATHER_TEST")!="1")return;
        int n=++climateCount;
        if(Environment.GetEnvironmentVariable("NR_NEON_CHECK")=="1"){
            var path=Path.Combine(Environment.GetEnvironmentVariable("NR_MAP_DRIVE_FIXTURE"),"lamp-state.txt");
            if(!File.Exists(path) || n%5!=0)return;
            try{
                if(!int.TryParse(File.ReadAllText(path),out var stage))return;
                if(stage!=priorStage){priorStage=stage;sample=0;}
                if(++sample>4)return;
                n=stage*10+sample;
            }catch{return;}
        }else if(n!=25 && n!=100 && n!=350 && n!=700 && n!=1400 && n!=2100)return;
        var run=Environment.GetEnvironmentVariable("NR_MAP_DRIVE_FIXTURE");
        try {Save(run,"climate-"+n,device,context,result);} catch(Exception e) {File.WriteAllText(Path.Combine(run,"probe.txt"),e.ToString());}
    }

    private static int priorStage,sample;
    internal static string Begin(ID3D11Device* device, ID3D11DeviceContext1* context, ID3D11Texture2D* original,
        ID3D11Texture2D* world, ID3D11Texture2D* black, ID3D11Texture2D* white)
    {
        if (captured || Environment.GetEnvironmentVariable("NR_HUD_LAYERS_PROBE") != "1") return null;
        string run = Environment.GetEnvironmentVariable("NR_MAP_DRIVE_FIXTURE");
        if (string.IsNullOrEmpty(run) || !File.Exists(Path.Combine(run, "hud-layers-result.txt"))) return null;
        captured = true;
        try
        {
            Save(run, "backbuffer-before", device, context, original);
            Save(run, "gpu-world", device, context, world);
            Save(run, "gpu-hud-black", device, context, black);
            Save(run, "gpu-hud-white", device, context, white);
            return run;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(run, "orientation-error.txt"), ex.ToString());
            return null;
        }
    }

    internal static void Finish(string run, ID3D11Device* device, ID3D11DeviceContext1* context, ID3D11Texture2D* result)
    {
        try { Save(run, "backbuffer-after", device, context, result); }
        catch (Exception ex) { File.WriteAllText(Path.Combine(run, "orientation-error.txt"), ex.ToString()); }
    }

    private static void Save(string run, string name, ID3D11Device* device, ID3D11DeviceContext1* context, ID3D11Texture2D* source)
    {
        D3D11_TEXTURE2D_DESC desc;
        source->GetDesc(&desc);
        int pixelSize = desc.Format is DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT
            or DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_TYPELESS ? 8 : 4;
        int rowBytes = (int)desc.Width * pixelSize;
        desc.Usage = D3D11_USAGE.D3D11_USAGE_STAGING;
        desc.BindFlags = 0;
        desc.CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ;
        desc.MiscFlags = 0;
        ID3D11Texture2D* staging = null;
        var status = device->CreateTexture2D(&desc, null, &staging);
        if (status.FAILED) throw new InvalidOperationException($"Create staging {name}: {status}");
        try
        {
            context->CopyResource((ID3D11Resource*)staging, (ID3D11Resource*)source);
            D3D11_MAPPED_SUBRESOURCE mapped;
            status = context->Map((ID3D11Resource*)staging, 0, D3D11_MAP.D3D11_MAP_READ, 0, &mapped);
            if (status.FAILED) throw new InvalidOperationException($"Map staging {name}: {status}");
            try
            {
                var bytes = new byte[rowBytes * desc.Height];
                for (int y = 0; y < desc.Height; y++)
                    Marshal.Copy((IntPtr)((byte*)mapped.pData + y * mapped.RowPitch), bytes, y * rowBytes, rowBytes);
                File.WriteAllBytes(Path.Combine(run, name + ".raw"), bytes);
                File.WriteAllText(Path.Combine(run, name + ".txt"), $"{desc.Width} {desc.Height} {desc.Format}");
            }
            finally { context->Unmap((ID3D11Resource*)staging, 0); }
        }
        finally { staging->Release(); }
    }
}
#endif
