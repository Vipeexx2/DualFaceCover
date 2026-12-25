using System.Numerics;

namespace DualFaceCover.Client;

/// <summary>
/// Makes a mask sit on top of the fabric (balaclava, shemagh) worn under it. Where the mask fully covers the fabric,
/// the fabric is pressed in below it. Along edges, eye holes and straps that would expose skin, so there the mask is
/// lifted over the fabric instead. Everything else stays untouched.
/// Pure geometry, no Unity: all input is in head space, in metres (-X up, +Y forward).
/// </summary>
internal static class MaskFitter
{
    /// <summary>How far above the mask's surface fabric can be and still count as poking through.</summary>
    private const float Reach = 0.03f;

    /// <summary>Gap left between the mask's outer surface and the fabric.</summary>
    private const float Clearance = 0.0015f;

    private const float MaxPressCovered = 0.025f;
    private const float MaxPressAtEdge = 0.001f;
    private const float CoverRadius = 0.009f;
    private const float MaxLift = 0.02f;

    /// <summary>Only fabric further forward than this is pressed in.</summary>
    private const float FaceStart = 0.045f;

    /// <summary>Steepest dent or bump, so that changes fade out instead of leaving spikes.</summary>
    private const float Slope = 0.6f;

    /// <summary>Changes fade out between these heights (chin to neck); a collar just stays over the mask there.</summary>
    private const float HeadEnd = 0.065f;
    private const float NeckStart = 0.085f;

    /// <summary>Only a strap reaches this far behind the head's middle.</summary>
    private const float StrapReach = -0.055f;

    private const float StrapFront = 0.085f;
    private const float StrapBack = 0.06f;

    private const int Passes = 6;

    public readonly record struct Surface(Vector3[] Vertices, Vector3[] Normals, int[] Triangles);

    /// <summary>
    /// Fits every fabric mesh and every mask mesh (the detail levels and body variants of one item each).
    /// Entries are null where nothing had to change.
    /// </summary>
    public static (Vector3[]?[] Fabrics, Vector3[]?[] Masks) Fit(IReadOnlyList<Surface> fabrics, IReadOnlyList<Surface> masks)
    {
        var maskGrids = masks.Select(m => new TriangleGrid(m.Vertices, Wind(m))).ToArray();
        var pressed = fabrics.Select(f => Press(f, maskGrids)).ToArray();
        var fabricGrids = fabrics.Select((f, i) => new TriangleGrid(pressed[i] ?? f.Vertices, f.Triangles)).ToArray();
        var fabricPoints = fabrics.SelectMany((f, i) => Points(pressed[i] ?? f.Vertices, f.Triangles)).ToArray();
        return (pressed, masks.Select(m => Lift(m, fabricGrids, fabricPoints, HeadShare)).ToArray());
    }

    /// <summary>
    /// Lays the strap of goggles over everything worn under it. The goggles themselves keep their shape, and so do
    /// glasses, whose arms belong under a mask. Entries are null where nothing had to change.
    /// </summary>
    public static Vector3[]?[] FitStraps(IReadOnlyList<Surface> eyewear, IReadOnlyList<Surface> layers)
    {
        if (!eyewear.Any(e => e.Vertices.Any(v => v.Y < StrapReach)))
        {
            return new Vector3[]?[eyewear.Count];
        }

        var grids = layers.Select(l => new TriangleGrid(l.Vertices, l.Triangles)).ToArray();
        var points = layers.SelectMany(l => Points(l.Vertices, l.Triangles)).ToArray();
        return eyewear.Select(e => Lift(e, grids, points, StrapShare)).ToArray();
    }

    /// <summary>1 behind the temples, 0 at the goggles' frame.</summary>
    private static float StrapShare(Vector3 point)
    {
        return Math.Clamp((StrapFront - point.Y) / (StrapFront - StrapBack), 0f, 1f);
    }

    private static Vector3[]? Press(Surface fabric, TriangleGrid[] masks)
    {
        var shape = new Welded(fabric.Vertices, fabric.Triangles);
        var covered = shape.Home.Select((p, i) => IsCovered(p, shape.Out[i], masks)).ToArray();
        var limit = shape.Home.Select((p, i) => (covered[i] ? MaxPressCovered : MaxPressAtEdge) * HeadShare(p)).ToArray();
        for (var t = 0; t < shape.Triangles.Length; t += 3)
        {
            // A triangle reaching past the mask's edge must not be pulled in by its covered corners.
            int a = shape.Triangles[t], b = shape.Triangles[t + 1], c = shape.Triangles[t + 2];
            if (!(covered[a] && covered[b] && covered[c]))
            {
                limit[a] = MathF.Min(limit[a], MaxPressAtEdge);
                limit[b] = MathF.Min(limit[b], MaxPressAtEdge);
                limit[c] = MathF.Min(limit[c], MaxPressAtEdge);
            }
        }

        var depth = new float[shape.Count];
        for (var pass = 0; pass < Passes; pass++)
        {
            var changed = false;
            foreach (var mask in masks)
            {
                shape.ForSamples(depth, -1f, (point, outward, a, b, c) =>
                {
                    var over = mask.Cast(point + outward * Clearance, -outward, Reach, outward, out _);
                    if (over <= 0.0001f)
                    {
                        return;
                    }

                    changed |= Raise(depth, limit, a, over) | Raise(depth, limit, b, over) | Raise(depth, limit, c, over);
                });
            }

            if (!changed)
            {
                break;
            }
        }

        shape.Soften(depth, limit);
        return shape.Apply(depth, -1f);
    }

    /// <summary>1 on the head, 0 on the neck.</summary>
    private static float HeadShare(Vector3 point)
    {
        return Math.Clamp((NeckStart - point.X) / (NeckStart - HeadEnd), 0f, 1f);
    }

    /// <summary>Whether every mask mesh covers the point and its whole neighbourhood.</summary>
    private static bool IsCovered(Vector3 point, Vector3 outward, TriangleGrid[] masks)
    {
        // Behind the face there are only straps, and they are too narrow to hide a dent.
        if (point.Y < FaceStart)
        {
            return false;
        }

        var side = SafeNormalize(Vector3.Cross(outward, MathF.Abs(outward.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY));
        var up = Vector3.Cross(outward, side);
        for (var i = 0; i < 12; i++)
        {
            float sin = MathF.Sin(i * MathF.PI / 6f), cos = MathF.Cos(i * MathF.PI / 6f);
            var probe = point + (side * cos + up * sin) * CoverRadius * (i % 2 == 0 ? 1f : 0.5f);
            foreach (var mask in masks)
            {
                if (mask.Cast(probe + outward * 0.06f, -outward, 0.06f + Reach, outward, out _) < 0f)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static Vector3[]? Lift(Surface mask, TriangleGrid[] fabrics, (Vector3 Point, Vector3 Out)[] fabricPoints, Func<Vector3, float> share)
    {
        var shape = new Welded(mask.Vertices, Wind(mask));
        var limit = shape.Home.Select(p => MaxLift * share(p)).ToArray();
        var height = new float[shape.Count];
        for (var pass = 0; pass < Passes; pass++)
        {
            var changed = false;
            foreach (var fabric in fabrics)
            {
                shape.ForSamples(height, 1f, (point, outward, a, b, c) =>
                {
                    var under = fabric.Cast(point - outward * Clearance, outward, Reach, null, out _);
                    if (under <= 0.0001f)
                    {
                        return;
                    }

                    changed |= Raise(height, limit, a, under) | Raise(height, limit, b, under) | Raise(height, limit, c, under);
                });
            }

            // Fabric corners that stick out through the middle of a large mask triangle.
            var grid = new TriangleGrid(shape.Moved(height, 1f), shape.Triangles);
            foreach (var (point, outward) in fabricPoints)
            {
                var over = grid.Cast(point + outward * Clearance, -outward, Reach, outward, out var t);
                if (over > 0.0001f)
                {
                    for (var k = 0; k < 3; k++)
                    {
                        changed |= Raise(height, limit, shape.Triangles[t * 3 + k], over);
                    }
                }
            }

            shape.Soften(height, limit);
            if (!changed)
            {
                break;
            }
        }

        shape.EvenOut(height, limit);
        return shape.Apply(height, 1f);
    }

    private static bool Raise(float[] amount, float[] limit, int index, float by)
    {
        if (index < 0)
        {
            return false;
        }

        var next = MathF.Min(amount[index] + by * 0.6f, limit[index]);
        if (next <= amount[index] + 0.00005f)
        {
            return false;
        }

        amount[index] = next;
        return true;
    }

    private static IEnumerable<(Vector3, Vector3)> Points(Vector3[] vertices, int[] triangles)
    {
        for (var t = 0; t < triangles.Length; t += 3)
        {
            var centre = (vertices[triangles[t]] + vertices[triangles[t + 1]] + vertices[triangles[t + 2]]) / 3f;
            yield return (centre, Outward(centre));
        }

        foreach (var vertex in vertices)
        {
            yield return (vertex, Outward(vertex));
        }
    }

    /// <summary>A mesh whose texture seams are joined, so both sides of a seam always move together.</summary>
    private sealed class Welded
    {
        private readonly int[] _group;

        public Welded(Vector3[] vertices, int[] triangles)
        {
            _group = WeldGroups(vertices, out var count);
            Home = new Vector3[count];
            for (var i = 0; i < vertices.Length; i++)
            {
                Home[_group[i]] = vertices[i];
            }

            Out = Home.Select(Outward).ToArray();
            Triangles = triangles.Select(i => _group[i]).ToArray();
        }

        public int Count => Home.Length;
        public Vector3[] Home { get; }
        public Vector3[] Out { get; }
        public int[] Triangles { get; }

        public Vector3[] Moved(float[] amount, float sign)
        {
            return Home.Select((p, i) => p + Out[i] * (sign * amount[i])).ToArray();
        }

        public void ForSamples(float[] amount, float sign, Action<Vector3, Vector3, int, int, int> action)
        {
            for (var i = 0; i < Count; i++)
            {
                action(Home[i] + Out[i] * (sign * amount[i]), Out[i], i, -1, -1);
            }

            for (var t = 0; t < Triangles.Length; t += 3)
            {
                int a = Triangles[t], b = Triangles[t + 1], c = Triangles[t + 2];
                Vector3 pa = Home[a] + Out[a] * (sign * amount[a]), pb = Home[b] + Out[b] * (sign * amount[b]), pc = Home[c] + Out[c] * (sign * amount[c]);
                var centre = (pa + pb + pc) / 3f;
                action(centre, Outward(centre), a, b, c);
            }
        }

        /// <summary>Spreads each value to its surroundings, fading with distance, without passing the limits.</summary>
        public void Soften(float[] amount, float[] limit)
        {
            const float cell = 0.01f;
            var peaks = new Dictionary<long, List<int>>();
            for (var i = 0; i < Count; i++)
            {
                if (amount[i] > 0f)
                {
                    var key = Cells.Key(Cells.Index(Home[i].X, cell), Cells.Index(Home[i].Y, cell), Cells.Index(Home[i].Z, cell));
                    if (!peaks.TryGetValue(key, out var list))
                    {
                        peaks[key] = list = new List<int>();
                    }

                    list.Add(i);
                }
            }

            if (peaks.Count == 0)
            {
                return;
            }

            var source = (float[])amount.Clone();
            for (var i = 0; i < Count; i++)
            {
                int x = Cells.Index(Home[i].X, cell), y = Cells.Index(Home[i].Y, cell), z = Cells.Index(Home[i].Z, cell);
                for (var dx = -2; dx <= 2; dx++)
                for (var dy = -2; dy <= 2; dy++)
                for (var dz = -2; dz <= 2; dz++)
                {
                    if (!peaks.TryGetValue(Cells.Key(x + dx, y + dy, z + dz), out var list))
                    {
                        continue;
                    }

                    foreach (var p in list)
                    {
                        var spread = source[p] - Slope * Vector3.Distance(Home[i], Home[p]);
                        if (spread > amount[i])
                        {
                            amount[i] = MathF.Max(amount[i], MathF.Min(limit[i], spread));
                        }
                    }
                }
            }
        }

        /// <summary>Raises dips between bumps to the height around them, so a smooth mask stays smooth. Never lowers anything.</summary>
        public void EvenOut(float[] amount, float[] limit)
        {
            for (var pass = 0; pass < 12; pass++)
            {
                var sum = new float[Count];
                var neighbours = new int[Count];
                for (var t = 0; t < Triangles.Length; t += 3)
                {
                    for (var k = 0; k < 3; k++)
                    {
                        int from = Triangles[t + k], to = Triangles[t + (k + 1) % 3];
                        sum[from] += amount[to];
                        sum[to] += amount[from];
                        neighbours[from]++;
                        neighbours[to]++;
                    }
                }

                for (var i = 0; i < Count; i++)
                {
                    if (neighbours[i] > 0)
                    {
                        amount[i] = MathF.Max(amount[i], MathF.Min(limit[i], sum[i] / neighbours[i]));
                    }
                }
            }
        }

        public Vector3[]? Apply(float[] amount, float sign)
        {
            if (!amount.Any(a => a > 0f))
            {
                return null;
            }

            var moved = Moved(amount, sign);
            return _group.Select(g => moved[g]).ToArray();
        }
    }

    /// <summary>Rough outward direction: away from the axis that runs up through the neck to the middle of the skull.</summary>
    private static Vector3 Outward(Vector3 point)
    {
        var centre = new Vector3(MathF.Max(point.X, -0.08f), 0.03f, 0f);
        return SafeNormalize(point - centre);
    }

    /// <summary>Triangles reordered so that Cross(b - a, c - a) points out of the mask.</summary>
    private static int[] Wind(Surface mask)
    {
        var t = mask.Triangles;
        var sum = 0f;
        for (var i = 0; i < t.Length; i += 3)
        {
            var a = mask.Vertices[t[i]];
            var face = Vector3.Cross(mask.Vertices[t[i + 1]] - a, mask.Vertices[t[i + 2]] - a);
            sum += Vector3.Dot(face, mask.Normals[t[i]] + mask.Normals[t[i + 1]] + mask.Normals[t[i + 2]]);
        }

        if (sum >= 0f)
        {
            return t;
        }

        var flipped = (int[])t.Clone();
        for (var i = 0; i < t.Length; i += 3)
        {
            (flipped[i + 1], flipped[i + 2]) = (t[i + 2], t[i + 1]);
        }

        return flipped;
    }

    private static int[] WeldGroups(Vector3[] points, out int count)
    {
        var ids = new Dictionary<long, int>();
        var group = new int[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            var key = Cells.Key((int)MathF.Round(points[i].X * 20000f), (int)MathF.Round(points[i].Y * 20000f), (int)MathF.Round(points[i].Z * 20000f));
            if (!ids.TryGetValue(key, out group[i]))
            {
                ids[key] = group[i] = ids.Count;
            }
        }

        count = ids.Count;
        return group;
    }

    private static Vector3 SafeNormalize(Vector3 v)
    {
        var length = v.Length();
        return length > 1e-12f ? v / length : Vector3.Zero;
    }

    /// <summary>
    /// Cell numbers for spatial lookups. Packed into one number, because tuple keys and MathF.Floor are very slow in the
    /// game's Mono runtime.
    /// </summary>
    private static class Cells
    {
        public static int Index(float value, float size) => Floor(value / size);

        public static int Floor(float value)
        {
            var whole = (int)value;
            return whole > value ? whole - 1 : whole;
        }

        /// <summary>Unique within a million cells either way.</summary>
        public static long Key(int x, int y, int z) => ((long)(x + 0x100000) << 42) ^ ((long)(y + 0x100000) << 21) ^ (long)(z + 0x100000);
    }

    /// <summary>Uniform grid for short ray casts against front-facing triangles.</summary>
    private sealed class TriangleGrid
    {
        private const float Cell = 0.01f;

        private readonly Face[] _faces;
        private readonly Dictionary<long, List<int>> _cells = new();
        private readonly int[] _stamp;
        private int _cast;

        private struct Face
        {
            public Vector3 A, Edge1, Edge2, Normal;
        }

        public TriangleGrid(Vector3[] vertices, int[] triangles)
        {
            _stamp = new int[triangles.Length / 3];
            _faces = new Face[_stamp.Length];
            for (var t = 0; t < _stamp.Length; t++)
            {
                Vector3 a = vertices[triangles[t * 3]], b = vertices[triangles[t * 3 + 1]], c = vertices[triangles[t * 3 + 2]];
                _faces[t] = new Face { A = a, Edge1 = b - a, Edge2 = c - a, Normal = Vector3.Cross(b - a, c - a) };

                Vector3 min = Vector3.Min(a, Vector3.Min(b, c)) / Cell, max = Vector3.Max(a, Vector3.Max(b, c)) / Cell;
                int toX = Cells.Floor(max.X), toY = Cells.Floor(max.Y), toZ = Cells.Floor(max.Z);
                for (var x = Cells.Floor(min.X); x <= toX; x++)
                for (var y = Cells.Floor(min.Y); y <= toY; y++)
                for (var z = Cells.Floor(min.Z); z <= toZ; z++)
                {
                    var key = Cells.Key(x, y, z);
                    if (!_cells.TryGetValue(key, out var list))
                    {
                        _cells[key] = list = new List<int>();
                    }

                    list.Add(t);
                }
            }
        }

        /// <summary>Distance to the nearest triangle, or -1. With <paramref name="facing"/>, only triangles turned that way count.</summary>
        public float Cast(Vector3 origin, Vector3 direction, float length, Vector3? facing, out int triangle)
        {
            _cast++;
            var best = length;
            var found = -1;
            var anySide = !facing.HasValue;
            var side = facing.GetValueOrDefault();
            var end = origin + direction * length;
            Vector3 min = Vector3.Min(origin, end) / Cell, max = Vector3.Max(origin, end) / Cell;
            int toX = Cells.Floor(max.X), toY = Cells.Floor(max.Y), toZ = Cells.Floor(max.Z);
            for (var x = Cells.Floor(min.X); x <= toX; x++)
            for (var y = Cells.Floor(min.Y); y <= toY; y++)
            for (var z = Cells.Floor(min.Z); z <= toZ; z++)
            {
                if (!_cells.TryGetValue(Cells.Key(x, y, z), out var list))
                {
                    continue;
                }

                for (var i = 0; i < list.Count; i++)
                {
                    var t = list[i];
                    if (_stamp[t] == _cast)
                    {
                        continue;
                    }

                    _stamp[t] = _cast;
                    ref readonly var face = ref _faces[t];
                    if (!anySide && Vector3.Dot(face.Normal, side) <= 0f)
                    {
                        continue;
                    }

                    var distance = Intersect(face, origin, direction);
                    if (distance >= 0f && distance < best)
                    {
                        best = distance;
                        found = t;
                    }
                }
            }

            triangle = found;
            return found < 0 ? -1f : best;
        }

        private static float Intersect(in Face face, Vector3 origin, Vector3 direction)
        {
            var p = Vector3.Cross(direction, face.Edge2);
            var det = Vector3.Dot(face.Edge1, p);
            if (MathF.Abs(det) < 1e-14f)
            {
                return -1f;
            }

            var s = (origin - face.A) / det;
            var u = Vector3.Dot(s, p);
            if (u < 0f || u > 1f)
            {
                return -1f;
            }

            var q = Vector3.Cross(s, face.Edge1);
            var v = Vector3.Dot(direction, q);
            return v < 0f || u + v > 1f ? -1f : Vector3.Dot(face.Edge2, q);
        }
    }
}
