using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace InFalsusCustomResourcesPatcher.Common;

public static class TextureScaler
{
    public static Texture2D ScaleTo(this Texture2D source, int targetWidth, int targetHeight, TextureFormat? newFormat = null)
    {
        if (!source) return source;
        if (source.width == targetWidth && source.height == targetHeight) return CopyTexture(source);
        RenderTexture rt = null;
        RenderTexture orig = RenderTexture.active;

        try
        {
            var gf = GraphicsFormatUtility.GetGraphicsFormat(source.format, false);
            var rtFmt = GraphicsFormatUtility.GetRenderTextureFormat(gf);
            if (rtFmt == RenderTextureFormat.Default ||
                !SystemInfo.SupportsRenderTextureFormat(rtFmt))
                rtFmt = RenderTextureFormat.ARGB32;

            rt = RenderTexture.GetTemporary(targetWidth, targetHeight, 0, rtFmt, RenderTextureReadWrite.Default);
            RenderTexture.active = rt;

            Graphics.Blit(source, rt);

            var baseFmt = newFormat ?? source.format;
            var outFmt = IsCompressed(baseFmt) ? TextureFormat.RGBA32 : baseFmt;
            Texture2D result = new Texture2D(targetWidth, targetHeight, outFmt, false);
            // 这里从RenderTexture.active里读
            result.ReadPixels(new Rect(0, 0, targetWidth, targetHeight), 0, 0);
            result.Apply(false, !source.isReadable);

            return result;
        }
        catch (Exception e)
        {
            Plugin.Instance.Log.LogError(e);
        }
        finally
        {
            RenderTexture.active = orig;
            if (rt) RenderTexture.ReleaseTemporary(rt);
        }

        return source;
    }

    private static Texture2D CopyTexture(Texture2D source)
    {
        if (!source) return source;
        Texture2D copy = new Texture2D(source.width, source.height, source.format, source.mipmapCount > 1);
        Graphics.CopyTexture(source, copy);
        copy.filterMode = source.filterMode;
        copy.wrapMode = source.wrapMode;
        copy.anisoLevel = source.anisoLevel;
        return copy;
    }

    private static bool IsCompressed(TextureFormat f)
    {
        switch (f)
        {
            case TextureFormat.DXT1:
            case TextureFormat.DXT5:
            case TextureFormat.ETC_RGB4:
            case TextureFormat.ETC2_RGBA8:
            case TextureFormat.ASTC_4x4:
            case TextureFormat.ASTC_6x6:
            case TextureFormat.PVRTC_RGB4:
            case TextureFormat.PVRTC_RGBA4:
            case TextureFormat.BC7:
                return true;
            default:
                return false;
        }
    }
}