using System.Reflection;
using EFT.InventoryLogic;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace DualFaceCover.Client;

/// <summary>
/// Head gear that covers the face lists the slots it blocks by name, and every equipment slot resolves those names
/// through its ConflictingSlots table. Our slot is created too late to be in either, so a helmet that blocks the
/// first face cover slot left the second one usable. Adding it to both lets the game's own rules do the rest.
/// </summary>
internal static class SlotBlocking
{
    private const string FaceCoverSlotId = nameof(EquipmentSlot.FaceCover);

    private static readonly FieldInfo BlockedNames =
        AccessTools.Field(typeof(SlotBlockerComponent), nameof(SlotBlockerComponent.ConflictingSlotNames));

    /// <summary>
    /// Call for every new InventoryEquipment. <paramref name="secondSlot"/> is null when the server part is missing;
    /// the name then points at the first slot, because the game throws on names it can't find.
    /// </summary>
    public static void Register(Slot[]? nativeSlots, Slot? secondSlot)
    {
        if (nativeSlots == null)
        {
            return;
        }

        for (var i = 0; i < nativeSlots.Length; i++)
        {
            var table = nativeSlots[i]?.ConflictingSlots;
            if (table == null)
            {
                continue;
            }

            if (!table.ContainsKey(Plugin.FaceCover2SlotId) && table.ContainsKey(FaceCoverSlotId))
            {
                table[Plugin.FaceCover2SlotId] = secondSlot ?? table[FaceCoverSlotId];
            }

            if (secondSlot != null && secondSlot.ConflictingSlots == null)
            {
                secondSlot.ConflictingSlots = table;
            }
        }
    }

    public static void BlockSecondSlotToo(SlotBlockerComponent blocker)
    {
        var names = blocker.ConflictingSlotNames;
        if (names == null || names.Length == 0)
        {
            return;
        }

        var blocksFaceCover = false;
        for (var i = 0; i < names.Length; i++)
        {
            blocksFaceCover |= names[i] == FaceCoverSlotId;
        }

        if (!blocksFaceCover)
        {
            return;
        }

        var extended = new string[names.Length + 1];
        for (var i = 0; i < names.Length; i++)
        {
            extended[i] = names[i];
        }

        extended[names.Length] = Plugin.FaceCover2SlotId;
        BlockedNames.SetValue(blocker, extended);
    }
}

public sealed class SlotBlockerCtorPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Constructor(
            typeof(SlotBlockerComponent),
            new[] { typeof(Item), typeof(ISlotBlockerComponentTemplate) });
    }

    [PatchPostfix]
    private static void Postfix(SlotBlockerComponent __instance)
    {
        try
        {
            if (__instance != null)
            {
                SlotBlocking.BlockSecondSlotToo(__instance);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"SlotBlockerCtorPatch error: {ex}");
        }
    }
}
