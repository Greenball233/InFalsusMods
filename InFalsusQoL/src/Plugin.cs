using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using InFalsusQoL.Features;

namespace InFalsusQoL;

[BepInPlugin(PluginGuid, "InFalsus QoL", "0.1.0")]
[BepInDependency("com.greenball233.customresourcespatcher")]
public class Plugin : BasePlugin
{
    public const string PluginGuid = "com.greenball233.qol";

    public static Plugin Instance { get; private set; }

    public override void Load()
    {
        Instance = this;
        BepInPlugin metadata = MetadataHelper.GetMetadata(this);
        Log.LogInfo("已加载: v" + metadata.Version);

        Harmony harmony = new Harmony(metadata.GUID);
        CardDeletionDependencyPatch.Init(harmony);
        OfficialChartJudgementCountDump.Init(Config);
        AddComponent<OfficialChartJudgementCountRunner>();
    }
}
