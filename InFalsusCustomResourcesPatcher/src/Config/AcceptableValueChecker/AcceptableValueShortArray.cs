namespace InFalsusCustomResourcesPatcher.Config.AcceptableValueChecker;

public class AcceptableValueShortArray : AcceptableValueArray<short>
{
    public AcceptableValueShortArray(Func<short, bool> valueCheck = null) : base((string str, out short v) => short.TryParse(str, out v), valueCheck)
    {
    }
}