using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using PlanetJem.Audio;
using PlanetJem.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace NR.CustomMusic;

internal sealed class GameBridge
{
    public const int FirstCustomId = 100000;
    private const int TracksPerFrame = 16;
    private const string SilentOriginalGuid = "8be55c97640d42fcb877cde924660404";

    private readonly Dictionary<PlaylistName, List<MusicTrack>> replacedOriginals_ = new();
    private readonly HashSet<int> excluded_ = new();
    private MusicLibrary library_;
    private AudioClip silentOriginalClip_;
    private bool mutedLibrary_;
    private bool retryingPublish_;
    private int published_;

    public bool Sync(
        IReadOnlyList<CustomTrack> catalog, HashSet<PlaylistName> sharedPlaylists, LocalAudioProvider provider)
    {
        if (!FindLibrary())
            return false;

        if (Plugin.DisableOriginalMusic.Value)
            MuteOriginalSoundtrack();

        if (published_ >= catalog.Count)
            return true;
        if (!provider.Initialize())
            return false;

        int stop = Math.Min(published_ + TracksPerFrame, catalog.Count);
        while (published_ < stop)
        {
            var track = catalog[published_];
            try
            {
                if (!excluded_.Contains(track.Id))
                    Publish(track, sharedPlaylists, provider);
            }
            catch
            {
                retryingPublish_ = true;
                throw;
            }
            retryingPublish_ = false;
            published_++;
        }

        if (published_ < catalog.Count)
            return false;

        Plugin.Logger.LogInfo($"Published {published_ - excluded_.Count} track(s) for on-demand playback.");
        return true;
    }

    public void Exclude(CustomTrack track, HashSet<PlaylistName> sharedPlaylists)
    {
        if (!excluded_.Add(track.Id) || library_ == null)
            return;

        var allTracks = library_.AllTracks;
        for (int i = allTracks.Count - 1; i >= 0; i--)
            if ((int)allTracks[i].TrackId == track.Id)
                allTracks.RemoveAt(i);

        library_.musicAssets_?.Remove((TrackId)track.Id);
        foreach (var name in PlaylistsFor(track, sharedPlaylists))
        {
            var tracks = GetPlaylist(library_, name)?.Tracks;
            if (tracks == null)
                continue;

            for (int i = tracks.Count - 1; i >= 0; i--)
                if ((int)tracks[i].TrackId == track.Id)
                    tracks.RemoveAt(i);

            if (tracks.Count == 0 && replacedOriginals_.Remove(name, out var originals))
                foreach (var original in originals)
                    tracks.Add(original);
        }
    }

    private bool FindLibrary()
    {
        if (library_ is not null && !library_.WasCollected && library_ != null)
            return true;

        library_ = null;
        var found = Resources.FindObjectsOfTypeAll(Il2CppType.Of<MusicLibrary>());
        if (found.Length == 0)
            return false;

        library_ = found[0].Cast<MusicLibrary>();
        replacedOriginals_.Clear();
        mutedLibrary_ = false;
        retryingPublish_ = false;
        published_ = 0;
        Plugin.Logger.LogInfo($"MusicLibrary found: '{library_.name}', {library_.AllTracks?.Count ?? 0} tracks");
        return true;
    }

    private void Publish(CustomTrack track, HashSet<PlaylistName> sharedPlaylists, LocalAudioProvider provider)
    {
        provider.Publish(track);
        var id = (TrackId)track.Id;
        var all = library_.AllTracks;
        MusicTrackEntry entry = null;
        if (retryingPublish_)
            for (int i = 0; i < all.Count; i++)
                if (all[i].TrackId == id)
                {
                    entry = all[i];
                    break;
                }

        if (entry == null)
        {
            entry = new MusicTrackEntry
            {
                TrackName = track.Title,
                TrackId = id,
                Clip = new AssetReferenceAudioClip(track.Guid),
            };
            all.Add(entry);
        }
        var lookup = library_.musicAssets_;
        if (lookup != null)
            lookup[entry.TrackId] = entry;

        foreach (var name in PlaylistsFor(track, sharedPlaylists))
        {
            var tracks = GetPlaylist(library_, name)?.Tracks;
            if (tracks == null)
                continue;
            if (retryingPublish_ && HasTrack(tracks, id))
                continue;

            if (Plugin.ReplaceOriginal.Value && !Plugin.DisableOriginalMusic.Value && !replacedOriginals_.ContainsKey(name))
            {
                var originals = new List<MusicTrack>();
                for (int i = 0; i < tracks.Count; i++)
                    if ((int)tracks[i].TrackId < FirstCustomId)
                        originals.Add(tracks[i]);
                replacedOriginals_.Add(name, originals);
                RemoveOriginalTracks(tracks, name);
            }

            tracks.Add(new MusicTrack { TrackId = entry.TrackId, Weight = Plugin.Weight.Value });
            if (Plugin.Verbose.Value)
                Plugin.Logger.LogInfo($"Playlist {name} added '{track.Title}' ({track.Guid})");
        }
    }

    private static bool HasTrack(Il2CppSystem.Collections.Generic.List<MusicTrack> tracks, TrackId id)
    {
        for (int i = 0; i < tracks.Count; i++)
            if (tracks[i].TrackId == id)
                return true;
        return false;
    }

    private void MuteOriginalSoundtrack()
    {
        var cache = ResourceProvider.assets_;
        if (cache == null)
            return;

        if (silentOriginalClip_ == null)
        {
            silentOriginalClip_ = AudioClip.Create("NR.CustomMusic Silence", 44100, 1, 44100, false);
            silentOriginalClip_.hideFlags = (HideFlags)HideFlags.DontUnloadUnusedAsset;
        }
        if (!cache.ContainsKey(SilentOriginalGuid))
        {
            var operation = Addressables.ResourceManager.CreateCompletedOperation<AudioClip>(silentOriginalClip_, string.Empty);
            AsyncOperationHandle handle = operation;
            cache.Add(SilentOriginalGuid, new ResourceProvider.AssetEntry(handle) { RefCount = 1 });
        }

        if (mutedLibrary_)
            return;

        var all = library_.AllTracks;
        if (all == null || all.Count == 0)
            return;

        // Прямой запрос TrackId, например в фоторежиме, обходит плейлист.
        var lookup = library_.musicAssets_;
        for (int i = 0; i < all.Count; i++)
        {
            var entry = all[i];
            if ((int)entry.TrackId >= FirstCustomId || entry.Clip == null)
                continue;

            entry.Clip = new AssetReferenceAudioClip(SilentOriginalGuid);
            if (lookup != null && lookup.ContainsKey(entry.TrackId))
                lookup[entry.TrackId] = entry;
        }

        foreach (var name in Enum.GetValues<PlaylistName>())
            if (GetPlaylist(library_, name)?.Tracks is { } tracks)
                RemoveOriginalTracks(tracks, name);

        mutedLibrary_ = true;
    }

    private static void RemoveOriginalTracks(Il2CppSystem.Collections.Generic.List<MusicTrack> tracks, PlaylistName name)
    {
        int originalCount = tracks.Count;
        for (int i = originalCount - 1; i >= 0; i--)
            if ((int)tracks[i].TrackId < FirstCustomId)
                tracks.RemoveAt(i);

        int removed = originalCount - tracks.Count;
        if (removed > 0 && (Plugin.DisableOriginalMusic.Value || Plugin.Verbose.Value))
            Plugin.Logger.LogInfo($"Playlist {name}: removed {removed} original track(s).");
    }

    private static IEnumerable<PlaylistName> PlaylistsFor(CustomTrack track, HashSet<PlaylistName> sharedPlaylists)
    {
        if (track.Playlist is { } playlist)
            return new[] { playlist };
        return sharedPlaylists;
    }

    private static MusicPlaylist GetPlaylist(MusicLibrary library, PlaylistName name) => name switch
    {
        PlaylistName.Loading => library.Loading,
        PlaylistName.Garage => library.Garage,
        PlaylistName.Meetspot => library.Meetspot,
        PlaylistName.Cruise => library.Cruise,
        PlaylistName.Race => library.Race,
        PlaylistName.RaceWin => library.RaceWin,
        PlaylistName.RaceLoss => library.RaceLoss,
        PlaylistName.MainMenu => library.MainMenu,
        _ => null,
    };
}

internal enum PlaylistName
{
    Cruise,
    Meetspot,
    Garage,
    Race,
    RaceWin,
    RaceLoss,
    MainMenu,
    Loading,
}
