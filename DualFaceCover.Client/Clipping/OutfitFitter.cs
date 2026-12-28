#nullable enable annotations
#nullable disable warnings
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace DualFaceCover.Client.Clipping;

/// <summary>A mesh as it is worn in the game.</summary>
public sealed class WornMesh
{
    public string Name = "";
    public int VertexCount;
    public Vector3 Center;

    /// <summary>The bone the mesh is measured from, or -1 if it is not attached to a skeleton.</summary>
    public int Bone = -1;

    /// <summary>From the mesh, or from its bone, to the head bone.</summary>
    public Matrix4x4 ToHead = Matrix4x4.Identity;
}

public sealed class WornItem
{
    public string Name = "";
    public bool IsHelmet;
    public bool IsFaceCover;
    public string[] Files = Array.Empty<string>();
    public List<WornMesh> Meshes = new();
}

/// <summary>The new shape of a mesh.</summary>
public sealed class FittedMesh
{
    public MeshData Data = new();
    public Vector3[] Vertices = Array.Empty<Vector3>();
}

/// <summary>Reads what someone wears from the game's files and works out the new shapes. Does not touch the game itself.</summary>
public static class OutfitFitter
{
    private const int FilesKept = 40;
    private const float LargestReach = 0.6f;

    private static readonly Dictionary<string, Lazy<List<MeshData>>> Files = new();
    private static readonly Queue<string> FileAges = new();

    /// <summary>Returns the new shape of each mesh that has to change, and the names of meshes that were not found.</summary>
    public static Dictionary<WornMesh, FittedMesh> Fit(IReadOnlyList<WornItem> items, out List<string> missing)
    {
        missing = new List<string>();
        var layers = new List<Layer>();
        var placed = new List<(WornMesh Mesh, MeshData Data, LayerPart Part, Matrix4x4 ToHead)>();
        foreach (var item in items)
        {
            var layer = new Layer { Name = item.Name, IsHelmet = item.IsHelmet, IsFaceCover = item.IsFaceCover };
            foreach (var mesh in item.Meshes)
            {
                var data = Find(item.Files, mesh);
                if (data == null)
                {
                    missing.Add(mesh.Name);
                    continue;
                }

                if (data.HasBlendShapes || mesh.Bone >= data.BindPoses.Length)
                {
                    continue;
                }

                var toHead = (mesh.Bone >= 0 ? data.BindPoses[mesh.Bone] : Matrix4x4.Identity) * mesh.ToHead * HeadSpace.FromBone;
                var points = Transform(data.Vertices, toHead);
                // Lamp beams and the like are not something to tuck anything under.
                if (points.Length == 0 || points.Any(p => !((p - DirectionMap.Center).Length() < LargestReach)))
                {
                    continue;
                }

                var part = new LayerPart { Points = points, Triangles = data.SubMeshes.SelectMany(s => s).ToArray() };
                layer.Parts.Add(part);
                placed.Add((mesh, data, part, toHead));
            }

            layers.Add(layer);
        }

        var result = new Dictionary<WornMesh, FittedMesh>();
        if (layers.Count(l => l.Parts.Count > 0) < 2)
        {
            return result;
        }

        LayerFitter.Fit(layers);
        foreach (var (mesh, data, part, toHead) in placed)
        {
            if (part.Moved && Matrix4x4.Invert(toHead, out var back))
            {
                result[mesh] = new FittedMesh { Data = data, Vertices = Transform(part.Points, back) };
            }
        }

        return result;
    }

    private static Vector3[] Transform(Vector3[] points, Matrix4x4 matrix)
    {
        var moved = new Vector3[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            moved[i] = Vector3.Transform(points[i], matrix);
        }

        return moved;
    }

    private static MeshData? Find(string[] files, WornMesh mesh)
    {
        foreach (var file in files)
        {
            if (Match(Read(file), mesh) is { } found)
            {
                return found;
            }
        }

        // Some items keep their mesh in a file next to their own.
        foreach (var file in files)
        {
            var folder = Path.GetDirectoryName(file);
            if (folder == null || !Directory.Exists(folder))
            {
                continue;
            }

            foreach (var other in Directory.GetFiles(folder, "*.bundle").Where(f => !files.Contains(f)).Take(12))
            {
                if (Match(Read(other), mesh) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private static MeshData? Match(List<MeshData> meshes, WornMesh mesh) =>
        meshes.FirstOrDefault(m => m.Name == mesh.Name
            && m.Vertices.Length == mesh.VertexCount
            && (m.Center - mesh.Center).Length() < 0.002f);

    private static List<MeshData> Read(string file)
    {
        Lazy<List<MeshData>>? entry;
        lock (Files)
        {
            if (!Files.TryGetValue(file, out entry))
            {
                entry = new Lazy<List<MeshData>>(() =>
                {
                    try
                    {
                        return BundleReader.ReadMeshes(file);
                    }
                    catch (Exception)
                    {
                        // Shows up as a missing mesh.
                        return new List<MeshData>();
                    }
                });
                Files[file] = entry;
                FileAges.Enqueue(file);
                if (FileAges.Count > FilesKept)
                {
                    Files.Remove(FileAges.Dequeue());
                }
            }
        }

        return entry.Value;
    }
}
