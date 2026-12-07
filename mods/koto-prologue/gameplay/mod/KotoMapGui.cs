using UnityEngine;

internal static class KotoMapGui
{
    private static GUIStyle image;
    private static GUIStyleState imageState;
    private static Texture2D boundTexture;

    internal static void Fill(Rect area, Color color) => DrawTexture(area, Texture2D.whiteTexture, color);

    internal static void DrawTexture(Rect area, Texture2D texture, Color color)
    {
        if (!texture || area.width <= 0f || area.height <= 0f) return;
        if (image == null)
        {
            image = new GUIStyle();
            imageState = image.normal;
        }
        if (boundTexture != texture)
        {
            // The 3.3.8 GUI.DrawTexture overloads converge on a stripped method.
            // Native GUIStyle.Draw still renders its background with the active GUI clip and tint.
            imageState.background = texture;
            boundTexture = texture;
        }
        GUI.color = color;
        image.Draw(area, GUIContent.none, false, false, false, false);
    }
}
