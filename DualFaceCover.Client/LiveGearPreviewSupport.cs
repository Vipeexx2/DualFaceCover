using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace DualFaceCover.Client;

/// <summary>
/// Optional support for the Live Gear Preview mod, which moves and hides the slots of the gear screen itself.
/// It only knows the first face cover slot, so the second one is updated right after each of those changes.
/// Nothing here runs when that mod is not installed.
/// </summary>
internal static class LiveGearPreviewSupport
{
    public const string PluginGuid = "com.mio.spt.livegearpreview";

    private static bool _slotsHidden;

    public static void Enable()
    {
        if (!IL2CPPChainloader.Instance.Plugins.TryGetValue(PluginGuid, out var info) || info.Instance == null)
        {
            return;
        }

        try
        {
            var assembly = info.Instance.GetType().Assembly;
            var harmony = new Harmony("com.vipeexx2.dualfacecover.livegearpreview");
            var missing = new List<string>();

            Patch("LiveGearPreview.SlotLayoutManager", "ApplySlot", nameof(AfterSlotPlaced));
            Patch("LiveGearPreview.SlotLayoutManager", "EditOpacity", nameof(AfterOpacityChanged));
            Patch("LiveGearPreview.SlotLayoutManager", "RestoreVanilla", nameof(AfterLayoutRestored));
            Patch("LiveGearPreview.GearModelController", "ToggleShowcase", nameof(AfterShowcaseToggled));
            Patch("LiveGearPreview.GearModelController", "RestoreSlots", nameof(AfterSlotsUnhidden));

            if (missing.Count == 0)
            {
                Plugin.LogSource.LogInfo("Live Gear Preview found, support enabled.");
            }
            else
            {
                Plugin.LogSource.LogWarning(
                    $"This version of Live Gear Preview is only partly supported, not found: {string.Join(", ", missing)}");
            }

            void Patch(string typeName, string methodName, string postfix)
            {
                var type = assembly.GetType(typeName);
                var method = type != null ? AccessTools.DeclaredMethod(type, methodName) : null;
                if (method == null)
                {
                    missing.Add(methodName);
                    return;
                }

                harmony.Patch(method, postfix: new HarmonyMethod(typeof(LiveGearPreviewSupport), postfix));
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not enable Live Gear Preview support: {ex}");
        }
    }

    // The argument is taken by position, so a renamed parameter doesn't matter.
    private static void AfterSlotPlaced(EFT.InventoryLogic.EquipmentSlot __0)
    {
        if (__0 == EFT.InventoryLogic.EquipmentSlot.FaceCover)
        {
            Run(FaceCoverLayout.SyncWithFirstSlot);
        }
    }

    private static void AfterOpacityChanged(EFT.InventoryLogic.EquipmentSlot __0)
    {
        if (__0 == EFT.InventoryLogic.EquipmentSlot.FaceCover)
        {
            Run(FaceCoverLayout.CopyVisibility);
        }
    }

    private static void AfterLayoutRestored()
    {
        Run(FaceCoverLayout.SyncWithFirstSlot);
    }

    private static void AfterShowcaseToggled()
    {
        _slotsHidden = true;
        Run(FaceCoverLayout.CopyVisibility);
    }

    // Can be called every frame, so do nothing unless something was hidden.
    private static void AfterSlotsUnhidden()
    {
        if (_slotsHidden)
        {
            _slotsHidden = false;
            Run(FaceCoverLayout.CopyVisibility);
        }
    }

    private static void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Live Gear Preview support error: {ex}");
        }
    }
}
