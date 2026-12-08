using System.Globalization;
using PlanetJem.GameCamera;
using UnityEngine;

namespace NR.DriveView;

internal sealed class CockpitGear
{
    private static readonly string[] ForwardLabels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "10" };

    private readonly Color backdrop = new(0.028f, 0.032f, 0.036f, 0.78f);
    private readonly Color labelColor = new(0.76f, 0.79f, 0.82f, 1f);
    private readonly Color numberColor = new(0.98f, 0.97f, 0.92f, 1f);

    private GUIStyle caption;
    private GUIStyle gearValue;
    private GUIStyle backdropStyle;

    internal void Draw(bool enabled)
    {
        if (!enabled || Event.current?.type != (EventType)EventType.Repaint || !TryGetPlayer(out var player))
            return;

        float width = Screen.width;
        float height = Screen.height;
        if (width <= 0f || height <= 0f) return;

        var previousColor = GUI.color;
        var previousDepth = GUI.depth;
        try
        {
            float scale = Mathf.Clamp(height / 900f, 0.68f, 1.55f);
            var display = new Rect(width - 99f * scale, height - 131f * scale, 66f * scale, 67f * scale);
            caption ??= CenteredLabel();
            gearValue ??= CenteredLabel();
            caption.fontSize = Mathf.RoundToInt(11f * scale);
            gearValue.fontSize = Mathf.RoundToInt(35f * scale);

            GUI.depth = -200;
            if (backdropStyle == null)
            {
                // The stock GUI.DrawTexture overload is stripped in 3.3.12.
                backdropStyle = new GUIStyle();
                backdropStyle.normal.background = Texture2D.whiteTexture;
            }
            GUI.color = backdrop;
            backdropStyle.Draw(display, GUIContent.none, false, false, false, false);
            GUI.color = labelColor;
            GUI.Label(new Rect(display.x, display.y + 5f * scale, display.width, 16f * scale), "GEAR", caption);
            GUI.color = numberColor;
            GUI.Label(new Rect(display.x, display.y + 20f * scale, display.width, 41f * scale),
                Format(player.currentGear, player.direction, player.NGear), gearValue);
        }
        finally
        {
            GUI.color = previousColor;
            GUI.depth = previousDepth;
        }
    }

    internal static string Format(int gear, int direction, bool neutral)
    {
        if (neutral || direction == 0) return "N";
        if (direction < 0 || gear < 0) return "R";
        return gear < ForwardLabels.Length ? ForwardLabels[gear] : ((long)gear + 1L).ToString(CultureInfo.InvariantCulture);
    }

    internal static bool TryGetPlayer(out RCC_CarControllerV3 player)
    {
        player = null;
        var camera = DrivingCamera.Current;
        if (!camera || !camera.isActiveAndEnabled || !DriveCamera.IsCockpit(camera) ||
            camera.pointOfInterestHudOverride_ || camera.IsLookingBack)
            return false;

        // IsCockpit already checks the applied gameplay WorldView and its car ownership.
        var game = camera.God;
        var car = camera.PlayerCar;
        if (!game || game.quittingGame || game.gameIsPaused || !car || !car.canControl) return false;

        player = car;
        return true;
    }

    private static GUIStyle CenteredLabel() => new(GUI.skin.label)
    {
        alignment = (TextAnchor)TextAnchor.MiddleCenter,
        fontStyle = (FontStyle)FontStyle.Bold
    };
}
