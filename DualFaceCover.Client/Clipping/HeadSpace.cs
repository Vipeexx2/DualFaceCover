#nullable enable annotations
#nullable disable warnings
using System.Numerics;

namespace DualFaceCover.Client.Clipping;

/// <summary>The space all layers are compared in: origin at the head bone, x sideways, y up, z towards the face.</summary>
public static class HeadSpace
{
    public const string BoneName = "Base HumanHead";

    /// <summary>From the head bone's own axes, which point down, forwards and sideways.</summary>
    public static readonly Matrix4x4 FromBone = new(
        0, -1, 0, 0,
        0, 0, 1, 0,
        -1, 0, 0, 0,
        0, 0, 0, 1);
}
