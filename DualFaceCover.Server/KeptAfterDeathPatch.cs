using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.InRaid;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;

namespace DualFaceCover.Server;

/// <summary>
/// The lost-on-death config has no entry for the extra slot, so its item would always survive death.
/// Make it follow the FaceCover setting instead.
/// </summary>
public sealed class KeptAfterDeathPatch : AbstractPatch
{
    internal static LostOnDeathConfig Config { get; set; } = null!;

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(InRaidHelper), "IsItemKeptAfterDeath");
    }

    [PatchPostfix]
    public static void Postfix(PmcData pmcData, Item itemToCheck, ref bool __result)
    {
        if (itemToCheck.SlotId == DualFaceCoverServerMod.FaceCover2SlotName
            && itemToCheck.ParentId == pmcData.Inventory?.Equipment?.ToString())
        {
            __result = !Config.Equipment.FaceCover;
        }
    }
}
