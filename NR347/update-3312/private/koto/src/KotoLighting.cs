using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using BepInEx.Logging;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using PlanetJem.GameCamera;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

internal sealed class KotoLighting
{
    private const float GridSize = 64f;
    private const float VisibleRange = 94f;
    private const float RoadShadowRange = 34f;
    private static readonly string[] SkyFaces = { "_RightTex", "_LeftTex", "_UpTex", "_DownTex", "_FrontTex", "_BackTex" };

    private sealed class Document
    {
        public int SchemaVersion { get; set; }
        public float[] AmbientSky { get; set; }
        public float[] AmbientEquator { get; set; }
        public float[] AmbientGround { get; set; }
        public float AmbientIntensity { get; set; }
        public int AmbientMode { get; set; } = 3;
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
        public int ShadowType { get; set; }
        public float ShadowStrength { get; set; } = 1f;
        public float ShadowBias { get; set; } = .05f;
        public float ShadowNormalBias { get; set; } = .4f;
        public float ShadowNearPlane { get; set; } = .2f;
        internal Vector3 Location;
        internal Quaternion Orientation;
        internal Vector3 Forward;
        internal Color Tint;
        internal float ConeCos;
    }

    private sealed class Slot
    {
        internal Light Light;
        internal LightSource Source;
        internal bool RoadShadow;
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
    private readonly int shadowBudget;
    private readonly float intensityScale;
    private readonly bool keepTougeSky;
    private readonly Dictionary<(int, int), List<LightSource>> grid = new();
    private readonly List<(float score, float distance, LightSource source)> nearby = new();
    private readonly HashSet<LightSource> selected = new();
    private readonly HashSet<LightSource> selectedShadows = new();
    private readonly Dictionary<LightSource, Slot> current = new();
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

    private KotoLighting(string directory, Document source, int budget, bool keepTougeSky, ManualLogSource log,
        float intensityScale, int shadowBudget)
    {
        this.directory = directory;
        this.source = source;
        this.budget = budget;
        this.shadowBudget = shadowBudget;
        this.intensityScale = intensityScale;
        this.keepTougeSky = keepTougeSky;
        this.log = log;
        foreach (var light in source.World)
        {
            Prepare(light);
            var key = Cell(light.Position[0], light.Position[2]);
            if (!grid.TryGetValue(key, out var row)) grid.Add(key, row = new List<LightSource>());
            row.Add(light);
        }
        foreach (var light in source.Garage) Prepare(light);
        foreach (var light in source.Tatsumi) Prepare(light);
    }

    internal static KotoLighting Open(string content, int budget, bool keepTougeSky, ManualLogSource log,
        float intensityScale = 1f, int shadowBudget = 2)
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
        return new KotoLighting(directory, data, Math.Clamp(budget, 4, 48), keepTougeSky, log,
            float.IsFinite(intensityScale) ? Math.Clamp(intensityScale, .25f, 2f) : 1f, Math.Clamp(shadowBudget, 0, 4));
    }

    internal void Tick(Transform frame, Vector3 position, Vector3 velocity = default)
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
        nextUpdate = now + 0.16f;
        if (!keepTougeSky) ApplyEnvironment();
        var local = mapFrame.InverseTransformPoint(position);
        var advance = mapFrame.InverseTransformDirection(velocity);
        advance.y = Mathf.Clamp(advance.y, -8f, 8f);
        var forecast = local + Vector3.ClampMagnitude(advance * .55f, 32f);
        FindNear(local, forecast);
        var count = Math.Min(nearby.Count, budget);
        selected.Clear();
        selectedShadows.Clear();
        for (var i = 0; i < count; i++)
        {
            var candidate = nearby[i];
            selected.Add(candidate.source);
            if (selectedShadows.Count < shadowBudget && candidate.source.Type == 0 &&
                candidate.distance <= RoadShadowRange * RoadShadowRange &&
                (ShineFactor(candidate.source, local) > .15f || ShineFactor(candidate.source, forecast) > .30f))
                selectedShadows.Add(candidate.source);
        }

        foreach (var slot in slots)
        {
            if (slot.Source == null || selected.Contains(slot.Source)) continue;
            current.Remove(slot.Source);
            slot.Light.enabled = false;
            slot.Source = null;
        }
        var free = 0;
        for (var i = 0; i < count; i++)
        {
            var lamp = nearby[i].source;
            if (!current.TryGetValue(lamp, out var slot))
            {
                while (slots[free].Source != null) free++;
                slot = slots[free++];
                Apply(slot.Light, lamp, intensityScale);
                slot.Source = lamp;
                slot.RoadShadow = false;
                current.Add(lamp, slot);
            }
            var shadow = selectedShadows.Contains(lamp);
            if (slot.RoadShadow != shadow)
            {
                ApplyRoadShadow(slot.Light, shadow);
                slot.RoadShadow = shadow;
            }
            if (!slot.Light.enabled) slot.Light.enabled = true;
        }
        if (count > 0 && !reportedLight)
        {
            reportedLight = true;
            log.LogInfo($"KOTO LIGHTING active spots={count}; road shadows={selectedShadows.Count}; nearest={nearby[0].source.Name}; sky={SkyMode}.");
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
            Apply(light, item, 1f);
            ApplyInteriorShadow(light, item);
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
        if (root)
        {
            root.SetActive(false);
            Object.Destroy(root);
        }
        stock = null;
        mapFrame = null;
        root = null;
        skyDome = null;
        slots.Clear();
        current.Clear();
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
        RenderSettings.ambientMode = (AmbientMode)source.AmbientMode;
        RenderSettings.ambientSkyColor = ColorFrom(source.AmbientSky);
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

    private void FindNear(Vector3 position, Vector3 forecast)
    {
        nearby.Clear();
        var low = Cell(Mathf.Min(position.x, forecast.x) - VisibleRange, Mathf.Min(position.z, forecast.z) - VisibleRange);
        var high = Cell(Mathf.Max(position.x, forecast.x) + VisibleRange, Mathf.Max(position.z, forecast.z) + VisibleRange);
        for (var x = low.Item1; x <= high.Item1; x++)
            for (var z = low.Item2; z <= high.Item2; z++)
            {
                if (!grid.TryGetValue((x, z), out var sources)) continue;
                foreach (var item in sources)
                {
                    var distance = (item.Location - position).sqrMagnitude;
                    var leadDistance = (item.Location - forecast).sqrMagnitude;
                    var range = item.Range + 35f;
                    if (Mathf.Min(distance, leadDistance) > range * range) continue;
                    var present = ShineFactor(item, position);
                    var approaching = ShineFactor(item, forecast);
                    var score = Mathf.Min(distance, leadDistance + 225f) - 625f * Mathf.Max(present, approaching * .6f);
                    if (current.ContainsKey(item)) score -= 121f;
                    nearby.Add((score, distance, item));
                }
            }
        nearby.Sort((a, b) => a.score.CompareTo(b.score));
    }

    private static (int, int) Cell(float x, float z) => ((int)MathF.Floor(x / GridSize), (int)MathF.Floor(z / GridSize));

    private static float ShineFactor(LightSource source, Vector3 point)
    {
        var displacement = point - source.Location;
        var distance = displacement.magnitude;
        if (distance >= source.Range || distance < .01f) return 0f;
        var cone = source.Type == 0
            ? Mathf.InverseLerp(source.ConeCos - .06f, 1f, Vector3.Dot(displacement, source.Forward) / distance)
            : 1f;
        return cone * (1f - distance / source.Range);
    }

    private static void Apply(Light light, LightSource source, float scale)
    {
        light.transform.localPosition = source.Location;
        light.transform.localRotation = source.Orientation;
        light.type = source.Type == 0 ? (LightType)LightType.Spot : (LightType)LightType.Point;
        light.color = source.Tint;
        light.intensity = source.Intensity * scale;
        light.range = source.Range;
        if (source.Type == 0) light.spotAngle = source.SpotAngle;
        light.cullingMask = unchecked((int)source.CullingMask) | 1;
        light.shadows = (LightShadows)LightShadows.None;
    }

    private static void ApplyRoadShadow(Light light, bool enabled)
    {
        if (enabled)
        {
            SetShadowTier(light, UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow);
            light.shadowStrength = .55f;
        }
        light.shadows = enabled ? (LightShadows)LightShadows.Hard : (LightShadows)LightShadows.None;
    }

    private static void ApplyInteriorShadow(Light light, LightSource source)
    {
        var mode = source.ShadowType;
        // Earlier local caches lack the original shadow record. Only one known garage lamp used it.
        var knownLegacy = mode == 0 && source.Name == "carSpot_3_light";
        if (knownLegacy) mode = 2;
        if (mode is not (1 or 2)) return;
        SetShadowTier(light, UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierMedium);
        light.shadowStrength = Mathf.Clamp01(source.ShadowStrength);
        light.shadowBias = knownLegacy ? .1f : Mathf.Clamp(source.ShadowBias, 0f, 2f);
        light.shadowNormalBias = knownLegacy ? 0f : Mathf.Clamp(source.ShadowNormalBias, 0f, 3f);
        light.shadowNearPlane = knownLegacy ? .1f : Mathf.Clamp(source.ShadowNearPlane, .01f, light.range * .5f);
        light.shadows = (LightShadows)mode;
    }

    private static void SetShadowTier(Light light, int tier)
    {
        var data = light.GetUniversalAdditionalLightData();
        if (data) data.additionalLightsShadowResolutionTier = tier;
    }

    private static void Prepare(LightSource item)
    {
        if (!Finite(item.Position, 3) || !Finite(item.Rotation, 4) || !Finite(item.Color, 4) ||
            !float.IsFinite(item.Intensity) || item.Intensity is < 0 or > 64 ||
            !float.IsFinite(item.Range) || item.Range is <= 0 or > 450 ||
            item.Type is not (0 or 2) || !float.IsFinite(item.SpotAngle) || item.SpotAngle is < 1 or > 179 ||
            !float.IsFinite(item.ShadowStrength) || !float.IsFinite(item.ShadowBias) ||
            !float.IsFinite(item.ShadowNormalBias) || !float.IsFinite(item.ShadowNearPlane))
            throw new InvalidDataException($"Invalid original light {item.Name}.");
        item.Location = VectorFrom(item.Position);
        var q = item.Rotation;
        item.Orientation = new Quaternion(q[0], q[1], q[2], q[3]);
        item.Forward = item.Orientation * Vector3.forward;
        item.Tint = ColorFrom(item.Color);
        item.ConeCos = Mathf.Cos(item.SpotAngle * .5f * Mathf.Deg2Rad);
    }

    private static bool Finite(float[] values, int size) => values?.Length == size && Array.TrueForAll(values, float.IsFinite);
    private static Vector3 VectorFrom(float[] a) => new(a[0], a[1], a[2]);
    private static Color ColorFrom(float[] a) => new(a[0], a[1], a[2], a[3]);
}
