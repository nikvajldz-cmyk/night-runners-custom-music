using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace NR.CustomMusic;

public sealed class CustomMusicBehaviour : MonoBehaviour
{
    private static readonly Dictionary<string, AudioType> SupportedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp3"] = (AudioType)AudioType.MPEG,
        [".ogg"] = (AudioType)AudioType.OGGVORBIS,
        [".wav"] = (AudioType)AudioType.WAV,
    };

    private readonly GameBridge bridge_ = new();
    private readonly HashSet<PlaylistName> sharedPlaylists_ = new();
    private IReadOnlyList<CustomTrack> catalog_ = Array.Empty<CustomTrack>();
    private Task<(List<CustomTrack> Tracks, List<string> Warnings)> scan_;
    private LocalAudioProvider provider_;
    private float nextSync_;

    public CustomMusicBehaviour(IntPtr ptr) : base(ptr) { }

    public void Init(string folder)
    {
        foreach (var name in Plugin.Playlists.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<PlaylistName>(name, true, out var playlist)
                && string.Equals(name, playlist.ToString(), StringComparison.OrdinalIgnoreCase))
                sharedPlaylists_.Add(playlist);
            else
                Plugin.Logger.LogWarning($"Unknown playlist '{name}', check config.");
        }

        scan_ = Task.Run(() => Scan(folder));
    }

    private void Update()
    {
        if (scan_?.IsCompleted == true)
        {
            try
            {
                var result = scan_.GetAwaiter().GetResult();
                catalog_ = result.Tracks;
                foreach (var warning in result.Warnings)
                    Plugin.Logger.LogWarning(warning);
                Plugin.Logger.LogInfo($"Indexed {catalog_.Count} track(s). Audio loads on demand.");
                if (catalog_.Count > 0)
                {
                    ClassInjector.RegisterTypeInIl2Cpp<LocalAudioProvider>();
                    provider_ = new LocalAudioProvider();
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Music scan failed: {e}");
            }
            finally
            {
                scan_ = null;
                nextSync_ = 0f;
            }
        }

        try
        {
            if (provider_ != null)
            {
                provider_.Pump();
                while (provider_.TryTakeFailed(out var failed))
                    bridge_.Exclude(failed, sharedPlaylists_);
            }

            if (Time.unscaledTime < nextSync_ || (provider_ == null && !Plugin.DisableOriginalMusic.Value))
                return;

            if (bridge_.Sync(catalog_, sharedPlaylists_, provider_))
                nextSync_ = Time.unscaledTime + 1f;
        }
        catch (Exception e)
        {
            if (Time.unscaledTime >= nextSync_)
                Plugin.Logger.LogError($"Sync failed: {e}");
            nextSync_ = Time.unscaledTime + 10f;
        }
    }

    private void OnDestroy() => provider_?.Shutdown();

    private static (List<CustomTrack> Tracks, List<string> Warnings) Scan(string folder)
    {
        var tracks = new List<CustomTrack>();
        var warnings = new List<string>();
        ScanFolder(folder, null, tracks, warnings);
        foreach (var playlist in Enum.GetValues<PlaylistName>())
            ScanFolder(Path.Combine(folder, playlist.ToString()), playlist, tracks, warnings);

        if (tracks.Count == 0)
            warnings.Add($"Put .mp3/.ogg/.wav files into {folder} or its playlist folders.");
        return (tracks, warnings);
    }

    private static void ScanFolder(string folder, PlaylistName? playlist, List<CustomTrack> tracks, List<string> warnings)
    {
        try
        {
            var files = Directory.CreateDirectory(folder).EnumerateFiles()
                .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase);

            foreach (var file in files)
            {
                if (!SupportedTypes.TryGetValue(file.Extension, out var type))
                    continue;
                if (file.Length == 0)
                {
                    warnings.Add($"Ignoring empty file '{file.Name}'.");
                    continue;
                }

                string relativeName = playlist.HasValue ? $"{playlist}/{file.Name}" : file.Name;
                byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes("nr.custommusic/" + relativeName));
                tracks.Add(new CustomTrack(file.FullName, Path.GetFileNameWithoutExtension(file.Name),
                    GameBridge.FirstCustomId + tracks.Count, Convert.ToHexString(hash).ToLowerInvariant(), playlist, type));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"Couldn't read music folder '{folder}': {e.Message}");
        }
    }
}

internal sealed class CustomTrack
{
    public readonly string FilePath;
    public readonly string Title;
    public readonly int Id;
    public readonly string Guid;
    public readonly PlaylistName? Playlist;
    public readonly AudioType Type;

    public CustomTrack(string filePath, string title, int id, string guid, PlaylistName? playlist, AudioType type)
    {
        FilePath = filePath;
        Title = title;
        Id = id;
        Guid = guid;
        Playlist = playlist;
        Type = type;
    }
}
