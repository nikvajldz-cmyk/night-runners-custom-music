using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Bindings;

internal sealed class SourceSurface
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public float[] BaseColor { get; set; }
    public string BaseTextureId { get; set; }
    public float[] TextureScale { get; set; }
    public float[] TextureOffset { get; set; }
    public float[] EmissionColor { get; set; }
    public string EmissionTextureId { get; set; }
    public float? Cutoff { get; set; }
    public int? RenderQueue { get; set; }
    public float? SurfaceMode { get; set; }
}

internal sealed class SourceTexture
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string PngFile { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
}

internal static class KotoSurfaceMaterials
{
    internal static Dictionary<string, Material> Load(string cache, SourceTexture[] sources, SourceSurface[] surfaces, List<UnityEngine.Object> ownership)
    {
        var result = new Dictionary<string, Material>(StringComparer.Ordinal);
        if (surfaces.Length == 0) return result;

        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new InvalidOperationException("An active URP Lit shader is required for original Koto materials.");
        var textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        foreach (var item in sources)
        {
            var texture = LoadTexture(cache, item);
            ownership.Add(texture);
            textures.Add(item.Id, texture);
        }

        var alphaClip = Property("_AlphaClip");
        var cutoff = Property("_Cutoff");
        var emissionColor = Property("_EmissionColor");
        var emissionMap = Property("_EmissionMap");
        var surface = Property("_Surface");
        var sourceBlend = Property("_SrcBlend");
        var destinationBlend = Property("_DstBlend");
        var writeDepth = Property("_ZWrite");
        foreach (var item in surfaces)
        {
            var material = new Material(shader) { name = item.Name };
            ownership.Add(material);
            material.color = ColorValue(item.BaseColor, Color.white);
            if (!string.IsNullOrEmpty(item.BaseTextureId)) material.mainTexture = textures[item.BaseTextureId];
            if (item.TextureScale?.Length == 2) material.mainTextureScale = new Vector2(item.TextureScale[0], item.TextureScale[1]);
            if (item.TextureOffset?.Length == 2) material.mainTextureOffset = new Vector2(item.TextureOffset[0], item.TextureOffset[1]);

            var emission = ColorValue(item.EmissionColor, Color.black);
            if (Math.Max(emission.r, Math.Max(emission.g, emission.b)) > 0f || !string.IsNullOrEmpty(item.EmissionTextureId))
            {
                material.SetColor(emissionColor, emission);
                if (!string.IsNullOrEmpty(item.EmissionTextureId)) material.SetTexture(emissionMap, textures[item.EmissionTextureId]);
                Enable(material, "_EMISSION");
            }
            if (item.SurfaceMode is >= 2f || item.RenderQueue is >= 3000)
            {
                material.SetFloat(surface, 1f);
                material.SetFloat(sourceBlend, 5f);
                material.SetFloat(destinationBlend, 10f);
                material.SetFloat(writeDepth, 0f);
                material.renderQueue = 3000;
                Enable(material, "_SURFACE_TYPE_TRANSPARENT");
            }
            else if (item.SurfaceMode is 1f || item.RenderQueue is >= 2450)
            {
                material.SetFloat(alphaClip, 1f);
                material.SetFloat(cutoff, item.Cutoff ?? 0.5f);
                material.renderQueue = 2450;
                Enable(material, "_ALPHATEST_ON");
            }
            result.Add(item.Id, material);
        }
        KotoGeometryProbe.Trace.LogInfo($"KOTO GEOMETRY applied {result.Count} material bindings and {textures.Count} original textures through {shader.name}.");
        return result;
    }

    private static Texture2D LoadTexture(string cache, SourceTexture source)
    {
        var file = source.PngFile;
        if (string.IsNullOrWhiteSpace(file) || Path.GetFileName(file) != file || source.Width is <= 0 or > 8192 || source.Height is <= 0 or > 8192)
            throw new InvalidDataException($"Invalid original texture cache entry {source.Id}.");
        var filePath = Path.Combine(cache, file);
        if (new FileInfo(filePath).Length > 96L * 1024L * 1024L)
            throw new InvalidDataException($"Original texture exceeded the probe size limit {source.Id}.");
        var image = File.ReadAllBytes(filePath);
        var texture = new Texture2D(2, 2, (TextureFormat)TextureFormat.RGBA32, true, false) { name = source.Name };
        if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(image), true))
            throw new InvalidDataException($"Unity could not decode original texture cache entry {source.Id}.");
        if (texture.width != source.Width || texture.height != source.Height)
            throw new InvalidDataException($"Original texture dimensions changed for {source.Id}.");
        return texture;
    }

    internal static unsafe int Property(string name)
    {
        fixed (char* chars = name)
        {
            var span = new ManagedSpanWrapper(chars, name.Length);
            return Shader.PropertyToID_Injected(ref span);
        }
    }

    private static unsafe void Enable(Material material, string keyword)
    {
        fixed (char* chars = keyword)
        {
            var span = new ManagedSpanWrapper(chars, keyword.Length);
            Material.EnableKeyword_Injected(material.m_CachedPtr, ref span);
        }
    }

    private static Color ColorValue(float[] values, Color fallback)
    {
        return values?.Length == 4 ? new Color(values[0], values[1], values[2], values[3]) : fallback;
    }
}
