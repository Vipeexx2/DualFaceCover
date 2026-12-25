namespace DualFaceCover.Client;

/// <summary>Where the two slots go inside one item box. Everything is measured downwards from the top of that box.</summary>
internal readonly struct StackedBox
{
    // Same as the smallest boxes on the gear screen; below this an item is hard to see and to hit.
    private const float MinSlotHeight = 36f;

    /// <summary>Height of each item box.</summary>
    public float SlotHeight { get; }

    /// <summary>Distance from the top of the box to the top of the second item box.</summary>
    public float SecondTop { get; }

    /// <param name="boxHeight">Height of the single item box, without the header above it.</param>
    public StackedBox(float boxHeight, float header, float gap)
    {
        // The first header stays above the box; the second one and the gap have to fit inside.
        SlotHeight = Math.Max((boxHeight - header - gap) * 0.5f, MinSlotHeight);
        SecondTop = SlotHeight + gap + header;
    }
}
