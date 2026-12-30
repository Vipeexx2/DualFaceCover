using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using JsonType;
using SPTushonka.Reflection.Patching;

namespace DualFaceCover.Client;

/// <summary>
/// Lets the pipe be worn together with a beard. The server part makes them conflict, like any other two masks. The
/// game looks that up in the item templates for every way of equipping an item, so taking the two out of each other's
/// lists is all it needs, and putting the old lists back undoes it.
/// </summary>
internal static class PipeWithBeards
{
    private const string PipeId = "62a61bbf8ec41a51b34758d2";

    private static readonly string[] BeardIds = ["5c1a1e3f2e221602b66cc4c2", "62a09dd4621468534a797ac7"];

    private static readonly List<(ItemTemplate Item, Il2CppReferenceArray<MongoID> Normal, Il2CppReferenceArray<MongoID> Allowed)> Changes = [];

    /// <summary>Call whenever the game has loaded its item templates.</summary>
    public static void Load(ItemTemplates templates)
    {
        Changes.Clear();
        Add(templates, PipeId, BeardIds);
        foreach (var beard in BeardIds)
        {
            Add(templates, beard, [PipeId]);
        }

        Apply();
    }

    public static void Apply()
    {
        foreach (var (item, normal, allowed) in Changes)
        {
            item.ConflictingItems = Plugin.AllowPipeWithBeards.Value ? allowed : normal;
        }
    }

    private static void Add(ItemTemplates templates, string id, string[] others)
    {
        MongoID key = id;
        if (!templates.TryGetValue(key, out var item) || item?.ConflictingItems is not { } normal)
        {
            return;
        }

        var kept = new List<MongoID>(normal.Length);
        for (var i = 0; i < normal.Length; i++)
        {
            if (!others.Contains(normal[i].ToString()))
            {
                kept.Add(normal[i]);
            }
        }

        // Nothing to do when another mod or setting has already lifted the rule.
        if (kept.Count < normal.Length)
        {
            Changes.Add((item, normal, new Il2CppReferenceArray<MongoID>(kept.ToArray())));
        }
    }
}

public sealed class ItemFactoryCtorPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Constructor(typeof(ItemFactory), new[] { typeof(ItemTemplates) });
    }

    [PatchPostfix]
    private static void Postfix(ItemTemplates itemTemplates)
    {
        try
        {
            PipeWithBeards.Load(itemTemplates);
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"ItemFactoryCtorPatch error: {ex}");
        }
    }
}
