using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using BepInEx.Logging;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

internal static class KotoBakedLighting
{
    private sealed class Data
    {
        public int SchemaVersion { get; set; }
        public Binding[] Bindings { get; set; } = Array.Empty<Binding>();
        public Dictionary<string, string> UvFiles { get; set; }
    }

    private sealed class Binding
    {
        public string SourceEntry { get; set; }
        public string SourceObjectPathId { get; set; }
        public string MeshId { get; set; }
        public float[] ScaleOffset { get; set; }
        public Atlas Atlas { get; set; }
    }

    private sealed class Atlas
    {
        public string File { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Mips { get; set; }
    }

    private sealed class Group
    {
        internal Transform Frame;
        internal List<(MeshRenderer renderer, Atlas atlas)> Bindings = new();
    }

    private static readonly List<Group> groups = new();
    private static readonly List<Group> rendered = new();
    private static readonly Dictionary<string, Texture2D> textures = new(StringComparer.Ordinal);
    private static string directory;
    private static ManualLogSource log;
    private static Scene stockScene;
    private static Il2CppReferenceArray<LightmapData> stock;
    private static LightmapsMode stockMode;
    private static float nextRefresh;
    private static bool visiting;
    private static bool unavailable;

    internal static bool Enabled => directory != null && !unavailable;
    internal static int AppliedAtlases => textures.Count;

    internal static void Configure(string content, ManualLogSource trace)
    {
        log = trace;
        var candidate = Path.Combine(content, "lighting", "bakes");
        if (Directory.Exists(candidate)) directory = candidate;
    }

    internal static void Attach(Transform root, string key, Func<string, Mesh> resolveMesh,
        Dictionary<(string, string), MeshRenderer> renderers)
    {
        if (!Enabled || renderers.Count == 0) return;
        var folder = Path.Combine(directory, key);
        var file = Path.Combine(folder, "bakes.json");
        if (!File.Exists(file)) return;
        try
        {
            if (new FileInfo(file).Length > 4 * 1024 * 1024) throw new InvalidDataException("Oversized lightmap binding set.");
            var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (data?.SchemaVersion != 1 || data.UvFiles == null || data.Bindings.Length > renderers.Count)
                throw new InvalidDataException("Koto lightmap bindings do not match this geometry cache.");

            foreach (var (id, name) in data.UvFiles)
            {
                var mesh = resolveMesh(id);
                if (!mesh) throw new InvalidDataException($"No original Koto mesh {id} for its lightmap UVs.");
                var uvPath = CheckedFile(folder, name);
                if (new FileInfo(uvPath).Length != mesh.vertexCount * 8L) throw new InvalidDataException("Original lightmap UV byte count changed.");
                using var reader = new BinaryReader(File.OpenRead(uvPath));
                var uv = new Vector2[mesh.vertexCount];
                for (var i = 0; i < uv.Length; i++) uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                mesh.uv2 = new Il2CppStructArray<Vector2>(uv);
            }

            var group = new Group { Frame = root };
            foreach (var binding in data.Bindings)
            {
                if (!renderers.TryGetValue((binding.SourceEntry, binding.SourceObjectPathId), out var renderer) ||
                    !data.UvFiles.ContainsKey(binding.MeshId) || binding.ScaleOffset?.Length != 4 ||
                    !Array.TrueForAll(binding.ScaleOffset, float.IsFinite) || binding.Atlas == null)
                    throw new InvalidDataException("Invalid original renderer lightmap binding.");
                var uv = binding.ScaleOffset;
                renderer.lightmapScaleOffset = new Vector4(uv[0], uv[1], uv[2], uv[3]);
                group.Bindings.Add((renderer, binding.Atlas));
            }
            if (group.Bindings.Count > 0) groups.Add(group);
        }
        catch (Exception error) { log.LogWarning($"Koto baked light skipped for {key}: {error.Message}"); }
    }

    internal static void Tick()
    {
        if (!Enabled || Time.realtimeSinceStartup < nextRefresh) return;
        nextRefresh = Time.realtimeSinceStartup + .35f;
        groups.RemoveAll(group => !group.Frame);
        var active = groups.FindAll(group => group.Frame.gameObject.activeInHierarchy);
        if (active.Count == rendered.Count && active.TrueForAll(rendered.Contains)) return;
        try
        {
            if (!visiting)
            {
                if (!SystemInfo.SupportsTextureFormat((TextureFormat)TextureFormat.BC6H))
                    throw new NotSupportedException("The render device cannot sample BC6H lightmaps.");
                stock = LightmapSettings.lightmaps;
                stockMode = LightmapSettings.lightmapsMode;
                stockScene = SceneManager.GetActiveScene();
                visiting = true;
            }
            Apply(active);
        }
        catch (Exception error)
        {
            log.LogWarning($"Koto baked lighting disabled: {error.Message}");
            Restore();
            unavailable = true;
        }
    }

    private static void Apply(List<Group> active)
    {
        var atlases = new List<LightmapData>();
        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        var assigned = new List<(MeshRenderer renderer, int slot)>();
        foreach (var group in active)
        {
            foreach (var (renderer, atlas) in group.Bindings)
            {
                if (!renderer) continue;
                if (!slots.TryGetValue(atlas.File, out var slot))
                {
                    slot = atlases.Count;
                    slots.Add(atlas.File, slot);
                    atlases.Add(new LightmapData { lightmapColor = GetTexture(atlas) });
                }
                assigned.Add((renderer, slot));
            }
        }
        ClearBindings();
        LightmapSettings.lightmapsMode = (LightmapsMode)LightmapsMode.NonDirectional;
        LightmapSettings.lightmaps = new Il2CppReferenceArray<LightmapData>(atlases.ToArray());
        foreach (var (renderer, slot) in assigned) renderer.lightmapIndex = slot;
        rendered.Clear();
        rendered.AddRange(active);

        var previous = new List<string>(textures.Keys);
        foreach (var name in previous)
        {
            if (slots.ContainsKey(name)) continue;
            Object.Destroy(textures[name]);
            textures.Remove(name);
        }
        log.LogInfo($"KOTO LIGHTMAPS applied {assigned.Count} original renderer bindings using {atlases.Count} BC6H lightmaps.");
    }

    internal static void Restore()
    {
        if (!visiting) return;
        ClearBindings();
        if (stockScene.handle.Equals(SceneManager.GetActiveScene().handle))
        {
            LightmapSettings.lightmapsMode = stockMode;
            LightmapSettings.lightmaps = stock;
        }
        foreach (var texture in textures.Values) Object.Destroy(texture);
        textures.Clear();
        rendered.Clear();
        stock = null;
        visiting = false;
        nextRefresh = 0f;
    }

    private static void ClearBindings()
    {
        foreach (var group in rendered)
            foreach (var (renderer, _) in group.Bindings)
                if (renderer) renderer.lightmapIndex = -1;
    }

    private static Texture2D GetTexture(Atlas atlas)
    {
        if (textures.TryGetValue(atlas.File, out var present)) return present;
        if (atlas.Width is < 1 or > 4096 || atlas.Height is < 1 or > 4096 || atlas.Mips is < 1 or > 13)
            throw new InvalidDataException("Invalid original lightmap dimensions.");
        var path = CheckedFile(Path.Combine(directory, "textures"), atlas.File);
        long expected = 0;
        for (var mip = 0; mip < atlas.Mips; mip++)
            expected += ((Math.Max(1, atlas.Width >> mip) + 3) / 4) * ((Math.Max(1, atlas.Height >> mip) + 3) / 4) * 16L;
        if (new FileInfo(path).Length != expected) throw new InvalidDataException("Original lightmap byte count has changed.");
        var texture = new Texture2D(atlas.Width, atlas.Height, (TextureFormat)TextureFormat.BC6H, atlas.Mips, true) { name = atlas.File };
        try
        {
            texture.wrapMode = (TextureWrapMode)TextureWrapMode.Clamp;
            texture.LoadRawTextureData(new Il2CppStructArray<byte>(File.ReadAllBytes(path)));
            texture.Apply(false, true);
            textures.Add(atlas.File, texture);
            return texture;
        }
        catch
        {
            Object.Destroy(texture);
            throw;
        }
    }

    private static string CheckedFile(string folder, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name)) throw new InvalidDataException("Invalid local lightmap filename.");
        return Path.Combine(folder, name);
    }
}
