// Night Tape Studio for NIGHT-RUNNERS 3.3.8. Standalone ReShade FX.

uniform float EffectStrength <
    ui_type = "slider"; ui_category = "Color and light"; ui_category_ru = "Цвет и свет";
    ui_label = "Master amount"; ui_label_ru = "Общая сила";
    ui_tooltip = "At zero, show the unprocessed frame.";
    ui_tooltip_ru = "На нуле показывает исходный кадр.";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 1.0;

uniform float Exposure <
    ui_type = "slider"; ui_category = "Color and light"; ui_category_ru = "Цвет и свет";
    ui_label = "Exposure (EV)"; ui_label_ru = "Экспозиция (EV)";
    ui_min = -1.5; ui_max = 1.5; ui_step = 0.05;
> = 0.0;

uniform float Contrast <
    ui_type = "slider"; ui_category = "Color and light"; ui_category_ru = "Цвет и свет";
    ui_label = "Contrast"; ui_label_ru = "Контраст";
    ui_min = 0.5; ui_max = 1.5; ui_step = 0.01;
> = 1.0;

uniform float Saturation <
    ui_type = "slider"; ui_category = "Color and light"; ui_category_ru = "Цвет и свет";
    ui_label = "Saturation"; ui_label_ru = "Насыщенность";
    ui_min = 0.0; ui_max = 1.6; ui_step = 0.01;
> = 1.0;

uniform float ColorTemperature <
    ui_type = "slider"; ui_category = "Color and light"; ui_category_ru = "Цвет и свет";
    ui_label = "Warmth"; ui_label_ru = "Теплота цвета";
    ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
> = 0.0;

uniform float HighlightProtection <
    ui_type = "slider"; ui_category = "Color and light"; ui_category_ru = "Цвет и свет";
    ui_label = "Headlight protection"; ui_label_ru = "Защита фар";
    ui_tooltip = "Protects highlights from tape distortion. Color grading still applies.";
    ui_tooltip_ru = "Уменьшает искажения ленты в светах. Цветокоррекция действует на весь кадр.";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.85;

uniform float Vignette <
    ui_type = "slider"; ui_category = "Color and light"; ui_category_ru = "Цвет и свет";
    ui_label = "Vignette"; ui_label_ru = "Виньетка";
    ui_min = 0.0; ui_max = 0.5; ui_step = 0.01;
> = 0.0;

uniform float TapeStrength <
    ui_type = "slider"; ui_category = "Tape"; ui_category_ru = "Лента";
    ui_label = "VHS amount"; ui_label_ru = "Сила VHS";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.85;

uniform float Softness <
    ui_type = "slider"; ui_category = "Tape"; ui_category_ru = "Лента";
    ui_label = "Softness"; ui_label_ru = "Мягкость картинки";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 1.0;

uniform float ChromaBleed <
    ui_type = "slider"; ui_category = "Tape"; ui_category_ru = "Лента";
    ui_label = "Color bleed"; ui_label_ru = "Цветовой шлейф";
    ui_min = 0.0; ui_max = 2.0; ui_step = 0.01;
> = 1.0;

uniform float LineJitter <
    ui_type = "slider"; ui_category = "Tape"; ui_category_ru = "Лента";
    ui_label = "Line jitter"; ui_label_ru = "Дрожание строк";
    ui_min = 0.0; ui_max = 1.5; ui_step = 0.01;
> = 1.0;

uniform float TrackingStrength <
    ui_type = "slider"; ui_category = "Tape"; ui_category_ru = "Лента";
    ui_label = "Bottom tracking"; ui_label_ru = "Помехи у нижнего края";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.50;

uniform float SignalWear <
    ui_type = "slider"; ui_category = "Tape"; ui_category_ru = "Лента";
    ui_label = "Tape wear"; ui_label_ru = "Износ ленты";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.22;

uniform float Scanlines <
    ui_type = "slider"; ui_category = "Tape"; ui_category_ru = "Лента";
    ui_label = "Scanline amount"; ui_label_ru = "Полосы развёртки";
    ui_min = 0.0; ui_max = 0.25; ui_step = 0.01;
> = 0.0;

uniform float FineGrain <
    ui_type = "slider"; ui_category = "Grain"; ui_category_ru = "Зерно";
    ui_label = "Grain amount"; ui_label_ru = "Сила зерна";
    ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
> = 0.15;

uniform float GrainSize <
    ui_type = "slider"; ui_category = "Grain"; ui_category_ru = "Зерно";
    ui_label = "Grain size"; ui_label_ru = "Размер зерна";
    ui_min = 1.0; ui_max = 4.0; ui_step = 0.1;
> = 1.5;

uniform float TextureStrength <
    ui_type = "slider"; ui_category = "Grain"; ui_category_ru = "Зерно";
    ui_label = "Shadow noise"; ui_label_ru = "Шум в тенях";
    ui_min = 0.0; ui_max = 0.6; ui_step = 0.01;
> = 0.24;

uniform float NightTapeClock < source = "timer"; >;

namespace NightTapeStudioPasses
{
    static const float2 Pixel = float2(BUFFER_RCP_WIDTH, BUFFER_RCP_HEIGHT);
    static const float3 LumaWeights = float3(0.2126, 0.7152, 0.0722);

    texture2D Scene : COLOR;
    sampler2D SceneLinear
    {
        Texture = Scene;
        AddressU = CLAMP;
        AddressV = CLAMP;
        MinFilter = LINEAR;
        MagFilter = LINEAR;
    };
    texture2D CurrentProbe
    {
        Width = BUFFER_WIDTH / 4;
        Height = BUFFER_HEIGHT / 4;
        Format = RG16F;
    };
    sampler2D CurrentProbeLinear { Texture = CurrentProbe; AddressU = CLAMP; AddressV = CLAMP; };

    texture2D LastProbe
    {
        Width = BUFFER_WIDTH / 4;
        Height = BUFFER_HEIGHT / 4;
        Format = RG16F;
    };
    sampler2D LastProbeLinear { Texture = LastProbe; AddressU = CLAMP; AddressV = CLAMP; };

    void FullscreenTriangle(uint id : SV_VertexID, out float4 position : SV_Position,
                            out float2 uv : TEXCOORD0)
    {
        uv = float2(id == 2 ? 2.0 : 0.0, id == 1 ? 2.0 : 0.0);
        position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    }

    float Luma(float3 color)
    {
        return dot(color, LumaWeights);
    }

    float HighlightLevel(float3 color)
    {
        return lerp(max(color.r, max(color.g, color.b)), Luma(color), 0.22);
    }

    float4 CaptureProbe(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
    {
        float2 offset = Pixel * 1.2;
        float3 topLeft = tex2D(SceneLinear, uv - offset).rgb;
        float3 bottomRight = tex2D(SceneLinear, uv + offset).rgb;
        float3 topRight = tex2D(SceneLinear, uv + offset * float2(1.0, -1.0)).rgb;
        float3 bottomLeft = tex2D(SceneLinear, uv + offset * float2(-1.0, 1.0)).rgb;
        float luma = Luma(topLeft + topRight + bottomLeft + bottomRight) * 0.25;
        float highlights = max(max(HighlightLevel(topLeft), HighlightLevel(topRight)),
                               max(HighlightLevel(bottomLeft), HighlightLevel(bottomRight)));
        // The green channel encodes local peak brightness plus a history-valid marker.
        return float4(luma, 1.0 + highlights, 0.0, 1.0);
    }

    float4 StoreProbe(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
    {
        return float4(tex2D(CurrentProbeLinear, uv).rg, 0.0, 1.0);
    }

    float Hash(float2 pixel, float frame)
    {
        float3 state = frac(float3(pixel.xyx) * float3(0.1031, 0.11369, 0.13787) + frame * 0.026);
        state += dot(state, state.yzx + 19.19);
        return frac((state.x + state.y) * state.z);
    }

    float Noise(float2 samplePosition, float field)
    {
        float2 cell = floor(samplePosition);
        float2 fraction = frac(samplePosition);
        fraction = fraction * fraction * (3.0 - 2.0 * fraction);
        float top = lerp(Hash(cell, field), Hash(cell + float2(1.0, 0.0), field), fraction.x);
        float bottom = lerp(Hash(cell + float2(0.0, 1.0), field),
                            Hash(cell + float2(1.0, 1.0), field), fraction.x);
        return lerp(top, bottom, fraction.y);
    }

    float2 TapeChroma(float3 color)
    {
        return color.rb - Luma(color);
    }

    float3 DecodeTape(float luma, float2 chroma)
    {
        float green = -dot(chroma, LumaWeights.rb) / LumaWeights.g;
        return luma + float3(chroma.x, green, chroma.y);
    }

    float3 ReconstructTape(float2 uv, float3 original, float3 nearLeft, float3 nearRight, float time, float field)
    {
        float luma = Luma(original);
        float nearLeftLuma = Luma(nearLeft);
        float nearRightLuma = Luma(nearRight);
        float edge = max(abs(nearLeftLuma - luma), abs(nearRightLuma - luma));
        float protect = smoothstep(0.072, 0.28, edge);
        float wear = sqrt(saturate(SignalWear));
        float tapeWidth = lerp(864.0, 544.0, wear);
        float2 tapePixel = float2(max(Pixel.x, 1.0 / tapeWidth), max(Pixel.y, 1.0 / 480.0));
        float2 tapeCoordinate = uv / tapePixel;
        float scanLine = floor(tapeCoordinate.y);
        float2 history = tex2D(LastProbeLinear, uv).rg;
        float2 current = tex2D(CurrentProbeLinear, uv).rg;
        float motion = smoothstep(0.012, 0.20, abs(current.r - history.r)) * step(0.99, history.g);
        float lampCore = smoothstep(0.55, 0.88, HighlightLevel(original));
        float nearbyPeak = max(current.g - 1.0, max(HighlightLevel(nearLeft), HighlightLevel(nearRight)));
        float lampSurround = smoothstep(0.58, 0.86, nearbyPeak);
        float preserveLamp = HighlightProtection * max(lampCore, lampSurround * 0.96);

        // Moving areas reveal more horizontal time-base error across adjacent lines.
        float baseError = Noise(float2(field * 0.093, scanLine * 0.092), 31.0) - 0.5;
        float timingBand = smoothstep(0.27, 0.82, Noise(float2(field * 0.048, scanLine * 0.047), 19.0));
        float screenInset = smoothstep(0.004, 0.050, min(uv.x, 1.0 - uv.x));
        float trackingStart = 0.972 + baseError * 0.007;
        float tracking = smoothstep(trackingStart - 0.009, trackingStart + 0.007, uv.y);
        tracking *= 1.0 - smoothstep(0.994, 1.0, uv.y);
        float trackingPhase = Hash(float2(scanLine, floor(field * 0.5)), 9.0) - 0.5;
        float cycle = time * 0.2;
        float eventPhase = frac(cycle);
        float deckHit = step(1.0 - SignalWear * 0.70, Hash(float2(floor(cycle), 37.0), 12.0));
        float eventLife = smoothstep(0.065, 0.098, eventPhase) * (1.0 - smoothstep(0.165, 0.224, eventPhase));
        float eventY = lerp(0.981, 0.809, saturate((eventPhase - 0.065) / 0.159) * SignalWear);
        float rollingDropout = (1.0 - smoothstep(0.004, 0.028, abs(uv.y - eventY))) *
                               eventLife * deckHit * SignalWear;
        float horizontalError = baseError * timingBand * (0.58 + motion * lerp(2.7, 5.6, wear)) * LineJitter +
                                trackingPhase * tracking * TrackingStrength * 7.0 +
                                (trackingPhase * 11.0 + baseError * 7.0) * rollingDropout;
        float jitterX = horizontalError * tapePixel.x * screenInset * (1.0 - max(protect * 0.78, preserveLamp));
        float2 jitter = float2(jitterX, 0.0);

        // Soft detail goes through a narrower luma bandwidth. Sharp edges keep
        // most of the original bandwidth, and a small black pedestal lifts shadows.
        float2 row = uv + jitter;
        float wideLeft = Luma(tex2D(SceneLinear, row - tapePixel * float2(2.75, 0.12)).rgb);
        float wideRight = Luma(tex2D(SceneLinear, row + tapePixel * float2(2.75, 0.12)).rgb);
        float3 shifted = tex2D(SceneLinear, row).rgb;
        float localLuma = Luma(shifted);
        float blurred = localLuma * 0.32 + (nearLeftLuma + nearRightLuma) * 0.20 +
                        (wideLeft + wideRight) * 0.14;
        float lowContrastSoftness = lerp(0.70 + 0.26 * wear, 0.16, protect);
        float tapeLuma = lerp(localLuma, blurred, lowContrastSoftness * Softness);
        float blackPedestal = smoothstep(0.003, 0.033, tapeLuma) *
                              (1.0 - smoothstep(0.08, 0.32, tapeLuma));
        tapeLuma += blackPedestal * lerp(0.008, 0.019, wear);

        // The color signal trails luma at different phases on three lines.
        float fieldParity = frac((scanLine + field) * 0.5) * 2.0 - 1.0;
        float delay = lerp(1.25, 3.10, wear) + lerp(0.25, 1.05, wear) * fieldParity + baseError * 1.2;
        float2 colorCenter = row - float2(delay * tapePixel.x, 0.0);
        float2 colorLine = TapeChroma(tex2D(SceneLinear, colorCenter).rgb);
        float2 colorAbove = TapeChroma(tex2D(SceneLinear, colorCenter - tapePixel * float2(1.7, 1.0)).rgb);
        float2 colorBelow = TapeChroma(tex2D(SceneLinear, colorCenter - tapePixel * float2(3.9, -1.0)).rgb);
        float2 colorTail = TapeChroma(tex2D(SceneLinear, colorCenter - tapePixel * float2(6.2, 0.0)).rgb);
        float2 bled = colorLine * float2(0.36, 0.44) + colorAbove * float2(0.23, 0.18) +
                      colorBelow * float2(0.22, 0.19) + colorTail * float2(0.19, 0.19);
        float2 chroma = lerp(TapeChroma(shifted), bled, saturate(lerp(0.84, 0.39, protect) * ChromaBleed));
        chroma *= lerp(0.92, 0.65, wear) + 0.08 * smoothstep(0.05, 0.61, luma);

        float darkTexture = smoothstep(0.010, 0.083, luma) * (1.0 - smoothstep(0.18, 0.55, luma));
        float broadMottle = Noise(tapeCoordinate / float2(13.0, 4.0) + float2(field * 0.063, 0.0), 43.0);
        float fineMottle = Noise(tapeCoordinate / float2(5.4, 1.35) - float2(field * 0.31, 0.0), 71.0);
        float mottle = broadMottle * 0.69 + fineMottle * 0.31 - 0.5;
        tapeLuma += mottle * (0.14 * darkTexture * TextureStrength) * (1.0 - protect * 0.60);
        chroma += float2(mottle * 0.15, (fineMottle - broadMottle) * 0.13) *
                  darkTexture * TextureStrength;

        float scanlineSpacing = max(2.0 * Pixel.y, 1.0 / 420.0);
        float linePattern = 0.5 + 0.5 * cos((uv.y - 0.5 * Pixel.y) * (6.2831853 / scanlineSpacing));
        tapeLuma *= 1.0 - Scanlines * linePattern;

        float dropout = smoothstep(0.60, 0.93, Noise(float2(tapeCoordinate.x * 0.019, scanLine), field * 0.07));
        float trackingNoise = (trackingPhase * 0.043 + dropout * 0.034) * tracking * TrackingStrength +
                              (trackingPhase * 0.072 + dropout * 0.082) * rollingDropout;
        tapeLuma += trackingNoise * (1.0 - protect * 0.76);
        chroma += float2(-0.32, 0.21) * trackingNoise;
        return lerp(DecodeTape(tapeLuma, chroma), original, preserveLamp);
    }

    float3 GradePicture(float3 color, float2 uv, float field)
    {
        float2 grainPixel = max(Pixel, float2(1.0 / 1280.0, 1.0 / 720.0)) * max(GrainSize, 1.0);
        float grain = Hash(floor(uv / grainPixel), field) - 0.5;
        float sourceLuma = Luma(color);
        float grainMask = smoothstep(0.006, 0.080, sourceLuma) *
                          (1.0 - 0.82 * smoothstep(0.25, 0.90, sourceLuma));
        float3 exposed = (color + grain * 0.20 * FineGrain * grainMask) * exp2(Exposure);
        const float contrastPivot = 0.42;
        float3 contrasted = (exposed - contrastPivot) * Contrast + contrastPivot;
        float luma = Luma(contrasted);
        float3 saturated = lerp(luma.xxx, contrasted, Saturation);
        float tintWeight = smoothstep(0.01, 0.24, luma) * (1.0 - 0.5 * smoothstep(0.75, 1.0, luma));
        float3 tint = float3(0.075, -0.010, -0.115) * ColorTemperature * tintWeight;
        float2 edge = (uv - 0.5) * 2.0;
        float falloff = smoothstep(0.25, 1.70, dot(edge, edge)) * Vignette;
        return saturate((saturated + tint) * (1.0 - falloff));
    }

    float4 Finish(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
    {
        float4 original = tex2D(SceneLinear, uv);
        if (EffectStrength <= 0.0) return original;

        float time = NightTapeClock * 0.001;
        float field = floor(frac(time / 256.0) * (256.0 * 59.94));
        float2 chromaOffset = Pixel * float2(1.35, 0.38);
        float3 before = tex2D(SceneLinear, uv - chromaOffset).rgb;
        float3 after = tex2D(SceneLinear, uv + chromaOffset).rgb;
        float3 tape = saturate(ReconstructTape(uv, original.rgb, before, after, time, field));
        float3 graded = GradePicture(lerp(original.rgb, tape, TapeStrength), uv, field);
        return float4(lerp(original.rgb, graded, EffectStrength), original.a);
    }
}

technique NightTapeStudio <
    ui_label = "Night Tape Studio";
    ui_tooltip = "Adjust tape, grain, and color in real time.";
    ui_tooltip_ru = "Настройка ленты, зерна и цвета в реальном времени.";
>
{
    pass CaptureLuma
    {
        VertexShader = NightTapeStudioPasses::FullscreenTriangle;
        PixelShader = NightTapeStudioPasses::CaptureProbe;
        RenderTarget = NightTapeStudioPasses::CurrentProbe;
    }
    pass Composite
    {
        VertexShader = NightTapeStudioPasses::FullscreenTriangle;
        PixelShader = NightTapeStudioPasses::Finish;
    }
    pass KeepLumaForNextFrame
    {
        VertexShader = NightTapeStudioPasses::FullscreenTriangle;
        PixelShader = NightTapeStudioPasses::StoreProbe;
        RenderTarget = NightTapeStudioPasses::LastProbe;
    }
}
