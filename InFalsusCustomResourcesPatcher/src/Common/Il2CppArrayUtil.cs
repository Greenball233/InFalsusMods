using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace InFalsusCustomResourcesPatcher.Common;

/// <summary>
/// IL2CPP 数组的复制/扩容工具。
///
/// 游戏资源里的数组大多是 <see cref="Il2CppReferenceArray{T}"/> / <see cref="Il2CppStructArray{T}"/>，
/// 直接改原资源会污染游戏本体。这里统一提供“复制成托管侧新数组”的操作，
/// 供 TraitIconUtil、角色替换等需要深拷贝数组的补丁复用。
/// </summary>
public static class Il2CppArrayUtil
{
    public static Il2CppReferenceArray<T> Clone<T>(Il2CppReferenceArray<T> source)
        where T : Il2CppObjectBase
    {
        if (source == null)
            return null;

        var copy = new Il2CppReferenceArray<T>(source.Length);
        for (int i = 0; i < source.Length; i++)
            copy[i] = source[i];

        return copy;
    }

    /// <summary>
    /// 复制到至少 <paramref name="newLength"/> 长度。
    /// 原数组已经足够长时直接返回原数组，避免无意义的分配。
    /// </summary>
    public static Il2CppReferenceArray<T> Expand<T>(
        Il2CppReferenceArray<T> source,
        int newLength)
        where T : Il2CppObjectBase
    {
        int oldLength = source?.Length ?? 0;
        if (source != null && oldLength >= newLength)
            return source;

        var result = new Il2CppReferenceArray<T>(newLength);
        for (int i = 0; i < oldLength; i++)
            result[i] = source![i];

        return result;
    }

}
