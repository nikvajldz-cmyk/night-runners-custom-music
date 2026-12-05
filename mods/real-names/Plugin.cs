using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace NR.RealNames;

[BepInPlugin(Id, "Real Car and Part Names", "1.1.0")]
public sealed class Plugin : BasePlugin
{
    private const string Id = "nr.realnames.338";

    internal static NameData Names { get; private set; }

    public override void Load()
    {
        string directory = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        string path = Path.Combine(directory, "names.json");
        var harmony = new Harmony(Id);
        try
        {
            var names = JsonSerializer.Deserialize<NameData>(File.ReadAllText(path));
            if (names == null || names.Models.Count == 0)
                throw new InvalidDataException("names.json must contain vehicle names.");

            names.Initialize();
            Names = names;
            harmony.PatchAll(typeof(CarNames));
            harmony.PatchAll(typeof(PartNames));
            Log.LogInfo($"Loaded names for {names.Models.Count} models, {names.Chassis.Count} chassis, "
                + $"{names.Engines.Count} engines and {names.Parts.Count} component entries.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            Log.LogError($"Could not install display names: {error.Message}");
        }
    }
}

internal sealed class NameData
{
    public NameData() { }

    public Dictionary<int, string> Models { get; set; } = new();
    public Dictionary<string, string> VehicleVariants { get; set; } = new();
    public Dictionary<string, string> VehicleVariantAssets { get; set; } = new();
    public Dictionary<int, string> Chassis { get; set; } = new();
    public Dictionary<int, string> ChassisByModel { get; set; } = new();
    public Dictionary<string, string> ChassisByOrigin { get; set; } = new();
    public Dictionary<int, string> Engines { get; set; } = new();
    public Dictionary<string, string> Parts { get; set; } = new();
    public Dictionary<string, string> Brands { get; set; } = new();

    private Regex brandPattern_;

    internal void Initialize()
    {
        Parts = new(Parts, StringComparer.OrdinalIgnoreCase);
        VehicleVariants = new(VehicleVariants, StringComparer.OrdinalIgnoreCase);
        ChassisByOrigin = new(ChassisByOrigin, StringComparer.OrdinalIgnoreCase);
        Brands = new(Brands, StringComparer.OrdinalIgnoreCase);
        if (Brands.Count == 0)
            return;
        string alternatives = string.Join("|", Brands.Keys.OrderByDescending(key => key.Length).Select(Regex.Escape));
        brandPattern_ = new Regex(@"(?<![\p{L}\p{N}])(?:" + alternatives + @")(?![\p{L}\p{N}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    internal string ReplaceBrands(string text)
    {
        if (string.IsNullOrEmpty(text) || brandPattern_ == null)
            return text;
        return brandPattern_.Replace(text, ReplaceBrand);
    }

    private string ReplaceBrand(Match match)
    {
        string name = Brands[match.Value];
        return match.Value == match.Value.ToUpperInvariant() ? name.ToUpperInvariant() : name;
    }
}
