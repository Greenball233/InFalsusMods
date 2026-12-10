using UnityEngine;
using Object = UnityEngine.Object;

namespace InFalsusCustomResourcesPatcher.Data.Common;

/// <summary>
/// 全局 ScriptableObject 的副本管理器。
///
/// 设计目标：
/// - 调用方不直接改游戏原始资源；
/// - <see cref="Get"/> 取出一个可修改的副本；如果副本失效，会自动找新的原资源并原地重建；
/// - Get 返回的就是管理器内部持有的 Replacement，调用方直接在它上面改即可，
///   不需要额外的 Set / Put；
/// - Addressables 卸载 bundle 时依赖材质会一起失效，reuseReplacement=true 时
///   <see cref="Get"/> 会把新原资源深拷贝回同一个副本对象，避免旧引用失效。
///
/// 这个类只管理“原资源 -> 副本”的生命周期和兜底。
/// TraitIconUtil 的 pending / applied 图标状态仍然由它自己维护。
/// </summary>
public sealed class GlobalAssetOverride<T> where T : Object
{
    private readonly string _nameSuffix;
    private readonly DeepCopy _copy;
    private readonly Func<T, bool> _isUsable;
    private readonly Func<T> _findOriginal;
    private readonly bool _reuseReplacement;

    private T _original;
    private T _replacement;

    public delegate void DeepCopy(T source, T target);

    public GlobalAssetOverride(
        DeepCopy copy,
        string nameSuffix = null,
        bool reuseReplacement = false,
        Func<T, bool> isUsable = null,
        Func<T> findOriginal = null)
    {
        _nameSuffix = nameSuffix ?? " (Custom)";
        _copy = copy;
        _reuseReplacement = reuseReplacement;
        _isUsable = isUsable;
        _findOriginal = findOriginal;
    }

    public T Original => _original;

    public T Replacement => _replacement;

    public bool HasUsableReplacement => IsUsable(_replacement);

    /// <summary>
    /// 从管理器拿一个可修改的副本。
    ///
    /// - current 是可用副本：直接返回；
    /// - current 是失效副本：找新的原资源，原地重建后返回；
    /// - current 是原资源 / 新原资源：必要时复制后返回；
    /// - current 为空：用已记录的原资源或自动查找的原资源重建。
    /// </summary>
    public T Get(T current)
    {
        if (!IsAlive(current))
            current = FindOriginal();

        if (IsReplacement(current))
        {
            if (IsUsable(current))
                return current;

            T fallback = FindOriginal();
            if (IsAlive(fallback))
            {
                Rebuild(fallback);
                return Replacement;
            }

            return current;
        }

        if (!IsAlive(current))
            return HasUsableReplacement ? Replacement : null;

        if (IsAlive(Replacement) &&
            HasUsableReplacement &&
            SameAsset(current, Original))
        {
            return Replacement;
        }

        Rebuild(current);
        return Replacement;
    }

    /// <summary>
    /// 只记录原资源，不立刻复制。适合“先找到资源，真正需要时再复制”的场景。
    /// </summary>
    public void SetOriginal(T source)
    {
        if (IsAlive(source))
            _original = source;
    }

    /// <summary>
    /// 保证有一个可用副本。等价于 Get(Original)，但不修改调用方当前引用。
    /// </summary>
    public T EnsureReplacement()
    {
        if (HasUsableReplacement)
            return Replacement;

        return Get(IsAlive(Original) ? Original : FindOriginal());
    }

    /// <summary>
    /// 用当前记录的原资源重建副本。
    /// </summary>
    public void Refresh()
    {
        if (!IsAlive(_original))
            _original = FindOriginal();

        if (IsAlive(_original))
            Rebuild(_original);
    }

    public bool IsReplacement(T asset)
        => IsAlive(asset) && IsAlive(_replacement) && SameAsset(asset, _replacement);

    public bool IsOriginal(T asset)
        => IsAlive(asset) && IsAlive(_original) && SameAsset(asset, _original);

    public bool IsUsable(T asset)
        => IsAlive(asset) && (_isUsable == null || _isUsable(asset));

    private void Rebuild(T source)
    {
        T copy = null;
        try
        {
            if (_reuseReplacement && IsAlive(_replacement))
            {
                copy = _replacement;
            }
            else
            {
                copy = Object.Instantiate(source);
                copy.name = source.name + _nameSuffix;
            }

            _copy?.Invoke(source, copy);

            _original = source;
            _replacement = copy;
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError($"重建资源副本失败: {typeof(T).Name}");
            Plugin.Instance?.Log.LogError(e);

            if (IsAlive(copy))
                Object.Destroy(copy);

            _original = source;
            _replacement = null;
        }
    }

    private T FindOriginal()
    {
        if (_findOriginal != null)
        {
            T custom = _findOriginal();
            if (IsAlive(custom) && !IsReplacement(custom))
                return custom;
        }

        foreach (T asset in Resources.FindObjectsOfTypeAll<T>())
        {
            if (IsAlive(asset) && !IsReplacement(asset))
                return asset;
        }

        return null;
    }

    private static bool IsAlive(T value)
    {
        // 同时检查托管引用和 Unity 对象指针，避免 Addressables 卸载后的“假 null”。
        return value != null && (Object)value != null;
    }

    private static bool SameAsset(T a, T b)
    {
        return IsAlive(a) && IsAlive(b) && a.GetInstanceID() == b.GetInstanceID();
    }
}
