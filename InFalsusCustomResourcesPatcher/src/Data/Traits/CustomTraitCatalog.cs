using ifapp.Game.Data;

namespace InFalsusCustomResourcesPatcher.Data.Traits;

/// <summary>
/// 当前已载入的自定义 Trait 总表，类似 CustomSong 的 SongCatalog.ById。
///
/// - 定义来源：Traits/*.json（每次 Refresh 重新扫描）
/// - 持久化 Id 映射：TraitIdRegistry -> 游戏存档目录下的 custom_traits.sav
/// - 本类只保存“本次运行实际载入”的总表，不负责持久化。
/// </summary>
public static class CustomTraitCatalog
{
    private static readonly object Sync = new();

    private static readonly Dictionary<string, CustomTraitDefinition> Definitions =
        new(StringComparer.Ordinal);

    private static readonly Dictionary<string, short> StringToId =
        new(StringComparer.Ordinal);

    private static readonly Dictionary<short, string> IdToString = new();

    private static readonly Dictionary<short, TraitSpecification> Specifications = new();

    /// <summary>本次运行实际载入的自定义 Trait 定义，key 为字符串 Id。</summary>
    public static IReadOnlyDictionary<string, CustomTraitDefinition> AllDefinitions
    {
        get
        {
            lock (Sync)
                return new Dictionary<string, CustomTraitDefinition>(Definitions);
        }
    }

    /// <summary>本次运行实际载入的自定义 Trait 字符串 Id -> 数字 Id。</summary>
    public static IReadOnlyDictionary<string, short> AllIds
    {
        get
        {
            lock (Sync)
                return new Dictionary<string, short>(StringToId);
        }
    }

    internal static void Reset()
    {
        lock (Sync)
        {
            Definitions.Clear();
            StringToId.Clear();
            IdToString.Clear();
            Specifications.Clear();
        }
    }

    internal static void Add(
        string customTraitId,
        short numericId,
        CustomTraitDefinition definition,
        TraitSpecification specification)
    {
        if (string.IsNullOrWhiteSpace(customTraitId) || numericId <= 0)
            return;

        lock (Sync)
        {
            Definitions[customTraitId] = definition;
            StringToId[customTraitId] = numericId;
            IdToString[numericId] = customTraitId;
            Specifications[numericId] = specification;
        }
    }

    /// <summary>字符串 Id -> 本次运行载入的自定义 Trait 数字 Id。</summary>
    public static bool TryGetId(string customTraitId, out short traitId)
    {
        traitId = 0;
        if (string.IsNullOrWhiteSpace(customTraitId))
            return false;

        string normalized = customTraitId.Trim();
        if (!CustomIdUtil.IsValid(normalized, out _))
            return false;

        lock (Sync)
            return StringToId.TryGetValue(normalized, out traitId);
    }

    public static bool TryGetDefinition(
        string customTraitId,
        out CustomTraitDefinition definition)
    {
        definition = null;
        if (!TryGetId(customTraitId, out _))
            return false;

        lock (Sync)
            return Definitions.TryGetValue(customTraitId.Trim(), out definition);
    }

    public static bool TryGetSpecification(string customTraitId, out TraitSpecification spec)
    {
        spec = default;
        return TryGetId(customTraitId, out short traitId) &&
               TryGetSpecification(traitId, out spec);
    }

    internal static bool TryGetSpecification(short numericId, out TraitSpecification spec)
    {
        spec = default;
        lock (Sync)
            return Specifications.TryGetValue(numericId, out spec);
    }

    public static string GetIdString(short numericId)
    {
        lock (Sync)
            return IdToString.TryGetValue(numericId, out string value) ? value : null;
    }
}
