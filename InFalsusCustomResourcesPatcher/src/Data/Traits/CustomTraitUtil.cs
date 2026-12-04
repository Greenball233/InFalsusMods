using _K;
using ifapp.Game.Data;
using InFalsusCustomResourcesPatcher.Data.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace InFalsusCustomResourcesPatcher.Data.Traits;

/// <summary>
/// 自定义 Trait 定义 JSON 的读取与装配。
///
/// Traits 目录只保存定义数据；Id 分配、持久化、GameData 注入和存档重映射
/// 统一交给 <see cref="TraitIdRegistry"/>。
/// </summary>
public static class CustomTraitUtil
{
    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        MissingMemberHandling = MissingMemberHandling.Ignore,
        DateParseHandling = DateParseHandling.None
    };

    private static readonly object Sync = new();

    /// <summary>
    /// 最近一次 <see cref="Refresh"/> 是否成功。调用方可在刷新事件之后读取。
    /// </summary>
    public static bool LastRefreshSucceeded { get; private set; }

    public static string TraitsPath
    {
        get
        {
            string root = Plugin.Instance.PluginRoot;
            string plural = Path.Combine(root, "Traits");
            if (Directory.Exists(plural))
                return plural;

            string singular = Path.Combine(root, "Trait");
            return Directory.Exists(singular) ? singular : plural;
        }
    }

    /// <summary>
    /// 重新读取 Traits 目录，构建自定义 Trait 装配请求，并交给 <see cref="TraitIdRegistry"/> 注入。
    /// </summary>
    public static bool Refresh()
    {
        lock (Sync)
        {
            LastRefreshSucceeded = false;
            try
            {
                if (!ResourcesUtil.Initialized)
                    return false;

                GameData gameData = ResourcesUtil.GameData;
                if (gameData == null || gameData.traits == null)
                    return false;

                if (TraitIdRegistry.BaseTraitCount <= 0)
                {
                    Plugin.Instance?.Log.LogError(
                        "原版 TraitId 上界尚未初始化：自定义 Trait 必须在 AssetLoad 完成后刷新");
                    return false;
                }

                TraitIconUtil.EnsureLoadedForTraitCreation();

                List<CustomTraitDefinition> definitions = LoadDefinitions();
                var registrations = new List<CustomTraitRegistration>(definitions.Count);

                foreach (CustomTraitDefinition definition in definitions
                             .OrderBy(d => d.Id, StringComparer.Ordinal))
                {
                    try
                    {
                        registrations.Add(BuildRegistration(definition));
                    }
                    catch (Exception e)
                    {
                        Plugin.Instance?.Log.LogError(
                            $"自定义 Trait \"{definition.Id}\" 加载失败: {e.Message}");
                    }
                }

                bool success = TraitIdRegistry.RefreshCustomTraits(registrations);
                TraitIconUtil.Refresh();

                Plugin.Instance?.Log.LogInfo(
                    $"自定义 Trait 已刷新: {registrations.Count}/{definitions.Count} 个, " +
                    $"base={TraitIdRegistry.BaseTraitCount}, " +
                    $"traits={gameData.traits.Length}");

                LastRefreshSucceeded = success;
                return success;
            }
            catch (Exception e)
            {
                Plugin.Instance?.Log.LogError("刷新自定义 Trait 失败");
                Plugin.Instance?.Log.LogError(e);
                return false;
            }
        }
    }

    private static CustomTraitRegistration BuildRegistration(CustomTraitDefinition definition)
    {
        List<CustomTraitEffectDefinition> effectDefinitions =
            definition.Effects ?? new List<CustomTraitEffectDefinition>();

        _uH icon = ResolveIcon(definition);
        var effects = new List<TraitSpecificationEffect>();
        foreach (CustomTraitEffectDefinition effectDefinition in effectDefinitions)
        {
            TraitUtil.ValidateEffect(
                definition.Id,
                effectDefinition.Effect,
                effectDefinition.Activation,
                effectDefinition.Parameter);
            effects.Add(TraitUtil.MakeEffect(
                effectDefinition.Effect,
                effectDefinition.Activation,
                effectDefinition.Parameter));
        }

        return new CustomTraitRegistration(
            definition.Id,
            definition,
            icon,
            definition.Tier,
            effects.ToArray(),
            definition.Name,
            definition.Description);
    }

    private static List<CustomTraitDefinition> LoadDefinitions()
    {
        var result = new List<CustomTraitDefinition>();
        string root = Plugin.Instance.PluginRoot;
        string[] directories = new[]
            {
                Path.Combine(root, "Traits"),
                Path.Combine(root, "Trait")
            }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(Directory.Exists)
            .ToArray();

        if (directories.Length == 0)
        {
            Plugin.Instance?.Log.LogWarning($"Traits 目录不存在: {Path.Combine(root, "Traits")}");
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in directories
                     .SelectMany(d => Directory.GetFiles(d, "*.json", SearchOption.TopDirectoryOnly))
                     .OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                CustomTraitDefinition definition =
                    JsonConvert.DeserializeObject<CustomTraitDefinition>(
                        File.ReadAllText(file),
                        JsonSettings);
                if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
                    throw new ArgumentException("Id 不可为空");

                definition.Id = definition.Id.Trim();
                if (!CustomIdUtil.IsValid(definition.Id, out string reason))
                    throw new ArgumentException($"Id 不合法：{reason}");
                if (!seen.Add(definition.Id))
                    throw new ArgumentException($"Id 重复: {definition.Id}");

                result.Add(definition);
            }
            catch (Exception e)
            {
                Exception error = e;
                while (error.InnerException != null)
                    error = error.InnerException;

                Plugin.Instance?.Log.LogError($"{file} 不是合法的自定义 Trait，已跳过: {error.Message}");
            }
        }

        return result;
    }

    private static _uH ResolveIcon(CustomTraitDefinition definition)
    {
        JToken icon = definition.Icon;

        if (icon == null || icon.Type == JTokenType.Null || icon.Type == JTokenType.Undefined)
            return default;

        if (icon.Type is JTokenType.Integer or JTokenType.Float)
        {
            // 数字只对应原版 _uH 图标。不支持把数字解释成自定义 TraitIcon。
            double raw = icon.Value<double>();
            if (raw == Math.Truncate(raw) &&
                raw >= 0 &&
                raw <= byte.MaxValue &&
                Enum.IsDefined(typeof(_uH), (byte)raw))
            {
                return (_uH)(byte)raw;
            }

            Plugin.Instance?.Log.LogWarning(
                $"自定义 Trait \"{definition.Id}\" 的 Icon 数字 {icon} 不是有效的原版图标，回退到 0");
            return default;
        }

        if (icon.Type == JTokenType.String)
        {
            string iconId = icon.Value<string>()?.Trim();
            if (!string.IsNullOrWhiteSpace(iconId))
            {
                int numericIcon = TraitIconUtil.GetOrAssignTraitIconId(iconId);
                if (numericIcon >= 0 && numericIcon <= byte.MaxValue)
                    return (_uH)(byte)numericIcon;

                Plugin.Instance?.Log.LogWarning(
                    $"自定义 Trait \"{definition.Id}\" 的 TraitIcon \"{iconId}\" 没有可用的数字 Id，回退到 0");
                return default;
            }
        }

        Plugin.Instance?.Log.LogWarning(
            $"自定义 Trait \"{definition.Id}\" 的 Icon 必须是数字（原版图标）或字符串（自定义图标），回退到 0");
        return default;
    }
}
