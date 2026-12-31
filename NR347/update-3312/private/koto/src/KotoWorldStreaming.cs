using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.Attributes;
using NR.Koto;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;
using Object = UnityEngine.Object;

public sealed partial class KotoGeometryBehaviour
{
    private const string StartSector = "C1_AREA_2,3";
    private const int ActiveBudget = 9;
    private const int ResidentBudget = 13;
    private const int WorkerLimit = 2;
    private const float RetainActiveSeconds = 3f;
    private const float RetainInactiveSeconds = 8f;
    private const float MainFrameBudgetMs = 2.3f;
    private const float ArrivalFrameBudgetMs = 8f;
    private static readonly float[] LeadSeconds = { 0.9f, 1.8f, 3.1f, 5f };

    private sealed class ResidentSector
    {
        internal string Id;
        internal GameObject Root;
        internal readonly List<Object> Owned = new();
        internal readonly List<string> TextureKeys = new();
        internal SectorWork Work;
        internal float Touched;
        internal bool WantActive;
        internal bool CollisionReady;
        internal bool VisualReady;
    }

    private readonly Dictionary<string, ResidentSector> residents = new(StringComparer.Ordinal);
    private readonly HashSet<string> missing = new(StringComparer.Ordinal);
    private readonly HashSet<string> pinned = new(StringComparer.Ordinal);
    private readonly List<string> desired = new();
    private readonly HashSet<string> desiredSet = new(StringComparer.Ordinal);
    private readonly List<Task> stoppingWorkers = new();
    private readonly Queue<List<Object>> retired = new();
    private int retiredCursor = -1;
    private KotoSectorIndex sectorIndex;
    private string sectorCache;
    private string initialManifest;
    private GameObject mountedWorld;
    private string currentSector;
    private float nextSectorUpdate;
    private bool streamTrace;
    private bool arrivalPending;
    private bool arrivalReady;
    private int lastPumpFrame = -1;

    internal static KotoGeometryBehaviour Current { get; private set; }
    internal Transform MapFrame => mountedWorld == null ? null : mountedWorld.transform;

    private void ConfigureGameImport()
    {
        try
        {
            if (Application.version != "TOUGE_3.4.7" && Application.version != "3.4.7")
                throw new InvalidOperationException($"Koto World expects Private Alpha 3.4.7, found {Application.version}.");
            var indexFile = Path.Combine(KotoGeometryProbe.ContentPath, "koto-sector-index.json");
            sectorCache = Path.Combine(KotoGeometryProbe.ContentPath, "sector-caches");
            sectorIndex = KotoSectorIndex.Open(indexFile);
            if (!sectorIndex.TryGetCacheManifestPath(sectorCache, StartSector, out initialManifest))
                throw new InvalidDataException("The original South Kiba cache is missing.");
            streamTrace = KotoGeometryProbe.StreamingDiagnostics;
            pendingManifest = initialManifest;
            Current = this;
        }
        catch (IOException error) when (sectorIndex == null &&
            error is FileNotFoundException or DirectoryNotFoundException)
        {
            KotoGeometryProbe.Trace.LogInfo("Koto map cache is absent. Prepare the local Prologue 1.139 content to enable F7.");
            enabled = false;
        }
        catch (Exception error)
        {
            KotoGeometryProbe.Trace.LogError(error.Message);
            enabled = false;
        }
    }

    [HideFromIl2Cpp]
    private void StoreInitialSector(GameObject world, GameObject seed, List<Object> owned, List<string> textures, string id)
    {
        if (id != StartSector) throw new InvalidDataException($"The spawn sector is '{id}', expected '{StartSector}'.");
        mountedWorld = world;
        var resident = new ResidentSector { Id = id, Root = seed, Touched = Time.realtimeSinceStartup,
            WantActive = true, CollisionReady = true, VisualReady = true };
        resident.Owned.AddRange(owned);
        resident.TextureKeys.AddRange(textures);
        residents.Add(id, resident);
    }

    private void FinishInitialSector(Vector3 spawn)
    {
        UpdateSectorSet(spawn, Vector3.zero, true);
        mountedWorld.SetActive(false);
    }

    internal bool TryPrepareArrival(Vector3 originalPosition)
    {
        if (!mountedWorld || !residents.TryGetValue(StartSector, out var seed) || !seed.VisualReady) return false;
        if (!arrivalPending)
        {
            arrivalPending = true;
            arrivalReady = false;
            UpdateSectorSet(originalPosition, Vector3.zero, true);
        }
        if (arrivalReady) return true;
        foreach (var id in desired)
        {
            if (missing.Contains(id)) throw new InvalidDataException($"Required arrival sector '{id}' could not be loaded.");
            if (!residents.TryGetValue(id, out var resident) || !resident.CollisionReady || !resident.Root || !resident.Root.activeSelf)
                return false;
            if (!resident.VisualReady && resident.Work == null)
                throw new InvalidDataException($"Required arrival sector '{id}' could not finish its visible geometry.");
            if (!resident.VisualReady)
                return false;
        }
        Physics.SyncTransforms();
        arrivalReady = true;
        return true;
    }

    private void UpdateMountedWorld()
    {
        PumpRetirement(12);
        if (!mountedWorld)
        {
            if (residents.Count == 0) return;
            DropAllSectors();
            pendingManifest = initialManifest;
            return;
        }

        var now = Time.realtimeSinceStartup;
        var active = PrologueSwitch.TryGetProloguePlayerPosition(out var position);
        if (active)
        {
            arrivalPending = false;
            arrivalReady = false;
            if (now >= nextSectorUpdate)
            {
                var body = GodConstant.Instance?.floatingPoint_drivingScene?.playerCar?.rigid;
                var velocity = body ? mountedWorld.transform.InverseTransformDirection(body.linearVelocity) : Vector3.zero;
                UpdateSectorSet(position, velocity, false);
                nextSectorUpdate = now + .14f;
            }
        }
        else if (!PrologueSwitch.CanMountPrologueGeometry)
        {
            arrivalPending = false;
            arrivalReady = false;
            return;
        }
        PumpStreaming(active ? MainFrameBudgetMs : ArrivalFrameBudgetMs, !active);
    }

    private void UpdateSectorSet(Vector3 position, Vector3 velocity, bool arrival)
    {
        var next = sectorIndex.Find(position.x, position.y, position.z, currentSector);
        if (next == null) return;
        var changed = next != currentSector;
        currentSector = next;
        desired.Clear();
        desiredSet.Clear();
        Want(next);
        foreach (var id in pinned) Want(id, mandatory: true);

        float speedSquared = velocity.x * velocity.x + velocity.z * velocity.z;
        if (!arrival && speedSquared > 81f)
        {
            var speed = Mathf.Sqrt(speedSquared);
            var direction = new Vector3(velocity.x, 0f, velocity.z) / speed;
            var lateral = new Vector3(direction.z, 0f, -direction.x);
            var expectedSlope = Mathf.Clamp(velocity.y, -speed * .18f, speed * .18f);
            foreach (float seconds in LeadSeconds)
            {
                var center = position + direction * Mathf.Min(speed * seconds, 390f) + Vector3.up * (expectedSlope * seconds);
                WantAt(center, next);
                if (seconds >= 1.8f)
                {
                    var spread = Mathf.Clamp(speed * seconds * .19f, 12f, 42f);
                    WantAt(center + lateral * spread, next);
                    WantAt(center - lateral * spread, next);
                }
            }
        }
        // Authored adjacent triggers protect approaches where a straight-line prediction leaves the road.
        foreach (var id in sectorIndex.GetNeighbors(next)) Want(id, mandatory: true);
        var now = Time.realtimeSinceStartup;
        foreach (var pair in residents)
        {
            var resident = pair.Value;
            bool wanted = desiredSet.Contains(pair.Key);
            if (wanted) resident.Touched = now;
            bool keepActive = wanted || resident.CollisionReady && now - resident.Touched < RetainActiveSeconds;
            SetActive(resident, keepActive);
        }

        var expired = FindStale(now, false);
        if (expired != null) Retire(expired);
        if (changed && streamTrace)
            KotoGeometryProbe.Trace.LogInfo($"KOTO STREAM at {next}, {Mathf.Sqrt(speedSquared) * 3.6f:F0} km/h, {desired.Count} requests, {residents.Count} resident.");
    }

    private void WantAt(Vector3 center, string current)
    {
        var id = sectorIndex.Find(center.x, center.y, center.z, current);
        if (id != null) Want(id);
    }

    private void Want(string id, bool mandatory = false)
    {
        if ((!mandatory && desired.Count >= ActiveBudget) || !desiredSet.Add(id)) return;
        desired.Add(id);
    }

    private static void SetActive(ResidentSector resident, bool active)
    {
        resident.WantActive = active;
        if (resident.Root && resident.Root.activeSelf != active) resident.Root.SetActive(active);
    }

    [HideFromIl2Cpp]
    private ResidentSector FindStale(float now, bool pressure)
    {
        ResidentSector oldest = null;
        foreach (var pair in residents)
        {
            if (pair.Key == StartSector || desiredSet.Contains(pair.Key) || pinned.Contains(pair.Key)) continue;
            var resident = pair.Value;
            if (!pressure && now - resident.Touched < RetainInactiveSeconds) continue;
            if (oldest == null || resident.Touched < oldest.Touched) oldest = resident;
        }
        return oldest;
    }

    private void PumpStreaming(float milliseconds, bool arrival)
    {
        if (lastPumpFrame == Time.frameCount) return;
        lastPumpFrame = Time.frameCount;
        var started = Stopwatch.GetTimestamp();
        int workers = CountBackgroundWorkers();
        foreach (var id in desired)
        {
            if (workers >= WorkerLimit) break;
            if (residents.ContainsKey(id) || missing.Contains(id)) continue;
            if (residents.Count >= ResidentBudget)
            {
                var evict = FindStale(Time.realtimeSinceStartup, true);
                if (evict == null) break;
                Retire(evict);
            }
            var resident = new ResidentSector { Id = id, Touched = Time.realtimeSinceStartup, WantActive = true,
                Work = new SectorWork { StartedAt = Time.realtimeSinceStartup } };
            var token = resident.Work.Cancellation.Token;
            var index = sectorIndex;
            var root = sectorCache;
            resident.Work.Reading = Task.Run(() => ReadSectorData(index, root, id, token), token);
            residents.Add(id, resident);
            KotoBakedLighting.Prefetch(id);
            workers++;
        }

        int steps = 0;
        while (steps < 24 && ElapsedMilliseconds(started) < milliseconds)
        {
            bool advanced = false;
            bool waitingForCollision = false;
            foreach (var id in desired)
            {
                if (!residents.TryGetValue(id, out var resident) || resident.Work == null || resident.CollisionReady) continue;
                waitingForCollision = true;
                if (!AdvanceTimed(resident, false)) continue;
                advanced = true;
                break;
            }
            if (!advanced && (!waitingForCollision || !arrival))
            {
                workers = CountBackgroundWorkers();
                foreach (var id in desired)
                {
                    if (!residents.TryGetValue(id, out var resident) || resident.Work == null || !resident.CollisionReady) continue;
                    var decodingBefore = resident.Work.Decoding;
                    if (AdvanceTimed(resident, workers < WorkerLimit))
                    {
                        advanced = true;
                        break;
                    }
                    if (decodingBefore == null && resident.Work?.Decoding != null) workers++;
                }
            }
            if (!advanced) break;
            steps++;
        }
    }

    [HideFromIl2Cpp]
    private bool AdvanceTimed(ResidentSector resident, bool allowWorker)
    {
        var work = resident.Work;
        long started = Stopwatch.GetTimestamp();
        try { return AdvanceSector(resident, allowWorker); }
        catch (Exception error)
        {
            KotoGeometryProbe.Trace.LogError($"KOTO STREAM failed {resident.Id}: {error.Message}");
            if (resident.CollisionReady) CancelWork(resident);
            else
            {
                missing.Add(resident.Id);
                Retire(resident);
            }
            return true;
        }
        finally
        {
            var spent = ElapsedMilliseconds(started);
            work.MainMilliseconds += spent;
            work.MaxNativeStep = Math.Max(work.MaxNativeStep, spent);
        }
    }

    private int CountBackgroundWorkers()
    {
        stoppingWorkers.RemoveAll(task => task.IsCompleted);
        int count = stoppingWorkers.Count;
        foreach (var resident in residents.Values)
        {
            if (resident.Work?.Reading is { IsCompleted: false }) count++;
            if (resident.Work?.Decoding is { IsCompleted: false }) count++;
        }
        return count;
    }

    [HideFromIl2Cpp]
    internal bool PinSectors(IEnumerable<string> ids)
    {
        // Gameplay hand-offs happen while stopped. Preserve the synchronous, complete geometry contract for them.
        var staged = new List<string>();
        foreach (var id in ids)
        {
            if (!NeedSectorNow(id)) return false;
            staged.Add(id);
        }

        foreach (var id in staged)
        {
            pinned.Add(id);
            SetActive(residents[id], true);
        }
        Physics.SyncTransforms();
        return true;
    }

    internal void ReleasePins()
    {
        pinned.Clear();
        nextSectorUpdate = 0f;
    }

    private bool NeedSectorNow(string id)
    {
        if (residents.TryGetValue(id, out var resident))
        {
            if (resident.VisualReady) return true;
            Retire(resident);
        }
        if (!mountedWorld || missing.Contains(id)) return false;
        var staged = new ResidentSector { Id = id, Touched = Time.realtimeSinceStartup, WantActive = true };
        try
        {
            if (!sectorIndex.TryGetCacheManifestPath(sectorCache, id, out var manifestPath))
                throw new FileNotFoundException($"Local original sector cache '{id}' is missing.");
            KotoBakedLighting.Prefetch(id);
            var manifest = ReadManifest(manifestPath);
            int meshes = 0, renderers = 0, materials = 0;
            staged.Root = MountSector(mountedWorld.transform, manifestPath, manifest,
                new List<(Collider Collider, LoadedMesh Source)>(), staged.Owned, ref meshes, ref renderers, ref materials,
                (cache, source) => AcquireTextureNow(cache, id, source, staged.TextureKeys));
            staged.CollisionReady = staged.VisualReady = true;
            residents.Add(id, staged);
            return true;
        }
        catch (Exception error)
        {
            ReleaseTextureReferences(staged.TextureKeys, staged.Owned);
            DestroyOwned(staged.Owned);
            missing.Add(id);
            KotoGeometryProbe.Trace.LogError($"Unable to mount original sector '{id}'. {error.Message}");
            return false;
        }
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void CancelWork(ResidentSector resident)
    {
        var work = resident.Work;
        if (work == null) return;
        work.Cancellation.Cancel();
        work.Cancellation.Dispose();
        RetireWorker(work.Reading);
        RetireWorker(work.Decoding);
        resident.Work = null;
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void RetireWorker(Task task)
    {
        if (task == null) return;
        if (!task.IsCompleted) stoppingWorkers.Add(task);
        _ = task.ContinueWith(completed => { _ = completed.Exception; }, TaskContinuationOptions.OnlyOnFaulted |
            TaskContinuationOptions.ExecuteSynchronously);
    }

    [HideFromIl2Cpp]
    private void Retire(ResidentSector resident)
    {
        residents.Remove(resident.Id);
        CancelWork(resident);
        SetActive(resident, false);
        ReleaseTextureReferences(resident.TextureKeys, resident.Owned);
        if (resident.Owned.Count != 0) retired.Enqueue(resident.Owned);
    }

    private void PumpRetirement(int budget)
    {
        while (retired.Count != 0 && budget > 0)
        {
            var objects = retired.Peek();
            if (retiredCursor < 0) retiredCursor = objects.Count - 1;
            while (retiredCursor >= 0 && budget-- > 0)
            {
                var item = objects[retiredCursor--];
                if (item) Object.Destroy(item);
            }
            if (retiredCursor < 0) retired.Dequeue();
        }
    }

    private void DropAllSectors()
    {
        var all = new List<ResidentSector>(residents.Values);
        foreach (var sector in all) Retire(sector);
        pinned.Clear();
        desired.Clear();
        desiredSet.Clear();
        currentSector = null;
        arrivalPending = false;
        arrivalReady = false;
        nextSectorUpdate = 0f;
    }

    private static double ElapsedMilliseconds(long start) => (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;

    private static void DestroyOwned(List<Object> owned)
    {
        for (int i = owned.Count - 1; i >= 0; i--)
            if (owned[i] != null) Object.Destroy(owned[i]);
    }
}

