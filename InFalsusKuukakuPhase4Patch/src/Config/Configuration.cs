using BepInEx.Configuration;

namespace InFalsusKuukakuPhase4Patch.Config;

public static class Configuration
{
    private static ConfigFile _configFile;

    public static ConfigEntry<bool> DisableKuukakuPhase4DeathConfig { get; private set; }

    public static void Init(ConfigFile config)
    {
        _configFile = config;
        DisableKuukakuPhase4DeathConfig = config.Bind(
            "Story",
            "DisableKuukakuPhase4Death",
            true,
            "故事模式 Kuukaku 遭遇在第四阶段结束时有一个特判，会把玩家血量直接置 0。开启后跳过该特判。");
    }

    public static void Save()
    {
        _configFile.Save();
    }
}
