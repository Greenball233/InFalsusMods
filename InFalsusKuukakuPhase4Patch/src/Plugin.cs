using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using InFalsusKuukakuPhase4Patch.Config;

namespace InFalsusKuukakuPhase4Patch;

[BepInPlugin(PluginGuid, "Kuukaku Phase 4 Patch", "0.1.0")]
public class Plugin : BasePlugin
{
    public const string PluginGuid = "com.greenball233.kuukakupatch";

    public static Plugin Instance { get; private set; }

    public override void Load()
    {
        Instance = this;
        BepInPlugin bepInPlugin = MetadataHelper.GetMetadata(this);
        Log.LogInfo("已加载: v" + bepInPlugin.Version);
        Configuration.Init(Config);
        Harmony harmony = new Harmony(bepInPlugin.GUID);
        KuukakuPhase4Patch.Init(harmony);
    }
}
