uniform float CockpitFov <
    ui_type = "slider"; ui_category = "Drive View | Camera";
    ui_label = "Cockpit FOV (+degrees)";
    ui_tooltip = "Increase the driver's vertical field of view. BepInEx Drive View reads this from the saved preset.";
    ui_min = 0.0; ui_max = 25.0; ui_step = 1.0;
> = 0.0;

uniform float ChaseFov <
    ui_type = "slider"; ui_category = "Drive View | Camera";
    ui_label = "Chase FOV (+degrees)";
    ui_tooltip = "Increase vertical field of view for both external chase cameras.";
    ui_min = 0.0; ui_max = 25.0; ui_step = 1.0;
> = 0.0;

uniform bool CockpitGear <
    ui_category = "Drive View | Camera"; ui_label = "Show current gear in cockpit";
> = true;

uniform int RenderScale <
    ui_type = "combo"; ui_category = "Drive View | Game graphics";
    ui_label = "Render scale"; ui_items = "Game setting\0" "50%\0" "67%\0" "75%\0" "80%\0" "90%\0" "100%\0";
> = 0;

uniform int Shadows <
    ui_type = "combo"; ui_category = "Drive View | Game graphics";
    ui_label = "Shadows"; ui_items = "Game setting\0Low\0Medium\0High\0Off\0";
> = 0;

uniform int Reflections <
    ui_type = "combo"; ui_category = "Drive View | Game graphics";
    ui_label = "Reflections"; ui_items = "Game setting\0Low\0Medium\0High\0";
> = 0;

uniform int AmbientOcclusion <
    ui_type = "combo"; ui_category = "Drive View | Game graphics";
    ui_label = "Ambient occlusion"; ui_items = "Game setting\0Low\0Medium\0High\0Off\0";
> = 0;

uniform float Detail <
    ui_type = "slider"; ui_category = "Drive View | Picture";
    ui_label = "Edge detail"; ui_min = 0.0; ui_max = 0.6; ui_step = 0.01;
    ui_tooltip = "Enable Drive View Detail above. Applied before Camcorder in the supplied preset.";
> = 0.22;

namespace NightTapeDriveViewPasses
{
    texture2D SettingsSink { Width = 1; Height = 1; Format = RGBA8; };
    texture2D Scene : COLOR;
    sampler2D SceneLinear
    {
        Texture = Scene;
        AddressU = CLAMP;
        AddressV = CLAMP;
        MinFilter = LINEAR;
        MagFilter = LINEAR;
    };

    void FullscreenTriangle(uint id : SV_VertexID, out float4 position : SV_Position,
                            out float2 uv : TEXCOORD0)
    {
        uv = float2(id == 2 ? 2.0 : 0.0, id == 1 ? 2.0 : 0.0);
        position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    }

    // Settings are consumed by the BepInEx plugin through the saved preset. This pass never touches the scene.
    float4 KeepSettings(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
    {
        return frac(float4(CockpitFov, ChaseFov, RenderScale + Reflections * 7,
                           Shadows + AmbientOcclusion * 5 + (CockpitGear ? 25 : 0)) / 51.0);
    }

    float4 RestoreDetail(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
    {
        const float3 weights = float3(0.2126, 0.7152, 0.0722);
        const float2 dx = float2(BUFFER_RCP_WIDTH, 0.0);
        const float2 dy = float2(0.0, BUFFER_RCP_HEIGHT);
        float4 scene = tex2D(SceneLinear, uv);
        float center = dot(scene.rgb, weights);
        float left = dot(tex2D(SceneLinear, uv - dx).rgb, weights);
        float right = dot(tex2D(SceneLinear, uv + dx).rgb, weights);
        float above = dot(tex2D(SceneLinear, uv - dy).rgb, weights);
        float below = dot(tex2D(SceneLinear, uv + dy).rgb, weights);
        float low = min(center, min(min(left, right), min(above, below)));
        float high = max(center, max(max(left, right), max(above, below)));
        float detail = center - 0.25 * (left + right + above + below);
        float midtones = smoothstep(0.025, 0.12, center) * (1.0 - smoothstep(0.63, 0.94, high));
        float edges = smoothstep(0.012, 0.065, high - low);
        float adjusted = clamp(center + Detail * midtones * edges * detail, low, high);
        return float4(saturate(scene.rgb + (adjusted - center)), scene.a);
    }
}

technique DriveView < ui_label = "Drive View · Game settings"; >
{
    pass Settings
    {
        VertexShader = NightTapeDriveViewPasses::FullscreenTriangle;
        PixelShader = NightTapeDriveViewPasses::KeepSettings;
        RenderTarget = NightTapeDriveViewPasses::SettingsSink;
    }
}

technique DriveViewDetail < ui_label = "Drive View · Extra detail"; >
{
    pass Enhance
    {
        VertexShader = NightTapeDriveViewPasses::FullscreenTriangle;
        PixelShader = NightTapeDriveViewPasses::RestoreDetail;
    }
}
