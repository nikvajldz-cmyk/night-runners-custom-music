using System;
using System.Text.RegularExpressions;
using HarmonyLib;
using PlanetJem.Customization;
using PlanetJem.Localization;
using GameLocale = PlanetJem.Localization.Locale;
using DialogCarSlot = PlanetJem.Localization.DialogContext.__c__DisplayClass13_0;

namespace NR.RealNames;

[HarmonyPatch]
internal static class CarNames
{
    private const float AuctionTitleFontSizeMin = 75f;
    private static readonly Regex YearSuffix = new(@" \([0-9]{4}\)$", RegexOptions.CultureInvariant);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(GameLocale), nameof(GameLocale.GetCarModelName),
        new[] { typeof(car_carOrigin.ModelType), typeof(int), typeof(bool) })]
    private static void Model(car_carOrigin.ModelType __0, int __1, bool __2, ref string __result)
    {
        if (Plugin.Names.Models.TryGetValue((int)__0, out string name))
            __result = FormatModel(name, __1, __2, __result);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(GameLocale), nameof(GameLocale.GetCarModelName), new[] { typeof(car_carOrigin), typeof(bool) })]
    private static void ModelForVehicle(car_carOrigin __0, bool __1, ref string __result)
    {
        if (__0 == null)
            return;
        string asset = AssetName.WithoutCloneSuffix(__0.name);
        if (asset != null && Plugin.Names.VehicleVariants.TryGetValue(asset, out string name))
            __result = FormatModel(name, __0.modelYear, __1, __result);
        else
            Model(__0.modelType, __0.modelYear, __1, ref __result);
    }

    private static string FormatModel(string name, int modelYear, bool noYear, string original)
    {
        if (noYear)
            return name;
        var year = YearSuffix.Match(original ?? string.Empty);
        if (year.Success)
            return name + year.Value;
        return string.IsNullOrEmpty(original) && modelYear > 0 ? GameLocale.FormatCarModelWithYear(name, modelYear) : name;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(carAuction_auctionPaper), nameof(carAuction_auctionPaper.updateData),
        new[] { typeof(car_overwrite), typeof(int) })]
    private static void AllowFullAuctionTitle(carAuction_auctionPaper __instance, car_overwrite __0)
    {
        var origin = __0?.carOrigin;
        if (origin == null || !Plugin.Names.Models.ContainsKey((int)origin.modelType))
            return;

        // Both paper layouts can truncate longer real titles at the stock autosize limits.
        // A lower minimum gives TMP room to fit them while retaining the stock maximum.
        var title = __instance.auction_carName?.text_;
        if (title != null && title.enableAutoSizing && title.fontSizeMin > AuctionTitleFontSizeMin)
            title.fontSizeMin = AuctionTitleFontSizeMin;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(carStorage_paper), nameof(carStorage_paper.updateData),
        new[] { typeof(int), typeof(int), typeof(homegarageSpot.HouseSaveID) })]
    private static void ModelOnStoragePaper(carStorage_paper __instance)
    {
        var entry = __instance.target_car;
        string guid = entry?.Origin?.AssetGUID;
        if (string.IsNullOrEmpty(guid) || !Plugin.Names.VehicleVariantAssets.TryGetValue(guid, out string asset)
            || !Plugin.Names.VehicleVariants.TryGetValue(asset, out string name))
            return;

        var title = __instance.carName;
        if (title != null)
            title.SetText(FormatModel(name, entry.Data?.ModelYear ?? 0, false, title.Text));
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(GameLocale), nameof(GameLocale.GetCarChassisName), new[] { typeof(car_carOrigin.ChassisType) })]
    private static bool Chassis(car_carOrigin.ChassisType __0, ref string __result)
    {
        if (!Plugin.Names.Chassis.TryGetValue((int)__0, out string name))
            return true;
        __result = name;
        return false;
    }

    // The dialogue formatter keeps the actual car in its closure. The enum-level
    // lookup alone cannot distinguish cars that share an authored chassis ID.
    [HarmonyPostfix]
    [HarmonyPatch(typeof(DialogCarSlot), nameof(DialogCarSlot._Format_b__11))]
    private static void ChassisInDialogue(DialogCarSlot __instance, ref string __result)
    {
        var origin = __instance.playerCar?.carOrigin;
        if (origin == null)
            return;

        string asset = AssetName.WithoutCloneSuffix(origin.name);
        if ((asset != null && Plugin.Names.ChassisByOrigin.TryGetValue(asset, out string name)) ||
            Plugin.Names.ChassisByModel.TryGetValue((int)origin.modelType, out name))
            __result = name;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(DialogService), nameof(DialogService.Resolve), new[] { typeof(string), typeof(DialogContext) })]
    private static void LiteralModelInDialogue(string __0, ref string __result)
    {
        if (string.IsNullOrEmpty(__result))
            return;

        // These authored EN/RU lines spell out the model instead of using a car token.
        switch (__0)
        {
            case "GCompanyRacerKeisuke_VendettaStartRace2PlayerWin_01":
            case "GCompanyRacerKeisuke_VendettaStartRace2PlayerWin_02":
                __result = __result.Replace("Sykina", "Skyline", StringComparison.Ordinal);
                break;
            case "EndlessAppealRacerYamato_VendettaStart_02":
            case "EndlessAppealRacerYamato_VendettaStartRace1PlayerWin_02":
                __result = __result.Replace("Livisa", "Silvia", StringComparison.Ordinal);
                break;
            case "EndlessAppealRacerYamato_VendettaStartRace3PlayerWin_02":
                __result = __result.Replace("Livisa", "Silvia", StringComparison.Ordinal)
                    .Replace("Sykina", "Skyline", StringComparison.Ordinal);
                break;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(GameLocale), nameof(GameLocale.GetCarEngineName), new[] { typeof(CarEngine.EngineType) })]
    private static bool Engine(CarEngine.EngineType __0, ref string __result)
    {
        if (!Plugin.Names.Engines.TryGetValue((int)__0, out string name))
            return true;
        __result = name;
        return false;
    }
}

[HarmonyPatch]
internal static class PartNames
{
    private static readonly Regex PackSuffix = new(@"\s+\(?[x×]\s*[0-9]+\)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(GameLocale), nameof(GameLocale.GetPartName), new[] { typeof(CarPart), typeof(GodConstant.PartNameTypes) })]
    private static void Part(CarPart __0, ref string __result) => __result = DisplayName(__0, __result);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(GameLocale), nameof(GameLocale.GetPartName), new[] { typeof(CarPart), typeof(GodConstant.PartNameTypes), typeof(bool) })]
    private static void PartWithQuality(CarPart __0, ref string __result) => __result = DisplayName(__0, __result);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PartsShopCatalog), nameof(PartsShopCatalog.FormatSeatShopTitle))]
    private static void Seat(CarPart __0, ref string __result) => __result = DisplayName(__0, __result);

    private static string DisplayName(CarPart part, string original)
    {
        if (part == null)
            return original;

        int type = (int)part.partType;
        if (type == CarPart.PartType.whl_rimRear)
            type = CarPart.PartType.whl_rimFront;
        if (type == CarPart.PartType.int_seatP)
            type = CarPart.PartType.int_seatD;
        string asset = AssetName.WithoutCloneSuffix(part.name);
        if (asset == null || !Plugin.Names.Parts.TryGetValue($"{type}/{asset}", out string name))
            return Plugin.Names.ReplaceBrands(original);

        string text = original ?? string.Empty;
        var pack = PackSuffix.Match(text);
        string originalTitle = pack.Success ? text[..pack.Index] : text;
        string quality = GameLocale.GetPartQualityLabel(part.partQuality);
        if (!string.IsNullOrEmpty(quality) && originalTitle.EndsWith(" " + quality, StringComparison.OrdinalIgnoreCase))
            name += originalTitle[^(quality.Length + 1)..];
        return pack.Success ? name + pack.Value : name;
    }
}

internal static class AssetName
{
    internal static string WithoutCloneSuffix(string asset)
    {
        const string suffix = "(Clone)";
        return asset != null && asset.EndsWith(suffix, StringComparison.Ordinal)
            ? asset[..^suffix.Length]
            : asset;
    }
}
