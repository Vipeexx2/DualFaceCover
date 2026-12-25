using EFT.UI.DragAndDrop;
using UnityEngine;
using UnityEngine.UI;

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
        public required RectTransform Container { get; init; }
        public required float HeaderHeight { get; init; }

        /// <summary>The game data has no second slot (server part missing), so never show it.</summary>
        public bool Slot2Unavailable { get; set; }

        /// <summary>Set while another mod has taken the first slot out of the container.</summary>
        public ForeignPlacement? Foreign { get; set; }
    }

    /// <summary>The box another mod gave to the face cover slot, and what the first slot was shrunk to inside it.</summary>
    private readonly record struct ForeignPlacement(Bounds Box, Bounds Slot1);

    private readonly record struct Bounds(Vector2 AnchorMin, Vector2 AnchorMax, Vector2 OffsetMin, Vector2 OffsetMax)
    {
        public static Bounds Of(RectTransform rect)
        {
            return new Bounds(rect.anchorMin, rect.anchorMax, rect.offsetMin, rect.offsetMax);
        }

        public bool IsCloseTo(Bounds other)
        {
            return Near(AnchorMin, other.AnchorMin) && Near(AnchorMax, other.AnchorMax)
                && Near(OffsetMin, other.OffsetMin) && Near(OffsetMax, other.OffsetMax);
        }

        private static bool Near(Vector2 a, Vector2 b)
        {
            return Mathf.Abs(a.x - b.x) < 0.1f && Mathf.Abs(a.y - b.y) < 0.1f;
        }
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
                return Register(tabPtr, slot1, foundView, parent.Cast<RectTransform>(), MeasureHeader(slot1, rect1));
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

        return Register(tabPtr, slot1, slot2, container, headerHeight);
    }

    public static void SetSecondSlotAvailable(IntPtr tabPtr, bool available)
    {
        if (Pairs.TryGetValue(tabPtr, out var pair))
        {
            pair.Slot2Unavailable = !available;
            pair.Slot2.gameObject.SetActive(available);
        }
    }

    /// <summary>Called after another mod has moved, resized, hidden or put back the first slot.</summary>
    public static void SyncWithFirstSlot()
    {
        foreach (var pair in Pairs.Values)
        {
            if (pair.Slot1 != null && pair.Slot2 != null)
            {
                ApplyLayout(pair);
                CopyVisibility(pair);
            }
        }
    }

    /// <summary>Called after another mod has faded the first slot.</summary>
    public static void CopyVisibility()
    {
        foreach (var pair in Pairs.Values)
        {
            if (pair.Slot1 != null && pair.Slot2 != null)
            {
                CopyVisibility(pair);
            }
        }
    }

    private static void CopyVisibility(SplitPair pair)
    {
        var source = pair.Slot1.GetComponent<CanvasGroup>();
        var target = pair.Slot2.GetComponent<CanvasGroup>();
        if (source == null)
        {
            return;
        }

        if (target == null)
        {
            target = pair.Slot2.gameObject.AddComponent<CanvasGroup>();
        }

        target.alpha = source.alpha;
        target.interactable = source.interactable;
        target.blocksRaycasts = source.blocksRaycasts;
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

    private static SlotView Register(
        IntPtr tabPtr, SlotView slot1, SlotView slot2, RectTransform container, float headerHeight)
    {
        var pair = new SplitPair { Slot1 = slot1, Slot2 = slot2, Container = container, HeaderHeight = headerHeight };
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
        var rect1 = pair.Slot1.GetComponent<RectTransform>();
        var rect2 = pair.Slot2.GetComponent<RectTransform>();
        var parent = rect1.parent;
        var gap = Mathf.Clamp(Plugin.SlotGap.Value, 0f, 16f);
        bool moved;

        if (parent == null || parent.Pointer == pair.Container.Pointer)
        {
            moved = pair.Foreign != null;
            if (moved)
            {
                pair.Foreign = null;
                rect2.SetParent(pair.Container, false);
                rect2.localScale = rect1.localScale;
                pair.Slot2.gameObject.SetActive(!pair.Slot2Unavailable);
            }

            // Each half is [header][item box]; the slot rect only covers the item box.
            SetRect(rect1, 0.5f, 1f, gap * 0.5f, -pair.HeaderHeight);
            SetRect(rect2, 0f, 0.5f, 0f, gap * -0.5f - pair.HeaderHeight);
        }
        else
        {
            moved = SplitForeignBox(pair, rect1, rect2, parent, gap);
        }

        FitBackImage(pair.Slot1);
        FitBackImage(pair.Slot2);

        // The second slot is drawn on top, so its large soft shadow would darken the first slot.
        var shadow = pair.Slot2.transform.Find("Shadow");
        if (shadow != null)
        {
            shadow.gameObject.SetActive(false);
        }

        if (moved)
        {
            RescaleItem(pair.Slot1);
            RescaleItem(pair.Slot2);
        }
    }

    /// <summary>
    /// Another mod (Live Gear Preview) has placed the first slot somewhere else on the screen. Stack both slots inside
    /// the box it was given there. Returns true if the items have to be fitted to their slots again.
    /// </summary>
    private static bool SplitForeignBox(
        SplitPair pair, RectTransform rect1, RectTransform rect2, Transform parent, float gap)
    {
        // Unless the slot is still exactly as left here, the other mod has just given it a new box.
        var current = Bounds.Of(rect1);
        var untouched = pair.Foreign is { } known && current.IsCloseTo(known.Slot1);
        var box = untouched ? pair.Foreign!.Value.Box : current;

        rect1.offsetMin = box.OffsetMin;
        rect1.offsetMax = box.OffsetMax;
        var stacked = new StackedBox(rect1.rect.height, pair.HeaderHeight, gap);
        var bottomOfFirst = rect1.rect.height - stacked.SlotHeight;
        rect1.offsetMin = box.OffsetMin + new Vector2(0f, bottomOfFirst);

        // The slot gap setting can change while the box stays the same.
        var changed = !untouched || !current.IsCloseTo(Bounds.Of(rect1));
        pair.Foreign = new ForeignPlacement(box, Bounds.Of(rect1));

        if (rect2.parent == null || rect2.parent.Pointer != parent.Pointer)
        {
            rect2.SetParent(parent, false);
            changed = true;
        }

        // Keep a layout group on the new parent from moving the slot.
        var element = pair.Slot2.GetComponent<LayoutElement>();
        if (element == null)
        {
            element = pair.Slot2.gameObject.AddComponent<LayoutElement>();
        }

        element.ignoreLayout = true;

        rect2.SetSiblingIndex(rect1.GetSiblingIndex());
        rect2.pivot = rect1.pivot;
        rect2.localScale = rect1.localScale;
        rect2.anchorMin = box.AnchorMin;
        rect2.anchorMax = box.AnchorMax;
        rect2.offsetMax = box.OffsetMax - new Vector2(0f, stacked.SecondTop);
        rect2.offsetMin = box.OffsetMin + new Vector2(0f, bottomOfFirst - stacked.SecondTop);

        var visible = pair.Slot1.gameObject.activeSelf && !pair.Slot2Unavailable;
        if (pair.Slot2.gameObject.activeSelf != visible)
        {
            pair.Slot2.gameObject.SetActive(visible);
        }

        return changed;
    }

    /// <summary>Fits the item picture to the new size of its slot.</summary>
    private static void RescaleItem(SlotView slot)
    {
        if (slot.ItemView != null && slot._slotPlace != null)
        {
            slot.ScaleItem(slot._slotPlace.rect.size);
        }
    }

    private static void SetRect(RectTransform rect, float anchorBottom, float anchorTop, float bottom, float top)
    {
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
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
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
