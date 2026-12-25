using EFT.UI.DragAndDrop;
using UnityEngine;

namespace DualFaceCover.Client;

/// <summary>
/// Splits the vanilla face cover slot into two stacked slots that together occupy exactly the space the
/// single slot (header included) used to occupy.
///
/// In EFT's prefab the SlotView's own RectTransform IS the item box (_slotPlace points back at it) and the
/// header hangs above that box. So the only thing that needs changing is the size of the SlotView rect:
/// header, borders, background and item scaling all follow it natively. Never resize or clear _slotPlace.
/// </summary>
internal static class FaceCoverLayout
{
    private const string ContainerName = "DualFaceCover_Container";
    private const string Slot2Name = "DualFaceCover_Slot2";
    private const float DefaultHeaderHeight = 18f;

    private sealed class SplitPair
    {
        public required SlotView Slot1 { get; init; }
        public required SlotView Slot2 { get; init; }
        public required float HeaderHeight { get; init; }
    }

    // EquipmentTab pointer -> its pair of slots.
    private static readonly Dictionary<IntPtr, SplitPair> Pairs = new();

    // SlotView pointer (either half) -> its pair. SlotView.Show runs for every slot in the game, so this must be cheap.
    private static readonly Dictionary<IntPtr, SplitPair> PairsBySlot = new();

    /// <summary>Value the game last passed for the first slot, so the second one behaves identically.</summary>
    public static bool Slot1HeaderClickable { get; private set; }

    public static SlotView? GetSecondSlot(IntPtr tabPtr)
    {
        if (Pairs.TryGetValue(tabPtr, out var pair))
        {
            if (pair.Slot1 != null && pair.Slot2 != null)
            {
                return pair.Slot2;
            }

            Forget(tabPtr, pair);
        }

        return null;
    }

    public static SlotView? EnsureSplit(IntPtr tabPtr, SlotView slot1)
    {
        var known = GetSecondSlot(tabPtr);
        if (known != null && Pairs[tabPtr].Slot1.Pointer == slot1.Pointer)
        {
            return known;
        }

        var rect1 = slot1.GetComponent<RectTransform>();
        var parent = rect1 != null ? rect1.parent : null;
        if (rect1 == null || parent == null)
        {
            Plugin.LogSource.LogWarning("Face cover slot has no RectTransform/parent; cannot split it.");
            return null;
        }

        // The tab was cloned (or its pointer reused) after being split: adopt the existing second slot.
        if (parent.name == ContainerName)
        {
            var found = parent.Find(Slot2Name);
            var foundView = found != null ? found.GetComponent<SlotView>() : null;
            if (foundView != null)
            {
                return Register(tabPtr, slot1, foundView, MeasureHeader(slot1, rect1));
            }
        }

        var headerHeight = MeasureHeader(slot1, rect1);

        // Container = original item box plus the header above it.
        var containerGo = new GameObject(ContainerName) { layer = slot1.gameObject.layer };
        var container = containerGo.AddComponent<RectTransform>();
        container.SetParent(parent, false);
        container.SetSiblingIndex(rect1.GetSiblingIndex());
        container.anchorMin = rect1.anchorMin;
        container.anchorMax = rect1.anchorMax;
        container.pivot = rect1.pivot;
        container.localScale = rect1.localScale;
        container.sizeDelta = rect1.sizeDelta + new Vector2(0f, headerHeight);
        container.anchoredPosition = rect1.anchoredPosition + new Vector2(0f, headerHeight * rect1.pivot.y);

        var slot2Go = UnityEngine.Object.Instantiate(slot1.gameObject, container, false);
        slot2Go.name = Slot2Name;
        rect1.SetParent(container, false);
        rect1.SetAsFirstSibling();

        var slot2 = slot2Go.GetComponent<SlotView>();

        // If the original already showed an item, the clone carries a dead copy of its view.
        foreach (var stale in slot2Go.GetComponentsInChildren<ItemView>(true))
        {
            UnityEngine.Object.Destroy(stale.gameObject);
        }

        slot2.ItemView = null;

        Plugin.LogSource.LogInfo(
            $"Split face cover slot: box={rect1.sizeDelta}, container={container.sizeDelta} at " +
            $"{container.anchoredPosition}, header={headerHeight:F1}");

        return Register(tabPtr, slot1, slot2, headerHeight);
    }

    /// <summary>Called after the game has (re)shown a slot, because Show() resets header and back image.</summary>
    public static void OnSlotShown(SlotView view, bool canClickOnHeader)
    {
        if (!PairsBySlot.TryGetValue(view.Pointer, out var pair) || pair.Slot1 == null || pair.Slot2 == null)
        {
            return;
        }

        if (pair.Slot1.Pointer == view.Pointer)
        {
            Slot1HeaderClickable = canClickOnHeader;
            ApplyLayout(pair);
        }
        else
        {
            ApplyLayout(pair);
            CopyHeaderAndIcon(pair);
        }
    }

    private static void Forget(IntPtr tabPtr, SplitPair pair)
    {
        Pairs.Remove(tabPtr);
        RemoveSlot(pair.Slot1);
        RemoveSlot(pair.Slot2);

        void RemoveSlot(SlotView slot)
        {
            // A reused pointer may already belong to a newer pair.
            if (PairsBySlot.TryGetValue(slot.Pointer, out var current) && ReferenceEquals(current, pair))
            {
                PairsBySlot.Remove(slot.Pointer);
            }
        }
    }

    private static void ForgetDestroyed()
    {
        foreach (var (tabPtr, pair) in Pairs.ToArray())
        {
            if (pair.Slot1 == null || pair.Slot2 == null)
            {
                Forget(tabPtr, pair);
            }
        }
    }

    private static SlotView Register(IntPtr tabPtr, SlotView slot1, SlotView slot2, float headerHeight)
    {
        var pair = new SplitPair { Slot1 = slot1, Slot2 = slot2, HeaderHeight = headerHeight };
        ForgetDestroyed();
        Pairs[tabPtr] = pair;
        PairsBySlot[slot1.Pointer] = pair;
        PairsBySlot[slot2.Pointer] = pair;
        ApplyLayout(pair);
        return slot2;
    }

    private static float MeasureHeader(SlotView slot, RectTransform slotRect)
    {
        var header = slot._slotHeader != null ? slot._slotHeader.GetComponent<RectTransform>() : null;
        if (header == null)
        {
            return DefaultHeaderHeight;
        }

        // Both values are relative to the slot's pivot; the difference is how far the header sticks out.
        var overhang = header.localPosition.y + header.rect.yMax - slotRect.rect.yMax;
        return overhang is > 8f and < 40f ? overhang : DefaultHeaderHeight;
    }

    private static void ApplyLayout(SplitPair pair)
    {
        var header = pair.HeaderHeight;
        var halfGap = Mathf.Clamp(Plugin.SlotGap.Value, 0f, 16f) * 0.5f;

        // Each half is [header][item box]; the slot rect only covers the item box.
        SetRect(pair.Slot1, 0.5f, 1f, halfGap, -header);
        SetRect(pair.Slot2, 0f, 0.5f, 0f, -halfGap - header);

        FitBackImage(pair.Slot1);
        FitBackImage(pair.Slot2);

        // The second slot is drawn on top, so its large soft shadow would darken the first slot.
        var shadow = pair.Slot2.transform.Find("Shadow");
        if (shadow != null)
        {
            shadow.gameObject.SetActive(false);
        }
    }

    private static void SetRect(SlotView slot, float anchorBottom, float anchorTop, float bottom, float top)
    {
        var rect = slot.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, anchorBottom);
        rect.anchorMax = new Vector2(1f, anchorTop);
        rect.offsetMin = new Vector2(0f, bottom);
        rect.offsetMax = new Vector2(0f, top);
    }

    private static void FitBackImage(SlotView slot)
    {
        var image = slot.SlotBackImage;
        if (image == null)
        {
            return;
        }

        image.preserveAspect = true;
        var rect = image.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(4f, 4f);
        rect.offsetMax = new Vector2(-4f, -4f);
    }

    private static void CopyHeaderAndIcon(SplitPair pair)
    {
        // The game picks the silhouette by slot name and has none for the extra slot.
        var icon1 = pair.Slot1.SlotBackImage;
        var icon2 = pair.Slot2.SlotBackImage;
        if (icon1 != null && icon2 != null && icon2.sprite == null && icon1.sprite != null)
        {
            icon2.sprite = icon1.sprite;
            pair.Slot2.CachedSprite = icon1.sprite;
        }

        var source = pair.Slot1._slotHeader;
        var target = pair.Slot2._slotHeader;
        if (target == null || target._headerText == null)
        {
            return;
        }

        var custom = Plugin.Slot2Label.Value;
        if (!string.IsNullOrWhiteSpace(custom))
        {
            target._headerText.text = custom;
        }
        else if (source != null && source._headerText != null)
        {
            target._headerText.text = source._headerText.text;
        }
    }
}
