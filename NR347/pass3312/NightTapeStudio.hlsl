// Night Tape Studio for NIGHT-RUNNERS, native D3D11 port.
// Derived from Night Tape, Night Tape Studio, Camcorder, Night Trip and Drive View in
// nikvajldz-cmyk/night-runners-custom-music. Textures contain the input of the current layer.

Texture2D<float4> Source : register(t0);
Texture2D<float4> PreviousSource : register(t1);
Texture2D<float4> HudBlackMatte : register(t2);
Texture2D<float4> CameraSignal : register(t3);
Texture2D<float4> CurrentField : register(t4);
Texture2D<float4> PreviousField : register(t5);
Texture2D<float4> HudWhiteMatte : register(t6);
SamplerState LinearClamp : register(s0);

cbuffer NightTapeParameters : register(b0)
{
    float4 Screen                : packoffset(c0);     // Width, height, elapsed seconds, frame seconds.
    float EffectStrength         : packoffset(c1.x);
    float Exposure               : packoffset(c1.y);
    float Contrast               : packoffset(c1.z);
    float Saturation             : packoffset(c1.w);
    float ColorTemperature       : packoffset(c2.x);
    float HighlightProtection    : packoffset(c2.y);
    float Vignette               : packoffset(c2.z);
    float TapeStrength           : packoffset(c2.w);
    float Softness               : packoffset(c3.x);
    float ChromaBleed            : packoffset(c3.y);
    float LineJitter             : packoffset(c3.z);
    float TrackingStrength       : packoffset(c3.w);
    float SignalWear             : packoffset(c4.x);
    float Scanlines              : packoffset(c4.y);
    float FineGrain              : packoffset(c4.z);
    float GrainSize              : packoffset(c4.w);
    float TextureStrength        : packoffset(c5.x);
    float BottomVhsLines         : packoffset(c5.y);
    float EffectKind             : packoffset(c5.z);
    float Extra                  : packoffset(c5.w);
    float4 Panel                 : packoffset(c6);     // Normalized top-left xMin, yMin, xMax, yMax.
    float SdAmount               : packoffset(c7.x);
    float CameraResponse         : packoffset(c7.y);
    float HaloStrength           : packoffset(c7.z);
    float HasWorldHud            : packoffset(c7.w);    // PSCompositeHud only.
    float4 WorldHudLeft          : packoffset(c8);      // Projected bottom-left, top-left.
    float4 WorldHudRight         : packoffset(c9);      // Projected top-right, bottom-right.
    float4 StudioPanel           : packoffset(c10);     // PSCompositeHud only.
    float4 RearPlate             : packoffset(c11);
    float4 VehicleCenter         : packoffset(c12);
    float4 VehicleAxis           : packoffset(c13);
    float4 ExteriorLight         : packoffset(c14);
    float4 PaneCenter : packoffset(c15);
    float4 PaneRight : packoffset(c16);
    float4 PaneUp : packoffset(c17);
    float4 RoadX : packoffset(c18);
    float4 RoadZ : packoffset(c19);
    float4 WetCoverage : packoffset(c20);
};

static const float3 LumaWeights = float3(0.2126, 0.7152, 0.0722);
static const float NightTrip = 0.0;
static const float Detail = 1.0;
static const float Classic = 2.0;
static const float Camcorder = 3.0;

struct FullscreenOutput
{
    float4 Position : SV_Position;
    float2 UV : TEXCOORD0;
};

FullscreenOutput VSMain(uint id : SV_VertexID)
{
    FullscreenOutput output;
    output.UV = float2(id == 2 ? 2.0 : 0.0, id == 1 ? 2.0 : 0.0);
    output.Position = float4(output.UV * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    return output;
}

float4 ReadScene(float2 uv)
{
    return Source.SampleLevel(LinearClamp, uv, 0.0);
}

float Luma(float3 color)
{
    return dot(color, LumaWeights);
}

float HighlightLevel(float3 color)
{
    return lerp(max(color.r, max(color.g, color.b)), Luma(color), 0.22);
}

float TripLightSignal(float3 color)
{
    float peak = max(color.r, max(color.g, color.b));
    return smoothstep(0.56, 0.94, lerp(peak, Luma(color), 0.20));
}

float3 TripPalette(float phase)
{
    const float3 colorPhase = float3(0.0, 2.0943951, 4.1887902);
    return 0.20 + 0.80 * (0.5 + 0.5 * cos(colorPhase + phase));
}

float3 RotateHue(float3 color, float angle)
{
    const float3 axis = float3(0.57735027, 0.57735027, 0.57735027);
    float3 neutral = axis * dot(axis, color);
    float3 rotated = neutral + (color - neutral) * cos(angle) + cross(axis, color) * sin(angle);
    return rotated + Luma(color - rotated);
}

float3 ApplyNightTrip(float2 uv, float2 pixel, float time)
{
    float ripples = saturate(Softness);
    float hueFlow = saturate(ChromaBleed);
    float lightTrails = saturate(TextureStrength);
    float roadProtection = saturate(HighlightProtection);
    float phase = time * 0.62831853 * clamp(Extra, 0.0, 1.5);

    float2 center = uv - float2(0.50, 0.54);
    float radius = length(center * float2(1.18, 0.92));
    float outer = smoothstep(0.14, 0.59, radius);
    float road = lerp(1.0, lerp(0.17, 1.0, outer), roadProtection);
    float hudCorners = smoothstep(0.68, 0.93, uv.y) * smoothstep(0.22, 0.37, abs(center.x));
    float protection = road * (1.0 - 0.74 * hudCorners * roadProtection);
    float inset = smoothstep(0.0, 0.065, min(min(uv.x, 1.0 - uv.x), min(uv.y, 1.0 - uv.y)));

    float current = sin(12.0 * center.y - 2.0 * phase + 5.0 * center.x);
    float undertow = sin(14.0 * center.x + 3.0 * phase + 4.0 * center.y);
    float2 wave = float2(current + 0.32 * undertow, undertow - 0.26 * current);
    float2 shiftedUv = uv + wave * float2(0.028, 0.032) * (ripples * protection * outer * inset);
    float3 shifted = ReadScene(shiftedUv).rgb;

    float hue = 2.0 * sin(phase + 6.5 * center.y - 4.0 * center.x) +
                0.65 * cos(2.0 * phase + 5.0 * radius);
    float peak = TripLightSignal(shifted);
    float intensity = smoothstep(0.025, 0.34, Luma(shifted));
    float3 color = RotateHue(shifted, hue * hueFlow * protection * (1.0 - 0.42 * peak));
    color = lerp(color, color * TripPalette(hue) * 1.25, 0.38 * hueFlow * protection * intensity);

    [branch]
    if (lightTrails > 0.0)
    {
        float brightness = lerp(0.57, 1.0, outer);
        float2 direction = float2(0.82 + 0.14 * sin(phase), 0.33 * cos(phase + 3.0 * center.x));
        float2 perpendicular = float2(-direction.y, direction.x);
        float2 nearOffset = direction * pixel * (4.0 + 10.0 * lightTrails) * brightness;
        float2 sideOffset = perpendicular * pixel * (3.0 + 7.0 * lightTrails) * brightness;
        float nearForward = TripLightSignal(ReadScene(shiftedUv + nearOffset).rgb);
        float nearBackward = TripLightSignal(ReadScene(shiftedUv - nearOffset).rgb);
        float crossSpread = TripLightSignal(ReadScene(shiftedUv + sideOffset).rgb) +
                            TripLightSignal(ReadScene(shiftedUv - sideOffset).rgb);
        float farTrail = TripLightSignal(ReadScene(shiftedUv - nearOffset * 2.25).rgb);
        float3 tintedTrail = nearForward * TripPalette(hue + 1.3) + nearBackward * TripPalette(hue - 1.3) +
                             0.58 * crossSpread * TripPalette(hue + 2.6) + 0.54 * farTrail * TripPalette(hue - 2.3);
        color += tintedTrail * (0.31 * lightTrails * protection * (1.0 - 0.89 * peak));
    }
    return saturate(color);
}

float3 RestoreDetail(float2 uv, float2 pixel, float3 scene)
{
    float2 dx = float2(pixel.x, 0.0);
    float2 dy = float2(0.0, pixel.y);
    float center = Luma(scene);
    float left = Luma(ReadScene(uv - dx).rgb);
    float right = Luma(ReadScene(uv + dx).rgb);
    float above = Luma(ReadScene(uv - dy).rgb);
    float below = Luma(ReadScene(uv + dy).rgb);
    float low = min(center, min(min(left, right), min(above, below)));
    float high = max(center, max(max(left, right), max(above, below)));
    float detail = center - 0.25 * (left + right + above + below);
    float midtones = smoothstep(0.025, 0.12, center) * (1.0 - smoothstep(0.63, 0.94, high));
    float edges = smoothstep(0.012, 0.065, high - low);
    float adjusted = clamp(center + EffectStrength * midtones * edges * detail, low, high);
    return saturate(scene + (adjusted - center));
}

// Reconstruct the original local brightness probes directly from the current and
// previous full-resolution copies. This preserves motion response without two extra passes.
float2 CaptureSceneProbe(float2 uv, float2 pixel)
{
    float2 offset = pixel * 1.2;
    float3 topLeft = ReadScene(uv - offset).rgb;
    float3 bottomRight = ReadScene(uv + offset).rgb;
    float3 topRight = ReadScene(uv + offset * float2(1.0, -1.0)).rgb;
    float3 bottomLeft = ReadScene(uv + offset * float2(-1.0, 1.0)).rgb;
    float luma = Luma(topLeft + topRight + bottomLeft + bottomRight) * 0.25;
    float highlights = max(max(HighlightLevel(topLeft), HighlightLevel(topRight)),
                           max(HighlightLevel(bottomLeft), HighlightLevel(bottomRight)));
    return float2(luma, highlights);
}

float DetectMotion(float2 uv, float2 pixel, float luma)
{
    uint width, height;
    PreviousSource.GetDimensions(width, height);
    if (width == 0 || height == 0) return 0.0;

    float2 offset = pixel * 1.2;
    float3 topLeft = PreviousSource.SampleLevel(LinearClamp, uv - offset, 0.0).rgb;
    float3 bottomRight = PreviousSource.SampleLevel(LinearClamp, uv + offset, 0.0).rgb;
    float3 topRight = PreviousSource.SampleLevel(LinearClamp, uv + offset * float2(1.0, -1.0), 0.0).rgb;
    float3 bottomLeft = PreviousSource.SampleLevel(LinearClamp, uv + offset * float2(-1.0, 1.0), 0.0).rgb;
    float historyLuma = Luma(topLeft + topRight + bottomLeft + bottomRight) * 0.25;
    return smoothstep(0.012, 0.20, abs(luma - historyLuma));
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

float2 CameraPixel()
{
    float height = min(Screen.y, 480.0);
    float width = Screen.y > 480.0 ? floor(Screen.x * height / Screen.y + 0.5) : Screen.x;
    return rcp(max(float2(width, height), 1.0));
}

float FieldStamp()
{
    return floor(max(0.0, Screen.z) * 59.94) + 1.0;
}

bool HistoryIsContinuous(float previousStamp, float stamp)
{
    return previousStamp >= 1.0 && stamp >= previousStamp && stamp - previousStamp <= 1.0 &&
           Screen.w <= 0.028;
}

float4 ReadFieldPoint(Texture2D<float4> fieldTexture, float2 uv)
{
    uint width, height;
    fieldTexture.GetDimensions(width, height);
    if (width == 0 || height == 0) return 0.0;
    int2 size = int2(width, height);
    int2 pixel = clamp(int2(floor(uv * size)), int2(0, 0), size - 1);
    return fieldTexture.Load(int3(pixel, 0));
}

float4 PSCaptureCamcorder(FullscreenOutput input) : SV_Target
{
    float2 uv = input.UV;
    float2 pixel = CameraPixel();
    float2 offset = pixel * float2(0.43, 0.40);
    float3 center = ReadScene(uv).rgb;
    float3 topLeft = ReadScene(uv - offset).rgb;
    float3 bottomRight = ReadScene(uv + offset).rgb;
    float3 topRight = ReadScene(uv + offset * float2(1.0, -1.0)).rgb;
    float3 bottomLeft = ReadScene(uv + offset * float2(-1.0, 1.0)).rgb;
    float y = Luma(center * 0.40 + (topLeft + topRight + bottomLeft + bottomRight) * 0.15);

    float2 wider = pixel * float2(1.55, 0.55);
    float3 color = (ReadScene(uv + wider).rgb +
                    ReadScene(uv - wider).rgb +
                    ReadScene(uv + wider * float2(1.0, -1.0)).rgb +
                    ReadScene(uv + wider * float2(-1.0, 1.0)).rgb) * 0.175 + center * 0.30;
    float peak = max(HighlightLevel(center),
                     max(max(HighlightLevel(topLeft), HighlightLevel(topRight)),
                         max(HighlightLevel(bottomLeft), HighlightLevel(bottomRight))));
    return float4(y, TapeChroma(color), peak);
}

float4 PSAssembleCamcorder(FullscreenOutput input) : SV_Target
{
    float current = CameraSignal.SampleLevel(LinearClamp, input.UV, 0.0).r;
    float4 previous = ReadFieldPoint(PreviousField, input.UV);
    float stamp = FieldStamp();
    if (Extra <= 0.0 || !HistoryIsContinuous(previous.a, stamp) ||
        abs(current - previous.g) >= 0.30)
        return float4(current, current, 0.0, stamp);

    if (stamp == previous.a)
        return float4(previous.r, current, previous.b, stamp);

    float rowParity = frac(floor(input.Position.y) * 0.5) * 2.0;
    float fieldParity = frac((stamp - 1.0) * 0.5) * 2.0;
    if (rowParity == fieldParity)
        return float4(current, current, 0.0, stamp);
    return float4(previous.r, current, 1.0, stamp);
}

float3 ReconstructTape(float2 uv, float2 pixel, float3 original,
                       float3 nearLeft, float3 nearRight, float time, float field)
{
    const bool classic = EffectKind == Classic;
    float luma = Luma(original);
    float nearLeftLuma = Luma(nearLeft);
    float nearRightLuma = Luma(nearRight);
    float edge = max(abs(nearLeftLuma - luma), abs(nearRightLuma - luma));
    float protect = smoothstep(0.072, 0.28, edge);
    float wear = sqrt(saturate(SignalWear));
    float tapeWidth = lerp(864.0, 544.0, wear);
    float2 tapePixel = float2(max(pixel.x, 1.0 / tapeWidth), max(pixel.y, 1.0 / 480.0));
    float2 tapeCoordinate = uv / tapePixel;
    float scanLine = floor(tapeCoordinate.y);
    float2 current;
    float motion;
    [branch]
    if (EffectKind == Camcorder)
    {
        float4 signal = CameraSignal.SampleLevel(LinearClamp, uv, 0.0);
        float4 previous = ReadFieldPoint(PreviousField, uv);
        current = signal.ra;
        motion = smoothstep(0.012, 0.20, abs(signal.r - previous.g)) *
                 (HistoryIsContinuous(previous.a, FieldStamp()) ? 1.0 : 0.0);
    }
    else
    {
        current = CaptureSceneProbe(uv, pixel);
        motion = DetectMotion(uv, pixel, current.x);
    }
    float lampCore = smoothstep(0.55, 0.88, HighlightLevel(original));
    float nearbyPeak = max(current.y, max(HighlightLevel(nearLeft), HighlightLevel(nearRight)));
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
    if (BottomVhsLines < 0.5)
    {
        tracking = 0.0;
        rollingDropout = 0.0;
    }
    float horizontalError = baseError * timingBand * (0.58 + motion * lerp(2.7, 5.6, wear)) * (classic ? 1.0 : LineJitter) +
                            trackingPhase * tracking * TrackingStrength * 7.0 +
                            (trackingPhase * 11.0 + baseError * 7.0) * rollingDropout;
    float jitterX = horizontalError * tapePixel.x * screenInset * (1.0 - max(protect * 0.78, preserveLamp));
    float2 jitter = float2(jitterX, 0.0);

    // Soft detail goes through a narrower luma bandwidth. Sharp edges keep
    // most of the original bandwidth, and a small black pedestal lifts shadows.
    float2 row = uv + jitter;
    float wideLeft = Luma(ReadScene(row - tapePixel * float2(2.75, 0.12)).rgb);
    float wideRight = Luma(ReadScene(row + tapePixel * float2(2.75, 0.12)).rgb);
    float3 shifted = ReadScene(row).rgb;
    float localLuma = Luma(shifted);
    float blurred = localLuma * 0.32 + (nearLeftLuma + nearRightLuma) * 0.20 +
                    (wideLeft + wideRight) * 0.14;
    float lowContrastSoftness = lerp(0.70 + 0.26 * wear, 0.16, protect);
    float tapeLuma = lerp(localLuma, blurred, lowContrastSoftness * (classic ? 1.0 : Softness));
    float blackPedestal = smoothstep(0.003, 0.033, tapeLuma) *
                          (1.0 - smoothstep(0.08, 0.32, tapeLuma));
    tapeLuma += blackPedestal * lerp(0.008, 0.019, wear);

    // The color signal trails luma at different phases on three lines.
    float fieldParity = frac((scanLine + field) * 0.5) * 2.0 - 1.0;
    float delay = lerp(1.25, 3.10, wear) + lerp(0.25, 1.05, wear) * fieldParity + baseError * 1.2;
    float2 colorCenter = row - float2(delay * tapePixel.x, 0.0);
    float2 colorLine = TapeChroma(ReadScene(colorCenter).rgb);
    float2 colorAbove = TapeChroma(ReadScene(colorCenter - tapePixel * float2(1.7, 1.0)).rgb);
    float2 colorBelow = TapeChroma(ReadScene(colorCenter - tapePixel * float2(3.9, -1.0)).rgb);
    float2 colorTail = TapeChroma(ReadScene(colorCenter - tapePixel * float2(6.2, 0.0)).rgb);
    float2 bled = colorLine * float2(0.36, 0.44) + colorAbove * float2(0.23, 0.18) +
                  colorBelow * float2(0.22, 0.19) + colorTail * float2(0.19, 0.19);
    float2 chroma = lerp(TapeChroma(shifted), bled, saturate(lerp(0.84, 0.39, protect) * (classic ? 1.0 : ChromaBleed)));
    chroma *= lerp(0.92, 0.65, wear) + 0.08 * smoothstep(0.05, 0.61, luma);

    float darkTexture = smoothstep(0.010, 0.083, luma) * (1.0 - smoothstep(0.18, 0.55, luma));
    float broadMottle = Noise(tapeCoordinate / float2(13.0, 4.0) + float2(field * 0.063, 0.0), 43.0);
    float fineMottle = Noise(tapeCoordinate / float2(5.4, 1.35) - float2(field * 0.31, 0.0), 71.0);
    float mottle = broadMottle * 0.69 + fineMottle * 0.31 - 0.5;
    tapeLuma += mottle * (0.14 * darkTexture * TextureStrength) * (1.0 - protect * 0.60);
    chroma += float2(mottle * 0.15, (fineMottle - broadMottle) * 0.13) *
              darkTexture * TextureStrength;

    float scanlineSpacing = max(2.0 * pixel.y, 1.0 / 420.0);
    float linePattern = 0.5 + 0.5 * cos((uv.y - 0.5 * pixel.y) * (6.2831853 / scanlineSpacing));
    tapeLuma *= 1.0 - (classic ? 0.0 : Scanlines) * linePattern;

    float dropout = smoothstep(0.60, 0.93, Noise(float2(tapeCoordinate.x * 0.019, scanLine), field * 0.07));
    float trackingNoise = (trackingPhase * 0.043 + dropout * 0.034) * tracking * TrackingStrength +
                          (trackingPhase * 0.072 + dropout * 0.082) * rollingDropout;
    tapeLuma += trackingNoise * (1.0 - protect * 0.76);
    chroma += float2(-0.32, 0.21) * trackingNoise;
    return lerp(DecodeTape(tapeLuma, chroma), original, preserveLamp);
}

float3 GradePicture(float3 color, float2 uv, float2 pixel, float field)
{
    float2 grainPixel = max(pixel, float2(1.0 / 1280.0, 1.0 / 720.0)) * max(GrainSize, 1.0);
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
    return (saturated + tint) * (1.0 - falloff);
}

float3 ApplyCamcorderSignal(float2 uv, float3 picture, float3 original,
                            float3 nearLeft, float3 nearRight)
{
    float4 camera = CameraSignal.SampleLevel(LinearClamp, uv, 0.0);
    float originalY = Luma(original);
    float edge = max(abs(Luma(nearLeft) - originalY), abs(Luma(nearRight) - originalY));
    float edgeProtect = smoothstep(0.055, 0.23, edge);
    float bright = max(smoothstep(0.64, 0.92, HighlightLevel(original)),
                       smoothstep(0.72, 0.94, camera.a) * 0.75);
    float sdAmount = saturate(SdAmount);
    float y = lerp(Luma(picture), camera.r, sdAmount * (1.0 - 0.82 * edgeProtect) * (1.0 - 0.90 * bright));
    float2 chroma = lerp(TapeChroma(picture), camera.gb,
                         sdAmount * (1.0 - 0.58 * edgeProtect) * (1.0 - 0.82 * bright));

    float4 held = ReadFieldPoint(CurrentField, uv);
    float movement = abs(camera.r - held.r);
    float usableMotion = smoothstep(0.012, 0.045, movement) * (1.0 - smoothstep(0.16, 0.28, movement));
    float weave = Extra * held.b * usableMotion * (1.0 - 0.82 * bright) * (1.0 - 0.54 * edgeProtect);
    y += (held.r - camera.r) * weave;
    return DecodeTape(y, chroma);
}

float3 FinishCamcorder(float2 uv, float3 color, float3 original)
{
    float cameraResponse = saturate(CameraResponse);
    float haloStrength = clamp(HaloStrength, 0.0, 0.35);
    float3 positive = max(color, 0.0);
    float y = Luma(positive);
    float low = smoothstep(0.005, 0.058, y) * (1.0 - smoothstep(0.22, 0.47, y));
    float lift = 0.014 * low;
    float peak = HighlightLevel(positive);
    float shoulder = max(0.0, peak - 0.70) * smoothstep(0.70, 1.04, peak) * 0.145;
    float blue = smoothstep(0.015, 0.18, positive.b - positive.r);
    float3 cool = float3(-0.007, 0.000, 0.012) * low * (0.45 + 0.55 * blue);
    float deepest = 1.0 - smoothstep(0.025, 0.18, y);
    float3 neutralShadows = (y.xxx - positive) * (0.32 * deepest);
    float3 warm = float3(0.016, 0.004, -0.011) * smoothstep(0.57, 0.94, peak);

    float3 exposed = color + cameraResponse * (lift - shoulder + cool + neutralShadows + warm);
    if (haloStrength <= 0.0)
        return exposed;

    float2 spread = CameraPixel() * float2(1.10, 0.82);
    float2 mirroredSpread = spread * float2(-1.0, 1.0);
    float4 nearbyPeaks = float4(CameraSignal.SampleLevel(LinearClamp, uv - spread, 0.0).a,
                                CameraSignal.SampleLevel(LinearClamp, uv + spread, 0.0).a,
                                CameraSignal.SampleLevel(LinearClamp, uv - mirroredSpread, 0.0).a,
                                CameraSignal.SampleLevel(LinearClamp, uv + mirroredSpread, 0.0).a);
    float nearby = dot(smoothstep(0.80, 0.99, nearbyPeaks), float4(0.25, 0.25, 0.25, 0.25));
    float core = smoothstep(0.72, 0.98, HighlightLevel(original));
    float halo = max(0.0, nearby - 0.72 * core) * (1.0 - 0.65 * core);
    return exposed + float3(1.0, 0.91, 0.79) * (haloStrength * halo);
}

float2 WeatherSeed(float2 id)
{
    float3 q=frac(id.xyx*float3(.1031,.103,.0973));
    q+=dot(q,q.yzx+33.33);
    return frac((q.xx+q.yz)*q.zy);
}

float3 LensWater(float2 coord, float scale, float time)
{
    float2 tile=coord*scale;
    float2 id=floor(tile);
    float2 rand=WeatherSeed(id);
    float age=frac(time*(.09+.18*rand.y)+rand.x);
    float2 d=frac(tile)-.5-(rand-.5)*.57;
    d.y-=.12*(age*age-.5);
    d.x+=.018*sin(rand.y*59.+age*4.);
    d/=float2(.055,.078)*(.4+rand.x);
    float r=dot(d,d);
    float weight=(1.-smoothstep(.68,1.,r))*smoothstep(0,.1,age)*(1.-smoothstep(.69,1.,age));
    return float3(d*weight,weight);
}



// Weather uses t2 for the reversed-Z copy. HUD mattes bind only in the composite pass.
float EyeZ(float2 uv)
{
    uv.y=1-uv.y;
    float raw=HudBlackMatte.Load(int3(clamp(uv*Screen.xy,0,Screen.xy-1),0)).r;
    return LineJitter/max(.000001,raw+(1-raw)*LineJitter/TrackingStrength);
}
float3 EyePos(float2 uv,float2 scale)
{
    return float3((uv-.5)*scale,1)*EyeZ(uv);
}
// Use the real rear plate mount instead of clipping bright pixels across the screen.
float PlateMask(float2 s,float2 scale)
{
    if(RearPlate.w<.5)return 0;
    float2 d=((s-.5)*scale*RearPlate.z-RearPlate.xy)/float2(.23,.135);
    return 1-smoothstep(.87,1.52,length(d));
}
float WaterField(float2 p)
{
    float2 cell=floor(p),t=frac(p);
    t=t*t*(3-2*t);
    return lerp(lerp(WeatherSeed(cell).x,WeatherSeed(cell+float2(1,0)).x,t.x),
                lerp(WeatherSeed(cell+float2(0,1)).x,WeatherSeed(cell+1).x,t.x),t.y);
}
float3 WetRoad(float2 uv,float3 base)
{
    float2 scale=SignalWear*float2(2*Screen.x/Screen.y,-2);
    float3 pos=EyePos(uv,scale);
    if(pos.z<.4 || pos.z>95)return base;
    // Local contact shade under the rear bumper. Use the actual plate and
    // road plane, independent of neon colour and screen resolution.
    float roadHeight=dot(pos,WorldHudRight.xyz)-WorldHudRight.w;
    float planeValid=dot(WorldHudRight.xyz,WorldHudRight.xyz);
    if(RearPlate.w>.5 && planeValid>.5 && roadHeight>.045 && roadHeight<.56){
        float3 relative=pos-RearPlate.xyz;
        float below=-dot(relative,WorldHudRight.xyz);
        float longitudinal=abs(dot(relative,VehicleAxis.xyz));
        float shade=smoothstep(.03,.105,below)*(1-smoothstep(.25,.55,longitudinal))
                    *(1-smoothstep(.81,1.04,length(relative)))
                    *smoothstep(.045,.095,roadHeight)*(1-smoothstep(.37,.56,roadHeight));
        float peakShade=max(base.r,max(base.g,base.b));
        shade*=1-smoothstep(.26,.46,peakShade);
        if(shade>0) return base*(1-.69*shade*Vignette);
    }
    if(pos.z<1.6)return base;
    float2 dx=float2(2/Screen.x,0),dy=float2(0,2/Screen.y);
    float3 right=EyePos(uv+dx,scale)-pos,left=pos-EyePos(uv-dx,scale);
    float3 down=EyePos(uv+dy,scale)-pos,up=pos-EyePos(uv-dy,scale);
    float3 n=normalize(cross(abs(right.z)<abs(left.z)?right:left,abs(down.z)<abs(up.z)?down:up));
    float3 vertical=WorldHudLeft.xyz;
    float incline=abs(dot(n,vertical));
    if(!(incline>.89) || dot(pos,vertical)>-.16)return base;
    float3 delta=pos-VehicleCenter.xyz;
    float3 flatAxis=VehicleAxis.xyz-vertical*dot(VehicleAxis.xyz,vertical);
    float3 along=flatAxis*rsqrt(max(.001,dot(flatAxis,flatAxis)));
    float2 local=float2(dot(delta,cross(vertical,along)),dot(delta,along));
    // c9 is the camera-space asphalt plane in the weather pass.
    float heightError=abs(roadHeight);
    float ground=(1-smoothstep(.026,.068,heightError))*smoothstep(.95,.995,abs(dot(n,WorldHudRight.xyz)));
    float nearCar=VehicleCenter.w*(1-smoothstep(2.2,5.5,length(local)));
    if(nearCar>0 && planeValid>.5 && abs(local.x)<1.12 && abs(local.y)<2.65 &&
       (ground<=0 || roadHeight>.045))return base;
    if(nearCar>0 && ExteriorLight.w>0 && ground>0){
        float3 hue=ExteriorLight.rgb/max(.001,max(ExteriorLight.r,max(ExteriorLight.g,ExteriorLight.b)));
        // Independent, tapered light strips under the sills and bumpers.
        float rear=RearPlate.w>.5 ? clamp(dot(VehicleCenter.xyz-RearPlate.xyz,along),1.65,2.52) : 2.12;
        float x=abs(local.x);
        float endDist=local.y<0 ? rear : 2.05;
        float y=abs(local.y);
        float sideDist=(x-.765)/.305;
        float side=exp2(-1.6*sideDist*sideDist)*(1-smoothstep(endDist-.92,endDist-.07,y));
        float barDist=(y-endDist+.105)/.39;
        float bar=exp2(-1.6*barDist*barDist)*(1-smoothstep(.35,1.02,x));
        float footprint=(side+bar-side*bar)*(1-smoothstep(1.04,1.32,x))*
                        (1-smoothstep(endDist+.22,endDist+.52,y));
        float energy=ExteriorLight.w/(ExteriorLight.w+6);
        float grain=WeatherSeed(floor(local*75)).x;
        float falloff=ground*footprint*nearCar*smoothstep(.89,.99,incline);
        base+=lerp(hue,hue*hue,.63)*falloff*energy*Vignette*(.14+.205*VehicleAxis.w)*(.76+.24*grain)*(1-saturate(base));
    }
    float wet=0;
    [branch] if(WetCoverage.x>0){
        float2 world=float2(dot(pos,RoadX.xyz)+RoadX.w,dot(pos,RoadZ.xyz)+RoadZ.w);
        float2 q=float2(world.x*.8-world.y*.6,world.x*.6+world.y*.8);
        float f=.58*WaterField(q*.72)+.27*WaterField(world*1.82)+.15*WaterField(q*5.3);
        float edge=.81-.28*WetCoverage.x;
        wet=WetCoverage.x*smoothstep(edge-.075,edge+.097,f)*smoothstep(.90,.985,incline)*(1-smoothstep(32.,58.,pos.z));
        base*=1-.12*wet;
    }
    if(Vignette<=0)return base;
    float3 dir=reflect(normalize(pos),n);
    if(dir.z<.05 || dot(dir,vertical)<.015)return base;
    float last=.08;
    float noise=WeatherSeed(floor(uv*Screen.xy)).x;
    [loop] for(int k=1;k<=int(TapeStrength);k++)
    {
        float a=(k-.35*noise)/TapeStrength;
        float dist=.1+3*a+55*a*a*a;
        float3 p=pos+dir*dist;
        float2 s=.5+p.xy/(scale*p.z);
        if(any(s<.003)||any(s>.997))break;
        float dz=p.z-EyeZ(s);
        if(dz>0 && dz<dist-last+.45){
            [unroll] for(int b=0;b<4;b++){
                float mid=(last+dist)*.5;
                p=pos+dir*mid;
                s=.5+p.xy/(scale*p.z);
                if(p.z>EyeZ(s))dist=mid;else last=mid;
            }
            if(abs(p.z-EyeZ(s))>.6)break;
            float2 edge=min(s,1-s);
            float fade=saturate(min(edge.x,edge.y)*12)*smoothstep(.89,.99,incline);
            float2 blur=(1-.46*wet)*float2(.0013,.0055)*(1+min(dist,12)*.075)*(1.55-.55*VehicleAxis.w);
            float3 lit=ReadScene(s).rgb*.24;
            lit+=.19*(ReadScene(s+blur).rgb+ReadScene(s-blur).rgb);
            lit+=.13*(ReadScene(s+float2(-blur.x,2*blur.y)).rgb+ReadScene(s-float2(-blur.x,2*blur.y)).rgb);
            lit+=.06*(ReadScene(s+float2(0,3.8*blur.y)).rgb+ReadScene(s-float2(0,3.8*blur.y)).rgb);
            float mask=PlateMask(s,scale);
            float nearBody=nearCar*(1-smoothstep(1.0,2.4,abs(p.z-VehicleCenter.z)));
            float peak=max(lit.r,max(lit.g,lit.b));
            float neutral=min(lit.r,min(lit.g,lit.b))/max(.001,peak);
            float glare=nearBody*smoothstep(.48,.89,neutral)*smoothstep(.42,.93,peak);
            lit*=1-.83*glare;
            fade*=1-.985*mask;
            lit/=1+peak*(.18+.28*nearBody);
            float fresnel=.15+.85*pow(saturate(1-abs(dot(normalize(pos),n))),3);
            float reflectivity=fade*fresnel*Vignette*(.33+.67*saturate(HighlightLevel(lit)*2));
            float3 reflected=lerp(base,lit,saturate(reflectivity*(.93+.59*wet)));
            return max(base*(.91-.09*wet),reflected);
        }
        last=dist;
    }
    return base;
}
// Intersect the view ray with the actual fitted front pane in metres.
float FrontPane(float2 uv,out float2 local)
{
    local=0;
    if(PaneCenter.w<.5 || StudioPanel.x<.5)return 0;
    float3 ray=float3((uv-.5)*float2(2*Screen.x/Screen.y,-2)*SignalWear,1);
    float3 normal=cross(PaneRight.xyz,PaneUp.xyz);
    float den=dot(normal,ray);
    if(abs(den)<.085)return 0;
    float z=dot(PaneCenter.xyz,normal)/den;
    if(z<=.045||z>3.2)return 0;
    float3 rel=ray*z-PaneCenter.xyz;
    local=float2(dot(rel,PaneRight.xyz),dot(rel,PaneUp.xyz));
    float2 q=local/float2(PaneRight.w,PaneUp.w);
    float width=.92-.16*saturate(.5+.5*q.y);
    float upper=.85-.085*q.x*q.x;
    float mask=(1-smoothstep(width-.055,width,abs(q.x)))*smoothstep(-.92,-.85,q.y)*(1-smoothstep(upper-.06,upper,q.y));
    // Protect the mirror even if a separate cockpit camera omits its depth.
    mask*=1-(1-smoothstep(.23,.31,abs(q.x)))*smoothstep(.19,.30,q.y);
    return mask*smoothstep(z+.03,z+.095,EyeZ(uv));
}
float3 Sweep(float2 local,float pivot)
{
    float2 p=local-float2(pivot*PaneRight.w,-.864*PaneUp.w);
    float reach=min(.89*PaneRight.w,1.31*PaneUp.w);
    float angle=atan2(p.y,p.x+.00001);
    float phase=WorldHudLeft.w;
    float t=.5-.5*cos(6.283185*phase);
    float a=.035+1.39*t;
    float2 axis=float2(cos(a),sin(a));
    float r=length(p);
    float inside=smoothstep(.19,.22,r/reach)*(1-smoothstep(.975,1.,r/reach));
    float f=saturate((angle-.035)/1.39);
    float when=acos(clamp(1-2*f,-1,1))/6.283185;
    float age=frac(phase-(phase>=1-when?1-when:when))/max(.001,Softness);
    float clear=inside*step(.035,angle)*step(angle,1.425)*exp(-age*1.65);
    float side=dot(p,float2(-axis.y,axis.x));
    float along=dot(p,axis)/reach;
    float rubber=(1-smoothstep(.003,.005,abs(side)))*smoothstep(.18,.22,along);
    float arm=1-smoothstep(.002,.0035,abs(side-.009*sin(5*along)));
    float blade=max(rubber,arm*(1-smoothstep(.52,.57,along)))*step(0,along)*(1-smoothstep(.984,1.,along));
    return float3(clear,blade,clear*ChromaBleed*(.5+.5*sin(r*520)));
}
float3 WeatherOptics(float2 uv,float3 rgb,float time)
{
    bool ice=Exposure>.5;
    bool cabin=Contrast>.5;
    float2 aspect=float2(Screen.x/Screen.y,1);
    float2 coord=(uv-.5)*aspect;
    float2 border=abs(uv-.5)*2;
    // Winter has no lens overlay.
    float strength=EffectStrength;
    float lens=Saturation*strength;
    float haze=strength*(.35+.65*ColorTemperature);
    float3 light=0;
    [unroll] for(int i=0;i<8;i++)
    {
        float a=i*2.399963;
        float2 offset=float2(cos(a),sin(a))*(.002+.00165*i)/aspect;
        float3 c=ReadScene(uv+offset).rgb;
        light+=c*smoothstep(.43,1.,HighlightLevel(c));
    }
    light*=.125;
    float3 tone=ice?float3(.77,.86,1.):float3(.67,.83,.88);
    float3 base=rgb*lerp(1.,ice?float3(.96,.99,1.04):float3(.89,.95,.98),strength);
    base+=light*tone*haze*.36*HighlightProtection;
    float horizon=1.-smoothstep(.06,.39,abs(uv.y-.44));
    base+=tone*horizon*(1-saturate(Luma(base)))*haze*(ice?.042:.016);
    if(ice) return base;
    [branch] if(StudioPanel.x>0 && (Vignette>0 || WetCoverage.x>0))base=WetRoad(uv,base);
    float2 local=0;
    float mask=.42;
    float3 sweep=0;
    [branch] if(cabin){
        mask=FrontPane(uv,local);
        if(mask<=0)return base;
        if(Softness>0 && strength>0){
            sweep=max(Sweep(local,-.71),Sweep(local,-.06))*mask;
            mask*=1-sweep.x;
        }
    }
    float3 bead=LensWater(coord,13.,time)+.62*LensWater(coord+3.1,29.,time*1.6);
    float amount=saturate(bead.z)*mask*lens;
    [branch] if(amount>.001)
    {
        float3 refracted=ReadScene(uv-bead.xy*.029/aspect).rgb;
        float rim=saturate(dot(bead.xy,float2(-.45,-.91)));
        float shine=pow(rim,4)*(.16+.84*HighlightLevel(refracted+light));
        base=lerp(base,refracted*.85+shine+light*.37,amount);
    }
    base+=sweep.z*lens*(.011+.12*light);
    return lerp(base,float3(.018,.021,.024),sweep.y*.94);
}

float3 MidnightBright(float3 c)
{
    return c * smoothstep(.36,.91,HighlightLevel(c));
}

// Short red smear behind taillights, cooler shadow separation and warm roadway lights.
float3 MidnightGrade(float2 uv,float2 px,float3 original)
{
    float2 sd=px*max(1.0,Screen.y/430.0);
    float2 halfStep=sd*Softness*.82;
    float3 a=ReadScene(uv-halfStep).rgb;
    float3 b=ReadScene(uv+halfStep).rgb;
    float3 c=ReadScene(uv+halfStep*float2(1,-1)).rgb;
    float3 d=ReadScene(uv+halfStep*float2(-1,1)).rgb;
    float3 base=lerp(original,(a+b+c+d)*.25,Softness*.82);
    float2 dx=float2(sd.x*ChromaBleed,0);
    float3 left=ReadScene(uv-dx*2.6).rgb;
    float3 right=ReadScene(uv+dx*1.4).rgb;
    float3 chroma=(left+right)*.5-base;
    base=max(0,base+(chroma-Luma(chroma))*saturate(ChromaBleed*.56));
    float3 glow=0;
    [unroll] for(int i=0;i<8;i++){
        float angle=i*2.399963;
        float2 spread=float2(cos(angle)*1.28,sin(angle))*(1.25+.89*i);
        glow+=MidnightBright(ReadScene(uv+spread*sd).rgb);
    }
    glow=glow*.125;
    float3 prior=PreviousSource.SampleLevel(LinearClamp,uv,0).rgb;
    float3 trail=MidnightBright(prior)*saturate(1-14*Screen.w);
    float red=0;
    [unroll] for(int j=1;j<=4;j++){
        float3 s=ReadScene(uv+float2(sd.x*j*2.3,0)).rgb;
        red+=max(0,s.r-max(s.g,s.b))*(5-j)*.1;
    }
    float3 x=base*exp2(Exposure);
    float y=Luma(x);
    float shadow=(1-smoothstep(.085,.51,y))*smoothstep(.002,.085,y);
    float3 tint=lerp(float3(-.034,.027,.065),float3(-.026,.057,-.016),.5+.5*ColorTemperature);
    x=max(0,x+(tint+.062*HighlightProtection)*shadow);
    float warm=smoothstep(.1,.49,y)*(1-smoothstep(.68,.99,y))*smoothstep(-.12,.08,base.r-base.b);
    x*=1+warm*TapeStrength*float3(.29,.14,-.44);
    x=max(0,(x-.185)*Contrast+.185);
    x=max(0,lerp(Luma(x).xxx,x,Saturation));
    x+=(glow*1.18+.14*MidnightBright(base))*CameraResponse;
    x+=TextureStrength*(max(0,trail-MidnightBright(base)) + float3(red*1.55,red*.028,red*.009));
    float2 p=uv*2-1;
    x*=1-Vignette*smoothstep(.28,1.72,dot(p,p));
    float3 peak=max(x-.78,0);
    return saturate(min(x,.78)+peak/(1+peak*4.0));
}

float4 PSMain(FullscreenOutput input) : SV_Target
{
    float2 uv = input.UV;
    float4 original = ReadScene(uv);
    if (EffectStrength <= 0.0 && EffectKind!=6.0) return original;

    bool panelVisible = all(Panel.zw > Panel.xy);
    if (panelVisible && all(uv >= Panel.xy) && all(uv <= Panel.zw))
        return original;

    float2 pixel = rcp(max(Screen.xy, 1.0));
    float time = max(Screen.z, 0.0);
    [branch]
    if (EffectKind == 7.0) {
        float3 c=original.rgb;
        float y=dot(c,float3(.2126,.7152,.0722));
        float3 film=Extra==1?float3(.964,1,1.048):Extra==2?float3(.981,1.018,1.065):float3(1.024,1,.982);
        float3 preset=Extra==1?float3(-.04,1.042,.93):Extra==2?float3(.13,.967,.81):float3(.04,1.024,1.022);
        c*=exp2(.5*(Exposure+preset.x))*film*float3(TapeStrength,Softness,ChromaBleed)*(1+float3(ColorTemperature,-HighlightProtection,-ColorTemperature)*.16);
        c+=float3(LineJitter,TrackingStrength,SignalWear)*(1-smoothstep(.04,.52,y))*saturate(y*16)+float3(Scanlines,FineGrain,GrainSize)*smoothstep(.42,1,y);
        c=saturate((c-.32)*Contrast*preset.y+.32);
        c+=Vignette*c*(1-c)*(2*c-1);
        c=lerp(dot(c,float3(.2126,.7152,.0722)).xxx,c,Saturation*preset.z);
        return float4(lerp(original.rgb,saturate(c),saturate(EffectStrength)),original.a);
    }
    [branch]
    if (EffectKind == 6.0) return float4(saturate(WeatherOptics(uv,original.rgb,time)),original.a);
    [branch]
    if (EffectKind == 5.0) return float4(lerp(original.rgb, MidnightGrade(uv,pixel,original.rgb),EffectStrength),original.a);
    [branch]
    if (EffectKind == NightTrip)
        return float4(lerp(original.rgb, ApplyNightTrip(uv, pixel, time), EffectStrength), original.a);
    [branch]
    if (EffectKind == Detail)
        return float4(RestoreDetail(uv, pixel, original.rgb), original.a);

    float field = floor(frac(time / 256.0) * (256.0 * 59.94));
    float2 chromaOffset = pixel * float2(1.35, 0.38);
    float3 picture = original.rgb;
    float3 before = original.rgb;
    float3 after = original.rgb;
    if (TapeStrength > 0.0 || EffectKind == Camcorder)
    {
        before = ReadScene(uv - chromaOffset).rgb;
        after = ReadScene(uv + chromaOffset).rgb;
    }
    [branch]
    if (TapeStrength > 0.0)
    {
        float3 tape = saturate(ReconstructTape(uv, pixel, original.rgb, before, after, time, field));
        picture = lerp(original.rgb, tape, TapeStrength);
    }
    [branch]
    if (EffectKind == Classic)
        return float4(lerp(original.rgb, picture, EffectStrength), original.a);
    [branch]
    if (EffectKind == Camcorder && (SdAmount > 0.0 || Extra > 0.0))
        picture = ApplyCamcorderSignal(uv, picture, original.rgb, before, after);

    float3 graded = GradePicture(picture, uv, pixel, field);
    [branch]
    if (EffectKind == Camcorder)
        graded = FinishCamcorder(uv, graded, original.rgb);
    return float4(lerp(original.rgb, saturate(graded), EffectStrength), original.a);
}

float WorldHudSide(float2 uv, float2 start, float2 end)
{
    float2 along = (end - start) * Screen.xy;
    float2 delta = (uv - start) * Screen.xy;
    return (along.x * delta.y - along.y * delta.x) / max(length(along), 0.01);
}

float3 ToLinear(float3 encoded)
{
    return lerp(encoded / 12.92, pow(max((encoded + 0.055) / 1.055, 0.0), 2.4),
        step(0.04045, encoded));
}

float3 ToDisplay(float3 linearColor)
{
    return lerp(linearColor * 12.92, 1.055 * pow(max(linearColor, 0.0), 1.0 / 2.4) - 0.055,
        step(0.0031308, linearColor));
}

int3 UnityCapturePixel(float4 position)
{
    int2 pixel = int2(position.xy);
    // The game presents its Unity render-graph textures with Y reflected.
    // Reproduce that transform only when reading captured world or HUD targets.
    return int3(pixel.x, int(Screen.y) - 1 - pixel.y, 0);
}

float4 PSCopyCleanWorld(FullscreenOutput input) : SV_Target
{
    float4 world = Source.Load(UnityCapturePixel(input.Position));
    bool outputIsLinear = EffectStrength > 0.0;
    bool inputIsLinear = Exposure > 0.0;
    if (inputIsLinear && !outputIsLinear)
        world.rgb = ToDisplay(world.rgb);
    else if (!inputIsLinear && outputIsLinear)
        world.rgb = ToLinear(world.rgb);
    return world;
}

float4 PSCompositeHud(FullscreenOutput input) : SV_Target
{
    float2 uv = input.UV;
    int3 pixel = int3(int2(input.Position.xy), 0);
    float4 result = Source.Load(pixel);

    // The game preserves target alpha in some UI passes. Capture their RGB on
    // black and white in linear light to reconstruct the real color and coverage.
    if (Screen.w > 0.0)
    {
        int3 hudPixel = UnityCapturePixel(input.Position);
        float3 hud = HudBlackMatte.Load(hudPixel).rgb;
        float3 transmission = saturate(HudWhiteMatte.Load(hudPixel).rgb - hud);
        if (any(hud != 0.0) || any(transmission != 1.0))
        {
            bool outputIsLinear = EffectStrength > 0.0;
            float3 scene = outputIsLinear ? result.rgb : ToLinear(result.rgb);
            float3 composite = hud + scene * transmission;
            result.rgb = outputIsLinear ? composite : ToDisplay(composite);
        }
    }

    float coverage = 0.0;
    // Both native widgets are drawn outside the game's HUD render graph.
    if ((all(Panel.zw > Panel.xy) && all(uv >= Panel.xy) && all(uv <= Panel.zw)) ||
        (all(StudioPanel.zw > StudioPanel.xy) && all(uv >= StudioPanel.xy) && all(uv <= StudioPanel.zw)))
        coverage = 1.0;

    // World-space menu cards are part of the camera image, outside the stock UI texture.
    [branch]
    if (HasWorldHud > 0.0)
    {
        float4 distances = float4(
            WorldHudSide(uv, WorldHudLeft.xy, WorldHudLeft.zw),
            WorldHudSide(uv, WorldHudLeft.zw, WorldHudRight.xy),
            WorldHudSide(uv, WorldHudRight.xy, WorldHudRight.zw),
            WorldHudSide(uv, WorldHudRight.zw, WorldHudLeft.xy));
        float inside = max(min(min(distances.x, distances.y), min(distances.z, distances.w)),
            -max(max(distances.x, distances.y), max(distances.z, distances.w)));
        coverage = max(coverage, smoothstep(-2.0, 0.0, inside));
    }
    // Use the original pre-filter frame only for those regions. It already
    // contains any stock HUD overlapping them, so it must not receive it again.
    if (coverage > 0.0)
        result = lerp(result, PreviousSource.Load(pixel), coverage);
    return result;
}
