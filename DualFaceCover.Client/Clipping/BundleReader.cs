#nullable enable annotations
#nullable disable warnings
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace DualFaceCover.Client.Clipping;

/// <summary>A mesh as stored on disk. The game's own copies live on the graphics card and cannot be read.</summary>
public sealed class MeshData
{
    public string Name = "";
    public Vector3[] Vertices = Array.Empty<Vector3>();
    public Vector3[]? Normals;
    public Vector4[]? Tangents;
    public Vector4[]? Colors;
    public Vector2[]?[] Uvs = new Vector2[4][];
    public int[]? BoneIndices;
    public float[]? BoneWeights;
    public Matrix4x4[] BindPoses = Array.Empty<Matrix4x4>();
    public int[][] SubMeshes = Array.Empty<int[]>();
    public Vector3 Center;
    public bool HasBlendShapes;
}

/// <summary>Reads objects out of Unity asset bundles, both the game's and those shipped by mods.</summary>
public static class BundleReader
{
    public const int MeshClass = 43;
    private const long MaxUnpackedSize = 768L * 1024 * 1024;

    public sealed class Node
    {
        public int Level;
        public string Type = "";
        public string Name = "";
        public bool Align;
        public int End;
    }

    public sealed class Entry
    {
        public long PathId;
        public int ClassId;
        public Dictionary<string, object?> Value = new();
    }

    public static List<MeshData> ReadMeshes(string path)
    {
        using var bundle = new Bundle(path);
        var meshes = new List<MeshData>();
        foreach (var file in bundle.Files.Where(IsAssetFile))
        {
            foreach (var entry in ReadObjects(bundle.Read(file), id => id == MeshClass))
            {
                var mesh = ToMesh(entry.Value, bundle);
                if (mesh != null)
                {
                    meshes.Add(mesh);
                }
            }
        }

        return meshes;
    }

    public static bool IsAssetFile(string name) =>
        !name.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase);

    /// <summary>An open bundle. Only unpacks the parts that are asked for, because most of a bundle is textures.</summary>
    public sealed class Bundle : IDisposable
    {
        private const int HeaderSize = 512;

        private readonly FileStream _stream;
        private readonly (long Start, int Full, long PackedStart, int Packed, int Method)[] _blocks;
        private readonly Dictionary<string, (long Start, long Size)> _files = new(StringComparer.OrdinalIgnoreCase);
        // Blocks are all about the same size, so these are used again for each one.
        private byte[] _packed = Array.Empty<byte>();
        private byte[] _unpacked = Array.Empty<byte>();

        public Bundle(string path)
        {
            _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
            try
            {
                var r = new Reader(ReadPacked(0, (int)Math.Min(HeaderSize, _stream.Length)), 0, true);
                if (r.Text() != "UnityFS")
                {
                    throw new InvalidDataException("Not a UnityFS bundle.");
                }

                var version = r.Int32();
                r.Text();
                r.Text();
                r.Int64();
                var packedInfo = r.Int32();
                var fullInfo = r.Int32();
                var flags = r.Int32();
                if (version >= 7)
                {
                    r.Align(16);
                }

                var infoAtEnd = (flags & 0x80) != 0;
                var infoStart = infoAtEnd ? _stream.Length - packedInfo : r.Position;
                var info = new Reader(Decompress(ReadPacked(infoStart, packedInfo), 0, packedInfo, fullInfo, flags & 0x3F), 0, true);
                if (!infoAtEnd)
                {
                    r.Position += packedInfo;
                }

                if ((flags & 0x200) != 0)
                {
                    r.Align(16);
                }

                info.Position = 16;
                _blocks = new (long, int, long, int, int)[info.Int32()];
                long start = 0, packedStart = r.Position;
                for (var i = 0; i < _blocks.Length; i++)
                {
                    var (full, packed, method) = (info.Int32(), info.Int32(), info.UInt16() & 0x3F);
                    _blocks[i] = (start, full, packedStart, packed, method);
                    start += full;
                    packedStart += packed;
                }

                for (var count = info.Int32(); count > 0; count--)
                {
                    var offset = info.Int64();
                    var size = info.Int64();
                    info.Int32();
                    _files[info.Text()] = (offset, size);
                }
            }
            catch
            {
                _stream.Dispose();
                throw;
            }
        }

        public IEnumerable<string> Files => _files.Keys;

        public bool Has(string file) => _files.ContainsKey(file);

        public byte[] Read(string file) => Read(file, 0, _files[file].Size);

        public byte[] Read(string file, long offset, long size)
        {
            var (fileStart, fileSize) = _files[file];
            if (offset < 0 || size < 0 || offset + size > fileSize || size > MaxUnpackedSize)
            {
                throw new InvalidDataException("Damaged bundle.");
            }

            var from = fileStart + offset;
            var to = from + size;
            var result = new byte[size];
            long done = 0;
            foreach (var block in _blocks)
            {
                if (block.Start + block.Full <= from || block.Start >= to)
                {
                    continue;
                }

                var first = Math.Max(from, block.Start);
                var length = (int)(Math.Min(to, block.Start + block.Full) - first);
                var at = (int)(first - from);
                var skipped = (int)(first - block.Start);
                if (block.Method == 0)
                {
                    // Not compressed, so the wanted part can be read on its own. These blocks can be as large as the whole bundle.
                    Fill(result, block.PackedStart + skipped, length, at);
                }
                else
                {
                    Grow(ref _packed, block.Packed);
                    Fill(_packed, block.PackedStart, block.Packed);
                    if (length == block.Full)
                    {
                        Decompress(_packed, 0, block.Packed, block.Full, block.Method, result, at);
                    }
                    else
                    {
                        Grow(ref _unpacked, block.Full);
                        Decompress(_packed, 0, block.Packed, block.Full, block.Method, _unpacked, 0);
                        Buffer.BlockCopy(_unpacked, skipped, result, at, length);
                    }
                }

                done += length;
            }

            return done == size ? result : throw new InvalidDataException("Damaged bundle.");
        }

        public void Dispose() => _stream.Dispose();

        private static void Grow(ref byte[] buffer, int size)
        {
            if (buffer.Length < size)
            {
                buffer = new byte[size];
            }
        }

        private byte[] ReadPacked(long start, int size)
        {
            var data = new byte[size];
            Fill(data, start, size);
            return data;
        }

        private void Fill(byte[] target, long start, int size, int at = 0)
        {
            _stream.Position = start;
            for (var end = at + size; at < end;)
            {
                var read = _stream.Read(target, at, end - at);
                at += read > 0 ? read : throw new EndOfStreamException();
            }
        }
    }

    private static byte[] Decompress(byte[] source, int start, int packed, int full, int method)
    {
        var target = new byte[full];
        Decompress(source, start, packed, full, method, target, 0);
        return target;
    }

    private static void Decompress(byte[] source, int start, int packed, int full, int method, byte[] target, int at)
    {
        switch (method)
        {
            case 0:
                Buffer.BlockCopy(source, start, target, at, full);
                return;
            case 2:
            case 3:
                Lz4(source, start, start + packed, target, at, at + full);
                return;
            default:
                throw new InvalidDataException($"Bundle compression {method} is not supported.");
        }
    }

    private static void Lz4(byte[] s, int i, int end, byte[] t, int o, int limit)
    {
        while (i < end)
        {
            int token = s[i++];
            var literals = Length(token >> 4);
            if (o + literals > limit || i + literals > end)
            {
                throw new InvalidDataException("Damaged bundle.");
            }

            Buffer.BlockCopy(s, i, t, o, literals);
            i += literals;
            o += literals;
            if (i >= end)
            {
                return;
            }

            var from = o - (s[i] | s[i + 1] << 8);
            i += 2;
            var match = Length(token & 15) + 4;
            if (from < 0 || o + match > limit)
            {
                throw new InvalidDataException("Damaged bundle.");
            }

            while (match-- > 0)
            {
                t[o++] = t[from++];
            }
        }

        int Length(int value)
        {
            if (value == 15)
            {
                int more;
                do
                {
                    more = s[i++];
                    value += more;
                }
                while (more == 255);
            }

            return value;
        }
    }

    public static IEnumerable<Entry> ReadObjects(byte[] file, Func<int, bool> wanted)
    {
        var r = new Reader(file, 0, true);
        r.Int32();
        r.Int32();
        var version = r.Int32();
        long dataStart = r.Int32();
        if (version is < 17 or > 40)
        {
            throw new InvalidDataException($"Asset file version {version} is not supported.");
        }

        var big = r.Byte() != 0;
        r.Position += 3;
        if (version >= 22)
        {
            r.Int32();
            r.Int64();
            dataStart = r.Int64();
            r.Int64();
        }

        r.BigEndian = big;
        r.Text();
        r.Int32();
        if (r.Byte() == 0)
        {
            throw new InvalidDataException("Asset file has no type information.");
        }

        var types = new (int Class, List<Node> Nodes)[r.Int32()];
        for (var i = 0; i < types.Length; i++)
        {
            types[i] = ReadType(r, version);
        }

        var objects = new List<(long Id, long Start, int Type)>();
        for (var count = r.Int32(); count > 0; count--)
        {
            r.Align(4);
            var id = r.Int64();
            var start = version >= 22 ? r.Int64() : (uint)r.Int32();
            r.Int32();
            objects.Add((id, start, r.Int32()));
        }

        foreach (var (id, start, type) in objects)
        {
            var (classId, nodes) = types[type];
            if (nodes.Count > 0 && wanted(classId))
            {
                var body = new Reader(file, checked((int)(dataStart + start)), big);
                yield return new Entry { PathId = id, ClassId = classId, Value = (Dictionary<string, object?>)ReadValue(nodes, 0, body)! };
            }
        }
    }

    private static (int, List<Node>) ReadType(Reader r, int version)
    {
        var classId = r.Int32();
        r.Byte();
        var scriptIndex = (short)r.UInt16();
        r.Position += classId == 114 || scriptIndex >= 0 ? 32 : 16;
        if (version >= 23)
        {
            r.Position += 28;
        }

        var nodeCount = r.Int32();
        var textSize = r.Int32();
        var nodeSize = version >= 19 ? 32 : 24;
        var texts = r.Position + (nodeCount * nodeSize);
        var nodes = new List<Node>(nodeCount);
        for (var i = 0; i < nodeCount; i++)
        {
            var next = r.Position + nodeSize;
            r.UInt16();
            var level = r.Byte();
            r.Byte();
            var type = Text(r.Int32());
            var name = Text(r.Int32());
            r.Int32();
            r.Int32();
            nodes.Add(new Node { Level = level, Type = type, Name = name, Align = (r.Int32() & 0x4000) != 0 });
            r.Position = next;
        }

        for (var i = 0; i < nodeCount; i++)
        {
            var end = i + 1;
            while (end < nodeCount && nodes[end].Level > nodes[i].Level)
            {
                end++;
            }

            nodes[i].End = end;
        }

        r.Position = texts + textSize;
        if (version >= 21)
        {
            var dependencies = r.Int32();
            r.Position += dependencies * 4;
        }

        return (classId, nodes);

        string Text(int offset) => offset < 0
            ? CommonTexts.Get(offset & 0x7FFFFFFF)
            : new Reader(r.Data, texts + offset, false).Text();
    }

    private static object? ReadValue(List<Node> nodes, int index, Reader r)
    {
        var node = nodes[index];
        object? value;
        var align = node.Align;
        switch (node.Type)
        {
            case "bool": value = r.Byte() != 0; break;
            case "SInt8": value = (int)(sbyte)r.Byte(); break;
            case "UInt8" or "char": value = (int)r.Byte(); break;
            case "SInt16" or "short": value = (int)(short)r.UInt16(); break;
            case "UInt16" or "unsigned short": value = (int)r.UInt16(); break;
            case "int" or "SInt32" or "unsigned int" or "UInt32" or "Type*": value = r.Int32(); break;
            case "SInt64" or "long long" or "UInt64" or "unsigned long long" or "FileSize": value = r.Int64(); break;
            case "float": value = r.Float(); break;
            case "double": value = BitConverter.Int64BitsToDouble(r.Int64()); break;
            case "TypelessData":
                value = r.Bytes(r.Int32());
                align = true;
                break;
            case "string":
                value = Encoding.UTF8.GetString(r.Bytes(r.Int32()));
                align = true;
                break;
            default:
                if (index + 1 < node.End && nodes[index + 1].Type == "Array")
                {
                    align |= nodes[index + 1].Align;
                    value = ReadArray(nodes, index + 1, r);
                }
                else if (node.Type == "Array")
                {
                    value = ReadArray(nodes, index, r);
                }
                else
                {
                    var fields = new Dictionary<string, object?>();
                    for (var child = index + 1; child < node.End; child = nodes[child].End)
                    {
                        fields[nodes[child].Name] = ReadValue(nodes, child, r);
                    }

                    value = fields;
                }

                break;
        }

        if (align)
        {
            r.Align(4);
        }

        return value;
    }

    private static object ReadArray(List<Node> nodes, int array, Reader r)
    {
        var count = r.Int32();
        if (count < 0 || count > r.Data.Length - r.Position)
        {
            throw new InvalidDataException("Damaged asset file.");
        }

        var item = nodes[array + 1].End;
        if (nodes[item].Type is "UInt8" or "char")
        {
            return r.Bytes(count);
        }

        var list = new List<object?>(Math.Min(count, 65536));
        for (var i = 0; i < count; i++)
        {
            list.Add(ReadValue(nodes, item, r));
        }

        return list;
    }

    private static MeshData? ToMesh(Dictionary<string, object?> mesh, Bundle bundle)
    {
        var vertexData = Map(mesh["m_VertexData"]);
        var count = Int(vertexData["m_VertexCount"]);
        var data = (byte[])vertexData["m_DataSize"]!;
        if (mesh.TryGetValue("m_StreamData", out var stream) && Map(stream) is { } s && Convert.ToInt64(s["size"]) > 0)
        {
            var file = ((string)s["path"]!).Split('/').Last();
            if (!bundle.Has(file))
            {
                return null;
            }

            data = bundle.Read(file, Convert.ToInt64(s["offset"]), Convert.ToInt64(s["size"]));
        }

        if (count == 0 || data.Length == 0)
        {
            return null;
        }

        var channels = ((List<object?>)vertexData["m_Channels"]!).Select(Map)
            .Select(c => (Stream: Int(c["stream"]), Offset: Int(c["offset"]), Format: Int(c["format"]), Size: Int(c["dimension"]) & 0xF)).ToArray();
        var streams = channels.Where(c => c.Size > 0).Max(c => c.Stream) + 1;
        var starts = new int[streams];
        var strides = new int[streams];
        var position = 0;
        for (var i = 0; i < streams; i++)
        {
            strides[i] = channels.Where(c => c.Size > 0 && c.Stream == i).Sum(c => FormatSize(c.Format) * c.Size + 3 & ~3);
            starts[i] = position;
            position = position + (strides[i] * count) + 15 & ~15;
        }

        bool Has(int c) => c < channels.Length && channels[c].Size > 0;
        float Get(int c, int v, int part)
        {
            var ch = channels[c];
            return part >= ch.Size ? 0f : ReadNumber(data, starts[ch.Stream] + (strides[ch.Stream] * v) + ch.Offset + (FormatSize(ch.Format) * part), ch.Format);
        }

        T[]? Fill<T>(int c, Func<int, T> read)
        {
            if (!Has(c))
            {
                return null;
            }

            var values = new T[count];
            for (var v = 0; v < count; v++)
            {
                values[v] = read(v);
            }

            return values;
        }

        var result = new MeshData
        {
            Name = (string)mesh["m_Name"]!,
            Vertices = Fill(0, v => new Vector3(Get(0, v, 0), Get(0, v, 1), Get(0, v, 2)))!,
            Normals = Fill(1, v => new Vector3(Get(1, v, 0), Get(1, v, 1), Get(1, v, 2))),
            Tangents = Fill(2, v => new Vector4(Get(2, v, 0), Get(2, v, 1), Get(2, v, 2), Get(2, v, 3))),
            Colors = Fill(3, v => new Vector4(Get(3, v, 0), Get(3, v, 1), Get(3, v, 2), Get(3, v, 3))),
            Center = ToVector(Map(Map(mesh["m_LocalAABB"])["m_Center"])),
            HasBlendShapes = mesh.TryGetValue("m_Shapes", out var shapes) && Map(shapes).TryGetValue("channels", out var list) && ((List<object?>)list!).Count > 0,
        };
        for (var i = 0; i < 4; i++)
        {
            var c = 4 + i;
            result.Uvs[i] = Fill(c, v => new Vector2(Get(c, v, 0), Get(c, v, 1)));
        }

        if (Has(13))
        {
            result.BoneIndices = new int[count * 4];
            result.BoneWeights = new float[count * 4];
            for (var v = 0; v < count; v++)
            {
                for (var part = 0; part < 4; part++)
                {
                    result.BoneIndices[(v * 4) + part] = (int)Get(13, v, part);
                    result.BoneWeights[(v * 4) + part] = Has(12) ? Get(12, v, part) : part == 0 ? 1f : 0f;
                }
            }
        }

        result.BindPoses = ((List<object?>)mesh["m_BindPose"]!).Select(Map).Select(ToMatrix).ToArray();
        var wide = mesh.TryGetValue("m_IndexFormat", out var format) && Int(format) == 1;
        var indexData = (byte[])mesh["m_IndexBuffer"]!;
        result.SubMeshes = ((List<object?>)mesh["m_SubMeshes"]!).Select(Map).Select(sub =>
        {
            if (Int(sub["topology"]) != 0)
            {
                return Array.Empty<int>();
            }

            var first = Int(sub["firstByte"]);
            var baseVertex = Int(sub["baseVertex"]);
            var indices = new int[Int(sub["indexCount"])];
            for (var i = 0; i < indices.Length; i++)
            {
                indices[i] = baseVertex + (wide ? BitConverter.ToInt32(indexData, first + (i * 4)) : BitConverter.ToUInt16(indexData, first + (i * 2)));
            }

            return indices;
        }).ToArray();
        return result;
    }

    // Unity keeps matrices for column vectors; System.Numerics multiplies row vectors, so this transposes.
    public static Matrix4x4 ToMatrix(Dictionary<string, object?> m)
    {
        float E(int row, int column) => Convert.ToSingle(m[$"e{row}{column}"]);
        return new Matrix4x4(
            E(0, 0), E(1, 0), E(2, 0), E(3, 0),
            E(0, 1), E(1, 1), E(2, 1), E(3, 1),
            E(0, 2), E(1, 2), E(2, 2), E(3, 2),
            E(0, 3), E(1, 3), E(2, 3), E(3, 3));
    }

    public static Dictionary<string, object?> Map(object? value) => (Dictionary<string, object?>)value!;

    public static Vector3 ToVector(Dictionary<string, object?> v) => new(Convert.ToSingle(v["x"]), Convert.ToSingle(v["y"]), Convert.ToSingle(v["z"]));

    private static int Int(object? value) => Convert.ToInt32(value);

    private static int FormatSize(int format) => format switch
    {
        0 or 10 or 11 => 4,
        1 or 4 or 5 or 8 or 9 => 2,
        2 or 3 or 6 or 7 => 1,
        _ => throw new InvalidDataException($"Unknown vertex format {format}."),
    };

    private static float ReadNumber(byte[] d, int at, int format) => format switch
    {
        0 => BitConverter.ToSingle(d, at),
        1 => Half(BitConverter.ToUInt16(d, at)),
        2 => d[at] / 255f,
        3 => Math.Max((sbyte)d[at] / 127f, -1f),
        4 => BitConverter.ToUInt16(d, at) / 65535f,
        5 => Math.Max(BitConverter.ToInt16(d, at) / 32767f, -1f),
        6 => d[at],
        7 => (sbyte)d[at],
        8 => BitConverter.ToUInt16(d, at),
        9 => BitConverter.ToInt16(d, at),
        10 => BitConverter.ToUInt32(d, at),
        _ => BitConverter.ToInt32(d, at),
    };

    private static float Half(ushort h)
    {
        var exponent = h >> 10 & 31;
        var mantissa = h & 1023;
        var value = exponent switch
        {
            0 => mantissa * MathF.Pow(2, -24),
            31 => mantissa == 0 ? float.PositiveInfinity : float.NaN,
            _ => (1 + (mantissa / 1024f)) * MathF.Pow(2, exponent - 15),
        };
        return (h & 0x8000) != 0 ? -value : value;
    }

    public sealed class Reader
    {
        public readonly byte[] Data;
        public int Position;
        public bool BigEndian;

        public Reader(byte[] data, int position, bool bigEndian)
        {
            Data = data;
            Position = position;
            BigEndian = bigEndian;
        }

        public byte Byte() => Data[Position++];

        public ushort UInt16()
        {
            var (a, b) = (Data[Position], Data[Position + 1]);
            Position += 2;
            return (ushort)(BigEndian ? a << 8 | b : b << 8 | a);
        }

        public int Int32()
        {
            int a = UInt16(), b = UInt16();
            return BigEndian ? a << 16 | b : b << 16 | a;
        }

        public long Int64()
        {
            long a = (uint)Int32(), b = (uint)Int32();
            return BigEndian ? a << 32 | b : b << 32 | a;
        }

        public float Float() => BitConverter.Int32BitsToSingle(Int32());

        public byte[] Bytes(int count)
        {
            var bytes = Data.AsSpan(Position, count).ToArray();
            Position += count;
            return bytes;
        }

        public string Text()
        {
            var end = Array.IndexOf(Data, (byte)0, Position);
            var text = Encoding.UTF8.GetString(Data, Position, end - Position);
            Position = end + 1;
            return text;
        }

        public void Align(int size) => Position = (Position + size - 1) / size * size;
    }
}
