using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace NR.DriveView;

internal readonly record struct DriveViewOptions(float CockpitFov, float ChaseFov, bool CockpitGear,
    int RenderScale, int Shadows, int Reflections, int AmbientOcclusion, float FixedCockpitFov);

internal sealed class DriveViewPreset
{
    private const string ControlTechnique = "DriveView@NightTapeDriveView.fx";
    private const string EffectSection = "NightTapeDriveView.fx";
    private static readonly int[] Scales = { 0, 50, 67, 75, 80, 90, 100 };
    private readonly string gameDirectory;
    private readonly string reshadeIni;

    internal DriveViewPreset(string gameDirectory)
    {
        this.gameDirectory = gameDirectory;
        reshadeIni = Path.Combine(gameDirectory, "ReShade.ini");
    }

    internal bool TryRead(out DriveViewOptions settings, out bool controlsEnabled)
    {
        settings = default;
        controlsEnabled = false;
        if (!File.Exists(reshadeIni)) return true;

        try
        {
            var config = ReadIni(reshadeIni, "GENERAL");
            if (!config.TryGetValue("PresetPath", out string configuredPath) || string.IsNullOrWhiteSpace(configuredPath))
                return true;

            string presetFile = Path.GetFullPath(configuredPath.Trim('"'), gameDirectory);
            if (!File.Exists(presetFile)) return false;
            var preset = ReadIni(presetFile, string.Empty, EffectSection);
            if (!preset.TryGetValue("Techniques", out string techniques)) return false;
            foreach (string entry in techniques.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (entry.Equals(ControlTechnique, StringComparison.OrdinalIgnoreCase))
                {
                    controlsEnabled = true;
                    break;
                }
            }

            if (!controlsEnabled) return true;
            int cockpitMode = Choice(preset, "CockpitFovMode", 2, fallback: 2);
            settings = new DriveViewOptions(
                cockpitMode == 2 ? Degrees(preset, "CockpitFov") : 0f, Degrees(preset, "ChaseFov"),
                ReadToggle(preset, "CockpitGear"), Scales[Choice(preset, "RenderScale", Scales.Length - 1)],
                Choice(preset, "Shadows", 4), Choice(preset, "Reflections", 3), Choice(preset, "AmbientOcclusion", 4),
                cockpitMode == 1 ? Number(preset, "CockpitFovDegrees", 35f, 110f, 100f) : 0f);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
    }

    private static Dictionary<string, string> ReadIni(string path, string section, string secondSection = null)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        DateTime initialWrite = File.GetLastWriteTimeUtc(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        long initialLength = stream.Length;
        bool matches = section.Length == 0;
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                string name = line[1..^1].Trim();
                matches = name.Equals(section, StringComparison.OrdinalIgnoreCase) ||
                          name.Equals(secondSection, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!matches) continue;
            int equals = line.IndexOf('=');
            if (equals > 0) values[line[..equals].Trim()] = line[(equals + 1)..].Trim();
        }
        if (stream.Length != initialLength || File.GetLastWriteTimeUtc(path) != initialWrite)
            throw new IOException("ReShade was writing the settings file.");
        return values;
    }

    private static float Degrees(Dictionary<string, string> values, string name) => Number(values, name, 0f, 25f, 0f);

    private static float Number(Dictionary<string, string> values, string name, float minimum, float maximum, float fallback) =>
        values.TryGetValue(name, out string raw) &&
        float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
        float.IsFinite(parsed) ? Math.Clamp(parsed, minimum, maximum) : fallback;

    private static int Choice(Dictionary<string, string> values, string name, int maximum, int fallback = 0) =>
        values.TryGetValue(name, out string raw) &&
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
        parsed >= 0 && parsed <= maximum ? parsed : fallback;

    private static bool ReadToggle(Dictionary<string, string> values, string name) =>
        !values.TryGetValue(name, out string raw) || raw == "1" || raw.Equals("true", StringComparison.OrdinalIgnoreCase);
}
