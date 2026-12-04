namespace InFalsusCustomResourcesPatcher.Listeners.Logic;

/// <summary>
/// 所有依赖都已激活时，自身才激活。
/// </summary>
public abstract class AndListener : LogicListener
{
    protected override bool IsSatisfied(int activatedCount, int sourceCount)
        => sourceCount > 0 && activatedCount == sourceCount;
}