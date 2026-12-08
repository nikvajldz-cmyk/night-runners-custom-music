using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime.Runtime;
using Il2CppInterop.Runtime.Startup;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace NR.GameLogicOptimizer;

[HarmonyPatch]
internal static class MeshCombinePatches
{
    private const int MinMaterialGroups = 24;
    private const uint AppendMethodToken338 = 0x0600021E;
    private const uint AppendMethodToken3312 = 0x06000227;

    [ThreadStatic]
    private static BuildScope activeBuild_;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Append(nint entries, nint filter, nint material, nint matrix, nint method);

    private static readonly Append DispatchDelegate = Dispatch;
    private static Append original_;
    private static IDetour detour_;

    internal static unsafe void InstallNative()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64 || !OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The mesh fast path requires Windows x64.");

        var wrapper = typeof(CarMeshCombine).GetMethod(nameof(CarMeshCombine.AppendCombinersForMaterial),
            BindingFlags.Public | BindingFlags.Static, binder: null,
            types: new[] { typeof(Il2CppSystem.Collections.Generic.List<CombineInstance>), typeof(MeshFilter),
                typeof(Material), typeof(Matrix4x4) }, modifiers: null);
        if (wrapper == null || wrapper.ReturnType != typeof(void) || Harmony.GetPatchInfo(wrapper) != null)
            throw new InvalidOperationException("The game's mesh append method is absent or already patched.");

        RuntimeHelpers.RunClassConstructor(typeof(CarMeshCombine).TypeHandle);
        var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(wrapper);
        if (field?.GetValue(null) is not nint info || info == 0)
            throw new InvalidOperationException("The native mesh append method could not be resolved.");

        var body = UnityVersionHandler.Wrap((Il2CppMethodInfo*)info);
        if (body.MethodPointer == IntPtr.Zero || body.ParametersCount != 4 ||
            body.Token is not (AppendMethodToken338 or AppendMethodToken3312))
            throw new InvalidOperationException($"The NIGHT-RUNNERS mesh append signature could not be verified (token 0x{body.Token:X8}).");

        var detour = Il2CppInteropRuntime.Instance.DetourProvider.Create(body.MethodPointer, DispatchDelegate);
        try
        {
            original_ = detour.GenerateTrampoline<Append>();
            detour.Apply();
            detour_ = detour;
        }
        catch
        {
            detour.Dispose();
            throw;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CarMeshCombine), nameof(CarMeshCombine.meshCombineExt))]
    private static void BeginExterior(out BuildScope __state) => __state = BeginBuild();

    [HarmonyFinalizer]
    [HarmonyPatch(typeof(CarMeshCombine), nameof(CarMeshCombine.meshCombineExt))]
    private static void EndExterior(BuildScope __state) => EndBuild(__state);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CarMeshCombine), nameof(CarMeshCombine.meshCombineInt))]
    private static void BeginInterior(out BuildScope __state) => __state = BeginBuild();

    [HarmonyFinalizer]
    [HarmonyPatch(typeof(CarMeshCombine), nameof(CarMeshCombine.meshCombineInt))]
    private static void EndInterior(BuildScope __state) => EndBuild(__state);

    private static BuildScope BeginBuild()
    {
        var scope = new BuildScope(activeBuild_);
        activeBuild_ = scope;
        return scope;
    }

    private static void EndBuild(BuildScope scope)
    {
        if (scope != null && ReferenceEquals(activeBuild_, scope))
            activeBuild_ = scope.Parent;
    }

    private static void Dispatch(nint entries, nint filter, nint material, nint matrix, nint method)
    {
        var scope = activeBuild_;
        if (scope != null && !scope.Fallback && entries != 0 && filter != 0 && material != 0 && matrix != 0
            && scope.UseMaterialCache(material))
        {
            try
            {
                if (!scope.Sources.TryGetValue(filter, out var slots))
                {
                    slots = CaptureSlots(filter);
                    scope.Sources.Add(filter, slots);
                }

                // A non-null target can only be emitted for a matching IL2CPP Material reference.
                // The stock method still handles matches, failed source snapshots and null targets.
                if (slots != null && Array.IndexOf(slots, material) < 0)
                    return;
            }
            catch
            {
                // An unexpected asset or interop issue falls back to the original routine for this build.
                scope.Fallback = true;
            }
        }

        original_(entries, filter, material, matrix, method);
    }

    private static nint[] CaptureSlots(nint filterPointer)
    {
        var filter = new MeshFilter(filterPointer);
        if (filter == null)
            return null;
        var mesh = filter.sharedMesh;
        var renderer = filter.GetComponent<Renderer>();
        if (mesh == null || renderer == null)
            return null;

        var materials = renderer.sharedMaterials;
        if (materials == null)
            return null;

        int limit = Math.Min(mesh.subMeshCount, materials.Length);
        var slots = new nint[limit];
        for (int index = 0; index < limit; index++)
        {
            var material = materials[index];
            if (material is not null)
                slots[index] = material.Pointer;
        }
        return slots;
    }

    private sealed class BuildScope
    {
        internal readonly BuildScope Parent;
        internal readonly Dictionary<nint, nint[]> Sources = new();
        internal bool Fallback;
        private nint currentMaterial_;
        private int materialGroups_;

        internal BuildScope(BuildScope parent) => Parent = parent;

        internal bool UseMaterialCache(nint material)
        {
            if (materialGroups_ >= MinMaterialGroups)
                return true;
            // The stock rebuild visits sources in groups ordered by their target material.
            if (currentMaterial_ != material)
            {
                currentMaterial_ = material;
                materialGroups_++;
            }
            return materialGroups_ >= MinMaterialGroups;
        }
    }
}
