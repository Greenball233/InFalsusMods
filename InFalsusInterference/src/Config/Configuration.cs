using BepInEx.Configuration;

namespace InFalsusInterference.Config;

public static class Configuration
{
    private static ConfigFile _configFile;

    public static ConfigEntry<bool> Enabled { get; private set; }

    public static ConfigEntry<int> Level { get; private set; }

    public static void Init(ConfigFile config)
    {
        _configFile = config;
        Enabled = config.Bind(
            "Interference",
            "Enabled",
            false,
            "是否在非故事模式中启用 Arcade 的 Interference 版迷失槽机制。");

        Level = config.Bind(
            "Interference",
            "Level",
            5,
            new ConfigDescription(
                "Interference 等级（1=VeryLow, 2=Low, 3=Medium, 4=High, 5=VeryHigh）。",
                new AcceptableValueRange<int>(1, 5)));
    }

    public static void Save()
    {
        _configFile?.Save();
    }
}
