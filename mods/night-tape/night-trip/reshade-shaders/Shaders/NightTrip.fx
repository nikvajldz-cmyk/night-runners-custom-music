uniform float Intensity <
    ui_type = "slider"; ui_label = "Intensity";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.78;

uniform float Ripples <
    ui_type = "slider"; ui_label = "Edge waves";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.55;

uniform float HueFlow <
    ui_type = "slider"; ui_label = "Color drift";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.71;

uniform float LightTrails <
    ui_type = "slider"; ui_label = "Light trails";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.74;

uniform float RoadProtection <
    ui_type = "slider"; ui_label = "Road protection";
    ui_tooltip = "Reduces waves and color changes near the center of the screen.";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.88;

uniform float AnimationSpeed <
    ui_type = "slider"; ui_label = "Animation speed";
    ui_min = 0.0; ui_max = 1.5; ui_step = 0.01;
> = 0.82;

uniform float TripClock < source = "timer"; >;

namespace NightTripPass
{
    texture2D Scene : COLOR;
    sampler2D SceneLinear
    {
        Texture = Scene;
        AddressU = CLAMP;
        AddressV = CLAMP;
        MinFilter = LINEAR;
        MagFilter = LINEAR;
    };

    static const float3 LumaWeights = float3(0.2126, 0.7152, 0.0722);
    static const float3 ColorPhase = float3(0.0, 2.0943951, 4.1887902);
    static const float2 Pixel = float2(BUFFER_RCP_WIDTH, BUFFER_RCP_HEIGHT);

    void FullscreenTriangle(uint id : SV_VertexID, out float4 position : SV_Position,
                            out float2 uv : TEXCOORD0)
    {
        uv = float2(id == 2 ? 2.0 : 0.0, id == 1 ? 2.0 : 0.0);
        position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    }

    float LightSignal(float3 color)
    {
        float peak = max(color.r, max(color.g, color.b));
        return smoothstep(0.56, 0.94, lerp(peak, dot(color, LumaWeights), 0.20));
    }

    float3 Palette(float phase)
    {
        return 0.20 + 0.80 * (0.5 + 0.5 * cos(ColorPhase + phase));
    }

    float3 RotateHue(float3 color, float angle)
    {
        const float3 axis = float3(0.57735027, 0.57735027, 0.57735027);
        float3 neutral = axis * dot(axis, color);
        float3 rotated = neutral + (color - neutral) * cos(angle) + cross(axis, color) * sin(angle);
        return rotated + dot(color - rotated, LumaWeights);
    }

    float4 ApplyTrip(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
    {
        float4 original = tex2D(SceneLinear, uv);
        if (Intensity <= 0.0) return original;

        float phase = TripClock * (0.0062831853 / 10.0) * AnimationSpeed;
        float2 center = uv - float2(0.50, 0.54);
        float radius = length(center * float2(1.18, 0.92));
        float outer = smoothstep(0.14, 0.59, radius);
        float road = lerp(1.0, lerp(0.17, 1.0, outer), RoadProtection);
        float hudCorners = smoothstep(0.68, 0.93, uv.y) * smoothstep(0.22, 0.37, abs(center.x));
        float protection = road * (1.0 - 0.74 * hudCorners * RoadProtection);
        float inset = smoothstep(0.0, 0.065, min(min(uv.x, 1.0 - uv.x), min(uv.y, 1.0 - uv.y)));

        float current = sin(12.0 * center.y - 2.0 * phase + 5.0 * center.x);
        float undertow = sin(14.0 * center.x + 3.0 * phase + 4.0 * center.y);
        float2 wave = float2(current + 0.32 * undertow, undertow - 0.26 * current);
        float2 shiftedUv = uv + wave * float2(0.028, 0.032) * (Ripples * protection * outer * inset);
        float3 shifted = tex2D(SceneLinear, shiftedUv).rgb;

        float hue = 2.0 * sin(phase + 6.5 * center.y - 4.0 * center.x) +
                    0.65 * cos(2.0 * phase + 5.0 * radius);
        float peak = LightSignal(shifted);
        float intensity = smoothstep(0.025, 0.34, dot(shifted, LumaWeights));
        float3 color = RotateHue(shifted, hue * HueFlow * protection * (1.0 - 0.42 * peak));
        color = lerp(color, color * Palette(hue) * 1.25, 0.38 * HueFlow * protection * intensity);

        if (LightTrails > 0.0)
        {
            float brightness = lerp(0.57, 1.0, outer);
            float2 direction = float2(0.82 + 0.14 * sin(phase), 0.33 * cos(phase + 3.0 * center.x));
            float2 crossDirection = float2(-direction.y, direction.x);
            float2 nearOffset = direction * Pixel * (4.0 + 10.0 * LightTrails) * brightness;
            float2 sideOffset = crossDirection * Pixel * (3.0 + 7.0 * LightTrails) * brightness;
            float nearForward = LightSignal(tex2D(SceneLinear, shiftedUv + nearOffset).rgb);
            float nearBackward = LightSignal(tex2D(SceneLinear, shiftedUv - nearOffset).rgb);
            float crossSpread = LightSignal(tex2D(SceneLinear, shiftedUv + sideOffset).rgb) +
                                LightSignal(tex2D(SceneLinear, shiftedUv - sideOffset).rgb);
            float farTrail = LightSignal(tex2D(SceneLinear, shiftedUv - nearOffset * 2.25).rgb);
            float3 tintedTrail = nearForward * Palette(hue + 1.3) + nearBackward * Palette(hue - 1.3) +
                                 0.58 * crossSpread * Palette(hue + 2.6) + 0.54 * farTrail * Palette(hue - 2.3);
            color += tintedTrail * (0.31 * LightTrails * protection * (1.0 - 0.89 * peak));
        }

        return float4(lerp(original.rgb, clamp(color, 0.0, 1.0), Intensity), original.a);
    }
}

technique NightTrip < ui_label = "Night Trip"; >
{
    pass Psychedelic
    {
        VertexShader = NightTripPass::FullscreenTriangle;
        PixelShader = NightTripPass::ApplyTrip;
    }
}
