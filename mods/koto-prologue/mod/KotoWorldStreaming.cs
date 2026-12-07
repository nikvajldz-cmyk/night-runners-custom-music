#if KOTO_RUNTIME
using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.Attributes;
using NR.Koto;
using UnityEngine;

public sealed partial class KotoGeometryBehaviour
{
    private const string StartSector = "C1_AREA_2,3";
    private const int InactiveSectorBudget = 2;

    private sealed class ResidentSector
    {
        internal GameObject Root;
        internal List<UnityEngine.Object> Owned;
        internal int UseOrder;
    }

    private readonly Dictionary<string, ResidentSector> residents = new(StringComparer.Ordinal);
    private readonly HashSet<string> missing = new(StringComparer.Ordinal);
    private readonly HashSet<string> pinned = new(StringComparer.Ordinal);
    private KotoSectorIndex sectorIndex;
    private string sectorCache;
    private string initialManifest;
    private GameObject mountedWorld;
    private string currentSector;
    private float nextSectorUpdate;
    private int useOrder;
    internal static KotoGeometryBehaviour Current { get; private set; }
    internal Transform MapFrame => mountedWorld == null ? null : mountedWorld.transform;

    private void ConfigureGameImport()
    {
        try
        {
            if (Application.version != "TOUGE_3.3.8" && Application.version != "3.3.8")
                throw new InvalidOperationException($"Koto World expects Private Alpha 3.3.8, found {Application.version}.");
            var indexFile = Path.Combine(KotoGeometryProbe.ContentPath, "koto-sector-index.json");
            sectorCache = Path.Combine(KotoGeometryProbe.ContentPath, "sector-caches");
            sectorIndex = KotoSectorIndex.Open(indexFile);
            if (!sectorIndex.TryGetCacheManifestPath(sectorCache, StartSector, out initialManifest))
                throw new InvalidDataException("The original South Kiba cache is missing.");
            pendingManifest = initialManifest;
            Current = this;
        }
        catch (Exception error)
        {
            KotoGeometryProbe.Trace.LogError(error.Message);
            enabled = false;
        }
    }

    [HideFromIl2Cpp]
    private void StoreInitialSector(GameObject world, GameObject seed, List<UnityEngine.Object> owned, string id)
    {
        if (id != StartSector) throw new InvalidDataException($"The spawn sector is '{id}', expected '{StartSector}'.");
        mountedWorld = world;
        residents.Add(id, new ResidentSector { Root = seed, Owned = owned, UseOrder = ++useOrder });
    }

    private void FinishInitialSector(Vector3 spawn)
    {
        UpdateSectorSet(spawn);
        mountedWorld.SetActive(false);
    }

    private void UpdateMountedWorld()
    {
        if (mountedWorld == null)
        {
            if (residents.Count == 0) return;
            DropAllSectors();
            pendingManifest = initialManifest;
            return;
        }

        var now = Time.realtimeSinceStartup;
        if (now < nextSectorUpdate || !PrologueSwitch.TryGetProloguePlayerPosition(out var position)) return;
        nextSectorUpdate = now + 0.3f;
        UpdateSectorSet(position);
    }

    private void UpdateSectorSet(Vector3 position)
    {
        var next = sectorIndex.Find(position.x, position.y, position.z, currentSector);
        if (next == null || next == currentSector) return;

        var wanted = new HashSet<string>(sectorIndex.GetNeighbors(next), StringComparer.Ordinal) { next };
        wanted.UnionWith(pinned);
        if (!NeedSector(next)) return;
        foreach (var id in wanted)
            if (id != next) NeedSector(id);

        currentSector = next;
        foreach (var pair in residents)
        {
            var active = wanted.Contains(pair.Key);
            if (pair.Value.Root.activeSelf != active) pair.Value.Root.SetActive(active);
            if (active) pair.Value.UseOrder = ++useOrder;
        }
        TrimSectors(wanted);
        Physics.SyncTransforms();
        KotoGeometryProbe.Trace.LogInfo($"KOTO WORLD active sector {next}; resident sectors={residents.Count}.");
    }

    [HideFromIl2Cpp]
    internal bool PinSectors(IEnumerable<string> ids)
    {
        var staged = new List<string>();
        foreach (var id in ids)
        {
            if (!NeedSector(id)) return false;
            staged.Add(id);
        }

        foreach (var id in staged)
        {
            pinned.Add(id);
            residents[id].Root.SetActive(true);
        }
        Physics.SyncTransforms();
        return true;
    }

    internal void ReleasePins()
    {
        pinned.Clear();
        currentSector = null;
    }

    private bool NeedSector(string id)
    {
        if (residents.ContainsKey(id)) return true;
        if (missing.Contains(id)) return false;

        var owned = new List<UnityEngine.Object>();
        try
        {
            if (!sectorIndex.TryGetCacheManifestPath(sectorCache, id, out var manifestPath))
                throw new FileNotFoundException($"Local original sector cache '{id}' is missing.");
            var manifest = ReadManifest(manifestPath);
            int meshes = 0, renderers = 0, materials = 0;
            var root = MountSector(mountedWorld.transform, manifestPath, manifest,
                new List<(Collider Collider, LoadedMesh Source)>(), owned, ref meshes, ref renderers, ref materials);
            residents.Add(id, new ResidentSector { Root = root, Owned = owned, UseOrder = ++useOrder });
            return true;
        }
        catch (Exception error)
        {
            DestroyOwned(owned);
            missing.Add(id);
            KotoGeometryProbe.Trace.LogError($"Unable to mount original sector '{id}'. {error.Message}");
            return false;
        }
    }

    [HideFromIl2Cpp]
    private void TrimSectors(HashSet<string> wanted)
    {
        var keep = Math.Max(wanted.Count + InactiveSectorBudget, 5);
        while (residents.Count > keep)
        {
            string oldest = null;
            foreach (var pair in residents)
            {
                if (pair.Key == StartSector || wanted.Contains(pair.Key)) continue;
                if (oldest == null || pair.Value.UseOrder < residents[oldest].UseOrder) oldest = pair.Key;
            }
            if (oldest == null) break;
            DestroyOwned(residents[oldest].Owned);
            residents.Remove(oldest);
        }
    }

    private void DropAllSectors()
    {
        foreach (var sector in residents.Values) DestroyOwned(sector.Owned);
        residents.Clear();
        pinned.Clear();
        currentSector = null;
    }

    private static void DestroyOwned(List<UnityEngine.Object> owned)
    {
        for (int i = owned.Count - 1; i >= 0; i--)
            if (owned[i] != null) UnityEngine.Object.Destroy(owned[i]);
    }
}
#endif
