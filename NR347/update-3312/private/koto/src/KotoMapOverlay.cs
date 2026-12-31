using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed class KotoMapOverlay : IDisposable
{
    private const int AtlasResolution = 1536;
    private const float MiniMapHalfHeight = 300f;
    private const float MapMarginMeters = 90f;
    private const float MarkerHitRadius = 13f;

    private static readonly Color Page = new(0.035f, 0.055f, 0.08f, 0.99f);
    private static readonly Color Panel = new(0.061f, 0.095f, 0.132f, 0.98f);
    private static readonly Color Canvas = new(0.045f, 0.076f, 0.108f, 0.98f);
    private static readonly Color Grid = new(0.34f, 0.52f, 0.64f, 0.11f);
    private static readonly Color Border = new(0.23f, 0.38f, 0.48f, 0.73f);
    private static readonly Color Text = new(0.93f, 0.97f, 1f, 1f);
    private static readonly Color Muted = new(0.64f, 0.75f, 0.83f, 1f);
    private static readonly Color Accent = new(0.37f, 0.91f, 0.84f, 1f);
    private static readonly Color DeepWater = new(0.024f, 0.048f, 0.076f, 0.96f);
    private static readonly (KotoMapMarkerKind kind, string label)[] Legend =
    {
        (KotoMapMarkerKind.Garage, "Гараж"),
        (KotoMapMarkerKind.Workshop, "Мастерская"),
        (KotoMapMarkerKind.Tatsumi, "Место встречи"),
        (KotoMapMarkerKind.TimeTrial, "Заезд на время"),
        (KotoMapMarkerKind.Etc, "Контроль скорости ETC"),
        (KotoMapMarkerKind.RaceStart, "Старт гонки"),
    };

    private KotoMapData data;
    private readonly HashSet<KotoMapMarkerKind> visibleKinds = new();
    private Texture2D roads;
    private Texture2D route;
    private IReadOnlyList<KotoMapPoint> currentRoute;
    private Texture2D markerIcon;
    private Texture2D playerIcon;
    private float minX;
    private float maxX;
    private float minZ;
    private float maxZ;
    private int atlasWidth;
    private int atlasHeight;
    private float viewX;
    private float viewZ;
    private float zoom = 1f;
    private KotoMapPoint player;
    private KotoMapPoint? waypoint;
    private float heading;
    private bool hasPlayer;
    private bool fullVisible;
    private bool miniVisible;
    private bool dragging;
    private bool drawErrorLogged;
    private Rect lastPaintBounds;
    private int lastPaintFrame = -1;
    private bool lastPaintWasFull;
    private float waypointRejectedUntil;
    private string playerCoordinates = string.Empty;
    private int lastPlayerX = int.MinValue;
    private int lastPlayerY = int.MinValue;
    private int lastPlayerZ = int.MinValue;
    private GUIStyle regular;
    private GUIStyle heavy;

    internal bool IsPrepared => roads != null;
    internal bool IsFullMapVisible => fullVisible;
    internal string KeyLabel { get; set; } = "M";
    internal Func<KotoMapPoint, bool> RequestWaypoint { get; set; }
    internal Action ClearWaypoint { get; set; }

    internal void Prepare(KotoMapData source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (ReferenceEquals(data, source) && roads && markerIcon && playerIcon) return;
        Dispose();

        minX = source.Bounds.MinX - MapMarginMeters;
        maxX = source.Bounds.MaxX + MapMarginMeters;
        minZ = source.Bounds.MinZ - MapMarginMeters;
        maxZ = source.Bounds.MaxZ + MapMarginMeters;
        float longest = Mathf.Max(maxX - minX, maxZ - minZ);
        if (!float.IsFinite(longest) || longest <= MapMarginMeters)
            throw new InvalidOperationException("Koto map bounds have no readable extent.");
        atlasWidth = Math.Max(2, (int)MathF.Ceiling((maxX - minX) / longest * AtlasResolution));
        atlasHeight = Math.Max(2, (int)MathF.Ceiling((maxZ - minZ) / longest * AtlasResolution));

        byte[] pixels = new byte[checked(atlasWidth * atlasHeight * 4)];
        // The source graph includes both public lanes and short junction splines.
        // Paint in altitude order so the overpass stays readable at a crossing.
        for (var deck = 0; deck < 3; deck++)
        {
            foreach (var road in source.Roads)
            {
                for (var index = 1; index < road.Points.Length; index++)
                {
                    var a = road.Points[index - 1];
                    var b = road.Points[index];
                    var height = (a.Y + b.Y) * 0.5f;
                    var segmentDeck = height < -10f ? 0 : height < 10f ? 1 : 2;
                    if (segmentDeck != deck) continue;
                    var shade = RoadColor(deck, road.CanSpawn);
                    DrawSegment(pixels, a, b, road.CanSpawn ? 2 : 1, shade);
                }
            }
        }

        try
        {
            roads = Upload("Koto Roads", pixels, atlasWidth, atlasHeight);
            markerIcon = MakeIcon("Koto POI", 18, playerArrow: false);
            playerIcon = MakeIcon("Koto Player", 30, playerArrow: true);
            data = source;
            visibleKinds.Clear();
            foreach (var marker in source.Markers) visibleKinds.Add(marker.Kind);
            CenterMap();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void SetPlayer(KotoMapPoint position, float headingDegrees)
    {
        hasPlayer = float.IsFinite(position.X) && float.IsFinite(position.Z);
        if (!hasPlayer) return;
        player = position;
        heading = float.IsFinite(headingDegrees) ? headingDegrees : 0f;
    }

    internal void SetVisibility(bool minimap, bool fullMap)
    {
        miniVisible = minimap;
        fullVisible = fullMap;
        if (!fullMap) dragging = false;
    }

    internal void SetWaypoint(KotoMapPoint? point) => waypoint = point;

    internal void SetRoute(IReadOnlyList<KotoMapPoint> points, KotoMapPoint? destination = null)
    {
        waypoint = destination;
        if (points == null || points.Count < 2)
        {
            Release(ref route);
            currentRoute = null;
            return;
        }
        if (!roads || ReferenceEquals(currentRoute, points)) return;
        byte[] raster = new byte[checked(atlasWidth * atlasHeight * 4)];
        var edge = new Color32(10, 85, 101, 255);
        var core = new Color32(86, 225, 218, 255);
        for (var i = 1; i < points.Count; i++) DrawSegment(raster, points[i - 1], points[i], 5, edge);
        for (var i = 1; i < points.Count; i++) DrawSegment(raster, points[i - 1], points[i], 2, core);
        var next = Upload("Koto Route", raster, atlasWidth, atlasHeight);
        Release(ref route);
        route = next;
        currentRoute = points;
    }

    internal bool TryGetLastPaint(out Rect bounds, out bool fullMap, out int frame)
    {
        bounds = lastPaintBounds;
        fullMap = lastPaintWasFull;
        frame = lastPaintFrame;
        return frame >= 0;
    }

    internal void Draw()
    {
        if ((!miniVisible && !fullVisible) || data == null || !roads) return;
        var current = Event.current;
        if (current == null) return;
        var previousDepth = GUI.depth;
        var previousColor = GUI.color;
        var previousBackground = GUI.backgroundColor;
        try
        {
            // The transition curtain uses -10000 and must remain on top.
            GUI.depth = -4500;
            GUI.backgroundColor = Color.white;
            var unit = Mathf.Clamp(Screen.height / 900f, 0.67f, 1.4f);
            if (fullVisible) DrawFullMap(current, unit);
            else if (hasPlayer && (int)current.type == EventType.Repaint) DrawMinimap(unit);
        }
        catch (Exception error)
        {
            if (drawErrorLogged) return;
            drawErrorLogged = true;
            KotoGeometryProbe.Trace.LogWarning($"Koto map overlay: {error}");
        }
        finally
        {
            GUI.color = previousColor;
            GUI.backgroundColor = previousBackground;
            GUI.depth = previousDepth;
        }
    }

    private void DrawFullMap(Event input, float unit)
    {
        float screenWidth = Screen.width;
        float screenHeight = Screen.height;
        float padding = 28f * unit;
        float header = 104f * unit;
        float infoWidth = screenWidth >= 680f ? Mathf.Min(282f * unit, screenWidth * 0.31f) : 0f;
        float gap = infoWidth > 0f ? 16f * unit : 0f;
        var surface = new Rect(padding, header, screenWidth - padding * 2f - infoWidth - gap,
            screenHeight - header - 36f * unit);
        var info = new Rect(padding + surface.width + gap, header, infoWidth, surface.height);
        if (surface.width < 40f || surface.height < 40f) return;

        var fittedScale = Mathf.Min(surface.width / (maxX - minX), surface.height / (maxZ - minZ)) * 0.94f;
        var scale = fittedScale * zoom;
        if ((int)input.type != EventType.Repaint)
        {
            HandleMapInput(input, surface, info, fittedScale, unit);
            return;
        }

        Fill(new Rect(0f, 0f, screenWidth, screenHeight), Page);
        Fill(new Rect(padding, 26f * unit, 35f * unit, 3f * unit), Accent);
        Label(new Rect(padding, 31f * unit, 390f * unit, 45f * unit), "Кото", 42f * unit, Text, bold: true);
        Label(new Rect(padding + 2f * unit, 73f * unit, 370f * unit, 24f * unit), "Карта дорог C1", 15f * unit, Muted);
        Label(new Rect(screenWidth - padding - 230f * unit, 47f * unit, 230f * unit, 24f * unit),
            $"{KeyLabel}  Закрыть карту", 15f * unit, Muted, right: true);

        int nearby = HitMarker(input.mousePosition, surface, viewX, viewZ, scale, MarkerHitRadius * unit);
        DrawMapSurface(surface, viewX, viewZ, scale, unit, mini: false, nearby);
        if (info.width > 0f) DrawInformation(info, nearby, unit);
        Label(new Rect(padding, screenHeight - 30f * unit, surface.width, 20f * unit),
            Time.realtimeSinceStartup < waypointRejectedUntil ? "Рядом нет дороги для метки." :
                RequestWaypoint == null ? "Колесо  Масштаб    ПКМ  Перемещение" : "Колесо  Масштаб    ПКМ  Перемещение    ЛКМ  Поставить метку",
            13f * unit, Time.realtimeSinceStartup < waypointRejectedUntil ? Accent : Muted);
    }

    private void DrawMinimap(float unit)
    {
        float width = 248f * unit;
        float height = 174f * unit;
        float right = 22f * unit;
        float top = 72f * unit;
        var header = new Rect(Screen.width - right - width, top, width, 31f * unit);
        var surface = new Rect(header.x, header.y + header.height, width, height);
        Fill(header, Panel);
        Fill(new Rect(header.x, header.y, 3f * unit, header.height), Accent);
        Label(new Rect(header.x + 13f * unit, header.y, width - 25f * unit, header.height), "КОТО", 15f * unit, Text, bold: true);
        Label(new Rect(header.x, header.y, width - 11f * unit, header.height), "C1", 12f * unit, Muted, right: true);
        DrawMapSurface(surface, player.X, player.Z, height / (MiniMapHalfHeight * 2f), unit, mini: true, hovered: -1);
    }

    private void DrawMapSurface(Rect surface, float centerX, float centerZ, float scale, float unit, bool mini, int hovered)
    {
        Fill(surface, Border);
        var viewport = new Rect(surface.x + 1f, surface.y + 1f, surface.width - 2f, surface.height - 2f);
        GUI.BeginGroup(viewport);
        try
        {
            float width = viewport.width;
            float height = viewport.height;
            Fill(new Rect(0f, 0f, width, height), mini ? DeepWater : Canvas);
            DrawGrid(width, height, centerX, centerZ, scale, mini ? 150f : 500f);

            var start = Project(minX, maxZ, width, height, centerX, centerZ, scale);
            var atlasRect = new Rect(start.x, start.y, (maxX - minX) * scale, (maxZ - minZ) * scale);
            Tint(atlasRect, roads, Color.white);
            if (route) Tint(atlasRect, route, Color.white);
            float radius = (mini ? 4.5f : 6.5f) * unit;
            for (var index = 0; index < data.Markers.Length; index++)
            {
                var marker = data.Markers[index];
                var position = Project(marker.Position.X, marker.Position.Z, width, height, centerX, centerZ, scale);
                if (!InView(position, width, height)) continue;
                DrawPoi(position, radius, MarkerColor(marker.Kind), index == hovered);
            }
            if (waypoint is { } pin)
            {
                var position = Project(pin.X, pin.Z, width, height, centerX, centerZ, scale);
                if (InView(position, width, height)) DrawPoi(position, radius + 2f * unit, Accent, true);
            }
            if (hasPlayer)
            {
                var position = Project(player.X, player.Z, width, height, centerX, centerZ, scale);
                if (InView(position, width, height)) DrawPlayer(position, (mini ? 23f : 28f) * unit);
            }
            DrawCompassAndScale(width, height, scale, unit, mini);
        }
        finally
        {
            GUI.EndGroup();
        }
        lastPaintBounds = viewport;
        lastPaintWasFull = !mini;
        lastPaintFrame = Time.frameCount;
    }

    private void DrawInformation(Rect box, int selected, float unit)
    {
        Fill(box, Panel);
        float left = box.x + 16f * unit;
        float width = box.width - 30f * unit;
        float at = box.y + 16f * unit;
        Label(new Rect(left, at, width, 24f * unit), "ОБОЗНАЧЕНИЯ", 14f * unit, Text, bold: true);
        at += 38f * unit;
        foreach (var (kind, title) in Legend)
        {
            if (!visibleKinds.Contains(kind)) continue;
            DrawLegendRow(left, width, at, unit, kind, title);
            at += 29f * unit;
        }

        at += 6f * unit;
        Fill(new Rect(left, at, width, 1f), Border);
        at += 14f * unit;
        if (selected >= 0)
        {
            var marker = data.Markers[selected];
            Label(new Rect(left, at, width, 25f * unit), MarkerKindName(marker.Kind), 13f * unit, MarkerColor(marker.Kind));
            Label(new Rect(left, at + 24f * unit, width, 51f * unit), marker.Title, 15f * unit, Text, bold: true, wrap: true);
        }
        else if (waypoint != null)
        {
            Label(new Rect(left, at, width, 29f * unit), route ? "МАРШРУТ ПО ДОРОГАМ" : "МЕТКА НА КАРТЕ", 14f * unit, Accent, bold: true);
            if (ClearWaypoint != null)
            {
                var clear = ClearButton(box, unit);
                Fill(clear, Canvas);
                Label(new Rect(clear.x + 9f * unit, clear.y, clear.width - 14f * unit, clear.height), "Снять метку", 14f * unit, Text);
            }
        }
        if (hasPlayer && box.height > 390f * unit)
            Label(new Rect(left, box.yMax - 53f * unit, width, 31f * unit), Coordinates(), 12f * unit, Muted, wrap: true);
    }

    private void HandleMapInput(Event input, Rect surface, Rect info, float fittedScale, float unit)
    {
        var pointer = input.mousePosition;
        int type = (int)input.type;
        bool overMap = Contains(surface, pointer);
        if (type == EventType.MouseUp && input.button == 1)
        {
            if (dragging) input.Use();
            dragging = false;
            return;
        }
        if (type == EventType.MouseDrag && dragging)
        {
            viewX -= input.delta.x / (fittedScale * zoom);
            viewZ += input.delta.y / (fittedScale * zoom);
            ClampCenter();
            input.Use();
            return;
        }
        if (type == EventType.ScrollWheel && overMap)
        {
            var cursor = Unproject(pointer, surface, viewX, viewZ, fittedScale * zoom);
            zoom = Mathf.Clamp(zoom * Mathf.Pow(1.15f, -input.delta.y), 0.9f, 6f);
            var after = Unproject(pointer, surface, viewX, viewZ, fittedScale * zoom);
            viewX += cursor.X - after.X;
            viewZ += cursor.Z - after.Z;
            ClampCenter();
            input.Use();
            return;
        }
        if (type != EventType.MouseDown) return;
        if (overMap && input.button == 1)
        {
            dragging = true;
            input.Use();
        }
        else if (overMap && input.button == 0 && RequestWaypoint != null)
        {
            float scale = fittedScale * zoom;
            int marker = HitMarker(pointer, surface, viewX, viewZ, scale, MarkerHitRadius * unit);
            var point = marker >= 0 ? data.Markers[marker].Position : Unproject(pointer, surface, viewX, viewZ, scale);
            waypointRejectedUntil = RequestWaypoint(point) ? 0f : Time.realtimeSinceStartup + 3f;
            input.Use();
        }
        else if (input.button == 0 && waypoint != null && ClearWaypoint != null && info.width > 0f && Contains(ClearButton(info, unit), pointer))
        {
            ClearWaypoint();
            input.Use();
        }
    }

    private int HitMarker(Vector2 pointer, Rect surface, float centerX, float centerZ, float scale, float radius)
    {
        if (!Contains(surface, pointer)) return -1;
        pointer.x -= surface.x;
        pointer.y -= surface.y;
        var closest = radius * radius;
        int selected = -1;
        for (var index = 0; index < data.Markers.Length; index++)
        {
            var marker = data.Markers[index];
            var position = Project(marker.Position.X, marker.Position.Z, surface.width, surface.height, centerX, centerZ, scale);
            float x = pointer.x - position.x;
            float y = pointer.y - position.y;
            float squared = x * x + y * y;
            if (squared > closest) continue;
            closest = squared;
            selected = index;
        }
        return selected;
    }

    private static Rect ClearButton(Rect box, float unit) => new(box.x + 16f * unit, box.yMax - 92f * unit,
        box.width - 30f * unit, 30f * unit);

    private static Vector2 Project(float x, float z, float width, float height, float centerX, float centerZ, float scale) =>
        new(width * 0.5f + (x - centerX) * scale, height * 0.5f + (centerZ - z) * scale);

    private static KotoMapPoint Unproject(Vector2 pointer, Rect surface, float centerX, float centerZ, float scale) =>
        new(centerX + (pointer.x - surface.x - surface.width * 0.5f) / scale, float.NaN,
            centerZ - (pointer.y - surface.y - surface.height * 0.5f) / scale);

    private static bool InView(Vector2 point, float width, float height) => point.x >= 0f && point.x <= width && point.y >= 0f && point.y <= height;

    private static bool Contains(Rect rect, Vector2 point) => point.x >= rect.x && point.x < rect.xMax && point.y >= rect.y && point.y < rect.yMax;

    private void CenterMap()
    {
        viewX = (minX + maxX) * 0.5f;
        viewZ = (minZ + maxZ) * 0.5f;
        zoom = 1f;
    }

    private void ClampCenter()
    {
        viewX = Mathf.Clamp(viewX, minX, maxX);
        viewZ = Mathf.Clamp(viewZ, minZ, maxZ);
    }

    private string Coordinates()
    {
        int x = (int)MathF.Round(player.X);
        int y = float.IsFinite(player.Y) ? (int)MathF.Round(player.Y) : 0;
        int z = (int)MathF.Round(player.Z);
        if (x == lastPlayerX && y == lastPlayerY && z == lastPlayerZ) return playerCoordinates;
        lastPlayerX = x;
        lastPlayerY = y;
        lastPlayerZ = z;
        playerCoordinates = $"X {x}   Z {z}   ·   высота {y} м";
        return playerCoordinates;
    }

    private void DrawGrid(float width, float height, float centerX, float centerZ, float scale, float interval)
    {
        float left = centerX - width / (2f * scale);
        float top = centerZ + height / (2f * scale);
        float spacing = interval * scale;
        for (var x = (MathF.Ceiling(left / interval) * interval - left) * scale; x < width; x += spacing)
            Fill(new Rect(x, 0f, 1f, height), Grid);
        for (var y = (top - MathF.Floor(top / interval) * interval) * scale; y < height; y += spacing)
            Fill(new Rect(0f, y, width, 1f), Grid);
    }

    private void DrawCompassAndScale(float width, float height, float scale, float unit, bool mini)
    {
        float compassSize = (mini ? 21f : 31f) * unit;
        float inset = 8f * unit;
        var compass = new Rect(width - inset - compassSize, inset, compassSize, compassSize);
        Fill(compass, Panel);
        Label(compass, "N", (mini ? 12f : 16f) * unit, Text, bold: true, centered: true);

        int meters = mini ? 100 : scale * 100f > 68f * unit ? 100 : scale * 250f > 60f * unit ? 250 : 500;
        float bar = meters * scale;
        float x = inset + 3f * unit;
        float y = height - inset - 2f * unit;
        Fill(new Rect(x, y, bar, 1.5f), Muted);
        Fill(new Rect(x, y - 4f * unit, 1.5f, 5f * unit), Muted);
        Fill(new Rect(x + bar, y - 4f * unit, 1.5f, 5f * unit), Muted);
        Label(new Rect(x, y - 21f * unit, bar + 35f * unit, 16f * unit), $"{meters} м", 11f * unit, Muted);
    }

    private void DrawLegendRow(float left, float width, float top, float unit, KotoMapMarkerKind kind, string title)
    {
        DrawPoi(new Vector2(left + 6f * unit, top + 11f * unit), 5.4f * unit, MarkerColor(kind), false);
        Label(new Rect(left + 19f * unit, top, width - 19f * unit, 22f * unit), title, 14f * unit, Text);
    }

    private void DrawPoi(Vector2 position, float radius, Color color, bool emphasis)
    {
        if (emphasis) Tint(new Rect(position.x - radius - 3f, position.y - radius - 3f, radius * 2f + 6f, radius * 2f + 6f), markerIcon, new Color(color.r, color.g, color.b, 0.28f));
        Tint(new Rect(position.x - radius, position.y - radius, radius * 2f, radius * 2f), markerIcon, color);
    }

    private void DrawPlayer(Vector2 point, float size)
    {
        var matrix = GUI.matrix;
        try
        {
            GUIUtility.RotateAroundPivot(heading, point);
            Tint(new Rect(point.x - size * 0.5f, point.y - size * 0.5f, size, size), playerIcon, Color.white);
        }
        finally
        {
            GUI.matrix = matrix;
        }
    }

    private void Label(Rect bounds, string value, float fontSize, Color color, bool bold = false,
        bool centered = false, bool right = false, bool wrap = false)
    {
        var style = bold
            ? heavy ??= new GUIStyle(GUI.skin.label) { fontStyle = (FontStyle)FontStyle.Bold }
            : regular ??= new GUIStyle(GUI.skin.label);
        style.fontSize = Math.Max(10, (int)MathF.Round(fontSize));
        style.alignment = (TextAnchor)(centered ? TextAnchor.MiddleCenter : right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);
        style.wordWrap = wrap;
        GUI.color = color;
        GUI.Label(bounds, value, style);
    }

    private static void Fill(Rect bounds, Color color) => KotoMapGui.Fill(bounds, color);

    private static void Tint(Rect bounds, Texture2D texture, Color color) => KotoMapGui.DrawTexture(bounds, texture, color);

    private static Color MarkerColor(KotoMapMarkerKind kind) => kind switch
    {
        KotoMapMarkerKind.Garage => new(0.36f, 0.77f, 1f, 1f),
        KotoMapMarkerKind.Workshop => new(1f, 0.67f, 0.41f, 1f),
        KotoMapMarkerKind.Tatsumi => new(0.87f, 0.62f, 0.98f, 1f),
        KotoMapMarkerKind.TimeTrial => new(0.51f, 0.89f, 0.55f, 1f),
        KotoMapMarkerKind.Etc => new(0.98f, 0.85f, 0.42f, 1f),
        _ => new(0.98f, 0.52f, 0.65f, 1f)
    };

    private static string MarkerKindName(KotoMapMarkerKind kind) => kind switch
    {
        KotoMapMarkerKind.Garage => "ГАРАЖ",
        KotoMapMarkerKind.Workshop => "МАСТЕРСКАЯ",
        KotoMapMarkerKind.Tatsumi => "МЕСТО ВСТРЕЧИ",
        KotoMapMarkerKind.TimeTrial => "ЗАЕЗД НА ВРЕМЯ",
        KotoMapMarkerKind.Etc => "КОНТРОЛЬ СКОРОСТИ ETC",
        _ => "СТАРТ ГОНКИ"
    };

    private static Color32 RoadColor(int deck, bool publicLane) => deck switch
    {
        0 => publicLane ? new(73, 117, 156, 255) : new(57, 87, 111, 255),
        1 => publicLane ? new(103, 160, 198, 255) : new(66, 101, 126, 255),
        _ => publicLane ? new(145, 189, 219, 255) : new(80, 119, 149, 255)
    };

    private void DrawSegment(byte[] pixels, KotoMapPoint a, KotoMapPoint b, int radius, Color32 color)
    {
        if (!float.IsFinite(a.X) || !float.IsFinite(a.Z) || !float.IsFinite(b.X) || !float.IsFinite(b.Z)) return;
        float x0 = MapPixel(a.X, minX, maxX, atlasWidth);
        float x1 = MapPixel(b.X, minX, maxX, atlasWidth);
        float y0 = MapPixel(a.Z, minZ, maxZ, atlasHeight);
        float y1 = MapPixel(b.Z, minZ, maxZ, atlasHeight);
        int steps = Math.Max(1, (int)MathF.Ceiling(MathF.Max(MathF.Abs(x1 - x0), MathF.Abs(y1 - y0))));
        for (var step = 0; step <= steps; step++)
        {
            float progress = (float)step / steps;
            int x = (int)MathF.Round(x0 + (x1 - x0) * progress);
            int y = (int)MathF.Round(y0 + (y1 - y0) * progress);
            for (var dy = -radius; dy <= radius; dy++)
            for (var dx = -radius; dx <= radius; dx++)
                if (dx * dx + dy * dy <= radius * radius)
                    SetPixel(pixels, atlasWidth, atlasHeight, x + dx, y + dy, color);
        }
    }

    private static float MapPixel(float value, float min, float max, int size) =>
        Math.Clamp((value - min) / (max - min), 0f, 1f) * (size - 1);

    private static Texture2D MakeIcon(string assetName, int size, bool playerArrow)
    {
        byte[] pixels = new byte[size * size * 4];
        var white = new Color32(255, 255, 255, 255);
        var shadow = new Color32(17, 32, 48, 255);
        var arrow = new Color32(179, 255, 240, 255);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            float px = 2f * (x + 0.5f) / size - 1f;
            float py = 2f * (y + 0.5f) / size - 1f;
            float range = MathF.Abs(px);
            if (!playerArrow)
            {
                if (px * px + py * py < 0.88f)
                    SetPixel(pixels, size, size, x, y, px * px + py * py > 0.53f ? shadow : white);
                continue;
            }
            if (py < 0.96f && range < (0.96f - py) * 0.58f && py > -0.33f - range * 0.53f)
                SetPixel(pixels, size, size, x, y, py < 0.76f && range < (0.76f - py) * 0.53f && py > -0.19f - range * 0.48f ? arrow : shadow);
        }
        return Upload(assetName, pixels, size, size);
    }

    private static void SetPixel(byte[] pixels, int width, int height, int x, int y, Color32 value)
    {
        if ((uint)x >= (uint)width || (uint)y >= (uint)height) return;
        int offset = (y * width + x) * 4;
        pixels[offset] = value.r;
        pixels[offset + 1] = value.g;
        pixels[offset + 2] = value.b;
        pixels[offset + 3] = value.a;
    }

    private static unsafe Texture2D Upload(string assetName, byte[] pixels, int width, int height)
    {
        var texture = new Texture2D(width, height, (TextureFormat)TextureFormat.RGBA32, false, false)
        {
            name = assetName,
            hideFlags = (HideFlags)HideFlags.DontUnloadUnusedAsset,
            wrapMode = (TextureWrapMode)TextureWrapMode.Clamp,
            filterMode = (FilterMode)FilterMode.Bilinear
        };
        try
        {
            fixed (byte* source = pixels)
                texture.LoadRawTextureData((IntPtr)source, pixels.Length);
            texture.Apply(false, true);
            return texture;
        }
        catch
        {
            UnityEngine.Object.Destroy(texture);
            throw;
        }
    }

    public void Dispose()
    {
        Release(ref roads);
        Release(ref route);
        Release(ref markerIcon);
        Release(ref playerIcon);
        data = null;
        currentRoute = null;
        waypoint = null;
        hasPlayer = false;
        fullVisible = false;
        miniVisible = false;
        dragging = false;
        drawErrorLogged = false;
        waypointRejectedUntil = 0f;
        lastPaintFrame = -1;
    }

    private static void Release(ref Texture2D texture)
    {
        if (texture) UnityEngine.Object.Destroy(texture);
        texture = null;
    }
}
