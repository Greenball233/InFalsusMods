using System.Globalization;
using _l;
using ifapp.Game.Data;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InFalsusCustomResourcesPatcher.Data.Utils;
using MemoryPack;
using Str;
using Il2CppDictionary = Il2CppSystem.Collections.Generic.Dictionary<string, string>;

namespace InFalsusCustomResourcesPatcher.Data.Traits;

/// <summary>
/// 自定义 Trait 的 Id 管理、原版数据交互、注入与存档重映射。
///
/// 职责：
/// - 记录原版 TraitId 上界，区分原版 / 自定义 TraitId；
/// - 持久化并分配自定义 Trait 字符串 Id -> 数字 Id；
/// - 维护本次运行的自定义 Trait 字符串列表；
/// - 把自定义 Trait 最终注入 GameData.traits；
/// - 重映射游戏本体存档中的 TraitId。
/// </summary>
public static class TraitIdRegistry
{
    private const string SaveFileName = "custom_traits.sav";
    private const string TempSaveFileName = "custom_traits_temp.sav";

    private static readonly object Sync = new();

    private static readonly Dictionary<string, int> TraitIds = new(StringComparer.Ordinal);
    private static bool _loaded;
    private static bool _dirty;

    private static readonly Dictionary<string, short> ActiveCustomTraitIds =
        new(StringComparer.Ordinal);

    private static readonly Dictionary<string, TraitSpecification> LastSpecifications =
        new(StringComparer.Ordinal);

    private static readonly Dictionary<short, short> PendingRemap = new();
    private static bool _saveLoaded;

    private static int _baseTraitCount = -1;
    private static IntPtr _capturedGameDataPtr = IntPtr.Zero;
    private static IntPtr _capturedTraitsPtr = IntPtr.Zero;
    private static IntPtr _appliedTraitsPtr = IntPtr.Zero;
    private static bool _baseTraitCountMissingLogged;

    /// <summary>本次运行实际载入的自定义 Trait 字符串 Id 列表。</summary>
    public static IReadOnlyList<string> CustomTraitStringIds
    {
        get
        {
            lock (Sync)
                return ActiveCustomTraitIds.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray();
        }
    }

    /// <summary>本次运行实际载入的自定义 Trait 字符串 Id -> 数字 Id。</summary>
    public static IReadOnlyDictionary<string, short> CustomTraitIds
    {
        get
        {
            lock (Sync)
                return new Dictionary<string, short>(ActiveCustomTraitIds, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// 获取全部原版（游戏内置）Trait 的数字 Id，按升序排列且不含 0。
    /// 需要在 AssetLoad 完成、原版上界已捕获后调用；未初始化时返回空数组。
    /// </summary>
    public static IReadOnlyList<short> GetVanillaTraitIds()
    {
        int baseTraitCount = BaseTraitCount;
        if (baseTraitCount <= 1)
            return Array.Empty<short>();

        var result = new List<short>(baseTraitCount - 1);
        for (int id = 1; id < baseTraitCount && id <= short.MaxValue; id++)
        {
            if (TryGetAny((short)id, out _))
                result.Add((short)id);
        }

        return result;
    }

    /// <summary>获取本次运行实际载入的自定义 Trait 字符串 Id（按字典序排列）。</summary>
    public static IReadOnlyList<string> GetCustomTraitStringIds()
        => CustomTraitStringIds;

    /// <summary>
    /// 获取全部持久化过映射的自定义 Trait 字符串 Id（按字典序排列），
    /// 包含当前未加载或已删除但仍在 custom_traits.sav 中保留映射的 Id。
    /// </summary>
    public static IReadOnlyList<string> GetKnownCustomTraitStringIds()
    {
        lock (Sync)
        {
            EnsureLoaded();
            return TraitIds.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray();
        }
    }

    /// <summary>
    /// 原版 TraitId 的上界（不含）。未初始化时返回 -1 并报错。
    ///
    /// 必须在 AssetLoad 完成、且 traits 数组被扩容之前显式调用
    /// <see cref="CaptureVanillaTraits"/>。这里不会回退去读可能已经扩容后的数组长度。
    /// </summary>
    public static int BaseTraitCount
    {
        get
        {
            if (_baseTraitCount >= 0)
                return _baseTraitCount;

            if (!_baseTraitCountMissingLogged)
            {
                _baseTraitCountMissingLogged = true;
                Plugin.Instance?.Log.LogError(
                    "原版 TraitId 上界尚未初始化：请等待 AssetLoad 完成后再使用数字 TraitId API");
            }

            return -1;
        }
    }

    /// <summary>
    /// 在游戏本体 traits 数组被扩容之前记录原版上界。
    /// AssetLoadListener 的 Postfix 会在通知本插件监听器前显式调用它。
    /// </summary>
    internal static void CaptureVanillaTraits()
    {
        GameData gameData = ResourcesUtil.GameData;
        if (gameData?.traits == null)
            return;

        IntPtr gameDataPtr = IL2CPP.Il2CppObjectBaseToPtr(gameData);
        IntPtr traitsPtr = IL2CPP.Il2CppObjectBaseToPtr(gameData.traits);
        int currentLength = gameData.traits.Length;

        if (_baseTraitCount >= 0)
        {
            if (traitsPtr == _capturedTraitsPtr && currentLength == _baseTraitCount)
                return;

            if (traitsPtr == _appliedTraitsPtr && currentLength > _baseTraitCount)
                return;

            if (gameDataPtr == _capturedGameDataPtr && currentLength > _baseTraitCount)
                return;
        }

        _baseTraitCount = currentLength;
        _capturedGameDataPtr = gameDataPtr;
        _capturedTraitsPtr = traitsPtr;
        _baseTraitCountMissingLogged = false;
    }

    public static bool IsVanillaTraitId(short traitId)
        => traitId > 0 && traitId < BaseTraitCount;

    public static bool IsCustomTraitId(short traitId)
    {
        int baseTraitCount = BaseTraitCount;
        return baseTraitCount > 0 && traitId >= baseTraitCount && traitId <= short.MaxValue;
    }

    /// <summary>
    /// 确保已经读取独立存档。返回 false 表示存档目录/文件暂时还不可用，
    /// 调用方不应把当前空表当成“没有自定义 Trait”。
    /// </summary>
    internal static bool TryEnsureLoaded()
    {
        lock (Sync)
        {
            EnsureLoaded();
            return _loaded;
        }
    }

    public static bool TryGet(string traitId, out int numericId)
    {
        lock (Sync)
        {
            EnsureLoaded();
            return TraitIds.TryGetValue(traitId, out numericId);
        }
    }

    internal static void Set(string traitId, int numericId, bool save = true)
    {
        if (string.IsNullOrWhiteSpace(traitId) || numericId < 0)
            return;

        lock (Sync)
        {
            EnsureLoaded();

            if (!TraitIds.TryGetValue(traitId, out int old) || old != numericId)
            {
                TraitIds[traitId] = numericId;
                _dirty = true;
            }

            if (save)
                SaveIfDirty();
        }
    }

    internal static int GetOrAssign(string traitId, int baseId, bool save = true)
    {
        if (string.IsNullOrWhiteSpace(traitId))
            return -1;

        lock (Sync)
        {
            EnsureLoaded();

            if (TraitIds.TryGetValue(traitId, out int existing))
                return existing;

            int next = Math.Max(0, baseId);
            foreach (int value in TraitIds.Values)
            {
                if (value >= next)
                    next = value + 1;
            }

            TraitIds[traitId] = next;
            _dirty = true;
            if (save)
                SaveIfDirty();
            return next;
        }
    }

    public static IReadOnlyDictionary<string, int> Snapshot()
    {
        lock (Sync)
        {
            EnsureLoaded();
            return new Dictionary<string, int>(TraitIds);
        }
    }

    internal static void Save()
    {
        lock (Sync)
        {
            EnsureLoaded();
            SaveIfDirty();
        }
    }

    private static void EnsureLoaded()
    {
        if (_loaded)
            return;

        if (!TryLoadFromSave(out Dictionary<string, int> mapping))
            return;

        TraitIds.Clear();
        foreach (KeyValuePair<string, int> pair in mapping)
            TraitIds[pair.Key] = pair.Value;

        _loaded = true;
    }

    private static void SaveIfDirty()
    {
        if (!_dirty || !_loaded)
            return;

        if (!SaveToSaveFile(TraitIds))
            return;

        _dirty = false;
    }

    // ---------------- Persistence (game save format / location) ----------------

    private static bool TryGetSaveDirectory(out string directory)
    {
        directory = null;

        _qI save = SaveUtil.Instance;
        if (save == null)
            return false;

        var container = save._hOb;
        if (container == null)
            return false;

        string fullPath = container._nOb;
        if (string.IsNullOrWhiteSpace(fullPath))
            return false;

        directory = Path.GetDirectoryName(fullPath);
        return !string.IsNullOrEmpty(directory);
    }

    private static bool TryLoadFromSave(out Dictionary<string, int> mapping)
    {
        mapping = new Dictionary<string, int>(StringComparer.Ordinal);

        if (!TryGetSaveDirectory(out string directory))
            return false;

        string path = Path.Combine(directory, SaveFileName);
        if (!File.Exists(path))
            return true;

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0)
                return true;

            Exception newFormatError = null;
            try
            {
                CustomTraitIdSaveData data = CustomSaveFile.Deserialize<CustomTraitIdSaveData>(bytes);
                if (data?.TraitIds != null)
                {
                    foreach (KeyValuePair<string, int> pair in data.TraitIds)
                    {
                        if (!CustomIdUtil.IsValid(pair.Key, out _))
                            continue;
                        if (pair.Value <= 0 || pair.Value > short.MaxValue)
                            continue;

                        mapping[pair.Key] = pair.Value;
                    }

                    return true;
                }
            }
            catch (Exception e)
            {
                newFormatError = e;
            }

            try
            {
                if (CustomSaveFile.TryReadLegacyGameSaveMapping(
                        bytes, short.MaxValue, out Dictionary<string, int> legacy))
                {
                    mapping = legacy;
                    if (mapping.Count > 0)
                        SaveToDirectory(directory, mapping);
                    return true;
                }

                return true;
            }
            catch (Exception legacyError)
            {
                Plugin.Instance?.Log.LogError(
                    $"读取自定义 Trait 存档失败: {newFormatError?.Message ?? "新格式为空"}; " +
                    $"旧格式兜底失败: {legacyError.Message}");
                return false;
            }
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError($"读取自定义 Trait 存档失败: {e.Message}");
            return false;
        }
    }

    private static bool SaveToSaveFile(IReadOnlyDictionary<string, int> mapping)
    {
        if (!TryGetSaveDirectory(out string directory))
        {
            Plugin.Instance?.Log.LogError("无法确定游戏存档目录，自定义 Trait Id 映射未能保存");
            return false;
        }

        return SaveToDirectory(directory, mapping);
    }

    internal static bool SaveToDirectory(string directory, IReadOnlyDictionary<string, int> mapping)
    {
        try
        {
            var data = new CustomTraitIdSaveData();
            foreach (KeyValuePair<string, int> pair in mapping)
            {
                if (!CustomIdUtil.IsValid(pair.Key, out _) ||
                    pair.Value <= 0 ||
                    pair.Value > short.MaxValue)
                    continue;

                data.TraitIds[pair.Key] = pair.Value;
            }

            byte[] bytes = CustomSaveFile.Serialize(data);
            string path = Path.Combine(directory, SaveFileName);
            string temp = Path.Combine(directory, TempSaveFileName);
            CustomSaveFile.WriteAtomic(path, temp, bytes);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError($"保存自定义 Trait 存档失败: {e.Message}");
            return false;
        }
    }

    // ---------------- Trait lookup / validation ----------------

    public static bool TryGet(short traitId, out TraitSpecification spec)
    {
        spec = default;
        if (RejectNonVanillaTraitId(traitId, nameof(TryGet)))
            return false;

        return TryGetAny(traitId, out spec);
    }

    public static bool TryGet(TraitId traitId, out TraitSpecification spec)
        => TryGet(traitId.Value, out spec);

    /// <summary>同时支持原版与自定义 Trait 的数字 Id。</summary>
    public static bool TryGetAny(short traitId, out TraitSpecification spec)
    {
        spec = default;
        if (traitId <= 0)
            return false;

        GameData gameData = ResourcesUtil.GameData;
        if (gameData == null)
            return false;

        Il2CppStructArray<TraitSpecification> traits = gameData.traits;
        if (traits == null || (uint)traitId >= (uint)traits.Length)
            return false;

        spec = traits[traitId];
        return spec.Id.Value == traitId;
    }

    /// <summary>同时支持原版与自定义 Trait 的数字 Id。</summary>
    public static TraitSpecification GetAny(short traitId)
    {
        if (!TryGetAny(traitId, out TraitSpecification spec))
            Plugin.Instance?.Log.LogError("无法找到trait" + traitId);
        return spec;
    }

    public static TraitSpecification Get(short traitId)
    {
        if (RejectNonVanillaTraitId(traitId, nameof(Get)))
            return default;

        if (!TryGetAny(traitId, out TraitSpecification spec))
            Plugin.Instance?.Log.LogError("无法找到trait" + traitId);
        return spec;
    }

    public static string GetIdStr(short traitId)
    {
        if (RejectNonVanillaTraitId(traitId, nameof(GetIdStr)))
            return null;

        return ResourcesUtil.DynamicStringMapping.traitNameTypeMapping
            .GetIdStrById(new TraitId(traitId));
    }

    public static string GetName(short traitId)
    {
        if (RejectNonVanillaTraitId(traitId, nameof(GetName)))
            return string.Empty;

        return ResourcesUtil.DynamicStringMapping
            .Get(DynamicStringTypeFlags.TraitName, Str.Strings.GetCurrentLocalization(),
                new TraitId(traitId))
            .CreateString();
    }

    public static string GetDescription(short traitId)
    {
        if (RejectNonVanillaTraitId(traitId, nameof(GetDescription)))
            return string.Empty;

        return ResourcesUtil.DynamicStringMapping
            .Get(DynamicStringTypeFlags.TraitDescription, Str.Strings.GetCurrentLocalization(),
                new TraitId(traitId))
            .CreateString();
    }

    public static bool TryGetEffect(
        short traitId,
        int slot,
        out TraitSpecificationEffect effect)
    {
        effect = default;

        if (RejectNonVanillaTraitId(traitId, nameof(TryGetEffect)))
            return false;

        return TryGetEffectAny(traitId, slot, out effect);
    }

    internal static bool TryGetEffectAny(
        short traitId,
        int slot,
        out TraitSpecificationEffect effect)
    {
        effect = default;

        if (!TryGetAny(traitId, out TraitSpecification spec))
            return false;

        if (slot < 0 || slot >= spec.EffectCount || slot >= 3)
            return false;

        effect = slot switch
        {
            0 => spec.Effect0,
            1 => spec.Effect1,
            _ => spec.Effect2,
        };
        return true;
    }

    public static TraitSpecificationEffect GetEffect(short traitId, int slot)
    {
        TryGetEffect(traitId, slot, out TraitSpecificationEffect effect);
        return effect;
    }

    public static TraitSpecificationEffect[] GetEffects(short traitId)
    {
        if (RejectNonVanillaTraitId(traitId, nameof(GetEffects)))
            return Array.Empty<TraitSpecificationEffect>();

        if (!TryGetAny(traitId, out TraitSpecification spec))
            return Array.Empty<TraitSpecificationEffect>();

        return spec.GetAllEffects();
    }

    public static TraitActivationCondition[] GetActivationConditions(short traitId)
    {
        TraitSpecificationEffect[] effects = GetEffects(traitId);
        var result = new TraitActivationCondition[effects.Length];

        for (int i = 0; i < effects.Length; i++)
            result[i] = effects[i].TraitActivationCondition;

        return result;
    }

    public static TraitActivationCondition GetActivationCondition(short traitId, int slot)
        => TryGetEffect(traitId, slot, out TraitSpecificationEffect effect)
            ? effect.TraitActivationCondition
            : TraitActivationCondition.None;

    public static ushort GetTraitEffect(short traitId, int slot)
        => TryGetEffect(traitId, slot, out TraitSpecificationEffect effect)
            ? effect.TraitEffect
            : (ushort)0;

    public static bool TargetsSelf(short traitId, int slot)
        => TryGetEffect(traitId, slot, out TraitSpecificationEffect effect) && effect.DoesTargetSelf();

    // ---------------- Custom string Id lookup ----------------

    public static bool TryGetCustomTraitId(string customTraitId, out short traitId)
    {
        traitId = 0;
        if (string.IsNullOrWhiteSpace(customTraitId))
            return false;

        string normalized = customTraitId.Trim();
        if (!CustomIdUtil.IsValid(normalized, out string reason))
        {
            Plugin.Instance?.Log.LogError($"自定义 Trait Id \"{customTraitId}\" 不合法：{reason}");
            return false;
        }

        if (CustomTraitCatalog.TryGetId(normalized, out traitId) &&
            IsCustomTraitId(traitId))
            return true;

        IReadOnlyDictionary<string, int> mapping = Snapshot();
        if (!mapping.TryGetValue(normalized, out int mapped) ||
            mapped <= 0 ||
            mapped > short.MaxValue)
            return false;

        if (!IsCustomTraitId((short)mapped))
        {
            Plugin.Instance?.Log.LogError(
                $"自定义 Trait \"{customTraitId}\" 的持久化 Id {mapped} 不在自定义 Trait 范围内");
            return false;
        }

        traitId = (short)mapped;
        return true;
    }

    public static short GetCustomTraitId(string customTraitId)
    {
        if (!TryGetCustomTraitId(customTraitId, out short traitId))
            throw new ArgumentException($"找不到自定义 Trait \"{customTraitId}\"");

        return traitId;
    }

    public static bool TryGetCustomTrait(string customTraitId, out TraitSpecification spec)
        => TryGetCustomTrait(customTraitId, out _, out spec);

    public static bool TryGetCustomTrait(
        string customTraitId,
        out short traitId,
        out TraitSpecification spec)
    {
        spec = default;
        if (!TryGetCustomTraitId(customTraitId, out traitId))
            return false;

        if (TryGetAny(traitId, out spec))
            return true;

        return CustomTraitCatalog.TryGetSpecification(traitId, out spec);
    }

    public static TraitSpecification GetCustomTrait(string customTraitId)
    {
        if (!TryGetCustomTrait(customTraitId, out TraitSpecification spec))
            throw new ArgumentException($"找不到自定义 Trait \"{customTraitId}\"");

        return spec;
    }

    public static string GetCustomTraitName(string customTraitId)
    {
        short traitId = GetCustomTraitId(customTraitId);
        return ResourcesUtil.DynamicStringMapping
            .Get(DynamicStringTypeFlags.TraitName, Str.Strings.GetCurrentLocalization(),
                new TraitId(traitId))
            .CreateString();
    }

    public static string GetCustomTraitDescription(string customTraitId)
    {
        short traitId = GetCustomTraitId(customTraitId);
        return ResourcesUtil.DynamicStringMapping
            .Get(DynamicStringTypeFlags.TraitDescription, Str.Strings.GetCurrentLocalization(),
                new TraitId(traitId))
            .CreateString();
    }

    /// <summary>
    /// 配置中的 Trait 引用：数字只接受原版 TraitId，字符串接受自定义 TraitId。
    /// </summary>
    public static bool TryResolveTraitId(string value, out short traitId)
    {
        traitId = 0;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        if (short.TryParse(value.Trim(), out short numeric))
        {
            if (numeric > 0 && !IsVanillaTraitId(numeric))
            {
                Plugin.Instance?.Log.LogWarning(
                    $"数字 TraitId {numeric} 不是原版 TraitId；自定义 Trait 请使用字符串 Id");
                return false;
            }

            if (TryGet(numeric, out _))
            {
                traitId = numeric;
                return true;
            }

            return false;
        }

        if (TryGetCustomTrait(value.Trim(), out short customTraitId, out _))
        {
            traitId = customTraitId;
            return true;
        }

        return false;
    }

    internal static bool RejectNonVanillaTraitId(short traitId, string method)
    {
        if (traitId <= 0 || IsVanillaTraitId(traitId))
            return false;

        Plugin.Instance?.Log.LogError(
            $"{method}: TraitId {traitId} 不是原版 TraitId。自定义 Trait 请使用字符串 Id 的 API。");
        return true;
    }

    internal static void EnsureVanillaTraitIdOrThrow(short traitId, string method)
    {
        if (traitId > 0 && IsVanillaTraitId(traitId))
            return;

        throw new ArgumentException(
            $"{method}: TraitId {traitId} 不是原版 TraitId。自定义 Trait 请使用字符串 Id 的 API。");
    }

    // ---------------- Custom trait injection ----------------

    /// <summary>
    /// 添加或替换一个自定义 Trait。调用方传入字符串 Id 和已经装配好的 Trait 数据对象，
    /// Id 分配、GameData 注入与持久化都由本类完成。
    /// </summary>
    public static bool AddOrReplace(string customTraitId, TraitSpecification specification)
    {
        lock (Sync)
        {
            if (string.IsNullOrWhiteSpace(customTraitId))
                return false;

            string normalized = customTraitId.Trim();
            if (!CustomIdUtil.IsValid(normalized, out string reason))
            {
                Plugin.Instance?.Log.LogError($"自定义 Trait Id \"{customTraitId}\" 不合法：{reason}");
                return false;
            }

            if (_baseTraitCount <= 0)
            {
                Plugin.Instance?.Log.LogError("原版 TraitId 上界尚未初始化，无法添加自定义 Trait");
                return false;
            }

            if (!TryEnsureLoaded())
            {
                Plugin.Instance?.Log.LogError("自定义 Trait 存档尚未就绪，无法添加自定义 Trait");
                return false;
            }

            GameData gameData = ResourcesUtil.GameData;
            if (gameData?.traits == null)
                return false;

            int oldId = -1;
            bool hadOldMapping = TraitIds.TryGetValue(normalized, out oldId);

            int numericId;
            if (hadOldMapping && IsUsableCustomId(oldId))
            {
                numericId = oldId;
            }
            else
            {
                var used = new HashSet<int>(TraitIds.Values.Where(IsUsableCustomId));
                numericId = NextFreeId(used);
            }

            Il2CppStructArray<TraitSpecification> traits = gameData.traits;
            if (numericId >= traits.Length)
            {
                var expanded = new TraitSpecification[numericId + 1];
                int copy = Math.Min(traits.Length, expanded.Length);
                for (int i = 0; i < copy; i++)
                    expanded[i] = traits[i];

                gameData.traits = expanded;
                traits = gameData.traits;
            }

            specification.Id = new TraitId((short)numericId);
            traits[numericId] = specification;
            _appliedTraitsPtr = IL2CPP.Il2CppObjectBaseToPtr(gameData.traits);

            ActiveCustomTraitIds[normalized] = (short)numericId;
            LastSpecifications[normalized] = specification;

            if (CustomTraitCatalog.TryGetDefinition(normalized, out CustomTraitDefinition definition))
                CustomTraitCatalog.Add(normalized, (short)numericId, definition, specification);

            Set(normalized, numericId, save: false);
            Save();

            if (hadOldMapping &&
                IsUsableCustomId(oldId) &&
                oldId != numericId &&
                !ActiveCustomTraitIds.Values.Contains((short)oldId))
            {
                QueueRemap(new Dictionary<short, short>
                {
                    [(short)oldId] = (short)numericId
                });
                TryApplyPendingRemap();
            }

            return true;
        }
    }

    internal static bool RefreshCustomTraits(IReadOnlyList<CustomTraitRegistration> registrations)
    {
        lock (Sync)
        {
            if (_baseTraitCount <= 0)
            {
                Plugin.Instance?.Log.LogError(
                    "原版 TraitId 上界尚未初始化：自定义 Trait 必须在 AssetLoad 完成后刷新");
                return false;
            }

            if (!TryEnsureLoaded())
            {
                Plugin.Instance?.Log.LogError(
                    "自定义 Trait 存档尚未就绪，无法读取字符串 Id -> 数字 Id 映射");
                return false;
            }

            GameData gameData = ResourcesUtil.GameData;
            if (gameData?.traits == null)
                return false;

            Dictionary<string, int> oldMapping =
                new(Snapshot(), StringComparer.Ordinal);

            Dictionary<string, int> assigned = AssignTraitIds(registrations, oldMapping);

            var specs = new Dictionary<string, TraitSpecification>(StringComparer.Ordinal);
            var specById = new Dictionary<int, TraitSpecification>();
            foreach (CustomTraitRegistration registration in registrations
                         .OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                if (!assigned.TryGetValue(registration.Id, out int numericId))
                    continue;

                TraitSpecification spec = TraitUtil.MakeTraitInternal(
                    (short)numericId,
                    registration.Icon,
                    registration.Tier,
                    registration.Effects);

                specs[registration.Id] = spec;
                specById[numericId] = spec;
                LastSpecifications[registration.Id] = spec;
            }

            ApplyTraitsToGameData(gameData, assigned, specs, oldMapping);
            ApplyTranslations(registrations, assigned, specs);

            foreach (KeyValuePair<string, int> pair in assigned)
                Set(pair.Key, pair.Value, save: false);
            Save();

            ActiveCustomTraitIds.Clear();
            foreach (KeyValuePair<string, int> pair in assigned)
                ActiveCustomTraitIds[pair.Key] = (short)pair.Value;

            CustomTraitCatalog.Reset();
            foreach (CustomTraitRegistration registration in registrations)
            {
                if (!assigned.TryGetValue(registration.Id, out int numericId) ||
                    !specById.TryGetValue(numericId, out TraitSpecification spec))
                    continue;

                CustomTraitCatalog.Add(
                    registration.Id,
                    (short)numericId,
                    registration.Definition,
                    spec);
            }

            Dictionary<short, short> remap = BuildRemap(oldMapping, assigned);
            if (remap.Count > 0)
            {
                QueueRemap(remap);
                Plugin.Instance?.Log.LogInfo(
                    $"自定义 Trait Id 变化，待重映射存档: {string.Join(", ", remap.Select(p => $"{p.Key}->{p.Value}"))}");
            }

            TryApplyPendingRemap();
            return true;
        }
    }

    /// <summary>SaveDataLoadListener 激活时调用。</summary>
    internal static void OnSaveDataLoaded()
    {
        lock (Sync)
        {
            _saveLoaded = true;
            TryApplyPendingRemap();
        }
    }

    private static Dictionary<string, int> AssignTraitIds(
        IReadOnlyList<CustomTraitRegistration> registrations,
        Dictionary<string, int> oldMapping)
    {
        var assigned = new Dictionary<string, int>(StringComparer.Ordinal);
        var used = new HashSet<int>(oldMapping.Values.Where(IsUsableCustomId));
        var takenByActive = new HashSet<int>();

        foreach (CustomTraitRegistration registration in registrations
                     .OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            if (oldMapping.TryGetValue(registration.Id, out int oldId) &&
                IsUsableCustomId(oldId) &&
                takenByActive.Add(oldId))
            {
                assigned[registration.Id] = oldId;
            }
        }

        foreach (CustomTraitRegistration registration in registrations
                     .OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            if (assigned.ContainsKey(registration.Id))
                continue;

            int next = NextFreeId(used);
            assigned[registration.Id] = next;
            used.Add(next);
            takenByActive.Add(next);
        }

        return assigned;
    }

    private static bool IsUsableCustomId(int id)
        => id >= _baseTraitCount && id <= short.MaxValue;

    private static int NextFreeId(HashSet<int> used)
    {
        int next = _baseTraitCount;
        foreach (int value in used)
        {
            if (value >= next)
                next = value + 1;
        }

        while (used.Contains(next))
            next++;

        if (next > short.MaxValue)
            throw new InvalidOperationException("自定义 Trait 数字 Id 已超过 short 上限");

        return next;
    }

    private static void ApplyTraitsToGameData(
        GameData gameData,
        Dictionary<string, int> assigned,
        Dictionary<string, TraitSpecification> specs,
        Dictionary<string, int> oldMapping)
    {
        Il2CppStructArray<TraitSpecification> current = gameData.traits;
        int maxId = _baseTraitCount - 1;
        foreach (int id in assigned.Values)
            maxId = Math.Max(maxId, id);
        foreach (int id in oldMapping.Values.Where(IsUsableCustomId))
            maxId = Math.Max(maxId, id);

        int length = Math.Max(Math.Max(_baseTraitCount, maxId + 1), current.Length);
        var traits = new TraitSpecification[length];

        int copy = Math.Min(current.Length, traits.Length);
        for (int i = 0; i < copy; i++)
            traits[i] = current[i];

        var activeIds = new HashSet<int>(specs.Keys.Select(key => assigned[key]));
        foreach (KeyValuePair<string, int> pair in oldMapping)
        {
            if (!IsUsableCustomId(pair.Value) || activeIds.Contains(pair.Value))
                continue;

            if (LastSpecifications.TryGetValue(pair.Key, out TraitSpecification cached))
            {
                cached.Id = new TraitId((short)pair.Value);
                traits[pair.Value] = cached;
            }
            else
            {
                traits[pair.Value] = new TraitSpecification
                {
                    Id = new TraitId((short)pair.Value)
                };
                TraitUtil.SetTraitTranslationInternal(
                    (short)pair.Value,
                    DynamicStringMappingHelper.CreateLocalizedTextInstance("已移除的自定义特性"),
                    DynamicStringMappingHelper.CreateLocalizedTextInstance("该自定义特性已不存在或加载失败。"));
            }
        }

        foreach (KeyValuePair<string, TraitSpecification> pair in specs)
        {
            int id = assigned[pair.Key];
            TraitSpecification spec = pair.Value;
            spec.Id = new TraitId((short)id);
            traits[id] = spec;
        }

        gameData.traits = traits;
        _appliedTraitsPtr = IL2CPP.Il2CppObjectBaseToPtr(gameData.traits);
    }

    private static void ApplyTranslations(
        IReadOnlyList<CustomTraitRegistration> registrations,
        Dictionary<string, int> assigned,
        Dictionary<string, TraitSpecification> specs)
    {
        foreach (CustomTraitRegistration registration in registrations)
        {
            if (!assigned.TryGetValue(registration.Id, out int id) ||
                !specs.ContainsKey(registration.Id))
                continue;

            TraitUtil.SetTraitTranslationInternal(
                (short)id,
                registration.Name,
                registration.Description);
        }
    }

    private static Dictionary<short, short> BuildRemap(
        Dictionary<string, int> oldMapping,
        Dictionary<string, int> assigned)
    {
        var remap = new Dictionary<short, short>();
        var finalIds = new HashSet<int>(assigned.Values);
        foreach (KeyValuePair<string, int> pair in assigned)
        {
            if (!oldMapping.TryGetValue(pair.Key, out int oldId) ||
                !IsUsableCustomId(oldId) ||
                oldId == pair.Value)
                continue;

            if (finalIds.Contains(oldId))
            {
                Plugin.Instance?.Log.LogWarning(
                    $"旧 Trait Id {oldId} 仍被当前 Trait 使用，跳过 \"{pair.Key}\" 的存档重映射");
                continue;
            }

            short from = (short)oldId;
            short to = (short)pair.Value;
            if (remap.TryGetValue(from, out short existing) && existing != to)
            {
                Plugin.Instance?.Log.LogWarning(
                    $"Trait Id {from} 同时映射到 {existing} 和 {to}，已跳过该冲突");
                continue;
            }

            remap[from] = to;
        }

        return remap;
    }

    private static void QueueRemap(Dictionary<short, short> remap)
    {
        var result = new Dictionary<short, short>(PendingRemap);
        foreach (short key in result.Keys.ToList())
            result[key] = FollowRemap(result[key], remap);

        foreach (KeyValuePair<short, short> pair in remap)
        {
            if (!result.ContainsKey(pair.Key))
                result[pair.Key] = pair.Value;
        }

        foreach (short key in result.Where(p => p.Key == p.Value).Select(p => p.Key).ToList())
            result.Remove(key);
        PendingRemap.Clear();
        foreach (KeyValuePair<short, short> pair in result)
            PendingRemap[pair.Key] = pair.Value;
    }

    private static short FollowRemap(short id, Dictionary<short, short> map)
    {
        var seen = new HashSet<short>();
        while (map.TryGetValue(id, out short next) && seen.Add(id))
            id = next;
        return id;
    }

    private static bool TryApplyPendingRemap()
    {
        if (PendingRemap.Count == 0)
            return true;

        if (!_saveLoaded || SaveUtil.Instance == null)
            return false;

        try
        {
            var save = SaveUtil.Instance;
            int changed = 0;

            IotaInventory iotaInventory = save.GetIotaInventory();
            if (iotaInventory?.allIota != null)
            {
                var list = iotaInventory.allIota;
                var buffer = list.buffer;
                int count = list.length;
                for (int i = 0; i < count; i++)
                {
                    IotaInstance iota = buffer[i];
                    int delta = RemapIota(ref iota);
                    if (delta == 0)
                        continue;

                    buffer[i] = iota;
                    changed += delta;
                }

                if (changed > 0)
                {
                    iotaInventory.OnDeserialized();
                    iotaInventory.dirty = true;
                    iotaInventory.EnsureSorted();
                }
            }

            CardInventory cardInventory = save.GetCardInventory();
            if (cardInventory?.allCards != null)
            {
                var list = cardInventory.allCards;
                var buffer = list.buffer;
                int count = list.length;
                for (int i = 0; i < count; i++)
                {
                    CardInstance card = buffer[i];
                    int delta = RemapCard(ref card);
                    if (delta == 0)
                        continue;

                    buffer[i] = card;
                    changed += delta;
                }
            }

            if (changed > 0)
                save.Save(_ => Plugin.Instance?.Log.LogInfo($"存档 Trait 重映射完成: {changed} 处"));

            PendingRemap.Clear();
            return true;
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError("重映射存档中的自定义 Trait 失败");
            Plugin.Instance?.Log.LogError(e);
            return false;
        }
    }

    private static int RemapIota(ref IotaInstance iota)
    {
        int changed = 0;
        if (PendingRemap.TryGetValue(iota.TraitId1, out short t1))
        {
            iota.TraitId1 = t1;
            changed++;
        }

        if (PendingRemap.TryGetValue(iota.TraitId2, out short t2))
        {
            iota.TraitId2 = t2;
            changed++;
        }

        if (PendingRemap.TryGetValue(iota.TraitId3, out short t3))
        {
            iota.TraitId3 = t3;
            changed++;
        }

        return changed;
    }

    private static int RemapCard(ref CardInstance card)
    {
        int changed = 0;
        if (PendingRemap.TryGetValue(card.TraitId1, out short t1))
        {
            card.TraitId1 = t1;
            changed++;
        }

        if (PendingRemap.TryGetValue(card.TraitId2, out short t2))
        {
            card.TraitId2 = t2;
            changed++;
        }

        if (PendingRemap.TryGetValue(card.TraitId3, out short t3))
        {
            card.TraitId3 = t3;
            changed++;
        }

        return changed;
    }
}

/// <summary>
/// 自定义 Trait 注入请求。由 CustomTraitUtil 从 JSON 构建，交给 TraitIdRegistry 分配 Id 并注入。
/// </summary>
internal sealed class CustomTraitRegistration
{
    internal string Id { get; }
    internal CustomTraitDefinition Definition { get; }
    internal _WI Icon { get; }
    internal byte Tier { get; }
    internal TraitSpecificationEffect[] Effects { get; }
    internal DynamicStringMapping.TextMappingValues Name { get; }
    internal DynamicStringMapping.TextMappingValues Description { get; }

    internal CustomTraitRegistration(
        string id,
        CustomTraitDefinition definition,
        _WI icon,
        byte tier,
        TraitSpecificationEffect[] effects,
        DynamicStringMapping.TextMappingValues name,
        DynamicStringMapping.TextMappingValues description)
    {
        Id = id;
        Definition = definition;
        Icon = icon;
        Tier = tier;
        Effects = effects;
        Name = name;
        Description = description;
    }
}