using BepInEx.Configuration;
using ifapp.Game.Data;
using InFalsusCustomResourcesPatcher.Config;
using InFalsusCustomResourcesPatcher.Config.AcceptableValueChecker;

namespace InFalsusIotaHacker.Config;

public static class Configuration
{
    private static ConfigFile _configFile;

    public static ConfigEntry<bool> OverrideIotaInventoryConfig { get; private set; }
    public static ConfigEntry<string> BaseEncounterIdsConfig { get; private set; }
    public static int[] BaseEncounterIds { get; private set; }
    public static ConfigEntry<string> AdditionalTraitsConfig { get; private set; }
    public static short[] AdditionalTraits { get; private set; }
    public static ConfigEntry<string> AdditionalCustomTraitsConfig { get; private set; }
    public static string[] AdditionalCustomTraits { get; private set; }
    public static ConfigEntry<ushort> CountPerIotaConfig { get; private set; }
    public static ushort CountPerIota => CountPerIotaConfig.Value;
    public static ConfigEntry<ushort> PotencyPerIotaConfig { get; private set; }
    public static ushort PotencyPerIota => PotencyPerIotaConfig.Value;
    public static ConfigEntry<bool> PushCardConfig { get; private set; }
    public static ConfigEntry<string> CardInfoConfig { get; private set; }

    public static void Init(ConfigFile config)
    {
        _configFile = config;
        string section = "Traits";
        BaseEncounterIdsConfig = config.Bind(section, "BaseEncounterIds", "83,84,85,105", new ConfigDescription("取用哪些遭遇/回想会掉落的特性，可以为空。", new AcceptableValueIntArray(i => new EncounterId(i).IsValid())));
        RegisterArrayRefresh(BaseEncounterIdsConfig,
            (_, _) => BaseEncounterIds =
                ConfigParsing.ParseIntArray(BaseEncounterIdsConfig.Value, enc => new EncounterId(enc).IsValid()));
        AdditionalTraitsConfig =
            config.Bind(section, "AdditionalTraits", "17,52,53,54,55,56,64,65,66,67,68", new ConfigDescription("额外追加的特性，可以为空。这里只填原版数字 TraitId；自定义 Trait 请使用 AdditionalCustomTraits。", new AcceptableValueShortArray(s => !new TraitId(s).IsInvalid)));
        RegisterArrayRefresh(AdditionalTraitsConfig,
            (_, _) => AdditionalTraits = ConfigParsing.ParseShortArray(AdditionalTraitsConfig.Value, t => !new TraitId(t).IsInvalid));
        AdditionalCustomTraitsConfig =
            config.Bind(section, "AdditionalCustomTraits",
                "ChromaticIsolation-Yellow,ChromaticIsolation-Green,ChromaticIsolation-Blue,ChromaticIsolation-Purple",
                "额外追加的自定义特性字符串 Id，可以为空。对应 Traits 目录中各 JSON 的 Id。");
        RegisterArrayRefresh(AdditionalCustomTraitsConfig,
            (_, _) => AdditionalCustomTraits = ConfigParsing.ParseStringArray(AdditionalCustomTraitsConfig.Value));
        section = "Iotas";
        OverrideIotaInventoryConfig =
            config.Bind(section, "OverrideIotaInventoryConfig", false, "每次回到主界面的时候重置粒子存档");
        CountPerIotaConfig = config.Bind(section, "CountPerIota", (ushort)100,
            new ConfigDescription("每种粒子的数量。注意，不同特性的粒子被视为不同种。", new AcceptableValueRangeLocalized<ushort>(1, ushort.MaxValue)));
        PotencyPerIotaConfig = config.Bind(section, "PotencyPerIota", (ushort)999,
            new ConfigDescription("每种粒子的效能。种的定义同上。", new AcceptableValueRangeLocalized<ushort>(0, 1023)));
        section = "Card";
        PushCardConfig = config.Bind(section, "PushCard", false, "是否在插件启动的时候按照CardInfo的内容添加卡牌，添加成功后会设为False。");
        CardInfoConfig = config.Bind(section, "CardInfo", "", "要添加的卡的信息。\n;分割卡牌，,分割参数，单卡格式：cardBaseId,power,fortitude,rangeStart(-4~0),rangeEnd(0~4),[trait],[trait],[trait]");
        return;

        void RegisterArrayRefresh(ConfigEntry<string> entry, EventHandler e)
        {
            entry.SettingChanged += e;
            config.ConfigReloaded += e;
            e(null, null);
        }
    }

    public static void Save()
    {
        _configFile.Save();
    }
}
