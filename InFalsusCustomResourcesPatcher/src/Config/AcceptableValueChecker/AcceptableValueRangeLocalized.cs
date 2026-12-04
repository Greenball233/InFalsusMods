using BepInEx.Configuration;

namespace InFalsusCustomResourcesPatcher.Config.AcceptableValueChecker;

public class AcceptableValueRangeLocalized<T> : AcceptableValueRange<T> where T : IComparable
{
    public AcceptableValueRangeLocalized(T minValue, T maxValue) : base(minValue, maxValue)
    {
    }

    public override string ToDescriptionString()
    {
        return $"# 允许的值范围: From {MinValue} to {MaxValue}";
    }
}