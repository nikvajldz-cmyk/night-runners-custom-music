using System;
using HarmonyLib;
using PlanetJem.CarLights;
using PlanetJem.Environment.Lights;
using PlanetJem.PhotoMode;
using UnityEngine;

namespace NR.RenderOptimizer;

[HarmonyPatch]
internal static class HeadlightPatches
{
    [HarmonyPostfix]
    [HarmonyPatch(typeof(CarHeadLamps), nameof(CarHeadLamps.Apply))]
    private static void RemoveShadowsFromOffLamps(CarHeadLamps __instance)
    {
        if (!Plugin.Options.VehicleOptimizations || __instance.on_)
            return;

        var lamps = __instance.lamps_;
        if (lamps == null)
            return;

        bool dark = !__instance.IsLit;
        for (int index = 0; index < lamps.Count; index++)
        {
            var lamp = lamps[index].HeadLamp;
            if (lamp == null)
                continue;

            // SetOn reapplies the stock shadow settings when the lamp turns on.
            var light = lamp.Light;
            if (light == null)
                continue;
            if (light.shadows != LightShadows.None)
                light.shadows = LightShadows.None;
            if (dark && light.enabled)
                light.enabled = false;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CarLight), nameof(CarLight.SetHeadLampShadows))]
    private static void ReduceParkedGarageShadows(CarLight __instance, ref bool __0)
    {
        if (!__0 || !Plugin.Options.VehicleOptimizations)
            return;

        var car = __instance.rcc;
        if (car == null || !car.isStillCar)
            return;

        var game = GodConstant.Instance;
        if (game == null)
            return;

        var garage = game.currenthomegarage;
        if (garage == null || !garage.isActiveAndEnabled || car == game.playerCar || car == garage.playerCar)
            return;

        var parkedCars = garage.homeGarage_activeCars;
        if (parkedCars == null || !parkedCars.Contains(car) || PhotomodeController.IsActive)
            return;

        var customizationCar = garage.customization_car;
        var previewCar = garage.topGarageCar_;
        if ((customizationCar != null && car == customizationCar.rcc) ||
            (previewCar != null && car == previewCar.rcc))
            return;

        __0 = false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(LightSystem), nameof(LightSystem.SetQuality))]
    private static void LimitTrafficHeadlightBudget(ref LightQualitySettings __1)
    {
        if (!Plugin.Options.VehicleOptimizations)
            return;

        bool performance = Plugin.Options.Performance;
        __1.MaxTrafficLightCars = Math.Min(__1.MaxTrafficLightCars, performance ? 4 : 6);
        __1.TrafficLightDistance = Math.Min(__1.TrafficLightDistance, performance ? 65f : 90f);
    }
}
