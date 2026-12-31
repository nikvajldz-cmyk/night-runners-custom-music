using System;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace NR.DriveView;

[BepInPlugin("nr.driveview", "Drive View", "1.1.1")]
public sealed class DriveViewPlugin : BasePlugin
{
    public override void Load()
    {
        DriveCamera.Install(new Harmony("nr.driveview"), Log);
        ClassInjector.RegisterTypeInIl2Cpp<DriveViewBehaviour>();
        AddComponent<DriveViewBehaviour>().Initialize(Paths.GameRootPath, Log);
    }
}

public sealed class DriveViewBehaviour : MonoBehaviour
{
    private DriveViewPreset preset;
    private NativeGraphics graphics;
    private CockpitGear gear;
    private ManualLogSource log;
    private DriveViewOptions current;
    private bool presetActive;
    private float nextRead;

    public DriveViewBehaviour(IntPtr pointer) : base(pointer) { }

    [HideFromIl2Cpp]
    internal void Initialize(string gameDirectory, ManualLogSource source)
    {
        log = source;
        preset = new DriveViewPreset(gameDirectory);
        graphics = new NativeGraphics(log);
        gear = new CockpitGear();
        log.LogInfo("Drive View ready. Delete opens ReShade; select the Drive View preset to enable game controls.");
    }

    private void Update()
    {
        if (preset == null || Time.unscaledTime < nextRead) return;
        nextRead = Time.unscaledTime + 0.25f;
        if (preset.TryRead(out var loaded, out bool active) && (active != presetActive || loaded != current))
        {
            presetActive = active;
            current = loaded;
            DriveCamera.Apply(current);
            if (presetActive)
            {
                string cockpit = current.FixedCockpitFov > 0f
                    ? $"{current.FixedCockpitFov:0.#}° fixed"
                    : $"+{current.CockpitFov:0.#}°";
                log.LogInfo($"Drive View preset applied: cockpit {cockpit}, chase +{current.ChaseFov:0.#}°, gear={current.CockpitGear}, render scale={current.RenderScale}.");
            }
            else
                log.LogInfo("Drive View controls released.");
        }
        graphics.Apply(current);
    }

    private void OnGUI() => gear?.Draw(current.CockpitGear);

    private void OnDestroy()
    {
        DriveCamera.Apply(default);
        graphics?.Dispose();
    }
}
