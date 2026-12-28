#nullable enable annotations
#nullable disable warnings
using System;
using DualFaceCover.Client.Clipping;
using UnityEngine;
using UnityEngine.Rendering;
using Numerics = System.Numerics;

namespace DualFaceCover.Client;

/// <summary>Turns a reshaped mesh into one the game can show. The game's own meshes cannot be edited directly.</summary>
internal static class MeshBuilder
{
    public static Mesh Build(FittedMesh shape)
    {
        var data = shape.Data;
        var mesh = new Mesh
        {
            name = data.Name + " (Configurable restrictions)",
            indexFormat = data.Vertices.Length > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16,
            vertices = Array.ConvertAll(shape.Vertices, Convert),
        };
        if (data.Normals != null)
        {
            mesh.normals = Array.ConvertAll(data.Normals, Convert);
        }

        if (data.Tangents != null)
        {
            mesh.tangents = Array.ConvertAll(data.Tangents, v => new Vector4(v.X, v.Y, v.Z, v.W));
        }

        if (data.Colors != null)
        {
            mesh.colors = Array.ConvertAll(data.Colors, v => new Color(v.X, v.Y, v.Z, v.W));
        }

        for (var i = 0; i < data.Uvs.Length; i++)
        {
            if (data.Uvs[i] == null)
            {
                continue;
            }

            var uv = Array.ConvertAll(data.Uvs[i], v => new Vector2(v.X, v.Y));
            switch (i)
            {
                case 0: mesh.uv = uv; break;
                case 1: mesh.uv2 = uv; break;
                case 2: mesh.uv3 = uv; break;
                case 3: mesh.uv4 = uv; break;
            }
        }

        if (data.BoneIndices != null && data.BoneWeights != null && data.BindPoses.Length > 0)
        {
            var weights = new BoneWeight[data.Vertices.Length];
            for (var i = 0; i < weights.Length; i++)
            {
                var weight = new BoneWeight();
                weight.boneIndex0 = data.BoneIndices[i * 4];
                weight.boneIndex1 = data.BoneIndices[(i * 4) + 1];
                weight.boneIndex2 = data.BoneIndices[(i * 4) + 2];
                weight.boneIndex3 = data.BoneIndices[(i * 4) + 3];
                weight.weight0 = data.BoneWeights[i * 4];
                weight.weight1 = data.BoneWeights[(i * 4) + 1];
                weight.weight2 = data.BoneWeights[(i * 4) + 2];
                weight.weight3 = data.BoneWeights[(i * 4) + 3];
                weights[i] = weight;
            }

            mesh.boneWeights = weights;
            mesh.bindposes = Array.ConvertAll(data.BindPoses, Convert);
        }

        mesh.subMeshCount = data.SubMeshes.Length;
        for (var i = 0; i < data.SubMeshes.Length; i++)
        {
            mesh.SetTriangles(data.SubMeshes[i], i);
        }

        mesh.RecalculateBounds();
        mesh.UploadMeshData(false);
        return mesh;
    }

    private static Vector3 Convert(Numerics.Vector3 v) => new Vector3(v.X, v.Y, v.Z);

    private static Matrix4x4 Convert(Numerics.Matrix4x4 m)
    {
        var result = new Matrix4x4();
        result.m00 = m.M11; result.m10 = m.M12; result.m20 = m.M13; result.m30 = m.M14;
        result.m01 = m.M21; result.m11 = m.M22; result.m21 = m.M23; result.m31 = m.M24;
        result.m02 = m.M31; result.m12 = m.M32; result.m22 = m.M33; result.m32 = m.M34;
        result.m03 = m.M41; result.m13 = m.M42; result.m23 = m.M43; result.m33 = m.M44;
        return result;
    }
}
