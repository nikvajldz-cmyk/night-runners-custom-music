using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;

namespace NR.NativeHud;

[BepInPlugin("nr.nativehud", "Native HUD", "1.2.1")]
public sealed class NativeHudPlugin : BasePlugin
{
    public override void Load()
    {
        bool enabled = Config.Bind("Display", "Enabled", true,
            "Keep native output resolution and map a lower game Resolution to world render scale. Restart to apply.").Value;
        if (!enabled) return;

        bool mapWindowed = Config.Bind("Display", "MapWindowedResolution", true,
            "Also keep a native-sized output in Windowed mode. Set false to let Resolution resize the window. Restart to apply.").Value;
        var percent = Config.Bind("HUD", "RenderScalePercent", 100,
            new ConfigDescription("Independent render resolution of the stock HUD in percent.",
                new AcceptableValueRange<int>(HudResolution.Minimum, HudResolution.Maximum)));
        var lowResolution = Config.Bind("HUD", "LowResolutionReadability", true,
            "On low-resolution outputs, render the HUD at higher internal resolution and enlarge the driving instruments slightly.");
        bool hotkeys = Config.Bind("HUD", "Hotkeys", true,
            "Ctrl+F2 lowers HUD resolution, Ctrl+F3 raises it, Ctrl+F4 returns to 100 percent.").Value;

        var harmony = new Harmony("nr.nativehud");
        NativeOutput.Install(harmony, Log, mapWindowed);
        HudCanvasReadability.Install(harmony, Log, lowResolution);
        if (NativeUiCamera.Install(harmony, Log, percent, lowResolution) && hotkeys && System.OperatingSystem.IsWindows())
        {
            ClassInjector.RegisterTypeInIl2Cpp<HudScaleInput>();
            AddComponent<HudScaleInput>().Initialize(percent, lowResolution, Log);
        }
    }
}
