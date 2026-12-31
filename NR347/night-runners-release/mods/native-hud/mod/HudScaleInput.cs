using System;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

namespace NR.NativeHud;

public sealed class HudScaleInput : MonoBehaviour
{
    private const int F2 = 0x71;
    private const int F3 = 0x72;
    private const int F4 = 0x73;
    private const int Ctrl = 0x11;
    private const int Alt = 0x12;
    private const int Shift = 0x10;
    private const int LeftWindows = 0x5B;
    private const int RightWindows = 0x5C;

    private ConfigEntry<int> percent;
    private ConfigEntry<bool> lowResolution;
    private ManualLogSource log;
    private bool minusHeld;
    private bool plusHeld;
    private bool resetHeld;
    private string message;
    private float messageUntil;
    private GUIStyle textStyle;
    private GUIStyle backgroundStyle;

    public HudScaleInput(IntPtr pointer) : base(pointer) { }

    [HideFromIl2Cpp]
    internal void Initialize(ConfigEntry<int> entry, ConfigEntry<bool> readability, ManualLogSource source)
    {
        percent = entry;
        lowResolution = readability;
        log = source;
        log.LogInfo("HUD resolution controls: Ctrl+F2 lower, Ctrl+F3 higher, Ctrl+F4 reset.");
    }

    private void Update()
    {
        bool minus = Pressed(F2, ref minusHeld);
        bool plus = Pressed(F3, ref plusHeld);
        bool reset = Pressed(F4, ref resetHeld);
        if (percent == null || (!minus && !plus && !reset) || !Application.isFocused ||
            !Held(Ctrl) || Held(Alt) || Held(Shift) || Held(LeftWindows) || Held(RightWindows)) return;

        int change = reset ? 100 : percent.Value + (plus ? HudResolution.Step : -HudResolution.Step);
        change = Math.Clamp(change, HudResolution.Minimum, HudResolution.Maximum);
        try
        {
            if (percent.Value != change) percent.Value = change;
        }
        catch (IOException error) { log.LogWarning($"HUD percentage could not be saved: {error.Message}"); }
        catch (UnauthorizedAccessException error) { log.LogWarning($"HUD percentage could not be saved: {error.Message}"); }

        float scale = HudResolution.Scale(percent.Value, Screen.width, Screen.height, lowResolution.Value);
        int width = Mathf.FloorToInt(Screen.width * scale);
        int height = Mathf.FloorToInt(Screen.height * scale);
        message = $"HUD {percent.Value}%   {width} × {height}";
        messageUntil = Time.unscaledTime + 1.8f;
        log.LogInfo($"HUD resolution selected: {percent.Value}%.");
    }

    private void OnGUI()
    {
        if (message == null || !Application.isFocused || Time.unscaledTime >= messageUntil ||
            Event.current?.type != (EventType)EventType.Repaint) return;

        float scale = Mathf.Clamp(Screen.height / 900f, .65f, 1.6f);
        var area = new Rect((Screen.width - 270f * scale) * .5f, 24f * scale, 270f * scale, 36f * scale);
        if (textStyle == null)
        {
            textStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = (TextAnchor)TextAnchor.MiddleCenter,
                fontStyle = (FontStyle)FontStyle.Bold
            };
            backgroundStyle = new GUIStyle();
            backgroundStyle.normal.background = Texture2D.whiteTexture;
        }

        var previousDepth = GUI.depth;
        var previousColor = GUI.color;
        try
        {
            GUI.depth = -1500;
            GUI.color = new Color(.057f, .062f, .074f, .91f);
            backgroundStyle.Draw(area, GUIContent.none, false, false, false, false);
            GUI.color = Color.white;
            textStyle.fontSize = Mathf.RoundToInt(17f * scale);
            GUI.Label(area, message, textStyle);
        }
        finally
        {
            GUI.depth = previousDepth;
            GUI.color = previousColor;
        }
    }

    private static bool Pressed(int key, ref bool previous)
    {
        bool current = Held(key);
        bool pressed = current && !previous;
        previous = current;
        return pressed;
    }

    private static bool Held(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int key);
}
