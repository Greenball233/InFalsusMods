using InFalsusCustomResourcesPatcher.Listeners;

namespace InFalsusCustomResourcesPatcher.Listeners.Logic;

public sealed class AllListener : AndListener
{
    protected override void RegisterSources(Action onSourceActivated)
    {
        foreach (var t in GetAllAvailableListeners())
        {
            AddSource(t, onSourceActivated);
        }
    }
}