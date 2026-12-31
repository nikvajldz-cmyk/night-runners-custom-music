using System;
using System.Collections.Generic;
using HarmonyLib;
using PlanetJem.Audio;
using PlaylistTracks = Il2CppSystem.Collections.Generic.List<PlanetJem.Audio.MusicTrack>;

namespace NR.CustomMusic;

[HarmonyPatch]
internal static class PlaybackShuffle
{
    private static readonly Dictionary<IntPtr, Dictionary<IntPtr, Round>> Players = new();

    [HarmonyPrefix]
    [HarmonyPatch(typeof(MusicPlayer), nameof(MusicPlayer.SelectTrack))]
    private static bool Select(MusicPlayer __instance, MusicPlaylist playlist, ref MusicPlayer.TrackSelection __result)
    {
        var tracks = playlist?.Tracks;
        if (tracks == null || tracks.Count == 0)
            return true;

        var round = ForPlaylist(__instance, playlist);
        round.Sync(tracks);
        if (!round.HasCustomTracks)
            return true;

        var nowPlaying = ObserveCurrent(__instance, playlist, round);
        int index = round.SelectIndex(nowPlaying);
        __result = new MusicPlayer.TrackSelection { Track = tracks[index], Index = index };
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(MusicPlayer), nameof(MusicPlayer.ConsumePreloadedOrSelect))]
    private static void ValidatePreload(MusicPlayer __instance, MusicPlaylist playlist)
    {
        var preloaded = __instance.preloadedTrack_;
        if (preloaded == null || playlist?.Tracks is not { } tracks)
            return;

        var round = ForPlaylist(__instance, playlist);
        round.Sync(tracks);
        if (!round.HasCustomTracks)
            return;

        var nowPlaying = ObserveCurrent(__instance, playlist, round);
        if (!round.CanUsePreload(preloaded.TrackId, __instance.preloadedIndex_, nowPlaying))
            __instance.InvalidatePreload();
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(MusicPlayer), nameof(MusicPlayer.OnDestroy))]
    private static void ForgetPlayer(MusicPlayer __instance) => Players.Remove(__instance.Pointer);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(MusicPlayer), nameof(MusicPlayer.SetLibrary))]
    private static void ChangeLibrary(MusicPlayer __instance, MusicLibrary __0)
    {
        if (__instance.library_?.Pointer != __0?.Pointer)
            ForgetPlayer(__instance);
    }

    private static Round ForPlaylist(MusicPlayer player, MusicPlaylist playlist)
    {
        if (!Players.TryGetValue(player.Pointer, out var rounds))
            Players.Add(player.Pointer, rounds = new Dictionary<IntPtr, Round>());
        if (!rounds.TryGetValue(playlist.Pointer, out var round))
            rounds.Add(playlist.Pointer, round = new Round());
        return round;
    }

    private static TrackId? ObserveCurrent(MusicPlayer player, MusicPlaylist playlist, Round round)
    {
        var nowPlaying = player.NowPlaying?.TrackId;
        if (nowPlaying is { } id && player.State != MusicPlayerState.Off
            && player.library_?.GetPlaylist(player.State)?.Pointer == playlist.Pointer)
            round.Observe(id, player.CurrentTrackIndex);
        return nowPlaying;
    }

    private sealed class Round
    {
        private readonly Dictionary<TrackId, int> indices_ = new();
        private readonly HashSet<TrackId> played_ = new();
        private readonly List<TrackId> remaining_ = new();
        private IntPtr tracksPointer_;
        private int version_;
        private TrackId? lastPlayed_;

        internal bool HasCustomTracks { get; private set; }

        internal void Sync(PlaylistTracks tracks)
        {
            if (tracksPointer_ == tracks.Pointer && version_ == tracks._version)
                return;

            tracksPointer_ = tracks.Pointer;
            version_ = tracks._version;
            indices_.Clear();
            remaining_.Clear();
            HasCustomTracks = false;
            int count = tracks.Count;
            for (int i = 0; i < count; i++)
            {
                var track = tracks[i];
                if (track == null || !indices_.TryAdd(track.TrackId, i))
                    continue;
                if ((int)track.TrackId >= GameBridge.FirstCustomId)
                    HasCustomTracks = true;
                if (!played_.Contains(track.TrackId))
                    remaining_.Add(track.TrackId);
            }
            played_.RemoveWhere(id => !indices_.ContainsKey(id));
        }

        internal int SelectIndex(TrackId? nowPlaying)
        {
            if (remaining_.Count == 0)
            {
                played_.Clear();
                remaining_.AddRange(indices_.Keys);
            }

            var last = nowPlaying ?? lastPlayed_;
            int exclude = remaining_.Count > 1 && last.HasValue ? remaining_.IndexOf(last.Value) : -1;
            int pick = Random.Shared.Next(remaining_.Count - (exclude >= 0 ? 1 : 0));
            if (exclude >= 0 && pick >= exclude)
                pick++;
            return indices_[remaining_[pick]];
        }

        internal bool CanUsePreload(TrackId id, int index, TrackId? nowPlaying)
            => indices_.TryGetValue(id, out int currentIndex) && index == currentIndex
                && remaining_.Contains(id) && (remaining_.Count == 1 || id != nowPlaying);

        internal void Observe(TrackId id, int index)
        {
            // The game can discard a preload. Count it when the track is actually current.
            if (lastPlayed_ == id || !indices_.TryGetValue(id, out int currentIndex) || index != currentIndex)
                return;

            played_.Add(id);
            remaining_.Remove(id);
            lastPlayed_ = id;
        }
    }
}
