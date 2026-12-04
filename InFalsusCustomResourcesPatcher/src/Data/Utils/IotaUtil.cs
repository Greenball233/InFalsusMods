using ifapp.Game.Data;
using InFalsusCustomResourcesPatcher.Data.Traits;

namespace InFalsusCustomResourcesPatcher.Data.Utils;

public static class IotaUtil
{
    public const int MaxBaseIotaId = 0xFFFFF;
    public const ushort MaxPotency = 0x3FF;
    public const int MaxTraitCount = 0x3;

    /// <summary>
    /// 构造一条 Iota。
    /// traits 的长度就是特质数量：0 / 1 / 2 / 3。
    /// </summary>
    public static IotaInstance Make(
        int baseId,
        ushort potency,
        ushort count,
        params short[] traits)
    {
        traits ??= Array.Empty<short>();
        traits = traits.Where(s => TraitIdRegistry.TryGetAny(s, out _)).ToArray();

        if (traits.Length > MaxTraitCount)
            throw new ArgumentOutOfRangeException(nameof(traits), "At most 3 traits are supported.");
        if (baseId > MaxBaseIotaId)
            throw new ArgumentOutOfRangeException(nameof(baseId), "Base Iota id must be 0..63.");
        if (potency > MaxPotency)
            throw new ArgumentOutOfRangeException(nameof(potency), "Potency must be 0..1023.");

        // BaseIotaIdPotency:
        // bits 0..1   = 3 - traitCount
        // bits 2..11  = potency
        // bits 12..31 = baseIotaId
        int packed = (baseId << 12) |
                     ((potency & MaxPotency) << 2) |
                     ((MaxTraitCount - traits.Length) & MaxTraitCount);

        return new IotaInstance
        {
            BaseIotaIdPotency = packed,
            TraitId1 = traits.Length > 0 ? traits[0] : (short)0,
            TraitId2 = traits.Length > 1 ? traits[1] : (short)0,
            TraitId3 = traits.Length > 2 ? traits[2] : (short)0,
            UserData = 0,
            Count = count,
            _Unused = 0,
        };
    }
}
