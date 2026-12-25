using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace DualFaceCover.Client;

/// <summary>A mesh as stored in an asset bundle.</summary>
internal sealed class MeshGeometry
{
    public string Name = "";
    public Vector3[] Vertices = [];
    public Vector3[] Normals = [];
    public Vector4[]? Tangents;
    public Vector4[]? Colors;
    public Vector2[]? Uv;
    public Vector2[]? Uv2;

    /// <summary>Four bones and weights per vertex; null for rigid meshes.</summary>
    public int[]? BoneIndices;
    public float[]? BoneWeights;
    public Matrix4x4[] BindPoses = [];

    public int[] Triangles = [];
    public (int Start, int Count)[] SubMeshes = [];
    public Vector3 Center;
    public Vector3 Extent;

    /// <summary>The bone most vertices follow, which is the head for anything worn on it.</summary>
    public int MainBone()
    {
        var votes = new int[Math.Max(BindPoses.Length, 1)];
        for (var v = 0; v < Vertices.Length; v++)
        {
            var best = 0;
            for (var k = 1; k < 4; k++)
            {
                if (BoneWeights![v * 4 + k] > BoneWeights[v * 4 + best])
                {
                    best = k;
                }
            }

            votes[BoneIndices![v * 4 + best]]++;
        }

        return Array.IndexOf(votes, votes.Max());
    }
}

/// <summary>
/// Reads meshes straight from a Unity asset bundle on disk. The game keeps its meshes on the graphics card only,
/// so their shape can't be read back from the loaded objects. Uses no Unity calls, so it is safe on any thread.
/// </summary>
internal static class BundleMeshReader
{
    private const int MeshClassId = 43;

    private static readonly int[] FormatSizes = [4, 2, 1, 1, 2, 2, 1, 1, 2, 2, 4, 4];

    public static List<MeshGeometry> Read(string path)
    {
        var files = Unpack(File.ReadAllBytes(path));
        var meshes = new List<MeshGeometry>();
        foreach (var (name, data) in files)
        {
            if (!name.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase))
            {
                meshes.AddRange(ReadMeshes(data).Select(m => ToGeometry(m, files)));
            }
        }

        return meshes;
    }

    private static MeshGeometry ToGeometry(Dictionary<string, object> mesh, Dictionary<string, byte[]> files)
    {
        var vertexData = (Dictionary<string, object>)mesh["m_VertexData"];
        var count = Int(vertexData["m_VertexCount"]);
        var data = (byte[])vertexData["m_DataSize"];
        var stream = (Dictionary<string, object>)mesh["m_StreamData"];
        if (Int(stream["size"]) > 0)
        {
            var source = files[Path.GetFileName((string)stream["path"])];
            data = source.AsSpan(Int(stream["offset"]), Int(stream["size"])).ToArray();
        }

        var channels = ((List<object>)vertexData["m_Channels"]).Select(c =>
        {
            var channel = (Dictionary<string, object>)c;
            return (Stream: Int(channel["stream"]), Offset: Int(channel["offset"]), Format: Int(channel["format"]), Size: Int(channel["dimension"]) & 15);
        }).ToArray();

        var streams = channels.Where(c => c.Size > 0).Max(c => c.Stream) + 1;
        var strides = new int[streams];
        var starts = new int[streams];
        var next = 0;
        for (var s = 0; s < streams; s++)
        {
            strides[s] = channels.Where(c => c.Size > 0 && c.Stream == s)
                .Select(c => c.Offset + (c.Size * FormatSizes[c.Format] + 3) / 4 * 4).DefaultIfEmpty(0).Max();
            starts[s] = next;
            next = (next + strides[s] * count + 15) / 16 * 16;
        }

        bool Has(int channel) => channel < channels.Length && channels[channel].Size > 0;

        float Get(int channel, int vertex, int component)
        {
            var c = channels[channel];
            if (component >= c.Size)
            {
                return 0f;
            }

            var at = starts[c.Stream] + vertex * strides[c.Stream] + c.Offset + component * FormatSizes[c.Format];
            return c.Format switch
            {
                0 => BitConverter.ToSingle(data, at),
                1 => HalfToSingle(BitConverter.ToUInt16(data, at)),
                2 => data[at] / 255f,
                3 => MathF.Max((sbyte)data[at] / 127f, -1f),
                4 => BitConverter.ToUInt16(data, at) / 65535f,
                5 => MathF.Max(BitConverter.ToInt16(data, at) / 32767f, -1f),
                6 => data[at],
                7 => (sbyte)data[at],
                8 => BitConverter.ToUInt16(data, at),
                9 => BitConverter.ToInt16(data, at),
                10 => BitConverter.ToUInt32(data, at),
                _ => BitConverter.ToInt32(data, at)
            };
        }

        T[] Fill<T>(Func<int, T> value) => Enumerable.Range(0, count).Select(value).ToArray();

        var bounds = (Dictionary<string, object>)mesh["m_LocalAABB"];
        var result = new MeshGeometry
        {
            Name = (string)mesh["m_Name"],
            Vertices = Fill(v => new Vector3(Get(0, v, 0), Get(0, v, 1), Get(0, v, 2))),
            Normals = Fill(v => new Vector3(Get(1, v, 0), Get(1, v, 1), Get(1, v, 2))),
            Tangents = Has(2) ? Fill(v => new Vector4(Get(2, v, 0), Get(2, v, 1), Get(2, v, 2), Get(2, v, 3))) : null,
            Colors = Has(3) ? Fill(v => new Vector4(Get(3, v, 0), Get(3, v, 1), Get(3, v, 2), Get(3, v, 3))) : null,
            Uv = Has(4) ? Fill(v => new Vector2(Get(4, v, 0), Get(4, v, 1))) : null,
            Uv2 = Has(5) ? Fill(v => new Vector2(Get(5, v, 0), Get(5, v, 1))) : null,
            Center = ToVector((Dictionary<string, object>)bounds["m_Center"]),
            Extent = ToVector((Dictionary<string, object>)bounds["m_Extent"])
        };

        result.BindPoses = ((List<object>)mesh["m_BindPose"]).Select(pose =>
        {
            // Stored row by row for column vectors; System.Numerics uses row vectors, so transpose.
            var e = ((Dictionary<string, object>)pose).Values.Select(Convert.ToSingle).ToArray();
            return new Matrix4x4(e[0], e[4], e[8], e[12], e[1], e[5], e[9], e[13], e[2], e[6], e[10], e[14], e[3], e[7], e[11], e[15]);
        }).ToArray();

        if (Has(13) && result.BindPoses.Length > 0)
        {
            result.BoneIndices = new int[count * 4];
            result.BoneWeights = new float[count * 4];
            for (var v = 0; v < count; v++)
            {
                for (var k = 0; k < 4; k++)
                {
                    result.BoneIndices[v * 4 + k] = (int)Get(13, v, k);
                    result.BoneWeights[v * 4 + k] = Has(12) ? Get(12, v, k) : k == 0 ? 1f : 0f;
                }
            }
        }

        var indices = (byte[])mesh["m_IndexBuffer"];
        var size = Int(mesh["m_IndexFormat"]) == 0 ? 2 : 4;
        result.Triangles = new int[indices.Length / size];
        for (var i = 0; i < result.Triangles.Length; i++)
        {
            result.Triangles[i] = size == 2 ? BitConverter.ToUInt16(indices, i * 2) : BitConverter.ToInt32(indices, i * 4);
        }

        result.SubMeshes = ((List<object>)mesh["m_SubMeshes"]).Select(s =>
        {
            var sub = (Dictionary<string, object>)s;
            if (Int(sub["topology"]) != 0)
            {
                throw new NotSupportedException("mesh is not made of triangles");
            }

            var start = Int(sub["firstByte"]) / size;
            var length = Int(sub["indexCount"]);
            var baseVertex = Int(sub["baseVertex"]);
            for (var i = start; baseVertex != 0 && i < start + length; i++)
            {
                result.Triangles[i] += baseVertex;
            }

            return (start, length);
        }).ToArray();

        return result;
    }

    private static Vector3 ToVector(Dictionary<string, object> v)
    {
        return new Vector3(Convert.ToSingle(v["x"]), Convert.ToSingle(v["y"]), Convert.ToSingle(v["z"]));
    }

    private static int Int(object value) => checked((int)(long)value);

    private static float HalfToSingle(ushort half)
    {
        int exponent = half >> 10 & 31, fraction = half & 1023;
        var value = exponent switch
        {
            0 => fraction * MathF.Pow(2f, -24f),
            31 => fraction == 0 ? float.PositiveInfinity : float.NaN,
            _ => (1f + fraction / 1024f) * MathF.Pow(2f, exponent - 15)
        };
        return (half & 0x8000) != 0 ? -value : value;
    }

    // ---- Bundle container -------------------------------------------------------------------------------------

    private static Dictionary<string, byte[]> Unpack(byte[] bundle)
    {
        var reader = new Reader(bundle, 0, true);
        if (reader.Text() != "UnityFS")
        {
            throw new NotSupportedException("not a UnityFS bundle");
        }

        var version = reader.Int32();
        reader.Text();
        reader.Text();
        reader.Int64();
        int packed = reader.Int32(), unpacked = reader.Int32(), flags = reader.Int32();
        if (version >= 7)
        {
            reader.Align(16);
        }

        var headerAt = (flags & 0x80) != 0 ? bundle.Length - packed : reader.Position;
        if ((flags & 0x80) == 0)
        {
            reader.Position += packed;
        }

        var header = new Reader(Decompress(bundle, headerAt, packed, unpacked, flags & 0x3f), 16, true);
        if ((flags & 0x200) != 0)
        {
            reader.Align(16);
        }

        var blocks = header.Int32();
        using var content = new MemoryStream();
        for (var i = 0; i < blocks; i++)
        {
            int full = header.Int32(), stored = header.Int32();
            var compression = header.UInt16() & 0x3f;
            content.Write(Decompress(bundle, reader.Position, stored, full, compression));
            reader.Position += stored;
        }

        var all = content.ToArray();
        var files = new Dictionary<string, byte[]>();
        var count = header.Int32();
        for (var i = 0; i < count; i++)
        {
            long offset = header.Int64(), length = header.Int64();
            header.Int32();
            files[header.Text()] = all.AsSpan(checked((int)offset), checked((int)length)).ToArray();
        }

        return files;
    }

    private static byte[] Decompress(byte[] source, int start, int length, int fullLength, int method)
    {
        switch (method)
        {
            case 0:
                return source.AsSpan(start, length).ToArray();
            case 2 or 3:
                break;
            default:
                throw new NotSupportedException($"bundle compression {method}");
        }

        // LZ4 block
        var result = new byte[fullLength];
        int read = start, end = start + length, write = 0;
        while (read < end)
        {
            int token = source[read++];
            var literals = Length(token >> 4);
            Buffer.BlockCopy(source, read, result, write, literals);
            read += literals;
            write += literals;
            if (read >= end)
            {
                break;
            }

            var distance = source[read] | source[read + 1] << 8;
            read += 2;
            for (var match = Length(token & 15) + 4; match > 0; match--, write++)
            {
                result[write] = result[write - distance];
            }
        }

        return result;

        int Length(int value)
        {
            if (value == 15)
            {
                int more;
                do
                {
                    more = source[read++];
                    value += more;
                }
                while (more == 255);
            }

            return value;
        }
    }

    // ---- Serialized file --------------------------------------------------------------------------------------

    private sealed record Field(int Level, string Type, string Name, bool Aligned);

    private static List<Dictionary<string, object>> ReadMeshes(byte[] file)
    {
        var reader = new Reader(file, 8, true);
        var version = reader.Int32();
        if (version < 22)
        {
            throw new NotSupportedException($"asset format {version}");
        }

        reader.Int32();
        var bigEndian = reader.Byte() != 0;
        reader.Position += 3 + 4 + 8;
        var dataStart = reader.Int64();
        reader.Int64();
        reader.BigEndian = bigEndian;
        reader.Text();
        reader.Int32();
        if (reader.Byte() == 0)
        {
            throw new NotSupportedException("bundle has no type information");
        }

        var types = new (int ClassId, List<Field> Fields)[reader.Int32()];
        for (var i = 0; i < types.Length; i++)
        {
            types[i] = ReadType(reader, version);
        }

        var meshes = new List<Dictionary<string, object>>();
        var objects = reader.Int32();
        for (var i = 0; i < objects; i++)
        {
            reader.Align(4);
            reader.Int64();
            var offset = reader.Int64();
            reader.Int32();
            var (classId, fields) = types[reader.Int32()];
            if (classId == MeshClassId)
            {
                var index = 0;
                meshes.Add((Dictionary<string, object>)ReadValue(fields, ref index, new Reader(file, checked((int)(dataStart + offset)), bigEndian)));
            }
        }

        return meshes;
    }

    private static (int, List<Field>) ReadType(Reader reader, int version)
    {
        var classId = reader.Int32();
        reader.Byte();
        var script = (short)reader.UInt16();
        reader.Position += classId == 114 || script >= 0 ? 32 : 16;
        if (version >= 23)
        {
            reader.Position += 16 + 4 + 8;
        }

        int count = reader.Int32(), textLength = reader.Int32();
        var texts = reader.Position + count * 32;
        var fields = new List<Field>(count);
        for (var i = 0; i < count; i++)
        {
            reader.UInt16();
            int level = reader.Byte();
            reader.Byte();
            string type = Text(reader.Int32()), name = Text(reader.Int32());
            reader.Position += 8;
            var flags = reader.Int32();
            reader.Position += 8;
            fields.Add(new Field(level, type, name, (flags & 0x4000) != 0));
        }

        reader.Position = texts + textLength;
        var dependencies = reader.Int32();
        reader.Position += dependencies * 4;
        return (classId, fields);

        string Text(int offset)
        {
            return offset < 0
                ? CommonTexts.TryGetValue(offset & 0x7fffffff, out var common) ? common : ""
                : new Reader(reader.Data, texts + offset, true).Text();
        }
    }

    private static object ReadValue(List<Field> fields, ref int index, Reader reader)
    {
        var field = fields[index];
        var end = index + 1;
        while (end < fields.Count && fields[end].Level > field.Level)
        {
            end++;
        }

        object value;
        switch (field.Type)
        {
            case "bool" or "UInt8":
                value = (long)reader.Byte();
                break;
            case "char" or "SInt8":
                value = (long)(sbyte)reader.Byte();
                break;
            case "SInt16" or "short":
                value = (long)(short)reader.UInt16();
                break;
            case "UInt16" or "unsigned short":
                value = (long)reader.UInt16();
                break;
            case "int" or "SInt32":
                value = (long)reader.Int32();
                break;
            case "unsigned int" or "UInt32" or "Type*":
                value = (long)(uint)reader.Int32();
                break;
            case "SInt64" or "long long" or "UInt64" or "unsigned long long" or "FileSize":
                value = reader.Int64();
                break;
            case "float":
                value = BitConverter.Int32BitsToSingle(reader.Int32());
                break;
            case "double":
                value = BitConverter.Int64BitsToDouble(reader.Int64());
                break;
            case "string":
                value = Encoding.UTF8.GetString(reader.Bytes(reader.Int32()));
                reader.Align(4);
                break;
            case "TypelessData":
                value = reader.Bytes(reader.Int32());
                reader.Align(4);
                break;
            default:
                value = index + 1 < end && fields[index + 1].Type == "Array"
                    ? ReadArray(fields, index + 1, reader)
                    : ReadObject(fields, index + 1, end, reader);
                break;
        }

        index = end;
        if (field.Aligned)
        {
            reader.Align(4);
        }

        return value;
    }

    private static object ReadArray(List<Field> fields, int array, Reader reader)
    {
        var length = reader.Int32();
        var element = array + 2;
        object value;
        if (fields[element].Type is "UInt8" or "char")
        {
            value = reader.Bytes(length);
        }
        else
        {
            var list = new List<object>(length);
            for (var i = 0; i < length; i++)
            {
                var index = element;
                list.Add(ReadValue(fields, ref index, reader));
            }

            value = list;
        }

        if (fields[array].Aligned)
        {
            reader.Align(4);
        }

        return value;
    }

    private static object ReadObject(List<Field> fields, int index, int end, Reader reader)
    {
        var result = new Dictionary<string, object>();
        while (index < end)
        {
            var name = fields[index].Name;
            result[name] = ReadValue(fields, ref index, reader);
        }

        return result;
    }

    private sealed class Reader(byte[] data, int position, bool bigEndian)
    {
        public readonly byte[] Data = data;
        public int Position = position;
        public bool BigEndian = bigEndian;

        public byte Byte() => Data[Position++];

        public ushort UInt16()
        {
            var span = Data.AsSpan(Position);
            Position += 2;
            return BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(span) : BinaryPrimitives.ReadUInt16LittleEndian(span);
        }

        public int Int32()
        {
            var span = Data.AsSpan(Position);
            Position += 4;
            return BigEndian ? BinaryPrimitives.ReadInt32BigEndian(span) : BinaryPrimitives.ReadInt32LittleEndian(span);
        }

        public long Int64()
        {
            var span = Data.AsSpan(Position);
            Position += 8;
            return BigEndian ? BinaryPrimitives.ReadInt64BigEndian(span) : BinaryPrimitives.ReadInt64LittleEndian(span);
        }

        public byte[] Bytes(int count)
        {
            var result = Data.AsSpan(Position, count).ToArray();
            Position += count;
            return result;
        }

        public string Text()
        {
            var length = Data.AsSpan(Position).IndexOf((byte)0);
            var result = Encoding.UTF8.GetString(Data, Position, length);
            Position += length + 1;
            return result;
        }

        public void Align(int size) => Position = (Position + size - 1) / size * size;
    }

    /// <summary>Unity's built-in names, which type trees refer to by their offset in this list.</summary>
    private static readonly Dictionary<int, string> CommonTexts = BuildCommonTexts();

    private static Dictionary<int, string> BuildCommonTexts()
    {
        const string names = "AABB|AnimationClip|AnimationCurve|AnimationState|Array|Base|BitField|bitset|bool|char|ColorRGBA|Component|data|deque|double|dynamic_array|FastPropertyName|first|float|Font|GameObject|Generic Mono|GradientNEW|GUID|GUIStyle|int|list|long long|map|Matrix4x4f|MdFour|MonoBehaviour|MonoScript|m_ByteSize|m_Curve|m_EditorClassIdentifier|m_EditorHideFlags|m_Enabled|m_ExtensionPtr|m_GameObject|m_Index|m_IsArray|m_IsStatic|m_MetaFlag|m_Name|m_ObjectHideFlags|m_PrefabInternal|m_PrefabParentObject|m_Script|m_StaticEditorFlags|m_Type|m_Version|Object|pair|PPtr<Component>|PPtr<GameObject>|PPtr<Material>|PPtr<MonoBehaviour>|PPtr<MonoScript>|PPtr<Object>|PPtr<Prefab>|PPtr<Sprite>|PPtr<TextAsset>|PPtr<Texture>|PPtr<Texture2D>|PPtr<Transform>|Prefab|Quaternionf|Rectf|RectInt|RectOffset|second|set|short|size|SInt16|SInt32|SInt64|SInt8|staticvector|string|TextAsset|TextMesh|Texture|Texture2D|Transform|TypelessData|UInt16|UInt32|UInt64|UInt8|unsigned int|unsigned long long|unsigned short|vector|Vector2f|Vector3f|Vector4f|m_ScriptingClassIdentifier|Gradient|Type*|int2_storage|int3_storage|BoundsInt|m_CorrespondingSourceObject|m_PrefabInstance|m_PrefabAsset|FileSize|Hash128|RenderingLayerMask";
        var result = new Dictionary<int, string>();
        var offset = 0;
        foreach (var name in names.Split('|'))
        {
            result[offset] = name;
            offset += name.Length + 1;
        }

        return result;
    }
}
