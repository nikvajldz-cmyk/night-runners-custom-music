using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed partial class KotoGeometryBehaviour
{
    private sealed class InteriorWaypoint
    {
        public string Role { get; set; }
        public float[] Position { get; set; }
        public float[] Rotation { get; set; }
    }

    internal sealed class ImportedInterior : IDisposable
    {
        private readonly List<UnityEngine.Object> owned;
        private readonly Dictionary<string, Transform> points;
        private bool disposed;

        internal ImportedInterior(Transform root, List<UnityEngine.Object> owned, Dictionary<string, Transform> points)
        {
            Root = root;
            this.owned = owned;
            this.points = points;
        }

        internal Transform Root { get; }

        internal Transform GetPoint(string role)
        {
            if (disposed) throw new ObjectDisposedException(nameof(ImportedInterior));
            return points[role];
        }

        internal bool TryGetPoint(string role, out Transform point)
        {
            if (disposed) throw new ObjectDisposedException(nameof(ImportedInterior));
            return points.TryGetValue(role, out point);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (Root) Root.gameObject.SetActive(false);
            DestroyOwned(owned);
        }
    }

    [HideFromIl2Cpp]
    internal static ImportedInterior MountInteriorGeometry(Scene scene, string id, Vector3 worldPosition)
    {
        if (!scene.IsValid() || !scene.isLoaded)
            throw new ArgumentException("Interior geometry requires a loaded Unity scene.", nameof(scene));

        var (directory, roles) = id switch
        {
            "garage" => ("Car Garage", new[] { "spawn", "newNightSpawn", "exit", "bed", "computer", "multiplayer", "carSpawn" }),
            "tatsumi" => ("C1_TATSUMI", new[] { "spawn", "introSpawn", "meetStart" }),
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        var path = Path.Combine(KotoGeometryProbe.GameplayContentPath, "interior-caches", directory, "manifest.json");
        var manifest = ReadManifest(path);
        var owned = new List<UnityEngine.Object>();
        var root = new GameObject($"NR_KOTO_INTERIOR_{id}");
        owned.Add(root);
        root.SetActive(false);
        try
        {
            SceneManager.MoveGameObjectToScene(root, scene);
            root.transform.position = worldPosition;
            var colliders = new List<(Collider Collider, LoadedMesh Source)>();
            int meshes = 0, renderers = 0, materials = 0;
            MountSector(root.transform, path, manifest, colliders, owned, ref meshes, ref renderers, ref materials);

            var points = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (var point in manifest.Waypoints)
            {
                var parkingBay = id == "garage" && point.Role == "parkingBay";
                if ((!parkingBay && Array.IndexOf(roles, point.Role) == -1) || points.ContainsKey(point.Role))
                    throw new InvalidDataException($"Unexpected original interior point '{point.Role}'.");
                var anchor = new GameObject($"NR_KOTO_POINT_{point.Role}").transform;
                anchor.SetParent(root.transform, false);
                anchor.localPosition = ReadVector(point.Position);
                anchor.localRotation = ReadRotation(point.Rotation);
                points.Add(point.Role, anchor);
            }
            foreach (var role in roles)
                if (!points.ContainsKey(role)) throw new InvalidDataException($"Original interior '{id}' is missing '{role}'.");
            KotoPlayable.AddInteriorLights(root.transform, id);

            KotoGeometryProbe.Trace.LogInfo($"KOTO INTERIOR staged {directory}: meshes={meshes}; renderers={renderers}; colliders={colliders.Count}; points={points.Count}.");
            return new ImportedInterior(root.transform, owned, points);
        }
        catch
        {
            DestroyOwned(owned);
            throw;
        }
    }
}
