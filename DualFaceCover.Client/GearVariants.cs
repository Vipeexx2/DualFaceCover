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

public sealed class SlotViewDestroyModelPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(PlayerBody.SlotView), nameof(PlayerBody.SlotView.DestroyCurrentModel));
    }

    [PatchPrefix]
    private static void Prefix(PlayerBody.SlotView __instance, out bool __state)
    {
        // Empty slots are cleared too; those need no work afterwards.
        __state = __instance._model != null;
        try
        {
            ClippingFix.OnModelRemoved(__instance);
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"SlotViewDestroyModelPatch error: {ex}");
        }
    }

    [PatchPostfix]
    private static void Postfix(PlayerBody.SlotView __instance, bool __state)
    {
        try
        {
            if (__state && PlayerBodyInitPatch.ExtraBodySlotViewPtrs.Contains(__instance.Pointer))
            {
                GearVariants.Refresh(__instance._playerBody);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"SlotViewDestroyModelPatch error: {ex}");
        }
    }
}

public sealed class CustomItemSkinVariantPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(CustomItemSkin), nameof(CustomItemSkin.SetIsCustom));
    }

    /// <summary>
    /// Removed gear can still be told about slot changes. The game doesn't check whether its renderer still exists and
    /// throws, which fills the console with errors, so skip those.
    /// </summary>
    [PatchPrefix]
    private static bool Prefix(CustomItemSkin __instance)
    {
        try
        {
            return __instance.SkinnedMeshRenderer != null;
        }
        catch
        {
            // Can't tell, so let the game handle it as usual.
            return true;
        }
    }
}
