using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Bindings;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

[BepInPlugin("nr.prologue.world", "Koto Prologue World", "0.2.0")]
public sealed class KotoGeometryProbe : BasePlugin
{
    internal static ManualLogSource Trace = null!;
    internal static string ContentPath;
    internal static string GameplayContentPath
    {
        get
        {
            var gameplay = Path.Combine(ContentPath, "gameplay");
            return Directory.Exists(gameplay) ? gameplay : ContentPath;
        }
    }

    public override void Load()
    {
        Trace = Log;
        var content = Config.Bind("Map", "ContentDirectory", "BepInEx/plugins/KotoPrologue/Content",
            "Local cache derived from Prologue 1.139, containing koto-sector-index.json and sector-caches.");
        ContentPath = Path.GetFullPath(content.Value, Paths.GameRootPath);
        KotoPlayable.Initialize(Config, Log, GameplayContentPath);
        ClassInjector.RegisterTypeInIl2Cpp<KotoGeometryBehaviour>();
        AddComponent<KotoGeometryBehaviour>();
    }
}

public sealed partial class KotoGeometryBehaviour : MonoBehaviour
{
    private sealed class GeometryManifest
    {
        public int SchemaVersion { get; set; }
        public string SectorId { get; set; }
        public GeometryEntry[] Meshes { get; set; } = Array.Empty<GeometryEntry>();
        public Instance[] Instances { get; set; } = Array.Empty<Instance>();
        public SourceSurface[] Materials { get; set; } = Array.Empty<SourceSurface>();
        public SourceTexture[] Textures { get; set; } = Array.Empty<SourceTexture>();
        public PrimitiveCollider[] PrimitiveColliders { get; set; } = Array.Empty<PrimitiveCollider>();
        public SpawnPose Spawn { get; set; }
        public InteriorWaypoint[] Waypoints { get; set; } = Array.Empty<InteriorWaypoint>();
    }

    private sealed class SpawnPose
    {
        public float[] Position { get; set; } = Array.Empty<float>();
        public float[] Rotation { get; set; } = Array.Empty<float>();
    }

    private sealed class GeometryEntry
    {
        public string Id { get; set; } = "";
        public int VertexCount { get; set; }
        public int IndexCount { get; set; }
        public string PositionFile { get; set; } = "";
        public string IndexFile { get; set; } = "";
        public string NormalFile { get; set; }
        public string Uv0File { get; set; }
        public string ColorFile { get; set; }
        public TriangleRange[] Submeshes { get; set; } = Array.Empty<TriangleRange>();
    }

    private sealed class TriangleRange
    {
        public int StartIndex { get; set; }
        public int IndexCount { get; set; }
    }

    private sealed class Instance
    {
        public string MeshId { get; set; } = "";
        public string SourceEntry { get; set; } = "";
        public string SourceObjectPathId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "";
        public int SourceLayer { get; set; }
        public string[] MaterialIds { get; set; } = Array.Empty<string>();
        public float[] Position { get; set; } = Array.Empty<float>();
        public float[] Rotation { get; set; } = Array.Empty<float>();
        public float[] Scale { get; set; } = Array.Empty<float>();
    }

    private sealed class PrimitiveCollider
    {
        public string Name { get; set; } = "";
        public string Shape { get; set; } = "";
        public int SourceLayer { get; set; }
        public bool IsTrigger { get; set; }
        public float[] Center { get; set; } = Array.Empty<float>();
        public float[] Size { get; set; } = Array.Empty<float>();
        public float[] Position { get; set; } = Array.Empty<float>();
        public float[] Rotation { get; set; } = Array.Empty<float>();
        public float[] Scale { get; set; } = Array.Empty<float>();
    }

    private sealed class LoadedMesh
    {
        internal Mesh Native { get; }
        internal Vector3[] Positions { get; }
        internal int[] Indices { get; }

        internal LoadedMesh(Mesh native, Vector3[] positions, int[] indices)
        {
            Native = native;
            Positions = positions;
            Indices = indices;
        }
    }

    private Scene importedScene;
    private string pendingManifest;

    public KotoGeometryBehaviour(IntPtr pointer) : base(pointer) { }

    private void Start()
    {
        ConfigureGameImport();
    }

    private void LateUpdate()
    {
        UpdateMountedWorld();
        KotoPlayable.Tick(this);
        if (pendingManifest == null) return;
        var game = GodConstant.Instance;
        if (game == null || (int)game.scene_currentType != GodConstant.Scene_currentType.FREEROAM ||
            game.floatingPoint_drivingScene?.playerCar == null || game.floatingPoint_drivingScene.player_changeScene)
            return;
        var manifest = pendingManifest;
        pendingManifest = null;
        ImportGuarded(manifest);
    }

    private void ImportGuarded(string manifestPath)
    {
        try
        {
            Import(manifestPath);
        }
        catch (Exception exception)
        {
            KotoGeometryProbe.Trace.LogError(exception);
            if (importedScene.IsValid() && importedScene.isLoaded)
                SceneManager.UnloadSceneAsync(importedScene);
            enabled = false;
        }
    }

    private void Import(string manifestPath)
    {
        importedScene = CreateAdditiveScene("NR_KotoGeometryCompatibility");
        var root = new GameObject("NR_PROLOGUE_IMPORTED_WORLD");
        SceneManager.MoveGameObjectToScene(root, importedScene);
        var manifest = ReadManifest(manifestPath);
        var colliders = new List<(Collider Collider, LoadedMesh Source)>();
        int meshCount = 0, rendered = 0, materialCount = 0;
        var seedObjects = new List<UnityEngine.Object>();
        var seed = MountSector(root.transform, manifestPath, manifest, colliders, seedObjects, ref meshCount, ref rendered, ref materialCount);
        var supplement = Path.Combine(KotoGeometryProbe.GameplayContentPath, "master-road", "manifest.json");
        if (File.Exists(supplement))
        {
            var owned = new List<UnityEngine.Object>();
            try
            {
                var geometry = ReadManifest(supplement);
                foreach (var item in geometry.Instances)
                    if (item.Kind != "collision" || item.SourceLayer != 17)
                        throw new InvalidDataException("Original supplementary road geometry contains a non-road collider.");
                if (geometry.PrimitiveColliders.Length != 0)
                    throw new InvalidDataException("Original supplementary road geometry requires native mesh colliders.");
                MountSector(root.transform, supplement, geometry, new List<(Collider, LoadedMesh)>(), owned, ref meshCount, ref rendered, ref materialCount);
                seedObjects.AddRange(owned);
                KotoGeometryProbe.Trace.LogInfo($"KOTO WORLD mounted {geometry.Instances.Length} original main-scene road colliders.");
            }
            catch (Exception error)
            {
                DestroyOwned(owned);
                KotoGeometryProbe.Trace.LogWarning($"Koto supplementary road cache skipped: {error.Message}");
            }
        }
        StoreInitialSector(root, seed, seedObjects, manifest.SectorId);
        var extras = Environment.GetEnvironmentVariable("NR_GEOMETRY_EXTRA_MANIFESTS");
        if (!string.IsNullOrWhiteSpace(extras))
            foreach (var item in extras.Split(Path.PathSeparator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                MountSector(root.transform, item, ReadManifest(item), colliders, new List<UnityEngine.Object>(), ref meshCount, ref rendered, ref materialCount);

        Physics.SyncTransforms();
        if (manifest.Spawn != null)
        {
            var position = ReadVector(manifest.Spawn.Position);
            var rotation = ReadRotation(manifest.Spawn.Rotation);
            var ray = new Ray(position, Vector3.down);
            var distance = 5f;
            Vector3 ground = default;
            foreach (var (collider, _) in colliders)
            {
                if (collider.isTrigger) continue;
                if (!collider.Raycast(ray, out var hit, distance)) continue;
                distance = hit.distance;
                ground = hit.point;
            }
            if (distance >= 5f) throw new InvalidOperationException("No original collider below the authored spawn.");
            CreateSpawn(root.transform, position, rotation);
            FinishInitialSector(position);
            KotoGeometryProbe.Trace.LogInfo($"KOTO GEOMETRY ready. Loaded {meshCount} original meshes, {rendered} renderers, {colliders.Count} colliders, {materialCount} materials. Authored start={position}; ground={ground}.");
            return;
        }

        foreach (var (collider, source) in colliders)
        {
            if (collider.isTrigger || source == null || !FindRoadSurface(collider, source, out var surface, out var forward)) continue;
            var start = surface + Vector3.up * 1.5f;
            CreateSpawn(root.transform, start, Quaternion.LookRotation(forward));
            KotoGeometryProbe.Trace.LogInfo($"KOTO GEOMETRY ready. Loaded {meshCount} original meshes, {rendered} renderers, {colliders.Count} colliders, {materialCount} materials. Hit={surface}; start={start}.");
            return;
        }

        throw new InvalidOperationException($"No drivable collision surface found in {colliders.Count} imported colliders.");
    }

    private static GeometryManifest ReadManifest(string manifestPath)
    {
        var manifest = JsonSerializer.Deserialize<GeometryManifest>(File.ReadAllText(manifestPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (manifest == null || manifest.SchemaVersion != 1 || manifest.Meshes.Length == 0 || manifest.Instances.Length == 0)
            throw new InvalidDataException("A version 1 geometry manifest with meshes and instances is required.");
        return manifest;
    }

    private static GameObject MountSector(Transform root, string manifestPath, GeometryManifest manifest,
        List<(Collider Collider, LoadedMesh Source)> colliders, List<UnityEngine.Object> ownership,
        ref int meshCount, ref int rendered, ref int materialCount)
    {
        var cache = Path.GetDirectoryName(manifestPath)!;
        var sector = new GameObject(Path.GetFileName(cache));
        ownership.Add(sector);
        sector.transform.SetParent(root, false);
        var meshes = new Dictionary<string, LoadedMesh>(StringComparer.Ordinal);
        foreach (var entry in manifest.Meshes)
        {
            var mesh = ReadMesh(cache, entry);
            meshes.Add(entry.Id, mesh);
            ownership.Add(mesh.Native);
        }

        foreach (var primitive in manifest.PrimitiveColliders)
        {
            if (!string.Equals(primitive.Shape, "box", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Unexpected original primitive collider {primitive.Shape}.");
            if (primitive.SourceLayer is < 0 or > 31) throw new InvalidDataException("Unexpected primitive collider layer.");
            var item = new GameObject(primitive.Name);
            item.layer = primitive.SourceLayer;
            item.transform.SetParent(sector.transform, false);
            item.transform.localPosition = ReadVector(primitive.Position);
            item.transform.localRotation = ReadRotation(primitive.Rotation);
            item.transform.localScale = ReadVector(primitive.Scale);
            var collider = item.AddComponent<BoxCollider>();
            collider.center = ReadVector(primitive.Center);
            collider.size = ReadVector(primitive.Size);
            collider.isTrigger = primitive.IsTrigger;
            colliders.Add((collider, null));
        }
        var surfaces = KotoSurfaceMaterials.Load(cache, manifest.Textures, manifest.Materials, ownership);
        var lightmapRenderers = KotoBakedLighting.Enabled ? new Dictionary<(string, string), MeshRenderer>() : null;

        foreach (var instance in manifest.Instances)
        {
            var source = meshes[instance.MeshId];
            var item = new GameObject(instance.Name);
            if (instance.SourceLayer is < 0 or > 31)
                throw new InvalidDataException($"Unexpected original layer for {instance.Name}.");
            item.layer = instance.SourceLayer;
            item.transform.SetParent(sector.transform, false);
            item.transform.localPosition = ReadVector(instance.Position);
            item.transform.localRotation = ReadRotation(instance.Rotation);
            item.transform.localScale = ReadVector(instance.Scale);
            if (instance.Kind == "render")
            {
                item.AddComponent<MeshFilter>().sharedMesh = source.Native;
                var renderer = item.AddComponent<MeshRenderer>();
                if (instance.SourceEntry.Length > 0 && instance.SourceObjectPathId.Length > 0)
                    lightmapRenderers?.TryAdd((instance.SourceEntry, instance.SourceObjectPathId), renderer);
                if (instance.MaterialIds.Length != 0)
                {
                    var assigned = Array.ConvertAll(instance.MaterialIds, id => surfaces[id]);
                    renderer.sharedMaterials = new Il2CppReferenceArray<Material>(assigned);
                }
                rendered++;
            }
            else if (instance.Kind == "collision")
            {
                var collider = item.AddComponent<MeshCollider>();
                collider.sharedMesh = source.Native;
                colliders.Add((collider, source));
            }
            else
            {
                throw new InvalidDataException($"Invalid instance kind {instance.Kind}.");
            }
        }

        if (lightmapRenderers != null)
            KotoBakedLighting.Attach(sector.transform, Path.GetFileName(cache),
                id => meshes.TryGetValue(id, out var mesh) ? mesh.Native : null, lightmapRenderers);
        meshCount += meshes.Count;
        materialCount += surfaces.Count;
        return sector;
    }

    private static void CreateSpawn(Transform root, Vector3 position, Quaternion rotation)
    {
        var start = new GameObject("NR_PROLOGUE_DRIVE_START");
        start.transform.SetParent(root, false);
        start.transform.SetPositionAndRotation(position, rotation);
    }

    internal static unsafe Scene CreateAdditiveScene(string name)
    {
        CreateSceneParameters options = default;
        fixed (char* chars = name)
        {
            var span = new ManagedSpanWrapper(chars, name.Length);
            SceneManager.CreateScene_Injected(ref span, ref options, out var scene);
            if (!scene.IsValid()) throw new InvalidOperationException("Could not create isolated additive scene.");
            return scene;
        }
    }

    private static LoadedMesh ReadMesh(string cache, GeometryEntry entry)
    {
        if (entry.VertexCount is <= 0 or > 2_000_000 || entry.IndexCount is <= 0 or > 12_000_000 || entry.IndexCount % 3 != 0)
            throw new InvalidDataException($"Unexpected geometry size for {entry.Id}.");

        var positions = new Vector3[entry.VertexCount];
        using (var reader = OpenExact(cache, entry.PositionFile, (long)entry.VertexCount * sizeof(float) * 3))
        {
            for (var i = 0; i < positions.Length; i++)
            {
                positions[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                if (!IsFinite(positions[i])) throw new InvalidDataException($"Invalid mesh coordinate {entry.Id}.");
            }
        }

        var triangles = new int[entry.IndexCount];
        using (var reader = OpenExact(cache, entry.IndexFile, (long)entry.IndexCount * sizeof(int)))
        {
            for (var i = 0; i < triangles.Length; i++)
            {
                triangles[i] = reader.ReadInt32();
                if ((uint)triangles[i] >= positions.Length) throw new InvalidDataException($"Invalid mesh index {entry.Id}.");
            }
        }

        var mesh = new Mesh();
        if (positions.Length > ushort.MaxValue) mesh.indexFormat = (IndexFormat)IndexFormat.UInt32;
        mesh.vertices = new Il2CppStructArray<Vector3>(positions);
        var nativeIndices = new Il2CppStructArray<int>(triangles);
        if (entry.Submeshes.Length == 0)
            mesh.triangles = nativeIndices;
        else
        {
            mesh.subMeshCount = entry.Submeshes.Length;
            int start = 0;
            for (var i = 0; i < entry.Submeshes.Length; i++)
            {
                var range = entry.Submeshes[i];
                if (range.StartIndex != start || range.IndexCount <= 0 || range.IndexCount % 3 != 0 || range.IndexCount > triangles.Length - start)
                    throw new InvalidDataException($"Invalid original submesh layout for {entry.Id}.");
                mesh.SetTriangles(nativeIndices, start, range.IndexCount, i, false, 0);
                start += range.IndexCount;
            }
            if (start != triangles.Length) throw new InvalidDataException($"Incomplete submesh layout for {entry.Id}.");
        }

        if (string.IsNullOrEmpty(entry.NormalFile))
            mesh.RecalculateNormals();
        else
            mesh.normals = ReadAttribute(cache, entry.NormalFile, positions.Length, 3,
                reader => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
        if (!string.IsNullOrEmpty(entry.Uv0File))
            mesh.uv = ReadAttribute(cache, entry.Uv0File, positions.Length, 2,
                reader => new Vector2(reader.ReadSingle(), reader.ReadSingle()));
        if (!string.IsNullOrEmpty(entry.ColorFile))
            mesh.colors = ReadAttribute(cache, entry.ColorFile, positions.Length, 4,
                reader => new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
        mesh.RecalculateBounds();
        long indexCount = 0;
        for (int i = 0; i < mesh.subMeshCount; i++) indexCount += mesh.GetIndexCount(i);
        if (mesh.vertexCount != positions.Length || indexCount != triangles.Length)
            throw new InvalidOperationException($"Unity did not retain the original geometry for {entry.Id}.");
        return new LoadedMesh(mesh, positions, triangles);
    }

    private static Il2CppStructArray<T> ReadAttribute<T>(string cache, string name, int count, int components, Func<BinaryReader, T> read)
        where T : unmanaged
    {
        using var reader = OpenExact(cache, name, (long)count * sizeof(float) * components);
        var values = new T[count];
        for (var i = 0; i < count; i++) values[i] = read(reader);
        return new Il2CppStructArray<T>(values);
    }

    private static BinaryReader OpenExact(string cache, string name, long length)
    {
        if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || name is "." or "..")
            throw new InvalidDataException("Invalid geometry filename.");
        var stream = File.OpenRead(Path.Combine(cache, name));
        if (stream.Length == length) return new BinaryReader(stream);
        stream.Dispose();
        throw new InvalidDataException($"Unexpected file length for {name}.");
    }

    private static Vector3 ReadVector(float[] values)
    {
        if (values.Length != 3) throw new InvalidDataException("Expected a 3D vector.");
        var result = new Vector3(values[0], values[1], values[2]);
        if (!IsFinite(result)) throw new InvalidDataException("Invalid 3D vector.");
        return result;
    }

    private static Quaternion ReadRotation(float[] values)
    {
        if (values.Length != 4 || !Array.TrueForAll(values, float.IsFinite))
            throw new InvalidDataException("Expected a finite quaternion.");
        return new Quaternion(values[0], values[1], values[2], values[3]);
    }

    private static bool IsFinite(Vector3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

    private static bool FindRoadSurface(Collider collider, LoadedMesh source, out Vector3 surface, out Vector3 direction)
    {
        var transform = collider.transform;
        var indices = source.Indices;
        var vertices = source.Positions;
        for (var i = 0; i < indices.Length; i += 3)
        {
            var a = transform.TransformPoint(vertices[indices[i]]);
            var b = transform.TransformPoint(vertices[indices[i + 1]]);
            var c = transform.TransformPoint(vertices[indices[i + 2]]);
            var ab = b - a;
            var ac = c - a;
            var normal = Vector3.Cross(ab, ac);
            if (normal.sqrMagnitude < 1f || normal.normalized.y < 0.85f) continue;
            var center = (a + b + c) / 3f;
            var ray = new Ray(center + Vector3.up * 2f, Vector3.down);
            if (!collider.Raycast(ray, out var hit, 4f)) continue;
            var bc = c - b;
            var edge = ab.sqrMagnitude > ac.sqrMagnitude ? ab : ac;
            if (bc.sqrMagnitude > edge.sqrMagnitude) edge = bc;
            surface = hit.point;
            direction = new Vector3(edge.x, 0f, edge.z).normalized;
            return direction.sqrMagnitude > 0.9f;
        }

        surface = default;
        direction = default;
        return false;
    }
}
