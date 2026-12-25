using System.Reflection;
using System.Runtime.InteropServices;
using EFT;
using EFT.InventoryLogic;
using EFT.Visual;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;
using Num = System.Numerics;

namespace DualFaceCover.Client;

/// <summary>
/// Stops a balaclava or shemagh from poking through the mask worn over it. Each combination is worked out once, on
/// a background thread, and then reused. Goggle straps are laid over both in the same way. Nothing runs while no outfit is changing.
/// </summary>
internal static class ClippingFix
{
    // Same rule as the server's FaceCoverPairing.
    private static readonly string[] HeadWrapNames = ["balaclava", "coldgear", "facecover_smoke", "shemagh"];

    /// <summary>Not worn over fabric, so lifting them onto it would look wrong.</summary>
    private static readonly string[] IgnoredNames = ["mustache", "beard", "facecover_pipe", "shroud"];

    private static readonly Dictionary<(string Wrap, string Mask, string Eyewear), Combination> Combinations = new();
    private static readonly Dictionary<PlayerBody, Outfit> Outfits = new();
    private static readonly Dictionary<PlayerBody.SlotView, PlayerBody> BodyByView = new();
    private static readonly Dictionary<Component, Swap> SwapByRenderer = new();
    private static readonly HashSet<PlayerBody> Waiting = [];
    private static ClippingFixRunner? _runner;

    public static void Start(ClippingFixRunner runner)
    {
        _runner = runner;
        runner.enabled = false;
    }

    /// <summary>Called when a slot's model was just put on a character.</summary>
    public static void OnModelCreated(PlayerBody.SlotView view)
    {
        var body = view._playerBody;
        if (_runner == null || body == null || !PlayerBodyInitPatch.ExtraBodySlotViews.TryGetValue(body, out var extra))
        {
            return;
        }

        var regular = RegularView(body);
        if ((regular != null && (view == extra || view == regular)) || view == EyewearView(body))
        {
            Refresh(body);
        }
    }

    /// <summary>Called before a slot's model goes back to the game's pool, which must get the original meshes.</summary>
    public static void OnModelRemoved(PlayerBody.SlotView view)
    {
        if (!BodyByView.TryGetValue(view, out var body))
        {
            return;
        }

        if (Outfits.TryGetValue(body, out var outfit) && outfit.EyewearView == view)
        {
            // The masks don't depend on the goggles, so leave them as they are.
            BodyByView.Remove(view);
            outfit.EyewearView = null;
            Undo(outfit.EyewearSwaps);
        }
        else
        {
            Restore(body);
        }
    }

    public static void OnBodyDisposed(PlayerBody body)
    {
        Waiting.Remove(body);
        Restore(body);
    }

    /// <summary>The game just switched a model to its slimmer or normal version: use the fitted copy of that one.</summary>
    public static void OnVariantChanged(Component? renderer)
    {
        if (SwapByRenderer.Count == 0 || renderer == null || !SwapByRenderer.TryGetValue(renderer, out var swap))
        {
            return;
        }

        var current = swap.Part.Mesh;
        if (current != null && current != swap.Fitted)
        {
            swap.Original = current;
            swap.Fitted = swap.Combination.FittedMesh(MeshKey.Of(current));
            if (swap.Fitted != null)
            {
                swap.Part.Mesh = swap.Fitted;
            }
        }
    }

    /// <summary>Runs only while a combination is being worked out. Returns false when nothing is left to wait for.</summary>
    public static bool Tick()
    {
        foreach (var body in Waiting.ToArray())
        {
            if (body == null)
            {
                Waiting.Remove(body!);
                continue;
            }

            Refresh(body);
        }

        return Waiting.Count > 0;
    }

    private static PlayerBody.SlotView? RegularView(PlayerBody body) => FindView(body, EquipmentSlot.FaceCover);

    private static PlayerBody.SlotView? EyewearView(PlayerBody body) => FindView(body, EquipmentSlot.Eyewear);

    private static PlayerBody.SlotView? FindView(PlayerBody body, EquipmentSlot slot)
    {
        var views = body.SlotViews;
        return views != null && views.ContainsKey(slot) ? views.GetByKey(slot) : null;
    }

    private static void Refresh(PlayerBody body)
    {
        if (Waiting.Contains(body) && IsStillWorking(body))
        {
            return;
        }

        Waiting.Remove(body);
        Restore(body);
        if (!TryGetPair(body, out var wrap, out var mask, out var key))
        {
            return;
        }

        if (!Combinations.TryGetValue(key, out var pair))
        {
            var wrapParts = Part.Collect(wrap);
            var maskParts = Part.Collect(mask);
            if (wrapParts.Count == 0 || maskParts.Count == 0)
            {
                return;
            }

            Combinations[key] = pair = Combination.Begin(key, wrapParts, maskParts);
        }

        if (!IsReady(pair, body))
        {
            return;
        }

        var outfit = new Outfit(wrap, mask);
        Outfits[body] = outfit;
        BodyByView[wrap] = body;
        BodyByView[mask] = body;
        Apply(pair, wrap, outfit.Swaps);
        Apply(pair, mask, outfit.Swaps);

        var eyewear = EyewearView(body);
        if (eyewear == null || ItemPath(eyewear) is not { } eyewearPath)
        {
            return;
        }

        key.Eyewear = eyewearPath;
        if (!Combinations.TryGetValue(key, out var strap))
        {
            var parts = Part.Collect(eyewear);
            if (parts.Count == 0)
            {
                return;
            }

            Combinations[key] = strap = Combination.BeginStrap(key, pair, Part.Collect(wrap), parts);
        }

        if (IsReady(strap, body))
        {
            outfit.EyewearView = eyewear;
            BodyByView[eyewear] = body;
            Apply(strap, eyewear, outfit.EyewearSwaps);
        }
    }

    /// <summary>False while the combination is being worked out (the character is then visited again) or if it failed.</summary>
    private static bool IsReady(Combination combination, PlayerBody body)
    {
        if (!combination.Finished)
        {
            Waiting.Add(body);
            _runner!.enabled = true;
            return false;
        }

        combination.ReportOnce();
        return !combination.Failed;
    }

    private static void Apply(Combination combination, PlayerBody.SlotView view, List<Swap> swaps)
    {
        foreach (var part in Part.Collect(view))
        {
            var original = part.Mesh;
            if (original == null)
            {
                continue;
            }

            var swap = new Swap(part, combination) { Original = original, Fitted = combination.FittedMesh(MeshKey.Of(original)) };
            swaps.Add(swap);
            SwapByRenderer[part.Source] = swap;
            if (swap.Fitted != null)
            {
                part.Mesh = swap.Fitted;
            }
        }
    }

    private static bool IsStillWorking(PlayerBody body)
    {
        if (!TryGetPair(body, out _, out _, out var key) || !Combinations.TryGetValue(key, out var pair))
        {
            return false;
        }

        if (!pair.Finished)
        {
            return true;
        }

        key.Eyewear = EyewearView(body) is { } eyewear ? ItemPath(eyewear) ?? "" : "";
        return key.Eyewear != "" && Combinations.TryGetValue(key, out var strap) && !strap.Finished;
    }

    private static void Restore(PlayerBody body)
    {
        if (!Outfits.Remove(body, out var outfit))
        {
            return;
        }

        BodyByView.Remove(outfit.WrapView);
        BodyByView.Remove(outfit.MaskView);
        if (outfit.EyewearView != null)
        {
            BodyByView.Remove(outfit.EyewearView);
        }

        Undo(outfit.Swaps);
        Undo(outfit.EyewearSwaps);
    }

    private static void Undo(List<Swap> swaps)
    {
        foreach (var swap in swaps)
        {
            SwapByRenderer.Remove(swap.Part.Source);
            if (swap.Fitted != null && swap.Part.Exists && swap.Part.Mesh == swap.Fitted)
            {
                swap.Part.Mesh = swap.Original;
            }
        }

        swaps.Clear();
    }

    /// <summary>Finds the worn balaclava or shemagh and the mask, whichever slot each is in.</summary>
    private static bool TryGetPair(PlayerBody body, out PlayerBody.SlotView wrap, out PlayerBody.SlotView mask, out (string Wrap, string Mask, string Eyewear) key)
    {
        wrap = mask = null!;
        key = default;
        if (!PlayerBodyInitPatch.ExtraBodySlotViews.TryGetValue(body, out var second) || RegularView(body) is not { } first)
        {
            return false;
        }

        if (Describe(first) is not { } a || Describe(second) is not { } b || a.IsWrap == b.IsWrap)
        {
            return false;
        }

        (wrap, mask) = a.IsWrap ? (first, second) : (second, first);
        key = a.IsWrap ? (a.Path, b.Path, "") : (b.Path, a.Path, "");
        return true;
    }

    private static (bool IsWrap, string Path)? Describe(PlayerBody.SlotView view)
    {
        if (ItemPath(view) is not { } path)
        {
            return null;
        }

        var name = view.ContainedItem?.Value?.Template?._name ?? "";
        bool Matches(string[] texts) => texts.Any(t => path.Contains(t, StringComparison.OrdinalIgnoreCase) || name.Contains(t, StringComparison.OrdinalIgnoreCase));
        return Matches(IgnoredNames) ? null : (Matches(HeadWrapNames), path);
    }

    /// <summary>The bundle path of the worn item, or null while its model isn't there.</summary>
    private static string? ItemPath(PlayerBody.SlotView view)
    {
        var path = view.ContainedItem?.Value?.Prefab?.path;
        return string.IsNullOrEmpty(path) || view.Model == null ? null : path;
    }

    private sealed class Outfit(PlayerBody.SlotView wrapView, PlayerBody.SlotView maskView)
    {
        public PlayerBody.SlotView WrapView { get; } = wrapView;
        public PlayerBody.SlotView MaskView { get; } = maskView;
        public PlayerBody.SlotView? EyewearView { get; set; }
        public List<Swap> Swaps { get; } = [];
        public List<Swap> EyewearSwaps { get; } = [];
    }

    private sealed class Swap(Part part, Combination combination)
    {
        public Part Part { get; } = part;
        public Combination Combination { get; } = combination;
        public Mesh? Original;
        public Mesh? Fitted;
    }

    private readonly record struct MeshKey(string Name, int VertexCount, Num.Vector3 Center)
    {
        public static MeshKey Of(Mesh mesh)
        {
            var center = mesh.bounds.center;
            return new MeshKey(mesh.name, mesh.vertexCount, new Num.Vector3(center.x, center.y, center.z));
        }
    }

    /// <summary>One renderer of a worn model.</summary>
    private sealed class Part
    {
        private SkinnedMeshRenderer? _skinned;
        private MeshFilter? _filter;

        /// <summary>The meshes the game may switch this renderer between.</summary>
        public List<Mesh> Variants { get; } = [];

        public bool Exists => _skinned != null || _filter != null;
        public Component Source { get; private init; } = null!;
        public Transform[] Bones => _skinned == null ? [] : _skinned.bones.ToArray();
        public Transform? Rigid => _filter == null ? null : _filter.transform;

        public Mesh? Mesh
        {
            get => _skinned != null ? _skinned.sharedMesh : _filter != null ? _filter.sharedMesh : null;
            set
            {
                if (_skinned != null)
                {
                    _skinned.sharedMesh = value;
                }
                else if (_filter != null)
                {
                    _filter.sharedMesh = value;
                }
            }
        }

        public static List<Part> Collect(PlayerBody.SlotView view)
        {
            var parts = new List<Part>();
            var dresses = view.Dresses;
            if (dresses == null)
            {
                return parts;
            }

            foreach (var dress in dresses)
            {
                if (dress == null)
                {
                    continue;
                }

                var lods = (dress as SkinDress)?._lods;
                if (lods != null)
                {
                    foreach (var lod in lods)
                    {
                        if (lod != null)
                        {
                            Add(parts, lod.SkinnedMeshRenderer, null, OtherVersions(() => (lod as CustomItemSkin)?.Data));
                        }
                    }

                    continue;
                }

                if (dress.Renderers == null)
                {
                    continue;
                }

                foreach (var renderer in dress.Renderers)
                {
                    if (renderer != null)
                    {
                        var skinned = renderer as SkinnedMeshRenderer;
                        Add(parts, skinned, skinned == null ? renderer.GetComponent<MeshFilter>() : null, OtherVersions(() => renderer.GetComponent<CustomItem>()?._data));
                    }
                }
            }

            return parts;
        }

        private static void Add(List<Part> parts, SkinnedMeshRenderer? skinned, MeshFilter? filter, Mesh?[] otherVersions)
        {
            Component? source = skinned != null ? skinned : filter;
            if (source == null || parts.Any(p => p.Source == source))
            {
                return;
            }

            var part = new Part { _skinned = skinned, _filter = filter, Source = source };
            if (part.Mesh is { } current && current != null)
            {
                part.Variants.Add(current);
            }

            foreach (var variant in otherVersions)
            {
                if (variant != null && part.Variants.All(v => v != variant))
                {
                    part.Variants.Add(variant);
                }
            }

            parts.Add(part);
        }

        private static Mesh?[] OtherVersions(Func<CustomItemData?> read)
        {
            try
            {
                return read() is { } data ? [data.Base, data.Custom] : [];
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogWarning($"Could not read the other versions of a face cover: {ex.Message}");
                return [];
            }
        }
    }

    /// <summary>Everything the background thread needs to know about one mesh. Holds no game objects.</summary>
    private sealed record MeshInfo(MeshKey Key, string[] Bones, Num.Matrix4x4[] ToWrapBones);

    /// <summary>Fitted meshes, and what is needed to put more on top: all layers in the space of the head bone.</summary>
    private sealed record FitResult(Dictionary<MeshKey, MeshGeometry> Meshes, int Anchor, string AnchorName, MaskFitter.Surface[] Layers);

    /// <summary>The fitted meshes for one balaclava or shemagh together with one mask, or for goggles over such a pair.</summary>
    private sealed class Combination
    {
        private readonly Dictionary<MeshKey, Mesh> _meshes = new();
        private Task<FitResult> _work = null!;
        private (string Wrap, string Mask, string Eyewear) _key;
        private bool _reported;

        public bool Finished => _work.IsCompleted;
        public bool Failed => !_work.IsCompletedSuccessfully;

        public static Combination Begin((string Wrap, string Mask, string Eyewear) key, List<Part> wrap, List<Part> mask)
        {
            // Rigid masks have no bones of their own, so note where they sit relative to each bone of the fabric.
            var bones = WrapBones(wrap);
            var wrapInfo = wrap.SelectMany(p => Describe(p, bones)).ToArray();
            var maskInfo = mask.SelectMany(p => Describe(p, bones)).ToArray();
            string wrapFile = FindBundle(key.Wrap), maskFile = FindBundle(key.Mask);
            return new Combination { _key = key, _work = InBackground(() => Work(wrapFile, maskFile, wrapInfo, maskInfo)) };
        }

        public static Combination BeginStrap((string Wrap, string Mask, string Eyewear) key, Combination pair, List<Part> wrap, List<Part> eyewear)
        {
            var bones = WrapBones(wrap);
            var info = eyewear.SelectMany(p => Describe(p, bones)).ToArray();
            var file = FindBundle(key.Eyewear);
            var below = pair._work.Result;
            return new Combination { _key = key, _work = InBackground(() => WorkStrap(file, info, below)) };
        }

        private static Transform[] WrapBones(List<Part> wrap)
        {
            return wrap.Select(p => p.Bones).FirstOrDefault(b => b.Length > 0) ?? [];
        }

        public Mesh? FittedMesh(MeshKey key)
        {
            if (_meshes.TryGetValue(key, out var mesh) && mesh != null)
            {
                return mesh;
            }

            return _work.Result.Meshes.TryGetValue(key, out var geometry) ? _meshes[key] = Build(geometry) : null;
        }

        public void ReportOnce()
        {
            if (_reported)
            {
                return;
            }

            _reported = true;
            string wrap = Path.GetFileNameWithoutExtension(_key.Wrap), mask = Path.GetFileNameWithoutExtension(_key.Mask);
            if (_key.Eyewear != "")
            {
                (wrap, mask) = ($"{mask} and {wrap}", Path.GetFileNameWithoutExtension(_key.Eyewear));
            }

            if (Failed)
            {
                Plugin.LogSource.LogWarning($"Could not fit {mask} over {wrap}, showing both unchanged: {_work.Exception?.GetBaseException().Message}");
            }
            else
            {
                Plugin.LogSource.LogInfo($"Fitted {mask} over {wrap} ({_work.Result.Meshes.Count} meshes adjusted).");
            }
        }

        private static IEnumerable<MeshInfo> Describe(Part part, Transform[] wrapBones)
        {
            var bones = part.Bones.Select(b => b == null ? "" : b.name).ToArray();
            var rigid = part.Rigid;
            var toWrapBones = rigid == null
                ? []
                : wrapBones.Select(b => b == null ? default : ToNumerics(b.worldToLocalMatrix * rigid.localToWorldMatrix)).ToArray();
            return part.Variants.Select(m => new MeshInfo(MeshKey.Of(m), bones, toWrapBones)).ToArray();
        }

        private static string FindBundle(string path)
        {
            if (SPT.Custom.Utils.BundleManager.Bundles.TryGetValue(path, out var modded))
            {
                return SPT.Custom.Utils.BundleManager.GetBundleFilePath(modded);
            }

            return Path.Combine(Application.streamingAssetsPath, "Windows", path);
        }

        /// <summary>On a thread of its own that always gives way to the game.</summary>
        private static Task<FitResult> InBackground(Func<FitResult> work)
        {
            return Task.Factory.StartNew(
                () =>
                {
                    Thread.CurrentThread.Priority = System.Threading.ThreadPriority.BelowNormal;
                    return work();
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        // ---- Background thread: no game or Unity calls from here on -------------------------------------------

        private static FitResult Work(string wrapFile, string maskFile, MeshInfo[] wrapInfo, MeshInfo[] maskInfo)
        {
            var wraps = Match(BundleMeshReader.Read(wrapFile), wrapInfo.Where(w => w.Bones.Length > 0));
            var masks = Match(BundleMeshReader.Read(maskFile), maskInfo);
            if (wraps.Count == 0 || masks.Count == 0)
            {
                throw new InvalidDataException("the worn meshes are not in their bundles");
            }

            // Everything is compared in the space of the bone the fabric follows, which is the head.
            var anchor = wraps[0].Geometry.MainBone();
            var anchorName = wraps[0].Info.Bones[anchor];
            var parts = wraps.Concat(masks).Select(p => new Placed(p.Info, p.Geometry, anchor, anchorName)).ToArray();
            var surfaces = parts.Select(p => p.Surface).ToArray();
            var (fabrics, lifted) = MaskFitter.Fit(surfaces[..wraps.Count], surfaces[wraps.Count..]);
            var moved = fabrics.Concat(lifted).ToArray();
            var layers = surfaces.Select((s, i) => s with { Vertices = moved[i] ?? s.Vertices }).ToArray();
            return new FitResult(Changed(parts, moved), anchor, anchorName, layers);
        }

        private static FitResult WorkStrap(string file, MeshInfo[] info, FitResult below)
        {
            var parts = Match(BundleMeshReader.Read(file), info)
                .Select(p => new Placed(p.Info, p.Geometry, below.Anchor, below.AnchorName)).ToArray();
            if (parts.Length == 0)
            {
                throw new InvalidDataException("the worn meshes are not in their bundle");
            }

            var moved = MaskFitter.FitStraps(parts.Select(p => p.Surface).ToArray(), below.Layers);
            return below with { Meshes = Changed(parts, moved), Layers = [] };
        }

        private static Dictionary<MeshKey, MeshGeometry> Changed(Placed[] parts, Num.Vector3[]?[] moved)
        {
            var result = new Dictionary<MeshKey, MeshGeometry>();
            for (var i = 0; i < parts.Length; i++)
            {
                if (moved[i] is { } vertices)
                {
                    var fromHead = parts[i].FromHead;
                    parts[i].Geometry.Vertices = vertices.Select(v => Num.Vector3.Transform(v, fromHead)).ToArray();
                    result[parts[i].Key] = parts[i].Geometry;
                }
            }

            return result;
        }

        /// <summary>A mesh moved into the space of the head bone.</summary>
        private sealed class Placed
        {
            public Placed(MeshInfo info, MeshGeometry geometry, int anchor, string anchorName)
            {
                Num.Matrix4x4 toHead;
                if (geometry.BoneIndices != null)
                {
                    var bone = Array.IndexOf(info.Bones, anchorName);
                    toHead = geometry.BindPoses[bone >= 0 ? bone : geometry.MainBone()];
                }
                else
                {
                    toHead = info.ToWrapBones[anchor];
                }

                if (!Num.Matrix4x4.Invert(toHead, out var fromHead))
                {
                    throw new InvalidDataException("unusable transform");
                }

                Key = info.Key;
                Geometry = geometry;
                FromHead = fromHead;
                Surface = new MaskFitter.Surface(
                    geometry.Vertices.Select(v => Num.Vector3.Transform(v, toHead)).ToArray(),
                    geometry.Normals.Select(n => Num.Vector3.TransformNormal(n, toHead)).ToArray(),
                    geometry.Triangles);
            }

            public MeshKey Key { get; }
            public MeshGeometry Geometry { get; }
            public Num.Matrix4x4 FromHead { get; }
            public MaskFitter.Surface Surface { get; }
        }

        private static List<(MeshInfo Info, MeshGeometry Geometry)> Match(List<MeshGeometry> available, IEnumerable<MeshInfo> worn)
        {
            var result = new List<(MeshInfo, MeshGeometry)>();
            foreach (var info in worn.DistinctBy(w => w.Key))
            {
                // Some bundles hold two meshes of the same name; the bounds tell them apart.
                var best = available
                    .Where(g => g.Name == info.Key.Name && g.Vertices.Length == info.Key.VertexCount)
                    .MinBy(g => Num.Vector3.Distance(g.Center, info.Key.Center));
                if (best != null && Num.Vector3.Distance(best.Center, info.Key.Center) < 0.001f)
                {
                    result.Add((info, best));
                }
            }

            return result;
        }
    }

    // ---- Unity meshes ---------------------------------------------------------------------------------------------

    private static Mesh Build(MeshGeometry source)
    {
        var mesh = new Mesh
        {
            name = source.Name + " (DualFaceCover)",
            // Kept for as long as the game runs, so changing scenes doesn't unload it.
            hideFlags = HideFlags.HideAndDontSave
        };

        mesh.vertices = Convert<Num.Vector3, Vector3>(source.Vertices);
        mesh.normals = Convert<Num.Vector3, Vector3>(source.Normals);
        if (source.Tangents != null)
        {
            mesh.tangents = Convert<Num.Vector4, Vector4>(source.Tangents);
        }

        if (source.Colors != null)
        {
            mesh.colors32 = source.Colors.Select(c => new Color32 { r = Channel(c.X), g = Channel(c.Y), b = Channel(c.Z), a = Channel(c.W) }).ToArray();
        }

        if (source.Uv != null)
        {
            mesh.uv = Convert<Num.Vector2, Vector2>(source.Uv);
        }

        if (source.Uv2 != null)
        {
            mesh.uv2 = Convert<Num.Vector2, Vector2>(source.Uv2);
        }

        if (source.BoneIndices != null)
        {
            var weights = new BoneWeight[source.Vertices.Length];
            for (var i = 0; i < weights.Length; i++)
            {
                weights[i] = new BoneWeight
                {
                    weight0 = source.BoneWeights![i * 4],
                    weight1 = source.BoneWeights[i * 4 + 1],
                    weight2 = source.BoneWeights[i * 4 + 2],
                    weight3 = source.BoneWeights[i * 4 + 3],
                    boneIndex0 = source.BoneIndices[i * 4],
                    boneIndex1 = source.BoneIndices[i * 4 + 1],
                    boneIndex2 = source.BoneIndices[i * 4 + 2],
                    boneIndex3 = source.BoneIndices[i * 4 + 3]
                };
            }

            mesh.boneWeights = weights;
            mesh.bindposes = source.BindPoses.Select(ToUnity).ToArray();
        }

        mesh.subMeshCount = source.SubMeshes.Length;
        for (var i = 0; i < source.SubMeshes.Length; i++)
        {
            var (start, count) = source.SubMeshes[i];
            mesh.SetTriangles(source.Triangles.AsSpan(start, count).ToArray(), i);
        }

        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;

        static byte Channel(float value) => (byte)Math.Clamp(MathF.Round(value * 255f), 0f, 255f);
    }

    private static TTo[] Convert<TFrom, TTo>(TFrom[] source) where TFrom : struct where TTo : struct
    {
        return MemoryMarshal.Cast<TFrom, TTo>(source).ToArray();
    }

    // Unity multiplies column vectors, System.Numerics row vectors.
    private static Num.Matrix4x4 ToNumerics(Matrix4x4 m)
    {
        return new Num.Matrix4x4(m.m00, m.m10, m.m20, m.m30, m.m01, m.m11, m.m21, m.m31, m.m02, m.m12, m.m22, m.m32, m.m03, m.m13, m.m23, m.m33);
    }

    private static Matrix4x4 ToUnity(Num.Matrix4x4 m)
    {
        return new Matrix4x4
        {
            m00 = m.M11, m10 = m.M12, m20 = m.M13, m30 = m.M14,
            m01 = m.M21, m11 = m.M22, m21 = m.M23, m31 = m.M24,
            m02 = m.M31, m12 = m.M32, m22 = m.M33, m32 = m.M34,
            m03 = m.M41, m13 = m.M42, m23 = m.M43, m33 = m.M44
        };
    }
}

/// <summary>Picks up finished background work. Switched off whenever there is none.</summary>
public sealed class ClippingFixRunner : MonoBehaviour
{
    private void Update()
    {
        try
        {
            if (!ClippingFix.Tick())
            {
                enabled = false;
            }
        }
        catch (Exception ex)
        {
            enabled = false;
            Plugin.LogSource.LogError($"ClippingFixRunner error: {ex}");
        }
    }
}

public sealed class SlotViewDestroyModelPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(PlayerBody.SlotView), nameof(PlayerBody.SlotView.DestroyCurrentModel));
    }

    [PatchPrefix]
    private static void Prefix(PlayerBody.SlotView __instance, out bool __state)
    {
        // Empty slots are cleared too; those need no work afterwards.
        __state = __instance._model != null;
        try
        {
            ClippingFix.OnModelRemoved(__instance);
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"SlotViewDestroyModelPatch error: {ex}");
        }
    }

    [PatchPostfix]
    private static void Postfix(PlayerBody.SlotView __instance, bool __state)
    {
        try
        {
            if (__state && PlayerBodyInitPatch.ExtraBodySlotViewSet.Contains(__instance))
            {
                GearVariants.Refresh(__instance._playerBody);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"SlotViewDestroyModelPatch error: {ex}");
        }
    }
}

public sealed class CustomItemSkinVariantPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(CustomItemSkin), nameof(CustomItemSkin.SetIsCustom));
    }

    /// <summary>
    /// Removed gear can still be told about slot changes. The game doesn't check whether its renderer still exists and
    /// throws, which fills the console with errors, so skip those.
    /// </summary>
    [PatchPrefix]
    private static bool Prefix(CustomItemSkin __instance)
    {
        try
        {
            return __instance.SkinnedMeshRenderer != null;
        }
        catch
        {
            // Can't tell, so let the game handle it as usual.
            return true;
        }
    }

    [PatchPostfix]
    private static void Postfix(CustomItemSkin __instance)
    {
        try
        {
            ClippingFix.OnVariantChanged(__instance.SkinnedMeshRenderer);
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"CustomItemSkinVariantPatch error: {ex}");
        }
    }
}
