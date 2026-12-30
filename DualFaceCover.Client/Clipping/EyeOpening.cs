#nullable enable annotations
#nullable disable warnings
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DualFaceCover.Client.Clipping;

/// <summary>
/// Balaclavas leave a wide strip around the eyes free. Under a mask with eye holes that strip fills the whole hole, as if
/// nothing was worn below. So the strip is narrowed until fabric shows around the eyes. The mask hides the rest of the change.
/// </summary>
internal static class EyeOpening
{
    private const float Step = 0.01f;
    private const float Side = 1.3f;
    private const int Columns = 261;

    /// <summary>The eyes, as angles seen from the middle of the head.</summary>
    private const float EyeHeight = -0.13f;
    private const float EyeSide = 0.4f;

    /// <summary>What stays free above and below the eyes, and where it ends at the sides.</summary>
    private const float Upper = 0.08f;
    private const float Lower = 0.045f;
    private const float FullUntil = 0.52f;
    private const float ClosedFrom = 0.68f;

    /// <summary>The highest opening looked for, and how far past its rim the fabric is stretched.</summary>
    private const float Highest = 0.75f;
    private const float Stretch = 0.45f;

    /// <summary>Returns the item that was changed, if any.</summary>
    public static Layer? Close(List<Layer> layers)
    {
        for (var i = 1; i < layers.Count; i++)
        {
            if (layers[i].IsFaceCover && layers.Take(i).Any(l => l.IsFaceCover && HasEyeHoles(l)) && Close(layers[i]))
            {
                return layers[i];
            }
        }

        return null;
    }

    public static bool IsNearEyes(Vector3 direction)
    {
        var (across, up, _) = Angles(DirectionMap.Center + direction);
        return MathF.Abs(across) < 0.75f && MathF.Abs(up - EyeHeight) < 0.3f;
    }

    private static bool HasEyeHoles(Layer mask)
    {
        return !At(-EyeSide, 0f) && !At(EyeSide, 0f) && Around(-1f) && Around(1f);

        bool Around(float side) => At(side * EyeSide, 0.33f) && At(side * EyeSide, -0.4f) && At(side * 0.85f, 0f);

        bool At(float across, float up) => mask.Reach.Values[DirectionMap.IndexOf(Direction(across, EyeHeight + up))] > 0f;
    }

    private static bool Close(Layer fabric)
    {
        var changed = false;
        foreach (var part in fabric.Parts)
        {
            var above = Rim(part, 1f);
            var below = Rim(part, -1f);
            if (above == null || below == null)
            {
                continue;
            }

            var points = (Vector3[])part.Points.Clone();
            for (var i = 0; i < points.Length; i++)
            {
                points[i] = Move(points[i], above, below);
            }

            part.Points = points;
            part.Moved = changed = true;
        }

        return changed;
    }

    /// <summary>How far the fabric is from the height of the eyes in each column, or null if there is no opening to narrow.</summary>
    private static float[]? Rim(LayerPart part, float sign)
    {
        var rim = new float[Columns];
        Array.Fill(rim, Highest);
        var points = Array.ConvertAll(part.Points, p =>
        {
            var (across, up, _) = Angles(p);
            return new Vector2(across, (up - EyeHeight) * sign);
        });
        for (var t = 0; t + 2 < part.Triangles.Length; t += 3)
        {
            var corners = new[] { points[part.Triangles[t]], points[part.Triangles[t + 1]], points[part.Triangles[t + 2]] };
            var (left, right) = (corners.Min(c => c.X), corners.Max(c => c.X));
            if (corners.Max(c => c.Y) < 0f || right < -Side || left > Side || right - left > 1f)
            {
                continue;
            }

            for (var c = Math.Max(0, (int)MathF.Ceiling((left + Side) / Step)); c < Columns && (c * Step) - Side <= right; c++)
            {
                var x = (c * Step) - Side;
                var (low, high) = (float.MaxValue, float.MinValue);
                for (var e = 0; e < 3; e++)
                {
                    var (a, b) = (corners[e], corners[(e + 1) % 3]);
                    if ((a.X <= x && b.X >= x) || (b.X <= x && a.X >= x))
                    {
                        var y = MathF.Abs(b.X - a.X) < 1e-6f ? a.Y : a.Y + ((b.Y - a.Y) * (x - a.X) / (b.X - a.X));
                        (low, high) = (MathF.Min(low, y), MathF.Max(high, y));
                    }
                }

                if (high >= 0f)
                {
                    rim[c] = MathF.Min(rim[c], MathF.Max(0f, low));
                }
            }
        }

        // Without fabric above or below every part of the eye there is nothing to pull towards it.
        for (var c = 0; c < Columns; c++)
        {
            if (MathF.Abs((c * Step) - Side) < ClosedFrom && rim[c] >= Highest)
            {
                return null;
            }
        }

        return rim;
    }

    private static Vector3 Move(Vector3 point, float[] above, float[] below)
    {
        var (across, up, radius) = Angles(point);
        if (radius < 0.02f || MathF.Abs(across) >= Side - Step)
        {
            return point;
        }

        var distance = up - EyeHeight;
        var sign = distance >= 0f ? 1f : -1f;
        distance = MathF.Abs(distance);
        var rims = sign > 0f ? above : below;
        var column = (across + Side) / Step;
        var c = Math.Min((int)column, Columns - 2);
        var rim = rims[c] + ((rims[c + 1] - rims[c]) * (column - c));
        var open = Math.Clamp((ClosedFrom - MathF.Abs(across)) / (ClosedFrom - FullUntil), 0f, 1f);
        var target = (sign > 0f ? Upper : Lower) * MathF.Sqrt(open);
        if (rim <= target || rim >= Highest || distance >= rim + Stretch)
        {
            return point;
        }

        var moved = distance <= rim ? distance * target / rim : target + ((distance - rim) * (rim + Stretch - target) / Stretch);
        var before = Direction(across, up);
        var after = Direction(across, EyeHeight + (sign * moved));
        var height = Math.Clamp(radius - HeadShape.Radius(before), 0.002f, 0.008f);
        return DirectionMap.Center + (after * (HeadShape.Radius(after) + height));
    }

    private static (float Across, float Up, float Radius) Angles(Vector3 point)
    {
        var offset = point - DirectionMap.Center;
        var radius = offset.Length();
        return radius < 1e-4f ? (0f, 0f, 0f) : (MathF.Atan2(offset.X, offset.Z), MathF.Asin(Math.Clamp(offset.Y / radius, -1f, 1f)), radius);
    }

    private static Vector3 Direction(float across, float up) =>
        new(MathF.Cos(up) * MathF.Sin(across), MathF.Sin(up), MathF.Cos(up) * MathF.Cos(across));
}
