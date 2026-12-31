#nullable disable

using System;
using System.IO;
using PlanetJem.Core;
using PlanetJem.Phone;
using PlanetJem.Save;
using PlanetJem.Scenes;
using UnityEngine;
using Ownership = Il2CppSystem.Collections.Generic.List<homegarageSpot.HouseSaveID>;

namespace NR.Koto;

internal sealed class SouthKibaPurchase
{
    private const string MoneyKey = "playerMoney";
    private static homegarageSpot.HouseSaveID House => SouthKibaGarageBinding.HouseId;

    private readonly IntPtr gamePointer;
    private readonly IntPtr worldPointer;
    private readonly int carSaveId;
    private readonly string profile;
    private readonly int price;
    private readonly float expires;

    internal SouthKibaPurchase(GodConstant game, drivingScene world, int price)
    {
        gamePointer = game.Pointer;
        worldPointer = world.Pointer;
        carSaveId = game.player_currentDrivingCarSaveID;
        profile = Path.GetFullPath(Application.persistentDataPath);
        this.price = price;
        expires = Time.realtimeSinceStartup + 30f;
    }

    internal bool TryCommit(out string result)
    {
        var game = GodConstant.Instance;
        var world = game?.floatingPoint_drivingScene;
        var stockScenes = GameMaster.Scenes;
        if (Time.realtimeSinceStartup > expires || !game || !world || game.Pointer != gamePointer || world.Pointer != worldPointer ||
            game.player_currentDrivingCarSaveID != carSaveId || !world.playerCar || world.playerCar != game.playerCar ||
            PrologueSwitch.IsPrologueActive || PrologueSwitch.SaveSuspended || game.quittingGame || game.gameIsPaused ||
            game.loading_StayInLoadingScreen || world.player_changeScene || world.race_activeRaceHost ||
            (int)game.scene_currentType != GodConstant.Scene_currentType.FREEROAM || stockScenes == null ||
            (int)stockScenes.CurrentSceneId != SceneId.MountHaruna || !GameSave.IsReady || GameSave.IsCorrupted ||
            !string.Equals(Path.GetFullPath(Application.persistentDataPath), profile, StringComparison.OrdinalIgnoreCase))
        {
            result = "Покупка отменена. Не удалось вернуться к исходной машине и сейву в Харуне.";
            return false;
        }

        if (price <= 0 || Mathf.RoundToInt(game.houseGarageValue(House)) != price)
        {
            result = "Цена гаража изменилась. Откройте предложение снова.";
            return false;
        }

        var ownershipKey = PhoneController.OWNED_HOUSES_SAVE_KEY;
        var cache = game.es3_settings;
        var originalOwnership = game.owned_homeGarages;
        if (cache == null || (int)cache.location != ES3.Location.Cache || originalOwnership == null ||
            string.IsNullOrWhiteSpace(ownershipKey) || !ES3.KeyExists(MoneyKey, cache))
        {
            result = "Покупка отменена. Игра не открыла данные денег и гаражей в сейве.";
            return false;
        }

        var disk = new ES3Settings(cache.path, cache) { location = (ES3.Location)ES3.Location.File };
        var savePath = Path.GetFullPath(disk.FullPath);
        var expectedPath = Path.GetFullPath(Path.Combine(profile, "SaveFile.es3"));
        if (!string.Equals(savePath, expectedPath, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(GameSave.FileName, "SaveFile.es3", StringComparison.Ordinal) || !File.Exists(savePath))
        {
            result = "Покупка отменена. Активный сейв не совпал с профилем игры.";
            return false;
        }

        var originalFunds = game.player_Money;
        var hadOwnershipKey = ES3.KeyExists(ownershipKey, cache);
        var cachedOwnership = ReadOwnership(ownershipKey, cache);
        if (cachedOwnership?.Contains(House) == true || originalOwnership.Contains(House))
        {
            result = "Гараж South Kiba уже ваш. Деньги не списаны.";
            return false;
        }
        if (originalFunds < price || !game.canPlayerAffordCost(price, false))
        {
            result = "На гараж South Kiba не хватает денег.";
            return false;
        }
        var cachedFunds = ES3.Load<int>(MoneyKey, cache);
        var fundsMatch = cachedFunds == originalFunds;
        var ownershipMatches = SameOwnership(originalOwnership, cachedOwnership);
        if (!fundsMatch || !ownershipMatches)
        {
            if (!fundsMatch)
                KotoGeometryProbe.Trace.LogWarning($"South Kiba purchase balance mismatch: live={originalFunds}; cache={cachedFunds}.");
            if (!ownershipMatches)
                KotoGeometryProbe.Trace.LogWarning($"South Kiba purchase ownership mismatch: live count={originalOwnership.Count}; cache count={cachedOwnership?.Count ?? 0}; cache key present={hadOwnershipKey}.");
            result = "Покупка отменена. Данные сейва ещё не синхронизированы с игрой.";
            return false;
        }

        var originalHomes = CopyOwnership(originalOwnership);
        var cachedHomes = CopyOwnership(cachedOwnership);
        var purchasedHomes = CopyOwnership(cachedHomes);
        purchasedHomes.Add(House);
        var newFunds = originalFunds - price;
        Exception failure = null;
        var dumpAttempted = false;
        try
        {
            RealEstateCall.SaveOwnedHouse(game, House);
            game.changeMoneyRep(-price, 0f, default, 0f, 0, 0);
            if (game.player_Money != newFunds || !SameOwnership(game.owned_homeGarages, purchasedHomes) ||
                !MatchesSave(cache, ownershipKey, newFunds, purchasedHomes))
                throw new InvalidOperationException("Native South Kiba purchase did not match the intended balance and ownership.");
            dumpAttempted = true;
            GameSave.Dump();
            if (!MatchesSave(disk, ownershipKey, newFunds, purchasedHomes))
                throw new IOException("The stock save did not return the committed South Kiba receipt.");
        }
        catch (Exception problem)
        {
            failure = problem;
        }

        if (failure == null || (dumpAttempted && TryReadCommittedReceipt(disk, ownershipKey, newFunds, purchasedHomes)))
        {
            result = $"Гараж South Kiba куплен за ¥{price:N0}.";
            return true;
        }

        game.player_Money = originalFunds;
        game.owned_homeGarages = originalHomes;
        ES3.Save(MoneyKey, originalFunds, cache);
        if (hadOwnershipKey) ES3.Save(ownershipKey, cachedHomes, cache);
        else if (ES3.KeyExists(ownershipKey, cache)) ES3.DeleteKey(ownershipKey, cache);
        if (!MatchesSave(cache, ownershipKey, originalFunds, originalHomes))
            throw new InvalidOperationException("Could not restore the stock South Kiba purchase cache.", failure);

        if (dumpAttempted)
        {
            // Restore the consistent fields through the game's normal save manager if a write started.
            GameSave.Dump();
            if (!MatchesSave(disk, ownershipKey, originalFunds, originalHomes))
                throw new IOException("Could not verify the stock save after the South Kiba purchase failed.", failure);
        }
        result = "Не удалось сохранить покупку. Баланс и владение восстановлены.";
        KotoGeometryProbe.Trace.LogWarning(failure);
        return false;
    }

    private static Ownership ReadOwnership(string key, ES3Settings settings) =>
        ES3.KeyExists(key, settings) ? ES3.Load<Ownership>(key, settings) : null;

    private static bool MatchesSave(ES3Settings settings, string key, int funds, Ownership homes) =>
        ES3.KeyExists(MoneyKey, settings) && ES3.Load<int>(MoneyKey, settings) == funds &&
        SameOwnership(ReadOwnership(key, settings), homes);

    private static bool TryReadCommittedReceipt(ES3Settings settings, string key, int funds, Ownership homes)
    {
        try { return MatchesSave(settings, key, funds, homes); }
        catch (Exception error)
        {
            KotoGeometryProbe.Trace.LogWarning(error);
            return false;
        }
    }

    private static Ownership CopyOwnership(Ownership original)
    {
        var copy = new Ownership();
        if (original != null)
            for (var i = 0; i < original.Count; i++) copy.Add(original[i]);
        return copy;
    }

    private static bool SameOwnership(Ownership left, Ownership right)
    {
        var count = left?.Count ?? 0;
        if (count != (right?.Count ?? 0)) return false;
        if (count == 0) return true;
        var leftIds = new int[count];
        var rightIds = new int[count];
        for (var i = 0; i < count; i++)
        {
            leftIds[i] = (int)left[i];
            rightIds[i] = (int)right[i];
        }
        Array.Sort(leftIds);
        Array.Sort(rightIds);
        return leftIds.AsSpan().SequenceEqual(rightIds);
    }
}
