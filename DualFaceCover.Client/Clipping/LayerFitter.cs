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

    /// <summary>For hard masks: how far each point may be bent, from 0 on the shell to 1 on straps and buckles.</summary>
    internal float[] Softness = Array.Empty<float>();

    internal float[] Reach = Array.Empty<float>();
    internal bool[] Solid = Array.Empty<bool>();

    // What was measured last. Points are always replaced as a whole, so the same array means nothing has changed.
    private Vector3[] _measured;
    private Vector3[] _uprightOf;
    private float _thin;
    private float[] _upright;
    private readonly SurfaceReach _surface = new(SurfaceReach.First);
    private readonly SurfaceReach _uprightSurface = new(SurfaceReach.FirstUpright);

    internal void Measure(float thin, Func<float[], float, bool[]> solid)
    {
        if (_measured != Points)
        {
            Reach = _surface.Measure(Points, Triangles, Points);
        }
        else if (_thin == thin)
        {
            return;
        }

        (_measured, _thin) = (Points, thin);
        Solid = solid(Reach, thin);
    }

    /// <summary>The reach with every point moved by the given function, which is always the same one.</summary>
    internal float[] Upright(Converter<Vector3, Vector3> move)
    {
        if (_uprightOf != Points)
        {
            (_uprightOf, _upright) = (Points, _uprightSurface.Measure(Array.ConvertAll(Points, move), Triangles, Points));
        }

        return _upright;
    }
}

/// <summary>One worn item. A helmet's face shield and other attachments belong to the helmet.</summary>
public sealed class Layer
{
    public string Name = "";

    /// <summary>Armored helmets go over everything else, except face covers that reach far past them.</summary>
    public bool IsHelmet;

    public bool IsFaceCover;

    /// <summary>Straps run under its cups, so nothing is ever raised over it.</summary>
    public bool IsHeadset;

    /// <summary>Hair keeps its shape: gear is not pressed into it, and helmet straps run underneath.</summary>
    public bool IsBeard;

    public List<LayerPart> Parts = new();

    /// <summary>A balaclava or shemagh. Any other face cover worn with it goes on top.</summary>
    public bool IsHeadWrap;

    /// <summary>A mask that only covers the front. It is never bent around what is above or below it.</summary>
    internal bool IsHard;

    /// <summary>Where the shell of a hard mask is, including the narrow rims around its eye holes.</summary>
    internal bool[] Shell = Array.Empty<bool>();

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

    /// <summary>Fabric this far below the rear edge of a helmet hangs free of it and keeps its shape.</summary>
    private const float HangsFree = 0.03f;

    /// <summary>That only counts behind the head, fading in over this distance.</summary>
    private const float BehindHead = 0.03f;

    /// <summary>Straps, bands and microphones narrower than about twice this angle do not count as covering anything.</summary>
    private const float ThinAngle = 0.14f;

    /// <summary>Loose pieces of a helmet narrower than about twice this angle are straps, pads or buckles, and go under a beard.</summary>
    private const float PadAngle = 0.25f;

    /// <summary>The cosine of a slightly smaller angle.</summary>
    private const float SmallPiece = 0.975f;

    /// <summary>Straps lie closer to the skin than this on average, face shields do not.</summary>
    private const float StandsOff = 0.023f;

    /// <summary>How quickly the pull fades out past the edge of the outer item, per radian.</summary>
    private const float Fade = 1.5f;

    /// <summary>The same for hard masks, so slow that the whole mask leans in a little instead of getting a dent.</summary>
    private const float HardFade = 0.15f;

    /// <summary>How far a hard mask stays above the skin when it leans in, unless it is made to sit closer.</summary>
    private const float HardSkinGap = 0.001f;

    /// <summary>How narrow a hard mask may be made, as a share of its width.</summary>
    private const float Narrowest = 0.92f;

    /// <summary>The sides of a mask may end up this far below the skin of the largest head that way.</summary>
    private const float CheekPress = 0.001f;

    /// <summary>Where a strap is part of the shell, it gets stiffer over this angle.</summary>
    private const float StrapFade = 0.15f;

    /// <summary>Filters and beaks reach further out than this. They have to be squeezed to fit under a helmet, so such masks are fitted like fabric.</summary>
    private const float Protrudes = 0.05f;

    /// <summary>How far below the skin of the largest head fabric may be pressed by a hard mask.</summary>
    private const float DeepestPress = 0.015f;

    /// <summary>How far below a mask the corners of the fabric may go, so that it also stays below dents in the mask.</summary>
    private const float DentRoom = 0.006f;

    /// <summary>How far a strap may be raised to lie on top of what is worn under it. Anything deeper runs underneath on purpose.</summary>
    private const float MaxLift = 0.022f;

    /// <summary>How much further a strap may be raised where it runs straight between two corners and dips in again.</summary>
    private const float Dip = 0.004f;

    /// <summary>How quickly a raised strap comes back down, in metres per radian.</summary>
    private const float LiftFade = 0.05f;

    /// <summary>How quickly the height a strap may be raised to drops next to the highest spot below it, in metres per radian.</summary>
    private const float CeilingFade = 0.04f;

    /// <summary>Raising fades out between these heights (chin to neck), where a collar belongs over the straps.</summary>
    private const float LiftFull = -0.085f;
    private const float LiftNone = -0.11f;

    /// <summary>Fabric is kept above the skin down to here, just below the ears. Collars further down hang loose anyway.</summary>
    private const float SkinLowest = -0.03f;

    /// <summary>The cups of a headset are below this direction, its headband is above.</summary>
    private const float EarHeight = 0.3f;

    /// <summary>The share of the cups a helmet has to cover before they are pulled in. ULACH-like helmets reach 0.82, closed ones start at 0.85.</summary>
    private const float EarsCovered = 0.84f;

    /// <summary>Orders the items from outermost to innermost and moves the points that would poke through.</summary>
    public static List<Layer> Fit(IEnumerable<Layer> worn)
    {
        var all = worn.Where(l => l.Parts.Count > 0).ToList();
        var layers = Order(all.Where(l => !l.IsBeard).ToList());
        layers.ForEach(FindShell);
        if (EyeOpening.Close(layers) is { } closed)
        {
            Measure(closed);
        }

        var cover = new DirectionMap();
        var helmets = new DirectionMap();
        var hard = new bool[DirectionMap.Count];
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (layer.IsHard)
            {
                TuckHard(layer, cover, helmets);
            }
            else if (i > 0 && !SitsOutside(layer, cover) && Tuck(layer, cover, hard: hard))
            {
                Measure(layer);
            }

            Cover(cover, layer);
            for (var d = 0; layer.IsHard && d < DirectionMap.Count; d++)
            {
                hard[d] |= layer.Shell[d] && layer.Reach.Values[d] > HeadShape.Radius(DirectionMap.Directions[d]) - DeepestPress;
            }

            if (layer.IsHelmet)
            {
                Cover(helmets, layer);
            }
        }

        LiftStraps(layers, hard);
        PressUnderMasks(layers);
        if (hard.Contains(true))
        {
            // Lifting fabric over the ears also lifts it a little under the edge of a mask.
            var shells = new DirectionMap();
            foreach (var layer in layers)
            {
                if (layer.IsHard)
                {
                    Measure(layer);
                    Cover(shells, layer, onlyShell: true);
                    foreach (var part in layers.Where(l => l.IsHelmet).SelectMany(l => l.Parts))
                    {
                        TuckStraps(part, new Layer { Reach = shells, Solid = layer.Shell }, hard: hard);
                    }
                }
                else if (!layer.IsHelmet && !layer.IsHeadset && shells.Values.Max() > 0f)
                {
                    Measure(layer);
                    Tuck(layer, shells, hard: hard, fine: true);
                }
            }
        }

        foreach (var beard in all.Where(l => l.IsBeard))
        {
            FitBeard(beard, layers);
        }

        layers.AddRange(all.Where(l => l.IsBeard));
        return layers;
    }

    /// <summary>
    /// A full mask that lies almost on the skin leaves fabric no room above it. The mask hides that spot, so there the fabric may go
    /// below the skin. Done last, when straps and masks have their final height.
    /// </summary>
    private static void PressUnderMasks(List<Layer> layers)
    {
        var masks = new DirectionMap();
        var hidden = new bool[DirectionMap.Count];
        foreach (var layer in layers.Where(l => l.IsFaceCover && !l.IsHard))
        {
            Measure(layer);
            if (layer.IsHeadWrap && hidden.Contains(true))
            {
                Tuck(layer, masks, hard: hidden, fine: true);
                Measure(layer);
            }

            Cover(masks, layer);
            for (var d = 0; d < DirectionMap.Count; d++)
            {
                hidden[d] = masks.Values[d] > HeadShape.Radius(DirectionMap.Directions[d]) - DeepestPress;
            }
        }
    }

    /// <summary>Marks how far out something may reach when it is worn under this layer.</summary>
    private static void Cover(DirectionMap cover, Layer layer, bool onlyShell = false)
    {
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            if (layer.IsHard && layer.Shell[d])
            {
                // A piece that sits this deep in the head is made to be covered, nothing can be pressed below it.
                var reach = onlyShell ? ThinnestShell(layer, d) : layer.Reach.Values[d];
                if (reach > HeadShape.Radius(DirectionMap.Directions[d]) - DeepestPress)
                {
                    cover.Values[d] = cover.Values[d] > 0f ? MathF.Min(cover.Values[d], reach) : reach;
                }

                continue;
            }

            if (onlyShell)
            {
                continue;
            }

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

    /// <summary>The simpler models an item has for a distance lie a little higher or lower in places, so the lowest one counts.</summary>
    private static float ThinnestShell(Layer layer, int direction)
    {
        var highest = layer.Reach.Values[direction];
        var lowest = highest;
        foreach (var part in layer.Parts)
        {
            var reach = part.Reach[direction];
            lowest = reach > highest - DentRoom ? MathF.Min(lowest, reach) : lowest;
        }

        return lowest;
    }

    private static void FindShell(Layer layer)
    {
        var (sides, covered) = (0, 0);
        var (neck, wrapped) = (0, 0);
        var (solid, sunk, far) = (0, 0, 0);
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            var direction = DirectionMap.Directions[d];
            solid += layer.Solid[d] ? 1 : 0;
            sunk += layer.Solid[d] && layer.Reach.Values[d] < HeadShape.Radius(direction) - DeepestPress ? 1 : 0;
            far += direction.Y > -0.6f && layer.Reach.Values[d] > HeadShape.Radius(direction) + Protrudes ? 1 : 0;

            // Around the back of the head, where only fabric and full masks reach.
            if (direction.Z < -0.5f && MathF.Abs(direction.Y) < 0.5f)
            {
                sides++;
                covered += layer.Solid[d] ? 1 : 0;
            }
            else if (direction.Z < -0.5f && direction.Y is <= -0.5f and > -0.8f)
            {
                neck++;
                wrapped += layer.Solid[d] ? 1 : 0;
            }
        }

        layer.IsHard = layer.IsFaceCover && covered < sides * 0.95f && wrapped < neck * 0.6f && sunk < solid * 0.04f && far < solid * 0.005f;
        if (!layer.IsHard)
        {
            return;
        }

        // The narrow rims around eye holes are part of the shell as well.
        var closed = (float[])layer.Reach.Values.Clone();
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            if (EyeOpening.IsNearEyes(DirectionMap.Directions[d]))
            {
                closed[d] = MathF.Max(closed[d], 0.01f);
            }
        }

        var shell = WithoutThinParts(closed, ThinAngle);
        layer.Shell = Enumerable.Range(0, DirectionMap.Count).Select(d => shell[d] && layer.Reach.Values[d] > 0f).ToArray();
        var toStrap = new DirectionMap(10f);
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            if (closed[d] > 0f && !shell[d])
            {
                toStrap.Values[d] = 0f;
            }
        }

        Spread(toStrap, 1f);
        foreach (var part in layer.Parts)
        {
            part.Softness = Array.ConvertAll(part.Points, p =>
            {
                var offset = p - DirectionMap.Center;
                return offset.Length() < 0.005f ? 0f : Math.Clamp(1f - (toStrap.Sample(Vector3.Normalize(offset)) / StrapFade), 0f, 1f);
            });
            foreach (var i in SurfaceReach.Where(Pieces(part), p => IsNarrow(part.Points, p)).SelectMany(p => p))
            {
                part.Softness[i] = 1f;
            }
        }
    }

    /// <summary>The shell leans in under the helmet as a whole. Only straps and buckles are fitted one by one.</summary>
    private static void TuckHard(Layer layer, DirectionMap cover, DirectionMap helmets)
    {
        var shell = ShellReach(layer);
        var width = FittingWidth(shell, helmets);
        if (width < 1f)
        {
            foreach (var part in layer.Parts)
            {
                part.Points = Array.ConvertAll(part.Points, p => new Vector3(p.X * width, p.Y, p.Z));
                part.Moved = true;
            }

            shell = ShellReach(layer);
        }

        var keep = new DirectionMap(1f);
        var room = new DirectionMap(0f);
        var needed = false;
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            var reach = shell.Values[d];
            if (reach <= 0f)
            {
                continue;
            }

            if (helmets.Values[d] > 0f && !IsChinStrap(helmets.Values[d], d))
            {
                var share = Room(reach, helmets, d);
                if (share < 1f)
                {
                    keep.Values[d] = MathF.Max(0.7f, share);
                    needed = true;
                }
            }
            else
            {
                // Stored negative, because Spread lets low values flow outwards.
                room.Values[d] = -MathF.Min(1f, (HeadShape.Radius(DirectionMap.Directions[d]) + HardSkinGap) / reach);
            }
        }

        if (needed)
        {
            Spread(keep, HardFade);
            Spread(room, HardFade);
            for (var d = 0; d < DirectionMap.Count; d++)
            {
                keep.Values[d] = MathF.Max(keep.Values[d], -room.Values[d]);
            }

            foreach (var part in layer.Parts)
            {
                part.Points = Array.ConvertAll(part.Points, p =>
                {
                    var offset = p - DirectionMap.Center;
                    return offset.Length() < 0.005f ? p : DirectionMap.Center + (offset * keep.Sample(Vector3.Normalize(offset)));
                });
                part.Moved = true;
            }
        }

        var loose = new Layer { Parts = layer.Parts.Select(p => new LayerPart { Points = p.Points, Triangles = Corners(p, s => s > 0f) }).ToList() };
        Measure(loose);
        if (Tuck(loose, cover))
        {
            for (var i = 0; i < loose.Parts.Count; i++)
            {
                TakeOver(layer.Parts[i], loose.Parts[i]);
            }
        }

        Measure(layer);
    }

    private static DirectionMap ShellReach(Layer layer)
    {
        var shell = new DirectionMap();
        foreach (var part in layer.Parts)
        {
            shell.AddSurface(part.Points, Corners(part, s => s < 0.5f));
        }

        return shell;
    }

    /// <summary>The share of its reach the shell may keep in this direction. 1 = it fits.</summary>
    private static float Room(float reach, DirectionMap helmets, int direction)
    {
        var lowest = helmets.Values[direction];
        for (var n = direction * 8; n < (direction * 8) + 8; n++)
        {
            var other = helmets.Values[DirectionMap.Neighbours[n]];
            lowest = other > 0f ? MathF.Min(lowest, other) : lowest;
        }

        return reach > lowest - (Gap * 0.2f) ? (lowest - (Gap * 0.5f)) / reach : 1f;
    }

    /// <summary>
    /// A mask that is too wide at the temples is made narrower from top to bottom. Pulling in only its top would leave
    /// the cheeks sticking out below the helmet.
    /// </summary>
    private static float FittingWidth(DirectionMap shell, DirectionMap helmets)
    {
        var width = 1f;
        var least = Narrowest;
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            var direction = DirectionMap.Directions[d];
            var reach = shell.Values[d];
            if (reach <= 0f || MathF.Abs(direction.X) < 0.5f)
            {
                continue;
            }

            if (helmets.Values[d] > 0f && !IsChinStrap(helmets.Values[d], d))
            {
                width = MathF.Min(width, Width(Room(reach, helmets, d)));
            }
            else
            {
                // Not so narrow that the cheeks end up in the head.
                var skin = HeadShape.Radius(direction) - CheekPress;
                least = reach > skin ? MathF.Max(least, Width(skin / reach)) : least;
            }

            float Width(float share)
            {
                var side = direction.X * direction.X;
                return MathF.Sqrt(MathF.Max(0f, ((share * share) - 1f + side) / side));
            }
        }

        return MathF.Max(width, least);
    }

    /// <summary>Wide chin straps look like a part of the helmet, but lie close to the skin.</summary>
    private static bool IsChinStrap(float reach, int direction) =>
        DirectionMap.Directions[direction].Y < 0.1f && reach < HeadShape.Radius(DirectionMap.Directions[direction]) + StandsOff;

    /// <summary>The triangles that have a corner of the given softness.</summary>
    private static int[] Corners(LayerPart part, Predicate<float> wanted)
    {
        var found = new List<int>();
        for (var t = 0; t + 2 < part.Triangles.Length; t += 3)
        {
            var (a, b, c) = (part.Triangles[t], part.Triangles[t + 1], part.Triangles[t + 2]);
            if (wanted(part.Softness[a]) || wanted(part.Softness[b]) || wanted(part.Softness[c]))
            {
                found.Add(a);
                found.Add(b);
                found.Add(c);
            }
        }

        return found.ToArray();
    }

    private static void TakeOver(LayerPart part, LayerPart loose)
    {
        var points = (Vector3[])part.Points.Clone();
        foreach (var i in loose.Triangles)
        {
            points[i] = part.Softness.Length == 0 ? loose.Points[i] : Vector3.Lerp(part.Points[i], loose.Points[i], part.Softness[i]);
        }

        part.Points = points;
        part.Moved = true;
    }

    /// <summary>Only a mask or balaclava goes over a beard. Straps are pulled in where they come through it.</summary>
    private static void FitBeard(Layer beard, List<Layer> layers)
    {
        var fabric = new DirectionMap();
        var hidden = new bool[DirectionMap.Count];
        foreach (var layer in layers.Where(l => l.IsFaceCover))
        {
            Measure(layer);
            Cover(fabric, layer);
            for (var d = 0; layer.IsHard && d < DirectionMap.Count; d++)
            {
                // Unlike fabric, hair may even go below the pieces that sit deep in the face.
                if (layer.Shell[d])
                {
                    hidden[d] = true;
                    fabric.Values[d] = MathF.Min(fabric.Values[d] > 0f ? fabric.Values[d] : float.MaxValue, Deepest(layer, d, 2));
                }
            }
        }

        Measure(beard);
        // Hair is made of long triangles, so what is left of a corner behind an opening may take another go.
        for (var round = 0; round < 3 && Tuck(beard, fabric, hard: hidden); round++)
        {
            Measure(beard);
        }

        foreach (var part in layers.Where(l => l.IsHelmet || l.IsHard).SelectMany(l => l.Parts))
        {
            TuckStraps(part, beard, fabric);
        }
    }

    /// <summary>The panel in an opening lies deeper than the frame around it, and hair has to stay below the panel.</summary>
    private static float Deepest(Layer layer, int direction, int steps)
    {
        var lowest = layer.Reach.Values[direction];
        for (var n = direction * 8; steps > 0 && n < (direction * 8) + 8; n++)
        {
            var other = DirectionMap.Neighbours[n];
            lowest = layer.Shell[other] ? MathF.Min(lowest, Deepest(layer, other, steps - 1)) : lowest;
        }

        return lowest;
    }

    /// <summary>Pulls straps in below what lies over them: a beard, or the shell of a hard mask.</summary>
    private static void TuckStraps(LayerPart part, Layer over, DirectionMap fabric = null, bool[] hard = null)
    {
        var triangles = part.Softness.Length > 0 ? Corners(part, s => s > 0f) : StrapTriangles(part, over);
        var straps = new Layer { Parts = { new LayerPart { Points = part.Points, Triangles = triangles } } };
        if (straps.Parts[0].Triangles.Length == 0)
        {
            return;
        }

        Measure(straps);
        var cover = new DirectionMap();
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            if (over.Solid[d] && !(fabric?.Values[d] > 0f) && straps.Reach.Values[d] - over.Reach.Values[d] < (part.Softness.Length > 0 ? 2f * MaxLift : MaxLift))
            {
                cover.Values[d] = over.Reach.Values[d];
            }
        }

        if (!Tuck(straps, cover, underHair: hard == null, hard: hard))
        {
            return;
        }

        TakeOver(part, straps.Parts[0]);
    }

    /// <summary>The triangles of all loose pieces near the beard that are too narrow to be a shell or a face shield.</summary>
    private static int[] StrapTriangles(LayerPart part, Layer beard)
    {
        return SurfaceReach.Where(Pieces(part), p => p.Any(NearBeard) && LiesClose(p) && IsNarrow(part.Points, p)).SelectMany(p => p).ToArray();

        bool NearBeard(int i)
        {
            var offset = part.Points[i] - DirectionMap.Center;
            var radius = offset.Length();
            return radius >= 0.005f && beard.Reach.Values[DirectionMap.IndexOf(offset / radius)] > 0f;
        }

        // The glass of a face shield is narrow as well, but stands off the face.
        bool LiesClose(int[] piece)
        {
            var reach = new DirectionMap();
            reach.AddSurface(part.Points, piece);
            var (height, shared) = (0f, 0);
            for (var d = 0; d < DirectionMap.Count; d++)
            {
                if (reach.Values[d] > 0f && beard.Reach.Values[d] > 0f)
                {
                    height += reach.Values[d] - HeadShape.Radius(DirectionMap.Directions[d]);
                    shared++;
                }
            }

            return height < shared * StandsOff;
        }
    }

    private static bool IsNarrow(Vector3[] points, int[] piece)
    {
        var middle = Vector3.Zero;
        foreach (var i in piece)
        {
            middle += points[i] - DirectionMap.Center;
        }

        // Buckles and screws need no closer look.
        middle = Vector3.Normalize(middle);
        if (piece.All(i => Vector3.Dot(middle, Vector3.Normalize(points[i] - DirectionMap.Center)) > SmallPiece))
        {
            return true;
        }

        var reach = new DirectionMap();
        reach.AddSurface(points, piece);
        return !WithoutThinParts(reach.Values, PadAngle).Contains(true);
    }

    /// <summary>The triangles of each piece that is not connected to the others.</summary>
    private static List<int[]> Pieces(LayerPart part)
    {
        // Pieces are found by following shared corners. Along seams there are several points at the same spot.
        var spots = new Dictionary<Vector3, int>();
        var parent = new int[part.Points.Length];
        for (var i = 0; i < parent.Length; i++)
        {
            parent[i] = spots.TryGetValue(part.Points[i], out var first) ? first : i;
            spots.TryAdd(part.Points[i], i);
        }

        for (var t = 0; t + 2 < part.Triangles.Length; t += 3)
        {
            parent[Root(part.Triangles[t + 1])] = Root(part.Triangles[t]);
            parent[Root(part.Triangles[t + 2])] = Root(part.Triangles[t]);
        }

        var pieces = new Dictionary<int, List<int>>();
        for (var t = 0; t + 2 < part.Triangles.Length; t += 3)
        {
            var root = Root(part.Triangles[t]);
            if (!pieces.TryGetValue(root, out var piece))
            {
                pieces[root] = piece = new List<int>();
            }

            piece.Add(part.Triangles[t]);
            piece.Add(part.Triangles[t + 1]);
            piece.Add(part.Triangles[t + 2]);
        }

        return pieces.Values.Select(p => p.ToArray()).ToList();

        int Root(int i)
        {
            while (parent[i] != i)
            {
                i = parent[i] = parent[parent[i]];
            }

            return i;
        }
    }

    /// <summary>
    /// Straps are too narrow to hide a dent in the fabric below them, so nothing is tucked under them. Instead they are
    /// raised until they lie on top, inside to outside so that each item rests on the ones already placed.
    /// </summary>
    private static void LiftStraps(List<Layer> layers, bool[] hard)
    {
        // Helmet straps run under a hard mask. Pulled around its chin they would hang in the air.
        var below = new DirectionMap();
        var belowStraps = new DirectionMap();
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            var layer = layers[i];
            var reach = UprightReach(layer);
            var solid = UprightSolid(layer);
            if (layer.IsFaceCover && !layer.IsHard)
            {
                // Fabric has to go over the ears as well. Straps and glasses may run behind them.
                CoverSkin(layer, below, hard);
                CoverSkin(layer, belowStraps, hard);
            }

            if (i < layers.Count - 1 || layer.IsFaceCover)
            {
                // Between two corners a strap runs straight and can dip in again, hence more than one round.
                var start = layer.Parts.Select(p => p.Points).ToList();
                var most = new DirectionMap();
                for (var round = 0; round < 4 && Lift(layer, reach, layer.IsHelmet ? belowStraps : below, solid, start, most, round == 0); round++)
                {
                    reach = UprightReach(layer);
                }
            }

            if (layer.IsHeadset)
            {
                continue;
            }

            var shell = layer.IsHard ? UprightShell(layer) : null;
            for (var d = 0; d < DirectionMap.Count; d++)
            {
                below.Values[d] = MathF.Max(below.Values[d], reach.Values[d]);
                if (shell == null || shell.Values[d] <= 0f)
                {
                    belowStraps.Values[d] = MathF.Max(belowStraps.Values[d], reach.Values[d]);
                }
            }
        }
    }

    /// <summary>
    /// The game's headsets already fit its open helmets: the cups hang below the rim or on the outside. Only a helmet that
    /// covers the ears needs the headset pulled in.
    /// </summary>
    private static bool SitsOutside(Layer layer, DirectionMap cover)
    {
        if (!layer.IsHeadset)
        {
            return false;
        }

        var (cups, covered) = (0, 0);
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            if (layer.Reach.Values[d] > 0f && DirectionMap.Directions[d].Y < EarHeight)
            {
                cups++;
                covered += cover.Values[d] > 0f ? 1 : 0;
            }
        }

        return covered < cups * EarsCovered;
    }

    private static void CoverSkin(Layer layer, DirectionMap below, bool[] hard)
    {
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            var direction = DirectionMap.Directions[d];
            var skin = DirectionMap.Center + (direction * HeadShape.Radius(direction));
            if (layer.Solid[d] && !hard[d] && skin.Y > SkinLowest && Cell(skin, out var cell, out var radius))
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

    private static DirectionMap UprightShell(Layer layer)
    {
        var shell = new DirectionMap();
        foreach (var part in layer.Parts)
        {
            shell.AddSurface(Array.ConvertAll(part.Points, Upright), Corners(part, s => s < 0.5f));
        }

        return shell;
    }

    private static DirectionMap UprightReach(Layer layer)
    {
        var reach = new DirectionMap();
        foreach (var part in layer.Parts)
        {
            var upright = part.Upright(Upright);
            for (var d = 0; d < DirectionMap.Count; d++)
            {
                reach.Values[d] = MathF.Max(reach.Values[d], upright[d]);
            }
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

    /// <summary>
    /// The first round decides how far each spot may be raised in all. Measuring that again in every round would drag a
    /// strap that belongs under a filter further out each time.
    /// </summary>
    private static bool Lift(Layer layer, DirectionMap reach, DirectionMap below, bool[] solid, List<Vector3[]> start, DirectionMap most, bool first)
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
        if (first)
        {
            Array.Copy(lift.Values, most.Values, lift.Values.Length);
        }

        // Several rounds must not push a strap further out than what it lies on.
        var ceiling = new DirectionMap();
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            ceiling.Values[d] = -below.Values[d];
        }

        Spread(ceiling, CeilingFade);
        var shell = layer.IsHard ? UprightShell(layer) : null;
        var moved = false;
        for (var n = 0; n < layer.Parts.Count; n++)
        {
            var part = layer.Parts[n];
            var points = (Vector3[])part.Points.Clone();
            var changed = false;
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
                amount = MathF.Min(amount, Dip - most.Sample(Vector3.Normalize(direction)) - (points[i] - start[n][i]).Length());
                amount = MathF.Min(amount, Gap - ceiling.Sample(Vector3.Normalize(direction)) - direction.Length());
                if (layer.IsHard)
                {
                    amount *= part.Softness[i];
                    // The inner side of the mask and the ends of its straps must not come out through the shell.
                    var above = shell.Values[DirectionMap.IndexOf(Vector3.Normalize(direction))];
                    if (direction.Length() < above + (Gap * 0.2f))
                    {
                        amount = MathF.Min(amount, above - Gap - direction.Length());
                    }
                }

                if (amount >= 0.0001f)
                {
                    points[i] += Vector3.Normalize(outward) * amount;
                    part.Moved = moved = changed = true;
                }
            }

            part.Points = changed ? points : part.Points;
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
        if (a.IsFaceCover && b.IsFaceCover && a.IsHeadWrap != b.IsHeadWrap)
        {
            return b.IsHeadWrap;
        }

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
            part.Measure(thin, WithoutThinParts);
            for (var d = 0; d < DirectionMap.Count; d++)
            {
                layer.Reach.Values[d] = MathF.Max(layer.Reach.Values[d], part.Reach[d]);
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
        var any = false;
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            if (cells[d] == value)
            {
                any = true;
                distance.Values[d] = 0f;
            }
        }

        if (!any)
        {
            // Often the case for straps, of which nothing is left by now.
            return Array.ConvertAll(cells, _ => !value);
        }

        Spread(distance, 1f, angle);
        return distance.Values.Select(v => v <= angle ? value : !value).ToArray();
    }

    /// <summary>Lets low values flow outwards, rising with the angle travelled. Values above the limit are of no interest.</summary>
    private static void Spread(DirectionMap map, float rise, float limit = float.MaxValue)
    {
        var values = map.Values;
        var neighbours = DirectionMap.Neighbours;
        var angles = DirectionMap.Angles;
        // Only cells next to a change have to be looked at again.
        // The lowest value there is can never get lower.
        var waiting = new bool[DirectionMap.Count];
        var least = float.MaxValue;
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            least = values[d] < least ? values[d] : least;
        }

        for (var d = 0; d < DirectionMap.Count; d++)
        {
            waiting[d] = values[d] > least;
        }

        for (var changed = true; changed;)
        {
            changed = false;
            for (var pass = 0; pass < 2; pass++)
            {
                for (var step = 0; step < DirectionMap.Count; step++)
                {
                    var d = pass == 0 ? step : DirectionMap.Count - 1 - step;
                    if (!waiting[d])
                    {
                        continue;
                    }

                    waiting[d] = false;
                    var best = values[d];
                    for (var n = d * 8; n < (d * 8) + 8; n++)
                    {
                        var value = values[neighbours[n]] + (rise * angles[n]);
                        best = value < best ? value : best;
                    }

                    if (best < values[d] - 1e-5f && best <= limit)
                    {
                        values[d] = best;
                        changed = true;
                        for (var n = d * 8; n < (d * 8) + 8; n++)
                        {
                            waiting[neighbours[n]] = true;
                        }
                    }
                }
            }
        }
    }

    /// <summary>The height of the lower edge of what is worn on top, all around the head. Seen from the middle of the head, a scarf
    /// hanging down the neck lies behind that edge, but it can't come through what ends above it.</summary>
    private static float[] RearEdge(DirectionMap cover)
    {
        var lowest = new float[EdgeSteps];
        Array.Fill(lowest, float.MaxValue);
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            if (cover.Values[d] > 0f)
            {
                var offset = DirectionMap.Directions[d] * cover.Values[d];
                var step = (int)EdgeStep(offset) % EdgeSteps;
                lowest[step] = MathF.Min(lowest[step], DirectionMap.Center.Y + offset.Y);
            }
        }

        // Where nothing is worn on top there is no edge to hang from.
        var edge = new float[EdgeSteps];
        for (var i = 0; i < EdgeSteps; i++)
        {
            edge[i] = MathF.Min(lowest[i], MathF.Min(lowest[(i + 1) % EdgeSteps], lowest[(i + EdgeSteps - 1) % EdgeSteps]));
            edge[i] = edge[i] == float.MaxValue ? -1f : edge[i];
        }

        return edge;
    }

    private const int EdgeSteps = 48;

    private static float EdgeStep(Vector3 offset) => (MathF.Atan2(offset.X, offset.Z) + MathF.PI) / (2f * MathF.PI) * EdgeSteps;

    /// <summary>From 0 for a point that can touch what is worn on top, to 1 for one that hangs well below it.</summary>
    private static float Hanging(Vector3 point, float[] edge)
    {
        var offset = point - DirectionMap.Center;
        if (offset.Z >= 0f || offset.Y >= 0f)
        {
            return 0f;
        }

        var step = EdgeStep(offset);
        var first = (int)step;
        var share = step - first;
        var height = (edge[first % EdgeSteps] * (1f - share)) + (edge[(first + 1) % EdgeSteps] * share);
        return Math.Clamp((height - point.Y) / HangsFree, 0f, 1f) * Math.Clamp(-offset.Z / BehindHead, 0f, 1f);
    }

    private static DirectionMap ReachAbove(Layer layer, float[] edge)
    {
        var reach = new DirectionMap();
        foreach (var part in layer.Parts)
        {
            var hanging = Array.ConvertAll(part.Points, p => Hanging(p, edge) > 0.5f);
            var triangles = new List<int>();
            for (var t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                var (a, b, c) = (part.Triangles[t], part.Triangles[t + 1], part.Triangles[t + 2]);
                if (!hanging[a] || !hanging[b] || !hanging[c])
                {
                    triangles.Add(a);
                    triangles.Add(b);
                    triangles.Add(c);
                }
            }

            reach.AddSurface(part.Points, triangles.ToArray());
        }

        return reach;
    }

    /// <param name="underHair">Hair hides whatever is below it, so the skin is no limit there.</param>
    /// <param name="hard">Where a hard mask hides whatever is below it. It does not give way, so the fabric has to.</param>
    /// <param name="fine">For the last look: finds spots of a millimetre or two as well.</param>
    private static bool Tuck(Layer layer, DirectionMap cover, bool underHair = false, bool[] hard = null, bool fine = false)
    {
        // How much of its reach the item may keep in each direction. 1 = leave as it is.
        var keep = new DirectionMap(1f);
        var reach = new DirectionMap();
        var covered = new DirectionMap();
        var needed = false;
        var edge = layer.IsFaceCover && !layer.IsHard ? RearEdge(cover) : null;
        var outer = edge == null ? layer.Reach : ReachAbove(layer, edge);
        for (var d = 0; d < DirectionMap.Count; d++)
        {
            var highest = outer.Values[d];
            var lowest = cover.Values[d] > 0f ? cover.Values[d] : float.MaxValue;
            for (var n = d * 8; n < (d * 8) + 8; n++)
            {
                var other = DirectionMap.Neighbours[n];
                highest = MathF.Max(highest, outer.Values[other]);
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
            var changed = false;
            for (var i = 0; i < moved.Length; i++)
            {
                moved[i] = Pull(part.Points[i]);
                if (edge != null)
                {
                    moved[i] = Vector3.Lerp(moved[i], part.Points[i], Hanging(part.Points[i], edge));
                }

                changed |= moved[i] != part.Points[i];
            }

            bool[]? recheck = null;
            for (var round = 0; round < (fine ? 8 : 4) && Flatten(part.Points, moved, part.Triangles, ref recheck); round++)
            {
                changed = true;
            }

            part.Moved |= changed;
            part.Points = changed ? moved : part.Points;
        }

        return true;

        // A large triangle can still cut through a small outer item between its corners, so pull the corners further in.
        bool Flatten(Vector3[] original, Vector3[] points, int[] triangles, ref bool[]? recheck)
        {
            // Corners at the same spot must move together, or the surface tears along its seams.
            var pull = new Dictionary<Vector3, float>();
            var limits = cover.Values;
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var (i, j, k) = (triangles[t], triangles[t + 1], triangles[t + 2]);
                if (recheck != null && !recheck[i] && !recheck[j] && !recheck[k])
                {
                    // Nothing about this one has changed since the last round.
                    continue;
                }

                var a = points[i] - DirectionMap.Center;
                var b = points[j] - DirectionMap.Center;
                var c = points[k] - DirectionMap.Center;
                var longest = MathF.Sqrt(MathF.Max((a - b).LengthSquared(), MathF.Max((b - c).LengthSquared(), (c - a).LengthSquared())));
                var steps = Math.Clamp((int)MathF.Ceiling(longest / (fine ? 0.0015f : 0.004f)), 1, fine ? 48 : 24);
                var worst = 1f;
                var (ax, ay, az) = (a.X, a.Y, a.Z);
                var (bx, by, bz) = (b.X - ax, b.Y - ay, b.Z - az);
                var (cx, cy, cz) = (c.X - ax, c.Y - ay, c.Z - az);
                for (var u = 0; u <= steps; u++)
                {
                    var first = (float)u / steps;
                    var (rowX, rowY, rowZ) = (ax + (bx * first), ay + (by * first), az + (bz * first));
                    for (var v = 0; v <= steps - u; v++)
                    {
                        var second = (float)v / steps;
                        var x = rowX + (cx * second);
                        var y = rowY + (cy * second);
                        var z = rowZ + (cz * second);
                        var squared = (x * x) + (y * y) + (z * z);
                        if (squared < 0.005f * 0.005f)
                        {
                            continue;
                        }

                        var limit = limits[DirectionMap.IndexOf(x, y, z)];
                        var free = limit - (Gap * 0.1f);
                        if (limit > 0f && (free < 0f || squared > free * free) && (edge == null || Hanging(DirectionMap.Center + new Vector3(x, y, z), edge) <= 0f))
                        {
                            worst = MathF.Min(worst, (limit - (Gap * 0.4f)) / MathF.Sqrt(squared));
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

            recheck = new bool[points.Length];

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
                    floor = MathF.Min(floor, above - (fine && hard != null && hard[DirectionMap.IndexOf(direction)] ? DentRoom : Gap * 0.4f));
                }

                if (hard == null || !hard[DirectionMap.IndexOf(direction)])
                {
                    floor = MathF.Max(floor, HeadShape.Radius(direction) + SkinGap);
                }

                if (!underHair)
                {
                    target = MathF.Max(target, MathF.Min(radius, floor));
                }

                recheck[i] = target < radius;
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

            if (underHair)
            {
                return DirectionMap.Center + (offset * share);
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
            else if (hard != null && hard[DirectionMap.IndexOf(direction)])
            {
                limit = MathF.Min(MathF.Max(limit, skin + SkinGap), MathF.Max(limit, cover.Values[DirectionMap.IndexOf(direction)] - (Gap * 0.8f)));
                if (limit <= skin + 0.001f)
                {
                    return DirectionMap.Center + (direction * MathF.Min(radius, limit));
                }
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
