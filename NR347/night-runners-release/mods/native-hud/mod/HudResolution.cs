using System;
using UnityEngine;

namespace NR.NativeHud;

internal static class HudResolution
{
    internal const int Minimum = 50;
    internal const int Maximum = 150;
    internal const int Step = 10;

    internal static float SmallScreenWeight(int height) =>
        height > 0 ? Math.Clamp((800f - height) / 200f, 0f, 1f) : 0f;

    internal static float Scale(int percent, int width, int height, bool lowResolution)
    {
        float scale = Math.Clamp(percent, Minimum, Maximum) / 100f;
        if (lowResolution && height > 0 && height < 800)
        {
            // The linear resolve averages a full 2x2 of source pixels when the dimensions double.
            float baseline = 1f + SmallScreenWeight(height);
            scale = Math.Min(2f, scale * baseline);
        }
        if (scale > 1f)
        {
            int longestSide = Math.Max(width, height);
            int textureLimit = SystemInfo.maxTextureSize;
            if (textureLimit > 0 && longestSide > 0)
                scale = Math.Min(scale, Math.Max(1f, (float)textureLimit / longestSide));
        }
        // Match URP's snap to native when render scale is within five points of 100%.
        return Math.Abs(scale - 1f) < .05f ? 1f : scale;
    }
}
