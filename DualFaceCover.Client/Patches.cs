using System.Reflection;
using System.Threading;
using Diz.Binding;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using EFT.UI.Insurance;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace DualFaceCover.Client;

internal static class SlotLookup
{
    public static Slot? FindFaceCover2Slot(InventoryEquipment? equipment)
    {
        if (equipment == null || equipment.Slots == null)
        {
            return null;
        }

        var slots = equipment.Slots;
        // The ctor patch appends our slot, so looking from the end finds it on the first try.
        for (var i = slots.Length - 1; i >= 0; i--)
        {
            var slot = slots[i];
            if (slot != null && slot.ID == Plugin.FaceCover2SlotId)
            {
                return slot;
            }
        }

        return null;
    }
}

/// <summary>
/// InventoryEquipment..ctor parses every template slot name via Enum.Parse(typeof(EquipmentSlot), slot.ID).
/// Because 'FaceCover2' is not in the native EquipmentSlot enum, we temporarily strip it before the native
/// constructor runs, restore it immediately afterwards, and attach a real Slot instance to equipment.Slots.
/// </summary>
public sealed class InventoryEquipmentCtorPatch : ModulePatch
{
    private static readonly object TemplateLock = new();

    [ThreadStatic]
    private static bool _lockTaken;

    [ThreadStatic]
    private static Il2CppReferenceArray<Slot>? _savedTemplateSlots;

    [ThreadStatic]
    private static Slot? _savedFaceCover2TemplateSlot;

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Constructor(
            typeof(InventoryEquipment),
            new[] { typeof(string), typeof(InventoryEquipmentTemplate) });
    }

    [PatchPrefix]
    private static void Prefix(InventoryEquipmentTemplate template)
    {
        _lockTaken = false;
        _savedTemplateSlots = null;
        _savedFaceCover2TemplateSlot = null;

        if (template == null || template.Slots == null)
        {
            return;
        }

        Monitor.Enter(TemplateLock, ref _lockTaken);

        try
        {
            var origSlots = template.Slots;
            var fc2Index = -1;
            for (var i = 0; i < origSlots.Length; i++)
            {
                var s = origSlots[i];
                if (s != null && s.ID == Plugin.FaceCover2SlotId)
                {
                    fc2Index = i;
                    break;
                }
            }

            if (fc2Index < 0)
            {
                return;
            }

            _savedTemplateSlots = origSlots;
            _savedFaceCover2TemplateSlot = origSlots[fc2Index];

            var filtered = new Il2CppReferenceArray<Slot>(origSlots.Length - 1);
            var dst = 0;
            for (var i = 0; i < origSlots.Length; i++)
            {
                if (i == fc2Index)
                {
                    continue;
                }

                filtered[dst++] = origSlots[i];
            }

            template.Slots = filtered;
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"InventoryEquipmentCtorPatch Prefix error: {ex}");
            RestoreAndUnlock(template);
        }
    }

    [PatchPostfix]
    private static void Postfix(InventoryEquipment __instance, InventoryEquipmentTemplate template)
    {
        try
        {
            var fc2TemplateSlot = _savedFaceCover2TemplateSlot;
            if (__instance != null && fc2TemplateSlot != null)
            {
                var existingSlots = __instance.Slots;
                var newSlot = new Slot(fc2TemplateSlot, __instance);
                var baseLen = existingSlots?.Length ?? 0;
                var combined = new Il2CppReferenceArray<Slot>(baseLen + 1);
                for (var i = 0; i < baseLen; i++)
                {
                    combined[i] = existingSlots![i];
                }

                combined[baseLen] = newSlot;
                __instance.Slots = combined;
                SlotBlocking.Register(existingSlots, newSlot);
            }
            else if (__instance != null)
            {
                SlotBlocking.Register(__instance.Slots, null);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"InventoryEquipmentCtorPatch Postfix error: {ex}");
        }
        finally
        {
            RestoreAndUnlock(template);
        }
    }

    [PatchFinalizer]
    private static Exception? Finalizer(Exception? __exception, InventoryEquipmentTemplate template)
    {
        RestoreAndUnlock(template);
        return __exception;
    }

    private static void RestoreAndUnlock(InventoryEquipmentTemplate? template)
    {
        if (template != null && _savedTemplateSlots != null)
        {
            try
            {
                template.Slots = _savedTemplateSlots;
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogError($"Failed to restore template.Slots: {ex}");
            }
        }

        _savedTemplateSlots = null;
        _savedFaceCover2TemplateSlot = null;

        if (_lockTaken)
        {
            _lockTaken = false;
            Monitor.Exit(TemplateLock);
        }
    }
}

public sealed class EquipmentTabCreateSlotViewsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(EquipmentTab), nameof(EquipmentTab.CreateSlotViews));
    }

    [PatchPostfix]
    private static void Postfix(EquipmentTab __instance)
    {
        try
        {
            if (__instance == null || __instance._faceCoverSlot == null)
            {
                return;
            }

            FaceCoverLayout.EnsureSplit(__instance.Pointer, __instance._faceCoverSlot);
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"EquipmentTabCreateSlotViewsPatch error: {ex}");
        }
    }
}

public sealed class EquipmentTabShowPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(EquipmentTab),
            nameof(EquipmentTab.Show),
            new[]
            {
                typeof(ItemContext),
                typeof(InventoryEquipment),
                typeof(InventoryController),
                typeof(SkillManager),
                typeof(InsuranceCompany),
                typeof(bool)
            });
    }

    [PatchPostfix]
    private static void Postfix(
        EquipmentTab __instance,
        ItemContext equipmentContext,
        InventoryEquipment equipment,
        InventoryController inventoryController,
        SkillManager skills,
        InsuranceCompany insurance)
    {
        try
        {
            if (__instance == null || __instance._faceCoverSlot == null)
            {
                return;
            }

            var extraView = FaceCoverLayout.EnsureSplit(__instance.Pointer, __instance._faceCoverSlot);
            if (extraView == null)
            {
                return;
            }

            var fc2Slot = SlotLookup.FindFaceCover2Slot(equipment);
            if (fc2Slot == null)
            {
                Plugin.LogSource.LogWarning(
                    "Slot 'FaceCover2' was not found on InventoryEquipment. Make sure DualFaceCover.Server is installed and loaded!");
                FaceCoverLayout.SetSecondSlotAvailable(__instance.Pointer, false);
                return;
            }

            if (extraView._isOpen)
            {
                extraView.Close();
            }

            FaceCoverLayout.SetSecondSlotAvailable(__instance.Pointer, true);
            extraView.Show(
                fc2Slot,
                equipmentContext,
                inventoryController,
                ItemUiContext.Instance,
                skills,
                insurance,
                canClickOnHeader: Plugin.Slot2Dropdown.Value && FaceCoverLayout.Slot1HeaderClickable);
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"EquipmentTabShowPatch error: {ex}");
        }
    }
}

public sealed class EquipmentTabHidePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(EquipmentTab), nameof(EquipmentTab.Hide));
    }

    [PatchPostfix]
    private static void Postfix(EquipmentTab __instance)
    {
        try
        {
            if (__instance == null)
            {
                return;
            }

            var extraView = FaceCoverLayout.GetSecondSlot(__instance.Pointer);
            if (extraView != null)
            {
                extraView.Close();
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"EquipmentTabHidePatch error: {ex}");
        }
    }
}

public sealed class SlotViewShowPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(SlotView),
            nameof(SlotView.Show),
            new[]
            {
                typeof(Slot),
                typeof(ItemContext),
                typeof(ItemController),
                typeof(ItemUiContext),
                typeof(SkillManager),
                typeof(InsuranceCompany),
                typeof(bool)
            });
    }

    [PatchPostfix]
    private static void Postfix(SlotView __instance, bool canClickOnHeader)
    {
        try
        {
            if (__instance != null)
            {
                FaceCoverLayout.OnSlotShown(__instance, canClickOnHeader);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"SlotViewShowPatch error: {ex}");
        }
    }
}

public sealed class PlayerBodyInitPatch : ModulePatch
{
    internal static readonly Dictionary<IntPtr, PlayerBody.SlotView> ExtraBodySlotViews = new();
    internal static readonly HashSet<IntPtr> ExtraBodySlotViewPtrs = new();

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(PlayerBody),
            nameof(PlayerBody.Init),
            new[]
            {
                typeof(BodyCustomization),
                typeof(InventoryEquipment),
                typeof(BindableState<Item>),
                typeof(int),
                typeof(EPlayerSide),
                typeof(string),
                typeof(Il2CppSystem.Collections.Generic.Dictionary<EquipmentSlot, Transform>),
                typeof(bool)
            });
    }

    [PatchPostfix]
    private static void Postfix(PlayerBody __instance, InventoryEquipment equipment)
    {
        try
        {
            if (!Plugin.EnableDual3DRender.Value || __instance == null || equipment == null)
            {
                return;
            }

            if (ExtraBodySlotViews.TryGetValue(__instance.Pointer, out var prevView))
            {
                if (prevView != null)
                {
                    ExtraBodySlotViewPtrs.Remove(prevView.Pointer);
                    try { prevView.Dispose(); } catch { /* ignore */ }
                }
                ExtraBodySlotViews.Remove(__instance.Pointer);
            }

            var fc2Slot = SlotLookup.FindFaceCover2Slot(equipment);
            if (fc2Slot == null)
            {
                return;
            }

            var headBone = __instance.GetSlotBone(EquipmentSlot.FaceCover);
            if (headBone == null)
            {
                return;
            }

            var backpackSlot = equipment.GetSlot(EquipmentSlot.Backpack);
            var extraView = new PlayerBody.SlotView(
                __instance,
                fc2Slot,
                headBone,
                EquipmentSlot.FaceCover,
                backpackSlot,
                alternativeHolsterBone: null,
                loadItemForce: false);

            // Register first: LoadItem can create the model synchronously when its bundle is cached.
            ExtraBodySlotViews[__instance.Pointer] = extraView;
            ExtraBodySlotViewPtrs.Add(extraView.Pointer);
            extraView.LoadItem();
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"PlayerBodyInitPatch error: {ex}");
        }
    }
}

public sealed class PlayerBodySlotViewCreateAndParentPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(PlayerBody.SlotView),
            nameof(PlayerBody.SlotView.CreateAndParent),
            new[] { typeof(PlayerBody), typeof(GameObject) });
    }

    [PatchPostfix]
    private static void Postfix(PlayerBody.SlotView __instance, GameObject model)
    {
        try
        {
            if (__instance == null || model == null)
            {
                return;
            }

            if (!PlayerBodyInitPatch.ExtraBodySlotViewPtrs.Contains(__instance.Pointer))
            {
                ClippingFix.OnModelCreated(__instance);
                return;
            }

            var offsetZ = Plugin.Slot2OffsetZ.Value;
            if (Mathf.Abs(offsetZ) > 0.0001f)
            {
                model.transform.localPosition += new Vector3(0f, 0f, offsetZ);
            }

            var body = __instance._playerBody;
            if (body != null)
            {
                FirstPersonVisibility.Apply(body, __instance, body.PointOfView.Value);
            }

            GearVariants.Refresh(body);
            ClippingFix.OnModelCreated(__instance);
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"PlayerBodySlotViewCreateAndParentPatch error: {ex}");
        }
    }
}

public sealed class FindSlotToPickUpEquipmentPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(InventoryExtension),
            nameof(InventoryExtension.FindSlotToPickUp),
            new[] { typeof(InventoryEquipment), typeof(Item) });
    }

    [PatchPostfix]
    private static void Postfix(InventoryEquipment equipment, Item item, ref ItemAddress? __result)
    {
        try
        {
            if (__result != null || equipment == null || item == null)
            {
                return;
            }

            var fc2Slot = SlotLookup.FindFaceCover2Slot(equipment);
            if (fc2Slot == null || fc2Slot.ContainedItem != null)
            {
                return;
            }

            // The same full check the game uses for its own slots. It returns null if the item is blocked by or
            // conflicts with worn gear, and the game then shows its normal "No free slot" message.
            __result = fc2Slot.FindLocationForItem(item, out _);
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"FindSlotToPickUpEquipmentPatch error: {ex}");
        }
    }
}

public sealed class PlayerBodyDisposePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(PlayerBody), nameof(PlayerBody.Dispose));
    }

    [PatchPrefix]
    private static void Prefix(PlayerBody __instance)
    {
        try
        {
            if (__instance == null)
            {
                return;
            }

            ClippingFix.OnBodyDisposed(__instance);
            if (PlayerBodyInitPatch.ExtraBodySlotViews.TryGetValue(__instance.Pointer, out var extraView))
            {
                PlayerBodyInitPatch.ExtraBodySlotViews.Remove(__instance.Pointer);
                if (extraView != null)
                {
                    PlayerBodyInitPatch.ExtraBodySlotViewPtrs.Remove(extraView.Pointer);
                    try { extraView.Dispose(); } catch { /* ignore */ }
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"PlayerBodyDisposePatch error: {ex}");
        }
    }
}
