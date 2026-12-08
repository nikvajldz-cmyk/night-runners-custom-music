using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace NR.AnySpec;

[BepInPlugin(Id, "Any Spec", "1.1.2")]
public sealed class Plugin : BasePlugin
{
    private const string Id = "nr.anyspec";

    public override void Load()
    {
        new Harmony(Id).PatchAll(typeof(CrewCarRequirements));
        Log.LogInfo("Crew race spec and vehicle restrictions are disabled.");
    }
}

[HarmonyPatch]
internal static class CrewCarRequirements
{
    [HarmonyPrefix]
    [HarmonyPatch(typeof(GodConstant), nameof(GodConstant.DoesPlayerMeetCrewSpec))]
    private static bool AllowAnySpec(ref bool __result)
    {
        __result = true;
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(GodConstant), nameof(GodConstant.getRestrictionsOfCrew))]
    private static bool ClearVehicleRestriction(ref GodConstant.Race_Restrictions __result)
    {
        __result = (GodConstant.Race_Restrictions)GodConstant.Race_Restrictions.none;
        return false;
    }
}
