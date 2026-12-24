using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using InFalsusCustomResourcesPatcher.Command;
using InFalsusCustomResourcesPatcher.Compatibility;
using InFalsusCustomResourcesPatcher.Data.Characters;
using InFalsusCustomResourcesPatcher.Data.Encounters;
using InFalsusCustomResourcesPatcher.Data.Traits;
using InFalsusCustomResourcesPatcher.Data.Utils;
using InFalsusCustomResourcesPatcher.Diagnostics;
using InFalsusCustomResourcesPatcher.Listeners;
using InFalsusCustomResourcesPatcher.Listeners.Logic;
using InFalsusCustomResourcesPatcher.Scenes;
using UnityEngine;

namespace InFalsusCustomResourcesPatcher;

[BepInPlugin(PluginGuid, "InFalsus Custom Resources Patcher", "0.1.0")]
[BepInDependency("RedDragon.CustomSong", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("com.greenball233.console")]
public class Plugin : BasePlugin
{
    public const string PluginGuid = "com.greenball233.customresourcespatcher";

    public static Plugin Instance { get; private set; }

    public PluginInfo Info => IL2CPPChainloader.Instance.Plugins[MetadataHelper.GetMetadata(this).GUID];
    public string PluginRoot => Path.GetDirectoryName(Info.Location);

    public override void Load()
    {
        Instance = this;
        BepInPlugin bepInPlugin = MetadataHelper.GetMetadata(this);
        Log.LogInfo("已加载: v" + bepInPlugin.Version);
        CommandRegister.Init();
        Harmony harmony = new Harmony(bepInPlugin.GUID);
        CustomSongDetourBridge.Init(harmony);
        SceneTransitionWatcher.Install(harmony);
        TraitIconUtil.Init(harmony);
        CharacterReplacementCatalog.Init();
        CharacterReplacementUtil.Init(harmony);
        BaseListener.RegisterAllListeners(harmony);
        BaseListener.Listen<AssetLoadListener>(() =>
        {
            EncounterIdRegistry.CaptureVanillaEncounters();
            TraitIdRegistry.CaptureVanillaTraits();
            TraitIconUtil.CaptureVanillaTraitIconCount();
            CharacterReplacementUtil.Refresh();
        });
        // BaseListener.Listen<AssetLoadListener>(CardUtil.LogAllCardBases);
        BaseListener.Listen<AfterSaveAndAssetListener>(() =>
        {
            CharacterReplacementUtil.Refresh();
            if (!CustomTraitUtil.Refresh())
            {
                Log.LogError("无法初始化自定义Trait");
            }

            if (!CustomEncounterUtil.Refresh())
            {
                Log.LogError("无法初始化自定义Encounter");
            }
        });
        BaseListener.Listen<SaveDataLoadListener>(TraitIdRegistry.OnSaveDataLoaded);
        SceneTransitionWatcher.Transitioning += scene =>
        {
            if (scene.To != SceneTransition.HubScene) return;
            // 回到主界面时重新读取 Traits / Encounters 目录；如果数字 Id 有变化，
            // TraitIdRegistry 会先把游戏本体存档里的 TraitId 重映射掉。
            CustomTraitUtil.Refresh();
            CustomEncounterUtil.Refresh();
        };
        // SceneTransitionWatcher.Transitioning += _ => TraitIconAssetsUtil.Dump();
        SceneTransitionWatcher.Transitioning += scene =>
        {
            if (scene.To != SceneTransition.HubScene) return;
            Shader shader = Shader.Find("Unlit/StenciledUnlitSpriteVertexColorMaskable");
            if (shader == null) return;
            Material material = new Material(shader);
            Instance.Log.LogInfo("\n" + MaterialDumpUtil.Dump(material));
        };
    }
}
