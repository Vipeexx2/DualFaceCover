using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace DualFaceCover.Client;

/// <summary>
/// EquipItemWindow.Show (the item picker behind a slot header) starts by parsing slot.ID into EquipmentSlot.
/// 'FaceCover2' isn't in that enum, so Show threw before it listed the items, positioned the window or hooked up
/// its live updates and cleanup. The slot goes by its native name only while Show runs. The window keeps
/// the Slot object itself, so picked items still go into the second slot.
/// </summary>
public sealed class EquipItemWindowShowPatch : ModulePatch
{
    // Only touched on Unity's main thread.
    private static Slot? _renamed;

    private static readonly FieldInfo SlotId = AccessTools.Field(typeof(Slot), "<ID>k__BackingField");

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(EquipItemWindow),
            nameof(EquipItemWindow.Show),
            new[]
            {
                typeof(Slot),
                typeof(InventoryController),
                typeof(IEftSession),
                typeof(SkillManager),
                typeof(Vector3)
            });
    }

    [PatchPrefix]
    private static void Prefix(Slot slot)
    {
        if (slot != null && slot.ID == Plugin.FaceCover2SlotId)
        {
            _renamed = slot;
            SlotId.SetValue(slot, nameof(EquipmentSlot.FaceCover));
        }
    }

    // A finalizer runs even if Show throws, so the slot can never be left with the wrong name.
    [PatchFinalizer]
    private static Exception? Finalizer(Exception? __exception)
    {
        var slot = _renamed;
        if (slot != null)
        {
            _renamed = null;
            SlotId.SetValue(slot, Plugin.FaceCover2SlotId);
        }

        return __exception;
    }
}
