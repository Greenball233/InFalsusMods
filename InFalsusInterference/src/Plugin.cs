using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using InFalsusInterference.Config;

namespace InFalsusInterference;

[BepInPlugin(PluginGuid, "InFalsus Interference", "0.2.0")]
[BepInDependency("com.greenball233.console")]
public class Plugin : BasePlugin
{
    public const string PluginGuid = "com.greenball233.interference";

    public static Plugin Instance { get; private set; }

    public override void Load()
    {
        Instance = this;
        BepInPlugin metadata = MetadataHelper.GetMetadata(this);
        Log.LogInfo("已加载: v" + metadata.Version);

        Configuration.Init(Config);
        CommandRegister.Init();

        Harmony harmony = new Harmony(metadata.GUID);
        InterferencePatch.Init(harmony);
    }
}
