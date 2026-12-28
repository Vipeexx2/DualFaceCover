#nullable enable annotations
#nullable disable warnings
using System.Collections.Generic;

namespace DualFaceCover.Client.Clipping;

/// <summary>Names Unity leaves out of its files because every engine build knows them. Looked up by position.</summary>
internal static class CommonTexts
{
    private static readonly Dictionary<int, string> ByOffset = Build(
        "AABB|AnimationClip|AnimationCurve|AnimationState|Array|Base|BitField|bitset|" +
        "bool|char|ColorRGBA|Component|data|deque|double|dynamic_array|" +
        "FastPropertyName|first|float|Font|GameObject|Generic Mono|GradientNEW|GUID|" +
        "GUIStyle|int|list|long long|map|Matrix4x4f|MdFour|MonoBehaviour|" +
        "MonoScript|m_ByteSize|m_Curve|m_EditorClassIdentifier|m_EditorHideFlags|m_Enabled|m_ExtensionPtr|m_GameObject|" +
        "m_Index|m_IsArray|m_IsStatic|m_MetaFlag|m_Name|m_ObjectHideFlags|m_PrefabInternal|m_PrefabParentObject|" +
        "m_Script|m_StaticEditorFlags|m_Type|m_Version|Object|pair|PPtr<Component>|PPtr<GameObject>|" +
        "PPtr<Material>|PPtr<MonoBehaviour>|PPtr<MonoScript>|PPtr<Object>|PPtr<Prefab>|PPtr<Sprite>|PPtr<TextAsset>|PPtr<Texture>|" +
        "PPtr<Texture2D>|PPtr<Transform>|Prefab|Quaternionf|Rectf|RectInt|RectOffset|second|" +
        "set|short|size|SInt16|SInt32|SInt64|SInt8|staticvector|" +
        "string|TextAsset|TextMesh|Texture|Texture2D|Transform|TypelessData|UInt16|" +
        "UInt32|UInt64|UInt8|unsigned int|unsigned long long|unsigned short|vector|Vector2f|" +
        "Vector3f|Vector4f|m_ScriptingClassIdentifier|Gradient|Type*|int2_storage|int3_storage|BoundsInt|" +
        "m_CorrespondingSourceObject|m_PrefabInstance|m_PrefabAsset|FileSize|Hash128|RenderingLayerMask");

    public static string Get(int offset) => ByOffset.TryGetValue(offset, out var text) ? text : "?";

    private static Dictionary<int, string> Build(string all)
    {
        var result = new Dictionary<int, string>();
        var offset = 0;
        foreach (var text in all.Split('|'))
        {
            result[offset] = text;
            offset += text.Length + 1;
        }

        return result;
    }
}
