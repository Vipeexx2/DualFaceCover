using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace DualFaceCover.Server;

[Injectable(TypePriority = OnLoadOrder.PostLoad)]
public sealed class DualFaceCoverServerMod : IOnLoad
{
    public const string DefaultInventoryId = "55d7217a4bdc2d86028b456d";
    public const string FaceCoverBaseId = "5a341c4686f77469e155819e";
    public const string FaceCoverSlotName = "FaceCover";
    public const string FaceCover2SlotName = "FaceCover2";
    public const string FaceCover2SlotId = "6d75616c66616365636f7632";
    public const string SlotPrototypeId = "55d721144bdc2d89028b456f";

    private readonly ISptLogger<DualFaceCoverServerMod> _logger;
    private readonly TemplateTable _templateTable;
    private readonly ItemHelper _itemHelper;
    private readonly ModHelper _modHelper;

    public DualFaceCoverServerMod(
        ISptLogger<DualFaceCoverServerMod> logger,
        TemplateTable templateTable,
        ItemHelper itemHelper,
        ModHelper modHelper,
        LostOnDeathConfig lostOnDeathConfig)
    {
        KeptAfterDeathPatch.Config = lostOnDeathConfig;
        _logger = logger;
        _templateTable = templateTable;
        _itemHelper = itemHelper;
        _modHelper = modHelper;
    }

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        new KeptAfterDeathPatch().Enable();

        var items = _templateTable.Items;
        var inventoryId = new MongoId(DefaultInventoryId);
        var faceCoverBaseId = new MongoId(FaceCoverBaseId);

        if (!items.TryGetValue(inventoryId, out var defaultInventory) || defaultInventory.Properties == null)
        {
            _logger.Error("[DualFaceCover] Could not find Default Inventory template.");
            return Task.CompletedTask;
        }

        var slots = defaultInventory.Properties.Slots != null
            ? new List<Slot>(defaultInventory.Properties.Slots)
            : new List<Slot>();

        if (!slots.Any(s => string.Equals(s.Name, FaceCover2SlotName, StringComparison.Ordinal)))
        {
            var faceCoverSlot = slots.FirstOrDefault(s => string.Equals(s.Name, FaceCoverSlotName, StringComparison.Ordinal));
            var protoId = faceCoverSlot?.Prototype ?? SlotPrototypeId;

            var faceCover2Slot = new Slot
            {
                Name = FaceCover2SlotName,
                Id = new MongoId(FaceCover2SlotId),
                Parent = inventoryId,
                Properties = new SlotProperties
                {
                    Filters = new List<SlotFilter>
                    {
                        new SlotFilter
                        {
                            Filter = new HashSet<MongoId> { faceCoverBaseId },
                            Locked = false
                        }
                    }
                },
                Required = false,
                MergeSlotWithChildren = true,
                IsPlateSlot = false,
                IsPatronSlot = false,
                Prototype = protoId
            };

            var insertIndex = faceCoverSlot != null ? slots.IndexOf(faceCoverSlot) + 1 : slots.Count;
            slots.Insert(insertIndex, faceCover2Slot);
            defaultInventory.Properties.Slots = slots;

            _logger.Info($"[DualFaceCover] Added '{FaceCover2SlotName}' slot to Default Inventory at index {insertIndex}.");
        }
        else
        {
            _logger.Info($"[DualFaceCover] '{FaceCover2SlotName}' slot already exists on Default Inventory.");
        }

        if (LoadConfig().DisableAllRestrictions)
        {
            FaceCoverFreedom.Apply(items, id => id == faceCoverBaseId || _itemHelper.IsOfBaseclass(id, faceCoverBaseId));
            _logger.Success("[DualFaceCover] Ready! All restrictions are off: any two face covers can be worn, with any other gear.");
            _logger.Success("[DualFaceCover] Made by Vipe_Exx2");
            return Task.CompletedTask;
        }

        var faceCovers = items
            .Where(kvp => kvp.Value.Type == "Item" && kvp.Value.Properties != null && _itemHelper.IsOfBaseclass(kvp.Key, faceCoverBaseId))
            .Select(kvp => kvp.Value)
            .ToList();

        // Some masks block the whole face cover slot, which would also rule out a balaclava or shemagh underneath.
        foreach (var faceCover in faceCovers)
        {
            faceCover.Properties!.BlocksFaceCover = false;
        }

        var (headWraps, masks) = FaceCoverPairing.Apply(faceCovers);
        _logger.Success($"[DualFaceCover] Ready! {headWraps} balaclavas and shemaghs can be combined with {masks} masks.");
        _logger.Success("[DualFaceCover] Made by Vipe_Exx2");

        return Task.CompletedTask;
    }

    private ModConfig LoadConfig()
    {
        try
        {
            return ModConfig.Load(_modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly()));
        }
        catch (Exception ex)
        {
            _logger.Error($"[DualFaceCover] Could not read config.json, keeping the normal rules: {ex.Message}");
            return new ModConfig();
        }
    }
}
