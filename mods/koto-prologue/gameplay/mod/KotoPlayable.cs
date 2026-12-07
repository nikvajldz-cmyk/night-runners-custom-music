using System;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NR.Koto;
using PlanetJem.UI;
using UnityEngine;

internal static class KotoPlayable
{
    private static ManualLogSource log;
    private static KotoLighting lighting;
    private static KotoTrafficRuntime traffic;
    private static KotoArakawaRace race;
    private static KotoRoadsideTasks roadside;
    private static KotoGeometryBehaviour geometry;
    private static bool raceEnabled;
    private static int raceKey;
    private static string raceKeyName;
    private static bool raceKeyHeld;
    private static bool roadsideKeyHeld;
    private static bool raceOffered;
    private static bool raceRecoveryRequested;
    private static bool firstRaceSample;
    private static float nextOffer;
    private static string announcedRaceStatus;
    private static string lastRoadsideOffer;
    private static float nextRoadsideOffer;
    private static int roadsideKey;

    internal static void Initialize(ConfigFile config, ManualLogSource source, string content)
    {
        log = source;
        var enableLights = config.Bind("Koto", "NightLighting", true, "Enable original Koto street lighting.");
        var lightLimit = config.Bind("Koto", "StreetLightBudget", 28, "Maximum active real-time Koto spots (4 to 48).");
        var stockSky = config.Bind("Koto", "KeepTougeSky", true, "Use the stock 3.3.8 sky and time of day in Koto. Disable for the original Prologue night sky.");
        var lightStrength = config.Bind("Koto", "StreetLightIntensity", 1f, "Multiplier for the original Koto lamp brightness.");
        var shadows = config.Bind("Koto", "StreetLightShadowBudget", 2, "Maximum nearby Koto lamps with low-resolution real-time shadows. Set 0 to disable.");
        try { if (enableLights.Value) lighting = KotoLighting.Open(content, lightLimit.Value, stockSky.Value, log, lightStrength.Value, shadows.Value); }
        catch (Exception error) { log.LogWarning($"Koto lighting unavailable: {error.Message}"); }
        if (enableLights.Value && lighting == null) log.LogWarning("Koto lighting cache is absent. Prepare the current Koto gameplay data.");
        if (config.Bind("Koto", "BakedLighting", true, "Apply the original Koto lightmaps to roads and buildings.").Value)
            KotoBakedLighting.Configure(content, log);

        var enableTraffic = config.Bind("Koto", "AmbientTraffic", true, "Use stock ambient cars on original Koto lanes.");
        try { if (enableTraffic.Value) traffic = KotoTrafficRuntime.Create(content, log); }
        catch (Exception error) { log.LogWarning($"Koto traffic unavailable: {error.Message}"); }

        try { KotoSouthKibaGarage.Initialize(config, log); }
        catch (Exception error) { log.LogWarning($"South Kiba garage setup: {error.Message}"); }
        try { KotoTatsumiMeetspot.Initialize(config, log); }
        catch (Exception error) { log.LogWarning($"Tatsumi PA setup: {error.Message}"); }

        raceEnabled = config.Bind("Koto", "PracticeRaces", true, "Allow original Koto roadside practice races without wagers.").Value;
        if (raceEnabled)
        {
            var sprints = Path.Combine(content, "koto-original-sprints.json");
            try
            {
                if (File.Exists(sprints))
                {
                    var courses = KotoOriginalSprintCatalog.Read(sprints).CreateOrdinaryRaces();
                    KotoRaceCourse.UseOriginalSprints(courses);
                    log.LogInfo($"KOTO RACE loaded {courses.Length} original open sprints alongside the two drag events.");
                }
            }
            catch (Exception error) { log.LogWarning($"Koto original sprints unavailable: {error.Message}"); }
        }
        var raceKeyText = config.Bind("Controls", "KotoRaceKey", "F9", "Approach the start and use this key to challenge a native opponent.").Value;
        raceKey = ParseKey(raceKeyText, 9);
        while ($"F{raceKey}" == PrologueSwitch.KeyName || $"F{raceKey}" == KotoSouthKibaGarage.KeyName ||
               $"F{raceKey}" == KotoTatsumiMeetspot.KeyName) raceKey = raceKey == 12 ? 1 : raceKey + 1;
        raceKeyName = $"F{raceKey}";
        roadsideKey = ParseKey(config.Bind("Controls", "KotoRoadsideKey", "F6", "Start an original Koto time trial or check an ETC booth.").Value, 6);
        while ($"F{roadsideKey}" == PrologueSwitch.KeyName || $"F{roadsideKey}" == KotoSouthKibaGarage.KeyName ||
               $"F{roadsideKey}" == KotoTatsumiMeetspot.KeyName || roadsideKey == raceKey)
            roadsideKey = roadsideKey == 12 ? 1 : roadsideKey + 1;
        try
        {
            var sourceFile = Path.Combine(content, "koto-roadside-tasks.json");
            if (File.Exists(sourceFile))
            {
                roadside = KotoRoadsideTasks.Open(sourceFile, Path.Combine(Application.persistentDataPath, "KotoRoadsideRecords.json"));
                log.LogInfo("KOTO ROADSIDE read five original time trials and five ETC challenges.");
            }
        }
        catch (Exception error) { log.LogWarning($"Koto roadside tasks unavailable: {error.Message}"); }
        if (raceEnabled)
        {
            try { KotoArakawaRace.InstallNativePatches(new Harmony("nr.prologue.koto.practice")); }
            catch (Exception error)
            {
                raceEnabled = false;
                log.LogError($"Koto practice races could not be attached: {error}");
            }
        }
        KotoNavigation.Initialize(config, log, content, raceEnabled);
    }

    internal static void Tick(KotoGeometryBehaviour importer)
    {
        geometry = importer;
        if (!KotoNavigation.FullMapOpen)
        {
            if (!KotoTatsumiMeetspot.HasControl) KotoSouthKibaGarage.Tick(importer);
            if (!KotoSouthKibaGarage.HasControl) KotoTatsumiMeetspot.Tick(importer);
        }
        var frame = importer.MapFrame;
        var game = GodConstant.Instance;
        var world = game?.floatingPoint_drivingScene;
        var player = world?.playerCar;
        var visiting = PrologueSwitch.IsPrologueActive && PrologueSwitch.SaveSuspended && frame && world;
        if (!visiting)
        {
            raceOffered = false;
            return;
        }

        var inside = KotoSouthKibaGarage.HasControl || KotoTatsumiMeetspot.HasControl;
        KotoNavigation.Tick(frame, game, player, inside,
            race is { Settled: false, ReturningToKoto: false } ? race.NavigationCourse : null);

        KotoBakedLighting.Tick();
        if (lighting != null)
        {
            try
            {
                var body = player ? player.rigid : null;
                lighting.Tick(frame, body ? body.position : frame.position, body ? body.linearVelocity : Vector3.zero);
            }
            catch (Exception error)
            {
                log.LogError($"Koto lighting disabled: {error}");
                lighting.ReleaseVisit();
                lighting = null;
            }
        }

        var pressed = ReadKey(raceKey, ref raceKeyHeld);
        if (race is { Settled: false })
        {
            roadside?.Cancel();
            traffic?.Pause();
            TickRace();
            return;
        }
        if (inside)
        {
            roadside?.Cancel();
            traffic?.Pause();
            return;
        }
        if (game.gameIsPaused) return;
        if (player && !world.player_changeScene)
            traffic?.Tick(frame, player);
        if (KotoNavigation.FullMapOpen) return;
        TickRoadside(world, frame);
        if (raceEnabled && roadside?.IsTrialRunning != true) OfferRace(world, frame, pressed);
    }

    internal static void CaptureHarunaTraffic() => traffic?.CaptureHaruna();

    internal static bool IsLocationActionKey(string label) => label == KotoSouthKibaGarage.KeyName ||
        label == KotoTatsumiMeetspot.KeyName || label == raceKeyName || label == $"F{roadsideKey}";

    internal static void BeginArrivalPreparation()
    {
        KotoNavigation.BeginPreparation();
        KotoGeometryBehaviour.BeginInteriorPreparation(KotoGeometryProbe.GameplayContentPath);
    }

    internal static bool PrepareArrivalContent() => KotoGeometryBehaviour.FinishInteriorPreparation() & KotoNavigation.PrepareArrival();


    internal static void AddInteriorLights(Transform frame, string id) => lighting?.AddInterior(frame, id);

    internal static bool OwnsRacePlayer(drivingScene world, int saveId) => race?.OwnsRacePlayer(world, saveId) == true;

    internal static bool TryGetRacePlayerWorldPosition(drivingScene world, int saveId, out Vector3 position)
    {
        position = default;
        return race != null && race.TryGetRacePlayerWorldPosition(world, saveId, out position);
    }

    internal static bool TryGetSettledPlayer(out RCC_CarControllerV3 player)
    {
        player = null;
        return race is { Settled: true } && race.TryGetSettledPlayer(out player);
    }

    internal static bool BeforeMapReturn()
    {
        KotoNavigation.CloseFullMap();
        if (race is { Settled: false })
        {
            try { race.RequestReturnToKoto(); }
            catch (Exception error) { log.LogWarning(error); }
            Report("Сначала вернись на дорогу Кото после заезда.");
            return false;
        }
        if (!KotoSouthKibaGarage.BeforeMapReturn())
        {
            Report("Выйди из гаража South Kiba, чтобы вернуться на Харуну.");
            return false;
        }
        if (!KotoTatsumiMeetspot.BeforeMapReturn())
        {
            Report("Вернись к машине на Tatsumi PA, чтобы выехать на Харуну.");
            return false;
        }
        return true;
    }

    internal static void OnMapReturnStarted() => StopRoadFeatures();

    internal static void OnHarunaRestored() => KotoSouthKibaGarage.OnHarunaRestored();

    internal static void OnStockHandoff()
    {
        KotoSouthKibaGarage.OnStockHandoff();
        KotoTatsumiMeetspot.OnStockHandoff();
        StopRoadFeatures();
    }

    private static void StopRoadFeatures()
    {
        KotoNavigation.EndVisit();
        try { race?.Dispose(); }
        catch (Exception error) { log.LogWarning(error); }
        finally { race = null; }
        try { traffic?.Suspend(); }
        catch (Exception error) { log.LogWarning(error); }
        KotoBakedLighting.Restore();
        lighting?.ReleaseVisit();
        roadside?.Cancel();
        lastRoadsideOffer = null;
        raceOffered = false;
    }

    private static void OfferRace(drivingScene world, Transform frame, bool pressed)
    {
        var now = Time.realtimeSinceStartup;
        if (!pressed && now < nextOffer) return;
        nextOffer = now + 0.4f;
        if (!KotoArakawaRace.TryGetStartOffer(world, frame, out var prompt))
        {
            raceOffered = false;
            return;
        }
        if (!raceOffered)
        {
            raceOffered = true;
            Report(prompt.Replace("F9", raceKeyName, StringComparison.Ordinal));
        }
        if (!pressed) return;
        try
        {
            race?.Dispose();
            traffic?.Pause();
            var streaming = geometry;
            race = KotoArakawaRace.Begin(world, frame,
                () => PrologueSwitch.IsPrologueActive && PrologueSwitch.SaveSuspended,
                sector => streaming.PinSectors(new[] { sector }), message => log.LogInfo($"KOTO RACE {message}"));
            firstRaceSample = true;
            raceRecoveryRequested = false;
            announcedRaceStatus = null;
        }
        catch (Exception failure)
        {
            log.LogWarning(failure);
            geometry.ReleasePins();
            Report("Не удалось запустить заезд. Остановись у старта и попробуй снова.");
        }
    }

    private static void TickRace()
    {
        try
        {
            race.Tick();
            if (race.Settled) geometry.ReleasePins();
            if (firstRaceSample || announcedRaceStatus != race.Status)
            {
                firstRaceSample = false;
                announcedRaceStatus = race.Status;
                if (race.Settled || race.ReturningToKoto) Report(announcedRaceStatus);
            }
        }
        catch (Exception error)
        {
            if (raceRecoveryRequested) return;
            raceRecoveryRequested = true;
            log.LogError(error);
            Report("Заезд остановлен. Возвращаю машину на дорогу Кото.");
            try { race.RequestReturnToKoto(); }
            catch (Exception failure) { log.LogError(failure); }
        }
    }

    private static void TickRoadside(drivingScene world, Transform frame)
    {
        if (roadside == null) return;
        try
        {
            var pressed = ReadKey(roadsideKey, ref roadsideKeyHeld);
            if (roadside.Tick(world, frame, out var notice)) Report(notice);
            if (pressed && roadside.TryInteract(world, frame, out var result)) Report(RoadsideKeyText(result));
            var now = Time.realtimeSinceStartup;
            if (now < nextRoadsideOffer || roadside.IsTrialRunning) return;
            nextRoadsideOffer = now + .5f;
            if (!roadside.TryGetOffer(world, frame, out var offer)) lastRoadsideOffer = null;
            else if (!string.Equals(offer, lastRoadsideOffer, StringComparison.Ordinal))
            {
                lastRoadsideOffer = offer;
                Report(RoadsideKeyText(offer));
            }
        }
        catch (Exception error)
        {
            log.LogError(error);
            roadside.Cancel();
            roadside = null;
        }
    }

    private static string RoadsideKeyText(string message) => message.Replace("F6", $"F{roadsideKey}", StringComparison.Ordinal);

    private static bool ReadKey(int key, ref bool wasHeld)
    {
        var state = GetAsyncKeyState(0x6F + key);
        var held = (state & 0x8000) != 0;
        var pressed = Application.isFocused && !wasHeld && (held || (state & 1) != 0);
        wasHeld = held;
        return pressed;
    }

    private static int ParseKey(string key, int fallback)
    {
        var text = key.Trim().ToUpperInvariant();
        return text.Length is (2 or 3) && text[0] == 'F' && int.TryParse(text.AsSpan(1), out var number) && number is >= 1 and <= 12
            ? number : fallback;
    }

    internal static void Report(string message)
    {
        log.LogInfo(message);
        try { StatusBanner.Show(false, message, "", (StatusBannerId)StatusBannerId.Generic); }
        catch (Exception error) { log.LogDebug(error.Message); }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
