using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace DualFaceCover.Server;

/// <summary>Removes everything that stops a face cover from being worn, the base game's own rules included.</summary>
internal static class FaceCoverFreedom
{
    /// <param name="items">All item templates.</param>
    /// <param name="isFaceCover">True for face covers and for the face cover categories themselves.</param>
    public static void Apply(IReadOnlyDictionary<MongoId, TemplateItem> items, Func<MongoId, bool> isFaceCover)
    {
        var faceCovers = items.Keys.Where(isFaceCover).ToHashSet();
        foreach (var (id, item) in items)
        {
            if (item.Properties is not { } properties)
            {
                continue;
            }

            // Helmets and the like can block the whole face cover slot.
            if (properties.BlocksFaceCover == true)
            {
                properties.BlocksFaceCover = false;
            }

            if (!faceCovers.Contains(id))
            {
                properties.ConflictingItems?.RemoveWhere(faceCovers.Contains);
                continue;
            }

            properties.ConflictingItems?.Clear();
            properties.BlocksHeadwear = false;
            properties.BlocksEarpiece = false;
            properties.BlocksEyewear = false;
        }
    }
}
