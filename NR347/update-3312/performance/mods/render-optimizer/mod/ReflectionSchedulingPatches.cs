using System;
using HarmonyLib;
using PlanetJem.Environment.Reflections;
using PlanetJem.GameCamera;
using PlanetJem.PhotoMode;
using UnityEngine;

namespace NR.RenderOptimizer;

[HarmonyPatch]
internal static class ReflectionSchedulingPatches
{
    private const float StationaryInterval = 1f / 12f;
    private const float PositionToleranceSquared = 0.02f * 0.02f;
    private const float RotationToleranceDot = 0.9999985f; // 0.2 degrees of rotation.
    private const float FieldOfViewTolerance = 0.01f;
    private static CaptureSample lastCapture_;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CarReflection), nameof(CarReflection.TickCapture))]
    private static bool SchedulePlayerCube(CarReflection __instance)
    {
        if (__instance.Mode != (CarReflectionMode)CarReflectionMode.Player || __instance.IsAi)
            return true;

        var car = __instance.rcc_;
        if (car == null || !(MathF.Abs(car.speed) <= 0.1f) || !car.canControl)
        {
            lastCapture_ = default;
            return true;
        }

        // TickCapture queues a full live cubemap every frame. Reuse only an already stored cube.
        float now = Time.unscaledTime;
        var capture = __instance.capture_;
        if (__instance.source_ != (CarReflection.Source)CarReflection.Source.Realtime ||
            !__instance.slotStored_ || capture == null || !capture.HasCapture ||
            __instance.reseed_ || __instance.hiddenDirty_ || now >= __instance.hiddenRefreshTime_ ||
            __instance.viewPaused_ || ReflectionSystem.AreProbeUpdatesPaused() ||
            PhotomodeController.IsActive || Time.timeScale != 1f)
        {
            lastCapture_ = default;
            return true;
        }

        var driving = CameraSystem.Driving;
        var control = driving?.Control;
        if (driving == null || driving.PlayerCar != car || driving.UpdatesSuspended || driving.IsLookingBack ||
            driving.cinematicViewForced_ || driving.pointOfInterestTarget_ != null ||
            (control != (DrivingCameraControl)DrivingCameraControl.Full &&
             control != (DrivingCameraControl)DrivingCameraControl.Forced) ||
            (driving.Mode != (DrivingCameraMode)DrivingCameraMode.Chase &&
             driving.Mode != (DrivingCameraMode)DrivingCameraMode.ChaseClassic))
        {
            lastCapture_ = default;
            return true;
        }

        var god = driving.God;
        var system = CameraSystem.instance_;
        var appliedView = system == null ? null : system.appliedView_;
        var camera = CameraSystem.WorldCamera;
        if (god == null || god.gameIsPaused || god.playerCar != car ||
            god.scene_currentType != (GodConstant.Scene_currentType)GodConstant.Scene_currentType.FREEROAM ||
            god.game_currentMode != (GodConstant.Game_currentMode)GodConstant.Game_currentMode.null_type ||
            camera == null || !camera.isActiveAndEnabled || appliedView == null ||
            appliedView.Pointer != driving.worldView_?.Pointer || appliedView.HoldFrame ||
            appliedView.HasFixedPose || CameraSystem.cutHolds_ > 0 || CameraSystem.cutFrame_ == Time.frameCount)
        {
            lastCapture_ = default;
            return true;
        }

        car.transform.GetPositionAndRotation(out var carPosition, out var carRotation);
        camera.transform.GetPositionAndRotation(out var cameraPosition, out var cameraRotation);
        var current = new CaptureSample(__instance.Pointer, camera.Pointer, now, carPosition,
            carRotation, cameraPosition, cameraRotation, camera.fieldOfView);

        // Compare to the last allowed capture so small movements accumulate and trigger a fresh cube.
        if (CanReuse(in lastCapture_, in current))
            return false;

        lastCapture_ = current;
        return true;
    }

    private static bool CanReuse(in CaptureSample previous, in CaptureSample current)
    {
        float elapsed = current.Time - previous.Time;
        return previous.Reflection != IntPtr.Zero && current.Reflection == previous.Reflection &&
            current.Camera == previous.Camera && elapsed >= 0f && elapsed < StationaryInterval &&
            MathF.Abs(current.FieldOfView - previous.FieldOfView) <= FieldOfViewTolerance &&
            SamePose(previous.CarPosition, previous.CarRotation, current.CarPosition, current.CarRotation) &&
            SamePose(previous.CameraPosition, previous.CameraRotation, current.CameraPosition, current.CameraRotation);
    }

    private static bool SamePose(Vector3 previousPosition, Quaternion previousRotation,
        Vector3 currentPosition, Quaternion currentRotation)
    {
        float x = currentPosition.x - previousPosition.x;
        float y = currentPosition.y - previousPosition.y;
        float z = currentPosition.z - previousPosition.z;
        float dot = previousRotation.x * currentRotation.x + previousRotation.y * currentRotation.y +
            previousRotation.z * currentRotation.z + previousRotation.w * currentRotation.w;
        return x * x + y * y + z * z <= PositionToleranceSquared && MathF.Abs(dot) >= RotationToleranceDot;
    }

    private readonly record struct CaptureSample(IntPtr Reflection, IntPtr Camera, float Time, Vector3 CarPosition,
        Quaternion CarRotation, Vector3 CameraPosition, Quaternion CameraRotation, float FieldOfView);
}
