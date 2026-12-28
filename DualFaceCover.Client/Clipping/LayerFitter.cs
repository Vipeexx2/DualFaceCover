#nullable enable annotations
#nullable disable warnings
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DualFaceCover.Client.Clipping;

/// <summary>One mesh of a worn item, in the head bone's space.</summary>
public sealed class LayerPart
{
    public Vector3[] Points = Array.Empty<Vector3>();
    public int[] Triangles = Array.Empty<int>();
    public bool Moved;

    internal float[] Reach = Array.Empty<float>();
    internal bool[] Solid = Array.Empty<bool>();
}

/// <summary>One worn item. A helmet's face shield and other attachments belong to the helmet.</summary>
public sealed class Layer
{
    public string Name = "";

    /// <summary>Armored helmets go over everything else, except face covers that reach far past them.</summary>
    public bool IsHelmet;

    public bool IsFaceCover;

    public List<LayerPart> Parts = new();

    internal DirectionMap Reach = new();
    internal bool[] Solid = Array.Empty<bool>();
}

/// <summary>
/// Stacks head gear in layers. The item that reaches furthest out stays as it is, and whatever is worn under it is pulled
/// towards the head just far enough to stay below it. Parts the outer item does not cover keep their shape.
/// </summary>
public static class LayerFitter
{
    private const float Gap = 0.003f;

    /// <summary>Space kept above the skin wherever the item stays visible.</summary>
    private const float SkinRoom = 0.006f;

    /// <summary>The least space above the skin, for parts that are squeezed under something else.</summary>
    private const float SkinGap = 0.0015f;

    /// <summary>The same for a mask over a helmet: only its shell counts, its headband may run through the helmet.</summary>
    private const float ThinAngleOverHelmet = 0.2f;

    /// <summary>A face cover standing well off the face over this share of all directions is bulky, such as a welding mask.</summary>
    private const float Bulky = 0.055f;

    /// <summary>A bulky face cover goes over the helmet if it would stick out of it over this share of all directions.</summary>
    private const float SticksOut = 0.008f;

    /// <summary>Straps, bands and microphones narrower than about twice this angle do not count as covering anything.</summary>
    private const float ThinAngle = 0.14f;

    /// <summary>How quickly the pull fades out past the edge of the outer item, per radian.</summary>
    private const float Fade = 1.5f;

    /// <summary>How far a strap may be raised to lie on top of what is worn under it. Anything deeper runs underneath on purpose.</summary>
    private const float MaxLift = 0.022f;

    /// <summary>How quickly a raised strap comes back down, in metres per radian.</summary>
    private const float LiftFade = 0.05f;

    /// <summary>Raising fades out between these heights (chin to neck), where a collar belongs over the straps.</summary>
    private const float LiftFull = -0.085f;
    private const float LiftNone = -0.11f;

    /// <summary>Fabric is kept above the skin down to here, just below the ears. Collars further down hang loose anyway.</summary>
    private const float SkinLowest = -0.03f;

    /// <summary>Orders the items from outermost to innermost and moves the points that would poke through.</summary>
    public static List<Layer> Fit(IEnumerable<Layer> worn)
    {
        var layers = Order(worn.Where(l => l.Parts.Count > 0).ToList());
        var cover = new DirectionMap();
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (i > 0 && Tuck(layer, cover))
            {
                Measure(layer);
            }

            for (var d = 0; d < DirectionMap.Count; d++)
            {
                // Whatever is worn under this has to stay below its innermost closed surface: under the shell, not
                // just under the lamp or visor mounted on top of it.
                var lowest = float.MaxValue;
                foreach (var part in layer.Parts)
                {
                    if (part.Solid[d])
                    {
                        lowest = MathF.Min(lowest, part.Reach[d]);
                    }
                }

                if (lowest == float.MaxValue && layer.Solid[d])
                {
                    lowest = layer.Reach.Values[d];
                }

                if (lowest < float.MaxValue)
                {
                    cover.Values[d] = cover.Values[d] > 0f ? MathF.Min(cover.Values[d], lowest) : lowest;
                }
            }
        }

        LiftStraps(layers);
        return layers;
    }

    /// <summary>
    /// Straps are too narrow to hide a dent in the fabric below them, so nothing is tucked under them. Instead they are
    /// raised until they lie on top, inside to outside so that each item rests on the ones already placed.
    /// </summary>
    private static void LiftStraps(List<Layer> layers)
    {
        var below = new DirectionMap();
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            var layer = layers[i];
            var reach = UprightReach(layer);
            var solid = UprightSolid(layer);
            if (layer.IsFaceCover)
            {
                // Fabric has to go over the ears as well. Straps and glasses may run behind them.
                CoverSkin(layer, below);
            }

            if (i < layers.Count - 1 || layer.IsFaceCover)
            {
                // Between two corners a strap runs straight and can dip in again, hence more than one round.
                for (var round = 0; round < 4 && Lift(layer, reach, below, solid); round++)
                {
                    reach = UprightReach(layer);
                }
            }

            for (var d = 0; d < DirectionMap.Count; d++)
            {
                below.Values[d] = MathF.Max(below.Values[d], reach.Values[d]);
            }
        }
    }

    private static void CoverSkin(Layer layer, DirectionMap below)
    {
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            var direction = DirectionMap.Directions[d];
            var skin = DirectionMap.Center + (direction * HeadShape.Radius(direction));
            if (layer.Solid[d] && skin.Y > SkinLowest && Cell(skin, out var cell, out var radius))
            {
                below.Values[cell] = MathF.Max(below.Values[cell], radius);
            }
        }
    }

    private static bool[] UprightSolid(Layer layer)
    {
        var solid = new bool[DirectionMap.Count];
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            if (layer.Solid[d] && Cell(DirectionMap.Center + (DirectionMap.Directions[d] * layer.Reach.Values[d]), out var cell, out _))
            {
                solid[cell] = true;
            }
        }

        return solid;
    }

    private static bool Cell(Vector3 point, out int cell, out float radius)
    {
        var offset = Upright(point) - DirectionMap.Center;
        radius = offset.Length();
        cell = radius < 0.005f ? 0 : DirectionMap.IndexOf(offset / radius);
        return radius >= 0.005f;
    }

    private static DirectionMap UprightReach(Layer layer)
    {
        var reach = new DirectionMap();
        foreach (var part in layer.Parts)
        {
            reach.AddSurface(Array.ConvertAll(part.Points, Upright), part.Triangles);
        }

        return reach;
    }

    /// <summary>
    /// Bends space so that below the middle of the head, directions run level instead of diagonally down. Seen from the
    /// middle of the head, a strap at the neck would otherwise seem to lie below the collar further down.
    /// </summary>
    private static Vector3 Upright(Vector3 point)
    {
        var offset = point - DirectionMap.Center;
        if (offset.Y >= 0f)
        {
            return point;
        }

        var level = new Vector3(offset.X, 0f, offset.Z);
        var radius = level.Length();
        if (radius < 0.005f)
        {
            return DirectionMap.Center;
        }

        var angle = MathF.Max(offset.Y / 0.14f, -1.5f);
        return DirectionMap.Center + (level * MathF.Cos(angle)) + new Vector3(0f, MathF.Sin(angle) * radius, 0f);
    }

    private static bool Lift(Layer layer, DirectionMap reach, DirectionMap below, bool[] solid)
    {
        var lift = new DirectionMap();
        var needed = false;
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            // Only the straps of a helmet give way, never its shell.
            if (reach.Values[d] <= 0f || below.Values[d] <= 0f || (layer.IsHelmet && solid[d]))
            {
                continue;
            }

            var highest = below.Values[d];
            for (var n = d * 8; n < (d * 8) + 8; n++)
            {
                highest = MathF.Max(highest, below.Values[DirectionMap.Neighbours[n]]);
            }

            var missing = highest + (Gap * 0.5f) - reach.Values[d];
            // Close is fine, just like when tucking in.
            if (missing > Gap * 0.2f && missing < 2f * MaxLift)
            {
                // Stored negative, because Spread lets low values flow outwards.
                lift.Values[d] = -MathF.Min(missing, (2f * MaxLift) - missing);
                needed = true;
            }
        }

        if (!needed)
        {
            return false;
        }

        Spread(lift, LiftFade);
        var moved = false;
        foreach (var part in layer.Parts)
        {
            var points = (Vector3[])part.Points.Clone();
            for (var i = 0; i < points.Length; i++)
            {
                var direction = Upright(points[i]) - DirectionMap.Center;
                var outward = points[i] - new Vector3(0f, MathF.Min(points[i].Y, DirectionMap.Center.Y), DirectionMap.Center.Z);
                if (direction.Length() < 0.005f || outward.Length() < 0.005f)
                {
                    continue;
                }

                var share = Math.Clamp((points[i].Y - LiftNone) / (LiftFull - LiftNone), 0f, 1f);
                var amount = -lift.Sample(Vector3.Normalize(direction)) * share;
                if (amount >= 0.0001f)
                {
                    points[i] += Vector3.Normalize(outward) * amount;
                    part.Moved = moved = true;
                }
            }

            part.Points = points;
        }

        return moved;
    }

    private static List<Layer> Order(List<Layer> layers)
    {
        layers.ForEach(l => Measure(l));
        var oversized = layers.Where(l => IsOversized(l, layers)).ToList();
        oversized.ForEach(l => Measure(l, ThinAngleOverHelmet));
        var wins = layers.ToDictionary(l => l, a => layers.Count(b => a != b && GoesOver(a, b)));
        return layers.OrderByDescending(oversized.Contains).ThenByDescending(l => l.IsHelmet).ThenByDescending(l => wins[l]).ToList();
    }

    private static bool IsOversized(Layer cover, List<Layer> all)
    {
        if (!cover.IsFaceCover || !all.Any(l => l.IsHelmet))
        {
            return false;
        }

        var bulky = Enumerable.Range(0, DirectionMap.Count)
            .Where(d => cover.Solid[d] && cover.Reach.Values[d] > HeadShape.Radius(DirectionMap.Directions[d]) + 0.045f)
            .ToList();
        return bulky.Count > Bulky * DirectionMap.Count
            && all.Where(l => l.IsHelmet).All(l => bulky.Count(d => l.Solid[d] && cover.Reach.Values[d] > l.Reach.Values[d] + 0.012f) > SticksOut * DirectionMap.Count);
    }

    private static bool GoesOver(Layer a, Layer b)
    {
        var (over, under) = (Strain(a, b), Strain(b, a));
        return MathF.Abs(over - under) > 1e-4f ? over < under : Lead(a, b) > 0f;
    }

    private static float Strain(Layer outer, Layer inner)
    {
        var strain = 0f;
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            var room = outer.Reach.Values[d] - Gap;
            if (outer.Solid[d] && inner.Reach.Values[d] > room)
            {
                var skin = HeadShape.Radius(DirectionMap.Directions[d]) + 0.001f;
                strain += inner.Reach.Values[d] - room + (3f * MathF.Max(0f, skin - room));
            }
        }

        return strain;
    }

    /// <summary>How much further a reaches than b, on average, where both are.</summary>
    internal static float Lead(Layer a, Layer b)
    {
        var difference = 0f;
        var shared = 0;
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            if (a.Reach.Values[d] > 0f && b.Reach.Values[d] > 0f)
            {
                difference += a.Reach.Values[d] - b.Reach.Values[d];
                shared++;
            }
        }

        return shared == 0 ? 0f : difference / shared;
    }

    private static void Measure(Layer layer, float thin = ThinAngle)
    {
        layer.Reach = new DirectionMap();
        foreach (var part in layer.Parts)
        {
            var reach = new DirectionMap();
            reach.AddSurface(part.Points, part.Triangles);
            part.Reach = reach.Values;
            part.Solid = WithoutThinParts(reach.Values, thin);
            for (var d = 0; d < DirectionMap.Count; d++)
            {
                layer.Reach.Values[d] = MathF.Max(layer.Reach.Values[d], reach.Values[d]);
            }
        }

        layer.Solid = layer.Parts.Count == 1 ? layer.Parts[0].Solid : WithoutThinParts(layer.Reach.Values, thin);
    }

    /// <summary>Shrinking and growing the covered area again removes anything thin, such as chin straps and headbands.</summary>
    private static bool[] WithoutThinParts(float[] reach, float thin)
    {
        var covered = reach.Select(v => v > 0f).ToArray();
        var solid = Grow(Grow(covered, false, thin), true, thin);
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            solid[d] &= covered[d];
        }

        return solid;
    }

    /// <summary>Marks everything within the given angle of a cell that has the value.</summary>
    private static bool[] Grow(bool[] cells, bool value, float angle)
    {
        var distance = new DirectionMap(float.MaxValue);
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            if (cells[d] == value)
            {
                distance.Values[d] = 0f;
            }
        }

        Spread(distance, 1f);
        return distance.Values.Select(v => v <= angle ? value : !value).ToArray();
    }

    /// <summary>Lets low values flow outwards, rising with the angle travelled.</summary>
    private static void Spread(DirectionMap map, float rise)
    {
        for (var changed = true; changed;)
        {
            changed = false;
            for (var pass = 0; pass < 2; pass++)
            {
                for (var step = 0; step < DirectionMap.Count; step++)
                {
                    var d = pass == 0 ? step : DirectionMap.Count - 1 - step;
                    var best = map.Values[d];
                    for (var n = d * 8; n < (d * 8) + 8; n++)
                    {
                        best = MathF.Min(best, map.Values[DirectionMap.Neighbours[n]] + (rise * DirectionMap.Angles[n]));
                    }

                    if (best < map.Values[d] - 1e-5f)
                    {
                        map.Values[d] = best;
                        changed = true;
                    }
                }
            }
        }
    }

    private static bool Tuck(Layer layer, DirectionMap cover)
    {
        // How much of its reach the item may keep in each direction. 1 = leave as it is.
        var keep = new DirectionMap(1f);
        var reach = new DirectionMap();
        var covered = new DirectionMap();
        var needed = false;
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            var highest = layer.Reach.Values[d];
            var lowest = cover.Values[d] > 0f ? cover.Values[d] : float.MaxValue;
            for (var n = d * 8; n < (d * 8) + 8; n++)
            {
                var other = DirectionMap.Neighbours[n];
                highest = MathF.Max(highest, layer.Reach.Values[other]);
                if (cover.Values[other] > 0f)
                {
                    lowest = MathF.Min(lowest, cover.Values[other]);
                }
            }

            reach.Values[d] = highest;
            if (cover.Values[d] <= 0f)
            {
                continue;
            }

            covered.Values[d] = 1f;
            // Close is fine, only what really comes through has to move.
            if (highest > lowest - (Gap * 0.2f))
            {
                keep.Values[d] = MathF.Max(0.2f, (lowest - Gap) / highest);
                needed = true;
            }
        }

        if (!needed)
        {
            return false;
        }

        Spread(keep, Fade);
        foreach (var part in layer.Parts)
        {
            var moved = new Vector3[part.Points.Length];
            for (var i = 0; i < moved.Length; i++)
            {
                moved[i] = Pull(part.Points[i]);
                part.Moved |= moved[i] != part.Points[i];
            }

            for (var round = 0; round < 4 && Flatten(part.Points, moved, part.Triangles); round++)
            {
                part.Moved = true;
            }

            part.Points = moved;
        }

        return true;

        // A large triangle can still cut through a small outer item between its corners, so pull the corners further in.
        bool Flatten(Vector3[] original, Vector3[] points, int[] triangles)
        {
            // Corners at the same spot must move together, or the surface tears along its seams.
            var pull = new Dictionary<Vector3, float>();
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var (i, j, k) = (triangles[t], triangles[t + 1], triangles[t + 2]);
                var a = points[i] - DirectionMap.Center;
                var b = points[j] - DirectionMap.Center;
                var c = points[k] - DirectionMap.Center;
                var longest = MathF.Sqrt(MathF.Max((a - b).LengthSquared(), MathF.Max((b - c).LengthSquared(), (c - a).LengthSquared())));
                var steps = Math.Clamp((int)MathF.Ceiling(longest / 0.004f), 1, 24);
                var worst = 1f;
                for (var u = 0; u <= steps; u++)
                {
                    for (var v = 0; v <= steps - u; v++)
                    {
                        var p = a + ((b - a) * ((float)u / steps)) + ((c - a) * ((float)v / steps));
                        var radius = p.Length();
                        if (radius < 0.005f)
                        {
                            continue;
                        }

                        var limit = cover.Values[DirectionMap.IndexOf(p / radius)];
                        if (limit > 0f && radius > limit - (Gap * 0.1f))
                        {
                            worst = MathF.Min(worst, (limit - (Gap * 0.4f)) / radius);
                        }
                    }
                }

                if (worst < 1f)
                {
                    Lower(original[i], worst);
                    Lower(original[j], worst);
                    Lower(original[k], worst);
                }
            }

            if (pull.Count == 0)
            {
                return false;
            }

            for (var i = 0; i < points.Length; i++)
            {
                if (!pull.TryGetValue(original[i], out var share))
                {
                    continue;
                }

                var offset = points[i] - DirectionMap.Center;
                var radius = offset.Length();
                if (radius < 0.005f)
                {
                    continue;
                }

                var direction = offset / radius;
                var target = radius * MathF.Max(share, 0.5f);
                // Never drag a corner into the head just because the far end of its triangle has to move.
                var above = cover.Values[DirectionMap.IndexOf(direction)];
                var floor = HeadShape.Radius(direction) + 0.004f;
                if (above > 0f)
                {
                    floor = MathF.Min(floor, above - (Gap * 0.4f));
                }

                floor = MathF.Max(floor, HeadShape.Radius(direction) + SkinGap);

                target = MathF.Max(target, MathF.Min(radius, floor));

                points[i] = DirectionMap.Center + (direction * target);
            }

            return true;

            void Lower(Vector3 corner, float share) =>
                pull[corner] = pull.TryGetValue(corner, out var known) ? MathF.Min(known, share) : share;
        }

        Vector3 Pull(Vector3 point)
        {
            var offset = point - DirectionMap.Center;
            var radius = offset.Length();
            if (radius < 0.005f)
            {
                return point;
            }

            var direction = offset / radius;
            var share = keep.Sample(direction);
            if (share > 0.9995f)
            {
                return point;
            }

            var top = MathF.Max(radius, reach.Sample(direction));
            var limit = top * share;
            var skin = HeadShape.Radius(direction);
            float target;
            var hidden = covered.Sample(direction) > 0.5f;
            if (!hidden)
            {
                limit = MathF.Max(limit, MathF.Min(top, skin + SkinRoom));
            }
            else
            {
                // Never into the skin. If that leaves too little room, the outer item is raised afterwards.
                limit = MathF.Max(limit, MathF.Min(top, skin + SkinGap));
            }

            if (limit > skin + 0.001f)
            {
                // Squeeze only what is above the skin, so the inside of the item does not sink into the face.
                target = radius <= skin ? radius : skin + ((radius - skin) * (limit - skin) / (top - skin));
            }
            else
            {
                target = radius;
            }

            return DirectionMap.Center + (direction * target);
        }
    }
}
