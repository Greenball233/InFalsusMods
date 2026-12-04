using System.Text;
using UnityEngine;

namespace InFalsusCustomResourcesPatcher.Diagnostics;

/// <summary>
/// 把 Unity Material 的 Shader 属性完整输出为文本，方便确认图标/材质对应关系。
/// </summary>
public static class MaterialDumpUtil
{
    public static string Dump(Material material)
    {
        var sb = new StringBuilder();
        Dump(material, sb);
        return sb.ToString();
    }

    public static void Dump(Material material, StringBuilder sb, string indent = "")
    {
        if (material == null)
        {
            sb.AppendLine(indent + "<null material>");
            return;
        }

        sb.Append(indent).Append("Material: ").AppendLine(material.name);

        Shader shader = material.shader;
        sb.Append(indent).Append("  Shader: ").AppendLine(shader != null ? shader.name : "<null>");
        sb.Append(indent).Append("  RenderQueue: ").AppendLine(material.renderQueue.ToString());
        sb.Append(indent).Append("  PassCount: ").AppendLine(material.passCount.ToString());

        var keywords = material.shaderKeywords;
        if (keywords != null && keywords.Length > 0)
        {
            sb.Append(indent).Append("  Keywords: ");
            for (int i = 0; i < keywords.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(keywords[i]);
            }

            sb.AppendLine();
        }

        if (shader == null)
            return;

        DumpPropertyGroup(sb, material, MaterialPropertyType.Float, indent);
        DumpPropertyGroup(sb, material, MaterialPropertyType.Int, indent);
        DumpPropertyGroup(sb, material, MaterialPropertyType.Vector, indent);
        DumpPropertyGroup(sb, material, MaterialPropertyType.Matrix, indent);
        DumpPropertyGroup(sb, material, MaterialPropertyType.Texture, indent);
        DumpPropertyGroup(sb, material, MaterialPropertyType.ConstantBuffer, indent);
        DumpPropertyGroup(sb, material, MaterialPropertyType.ComputeBuffer, indent);
    }

    private static void DumpPropertyGroup(
        StringBuilder sb,
        Material material,
        MaterialPropertyType type,
        string indent)
    {
        var names = material.GetPropertyNames(type);
        if (names == null || names.Length == 0)
            return;

        sb.Append(indent).Append("  (").Append(type).Append(") ").AppendLine(names.Length.ToString());

        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            sb.Append(indent)
                .Append("    ")
                .Append(name)
                .Append(" = ");

            switch (type)
            {
                case MaterialPropertyType.Float:
                {
                    if (!material.HasFloat(name))
                    {
                        sb.Append("<missing float>");
                        break;
                    }

                    sb.Append(material.GetFloat(name).ToString("F6"));
                    break;
                }
                case MaterialPropertyType.Int:
                {
                    if (!material.HasInt(name))
                    {
                        sb.Append("<missing int>");
                        break;
                    }

                    sb.Append(material.GetInt(name));
                    break;
                }
                case MaterialPropertyType.Vector:
                {
                    if (material.HasColor(name))
                    {
                        Color value = material.GetColor(name);
                        sb.Append("Color(")
                            .Append(value.r.ToString("F4")).Append(", ")
                            .Append(value.g.ToString("F4")).Append(", ")
                            .Append(value.b.ToString("F4")).Append(", ")
                            .Append(value.a.ToString("F4")).Append(')');
                    }
                    else if (material.HasVector(name))
                    {
                        Vector4 value = material.GetVector(name);
                        sb.Append("Vector(")
                            .Append(value.x.ToString("F4")).Append(", ")
                            .Append(value.y.ToString("F4")).Append(", ")
                            .Append(value.z.ToString("F4")).Append(", ")
                            .Append(value.w.ToString("F4")).Append(')');
                    }
                    else
                    {
                        sb.Append("<missing vector>");
                    }

                    break;
                }
                case MaterialPropertyType.Matrix:
                {
                    if (!material.HasMatrix(name))
                    {
                        sb.Append("<missing matrix>");
                        break;
                    }

                    Matrix4x4 value = material.GetMatrix(name);
                    sb.Append('[')
                        .Append(value.m00.ToString("F4")).Append(", ")
                        .Append(value.m01.ToString("F4")).Append(", ")
                        .Append(value.m02.ToString("F4")).Append(", ")
                        .Append(value.m03.ToString("F4")).Append("; ")
                        .Append(value.m10.ToString("F4")).Append(", ")
                        .Append(value.m11.ToString("F4")).Append(", ")
                        .Append(value.m12.ToString("F4")).Append(", ")
                        .Append(value.m13.ToString("F4")).Append("; ")
                        .Append(value.m20.ToString("F4")).Append(", ")
                        .Append(value.m21.ToString("F4")).Append(", ")
                        .Append(value.m22.ToString("F4")).Append(", ")
                        .Append(value.m23.ToString("F4")).Append("; ")
                        .Append(value.m30.ToString("F4")).Append(", ")
                        .Append(value.m31.ToString("F4")).Append(", ")
                        .Append(value.m32.ToString("F4")).Append(", ")
                        .Append(value.m33.ToString("F4")).Append(']');
                    break;
                }
                case MaterialPropertyType.Texture:
                {
                    if (!material.HasTexture(name))
                    {
                        sb.Append("<missing texture>");
                        break;
                    }

                    Texture texture = material.GetTexture(name);
                    if (texture == null)
                    {
                        sb.Append("<null>");
                    }
                    else
                    {
                        Vector2 scale = material.GetTextureScale(name);
                        Vector2 offset = material.GetTextureOffset(name);
                        sb.Append(texture.name)
                            .Append("  scale=(")
                            .Append(scale.x.ToString("F4")).Append(", ")
                            .Append(scale.y.ToString("F4")).Append(")")
                            .Append(" offset=(")
                            .Append(offset.x.ToString("F4")).Append(", ")
                            .Append(offset.y.ToString("F4")).Append(")");
                    }

                    break;
                }
                default:
                {
                    sb.Append("<unsupported>");
                    break;
                }
            }

            sb.AppendLine();
        }
    }

    public static void DumpToLog(Material material)
    {
        Plugin.Instance?.Log.LogInfo(Dump(material));
    }

    /// <summary>
    /// 导出当前已加载的所有 Material。nameContains 为空时导出全部。
    /// </summary>
    public static int DumpLoadedMaterialsToFile(string filePath, string nameContains = null)
    {
        var materials = Resources.FindObjectsOfTypeAll<Material>();
        int count = 0;

        string directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using var writer = new StreamWriter(filePath, false, new UTF8Encoding(false));
        foreach (Material material in materials)
        {
            if (material == null)
                continue;

            if (!string.IsNullOrEmpty(nameContains) &&
                (material.name == null ||
                 material.name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0))
                continue;

            writer.Write(Dump(material));
            writer.WriteLine();
            count++;
        }

        Plugin.Instance?.Log.LogInfo($"Material dump: {count} 个 -> {filePath}");
        return count;
    }
}
