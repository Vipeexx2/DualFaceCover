using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace DualFaceCover.Server;

/// <summary>
/// Allows exactly one pair: a head wrap (balaclava or shemagh) plus one other face cover. The game has no such split
/// (its 'Mask' class holds both), so items are sorted by name and each one is made to conflict with everything in its
/// own group. Beards, mustaches and the pipe also conflict with head wraps that cover the mouth. The game checks
/// ConflictingItems for every way of equipping an item, so nothing else has to know about this rule.
/// </summary>
internal static class FaceCoverPairing
{
    // 'coldgear' = Cold Fear; the Smoke and Arena Cup Series balaclavas don't have the word in their internal name.
    private static readonly string[] HeadWrapNames = ["balaclava", "coldgear", "facecover_smoke", "shemagh"];

    // Fit through a mouth hole.
    private static readonly string[] MouthItemNames = ["mustache", "facecover_pipe"];

    // Reach down to the chin, which every balaclava and shemagh covers.
    private static readonly string[] ChinItemNames = ["beard", "mustache_horseshoe"];

    // The classic three-hole balaclava in all its colours: the only model with an open mouth.
    private const string OpenMouthFolder = "/facecover_balaclava/";

    public static (int HeadWraps, int Masks) Apply(IReadOnlyCollection<TemplateItem> faceCovers)
    {
        var headWraps = faceCovers.Where(i => Matches(i, HeadWrapNames)).ToList();
        var masks = faceCovers.Except(headWraps).ToList();

        // Start clean: whatever the original data says about two face covers is replaced by the rules here.
        var all = faceCovers.Select(i => i.Id).ToHashSet();
        foreach (var group in new[] { headWraps, masks })
        {
            foreach (var item in group)
            {
                var conflicts = item.Properties!.ConflictingItems ?? new HashSet<MongoId>();
                conflicts.RemoveWhere(all.Contains);
                conflicts.UnionWith(group.Select(i => i.Id));
                item.Properties.ConflictingItems = conflicts;
            }
        }

        foreach (var item in masks)
        {
            var onChin = Matches(item, ChinItemNames);
            if (!onChin && !Matches(item, MouthItemNames))
            {
                continue;
            }

            foreach (var headWrap in headWraps.Where(w => onChin || !HasOpenMouth(w)))
            {
                item.Properties!.ConflictingItems!.Add(headWrap.Id);
                headWrap.Properties!.ConflictingItems!.Add(item.Id);
            }
        }

        return (headWraps.Count, masks.Count);
    }

    private static bool HasOpenMouth(TemplateItem headWrap)
    {
        return headWrap.Properties?.Prefab?.Path?.Contains(OpenMouthFolder, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static bool Matches(TemplateItem item, string[] names)
    {
        return names.Any(n => Contains(item.Name, n) || Contains(item.Properties?.Prefab?.Path, n));
    }

    private static bool Contains(string? text, string part)
    {
        return text != null && text.Contains(part, StringComparison.OrdinalIgnoreCase);
    }
}
