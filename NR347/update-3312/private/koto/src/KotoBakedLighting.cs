using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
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

    private sealed class Prepared
    {
        internal Data Data;
        internal Dictionary<string, byte[]> Coordinates;
    }

    private sealed class RendererBinding
    {
        internal MeshRenderer Renderer;
        internal string MeshId;
        internal Vector4 ScaleOffset;
        internal Atlas Atlas;
        internal int Slot = -1;
    }

    private sealed class Group
    {
        internal Transform Frame;
        internal string Key;
        internal Func<string, Mesh> GetMesh;
        internal Dictionary<(string, string), MeshRenderer> Renderers;
        internal Task<Prepared> Loading;
        internal readonly List<RendererBinding> Bindings = new();
        internal readonly Queue<(string id, Mesh mesh, byte[] bytes)> Uvs = new();
        internal readonly HashSet<string> ReadyUvs = new(StringComparer.Ordinal);
    }

    private sealed class Resident
    {
        internal Texture2D Texture;
        internal int Slot;
        internal long Size;
        internal float SeenAt;
    }

    private const int MaxPrefetchedGroups = 6;
    private const int MaxPendingAtlases = 4;
    private const long WarmAtlasBytes = 256L * 1024 * 1024;
    private const float WorkInterval = .012f;
    private const float PublishInterval = .055f;
    private static readonly SemaphoreSlim readers = new(2);
    private static readonly JsonSerializerOptions json = new() { PropertyNameCaseInsensitive = true };

    // Every collection below is main-thread owned. Worker results contain only file data.
    private static readonly List<Group> groups = new();
    private static readonly List<Group> active = new();
    private static readonly Dictionary<string, Task<Prepared>> prefetched = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Task<byte[]>> reads = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Atlas> demand = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Resident> residents = new(StringComparer.Ordinal);
    private static readonly HashSet<string> rejected = new(StringComparer.Ordinal);
    private static readonly List<LightmapData> table = new();
    private static readonly Stack<int> freeSlots = new();
    private static string directory;
    private static ManualLogSource log;
    private static Scene stockScene;
    private static Il2CppReferenceArray<LightmapData> stock;
    private static LightmapsMode stockMode;
    private static LightmapData vacantSlot;
    private static float nextDemand;
    private static float nextWork;
    private static float nextPublish;
    private static float longestWorkMs;
    private static float longestPublishMs;
    private static long loadedBytes;
    private static bool tableDirty;
    private static bool bindingsDirty;
    private static bool visiting;
    private static bool tableInstalled;
    private static bool unavailable;
    private static bool arrivalLightingReady;

    internal static bool Enabled => directory != null && !unavailable;
    internal static int AppliedAtlases => residents.Count;
    internal static float LongestWorkMs => longestWorkMs;
    internal static float LongestPublishMs => longestPublishMs;
    internal static bool ArrivalLightingReady => !Enabled || arrivalLightingReady;

    internal static void Configure(string content, ManualLogSource trace)
    {
        log = trace;
        var candidate = Path.Combine(content, "lighting", "bakes");
        if (Directory.Exists(candidate)) directory = candidate;
    }

    internal static void Prefetch(string sectorId)
    {
        if (!Enabled || prefetched.ContainsKey(sectorId) ||
            groups.Exists(group => group.Key == sectorId && group.Frame)) return;
        if (prefetched.Count >= MaxPrefetchedGroups)
        {
            string replace = null;
            foreach (var (key, task) in prefetched)
                if (task.IsCompleted) { replace = key; break; }
            if (replace == null) return;
            prefetched.Remove(replace);
        }
        prefetched.Add(sectorId, BeginReadGroup(sectorId));
    }

    internal static void Attach(Transform root, string key, Func<string, Mesh> resolveMesh,
        Dictionary<(string, string), MeshRenderer> renderers)
    {
        if (!Enabled || renderers.Count == 0) return;
        groups.Add(new Group
        {
            Frame = root, Key = key, GetMesh = resolveMesh, Renderers = renderers,
            Loading = prefetched.Remove(key, out var ready) ? ready : BeginReadGroup(key)
        });
        nextDemand = 0f;
        arrivalLightingReady = false;
    }

    internal static void Tick()
    {
        if (!Enabled) return;
        var now = Time.realtimeSinceStartup;
        try
        {
            if (!visiting) BeginVisit();
            if (now >= nextDemand)
            {
                nextDemand = now + .1f;
                RefreshGroups(now);
            }

            if (now >= nextWork)
            {
                nextWork = now + WorkInterval;
                var started = Stopwatch.GetTimestamp();
                if (!UploadAtlas(now)) UploadUvs();
                longestWorkMs = Math.Max(longestWorkMs,
                    (float)((Stopwatch.GetTimestamp() - started) * (1000d / Stopwatch.Frequency)));
            }

            QueueAtlasReads();
            if (now >= nextPublish && (tableDirty || bindingsDirty))
            {
                nextPublish = now + PublishInterval;
                var started = Stopwatch.GetTimestamp();
                Publish();
                longestPublishMs = Math.Max(longestPublishMs,
                    (float)((Stopwatch.GetTimestamp() - started) * (1000d / Stopwatch.Frequency)));
            }
        }
        catch (Exception error)
        {
            log.LogWarning($"Koto baked lighting disabled: {error.Message}");
            Restore();
            unavailable = true;
        }
    }

    private static void BeginVisit()
    {
        if (!SystemInfo.SupportsTextureFormat((TextureFormat)TextureFormat.BC6H))
            throw new NotSupportedException("The render device cannot sample BC6H lightmaps.");
        stock = LightmapSettings.lightmaps;
        stockMode = LightmapSettings.lightmapsMode;
        stockScene = SceneManager.GetActiveScene();
        vacantSlot = new LightmapData();
        visiting = true;
    }

    private static void RefreshGroups(float now)
    {
        var changed = groups.RemoveAll(group => !group.Frame) > 0;
        var nextActive = new List<Group>();
        foreach (var group in groups)
        {
            if (!group.Frame.gameObject.activeInHierarchy) continue;
            nextActive.Add(group);
            if (group.Loading is not { IsCompleted: true }) continue;
            try { FinishGroup(group, group.Loading.GetAwaiter().GetResult()); }
            catch (Exception error) { log.LogWarning($"Koto baked light skipped for {group.Key}: {error.Message}"); }
            finally
            {
                group.Loading = null;
                group.Renderers = null;
                group.GetMesh = null;
            }
            changed = true;
        }
        changed |= nextActive.Count != active.Count || !nextActive.TrueForAll(active.Contains);
        if (changed)
        {
            active.Clear();
            active.AddRange(nextActive);
            RefreshDemand(now);
            bindingsDirty = true;
        }
        else
        {
            foreach (var key in demand.Keys)
                if (residents.TryGetValue(key, out var live)) live.SeenAt = now;
        }
        EvictColdAtlas(now);
        RefreshReadiness();
    }

    private static void FinishGroup(Group group, Prepared prepared)
    {
        if (prepared == null) return;
        var data = prepared.Data;
        if (data.Bindings.Length > group.Renderers.Count)
            throw new InvalidDataException("Koto lightmap bindings do not match this geometry cache.");
        var bound = new List<RendererBinding>();
        foreach (var binding in data.Bindings)
        {
            if (!group.Renderers.TryGetValue((binding.SourceEntry, binding.SourceObjectPathId), out var renderer) ||
                !prepared.Coordinates.ContainsKey(binding.MeshId) || binding.ScaleOffset?.Length != 4 ||
                !Array.TrueForAll(binding.ScaleOffset, float.IsFinite) || binding.Atlas == null ||
                string.IsNullOrEmpty(binding.Atlas.File))
                throw new InvalidDataException("Invalid original renderer lightmap binding.");
            var uv = binding.ScaleOffset;
            bound.Add(new RendererBinding
            {
                Renderer = renderer, MeshId = binding.MeshId, Atlas = binding.Atlas,
                ScaleOffset = new Vector4(uv[0], uv[1], uv[2], uv[3])
            });
        }

        var uvUploads = new List<(string id, Mesh mesh, byte[] bytes)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in bound)
        {
            if (!seen.Add(binding.MeshId)) continue;
            var mesh = group.GetMesh(binding.MeshId);
            var bytes = prepared.Coordinates[binding.MeshId];
            if (!mesh || bytes.Length != mesh.vertexCount * 8L)
                throw new InvalidDataException("Original lightmap UV data no longer matches its mesh.");
            uvUploads.Add((binding.MeshId, mesh, bytes));
        }

        group.Bindings.AddRange(bound);
        foreach (var work in uvUploads) group.Uvs.Enqueue(work);
    }

    private static Task<Prepared> BeginReadGroup(string key)
    {
        var root = directory;
        return ReadInBackground(() =>
        {
            var folder = CheckedFile(root, key);
            var path = Path.Combine(folder, "bakes.json");
            if (!File.Exists(path)) return null;
            if (new FileInfo(path).Length > 4 * 1024 * 1024)
                throw new InvalidDataException("Oversized lightmap binding set.");
            using var input = File.OpenRead(path);
            var data = JsonSerializer.Deserialize<Data>(input, json);
            if (data?.SchemaVersion != 1 || data.UvFiles == null || data.Bindings == null ||
                data.Bindings.Length > 12000 || data.UvFiles.Count > data.Bindings.Length)
                throw new InvalidDataException("The local lightmap layout did not validate.");
            var coordinates = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var (mesh, name) in data.UvFiles)
            {
                var uv = CheckedFile(folder, name);
                var length = new FileInfo(uv).Length;
                if (length is <= 0 or > 16_000_000 || length % 8 != 0)
                    throw new InvalidDataException("Original lightmap UV byte count changed.");
                var bytes = File.ReadAllBytes(uv);
                if (bytes.Length != length)
                    throw new InvalidDataException("Original lightmap UV data changed while reading.");
                foreach (var value in MemoryMarshal.Cast<byte, float>(bytes))
                    if (!float.IsFinite(value)) throw new InvalidDataException("Invalid original lightmap UV coordinate.");
                coordinates.Add(mesh, bytes);
            }
            return new Prepared { Data = data, Coordinates = coordinates };
        });
    }

    private static Task<T> ReadInBackground<T>(Func<T> operation) => Task.Run(async () =>
    {
        await readers.WaitAsync().ConfigureAwait(false);
        try { return operation(); }
        finally { readers.Release(); }
    });

    private static void UploadUvs()
    {
        foreach (var group in active)
        {
            if (!group.Frame || !group.Uvs.TryDequeue(out var upload)) continue;
            if (!upload.mesh) return;
            var pairs = MemoryMarshal.Cast<byte, float>(upload.bytes);
            var values = new Vector2[pairs.Length / 2];
            for (var i = 0; i < values.Length; i++)
                values[i] = new Vector2 { x = pairs[i * 2], y = pairs[i * 2 + 1] };
            upload.mesh.uv2 = new Il2CppStructArray<Vector2>(values);
            group.ReadyUvs.Add(upload.id);
            foreach (var binding in group.Bindings)
                if (binding.MeshId == upload.id) demand.TryAdd(binding.Atlas.File, binding.Atlas);
            bindingsDirty = true;
            return;
        }
    }

    private static void RefreshDemand(float now)
    {
        demand.Clear();
        foreach (var group in active)
            foreach (var binding in group.Bindings)
                if (group.ReadyUvs.Contains(binding.MeshId))
                {
                    var key = binding.Atlas.File;
                    demand.TryAdd(key, binding.Atlas);
                    if (residents.TryGetValue(key, out var live)) live.SeenAt = now;
                }
    }

    private static void QueueAtlasReads()
    {
        if (reads.Count >= MaxPendingAtlases) return;
        var textureDirectory = Path.Combine(directory, "textures");
        foreach (var (name, atlas) in demand)
        {
            if (residents.ContainsKey(name) || reads.ContainsKey(name) || rejected.Contains(name)) continue;
            reads.Add(name, ReadInBackground(() => ReadAtlas(textureDirectory, atlas)));
            if (reads.Count == MaxPendingAtlases) return;
        }
    }

    private static bool UploadAtlas(float now)
    {
        string name = null;
        Task<byte[]> completed = null;
        foreach (var (key, task) in reads)
        {
            if (!task.IsCompleted) continue;
            name = key;
            completed = task;
            break;
        }
        if (completed == null) return false;
        reads.Remove(name);
        Texture2D texture = null;
        try
        {
            var bytes = completed.GetAwaiter().GetResult();
            if (!demand.TryGetValue(name, out var atlas)) return false;
            texture = CreateTexture(atlas, bytes);
            var binding = new LightmapData { lightmapColor = texture };
            var slot = freeSlots.Count == 0 ? table.Count : freeSlots.Pop();
            if (slot == table.Count) table.Add(binding);
            else table[slot] = binding;
            residents.Add(name, new Resident { Texture = texture, Slot = slot, Size = bytes.Length, SeenAt = now });
            loadedBytes += bytes.Length;
            tableDirty = true;
            bindingsDirty = true;
            return true;
        }
        catch (Exception error)
        {
            if (texture && !residents.ContainsKey(name)) Object.Destroy(texture);
            rejected.Add(name);
            log.LogWarning($"Koto lightmap {name} skipped: {error.Message}");
            return false;
        }
    }

    private static void Publish()
    {
        if (tableDirty)
        {
            var first = !tableInstalled;
            if (first)
            {
                tableInstalled = true;
                LightmapSettings.lightmapsMode = (LightmapsMode)LightmapsMode.NonDirectional;
            }
            LightmapSettings.lightmaps = new Il2CppReferenceArray<LightmapData>(table.ToArray());
            if (first)
                log.LogInfo($"KOTO LIGHTMAPS applying original BC6H atlases in batches; first table has {table.Count} slots.");
            tableDirty = false;
        }
        if (!bindingsDirty) return;
        foreach (var group in active)
            foreach (var binding in group.Bindings)
            {
                if (!binding.Renderer || binding.Slot >= 0 || !group.ReadyUvs.Contains(binding.MeshId) ||
                    !residents.TryGetValue(binding.Atlas.File, out var live)) continue;
                binding.Renderer.lightmapScaleOffset = binding.ScaleOffset;
                binding.Renderer.lightmapIndex = live.Slot;
                binding.Slot = live.Slot;
            }
        bindingsDirty = false;
        RefreshReadiness();
    }

    private static void RefreshReadiness()
    {
        foreach (var group in active)
        {
            if (group.Loading != null || group.Uvs.Count != 0) { arrivalLightingReady = false; return; }
            foreach (var binding in group.Bindings)
                if (binding.Slot < 0 && !rejected.Contains(binding.Atlas.File)) { arrivalLightingReady = false; return; }
        }
        arrivalLightingReady = true;
    }

    private static void EvictColdAtlas(float now)
    {
        if (loadedBytes <= WarmAtlasBytes) return;
        string name = null;
        Resident cold = null;
        foreach (var (key, atlas) in residents)
            if (!demand.ContainsKey(key) && now - atlas.SeenAt > 2f && (cold == null || atlas.SeenAt < cold.SeenAt))
                (name, cold) = (key, atlas);
        if (cold == null) return;

        foreach (var group in groups)
            foreach (var binding in group.Bindings)
                if (binding.Slot == cold.Slot) ClearBinding(binding);
        table[cold.Slot] = vacantSlot;
        freeSlots.Push(cold.Slot);
        loadedBytes -= cold.Size;
        residents.Remove(name);
        Object.Destroy(cold.Texture);
        tableDirty = true;
    }

    internal static void Restore()
    {
        if (!visiting) return;
        try
        {
            foreach (var group in groups)
                foreach (var binding in group.Bindings)
                    if (binding.Slot >= 0) ClearBinding(binding);
            if (tableInstalled && stockScene.handle.Equals(SceneManager.GetActiveScene().handle))
            {
                LightmapSettings.lightmapsMode = stockMode;
                LightmapSettings.lightmaps = stock;
            }
            log.LogInfo($"KOTO LIGHTMAPS restored stock table; peak upload {longestWorkMs:F2} ms and publish {longestPublishMs:F2} ms.");
        }
        finally
        {
            foreach (var texture in residents.Values) Object.Destroy(texture.Texture);
            residents.Clear();
            prefetched.Clear();
            reads.Clear();
            active.Clear();
            demand.Clear();
            table.Clear();
            freeSlots.Clear();
            stock = null;
            vacantSlot = null;
            loadedBytes = 0;
            nextDemand = nextWork = nextPublish = longestWorkMs = longestPublishMs = 0f;
            tableDirty = bindingsDirty = tableInstalled = visiting = arrivalLightingReady = false;
        }
    }

    private static void ClearBinding(RendererBinding binding)
    {
        if (binding.Renderer) binding.Renderer.lightmapIndex = -1;
        binding.Slot = -1;
    }

    private static byte[] ReadAtlas(string folder, Atlas atlas)
    {
        if (atlas.Width is < 1 or > 4096 || atlas.Height is < 1 or > 4096 || atlas.Mips is < 1 or > 13)
            throw new InvalidDataException("Invalid original lightmap dimensions.");
        var path = CheckedFile(folder, atlas.File);
        long expected = 0;
        for (var mip = 0; mip < atlas.Mips; mip++)
            expected += ((Math.Max(1, atlas.Width >> mip) + 3) / 4) * ((Math.Max(1, atlas.Height >> mip) + 3) / 4) * 16L;
        if (new FileInfo(path).Length != expected) throw new InvalidDataException("Original lightmap byte count has changed.");
        var bytes = File.ReadAllBytes(path);
        return bytes.Length == expected ? bytes : throw new InvalidDataException("Original lightmap changed during reading.");
    }

    private static unsafe Texture2D CreateTexture(Atlas atlas, byte[] bytes)
    {
        var texture = new Texture2D(atlas.Width, atlas.Height, (TextureFormat)TextureFormat.BC6H, atlas.Mips, true) { name = atlas.File };
        try
        {
            texture.wrapMode = (TextureWrapMode)TextureWrapMode.Clamp;
            fixed (byte* pixels = bytes) texture.LoadRawTextureData((IntPtr)pixels, bytes.Length);
            texture.Apply(false, true);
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
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name != Path.GetFileName(name))
            throw new InvalidDataException("Invalid local lightmap filename.");
        return Path.Combine(folder, name);
    }
}
