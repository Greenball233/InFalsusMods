using _K;

namespace InFalsusCustomResourcesPatcher.Data.Traits;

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