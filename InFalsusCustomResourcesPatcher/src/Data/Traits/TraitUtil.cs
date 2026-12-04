using System.Runtime.CompilerServices;
using _K;
using ifapp.Game.Data;
using ifapp.Game.Data.Crafting;
using InFalsusCustomResourcesPatcher.Data.Utils;
using Str;

namespace InFalsusCustomResourcesPatcher.Data.Traits;

/// <summary>
/// TraitSpecification / TraitSpecificationEffect 的制作与对外装配。
///
/// Id 分配、原版上界校验、GameData 注入和存档重映射统一由
/// <see cref="TraitIdRegistry"/> 负责。
/// </summary>
public static class TraitUtil
{
    public static TraitSpecification MakeTrait(
        short id,
        short iconTraitId,
        params TraitSpecificationEffect[] effects)
        => MakeTrait(id, iconTraitId, null, effects);

    /// <summary>
    /// 用原版数字 TraitId 构造 Trait。id 与 iconTraitId 都必须是原版 Trait；
    /// 自定义 Trait 请使用字符串 Id 的 API。
    /// </summary>
    public static TraitSpecification MakeTrait(
        short id,
        short iconTraitId,
        string customTraitIcon = "",
        params TraitSpecificationEffect[] effects)
    {
        TraitIdRegistry.EnsureVanillaTraitIdOrThrow(id, nameof(MakeTrait));
        TraitIdRegistry.EnsureVanillaTraitIdOrThrow(iconTraitId, nameof(MakeTrait));
        if (!TraitIdRegistry.TryGetAny(iconTraitId, out TraitSpecification origTrait))
            throw new ArgumentException("不合法的原版Trait Id: " + iconTraitId);
        if (effects.Length > 3)
            throw new ArgumentException("Effect太多");

        _uH icon = origTrait.Icon;
        if (!string.IsNullOrWhiteSpace(customTraitIcon))
        {
            int numericId = TraitIconUtil.GetOrAssignTraitIconId(customTraitIcon);
            if (numericId >= 0 && numericId <= byte.MaxValue)
            {
                icon = (_uH)(byte)numericId;
            }
            else
            {
                Plugin.Instance?.Log.LogWarning(
                    $"TraitIcon Id \"{customTraitIcon}\" 没有可用的数字 Id，回退到 {origTrait.Icon}");
            }
        }

        return MakeTraitInternal(id, icon, origTrait.Tier, effects);
    }

    /// <summary>
    /// 用原版数字图标与 Tier 构造原版 Trait。icon 必须是原版 _uH 枚举；
    /// 自定义图标请使用字符串 Id 的方法。
    /// </summary>
    public static TraitSpecification MakeTrait(
        short id,
        _uH icon,
        byte tier,
        params TraitSpecificationEffect[] effects)
    {
        TraitIdRegistry.EnsureVanillaTraitIdOrThrow(id, nameof(MakeTrait));
        EnsureVanillaTraitIconOrThrow(icon, nameof(MakeTrait));
        return MakeTraitInternal(id, icon, tier, effects);
    }

    /// <summary>
    /// 用字符串 Id 构造自定义 Trait，并引用字符串 Id 的自定义 TraitIcon。
    /// 这里只负责装配；写入/刷新请交给 <see cref="TraitIdRegistry"/>。
    /// </summary>
    public static TraitSpecification MakeCustomTrait(
        string customTraitId,
        string customTraitIconId,
        byte tier,
        params TraitSpecificationEffect[] effects)
    {
        short id = TraitIdRegistry.GetCustomTraitId(customTraitId);
        int numericIcon = TraitIconUtil.GetOrAssignCustomTraitIconId(customTraitIconId);
        if (numericIcon < 0 || numericIcon > byte.MaxValue)
            throw new ArgumentException($"TraitIcon \"{customTraitIconId}\" 没有可用的自定义数字 Id");

        return MakeTraitInternal(id, (_uH)(byte)numericIcon, tier, effects);
    }

    /// <summary>用字符串 Id 构造自定义 Trait，并使用原版数字图标。</summary>
    public static TraitSpecification MakeCustomTrait(
        string customTraitId,
        _uH vanillaIcon,
        byte tier,
        params TraitSpecificationEffect[] effects)
    {
        short id = TraitIdRegistry.GetCustomTraitId(customTraitId);
        EnsureVanillaTraitIconOrThrow(vanillaIcon, nameof(MakeCustomTrait));
        return MakeTraitInternal(id, vanillaIcon, tier, effects);
    }

    /// <summary>插件内部使用：不校验 id/icon 是否为原版，供 TraitIdRegistry 注入自定义 Trait。</summary>
    internal static TraitSpecification MakeTraitInternal(
        short id,
        _uH icon,
        byte tier,
        params TraitSpecificationEffect[] effects)
    {
        if (id <= 0)
            throw new ArgumentException("不合法的Trait Id: " + id);
        if (effects.Length > 3)
            throw new ArgumentException("Effect太多");

        return new TraitSpecification
        {
            Effect0 = effects.Length > 0 ? effects[0] : default,
            Effect1 = effects.Length > 1 ? effects[1] : default,
            Effect2 = effects.Length > 2 ? effects[2] : default,
            Id = new TraitId(id),
            EffectCount = (byte)effects.Length,
            Icon = icon,
            Tier = tier
        };
    }

    public static TraitSpecificationEffect MakeEffect(
        ushort id,
        TraitActivationCondition condition,
        long param = 0)
    {
        return new TraitSpecificationEffect
        {
            TraitEffect = id,
            TraitActivationCondition = condition,
            Parameter0 = param
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long FromHexColor(HexColor color) => (long)color;

    /// <summary>返回该 TraitSpecification 的全部有效 effect（0..EffectCount-1）。</summary>
    public static TraitSpecificationEffect[] GetAllEffects(this TraitSpecification spec)
    {
        int count = spec.EffectCount;
        if (count <= 0 || count > 3)
            return Array.Empty<TraitSpecificationEffect>();

        var result = new TraitSpecificationEffect[count];
        for (int i = 0; i < count; i++)
        {
            result[i] = i switch
            {
                0 => spec.Effect0,
                1 => spec.Effect1,
                _ => spec.Effect2,
            };
        }

        return result;
    }

    /// <summary>按数字 Id 设置原版 Trait 文本。自定义 Trait 请使用字符串 Id 的方法。</summary>
    public static bool SetTraitTranslation(short traitId, string name, string description)
    {
        if (TraitIdRegistry.RejectNonVanillaTraitId(traitId, nameof(SetTraitTranslation)))
            return false;

        return SetTraitTranslationInternal(
            traitId, DynamicStringMappingHelper.CreateLocalizedTextInstance(name), DynamicStringMappingHelper.CreateLocalizedTextInstance(description));
    }

    /// <summary>按数字 Id 设置原版 Trait 文本。自定义 Trait 请使用字符串 Id 的方法。</summary>
    public static bool SetTraitTranslation(
        short traitId,
        DynamicStringMapping.TextMappingValues name,
        DynamicStringMapping.TextMappingValues description)
    {
        if (TraitIdRegistry.RejectNonVanillaTraitId(traitId, nameof(SetTraitTranslation)))
            return false;

        return SetTraitTranslationInternal(traitId, name, description);
    }

    /// <summary>插件内部使用：同时支持原版与自定义 Trait 的数字 Id。</summary>
    internal static bool SetTraitTranslationInternal(
        short traitId,
        DynamicStringMapping.TextMappingValues name,
        DynamicStringMapping.TextMappingValues description)
    {
        TraitId id = new TraitId(traitId);
        if (id.IsInvalid)
            return false;

        DynamicStringMapping dynamicStringMapping = ResourcesUtil.DynamicStringMapping;
        if (dynamicStringMapping == null)
            return false;

        string idStr = $"custom-{traitId}";
        DynamicStringMapping.TextMappingValues nameIns =
            name ?? DynamicStringMappingHelper.CreateLocalizedTextInstance();
        dynamicStringMapping.traitNameTypeMapping.AddOrSet(id, idStr, nameIns);

        DynamicStringMapping.TextMappingValues descIns =
            description ?? DynamicStringMappingHelper.CreateLocalizedTextInstance();
        dynamicStringMapping.traitDescriptionTypeMapping.AddOrSet(id, idStr, descIns);

        try
        {
            string checkName = dynamicStringMapping
                .Get(DynamicStringTypeFlags.TraitName, Str.Strings.GetCurrentLocalization(), id)
                .CreateString();
            string checkDescription = dynamicStringMapping
                .Get(DynamicStringTypeFlags.TraitDescription, Str.Strings.GetCurrentLocalization(), id)
                .CreateString();
            if (string.IsNullOrEmpty(checkName) || string.IsNullOrEmpty(checkDescription))
            {
                Plugin.Instance?.Log.LogWarning(
                    $"Trait {traitId} 文本写入后仍为空: name=[{checkName}], description=[{checkDescription}]");
            }
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning($"Trait {traitId} 文本校验失败: {e.Message}");
        }

        return true;
    }

    /// <summary>按字符串 Id 设置自定义 Trait 文本。</summary>
    public static bool SetCustomTraitTranslation(string customTraitId, string name, string description)
    {
        if (!TraitIdRegistry.TryGetCustomTraitId(customTraitId, out short traitId))
        {
            Plugin.Instance?.Log.LogError($"找不到自定义 Trait \"{customTraitId}\"");
            return false;
        }

        return SetTraitTranslationInternal(
            traitId, DynamicStringMappingHelper.CreateLocalizedTextInstance(name), DynamicStringMappingHelper.CreateLocalizedTextInstance(description));
    }

    /// <summary>按字符串 Id 设置自定义 Trait 文本。</summary>
    public static bool SetCustomTraitTranslation(
        string customTraitId,
        DynamicStringMapping.TextMappingValues name,
        DynamicStringMapping.TextMappingValues description)
    {
        if (!TraitIdRegistry.TryGetCustomTraitId(customTraitId, out short traitId))
        {
            Plugin.Instance?.Log.LogError($"找不到自定义 Trait \"{customTraitId}\"");
            return false;
        }

        return SetTraitTranslationInternal(traitId, name, description);
    }

    /// <summary>
    /// 对自定义 Trait 的 Effect/Activation/Parameter 做进一步语义校验。
    /// 反序列化阶段只保证 Effect >= 0；这里再处理已知 Effect 的搭配和数值要求。
    /// 未知 Effect 会按游戏未来可能追加的情况放行。
    /// </summary>
    public static void ValidateEffect(
        string traitId,
        ushort effectId,
        TraitActivationCondition condition,
        long parameter)
    {
        string effectName = TraitEffectNameMap.GetName(effectId);

        bool continuous = effectId is
            TraitEffectId.PowerIncrease or
            TraitEffectId.FortitudeIncrease or
            TraitEffectId.FortitudeDecrease or
            TraitEffectId.ColorIsolation or
            TraitEffectId.CriticalDamageOverride or
            TraitEffectId.PowerDecreaseOther or
            TraitEffectId.FortitudeDecreaseOther;

        bool trigger = effectId is
            TraitEffectId.DoDamage or
            TraitEffectId.DoHeal;

        if (continuous && !IsContinuousCondition(condition))
        {
            throw new ArgumentException(
                $"自定义 Trait \"{traitId}\" 的 Effect {effectName}({effectId}) 只能搭配 " +
                $"WhileSelfActive / WhileSelfNotActive / WhileInThisCardRange / " +
                $"WhileNotInThisCardRange，当前为 {condition}");
        }

        if (trigger && !IsTriggerCondition(condition))
        {
            throw new ArgumentException(
                $"自定义 Trait \"{traitId}\" 的 Effect {effectName}({effectId}) 只能搭配 " +
                $"WhenActivates / WhenDeactivates / WhenEnteringThisCardRange / " +
                $"WhenExitingThisCardRange / WhenCardInRangeActivates / " +
                $"WhenCardInRangeDeactivates，当前为 {condition}");
        }

        bool requiresPositiveParameter = effectId is
            TraitEffectId.PowerIncrease or
            TraitEffectId.FortitudeIncrease or
            TraitEffectId.FortitudeDecrease or
            TraitEffectId.PowerDecreaseOther or
            TraitEffectId.FortitudeDecreaseOther or
            TraitEffectId.DoDamage or
            TraitEffectId.DoHeal;

        if (requiresPositiveParameter && parameter <= 0)
        {
            throw new ArgumentException(
                $"自定义 Trait \"{traitId}\" 的 Effect {effectName}({effectId}) 的 Parameter 必须为正数，当前为 {parameter}");
        }
    }

    private static bool IsContinuousCondition(TraitActivationCondition condition)
        => condition is
            TraitActivationCondition.WhileSelfActive or
            TraitActivationCondition.WhileSelfNotActive or
            TraitActivationCondition.WhileInThisCardRange or
            TraitActivationCondition.WhileNotInThisCardRange;

    private static bool IsTriggerCondition(TraitActivationCondition condition)
        => condition is
            TraitActivationCondition.WhenActivates or
            TraitActivationCondition.WhenDeactivates or
            TraitActivationCondition.WhenEnteringThisCardRange or
            TraitActivationCondition.WhenExitingThisCardRange or
            TraitActivationCondition.WhenCardInRangeActivates or
            TraitActivationCondition.WhenCardInRangeDeactivates;

    private static bool IsVanillaTraitIcon(_uH icon)
        => Enum.IsDefined(typeof(_uH), (byte)icon);

    private static void EnsureVanillaTraitIconOrThrow(_uH icon, string method)
    {
        if (IsVanillaTraitIcon(icon))
            return;

        throw new ArgumentException(
            $"{method}: TraitIcon Id {(byte)icon} 不是原版 TraitIcon。自定义图标请使用字符串 Id 的 API。");
    }
}

/// <summary>
/// TraitSpecificationEffect.TraitEffect 的 ushort 常量。
/// 数值来自 GameData.json 全量 trait 数据，并对照 _K._VH / _K._xH。
/// </summary>
public static class TraitEffectId
{
    public const ushort None = (ushort)_VH._Xfb;

    // ---------- _K._VH：常规数值效果 ----------

    /// <summary>Power 百分比加成。param=66 表示 power * (1 + 66%)，与其他的同类Effect加算。</summary>
    public const ushort PowerIncrease = (ushort)_VH._yfb;

    /// <summary>Fortitude 百分比加成。param=66 表示 fortitude * (1 + 66%)，与其他的同类Effect加算。</summary>
    public const ushort FortitudeIncrease = (ushort)_VH._Yfb;

    /// <summary>Fortitude 分母增加。param=100 表示 fortitude / (1 + 100%)，与其他的同类Effect在分母加算。</summary>
    public const ushort FortitudeDecrease = (ushort)_VH._zfb;

    /// <summary>色彩隔离。param=（Red=1, Yellow=2, Green=3, Blue=4, Purple=5）表示如果当前阶段所用卡牌不为param对应的颜色，则阶段内所有攻击无效。</summary>
    public const ushort ColorIsolation = (ushort)_VH._Zfb;

    /// <summary>暴击伤害修改。param=2000 表示 2000/100 = 20.0 = 5.0 * (1 + 300%)，其中5表示基础暴击伤害。</summary>
    public const ushort CriticalDamageOverride = (ushort)_VH._aFb;

    // 以下是作用于敌方的effect

    /// <summary>敌方 Power 分母增加，常用于压迫/眩惑类 debuff。param=100 表示 power / (1 + 100%)，与其他的同类Effect加算。</summary>
    public const ushort PowerDecreaseOther = (ushort)_VH._AFb;

    /// <summary>敌方 Fortitude 分母增加，常用于削弱/祸乱类 debuff。param=100 表示 fortitude / (1 + 100%)，与其他的同类Effect加算。</summary>
    public const ushort FortitudeDecreaseOther = (ushort)_VH._bFb;

    // ---------- _K._xH：伤害 / 回复 ----------

    /// <summary>伤害效果。param 是伤害数值，param=2200 表示自身攻击力的 22.00%。</summary>
    // _xH._EFb 是 _eFb(8096) 的别名，不要误当成 DoHeal。
    public const ushort DoDamage = (ushort)_xH._eFb;

    /// <summary>回复效果。param 是回复数值，param=1300 表示自身最大HP的 13.00%。</summary>
    public const ushort DoHeal = (ushort)_xH._fFb;
}