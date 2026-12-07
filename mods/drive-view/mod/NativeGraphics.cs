using System;
using BepInEx.Logging;
using PlanetJem.GameSettings;

namespace NR.DriveView;

internal sealed class NativeGraphics : IDisposable
{
    private readonly ManualLogSource log;
    private readonly SettingOverride scale = new((SettingId)SettingId.Graphics_RenderScale);
    private readonly SettingOverride shadows = new((SettingId)SettingId.Graphics_Shadows);
    private readonly SettingOverride reflections = new((SettingId)SettingId.Graphics_Reflections);
    private readonly SettingOverride occlusion = new((SettingId)SettingId.Graphics_Ao);
    private GraphicsManager manager;
    private bool disposed;

    internal NativeGraphics(ManualLogSource log) => this.log = log;

    internal void Apply(DriveViewOptions options)
    {
        if (disposed)
            return;

        var current = GraphicsManager.Current;
        if (manager != current)
        {
            // A replacement manager already owns the pipeline, so do not edit the old one.
            manager = current;
            scale.Clear();
            shadows.Clear();
            reflections.Clear();
            occlusion.Clear();
        }
        if (manager == null || manager.Pipeline == null)
            return;

        ApplySetting(scale, options.RenderScale);
        ApplySetting(shadows, options.Shadows);
        ApplySetting(reflections, options.Reflections == 4 ? 0 : options.Reflections);
        ApplySetting(occlusion, options.AmbientOcclusion);
    }

    private void ApplySetting(SettingOverride setting, int requested)
    {
        if (requested == setting.LastRequest)
            return;

        try
        {
            if (requested == 0)
            {
                Restore(setting);
                return;
            }
            if (manager.IsHidden(setting.Id) || manager.IsLocked(setting.Id) ||
                !manager.TryGetLabels(setting.Id, out var labels, out _) || labels == null || labels.Length == 0)
                return;

            int liveRow = manager.GetRow(setting.Id);
            if (liveRow < 0 || liveRow >= labels.Length)
                return;

            int target = setting.Id == scale.Id
                ? FindClosestScale(requested, labels.Length)
                : FindQualityRow(setting.Id, requested, liveRow, labels.Length);
            setting.LastRequest = requested;
            if (target < 0)
                return;

            // If something else has since selected a row, treat it as the new native value.
            if (setting.Owned && liveRow != setting.WrittenRow)
                setting.Owned = false;
            if (target == liveRow)
                return;

            int original = setting.Owned ? setting.OriginalRow : liveRow;
            manager.SetRow(setting.Id, target);
            if (manager.GetRow(setting.Id) == target)
                setting.Own(original, target);
        }
        catch (Exception error)
        {
            setting.LastRequest = requested;
            log.LogWarning($"Could not apply the game's {setting.Id} option: {error.Message}");
        }
    }

    private int FindClosestScale(int percent, int rows)
    {
        var scales = manager.Profile?.RenderScales;
        if (scales == null || scales.Length != rows)
            return -1;

        int closest = -1;
        float distance = float.PositiveInfinity;
        for (int row = 0; row < rows; row++)
        {
            float option = scales[row];
            float difference = MathF.Abs(option * 100f - percent);
            if (float.IsFinite(option) && option > 0f && difference < distance)
            {
                closest = row;
                distance = difference;
            }
        }
        return closest;
    }

    private int FindQualityRow(SettingId id, int requested, int liveRow, int rows)
    {
        if (requested is < 1 or > 4)
            return -1;

        int nativeValue = id == shadows.Id ? (int)manager.Shadows :
            id == reflections.Id ? (int)manager.Reflections : (int)manager.AmbientOcclusion;
        int wantedValue = requested == 4 ? 0 : requested;
        // Reflections have no Off enum and a profile can expose a subset of quality rows.
        int row = wantedValue - (nativeValue - liveRow);
        return wantedValue == 0 && (row < 0 || row >= rows) ? -1 : Math.Clamp(row, 0, rows - 1);
    }

    private void Restore(SettingOverride setting)
    {
        if (setting.Owned && manager != null && manager.GetRow(setting.Id) == setting.WrittenRow)
        {
            if (manager.IsHidden(setting.Id) || manager.IsLocked(setting.Id))
                return;
            manager.SetRow(setting.Id, setting.OriginalRow);
        }
        setting.Clear();
    }

    public void Dispose()
    {
        if (disposed)
            return;

        if (manager != null && manager == GraphicsManager.Current)
        {
            ApplySetting(scale, 0);
            ApplySetting(shadows, 0);
            ApplySetting(reflections, 0);
            ApplySetting(occlusion, 0);
        }
        manager = null;
        disposed = true;
    }

    private sealed class SettingOverride
    {
        internal SettingId Id { get; }
        internal int LastRequest { get; set; }
        internal int OriginalRow { get; private set; }
        internal int WrittenRow { get; private set; }
        internal bool Owned { get; set; }

        internal SettingOverride(SettingId id) => Id = id;

        internal void Own(int original, int written)
        {
            OriginalRow = original;
            WrittenRow = written;
            Owned = true;
        }

        internal void Clear()
        {
            LastRequest = 0;
            Owned = false;
        }
    }
}
