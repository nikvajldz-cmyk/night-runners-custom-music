using System;
using BepInEx.Configuration;

internal sealed class TapeLayerState
{
    private readonly ConfigEntry<bool> enabled;
    private readonly ConfigEntry<TapePreset> selected;
    private readonly ConfigEntry<float>[] adjustments = new ConfigEntry<float>[TapePresets.Parameters.Length];
    private readonly ConfigEntry<float> extra;
    private TapeFrameSettings saved;

    internal TapeLayerState(ConfigFile config, TapeEffect effect)
    {
        Effect = effect;
        string section = effect.ToString();
        string savedSection = effect == TapeEffect.Studio ? "MyTape" : section + ".MyTape";
        enabled = config.Bind(section, "Enabled", effect == TapeEffect.Studio, "Include this effect in the stack.");
        TapePreset initial = effect is TapeEffect.Studio or TapeEffect.Detail ? TapePreset.MyTape : TapePreset.StreetVhs;
        selected = config.Bind(section, "Preset", initial, "Selected preset. Original bypasses this effect.");
        if (!Enum.IsDefined(typeof(TapePreset), selected.Value)) selected.Value = initial;

        saved = TapePresets.Create(effect, TapePreset.MyTape);
        foreach (var parameter in TapePresets.EditableParameters(effect))
        {
            var (minimum, maximum) = TapePresets.Range(effect, parameter);
            var entry = config.Bind(savedSection, parameter.ToString(), saved[parameter],
                new ConfigDescription("Saved custom adjustment.", new AcceptableValueRange<float>(minimum, maximum)));
            adjustments[(int)parameter] = entry;
            saved = saved.With(parameter, entry.Value);
        }
        var (extraKey, extraMaximum) = TapePresets.ExtraSetting(effect);
        if (extraKey != null)
        {
            extra = config.Bind(savedSection, extraKey, saved.Extra,
                new ConfigDescription("Saved custom adjustment.", new AcceptableValueRange<float>(0f, extraMaximum)));
            saved = saved.WithExtra(extra.Value);
        }
        Current = TapePresets.Create(Effect, Preset, saved);
    }

    internal TapeEffect Effect { get; }
    internal TapeFrameSettings Current { get; private set; }
    internal TapePreset Preset => selected.Value;
    internal bool Enabled { get => enabled.Value; set => enabled.Value = value; }

    internal void Select(TapePreset preset)
    {
        selected.Value = preset;
        Current = TapePresets.Create(Effect, preset, saved);
    }

    internal void Edit(TapeFrameSettings settings)
    {
        saved = Current = settings;
        selected.Value = TapePreset.MyTape;
        foreach (var parameter in TapePresets.EditableParameters(Effect))
            adjustments[(int)parameter].Value = saved[parameter];
        if (extra != null) extra.Value = saved.Extra;
    }
}
