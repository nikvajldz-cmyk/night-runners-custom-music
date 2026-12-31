using System;

internal enum TapePreset
{
    Original,
    Handycam,
    StreetVhs,
    WornTape,
    MyTape
}

internal enum TapeEffect
{
    NightTrip,
    Detail,
    Classic,
    Camcorder,
    Studio,
    Midnight
}

internal enum TapeStackPreset
{
    Original,
    Handycam,
    StreetVhs,
    WornTape,
    Camcorder,
    NightTrip,
    Midnight
}

internal enum TapeParameter
{
    EffectStrength,
    Exposure,
    Contrast,
    Saturation,
    ColorTemperature,
    HighlightProtection,
    Vignette,
    TapeStrength,
    Softness,
    ChromaBleed,
    LineJitter,
    TrackingStrength,
    SignalWear,
    Scanlines,
    FineGrain,
    GrainSize,
    TextureStrength,
    SDAmount,
    CameraResponse,
    HaloStrength
}

internal readonly struct TapePanelBounds : IEquatable<TapePanelBounds>
{
    internal readonly float Left, Top, Right, Bottom;

    internal TapePanelBounds(float left, float top, float right, float bottom) =>
        (Left, Top, Right, Bottom) = (left, top, right, bottom);

    internal bool HasArea => Right > Left && Bottom > Top;
    public bool Equals(TapePanelBounds other) => Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
}

internal readonly record struct TapeHudPoint(float X, float Y);

internal readonly record struct TapeHudQuad(TapeHudPoint BottomLeft, TapeHudPoint TopLeft,
    TapeHudPoint TopRight, TapeHudPoint BottomRight)
{
    internal bool IsValid => BottomLeft != TopLeft && TopLeft != TopRight &&
        TopRight != BottomRight && BottomRight != BottomLeft;
}

internal sealed class TapeFrameSettings
{
    internal const int ConstantCount = 84;
    // Private world pass, excluded from the user-reorderable tape presets.
    internal const TapeEffect MountainPass=(TapeEffect)7;
    internal static TapeFrameSettings Mountain(int mode,MountainDetail mountain){
        var p=new float[TapePresets.Parameters.Length];
        for(int i=0;i<16;i++)p[i]=mountain.color[i].Value;
        return new TapeFrameSettings(MountainPass,p,mode);
    }
    internal const TapeEffect WeatherPass = (TapeEffect)6;
    internal static TapeFrameSettings Climate(int key)
    {
        var parameters=new float[TapePresets.Parameters.Length];
        parameters[0]=(key&127)*.01f;
        parameters[1]=(key&128)!=0?1:0;
        parameters[2]=(key&256)!=0?1:0;
        parameters[3]=((key>>9)&127)*.01f;
        parameters[4]=((key>>16)&127)*.01f;
        parameters[5]=((key>>23)&255)*.01f;
        return new TapeFrameSettings(WeatherPass,parameters,0);
    }
    private const int ParameterOffset = 4;
    private const int BottomVhsLinesOffset = 21;
    private const int PanelOffset = 24;
    private const int CamcorderOffset = 28;
    private const int BaseParameterCount = (int)TapeParameter.SDAmount;
    private readonly float[] values;
    private readonly TapePanelBounds panel;

    private TapeFrameSettings(TapeEffect effect, float[] values, float extra,
        TapePanelBounds panel = default, bool bottomVhsLines = true)
    {
        (Effect, this.values, Extra) = (effect, values, extra);
        (this.panel, BottomVhsLines) = (panel, bottomVhsLines);
    }

    internal TapeEffect Effect { get; }
    internal float Extra { get; }
    internal bool Enabled => this[TapeParameter.EffectStrength] > 0f;
    internal bool BottomVhsLines { get; }
    internal TapePanelBounds PanelBounds => panel;
    internal float this[TapeParameter key] => values[(int)key];

    internal TapeFrameSettings With(TapeParameter key, float value)
    {
        float bounded = TapePresets.Clamp(Effect, key, value);
        if (this[key] == bounded) return this;
        var updated = (float[])values.Clone();
        updated[(int)key] = bounded;
        return new TapeFrameSettings(Effect, updated, Extra, panel, BottomVhsLines);
    }

    internal TapeFrameSettings WithExtra(float value)
    {
        float bounded = TapePresets.ClampExtra(Effect, value);
        return bounded == Extra ? this : new TapeFrameSettings(Effect, values, bounded, panel, BottomVhsLines);
    }

    internal TapeFrameSettings WithBottomVhsLines(bool enabled) =>
        enabled == BottomVhsLines ? this : new TapeFrameSettings(Effect, values, Extra, panel, enabled);

    internal TapeFrameSettings WithPanel(TapePanelBounds bounds) =>
        panel.Equals(bounds) ? this : new TapeFrameSettings(Effect, values, Extra, bounds, BottomVhsLines);

    internal static TapeFrameSettings FromValues(TapeEffect effect, ReadOnlySpan<float> input, float extra = 0f)
    {
        var values = new float[TapePresets.Parameters.Length];
        if (input.Length != values.Length) throw new ArgumentException("Unexpected Night Tape Studio parameter count.", nameof(input));
        for (var i = 0; i < values.Length; i++) values[i] = TapePresets.Clamp(effect, (TapeParameter)i, input[i]);
        return new TapeFrameSettings(effect, values, TapePresets.ClampExtra(effect, extra));
    }

    internal void WriteShaderConstants(float elapsedSeconds, int width, int height, Span<float> destination)
    {
        Span<float> constants = destination[..ConstantCount];
        constants.Clear();
        constants[0] = width;
        constants[1] = height;
        constants[2] = elapsedSeconds;
        values.AsSpan(0, BaseParameterCount).CopyTo(constants[ParameterOffset..]);
        constants[BottomVhsLinesOffset] = BottomVhsLines ? 1f : 0f;
        constants[22] = (int)Effect;
        constants[23] = Extra;
        constants[PanelOffset] = panel.Left;
        constants[PanelOffset + 1] = panel.Top;
        constants[PanelOffset + 2] = panel.Right;
        constants[PanelOffset + 3] = panel.Bottom;
        values.AsSpan(BaseParameterCount).CopyTo(constants[CamcorderOffset..]);
    }
}

internal sealed class TapeStackFrame
{
    internal TapeStackFrame(TapeFrameSettings[] layers, bool protectHud = false, TapePanelBounds gearBounds = default,
        TapeHudQuad worldHudQuad = default, TapePanelBounds previewBounds = default) =>
        (Layers, ProtectHud, GearBounds, WorldHudQuad, PreviewBounds) = (layers, protectHud, gearBounds, worldHudQuad, previewBounds);
    internal TapeFrameSettings[] Layers { get; }
    internal bool ProtectHud { get; }
    internal TapePanelBounds GearBounds { get; }
    internal TapeHudQuad WorldHudQuad { get; }
    internal TapePanelBounds PreviewBounds { get; }
    internal bool Enabled => Layers.Length != 0;
}

internal static class TapePresets
{
    internal static readonly TapeParameter[] Parameters = Enum.GetValues<TapeParameter>();
    private static readonly TapeParameter[] MidnightParameters = { TapeParameter.EffectStrength, TapeParameter.Exposure, TapeParameter.Contrast, TapeParameter.Saturation, TapeParameter.ColorTemperature, TapeParameter.HighlightProtection, TapeParameter.TapeStrength, TapeParameter.Softness, TapeParameter.ChromaBleed, TapeParameter.CameraResponse, TapeParameter.TextureStrength, TapeParameter.Vignette };
    private static readonly TapeParameter[] NightTripParameters =
    {
        TapeParameter.EffectStrength, TapeParameter.Softness, TapeParameter.ChromaBleed,
        TapeParameter.TextureStrength, TapeParameter.HighlightProtection
    };
    private static readonly TapeParameter[] DetailParameters = { TapeParameter.EffectStrength };
    private static readonly TapeParameter[] ClassicParameters =
    {
        TapeParameter.EffectStrength, TapeParameter.TapeStrength, TapeParameter.TextureStrength,
        TapeParameter.TrackingStrength, TapeParameter.HighlightProtection, TapeParameter.SignalWear
    };
    private static readonly float[] StudioDefaults =
    {
        1f, 0f, 1f, 1f, 0f, .85f, 0f, .85f, 1f, 1f, 1f, .5f, .22f, 0f, .15f, 1.5f, .24f,
        .46f, .55f, .08f
    };
    private static readonly (float min, float max)[] Allowed =
    {
        (0f, 1f), (-1.5f, 1.5f), (.5f, 1.5f), (0f, 1.6f), (-1f, 1f), (0f, 1f), (0f, .5f),
        (0f, 1f), (0f, 1f), (0f, 2f), (0f, 1.5f), (0f, 1f), (0f, 1f), (0f, .25f), (0f, 1f), (1f, 4f), (0f, .6f),
        (0f, 1f), (0f, 1f), (0f, .35f)
    };

    internal static ReadOnlySpan<TapeParameter> EditableParameters(TapeEffect effect) => effect switch
    {
        TapeEffect.Midnight => MidnightParameters,
        TapeEffect.NightTrip => NightTripParameters,
        TapeEffect.Detail => DetailParameters,
        TapeEffect.Classic => ClassicParameters,
        TapeEffect.Camcorder => Parameters,
        _ => Parameters.AsSpan(0, (int)TapeParameter.SDAmount)
    };

    internal static (float min, float max) Range(TapeEffect effect, TapeParameter key)
    {
        if (effect == TapeEffect.Detail && key == TapeParameter.EffectStrength) return (0f, .6f);
        if (effect == TapeEffect.NightTrip && key is TapeParameter.ChromaBleed or TapeParameter.TextureStrength) return (0f, 1f);
        return Allowed[(int)key];
    }

    internal static float Clamp(TapeEffect effect, TapeParameter key, float value)
    {
        var (min, max) = Range(effect, key);
        return Math.Clamp(float.IsFinite(value) ? value : StudioDefaults[(int)key], min, max);
    }

    internal static (string Key, float Maximum) ExtraSetting(TapeEffect effect) => effect switch
    {
        TapeEffect.NightTrip => ("AnimationSpeed", 1.5f),
        TapeEffect.Camcorder => ("FieldBlend", .3f),
        _ => (null, 0f)
    };

    internal static float ClampExtra(TapeEffect effect, float value) =>
        float.IsFinite(value) ? Math.Clamp(value, 0f, ExtraSetting(effect).Maximum) : 0f;

    internal static TapeFrameSettings Create(TapeEffect effect, TapePreset preset, TapeFrameSettings myTape = null)
    {
        if (preset == TapePreset.MyTape && myTape != null) return myTape;
        var defaults = TapeFrameSettings.FromValues(effect, StudioDefaults);
        if (effect == TapeEffect.Midnight)
        {
            if (preset == TapePreset.Original) return defaults.With(TapeParameter.EffectStrength, 0);
            bool tunnel = preset == TapePreset.Handycam, neon = preset == TapePreset.WornTape;
            return defaults
                .With(TapeParameter.EffectStrength, tunnel ? 0.76f : neon ? 0.95f : 0.92f)
                .With(TapeParameter.Exposure, tunnel ? 0.09f : neon ? 0.12f : 0.05f)
                .With(TapeParameter.Contrast, tunnel ? 1.08f : neon ? 1.12f : 1.16f)
                .With(TapeParameter.Saturation, tunnel ? 1.13f : neon ? 1.39f : 1.24f)
                .With(TapeParameter.ColorTemperature, tunnel ? 0.86f : neon ? -0.84f : -0.52f)
                .With(TapeParameter.HighlightProtection, tunnel ? 0.64f : neon ? 0.45f : 0.5f)
                .With(TapeParameter.TapeStrength, tunnel ? 0.68f : neon ? 0.82f : 0.54f)
                .With(TapeParameter.Softness, tunnel ? 0.46f : neon ? 0.64f : 0.56f)
                .With(TapeParameter.ChromaBleed, tunnel ? 0.72f : neon ? 1.04f : 0.86f)
                .With(TapeParameter.CameraResponse, tunnel ? 0.44f : neon ? 0.74f : 0.58f)
                .With(TapeParameter.TextureStrength, tunnel ? 0.14f : neon ? 0.3f : 0.24f)
                .With(TapeParameter.Vignette, tunnel ? 0.14f : neon ? 0.16f : 0.22f);
        }
        if (effect == TapeEffect.NightTrip) return CreateNightTrip(defaults, preset);
        if (effect == TapeEffect.Detail)
            return defaults.With(TapeParameter.EffectStrength, preset == TapePreset.Original ? 0f : .22f);

        if (effect == TapeEffect.Camcorder && preset == TapePreset.StreetVhs)
            return defaults.With(TapeParameter.Exposure, -.06f).With(TapeParameter.Contrast, .98f)
                .With(TapeParameter.Saturation, .88f).With(TapeParameter.ColorTemperature, .02f)
                .With(TapeParameter.HighlightProtection, .88f).With(TapeParameter.Vignette, .02f)
                .With(TapeParameter.TapeStrength, .62f).With(TapeParameter.Softness, .63f)
                .With(TapeParameter.ChromaBleed, .54f).With(TapeParameter.LineJitter, .1f)
                .With(TapeParameter.TrackingStrength, .05f).With(TapeParameter.SignalWear, .1f)
                .With(TapeParameter.FineGrain, .065f).With(TapeParameter.GrainSize, 1.35f)
                .With(TapeParameter.TextureStrength, .084f).With(TapeParameter.SDAmount, .58f)
                .With(TapeParameter.CameraResponse, .61f).With(TapeParameter.HaloStrength, .085f).WithExtra(.1f);
        if (effect == TapeEffect.Camcorder)
            defaults = defaults.With(TapeParameter.HighlightProtection, .93f).With(TapeParameter.ChromaBleed, .95f)
                .With(TapeParameter.Softness, .88f).With(TapeParameter.LineJitter, .65f)
                .With(TapeParameter.TapeStrength, .82f).With(TapeParameter.SignalWear, .16f)
                .With(TapeParameter.TrackingStrength, .08f).With(TapeParameter.FineGrain, .13f)
                .With(TapeParameter.GrainSize, 1.45f).With(TapeParameter.TextureStrength, .2f).WithExtra(.1f);
        else if (effect is TapeEffect.Studio or TapeEffect.Classic)
            defaults = defaults.With(TapeParameter.HighlightProtection, .88f);

        var result = preset switch
        {
            TapePreset.Original => defaults.With(TapeParameter.EffectStrength, 0f),
            TapePreset.Handycam => defaults.With(TapeParameter.ChromaBleed, .75f).With(TapeParameter.FineGrain, .08f)
                .With(TapeParameter.GrainSize, 1.2f).With(TapeParameter.HighlightProtection, .94f)
                .With(TapeParameter.LineJitter, .65f).With(TapeParameter.SignalWear, 0f).With(TapeParameter.Softness, .85f)
                .With(TapeParameter.TapeStrength, .58f).With(TapeParameter.TextureStrength, .11f).With(TapeParameter.TrackingStrength, .12f),
            TapePreset.WornTape => defaults.With(TapeParameter.ChromaBleed, 1.25f).With(TapeParameter.FineGrain, .25f)
                .With(TapeParameter.GrainSize, 1.8f).With(TapeParameter.HighlightProtection, .84f).With(TapeParameter.LineJitter, 1.15f)
                .With(TapeParameter.Scanlines, .04f).With(TapeParameter.SignalWear, .86f).With(TapeParameter.TapeStrength, .98f)
                .With(TapeParameter.TextureStrength, .39f).With(TapeParameter.TrackingStrength, .82f),
            _ => defaults
        };
        return effect == TapeEffect.Camcorder && preset == TapePreset.WornTape ? result.WithExtra(.18f) : result;
    }

    private static TapeFrameSettings CreateNightTrip(TapeFrameSettings defaults, TapePreset preset)
    {
        var (intensity, ripples, hue, trails, protection, speed) = preset switch
        {
            TapePreset.Original => (0f, 0f, 0f, 0f, .88f, .82f),
            TapePreset.Handycam => (.42f, .32f, .42f, .48f, .92f, .60f),
            TapePreset.WornTape => (1f, .92f, .97f, .96f, .53f, 1.08f),
            _ => (.78f, .55f, .71f, .74f, .88f, .82f)
        };
        return defaults.With(TapeParameter.EffectStrength, intensity).With(TapeParameter.Softness, ripples)
            .With(TapeParameter.ChromaBleed, hue).With(TapeParameter.TextureStrength, trails)
            .With(TapeParameter.HighlightProtection, protection).WithExtra(speed);
    }
}
