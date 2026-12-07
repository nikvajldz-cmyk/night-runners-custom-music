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
    public string OriginalPixelBytesSha256 { get; set; } = "";
}

internal static class KotoSurfaceMaterials
{
    internal static Dictionary<string, Material> Load(string cache, SourceTexture[] sources, SourceSurface[] surfaces,
        List<UnityEngine.Object> ownership, Func<string, SourceTexture, Texture2D> acquireTexture = null)
    {
        var result = new Dictionary<string, Material>(StringComparer.Ordinal);
        if (surfaces.Length == 0) return result;

        var shader = FindShader();
        var textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        foreach (var item in sources)
        {
            var texture = acquireTexture == null ? LoadTexture(cache, item) : acquireTexture(cache, item);
            if (acquireTexture == null) ownership.Add(texture);
            textures.Add(item.Id, texture);
        }

        foreach (var item in surfaces)
        {
            var material = CreateMaterial(shader, item, textures);
            ownership.Add(material);
            result.Add(item.Id, material);
        }
        KotoGeometryProbe.Trace.LogInfo($"KOTO GEOMETRY applied {result.Count} material bindings and {textures.Count} original textures through {shader.name}.");
        return result;
    }

    internal static Shader FindShader()
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        return shader != null ? shader : throw new InvalidOperationException("An active URP Lit shader is required for original Koto materials.");
    }

    internal static Material CreateMaterial(Shader shader, SourceSurface item, Dictionary<string, Texture2D> textures)
    {
        var material = new Material(shader) { name = item.Name };
        try
        {
            material.color = ColorValue(item.BaseColor, Color.white);
            if (!string.IsNullOrEmpty(item.BaseTextureId)) material.mainTexture = textures[item.BaseTextureId];
            if (item.TextureScale?.Length == 2) material.mainTextureScale = new Vector2(item.TextureScale[0], item.TextureScale[1]);
            if (item.TextureOffset?.Length == 2) material.mainTextureOffset = new Vector2(item.TextureOffset[0], item.TextureOffset[1]);

            var emission = ColorValue(item.EmissionColor, Color.black);
            if (Math.Max(emission.r, Math.Max(emission.g, emission.b)) > 0f || !string.IsNullOrEmpty(item.EmissionTextureId))
            {
                material.SetColor(Property("_EmissionColor"), emission);
                if (!string.IsNullOrEmpty(item.EmissionTextureId)) material.SetTexture(Property("_EmissionMap"), textures[item.EmissionTextureId]);
                Enable(material, "_EMISSION");
            }
            if (item.SurfaceMode is >= 2f || item.RenderQueue is >= 3000)
            {
                material.SetFloat(Property("_Surface"), 1f);
                material.SetFloat(Property("_SrcBlend"), 5f);
                material.SetFloat(Property("_DstBlend"), 10f);
                material.SetFloat(Property("_ZWrite"), 0f);
                material.renderQueue = 3000;
                Enable(material, "_SURFACE_TYPE_TRANSPARENT");
            }
            else if (item.SurfaceMode is 1f || item.RenderQueue is >= 2450)
            {
                material.SetFloat(Property("_AlphaClip"), 1f);
                material.SetFloat(Property("_Cutoff"), item.Cutoff ?? 0.5f);
                material.renderQueue = 2450;
                Enable(material, "_ALPHATEST_ON");
            }
            return material;
        }
        catch
        {
            UnityEngine.Object.Destroy(material);
            throw;
        }
    }

    internal static Texture2D LoadTexture(string cache, SourceTexture source)
    {
        var image = File.ReadAllBytes(TexturePath(cache, source));
        var texture = new Texture2D(2, 2, (TextureFormat)TextureFormat.RGBA32, true, false) { name = source.Name };
        if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(image), true))
            throw new InvalidDataException($"Unity could not decode original texture cache entry {source.Id}.");
        if (texture.width != source.Width || texture.height != source.Height)
            throw new InvalidDataException($"Original texture dimensions changed for {source.Id}.");
        return texture;
    }

    internal static string TexturePath(string cache, SourceTexture source)
    {
        var file = source.PngFile;
        if (string.IsNullOrWhiteSpace(file) || Path.GetFileName(file) != file || file is "." or ".." ||
            source.Width is <= 0 or > 8192 || source.Height is <= 0 or > 8192)
            throw new InvalidDataException($"Invalid original texture cache entry {source.Id}.");
        var filePath = Path.Combine(cache, file);
        if (new FileInfo(filePath).Length > 96L * 1024L * 1024L)
            throw new InvalidDataException($"Original texture exceeded the probe size limit {source.Id}.");
        return filePath;
    }

    internal static unsafe Texture2D UploadTexture(SourceTexture source, byte[] pixels)
    {
        var texture = new Texture2D(source.Width, source.Height, (TextureFormat)TextureFormat.RGBA32, true, false) { name = source.Name };
        try
        {
            fixed (byte* data = pixels)
            {
                if (!Texture2D.SetPixelDataImpl_Injected(texture.m_CachedPtr, (IntPtr)data, 0, 1, pixels.Length, 0))
                    throw new InvalidDataException($"Unity rejected the decoded pixels for {source.Id}.");
            }
            texture.Apply(true, true);
            return texture;
        }
        catch
        {
            UnityEngine.Object.Destroy(texture);
            throw;
        }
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
