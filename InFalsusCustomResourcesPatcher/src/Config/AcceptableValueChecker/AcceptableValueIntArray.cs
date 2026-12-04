namespace InFalsusCustomResourcesPatcher.Config.AcceptableValueChecker;

public class AcceptableValueIntArray : AcceptableValueArray<int>
{
    public AcceptableValueIntArray(Func<int, bool> valueCheck = null) : base((string str, out int v) => int.TryParse(str, out v), valueCheck)
    {
    }
}