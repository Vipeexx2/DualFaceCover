#nullable enable annotations
#nullable disable warnings
using System;
using System.Collections.Generic;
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

    public static int IndexOf(Vector3 direction) => IndexOf(direction.X, direction.Y, direction.Z);

    // Plain numbers instead of vectors here and below: SPT 4's engine is many times slower with vectors, and these run millions of times.
    // The direction may have any length.
    public static int IndexOf(double x, double y, double z)
    {
        var ax = x < 0 ? -x : x;
        var ay = y < 0 ? -y : y;
        var scale = Size * 0.5 / (ax + ay + (z < 0 ? -z : z));
        double u, v;
        if (z >= 0f)
        {
            u = (Size * 0.5) + (x * scale);
            v = (Size * 0.5) + (y * scale);
        }
        else
        {
            var across = (Size * 0.5) - (ay * scale);
            var up = (Size * 0.5) - (ax * scale);
            u = (Size * 0.5) + (x >= 0f ? across : -across);
            v = (Size * 0.5) + (y >= 0f ? up : -up);
        }

        var column = (int)u;
        var row = (int)v;
        return column < Size && row < Size && u >= 0f && v >= 0f ? (row * Size) + column : Wrap((int)Math.Floor(u), (int)Math.Floor(v));
    }

    /// <summary>Blends the four nearest cells.</summary>
    public float Sample(Vector3 direction)
    {
        var (u, v) = Fold(direction);
        u -= 0.5f;
        v -= 0.5f;
        // Never below -1, so this rounds down.
        var x = (int)(u + 1f) - 1;
        var y = (int)(v + 1f) - 1;
        var fx = u - x;
        var fy = v - y;
        if (x >= 0 && y >= 0 && x < Size - 1 && y < Size - 1)
        {
            var cell = (y * Size) + x;
            return (((Values[cell] * (1 - fx)) + (Values[cell + 1] * fx)) * (1 - fy)) + (((Values[cell + Size] * (1 - fx)) + (Values[cell + Size + 1] * fx)) * fy);
        }

        var top = (Values[Wrap(x, y)] * (1 - fx)) + (Values[Wrap(x + 1, y)] * fx);
        var bottom = (Values[Wrap(x, y + 1)] * (1 - fx)) + (Values[Wrap(x + 1, y + 1)] * fx);
        return (top * (1 - fy)) + (bottom * fy);
    }

    /// <summary>Records how far a surface reaches in every direction it covers.</summary>
    public void AddSurface(Vector3[] points, int[] triangles)
    {
        double[] corners;
        if (triangles.Length < points.Length)
        {
            // A small piece of a large item: only its own points are needed.
            corners = new double[points.Length * 4];
            foreach (var i in triangles)
            {
                Corner(points[i], corners, i * 4);
            }
        }
        else
        {
            corners = Corners(points);
        }

        AddSurface(corners, triangles, 0, triangles.Length, null);
    }

    /// <summary>The corners as seen from the middle of the head: x, y, z and the distance.</summary>
    public static double[] Corners(Vector3[] points)
    {
        var corners = new double[points.Length * 4];
        for (var i = 0; i < points.Length; i++)
        {
            Corner(points[i], corners, i * 4);
        }

        return corners;
    }

    private static void Corner(Vector3 point, double[] corners, int at)
    {
        double x = point.X - Center.X, y = point.Y - Center.Y, z = point.Z - Center.Z;
        corners[at] = x;
        corners[at + 1] = y;
        corners[at + 2] = z;
        corners[at + 3] = Math.Sqrt((x * x) + (y * y) + (z * z));
    }

    /// <summary>The same for some of the triangles. Notes each cell that was still empty, if a list is given.</summary>
    public void AddSurface(double[] corners, int[] triangles, int from, int to, List<int>? filled)
    {
        var values = Values;
        for (var t = from; t + 2 < to; t += 3)
        {
            var (i0, i1, i2) = (triangles[t] * 4, triangles[t + 1] * 4, triangles[t + 2] * 4);
            AddCorner(i0);
            AddCorner(i1);
            AddCorner(i2);
            double ax = corners[i0], ay = corners[i0 + 1], az = corners[i0 + 2];
            double bx = corners[i1] - ax, by = corners[i1 + 1] - ay, bz = corners[i1 + 2] - az;
            double cx = corners[i2] - ax, cy = corners[i2 + 1] - ay, cz = corners[i2 + 2] - az;
            double dx = cx - bx, dy = cy - by, dz = cz - bz;
            var longest = (bx * bx) + (by * by) + (bz * bz);
            var other = (cx * cx) + (cy * cy) + (cz * cz);
            longest = other > longest ? other : longest;
            other = (dx * dx) + (dy * dy) + (dz * dz);
            longest = other > longest ? other : longest;
            double r0 = corners[i0 + 3], r1 = corners[i1 + 3], r2 = corners[i2 + 3];
            var nearest = r0 < r1 ? r0 : r1;
            nearest = r2 < nearest ? r2 : nearest;
            var spacing = (nearest > 0.03 ? nearest : 0.03) * 0.012;
            if (longest <= spacing * spacing)
            {
                continue;
            }

            var steps = Math.Min((int)Math.Ceiling(Math.Sqrt(longest) / spacing), 160);
            var step = 1.0 / steps;
            for (var i = 0; i <= steps; i++)
            {
                var first = i * step;
                double rowX = ax + (bx * first), rowY = ay + (by * first), rowZ = az + (bz * first);
                for (var j = 0; j <= steps - i; j++)
                {
                    var second = j * step;
                    var x = rowX + (cx * second);
                    var y = rowY + (cy * second);
                    var z = rowZ + (cz * second);
                    var squared = (x * x) + (y * y) + (z * z);
                    if (squared < 0.005 * 0.005)
                    {
                        continue;
                    }

                    var index = IndexOf(x, y, z);
                    double known = values[index];
                    if (squared > known * known)
                    {
                        if (known <= 0)
                        {
                            filled?.Add(index);
                        }

                        values[index] = (float)Math.Sqrt(squared);
                    }
                }
            }
        }

        void AddCorner(int i)
        {
            var length = corners[i + 3];
            if (length < 0.005)
            {
                return;
            }

            var index = IndexOf(corners[i], corners[i + 1], corners[i + 2]);
            if (length > values[index])
            {
                if (values[index] <= 0f)
                {
                    filled?.Add(index);
                }

                values[index] = (float)length;
            }
        }
    }

    private static Vector3 Unfold
(float u, float v)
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
