using BepInEx;
using BepInEx.Unity.IL2CPP;
using ifapp.Game.Data;
using InFalsusCustomResourcesPatcher.Data.Traits;
using InFalsusCustomResourcesPatcher.Listeners;
using InFalsusCustomResourcesPatcher.Listeners.Logic;
using InFalsusCustomResourcesPatcher.Scenes;
using InFalsusIotaHacker.Config;
using Object = UnityEngine.Object;

namespace InFalsusIotaHacker;

/// <summary>
/// 只负责根据配置修改玩家存档。自定义资源、Trait、监听器等基础设施
/// 由 <see cref="InFalsusCustomResourcesPatcher.Plugin"/> 提供。
/// </summary>
[BepInPlugin("com.greenball233.iotahacker", "Iota Hacker", "0.1.0")]
[BepInDependency("com.greenball233.customresourcespatcher")]
public class Plugin : BasePlugin
{
    public static Plugin Instance { get; private set; }

    public override void Load()
    {
        Instance = this;
        BepInPlugin bepInPlugin = MetadataHelper.GetMetadata(this);
        Log.LogInfo("已加载: v" + bepInPlugin.Version);
        Configuration.Init(Config);
        CommandRegister.Init();
        BaseListener.Listen<AfterSaveAndAssetListener>(SaveModifier.InitTargetIotaInventory);
        BaseListener.Listen<AfterSaveAndAssetListener>(SaveModifier.TryAddCard);
        SceneTransitionWatcher.Transitioning += scene =>
        {
            if (scene.To != SceneTransition.HubScene) return;
            // InFalsusCustomResourcesPatcher 会先刷新自定义 Trait，
            // 这里只根据刷新结果重新生成存档内容。
            if (CustomTraitUtil.LastRefreshSucceeded)
            {
                SaveModifier.InitTargetIotaInventory();
            }
            else
            {
                Instance.Log.LogError("自定义 Trait 未按预期完成初始化，本模组不加载。");
                return;
            }
            if (Configuration.OverrideIotaInventoryConfig.Value)
            {
                SaveModifier.OverrideSave();
            }
        };
    }
}
