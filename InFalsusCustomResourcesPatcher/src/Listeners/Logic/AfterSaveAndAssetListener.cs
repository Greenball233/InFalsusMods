using InFalsusCustomResourcesPatcher.Listeners;

namespace InFalsusCustomResourcesPatcher.Listeners.Logic;

public class AfterSaveAndAssetListener : AndListener
{
    protected override void RegisterSources(Action onSourceActivated)
    {
        AddSource<AssetLoadListener>(onSourceActivated);
        AddSource<SaveDataLoadListener>(onSourceActivated);
    }
}