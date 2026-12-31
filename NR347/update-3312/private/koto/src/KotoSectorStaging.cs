using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using NR.Koto;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed partial class KotoGeometryBehaviour
{
    private sealed class SectorData
    {
        internal string Cache;
        internal GeometryManifest Manifest;
        internal Dictionary<string, (GeometryEntry Entry, MeshSource Mesh)> Colliders;
        internal Dictionary<string, (GeometryEntry Entry, MeshSource Mesh)> Visuals;
        internal Instance[] CollisionInstances;
        internal Instance[] RenderInstances;
        internal double ReadMilliseconds;
    }

    private sealed class SharedTexture
    {
        internal Texture2D Texture;
        internal int References;
    }

    private sealed class SectorWork
    {
        internal readonly CancellationTokenSource Cancellation = new();
        internal Task<SectorData> Reading;
        internal Task<byte[]> Decoding;
        internal SectorData Data;
        internal int Collider;
        internal int Primitive;
        internal int Texture;
        internal int Material;
        internal int Renderer;
        internal Shader Shader;
        internal readonly Dictionary<string, Mesh> CollisionMeshes = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Mesh> RenderMeshes = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Texture2D> Textures = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Material> Materials = new(StringComparer.Ordinal);
        internal Dictionary<(string, string), MeshRenderer> Lightmaps;
        internal double MaxNativeStep;
        internal double MainMilliseconds;
        internal double TextureDecodeMilliseconds;
        internal long DecodeStart;
        internal float StartedAt;
    }

    private readonly Dictionary<string, SharedTexture> sharedTextures = new(StringComparer.Ordinal);

    private static SectorData ReadSectorData(KotoSectorIndex index, string root, string id, CancellationToken token)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        if (!index.TryGetCacheManifestPath(root, id, out var file))
            throw new FileNotFoundException($"Local original sector cache '{id}' is missing.");
        token.ThrowIfCancellationRequested();
        var cache = Path.GetDirectoryName(file)!;
        var catalog = ReadManifest(file);
        var collision = catalog.Instances.Where(instance => instance.Kind == "collision")
            .OrderBy(instance => instance.SourceLayer != 17).ToArray();
        var render = catalog.Instances.Where(instance => instance.Kind == "render").ToArray();
        if (collision.Length + render.Length != catalog.Instances.Length)
            throw new InvalidDataException($"Unsupported source instance type in '{id}'.");
        var byId = catalog.Meshes.ToDictionary(mesh => mesh.Id, StringComparer.Ordinal);
        var physics = new Dictionary<string, (GeometryEntry, MeshSource)>(StringComparer.Ordinal);
        foreach (var item in collision)
        {
            token.ThrowIfCancellationRequested();
            if (physics.ContainsKey(item.MeshId)) continue;
            var mesh = byId[item.MeshId];
            physics.Add(item.MeshId, (mesh, ReadMeshSource(cache, mesh, false, token)));
        }
        var visual = new Dictionary<string, (GeometryEntry, MeshSource)>(StringComparer.Ordinal);
        foreach (var item in render)
        {
            token.ThrowIfCancellationRequested();
            if (visual.ContainsKey(item.MeshId)) continue;
            var mesh = byId[item.MeshId];
            visual.Add(item.MeshId, (mesh, ReadMeshSource(cache, mesh, true, token)));
        }
        return new SectorData
        {
            Cache = cache, Manifest = catalog, Colliders = physics, Visuals = visual,
            CollisionInstances = collision, RenderInstances = render, ReadMilliseconds = started.Elapsed.TotalMilliseconds
        };
    }

    [HideFromIl2Cpp]
    private bool AdvanceSector(ResidentSector resident, bool allowWorker)
    {
        var work = resident.Work;
        if (work == null) return false;
        if (work.Data == null)
        {
            if (work.Reading is not { IsCompleted: true }) return false;
            work.Data = work.Reading.GetAwaiter().GetResult();
            work.Reading = null;
            resident.Root = new GameObject(resident.Id);
            resident.Root.SetActive(false);
            resident.Root.transform.SetParent(mountedWorld.transform, false);
            resident.Owned.Add(resident.Root);
            resident.Root.SetActive(resident.WantActive);
            if (KotoBakedLighting.Enabled) work.Lightmaps = new();
            return true;
        }

        var data = work.Data;
        if (!resident.CollisionReady)
        {
            if (work.Collider < data.CollisionInstances.Length)
            {
                var item = data.CollisionInstances[work.Collider++];
                var mesh = GetSectorMesh(resident, work.CollisionMeshes, data.Colliders, item.MeshId, false);
                var target = CreateInstance(resident.Root.transform, item);
                target.AddComponent<MeshCollider>().sharedMesh = mesh;
                return true;
            }
            if (work.Primitive < data.Manifest.PrimitiveColliders.Length)
            {
                var source = data.Manifest.PrimitiveColliders[work.Primitive++];
                if (source.SourceLayer is < 0 or > 31 || !string.Equals(source.Shape, "box", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unsupported primitive collider in a streamed sector.");
                var target = new GameObject(source.Name) { layer = source.SourceLayer };
                target.transform.SetParent(resident.Root.transform, false);
                target.transform.localPosition = ReadVector(source.Position);
                target.transform.localRotation = ReadRotation(source.Rotation);
                target.transform.localScale = ReadVector(source.Scale);
                var box = target.AddComponent<BoxCollider>();
                box.center = ReadVector(source.Center);
                box.size = ReadVector(source.Size);
                box.isTrigger = source.IsTrigger;
                return true;
            }
            resident.CollisionReady = true;
            if (streamTrace) KotoGeometryProbe.Trace.LogInfo($"KOTO STREAM collision {resident.Id}; {data.CollisionInstances.Length} meshes, IO {data.ReadMilliseconds:F1} ms; {Time.realtimeSinceStartup - work.StartedAt:F2}s since request.");
            return true;
        }

        if (work.Texture < data.Manifest.Textures.Length)
        {
            var source = data.Manifest.Textures[work.Texture];
            var key = TextureKey(resident.Id, source);
            if (work.Decoding == null)
            {
                if (sharedTextures.TryGetValue(key, out var cached))
                {
                    BindTexture(resident, source.Id, key, cached);
                    return true;
                }
                if (!allowWorker) return false;
                var token = work.Cancellation.Token;
                work.DecodeStart = System.Diagnostics.Stopwatch.GetTimestamp();
                work.Decoding = Task.Run(() => KotoPngDecode.Read(data.Cache, source, token), token);
                return false;
            }
            if (!work.Decoding.IsCompleted) return false;
            var pixels = work.Decoding.GetAwaiter().GetResult();
            work.TextureDecodeMilliseconds += (System.Diagnostics.Stopwatch.GetTimestamp() - work.DecodeStart) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            work.Decoding = null;
            if (!sharedTextures.TryGetValue(key, out var texture))
            {
                texture = new SharedTexture { Texture = KotoSurfaceMaterials.UploadTexture(source, pixels) };
                sharedTextures.Add(key, texture);
            }
            BindTexture(resident, source.Id, key, texture);
            return true;
        }
        if (work.Material < data.Manifest.Materials.Length)
        {
            var item = data.Manifest.Materials[work.Material++];
            work.Shader ??= KotoSurfaceMaterials.FindShader();
            var material = KotoSurfaceMaterials.CreateMaterial(work.Shader, item, work.Textures);
            resident.Owned.Add(material);
            work.Materials.Add(item.Id, material);
            return true;
        }
        if (work.Renderer < data.RenderInstances.Length)
        {
            var item = data.RenderInstances[work.Renderer++];
            var mesh = GetSectorMesh(resident, work.RenderMeshes, data.Visuals, item.MeshId, true);
            var target = CreateInstance(resident.Root.transform, item);
            target.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = target.AddComponent<MeshRenderer>();
            if (item.MaterialIds.Length != 0)
                renderer.sharedMaterials = new Il2CppReferenceArray<Material>(Array.ConvertAll(item.MaterialIds, id => work.Materials[id]));
            if (item.SourceEntry.Length > 0 && item.SourceObjectPathId.Length > 0)
                work.Lightmaps?.TryAdd((item.SourceEntry, item.SourceObjectPathId), renderer);
            return true;
        }

        if (work.Lightmaps != null)
            KotoBakedLighting.Attach(resident.Root.transform, resident.Id,
                id => work.RenderMeshes.TryGetValue(id, out var mesh) ? mesh : null, work.Lightmaps);
        resident.VisualReady = true;
        work.Cancellation.Dispose();
        resident.Work = null;
        if (streamTrace) KotoGeometryProbe.Trace.LogInfo($"KOTO STREAM visual {resident.Id}; native {work.MainMilliseconds:F1} ms total, slowest step {work.MaxNativeStep:F1} ms, decode queue {work.TextureDecodeMilliseconds:F1} ms; {Time.realtimeSinceStartup - work.StartedAt:F2}s since request.");
        return true;
    }

    private static GameObject CreateInstance(Transform root, Instance instance)
    {
        if (instance.SourceLayer is < 0 or > 31) throw new InvalidDataException($"Unexpected original layer for {instance.Name}.");
        var target = new GameObject(instance.Name) { layer = instance.SourceLayer };
        target.transform.SetParent(root, false);
        target.transform.localPosition = ReadVector(instance.Position);
        target.transform.localRotation = ReadRotation(instance.Rotation);
        target.transform.localScale = ReadVector(instance.Scale);
        return target;
    }

    private static Mesh GetSectorMesh(ResidentSector resident, Dictionary<string, Mesh> native,
        Dictionary<string, (GeometryEntry Entry, MeshSource Mesh)> managed, string id, bool visual)
    {
        if (native.TryGetValue(id, out var existing)) return existing;
        var source = managed[id];
        var mesh = BuildNativeMesh(source.Entry, source.Mesh, visual);
        native.Add(id, mesh);
        resident.Owned.Add(mesh);
        managed.Remove(id);
        return mesh;
    }

    private static void BindTexture(ResidentSector resident, string id, string key, SharedTexture texture)
    {
        var work = resident.Work;
        work.Textures.Add(id, texture.Texture);
        texture.References++;
        resident.TextureKeys.Add(key);
        work.Texture++;
    }

    private static string TextureKey(string id, SourceTexture source) => string.IsNullOrEmpty(source.OriginalPixelBytesSha256)
        ? $"{id}:{source.Id}" : $"{source.Width}x{source.Height}:{source.OriginalPixelBytesSha256}";

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private Texture2D AcquireTextureNow(string cache, string id, SourceTexture source, List<string> references)
    {
        var key = TextureKey(id, source);
        if (!sharedTextures.TryGetValue(key, out var item))
        {
            item = new SharedTexture { Texture = KotoSurfaceMaterials.LoadTexture(cache, source) };
            sharedTextures.Add(key, item);
        }
        item.References++;
        references.Add(key);
        return item.Texture;
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void ReleaseTextureReferences(List<string> references, List<Object> owned)
    {
        foreach (var key in references)
        {
            var item = sharedTextures[key];
            if (--item.References != 0) continue;
            owned.Insert(0, item.Texture);
            sharedTextures.Remove(key);
        }
        references.Clear();
    }
}

