using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using DualFaceCover.Client.Clipping;
using UnityEngine;

namespace DualFaceCover.Client;

[BepInPlugin("com.vipeexx2.dualfacecover", "Dual Face Cover", "2.0.0")]
[BepInDependency("com.sptushonka.core", "^5.0.1")]
[BepInDependency(LiveGearPreviewSupport.PluginGuid, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BasePlugin
{
    public const string FaceCover2SlotId = "FaceCover2";

    internal static ManualLogSource LogSource { get; private set; } = null!;

    internal static ConfigEntry<string> Slot2Label { get; private set; } = null!;
    internal static ConfigEntry<float> SlotGap { get; private set; } = null!;
    internal static ConfigEntry<bool> Slot2Dropdown { get; private set; } = null!;
    internal static ConfigEntry<bool> EnableDual3DRender { get; private set; } = null!;
    internal static ConfigEntry<float> Slot2OffsetZ { get; private set; } = null!;

    internal static ConfigEntry<bool> FixClipping { get; private set; } = null!;
    internal static ConfigEntry<int> FixSpeed { get; private set; } = null!;
    internal static ConfigEntry<bool> AllowPipeWithBeards { get; private set; } = null!;

    public override void Load()
    {
        LogSource = Log;

        Slot2Label = Config.Bind("UI", "Second Slot Label", "", "Header text of the lower slot. Empty = same text as the upper slot.");
        SlotGap = Config.Bind("UI", "Slot Gap", 4f, "Vertical gap between the two face cover slots (0-16).");
        Slot2Dropdown = Config.Bind("UI", "Second Slot Dropdown", true, "Let the lower slot's header open the item picker, like every other slot.");
        EnableDual3DRender = Config.Bind("Visuals", "Enable Dual 3D Rendering", true, "Render the item equipped in FaceCover2 on the 3D character model.");
        Slot2OffsetZ = Config.Bind("Visuals", "Slot 2 Forward Offset (Z)", 0f, "Optional tiny forward/back offset in meters for the item in FaceCover2.");

        FixClipping = Config.Bind("Visuals", "Fix Clipping", true, "Keeps head gear worn together from poking through each other: balaclavas, masks, glasses, headsets and helmets. Works right away, no restart needed. With Configurable Restrictions installed, its Fix clipping switch changes along with this one.");
        FixSpeed = Config.Bind("Visuals", "Clipping Fix Speed", 1, new ConfigDescription("How many processor cores may work on an outfit you have not worn since the game started. Higher shows the fix a little sooner. Don't expect 8 to be 8x faster, because part of the work can't be split up. Warning: expect bugs with more than 4 cores. 1 is the gentlest for your frame rate. Works right away.", new AcceptableValueRange<int>(1, 8)));
        SurfaceReach.Threads = FixSpeed.Value;
        FixSpeed.SettingChanged += (_, _) => SurfaceReach.Threads = FixSpeed.Value;
        AllowPipeWithBeards = Config.Bind("Restrictions", "Allow Pipe With Beards", true, "Lets you wear the pipe together with a beard. Works right away.");
        AllowPipeWithBeards.SettingChanged += (_, _) => PipeWithBeards.Apply();

        try
        {
            new InventoryEquipmentCtorPatch().Enable();
            new EquipmentTabCreateSlotViewsPatch().Enable();
            new EquipmentTabShowPatch().Enable();
            new EquipmentTabHidePatch().Enable();
            new SlotViewShowPatch().Enable();
            new EquipItemWindowShowPatch().Enable();
            new SlotBlockerCtorPatch().Enable();
            new PlayerBodyInitPatch().Enable();
            new PlayerBodySlotViewCreateAndParentPatch().Enable();
            new UpdatePlayerRendersPatch().Enable();
            new PlayerBodyDisposePatch().Enable();
            new FindSlotToPickUpEquipmentPatch().Enable();
            new ItemFactoryCtorPatch().Enable();

            new ClippingRulesPatch().Enable();
            new SlotViewDestroyModelPatch().Enable();
            // Always there, so that the switch works while the game is running.
            new CustomItemSkinVariantPatch().Enable();
            ClippingFix.Start();
            AddComponent<ClippingFixRunner>();

            LiveGearPreviewSupport.Enable();

            LogSource.LogInfo("DualFaceCover client plugin loaded successfully (SPT 5.0 / IL2CPP).");
        }
        catch (Exception ex)
        {
            LogSource.LogError($"Failed to enable DualFaceCover patches: {ex}");
        }
    }
}
