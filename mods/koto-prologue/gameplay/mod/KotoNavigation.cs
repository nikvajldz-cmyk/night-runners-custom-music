using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NR.Koto;
using PlanetJem.Races;
using PlanetJem.Roads.Locations;
using PlanetJem.Roads.Navigation;
using PlanetJem.UI.PauseMap;
using UnityEngine;

internal static class KotoNavigation
{
    private sealed class Prepared
    {
        internal readonly KotoMapData Data;
        internal readonly KotoMapRouting Routing;
        internal Prepared(KotoMapData data, KotoMapRouting routing) => (Data, Routing) = (data, routing);
    }

    private sealed class WaypointResult
    {
        internal readonly KotoMapPoint Point;
        internal readonly KotoMapRoute Route;
        internal WaypointResult(KotoMapPoint point, KotoMapRoute route) => (Point, Route) = (point, route);
    }

    private static ManualLogSource log;
    private static string content;
    private static bool enabled;
    private static bool showMini;
    private static int key;
    private static string keyLabel;
    private static bool keyHeld;
    private static bool stockOpenRequested;
    private static bool loadFailed;
    private static KotoMapMarker[] raceMarkers;
    private static Task<Prepared> preparing;
    private static Prepared prepared;
    private static KotoMapOverlay overlay;
    private static RCC_CarControllerV3 modalDriver;
    private static bool modal;
    private static bool savedControls;
    private static bool savedCursor;
    private static bool pausedWhenOpened;
    private static CursorLockMode savedLock;
    private static KotoMapPoint player;
    private static float heading;
    private static bool hasPlayer;
    private static Task<WaypointResult> waypointWork;
    private static WaypointResult waypoint;
    private static KotoRaceCourse raceShown;

    internal static bool IsReady => overlay?.IsPrepared == true;
    internal static bool FullMapOpen => modal;
    internal static string MapKeyLabel => ActualKey().label;
    private static bool ReplacesStockMap => IsReady && PrologueSwitch.IsPrologueActive && PrologueSwitch.SaveSuspended;


    internal static void Initialize(ConfigFile config, ManualLogSource source, string root, bool practiceRaces)
    {
        log = source;
        content = root;
        enabled = config.Bind("Controls", "KotoMapEnabled", true, "Use the map and minimap for the original Koto world.").Value;
        showMini = config.Bind("Controls", "KotoMinimap", true, "Show the Koto minimap when driving in Koto.").Value;
        var setting = config.Bind("Controls", "KotoMapKey", "M", "Key to open the Koto map. A–Z or F1–F12.").Value;
        (keyLabel, key) = ReadSetting(setting);
        if (!enabled) return;

        var starts = new List<KotoMapMarker>();
        if (practiceRaces)
            foreach (var course in KotoRaceCourse.Enabled)
                starts.Add(new KotoMapMarker(KotoMapMarkerKind.RaceStart, $"race-{(int)course.Id}", course.Name, Point(course.Approach)));
        raceMarkers = starts.ToArray();

        var harmony = new Harmony("nr.prologue.navigation");
        foreach (var patch in new[] { typeof(StockRoadMap), typeof(StockMapIcons), typeof(StockMapScreen), typeof(StockRaceDestination) })
        {
            try { harmony.PatchAll(patch); }
            catch (Exception error) { log.LogWarning($"Koto navigation hook {patch.Name}: {error.Message}"); }
        }
    }

    internal static void BeginPreparation()
    {
        if (!enabled || preparing != null || IsReady || loadFailed) return;
        preparing = Task.Run(() =>
        {
            var data = KotoMapData.Load(content, raceMarkers);
            return new Prepared(data, KotoMapRouting.Create(data));
        });
    }

    internal static bool PrepareArrival()
    {
        if (!enabled || IsReady || loadFailed) return true;
        BeginPreparation();
        if (!preparing.IsCompleted) return false;
        try
        {
            prepared = preparing.GetAwaiter().GetResult();
            foreach (var warning in prepared.Data.Warnings) log.LogWarning($"Koto map: {warning}");
            overlay = new KotoMapOverlay { KeyLabel = ActualKey().label, RequestWaypoint = RequestWaypoint, ClearWaypoint = ClearWaypoint };
            overlay.Prepare(prepared.Data);
            log.LogInfo($"KOTO NAVIGATION ready: {prepared.Data.Roads.Length} original lanes, {prepared.Data.Markers.Length} location and event markers.");
        }
        catch (Exception error)
        {
            log.LogWarning($"Koto map unavailable in this visit: {error.Message}");
            loadFailed = true;
            overlay?.Dispose();
            overlay = null;
            prepared = null;
        }
        finally { preparing = null; }
        return true;
    }

    internal static void Tick(Transform worldFrame, GodConstant game, RCC_CarControllerV3 driver, bool insideRoom, KotoRaceCourse practice)
    {
        if (!ReplacesStockMap) return;
        var body = driver ? driver.rigid : null;
        Vector3 local = default;
        hasPlayer = body && worldFrame && PrologueSwitch.TryGetProloguePlayerPosition(out local);
        if (hasPlayer)
        {
            var forward = worldFrame.InverseTransformDirection(driver.transform.forward);
            heading = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            player = Point(local);
            overlay.SetPlayer(player, heading);
        }

        if (modal && (!hasPlayer || modalDriver != driver || insideRoom || practice != null || game.quittingGame ||
                      game.gameIsPaused != pausedWhenOpened || body.linearVelocity.sqrMagnitude > 5.0f))
            CloseFullMap();

        var (label, actual) = ActualKey();
        overlay.KeyLabel = label;
        var down = (GetAsyncKeyState(actual) & 0x8000) != 0;
        var pressed = down && !keyHeld && Application.isFocused;
        keyHeld = down;
        var stockRequest = stockOpenRequested;
        stockOpenRequested = false;
        if (pressed && modal) CloseFullMap();
        else if ((pressed || stockRequest) && !modal && hasPlayer && !insideRoom && practice == null &&
                 !game.quittingGame && (stockRequest || !game.gameIsPaused))
        {
            if (body.linearVelocity.sqrMagnitude <= 1.0f) OpenFullMap(game, driver);
            else KotoPlayable.Report("Остановись, чтобы открыть карту Кото.");
        }

        ApplyPendingWaypoint();
        if (practice != raceShown)
        {
            raceShown = practice;
            if (practice == null) ShowWaypoint();
            else
            {
                var points = new KotoMapPoint[practice.Waypoints.Length + 1];
                points[0] = Point(practice.Approach);
                for (var i = 0; i < practice.Waypoints.Length; i++) points[i + 1] = Point(practice.Waypoints[i]);
                overlay.SetRoute(points, Point(practice.Finish.Position));
            }
        }

        if (modal)
        {
            Cursor.lockState = (CursorLockMode)CursorLockMode.None;
            Cursor.visible = true;
        }
        overlay.SetVisibility(showMini && hasPlayer && !insideRoom && !game.gameIsPaused, modal);
    }

    internal static void Draw()
    {
        if (ReplacesStockMap) overlay.Draw();
    }

    internal static void EndVisit()
    {
        CloseFullMap();
        overlay?.SetVisibility(false, false);
        raceShown = null;
        waypoint = null;
        waypointWork = null;
        stockOpenRequested = false;
        hasPlayer = false;
        overlay?.SetRoute(Array.Empty<KotoMapPoint>());
    }

    internal static void CloseFullMap()
    {
        if (!modal) return;
        modal = false;
        var driver = GodConstant.Instance?.floatingPoint_drivingScene?.playerCar;
        if (modalDriver && driver == modalDriver && !pausedWhenOpened)
            modalDriver.canControl = savedControls;
        modalDriver = null;
        Cursor.lockState = savedLock;
        Cursor.visible = savedCursor;
        overlay?.SetVisibility(showMini, false);
    }

    private static void OpenFullMap(GodConstant game, RCC_CarControllerV3 driver)
    {
        modal = true;
        modalDriver = driver;
        pausedWhenOpened = game.gameIsPaused;
        savedControls = driver.canControl;
        savedLock = Cursor.lockState;
        savedCursor = Cursor.visible;
        if (!pausedWhenOpened) driver.canControl = false;
        Cursor.lockState = (CursorLockMode)CursorLockMode.None;
        Cursor.visible = true;
    }

    private static bool RequestWaypoint(KotoMapPoint selected)
    {
        if (!modal || !hasPlayer || prepared?.Routing == null || waypointWork != null ||
            !float.IsFinite(selected.X) || !float.IsFinite(selected.Z)) return false;
        var from = player;
        var angle = heading * Mathf.Deg2Rad;
        var direction = new KotoMapPoint(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
        var routing = prepared.Routing;
        waypointWork = Task.Run(() =>
        {
            if (routing.TryBuild(from, direction, selected, out var route)) return new WaypointResult(route.Destination, route);
            if (routing.TrySnapDestination(from, selected, out var snapped)) return new WaypointResult(snapped, null);
            return new WaypointResult(selected, null);
        });
        return true;
    }

    private static void ApplyPendingWaypoint()
    {
        if (waypointWork is not { IsCompleted: true }) return;
        try
        {
            waypoint = waypointWork.GetAwaiter().GetResult();
            if (raceShown == null) ShowWaypoint();
            KotoPlayable.Report(waypoint.Route != null ? $"Маршрут Кото · {waypoint.Route.DistanceMeters / 1000f:F1} км"
                : "Метка поставлена. Для неё нет связанного маршрута Кото.");
        }
        catch (Exception error) { log.LogWarning($"Koto waypoint routing: {error.Message}"); }
        finally { waypointWork = null; }
    }

    private static void ClearWaypoint()
    {
        waypointWork = null;
        waypoint = null;
        if (raceShown == null) ShowWaypoint();
    }

    private static void ShowWaypoint() => overlay.SetRoute(waypoint?.Route?.Points ?? Array.Empty<KotoMapPoint>(), waypoint?.Point);

    private static (string label, int value) ReadSetting(string setting)
    {
        var text = setting.Trim().ToUpperInvariant();
        if (text.Length == 1 && text[0] is >= 'A' and <= 'Z') return (text, text[0]);
        if (text.Length is 2 or 3 && text[0] == 'F' && int.TryParse(text.AsSpan(1), out var function) && function is >= 1 and <= 12)
            return ($"F{function}", 0x6F + function);
        return ("M", 'M');
    }

    private static (string label, int value) ActualKey() => keyLabel == PrologueSwitch.KeyName || KotoPlayable.IsLocationActionKey(keyLabel)
        ? ("M", 'M') : (keyLabel, key);

    private static KotoMapPoint Point(Vector3 value) => new(value.x, value.y, value.z);

    [HarmonyPatch(typeof(MinimapView), nameof(MinimapView.Show))]
    private static class StockRoadMap
    {
        private static void Prefix(ref bool __1)
        {
            if (ReplacesStockMap) __1 = true;
        }
    }

    [HarmonyPatch(typeof(MinimapPoiDisplay), nameof(MinimapPoiDisplay.ShouldShowMinimapIcons))]
    private static class StockMapIcons
    {
        private static void Postfix(ref bool __result)
        {
            if (ReplacesStockMap) __result = false;
        }
    }

    [HarmonyPatch(typeof(PauseMapScreen), nameof(PauseMapScreen.TryOpenShell))]
    private static class StockMapScreen
    {
        private static bool Prefix(ref bool __result)
        {
            if (!ReplacesStockMap) return true;
            stockOpenRequested = true;
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(RaceHost), nameof(RaceHost.ShowFinishDestination))]
    private static class StockRaceDestination
    {
        private static bool Prefix(RaceHost __instance) => !ReplacesStockMap || !KotoArakawaRace.OwnsPracticeHost(__instance);
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);
}
