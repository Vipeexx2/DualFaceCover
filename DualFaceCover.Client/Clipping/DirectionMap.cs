#nullable enable annotations
#nullable disable warnings
using System;
using System.Numerics;

namespace DualFaceCover.Client.Clipping;

/// <summary>A value for every direction around the head: the sphere folded onto a square grid (octahedral mapping).</summary>
internal sealed class DirectionMap
{
    public const int Size = 128;
    public const int Count = Size * Size;

    /// <summary>Middle of the head in the head bone's space (y up, z towards the face).</summary>
    public static readonly Vector3 Center = new(0f, 0.07f, 0.025f);

    public static readonly Vector3[] Directions = new Vector3[Count];
    public static readonly int[] Neighbours = new int[Count * 8];
    public static readonly float[] Angles = new float[Count * 8];

    public readonly float[] Values = new float[Count];

    static DirectionMap()
    {
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                Directions[(y * Size) + x] = Unfold(((x + 0.5f) / Size * 2f) - 1f, ((y + 0.5f) / Size * 2f) - 1f);
            }
        }

        for (var i = 0; i < Count; i++)
        {
            var slot = i * 8;
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0)
                    {
                        continue;
                    }

                    var other = Wrap((i % Size) + dx, (i / Size) + dy);
                    Neighbours[slot] = other;
                    Angles[slot++] = MathF.Acos(Math.Clamp(Vector3.Dot(Directions[i], Directions[other]), -1f, 1f));
                }
            }
        }
    }

    public DirectionMap(float value = 0f) => Array.Fill(Values, value);

    public static int IndexOf(Vector3 direction)
    {
        var (u, v) = Fold(direction);
        return Wrap((int)MathF.Floor(u), (int)MathF.Floor(v));
    }

    /// <summary>Blends the four nearest cells.</summary>
    public float Sample(Vector3 direction)
    {
        var (u, v) = Fold(direction);
        u -= 0.5f;
        v -= 0.5f;
        var x = (int)MathF.Floor(u);
        var y = (int)MathF.Floor(v);
        var fx = u - x;
        var fy = v - y;
        var top = (Values[Wrap(x, y)] * (1 - fx)) + (Values[Wrap(x + 1, y)] * fx);
        var bottom = (Values[Wrap(x, y + 1)] * (1 - fx)) + (Values[Wrap(x + 1, y + 1)] * fx);
        return (top * (1 - fy)) + (bottom * fy);
    }

    /// <summary>Records how far a surface reaches in every direction it covers.</summary>
    public void AddSurface(Vector3[] points, int[] triangles)
    {
        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            var a = points[triangles[t]] - Center;
            var b = points[triangles[t + 1]] - Center;
            var c = points[triangles[t + 2]] - Center;
            var longest = MathF.Sqrt(MathF.Max((a - b).LengthSquared(), MathF.Max((b - c).LengthSquared(), (c - a).LengthSquared())));
            var nearest = MathF.Max(0.03f, MathF.Min(a.Length(), MathF.Min(b.Length(), c.Length())));
            var steps = Math.Clamp((int)MathF.Ceiling(longest / (nearest * 0.012f)), 1, 160);
            for (var i = 0; i <= steps; i++)
            {
                for (var j = 0; j <= steps - i; j++)
                {
                    var p = a + ((b - a) * ((float)i / steps)) + ((c - a) * ((float)j / steps));
                    var radius = p.Length();
                    if (radius < 0.005f)
                    {
                        continue;
                    }

                    var index = IndexOf(p / radius);
                    if (radius > Values[index])
                    {
                        Values[index] = radius;
                    }
                }
            }
        }
    }

    private static Vector3 Unfold(float u, float v)
    {
        var d = new Vector3(u, v, 1f - MathF.Abs(u) - MathF.Abs(v));
        if (d.Z < 0f)
        {
            d = new Vector3((1f - MathF.Abs(v)) * Sign(u), (1f - MathF.Abs(u)) * Sign(v), d.Z);
        }

        return Vector3.Normalize(d);
    }

    private static (float U, float V) Fold(Vector3 d)
    {
        d /= MathF.Abs(d.X) + MathF.Abs(d.Y) + MathF.Abs(d.Z);
        var (u, v) = d.Z >= 0f ? (d.X, d.Y) : ((1f - MathF.Abs(d.Y)) * Sign(d.X), (1f - MathF.Abs(d.X)) * Sign(d.Y));
        return ((u + 1f) * 0.5f * Size, (v + 1f) * 0.5f * Size);
    }

    private static float Sign(float value) => value >= 0f ? 1f : -1f;

    // Stepping over an edge of the square lands on the mirrored spot of that same edge.
    private static int Wrap(int x, int y)
    {
        if (x < 0 || x >= Size)
        {
            x = x < 0 ? -1 - x : (2 * Size) - 1 - x;
            y = Size - 1 - y;
        }

        if (y < 0 || y >= Size)
        {
            y = y < 0 ? -1 - y : (2 * Size) - 1 - y;
            x = Size - 1 - x;
        }

        return (Math.Clamp(y, 0, Size - 1) * Size) + Math.Clamp(x, 0, Size - 1);
    }
}
