using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace NR.NativeHud;

[BepInPlugin("nr.nativehud", "Native HUD", "1.0.0")]
public sealed class NativeHudPlugin : BasePlugin
{
    public override void Load()
    {
        bool enabled = Config.Bind("Display", "Enabled", true,
            "Keep native output resolution and map a lower game Resolution to world render scale. Restart to apply.").Value;
        if (!enabled) return;

        bool mapWindowed = Config.Bind("Display", "MapWindowedResolution", true,
            "Also keep a native-sized output in Windowed mode. Set false to let Resolution resize the window. Restart to apply.").Value;

        var harmony = new Harmony("nr.nativehud");
        NativeOutput.Install(harmony, Log, mapWindowed);
        NativeUiCamera.Install(harmony, Log);
    }
}
