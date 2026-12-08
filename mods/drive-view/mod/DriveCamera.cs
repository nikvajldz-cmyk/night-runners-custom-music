using System;
using BepInEx.Logging;
using HarmonyLib;
using PlanetJem.GameCamera;

namespace NR.DriveView;

internal static class DriveCamera
{
    private const float MaxOffset = 25f;
    private const float MaxVerticalFov = 110f;
    private static float cockpitOffset;
    private static float fixedCockpitFov;
    private static float chaseOffset;

    internal static void Install(Harmony harmony, ManualLogSource log)
    {
        var method = AccessTools.DeclaredMethod(typeof(DrivingCamera), nameof(DrivingCamera.UpdateFieldOfView), Type.EmptyTypes);
        if (method == null || method.IsStatic || method.ReturnType != typeof(void))
            throw new MissingMethodException(typeof(DrivingCamera).FullName, nameof(DrivingCamera.UpdateFieldOfView));

        harmony.Patch(method,
            prefix: new HarmonyMethod(typeof(DriveCamera), nameof(AdjustFovRange)),
            finalizer: new HarmonyMethod(typeof(DriveCamera), nameof(RestoreFovRange)));
        log.LogInfo("Separate cockpit and chase FOV controls attached to the driving camera.");
    }

    internal static void Apply(DriveViewOptions options)
    {
        cockpitOffset = ClampOffset(options.CockpitFov);
        fixedCockpitFov = options.FixedCockpitFov;
        chaseOffset = ClampOffset(options.ChaseFov);
    }

    internal static bool IsPlayerView(DrivingCamera camera)
    {
        if (camera == null || camera.UpdatesSuspended || camera.cinematicViewForced_)
            return false;

        var car = camera.PlayerCar;
        if (car == null) return false;
        var game = camera.God;
        if (game == null || game.cinematic_playing || game.playerCar != car) return false;
        var control = camera.Control;
        if (control == (DrivingCameraControl)DrivingCameraControl.Forced)
        {
            // Free roam can lock a normal cockpit mode while the player still drives.
            if (!car.canControl) return false;
        }
        else if (control != (DrivingCameraControl)DrivingCameraControl.Full) return false;

        // Context, loading and photo mode all use this output camera with a different WorldView.
        var system = CameraSystem.instance_;
        var view = camera.worldView_;
        var applied = system == null ? null : system.appliedView_;
        return view != null && applied != null && view.Pointer == applied.Pointer &&
               !applied.HoldFrame && !applied.HasFixedPose && CameraSystem.cutHolds_ == 0;
    }

    internal static bool IsCockpit(DrivingCamera camera) =>
        IsPlayerView(camera) && camera.Mode == (DrivingCameraMode)DrivingCameraMode.Cockpit && camera.IsCockpitView;

    private static void AdjustFovRange(DrivingCamera __instance, out FovRange __state)
    {
        __state = default;
        if ((cockpitOffset == 0f && fixedCockpitFov == 0f && chaseOffset == 0f) || !IsPlayerView(__instance) ||
            __instance.IsLookingBack || __instance.pointOfInterestFieldOfViewEnabled_)
            return;

        var mode = __instance.Mode;
        float offset, minimum, maximum;
        switch (mode)
        {
            case (DrivingCameraMode)DrivingCameraMode.Cockpit:
                offset = cockpitOffset;
                minimum = __instance.cockpitFovMin_;
                maximum = __instance.cockpitFovMax_;
                if (fixedCockpitFov > 0f)
                {
                    // The native cockpit path scales its upper endpoint by the game's FOV setting.
                    // Equalize the effective endpoints and let the original method smooth the lens.
                    float multiplier = __instance.FovLevel();
                    if (!float.IsFinite(multiplier) || multiplier is < .8f or > 1f) return;
                    __state = new FovRange(true, mode, minimum, maximum);
                    SetFovRange(__instance, mode, fixedCockpitFov, fixedCockpitFov / multiplier);
                    return;
                }
                break;
            case (DrivingCameraMode)DrivingCameraMode.Chase:
                offset = chaseOffset;
                minimum = __instance.chaseFovMin_;
                maximum = __instance.chaseFovMax_;
                break;
            case (DrivingCameraMode)DrivingCameraMode.ChaseClassic:
                offset = chaseOffset;
                minimum = __instance.classicFovMin_;
                maximum = __instance.classicFovMax_;
                break;
            default:
                return;
        }

        if (offset == 0f || !IsValidNativeFov(minimum) || !IsValidNativeFov(maximum))
            return;

        // Let the native method keep its speed curve, smoothing and game FOV setting.
        __state = new FovRange(true, mode, minimum, maximum);
        SetFovRange(__instance, mode, Widen(minimum, offset), Widen(maximum, offset));
    }

    private static void RestoreFovRange(DrivingCamera __instance, FovRange __state)
    {
        if (!__state.Changed || __instance == null) return;
        SetFovRange(__instance, __state.Mode, __state.Minimum, __state.Maximum);
    }

    private static void SetFovRange(DrivingCamera camera, DrivingCameraMode mode, float minimum, float maximum)
    {
        switch (mode)
        {
            case (DrivingCameraMode)DrivingCameraMode.Cockpit:
                camera.cockpitFovMin_ = minimum;
                camera.cockpitFovMax_ = maximum;
                break;
            case (DrivingCameraMode)DrivingCameraMode.Chase:
                camera.chaseFovMin_ = minimum;
                camera.chaseFovMax_ = maximum;
                break;
            case (DrivingCameraMode)DrivingCameraMode.ChaseClassic:
                camera.classicFovMin_ = minimum;
                camera.classicFovMax_ = maximum;
                break;
        }
    }

    private static float ClampOffset(float offset) => float.IsFinite(offset) ? Math.Clamp(offset, 0f, MaxOffset) : 0f;
    private static bool IsValidNativeFov(float fov) => float.IsFinite(fov) && fov > 1f && fov < 179f;
    private static float Widen(float fov, float offset) => fov >= MaxVerticalFov ? fov : Math.Min(fov + offset, MaxVerticalFov);
    private readonly record struct FovRange(bool Changed, DrivingCameraMode Mode, float Minimum, float Maximum);
}
