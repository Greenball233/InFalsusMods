namespace InFalsusCustomResourcesPatcher.Listeners.Logic;

/// <summary>
/// 任意一个依赖激活时，自身就激活。
/// </summary>
public abstract class OrListener : LogicListener
{
    protected override bool IsSatisfied(int activatedCount, int sourceCount)
        => activatedCount > 0;
}