#nullable enable annotations
#nullable disable warnings
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace DualFaceCover.Client.Clipping;

/// <summary>
/// How far one mesh reaches in every direction. It is measured in small pieces, because often only the straps have moved since
/// the last time, and then only their pieces have to be measured again.
/// </summary>
internal sealed class SurfaceReach
{
    private const int PieceSize = 64 * 3;

    /// <summary>How many processor threads may measure at the same time.</summary>
    public static volatile int Threads = 1;

    /// <summary>What was measured about items as the game made them. It is forgotten together with their points.</summary>
    public static readonly ConditionalWeakTable<Vector3[], Memory> First = new();

    /// <summary>The same with the points moved by LayerFitter.Upright.</summary>
    public static readonly ConditionalWeakTable<Vector3[], Memory> FirstUpright = new();

    private readonly ConditionalWeakTable<Vector3[], Memory> _memory;

    [ThreadStatic]
    private static DirectionMap? _empty;

    private Vector3[] _points = Array.Empty<Vector3>();
    private int[] _triangles = Array.Empty<int>();
    private (int[] Cells, float[] Values)[] _pieces = Array.Empty<(int[], float[])>();

    public SurfaceReach(ConditionalWeakTable<Vector3[], Memory> memory) => _memory = memory;

    /// <param name="source">The points before they were moved for measuring. What is known is looked up by them.</param>
    public float[] Measure(Vector3[] points, int[] triangles, Vector3[] source)
    {
        var first = _pieces.Length == 0;
        if (first && _memory.TryGetValue(source, out var memory) && memory.Triangles == triangles)
        {
            (_points, _triangles, _pieces) = (points, triangles, ((int[], float[])[])memory.Pieces.Clone());
            return Join();
        }

        var known = _triangles == triangles && _points.Length == points.Length;
        if (!known)
        {
            _pieces = new (int[], float[])[(triangles.Length + PieceSize - 1) / PieceSize];
        }

        var changed = new List<int>();
        for (var i = 0; i < _pieces.Length; i++)
        {
            if (!known || HasMoved(i, points, triangles))
            {
                changed.Add(i);
            }
        }

        (_points, _triangles) = (points, triangles);
        if (changed.Count > 0)
        {
            MeasureAll(changed, DirectionMap.Corners(points));
        }

        if (first)
        {
            _memory.Remove(source);
            _memory.Add(source, new Memory { Triangles = triangles, Pieces = ((int[], float[])[])_pieces.Clone() });
        }

        return Join();
    }

    private float[] Join()
    {
        var reach = new float[DirectionMap.Count];
        foreach (var (cells, values) in _pieces)
        {
            for (var i = 0; i < cells.Length; i++)
            {
                var cell = cells[i];
                if (values[i] > reach[cell])
                {
                    reach[cell] = values[i];
                }
            }
        }

        return reach;
    }

    private bool HasMoved(int piece, Vector3[] points, int[] triangles)
    {
        var to = Math.Min((piece + 1) * PieceSize, triangles.Length);
        for (var t = piece * PieceSize; t < to; t++)
        {
            var i = triangles[t];
            if (points[i].X != _points[i].X || points[i].Y != _points[i].Y || points[i].Z != _points[i].Z)
            {
                return true;
            }
        }

        return false;
    }

    private void MeasureAll(List<int> pieces, double[] corners)
    {
        Each(pieces.Count, i => MeasureOne(pieces[i], corners));
    }

    /// <summary>The items that pass the check, in the same order.</summary>
    public static List<int[]> Where(List<int[]> items, Predicate<int[]> check)
    {
        var passed = new bool[items.Count];
        Each(items.Count, i => passed[i] = check(items[i]));
        var found = new List<int[]>();
        for (var i = 0; i < passed.Length; i++)
        {
            if (passed[i])
            {
                found.Add(items[i]);
            }
        }

        return found;
    }

    private static void Each(int count, Action<int> work)
    {
        var threads = Threads;
        if (threads <= 1 || count < 8)
        {
            for (var i = 0; i < count; i++)
            {
                work(i);
            }

            return;
        }

        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
        {
            // The game itself always comes first.
            var thread = Thread.CurrentThread;
            var priority = thread.Priority;
            thread.Priority = ThreadPriority.BelowNormal;
            try
            {
                work(i);
            }
            finally
            {
                thread.Priority = priority;
            }
        });
    }

    private void MeasureOne(int piece, double[] corners)
    {
        var map = _empty ??= new DirectionMap();
        var filled = new List<int>();
        map.AddSurface(corners, _triangles, piece * PieceSize, Math.Min((piece + 1) * PieceSize, _triangles.Length), filled);
        var cells = filled.ToArray();
        var values = new float[cells.Length];
        for (var i = 0; i < cells.Length; i++)
        {
            values[i] = map.Values[cells[i]];
            map.Values[cells[i]] = 0f;
        }

        _pieces[piece] = (cells, values);
    }

    public sealed class Memory
    {
        public int[] Triangles = Array.Empty<int>();
        public (int[] Cells, float[] Values)[] Pieces = Array.Empty<(int[], float[])>();
    }
}
