using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using BepInEx.Logging;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using PlanetJem.GameCamera;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

internal sealed class KotoLighting
{
    private const float GridSize = 64f;
    private const float VisibleRange = 115f;
    private static readonly string[] SkyFaces = { "_RightTex", "_LeftTex", "_UpTex", "_DownTex", "_FrontTex", "_BackTex" };

    private sealed class Document
    {
        public int SchemaVersion { get; set; }
        public float[] AmbientSky { get; set; }
        public float[] AmbientEquator { get; set; }
        public float[] AmbientGround { get; set; }
        public float AmbientIntensity { get; set; }
        public float ReflectionIntensity { get; set; }
        public SkySource Sky { get; set; }
        public LightSource[] World { get; set; } = Array.Empty<LightSource>();
        public LightSource[] Garage { get; set; } = Array.Empty<LightSource>();
        public LightSource[] Tatsumi { get; set; } = Array.Empty<LightSource>();
    }

    private sealed class SkySource
    {
        public string[] Faces { get; set; }
        public float Exposure { get; set; }
        public float Rotation { get; set; }
        public float[] Tint { get; set; }
    }

    private sealed class LightSource
    {
        public string Name { get; set; }
        public int Type { get; set; }
        public float[] Position { get; set; }
        public float[] Rotation { get; set; }
        public float[] Color { get; set; }
        public float Intensity { get; set; }
        public float Range { get; set; }
        public float SpotAngle { get; set; }
        public uint CullingMask { get; set; }
    }

    private sealed class Slot
    {
        internal Light Light;
        internal LightSource Source;
    }

    private sealed class EnvironmentState
    {
        internal Scene Scene;
        internal AmbientMode AmbientMode;
        internal Color SkyColor;
        internal Color EquatorColor;
        internal Color GroundColor;
        internal float AmbientIntensity;
        internal float ReflectionIntensity;
        internal bool Fog;
        internal Material Skybox;
        internal Light Sun;
        internal bool SunEnabled;
    }

    private readonly string directory;
    private readonly ManualLogSource log;
    private readonly Document source;
    private readonly int budget;
    private readonly bool keepTougeSky;
    private readonly Dictionary<(int, int), List<LightSource>> grid = new();
    private readonly List<(float distance, LightSource source)> nearby = new();
    private readonly List<Slot> slots = new();
    private readonly List<Texture2D> skyTextures = new();
    private EnvironmentState stock;
    private Transform mapFrame;
    private GameObject root;
    private Material skyMaterial;
    private Material[] skyDomeMaterials;
    private Mesh skyMesh;
    private GameObject skyDome;
    private bool triedSky;
    private bool reportedLight;
    private float nextUpdate;

    internal int ActiveSpots
    {
        get
        {
            var count = 0;
            foreach (var slot in slots) if (slot.Light && slot.Light.enabled) count++;
            return count;
        }
    }

    internal bool HasSkyBackdrop => keepTougeSky || skyMaterial || (skyDome && skyDome.activeInHierarchy);
    internal string SkyMode => keepTougeSky ? "stock Touge" : skyMaterial ? skyMaterial.shader.name : skyDome ? "URP original sky geometry" : "ambient fallback";

    private KotoLighting(string directory, Document source, int budget, bool keepTougeSky, ManualLogSource log)
    {
        this.directory = directory;
        this.source = source;
        this.budget = budget;
        this.keepTougeSky = keepTougeSky;
        this.log = log;
        foreach (var light in source.World)
        {
            Validate(light);
            var key = Cell(light.Position[0], light.Position[2]);
            if (!grid.TryGetValue(key, out var row)) grid.Add(key, row = new List<LightSource>());
            row.Add(light);
        }
        foreach (var light in source.Garage) Validate(light);
        foreach (var light in source.Tatsumi) Validate(light);
    }

    internal static KotoLighting Open(string content, int budget, bool keepTougeSky, ManualLogSource log)
    {
        var directory = Path.Combine(content, "lighting");
        var path = Path.Combine(directory, "lighting.json");
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Koto lighting index is too large.");
        var data = JsonSerializer.Deserialize<Document>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (data == null || data.SchemaVersion != 1 || data.World.Length is < 100 or > 4000 ||
            data.Garage.Length > 128 || data.Tatsumi.Length > 256)
            throw new InvalidDataException("Koto lighting index did not validate.");
        log.LogInfo($"KOTO LIGHTING read {data.World.Length} original street lights and {data.Garage.Length} garage lights.");
        return new KotoLighting(directory, data, Math.Clamp(budget, 4, 48), keepTougeSky, log);
    }

    internal void Tick(Transform frame, Vector3 position)
    {
        if (!frame || !frame.gameObject.activeInHierarchy)
        {
            ReleaseVisit();
            return;
        }
        if (mapFrame != frame)
        {
            ReleaseVisit();
            BeginVisit(frame);
        }
        UpdateDome();
        var now = Time.realtimeSinceStartup;
        if (now < nextUpdate) return;
        nextUpdate = now + 0.24f;
        if (!keepTougeSky) ApplyEnvironment();
        var local = mapFrame.InverseTransformPoint(position);
        FindNear(local);
        var count = Math.Min(nearby.Count, budget);
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (i >= count)
            {
                if (slot.Light.enabled) slot.Light.enabled = false;
                continue;
            }
            var selected = nearby[i].source;
            if (!ReferenceEquals(slot.Source, selected))
            {
                Apply(slot.Light, selected);
                slot.Source = selected;
            }
            if (!slot.Light.enabled) slot.Light.enabled = true;
        }
        if (count > 0 && !reportedLight)
        {
            reportedLight = true;
            log.LogInfo($"KOTO LIGHTING active spots={count}; nearest={nearby[0].source.Name}; sky={SkyMode}.");
        }
    }

    internal void AddInterior(Transform frame, string id)
    {
        var sources = id == "garage" ? source.Garage : source.Tatsumi;
        foreach (var item in sources)
        {
            var gameObject = new GameObject("Koto Light · " + item.Name);
            gameObject.transform.SetParent(frame, false);
            var light = gameObject.AddComponent<Light>();
            Apply(light, item);
            light.enabled = true;
        }
    }

    internal void ReleaseVisit()
    {
        if (stock == null) return;
        if (!keepTougeSky && stock.Scene.handle.Equals(SceneManager.GetActiveScene().handle))
        {
            RenderSettings.ambientMode = stock.AmbientMode;
            RenderSettings.ambientSkyColor = stock.SkyColor;
            RenderSettings.ambientEquatorColor = stock.EquatorColor;
            RenderSettings.ambientGroundColor = stock.GroundColor;
            RenderSettings.ambientIntensity = stock.AmbientIntensity;
            RenderSettings.reflectionIntensity = stock.ReflectionIntensity;
            RenderSettings.fog = stock.Fog;
            RenderSettings.skybox = stock.Skybox;
        }
        if (!keepTougeSky && stock.Sun) stock.Sun.enabled = stock.SunEnabled;
        if (root) Object.Destroy(root);
        stock = null;
        mapFrame = null;
        root = null;
        skyDome = null;
        slots.Clear();
        reportedLight = false;
        log.LogInfo("KOTO LIGHTING restored stock scene lighting.");
    }

    private void BeginVisit(Transform frame)
    {
        mapFrame = frame;
        var sun = RenderSettings.sun;
        stock = new EnvironmentState
        {
            Scene = SceneManager.GetActiveScene(), AmbientMode = RenderSettings.ambientMode,
            SkyColor = RenderSettings.ambientSkyColor, EquatorColor = RenderSettings.ambientEquatorColor,
            GroundColor = RenderSettings.ambientGroundColor, AmbientIntensity = RenderSettings.ambientIntensity,
            ReflectionIntensity = RenderSettings.reflectionIntensity, Fog = RenderSettings.fog,
            Skybox = RenderSettings.skybox, Sun = sun, SunEnabled = sun && sun.enabled,
        };
        if (!keepTougeSky) PrepareSky();
        root = new GameObject("Koto original street lights");
        root.transform.SetParent(mapFrame, false);
        if (skyMesh && skyDomeMaterials != null)
        {
            skyDome = new GameObject("Koto original night sky");
            skyDome.transform.SetParent(root.transform, false);
            skyDome.AddComponent<MeshFilter>().sharedMesh = skyMesh;
            var renderer = skyDome.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new Il2CppReferenceArray<Material>(skyDomeMaterials);
            renderer.shadowCastingMode = (ShadowCastingMode)ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
        for (var i = 0; i < budget; i++)
        {
            var item = new GameObject($"Koto light {i + 1}");
            item.transform.SetParent(root.transform, false);
            var light = item.AddComponent<Light>();
            light.enabled = false;
            slots.Add(new Slot { Light = light });
        }
        nextUpdate = 0f;
    }

    private void ApplyEnvironment()
    {
        RenderSettings.ambientMode = (AmbientMode)AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = ColorFrom(source.AmbientSky) * 0.42f;
        RenderSettings.ambientEquatorColor = ColorFrom(source.AmbientEquator);
        RenderSettings.ambientGroundColor = ColorFrom(source.AmbientGround);
        RenderSettings.ambientIntensity = source.AmbientIntensity;
        RenderSettings.reflectionIntensity = source.ReflectionIntensity;
        RenderSettings.fog = false;
        RenderSettings.skybox = skyMaterial;
        if (stock.Sun && stock.Sun.enabled) stock.Sun.enabled = false;
    }

    private void PrepareSky()
    {
        if (triedSky) return;
        triedSky = true;
        if (source.Sky?.Faces?.Length != SkyFaces.Length)
        {
            log.LogWarning("KOTO LIGHTING could not find six original sky faces. Using donor ambient lighting.");
            return;
        }
        Material material = null;
        try
        {
            for (var i = 0; i < SkyFaces.Length; i++)
            {
                var name = source.Sky.Faces[i];
                if (name != Path.GetFileName(name)) throw new InvalidDataException("Invalid sky face filename.");
                var path = Path.Combine(directory, name);
                if (new FileInfo(path).Length > 12 * 1024 * 1024) throw new InvalidDataException("Sky face too large.");
                var texture = new Texture2D(2, 2, (TextureFormat)TextureFormat.RGB24, false, false) { name = name, wrapMode = (TextureWrapMode)TextureWrapMode.Clamp };
                skyTextures.Add(texture);
                if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(File.ReadAllBytes(path)), true) || texture.width != texture.height)
                    throw new InvalidDataException("Invalid original sky face.");
            }
            var shader = Shader.Find("Skybox/6 Sided");
            if (!shader)
            {
                PrepareDomeMaterials();
                return;
            }
            material = new Material(shader) { name = "Koto original night sky" };
            for (var i = 0; i < SkyFaces.Length; i++)
                material.SetTexture(KotoSurfaceMaterials.Property(SkyFaces[i]), skyTextures[i]);
            material.SetColor(KotoSurfaceMaterials.Property("_Tint"), ColorFrom(source.Sky.Tint));
            material.SetFloat(KotoSurfaceMaterials.Property("_Exposure"), source.Sky.Exposure);
            material.SetFloat(KotoSurfaceMaterials.Property("_Rotation"), source.Sky.Rotation);
            skyMaterial = material;
        }
        catch (Exception error)
        {
            if (material) Object.Destroy(material);
            if (skyMesh) Object.Destroy(skyMesh);
            if (skyDomeMaterials != null)
                foreach (var face in skyDomeMaterials) if (face) Object.Destroy(face);
            skyDomeMaterials = null;
            skyMesh = null;
            foreach (var texture in skyTextures) if (texture) Object.Destroy(texture);
            skyTextures.Clear();
            log.LogWarning($"KOTO LIGHTING sky fallback: {error.Message}");
        }
    }

    private void PrepareDomeMaterials()
    {
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (!shader) throw new InvalidOperationException("Unity could not find the URP Unlit sky fallback.");
        var faces = new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        var pictureUp = new[] { Vector3.up, Vector3.up, Vector3.back, Vector3.forward, Vector3.up, Vector3.up };
        var vertices = new Vector3[24];
        var uvs = new Vector2[24];
        skyDomeMaterials = new Material[6];
        var tint = ColorFrom(source.Sky.Tint) * source.Sky.Exposure;
        tint.a = 1f;
        for (var i = 0; i < faces.Length; i++)
        {
            var up = pictureUp[i];
            var right = Vector3.Cross(up, faces[i]);
            var start = i * 4;
            vertices[start] = faces[i] - up - right;
            vertices[start + 1] = faces[i] - up + right;
            vertices[start + 2] = faces[i] + up + right;
            vertices[start + 3] = faces[i] + up - right;
            uvs[start] = new Vector2(0, 0);
            uvs[start + 1] = new Vector2(1, 0);
            uvs[start + 2] = new Vector2(1, 1);
            uvs[start + 3] = new Vector2(0, 1);

            var material = new Material(shader) { name = $"Original Koto sky {i + 1}", renderQueue = 1000 };
            skyDomeMaterials[i] = material;
            material.SetTexture(KotoSurfaceMaterials.Property("_BaseMap"), skyTextures[i]);
            material.SetColor(KotoSurfaceMaterials.Property("_BaseColor"), tint);
            material.SetFloat(KotoSurfaceMaterials.Property("_ZWrite"), 0f);
        }

        skyMesh = new Mesh { name = "Original Koto cubemap faces" };
        skyMesh.vertices = new Il2CppStructArray<Vector3>(vertices);
        skyMesh.uv = new Il2CppStructArray<Vector2>(uvs);
        skyMesh.subMeshCount = faces.Length;
        for (var i = 0; i < faces.Length; i++)
        {
            var start = i * 4;
            var triangles = new Il2CppStructArray<int>(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
            skyMesh.SetTriangles(triangles, 0, triangles.Length, i, false, 0);
        }
        skyMesh.RecalculateBounds();
    }

    private void UpdateDome()
    {
        if (!skyDome) return;
        var camera = CameraSystem.WorldCamera;
        if (!camera) return;
        var pose = skyDome.transform;
        pose.SetPositionAndRotation(camera.transform.position, Quaternion.Euler(0f, source.Sky.Rotation, 0f));
        var size = Mathf.Clamp(camera.farClipPlane * 0.40f, 50f, 600f);
        pose.localScale = Vector3.one * size;
    }

    private void FindNear(Vector3 position)
    {
        nearby.Clear();
        var low = Cell(position.x - VisibleRange, position.z - VisibleRange);
        var high = Cell(position.x + VisibleRange, position.z + VisibleRange);
        for (var x = low.Item1; x <= high.Item1; x++)
            for (var z = low.Item2; z <= high.Item2; z++)
            {
                if (!grid.TryGetValue((x, z), out var sources)) continue;
                foreach (var item in sources)
                {
                    var distance = (VectorFrom(item.Position) - position).sqrMagnitude;
                    if (distance <= VisibleRange * VisibleRange) nearby.Add((distance, item));
                }
            }
        nearby.Sort((a, b) => a.distance.CompareTo(b.distance));
    }

    private static (int, int) Cell(float x, float z) => ((int)MathF.Floor(x / GridSize), (int)MathF.Floor(z / GridSize));

    private static void Apply(Light light, LightSource source)
    {
        light.transform.localPosition = VectorFrom(source.Position);
        var q = source.Rotation;
        light.transform.localRotation = new Quaternion(q[0], q[1], q[2], q[3]);
        light.type = source.Type == 0 ? (LightType)LightType.Spot : (LightType)LightType.Point;
        light.color = ColorFrom(source.Color);
        light.intensity = source.Intensity;
        light.range = source.Range;
        if (source.Type == 0) light.spotAngle = source.SpotAngle;
        light.cullingMask = unchecked((int)source.CullingMask) | 1;
        light.shadows = (LightShadows)LightShadows.None;
    }

    private static void Validate(LightSource item)
    {
        if (!Finite(item.Position, 3) || !Finite(item.Rotation, 4) || !Finite(item.Color, 4) ||
            !float.IsFinite(item.Intensity) || item.Intensity is < 0 or > 64 ||
            !float.IsFinite(item.Range) || item.Range is <= 0 or > 450 ||
            item.Type is not (0 or 2) || !float.IsFinite(item.SpotAngle) || item.SpotAngle is < 1 or > 179)
            throw new InvalidDataException($"Invalid original light {item.Name}.");
    }

    private static bool Finite(float[] values, int size) => values?.Length == size && Array.TrueForAll(values, float.IsFinite);
    private static Vector3 VectorFrom(float[] a) => new(a[0], a[1], a[2]);
    private static Color ColorFrom(float[] a) => new(a[0], a[1], a[2], a[3]);
}
