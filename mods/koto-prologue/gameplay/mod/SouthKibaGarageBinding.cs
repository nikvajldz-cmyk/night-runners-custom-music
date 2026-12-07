#nullable disable

using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using PlanetJem.GameCamera;
using PlanetJem.Phone;
using PlanetJem.Scenes;
using UnityEngine;

namespace NR.Koto;

public sealed class SouthKibaGarageBinding : IDisposable
{
    public static readonly homegarageSpot.HouseSaveID HouseId =
        (homegarageSpot.HouseSaveID)homegarageSpot.HouseSaveID.C1_3car_southKiba;

    public const SceneId DonorWorldScene = (SceneId)60001;
    public const SceneId DonorGarageScene = (SceneId)60002;

    private const string HouseName = "SOUTH KIBA SAFEHOUSE";
    // Literal from 3.3.8 Locale.GarageAddresses.KIBA_SAFEHOUSE.
    private const string HouseAddress = "Tokyo-to, Koto-ku, Kiba\n東京都江東区木場";
    private const int EntryLayer = 28;

    // Original C1_1 Transform 47965 and BoxCollider 60112 in donor map coordinates.
    private static readonly Vector3 EntryCenter = new(1863.9391f, 23.17548f, -1820.6879f);
    private static readonly Vector3 EntryBasisX = new(12.356187f, 0f, -8.178381f);
    private static readonly Vector3 EntryBasisY = new(-11.027700f, -0.000002f, -16.661041f);
    private static readonly Vector3 EntryBasisZ = new(0f, 8.112151f, -0.000001f);

    // Original C1_1 exterior garage spawn 43801 and jump anchor 43623.
    private static readonly Vector3 DrivingSpawn = new(1852.2511f, 16.27041f, -1810.3857f);
    private static readonly Vector3 JumpSpawn = new(1866.5532f, 15.41160f, -1818.0396f);
    private static readonly Quaternion DrivingRotation = new(-.003196412f, .876417315f, .005772512f, .481507325f);
    private static readonly Quaternion JumpRotation = new(0f, -.564822989f, 0f, .825212190f);

    private readonly GameObject root;
    private readonly drivingScene world;
    private readonly SceneId c1WorldScene;
    private readonly SceneId c1GarageScene;
    private readonly garage_objRefs garage;
    private readonly BoxCollider trigger;
    private bool registered;
    private bool disposed;

    public readonly record struct Probe(
        int Price,
        int ParkingSpaces,
        bool AlreadyOwned,
        bool IncludesCenter,
        bool ExcludesOutside,
        bool DrivingSpawnInside,
        bool JumpSpawnInside);

    public changeScene Entrance { get; }

    private SouthKibaGarageBinding(GameObject root, drivingScene world, SceneId c1WorldScene,
        SceneId c1GarageScene, garage_objRefs garage, BoxCollider trigger, changeScene entrance)
    {
        this.root = root;
        this.world = world;
        this.c1WorldScene = c1WorldScene;
        this.c1GarageScene = c1GarageScene;
        this.garage = garage;
        this.trigger = trigger;
        Entrance = entrance;
    }

    public static SouthKibaGarageBinding Stage(Transform mapFrame, drivingScene world,
        SceneId c1WorldScene = DonorWorldScene, SceneId c1GarageScene = DonorGarageScene, GameObject door = null,
        GameObject doorBlocker = null, GameObject interiorVisibility = null,
        GameObject exteriorDummy = null, GameObject viewingCinematic = null, Texture[] previews = null,
        WorldViewSettings viewingSettings = null, float downwardEntryTolerance = 0f)
    {
        if (!mapFrame || !world)
            throw new ArgumentException("The donor coordinate frame and driving controller are required.");
        if (c1WorldScene == c1GarageScene || (int)c1WorldScene <= SceneId.CarAuction || (int)c1GarageScene <= SceneId.CarAuction)
            throw new ArgumentException("Supply distinct route IDs for C1 and its converted garage.");
        if (viewingCinematic && (!viewingCinematic.transform.IsChildOf(mapFrame) || viewingCinematic.transform == mapFrame))
            throw new ArgumentException("The viewing cinematic must be a dedicated child of the donor map.", nameof(viewingCinematic));
        if (!float.IsFinite(downwardEntryTolerance) || downwardEntryTolerance < 0f || downwardEntryTolerance > 6f)
            throw new ArgumentOutOfRangeException(nameof(downwardEntryTolerance));

        var portal = new GameObject("South Kiba Garage") { layer = EntryLayer };
        portal.SetActive(false);
        try
        {
            var pose = portal.transform;
            pose.SetParent(mapFrame, false);
            pose.localPosition = EntryCenter;
            pose.localRotation = Quaternion.LookRotation(EntryBasisZ, EntryBasisY);

            var box = portal.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = Vector3.back * (downwardEntryTolerance * .5f);
            box.size = new Vector3(EntryBasisX.magnitude, EntryBasisY.magnitude * .79f, EntryBasisZ.magnitude + downwardEntryTolerance);

            var entrance = portal.AddComponent<changeScene>();
            var garage = portal.AddComponent<garage_objRefs>();
            var jump = AddAnchor(mapFrame, pose, "Jump to South Kiba", JumpSpawn, JumpRotation);
            var previewArray = new Il2CppReferenceArray<Texture>(previews?.Length ?? 0);
            for (var i = 0; i < previewArray.Length; i++)
            {
                if (!previews[i])
                    throw new ArgumentException("Garage previews must contain valid textures.", nameof(previews));
                previewArray[i] = previews[i];
            }

            entrance.changeSceneName = HouseName;
            entrance.sceneToLoad_ = c1GarageScene;
            entrance.homegarageSpotID = HouseId;
            entrance.homegarageSpawnPoint = AddAnchor(mapFrame, pose, "Drive from South Kiba", DrivingSpawn, DrivingRotation);
            entrance.jumpToGarage_spawnPoint = jump;
            entrance.garage_refs = garage;
            entrance.garageDoor_collider = doorBlocker;
            entrance.buyHouse_cinematic = viewingCinematic;
            entrance.buyHouse_car_pos = jump;
            if (viewingSettings != null)
                entrance.buyHouseCameraView_ = viewingSettings;
            entrance.buyHouse_info_LOCAL = new changeScene.buyHouse_info
            {
                buyHouse_name = HouseName,
                buyHouse_addressId = HouseAddress,
                buyHouse_pics = previewArray
            };

            garage.homegarageSpotID = HouseId;
            garage.garage_changeScene = entrance;
            garage.garage_door = door;
            garage.garage_interior = interiorVisibility;
            garage.garage_EXTERIOR_DUMMY = exteriorDummy;
            garage.garage_exitLights = new Il2CppReferenceArray<GameObject>(0);

            return new SouthKibaGarageBinding(portal, world, c1WorldScene, c1GarageScene, garage, box, entrance);
        }
        catch
        {
            UnityEngine.Object.Destroy(portal);
            throw;
        }
    }

    // Reads native save ownership and economy without running any part of the purchase.
    public Probe DryRun()
    {
        EnsureLiveObject();
        var game = GodConstant.Instance;
        if (!game || game.owned_homeGarages is null)
            throw new InvalidOperationException("The active save must be loaded before validating the offer.");

        var half = trigger.size * .5f;
        var pose = trigger.transform;
        var center = pose.TransformPoint(trigger.center);
        var outside = pose.TransformPoint(trigger.center + Vector3.right * (half.x + 1f));
        return new Probe(
            Mathf.RoundToInt(game.houseGarageValue(HouseId)),
            homegarageSpot.homegarage_getParkingSpaces(HouseId),
            game.owned_homeGarages.Contains(HouseId),
            Contains(center),
            !Contains(outside),
            Contains(Entrance.homegarageSpawnPoint.position),
            Contains(Entrance.jumpToGarage_spawnPoint.position));
    }

    // Apply while the converted indoor controller is inactive, before its native initialization.
    public static void BindInterior(homegarageSpot controller, Transform walkStart, Transform nextNightStart,
        SceneId c1WorldScene = DonorWorldScene)
    {
        if (!controller || controller.gameObject.activeInHierarchy || !walkStart || !nextNightStart)
            throw new ArgumentException("An inactive C1 homegarage controller and both indoor spawn transforms are required.");
        if ((int)c1WorldScene <= SceneId.CarAuction)
            throw new ArgumentException("Supply a reserved route ID for the C1 world.", nameof(c1WorldScene));

        controller.houseSaveID = HouseId;
        controller.exitScene_ = c1WorldScene;
        controller.startPoint = walkStart;
        controller.startPoint_newNight = nextNightStart;
    }

    // The caller must confirm both transitions are registered for the converted C1 scenes.
    // An additive root alone does not provide an indoor load or an outdoor return route.
    public void Activate(Func<SceneId, bool> canLoadC1Scene, PhoneController phone)
    {
        EnsureLiveObject();
        if (registered)
            return;
        ArgumentNullException.ThrowIfNull(canLoadC1Scene);
        if (!root.transform.parent.gameObject.activeInHierarchy || !world.isActiveAndEnabled)
            throw new InvalidOperationException("The C1 world and its driving controller must be active.");
        if (!canLoadC1Scene(c1WorldScene) || !canLoadC1Scene(c1GarageScene))
            throw new InvalidOperationException("C1 garage entry and return routes must be available before activation.");

        var probe = DryRun();
        if (!probe.IncludesCenter || !probe.ExcludesOutside || probe.Price <= 0 || probe.ParkingSpaces != 2)
            throw new InvalidOperationException("The South Kiba offer or authored trigger did not validate.");
        if (!garage.garage_door || !garage.garage_interior || garage.garage_door == garage.garage_interior)
            throw new InvalidOperationException("Native garage entry requires separate C1 door and interior visibility objects.");
        if (!probe.AlreadyOwned && (!phone || Entrance.buyHouseCameraView_ is null || !phone.CheckHouseViewingSetup(Entrance)))
            throw new InvalidOperationException("The native garage viewer requires C1 previews and a working viewing setup.");

        var previous = world.homegarageSpot_garages;
        var count = previous?.Length ?? 0;
        var entries = new Il2CppReferenceArray<garage_objRefs>(count + 1);
        for (var i = 0; i < count; i++)
        {
            var other = previous[i];
            if (other && other.homegarageSpotID == HouseId)
                throw new InvalidOperationException("This world already contains South Kiba's native garage ID.");
            entries[i] = other;
        }
        entries[count] = garage;

        var offer = Entrance.buyHouse_info_LOCAL;
        offer.buyHouse_cost = probe.Price;
        offer.buyHouse_carStorage = probe.ParkingSpaces;
        world.homegarageSpot_garages = entries;
        try
        {
            root.SetActive(true);
            Physics.SyncTransforms();
            if (!Entrance.isActiveAndEnabled || !trigger.enabled || Entrance.garage_refs != garage ||
                !Contains(trigger.transform.TransformPoint(trigger.center)))
                throw new InvalidOperationException("The native garage portal did not register its collider.");
            registered = true;
        }
        catch
        {
            root.SetActive(false);
            world.homegarageSpot_garages = previous;
            throw;
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;

        if (root)
            root.SetActive(false);
        if (registered && world && world.homegarageSpot_garages is { } current)
        {
            var remaining = new List<garage_objRefs>(current.Length);
            for (var i = 0; i < current.Length; i++)
            {
                var item = current[i];
                if (item?.Pointer != garage.Pointer)
                    remaining.Add(item);
            }
            if (remaining.Count != current.Length)
            {
                var entries = new Il2CppReferenceArray<garage_objRefs>(remaining.Count);
                for (var i = 0; i < remaining.Count; i++)
                    entries[i] = remaining[i];
                world.homegarageSpot_garages = entries;
            }
        }
        if (root)
            UnityEngine.Object.Destroy(root);
    }

    private static Transform AddAnchor(Transform mapFrame, Transform parent, string name, Vector3 point, Quaternion rotation)
    {
        var anchor = new GameObject(name).transform;
        anchor.SetParent(parent, false);
        anchor.position = mapFrame.TransformPoint(point);
        anchor.rotation = mapFrame.rotation * rotation;
        return anchor;
    }

    private bool Contains(Vector3 point)
    {
        var offset = trigger.transform.InverseTransformPoint(point) - trigger.center;
        var half = trigger.size * .5f;
        return Mathf.Abs(offset.x) <= half.x && Mathf.Abs(offset.y) <= half.y && Mathf.Abs(offset.z) <= half.z;
    }

    private void EnsureLiveObject()
    {
        if (disposed || !root)
            throw new ObjectDisposedException(nameof(SouthKibaGarageBinding));
    }
}
