using System;
using UnityEngine;

internal sealed class KotoTransitionOverlay
{
    private static readonly Color Background = new(0.025f, 0.033f, 0.048f, 1f);
    private static readonly Color Foreground = new(0.94f, 0.96f, 1f, 1f);
    private static readonly Color Muted = new(0.64f, 0.7f, 0.78f, 1f);
    private static readonly Color Track = new(0.17f, 0.21f, 0.27f, 1f);
    private static readonly Color Fill = new(0.43f, 0.64f, 0.95f, 1f);

    private string destination;
    private string stage;
    private float progress;
    private bool visible;
    private bool loggedDrawError;
    private GUIStyle heading;
    private GUIStyle caption;

    internal bool HasPainted { get; private set; }

    internal void Show(string target, string description, float amount)
    {
        destination = target;
        SetStage(description, amount);
        HasPainted = false;
        visible = true;
    }

    internal void SetStage(string description, float amount)
    {
        stage = description;
        progress = Mathf.Clamp01(amount);
    }

    internal void Hide() => visible = false;

    internal void Draw()
    {
        if (!visible || Event.current?.type != (EventType)EventType.Repaint) return;
        var previousColor = GUI.color;
        var previousBackground = GUI.backgroundColor;
        var previousDepth = GUI.depth;
        try
        {
            GUI.depth = -10000;
            GUI.backgroundColor = Color.white;
            float width = Screen.width;
            float height = Screen.height;
            if (width <= 0f || height <= 0f) return;

            Paint(new Rect(0f, 0f, width, height), Background);
            if (!HasPainted)
            {
                HasPainted = true;
                PrologueSwitch.Trace.LogInfo("F7 loading curtain painted.");
            }

            float scale = Mathf.Clamp(height / 900f, 0.7f, 1.6f);
            float bandWidth = Mathf.Min(width * 0.55f, 420f * scale);
            float bandLeft = (width - bandWidth) * 0.5f;
            float center = height * 0.53f;

            heading ??= CenteredLabel();
            caption ??= CenteredLabel();
            heading.fontSize = Mathf.RoundToInt(40f * scale);
            caption.fontSize = Mathf.RoundToInt(16f * scale);

            GUI.color = Foreground;
            GUI.Label(new Rect(0f, center - 98f * scale, width, 62f * scale), destination, heading);
            GUI.color = Muted;
            GUI.Label(new Rect(0f, center - 25f * scale, width, 30f * scale), stage, caption);

            float barHeight = 4f * scale;
            Paint(new Rect(bandLeft, center + 29f * scale, bandWidth, barHeight), Track);
            Paint(new Rect(bandLeft, center + 29f * scale, bandWidth * progress, barHeight), Fill);
        }
        catch (Exception error)
        {
            if (!loggedDrawError)
            {
                loggedDrawError = true;
                PrologueSwitch.Trace.LogWarning($"F7 loading curtain: {error}");
            }
        }
        finally
        {
            GUI.color = previousColor;
            GUI.backgroundColor = previousBackground;
            GUI.depth = previousDepth;
        }
    }

    private static GUIStyle CenteredLabel() => new(GUI.skin.label)
    {
        alignment = (TextAnchor)TextAnchor.MiddleCenter
    };

    private static void Paint(Rect area, Color color) => KotoMapGui.Fill(area, color);
}
