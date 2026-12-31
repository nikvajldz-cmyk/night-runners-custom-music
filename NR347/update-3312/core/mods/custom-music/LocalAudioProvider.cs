using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.Networking;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityObject = UnityEngine.Object;

namespace NR.CustomMusic;

public sealed class LocalAudioProvider : ResourceProviderBase
{
    private const string Id = "NR.CustomMusic.LocalAudio";
    private const int MaxConcurrentRequests = 2;

    private readonly Dictionary<string, CustomTrack> tracks_ = new(StringComparer.Ordinal);
    private readonly Queue<(ProvideHandle Handle, CustomTrack Track)> waiting_ = new();
    private readonly List<(ProvideHandle Handle, CustomTrack Track, UnityWebRequest Request)> active_ = new(MaxConcurrentRequests);
    private readonly Queue<CustomTrack> failed_ = new();
    private ResourceLocationMap locations_;
    private IResourceProvider nativeProvider_;

    public LocalAudioProvider(IntPtr pointer) : base(pointer) { }

    internal LocalAudioProvider() : base(ClassInjector.DerivedConstructorPointer<LocalAudioProvider>())
    {
        ClassInjector.DerivedConstructorBody(this);
        m_ProviderId = Id;
    }

    [HideFromIl2Cpp]
    internal bool Initialize()
    {
        if (locations_ != null)
            return true;
        var addressables = Addressables.Instance;
        if (addressables == null || !addressables.hasStartedInitialization || addressables.ShouldChainRequest)
            return false;

        var providers = Addressables.ResourceManager.m_ResourceProviders;
        var provider = new IResourceProvider(Pointer);
        var locations = new ResourceLocationMap(Id, 32);
        providers.Add(provider);
        try
        {
            Addressables.AddResourceLocator(new IResourceLocator(locations.Pointer), null, null);
        }
        catch
        {
            providers.Remove(provider);
            throw;
        }
        locations_ = locations;
        nativeProvider_ = provider;
        if (Plugin.Verbose.Value)
            Plugin.Logger.LogInfo($"Local audio provider registered as '{nativeProvider_.ProviderId}'.");
        return true;
    }

    [HideFromIl2Cpp]
    internal void Publish(CustomTrack track)
    {
        if (tracks_.ContainsKey(track.Guid))
            return;

        var audioType = Il2CppType.Of<AudioClip>();
        var location = new ResourceLocationBase(track.Guid, new Uri(track.FilePath).AbsoluteUri,
            nativeProvider_.ProviderId, audioType, Array.Empty<IResourceLocation>());
        var nativeLocation = new IResourceLocation(location.Pointer);
        // Зарегистрировать тип у ResourceManager до первого нативного запроса игры.
        if (tracks_.Count == 0
            && Addressables.ResourceManager.GetResourceProvider(audioType, nativeLocation)?.Pointer != nativeProvider_.Pointer)
            throw new InvalidOperationException("The game did not register the custom audio provider.");

        locations_.Add((Il2CppSystem.String)track.Guid, nativeLocation);
        tracks_.Add(track.Guid, track);
    }

    public override Il2CppSystem.Type GetDefaultType(IResourceLocation location) => Il2CppType.Of<AudioClip>();

    public override bool CanProvide(Il2CppSystem.Type type, IResourceLocation location) => location.ProviderId == Id;

    public override void Provide(ProvideHandle handle)
    {
        if (tracks_.TryGetValue(handle.Location.PrimaryKey, out var track))
            waiting_.Enqueue((handle, track));
        else
            handle.Complete<AudioClip>(null, false, new Il2CppSystem.Exception("Unknown custom track."));
    }

    public override void Release(IResourceLocation location, Il2CppSystem.Object asset)
    {
        if (asset?.TryCast<AudioClip>() is { } clip && clip != null)
        {
            if (Plugin.Verbose.Value)
                Plugin.Logger.LogInfo($"Released '{clip.name}'");
            UnityObject.Destroy(clip);
        }
    }

    [HideFromIl2Cpp]
    internal void Pump()
    {
        for (int i = active_.Count - 1; i >= 0; i--)
        {
            var load = active_[i];
            if (!load.Request.isDone && load.Handle.IsValid)
                continue;

            active_.RemoveAt(i);
            try
            {
                if (load.Handle.IsValid)
                    Complete(load.Handle, load.Track, load.Request);
            }
            finally
            {
                load.Request.Dispose();
            }
        }

        while (active_.Count < MaxConcurrentRequests && waiting_.TryDequeue(out var next))
        {
            if (!next.Handle.IsValid)
                continue;

            UnityWebRequest request = null;
            try
            {
                request = UnityWebRequestMultimedia.GetAudioClip(next.Handle.Location.InternalId, next.Track.Type);
                request.timeout = 20;
                request.downloadHandler.Cast<DownloadHandlerAudioClip>().compressed = true;
                request.SendWebRequest();
                active_.Add((next.Handle, next.Track, request));
            }
            catch (Exception e)
            {
                request?.Dispose();
                Fail(next.Handle, next.Track, e.Message);
            }
        }
    }

    [HideFromIl2Cpp]
    internal bool TryTakeFailed(out CustomTrack track) => failed_.TryDequeue(out track);

    [HideFromIl2Cpp]
    internal void Shutdown()
    {
        foreach (var load in active_)
            load.Request.Dispose();
        active_.Clear();
        waiting_.Clear();
    }

    [HideFromIl2Cpp]
    private void Complete(ProvideHandle handle, CustomTrack track, UnityWebRequest request)
    {
        AudioClip clip = null;
        string error = null;
        try
        {
            if (request.result == (UnityWebRequest.Result)UnityWebRequest.Result.Success)
                clip = DownloadHandlerAudioClip.GetContent(request);
            else
                error = request.error;
        }
        catch (Exception e)
        {
            error = e.Message;
        }

        if (clip == null || clip.length <= 0f)
        {
            if (clip != null)
                UnityObject.Destroy(clip);
            Fail(handle, track, error ?? "empty clip");
            return;
        }

        clip.name = track.Title;
        clip.hideFlags = (HideFlags)HideFlags.DontUnloadUnusedAsset;
        Plugin.Logger.LogInfo($"Loaded on demand '{clip.name}' ({clip.length:0}s)");
        handle.Complete(clip, true, null);
    }

    [HideFromIl2Cpp]
    private void Fail(ProvideHandle handle, CustomTrack track, string error)
    {
        Plugin.Logger.LogWarning($"Failed to load '{track.Title}': {error}");
        failed_.Enqueue(track);
        handle.Complete<AudioClip>(null, false, new Il2CppSystem.Exception(error));
    }
}
