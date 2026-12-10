using UnityEngine;
using Object = UnityEngine.Object;

namespace InFalsusCustomResourcesPatcher.Common;

/// <summary>
/// 复制材质并替换主贴图的工具。
///
/// 角色立绘 / 卡牌头像的原材质都是共享资源，不能直接改。
/// 这里统一“复制原材质 -> 换 _MainTex”，保证只影响我们生成的副本。
/// </summary>
public static class MaterialTextureUtil
{
    private const string DefaultShaderName = "Unlit/StenciledUnlitSpriteVertexColorMaskable";

    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

    public static Material CloneWithTexture(
        Material source,
        Texture2D texture,
        string name)
    {
        if (texture == null)
            return null;

        Material material;
        if (source != null)
        {
            material = Object.Instantiate(source);
        }
        else
        {
            Shader shader = Shader.Find(DefaultShaderName);
            if (shader == null)
            {
                Plugin.Instance?.Log.LogError($"找不到 Shader: {DefaultShaderName}");
                return null;
            }

            material = new Material(shader);
        }

        material.name = name;
        SetMainTexture(material, texture);
        return material;
    }

    /// <summary>
    /// 用指定 Shader 创建新材质并设置主贴图。
    /// TraitIcon 这类“不是复制现有材质，而是按固定 Shader 新建”的场景使用。
    /// </summary>
    public static Material CreateWithTexture(
        Shader shader,
        Texture texture,
        string name,
        int renderQueue = -1)
    {
        if (shader == null || texture == null)
            return null;

        var material = new Material(shader)
        {
            name = name
        };

        if (renderQueue >= 0)
            material.renderQueue = renderQueue;

        SetMainTexture(material, texture);
        return material;
    }

    private static void SetMainTexture(Material material, Texture texture)
    {
        if (material.HasProperty(MainTexId))
        {
            material.SetTexture(MainTexId, texture);
            // 自定义图是完整图片，不复用原图集的 tiling / offset。
            material.SetTextureScale(MainTexId, Vector2.one);
            material.SetTextureOffset(MainTexId, Vector2.zero);
        }
        else if (material.HasProperty(BaseMapId))
        {
            material.SetTexture(BaseMapId, texture);
            material.SetTextureScale(BaseMapId, Vector2.one);
            material.SetTextureOffset(BaseMapId, Vector2.zero);
        }
        else
        {
            material.SetTexture(MainTexId, texture);
        }
    }

    public static Texture GetMainTexture(Material material)
    {
        if (material == null)
            return null;

        if (material.HasProperty(MainTexId))
            return material.GetTexture(MainTexId);

        if (material.HasProperty(BaseMapId))
            return material.GetTexture(BaseMapId);

        return null;
    }
}
