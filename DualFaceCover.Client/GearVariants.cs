using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace DualFaceCover.Client;

/// <summary>
/// Goggles, headsets and more come in two shapes, and the game uses the wider one when something is worn underneath.
/// It only looks at its own face cover slot, so without this a balaclava in the second slot swallows goggle straps.
/// </summary>
internal static class GearVariants
{
    /// <summary>Lets everything on this character choose its shape again. Only called when the second slot changes.</summary>
    public static void Refresh(PlayerBody? body)
    {
        if (body == null)
        {
            return;
        }

        foreach (var item in body.GetComponentsInChildren<CustomItem>(true))
        {
            if (item != null && item._playerBody != null)
            {
                item.ProceedItemChanged(null);
            }
        }

        foreach (var item in body.GetComponentsInChildren<CustomItemSkin>(true))
        {
            if (item != null && item._playerBody != null)
            {
                item.ProceedItemChanged(null);
            }
        }
    }
}

public sealed class ClippingRulesPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(PlayerClippingRules), nameof(PlayerClippingRules.CalculateRules));
    }

    [PatchPostfix]
    private static void Postfix(InventoryEquipment equipment, ref EClippingCustoms __result)
    {
        try
        {
            var item = SlotLookup.FindFaceCover2Slot(equipment)?.ContainedItem;
            if (item != null)
            {
                PlayerClippingRules.ProceedFaceCover(ref __result, item);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"ClippingRulesPatch error: {ex}");
        }
    }
}

/// <summary>Rigid gear such as goggles may just have changed its shape.</summary>
public sealed class CustomItemVariantPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(CustomItem), nameof(CustomItem.ProceedItemChanged));
    }

    [PatchPostfix]
    private static void Postfix(CustomItem __instance)
    {
        try
        {
            ClippingFix.OnVariantChanged(__instance._meshFilter);
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"CustomItemVariantPatch error: {ex}");
        }
    }
}
