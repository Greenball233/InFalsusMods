using System.Globalization;
using _K;
using ifapp.Game.Data;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InFalsusCustomResourcesPatcher.Data.Traits;
using InFalsusCustomResourcesPatcher.Data.Utils;
using MemoryPack;
using Il2CppDictionary = Il2CppSystem.Collections.Generic.Dictionary<string, string>;

namespace InFalsusCustomResourcesPatcher.Data.Encounters;

/// <summary>
/// 自定义遭遇的 Id 管理、持久化与原版数据注入。
///
/// 职责：
/// - 记录原版 EncounterDetails.encounterDetails 的长度，区分原版 / 自定义下标；
/// - 持久化并分配自定义遭遇字符串 Id -> 数组下标；
/// - 把调用方构造好的 <see cref="CustomEncounterRegistration"/> 直接写入
///   EncounterDetails.encounterDetails / encounterIds，并重建 _PAb；
/// - 写入遭遇名 / 对手名 DynamicStringMapping。
///
/// 只负责“注册与插入”；模板复制、JSON 解析、字段校验等构造逻辑在
/// <see cref="CustomEncounterUtil"/>。
/// </summary>
public static class EncounterIdRegistry
{
    private const string SaveFileName = "custom_encounters.sav";
    private const string TempSaveFileName = "custom_encounters_temp.sav";

    // EncounterDetails._bmA 会把 Array.IndexOf 的结果强转 ushort，
    // 因此超过 ushort.MaxValue 的下标无法按字符串查回。
    private const int MaxEncounterId = ushort.MaxValue;

    private static readonly object Sync = new();

    private static readonly Dictionary<string, int> EncounterIds = new(StringComparer.Ordinal);
    private static bool _loaded;
    private static bool _dirty;

    private static readonly Dictionary<string, int> ActiveCustomEncounterIds =
        new(StringComparer.Ordinal);

    private static readonly Dictionary<string, CustomEncounterRegistration> ActiveRegistrations =
        new(StringComparer.Ordinal);

    private static int _baseEncounterCount = -1;
    private static int _baseLootIotaCount;
    private static int _baseLootTraitCount;
    private static int _baseLootFirstClearCount;
    private static IntPtr _capturedDetailsPtr = IntPtr.Zero;
    private static IntPtr _capturedArrayPtr = IntPtr.Zero;
    private static IntPtr _appliedArrayPtr = IntPtr.Zero;
    private static bool _baseEncounterCountMissingLogged;

    /// <summary>本次运行实际注入的自定义遭遇字符串 Id -> 数组下标。</summary>
    public static IReadOnlyDictionary<string, int> CustomEncounterIds
    {
        get
        {
            lock (Sync)
                return new Dictionary<string, int>(ActiveCustomEncounterIds, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// 原版 encounterDetails 的长度（不含）。未初始化时返回 -1 并报错。
    /// 必须在任何自定义遭遇注入之前调用 <see cref="CaptureVanillaEncounters"/>。
    /// </summary>
    public static int BaseEncounterCount
    {
        get
        {
            if (_baseEncounterCount >= 0)
                return _baseEncounterCount;

            if (!_baseEncounterCountMissingLogged)
            {
                _baseEncounterCountMissingLogged = true;
                Plugin.Instance?.Log.LogError(
                    "原版 Encounter 数量尚未初始化：请等待 AssetLoad 完成后再使用 EncounterIdRegistry");
            }

            return -1;
        }
    }

    /// <summary>
    /// 在 encounterDetails 数组被扩容之前记录原版上界。
    /// 由 AssetLoadListener 在通知其他监听器前显式调用。
    /// </summary>
    internal static void CaptureVanillaEncounters()
    {
        EncounterDetails details = ResourcesUtil.EncounterDetails;
        if (details?.encounterDetails == null)
            return;

        IntPtr detailsPtr = IL2CPP.Il2CppObjectBaseToPtr(details);
        IntPtr arrayPtr = IL2CPP.Il2CppObjectBaseToPtr(details.encounterDetails);
        int currentLength = details.encounterDetails.Length;

        if (_baseEncounterCount >= 0)
        {
            if (arrayPtr == _capturedArrayPtr && currentLength == _baseEncounterCount)
                return;

            if (arrayPtr == _appliedArrayPtr && currentLength > _baseEncounterCount)
                return;

            if (detailsPtr == _capturedDetailsPtr && currentLength > _baseEncounterCount)
                return;
        }

        _baseEncounterCount = currentLength;

        GameData gameData = ResourcesUtil.GameData;
        _baseLootIotaCount = gameData?.lootIotaTables?.Length ?? 0;
        _baseLootTraitCount = gameData?.lootTraitTables?.Length ?? 0;
        _baseLootFirstClearCount = gameData?.lootFirstClearTables?.Length ?? 0;

        _capturedDetailsPtr = detailsPtr;
        _capturedArrayPtr = arrayPtr;
        _baseEncounterCountMissingLogged = false;
    }

    /// <summary>
    /// 自定义内容可以使用的第一个下标。
    /// Encounter 与三张 LootTable 共用同一个下标空间，因此取四者原版长度的最大值，
    /// 避免新遭遇的 LootTableIndex 落在已有 LootTable 上。
    /// </summary>
    private static int CustomIdFloor()
    {
        if (_baseEncounterCount <= 0)
            return -1;

        return Math.Max(
            Math.Max(_baseEncounterCount, _baseLootIotaCount),
            Math.Max(_baseLootTraitCount, _baseLootFirstClearCount));
    }

    public static bool IsVanillaEncounterId(int encounterId)
        => encounterId > 0 && encounterId < BaseEncounterCount;

    public static bool IsCustomEncounterId(int encounterId)
    {
        int floor = CustomIdFloor();
        return floor > 0 && encounterId >= floor && encounterId <= MaxEncounterId;
    }

    /// <summary>
    /// 确保已经读取独立存档。返回 false 表示存档目录/文件暂时不可用，
    /// 调用方不应把当前空表当成“没有自定义遭遇”。
    /// </summary>
    internal static bool TryEnsureLoaded()
    {
        lock (Sync)
        {
            EnsureLoaded();
            return _loaded;
        }
    }

    public static bool TryGet(string encounterId, out int numericId)
    {
        lock (Sync)
        {
            EnsureLoaded();
            return EncounterIds.TryGetValue(encounterId, out numericId);
        }
    }

    internal static void Set(string encounterId, int numericId, bool save = true)
    {
        if (string.IsNullOrWhiteSpace(encounterId) || numericId < 0)
            return;

        lock (Sync)
        {
            EnsureLoaded();

            if (!EncounterIds.TryGetValue(encounterId, out int old) || old != numericId)
            {
                EncounterIds[encounterId] = numericId;
                _dirty = true;
            }

            if (save)
                SaveIfDirty();
        }
    }

    public static IReadOnlyDictionary<string, int> Snapshot()
    {
        lock (Sync)
        {
            EnsureLoaded();
            return new Dictionary<string, int>(EncounterIds, StringComparer.Ordinal);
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

    /// <summary>
    /// 字符串 Id -> 本次运行已注入的数字 Id。
    /// 未注入时会回退到持久化映射；两者都必须落在自定义范围内。
    /// </summary>
    public static bool TryGetCustomEncounterId(string customEncounterId, out int encounterId)
    {
        encounterId = 0;
        if (string.IsNullOrWhiteSpace(customEncounterId))
            return false;

        string normalized = customEncounterId.Trim();
        if (!CustomIdUtil.IsValid(normalized, out string reason))
        {
            Plugin.Instance?.Log.LogError(
                $"自定义遭遇 Id \"{customEncounterId}\" 不合法：{reason}");
            return false;
        }

        lock (Sync)
        {
            if (ActiveCustomEncounterIds.TryGetValue(normalized, out encounterId) &&
                IsUsableCustomId(encounterId))
            {
                return true;
            }

            EnsureLoaded();
            if (!EncounterIds.TryGetValue(normalized, out int mapped) ||
                !IsUsableCustomId(mapped))
            {
                encounterId = 0;
                return false;
            }

            encounterId = mapped;
            return true;
        }
    }

    public static int GetCustomEncounterId(string customEncounterId)
    {
        if (!TryGetCustomEncounterId(customEncounterId, out int encounterId))
            throw new ArgumentException($"找不到自定义遭遇 \"{customEncounterId}\"");

        return encounterId;
    }

    /// <summary>
    /// 自定义遭遇的 EncounterId 同时也是三张 LootTable 的 LootTableIndex。
    /// </summary>
    public static bool TryGetCustomLootTableIndex(string customEncounterId, out int lootTableIndex)
    {
        if (!TryGetCustomEncounterId(customEncounterId, out lootTableIndex))
        {
            lootTableIndex = 0;
            return false;
        }

        return true;
    }

    public static int GetCustomLootTableIndex(string customEncounterId)
    {
        if (!TryGetCustomLootTableIndex(customEncounterId, out int lootTableIndex))
            throw new ArgumentException($"找不到自定义遭遇 \"{customEncounterId}\"");

        return lootTableIndex;
    }

    /// <summary>
    /// 添加或替换一个已经构造好的自定义遭遇，同时保留当前已注入的其他项。
    /// JSON 加载路径请使用 <see cref="RefreshCustomEncounters"/>。
    /// </summary>
    public static bool AddOrReplace(CustomEncounterRegistration registration)
    {
        lock (Sync)
        {
            if (string.IsNullOrWhiteSpace(registration.StringId))
                return false;

            var registrations = ActiveRegistrations.Values
                .Where(r => !string.Equals(
                    r.StringId, registration.StringId, StringComparison.Ordinal))
                .ToList();

            registrations.Add(registration);
            return RefreshCustomEncounters(registrations);
        }
    }

    /// <summary>
    /// 批量应用本次运行加载的自定义遭遇。
    ///
    /// 调用方提供的 <see cref="CustomEncounterRegistration.Detail"/> 只需填好除 Id 以外的字段；
    /// Id / 数组下标由本类分配并写回。已存在且合法的映射会被复用，新增项从原版上界之后追加。
    /// </summary>
    internal static bool RefreshCustomEncounters(
        IReadOnlyList<CustomEncounterRegistration> registrations)
    {
        lock (Sync)
        {
            if (_baseEncounterCount <= 0)
            {
                Plugin.Instance?.Log.LogError(
                    "原版 Encounter 数量尚未初始化：自定义遭遇必须在 AssetLoad 完成后刷新");
                return false;
            }

            if (!TryEnsureLoaded())
            {
                Plugin.Instance?.Log.LogError(
                    "自定义遭遇存档尚未就绪，无法读取字符串 Id -> 数字 Id 映射");
                return false;
            }

            EncounterDetails details = ResourcesUtil.EncounterDetails;
            if (details?.encounterDetails == null)
                return false;

            GameData gameData = ResourcesUtil.GameData;
            if (gameData == null)
                return false;

            foreach (CustomEncounterRegistration registration in registrations)
            {
                if (registration.LootTable.IsValid)
                    continue;

                Plugin.Instance?.Log.LogError(
                    $"自定义遭遇 \"{registration.StringId}\" 缺少 LootTable；" +
                    "三张 LootTable 必须与遭遇同步追加");
                return false;
            }

            Dictionary<string, int> oldMapping = new(Snapshot(), StringComparer.Ordinal);
            Dictionary<string, int> assigned = AssignIds(registrations, oldMapping);

            ApplyToEncounterDetails(details, gameData, registrations, assigned);
            ApplyTranslations(registrations, assigned);

            foreach (KeyValuePair<string, int> pair in assigned)
                Set(pair.Key, pair.Value, save: false);
            Save();

            ActiveCustomEncounterIds.Clear();
            ActiveRegistrations.Clear();
            foreach (KeyValuePair<string, int> pair in assigned)
                ActiveCustomEncounterIds[pair.Key] = pair.Value;
            foreach (CustomEncounterRegistration registration in registrations)
                ActiveRegistrations[registration.StringId] = registration;

            return true;
        }
    }

    private static Dictionary<string, int> AssignIds(
        IReadOnlyList<CustomEncounterRegistration> registrations,
        Dictionary<string, int> oldMapping)
    {
        var assigned = new Dictionary<string, int>(StringComparer.Ordinal);
        var used = new HashSet<int>(oldMapping.Values.Where(IsUsableCustomId));
        var taken = new HashSet<int>();

        foreach (CustomEncounterRegistration registration in registrations
                     .OrderBy(r => r.StringId, StringComparer.Ordinal))
        {
            if (oldMapping.TryGetValue(registration.StringId, out int oldId) &&
                IsUsableCustomId(oldId) &&
                taken.Add(oldId))
            {
                assigned[registration.StringId] = oldId;
            }
        }

        foreach (CustomEncounterRegistration registration in registrations
                     .OrderBy(r => r.StringId, StringComparer.Ordinal))
        {
            if (assigned.ContainsKey(registration.StringId))
                continue;

            int next = NextFreeId(used);
            assigned[registration.StringId] = next;
            used.Add(next);
            taken.Add(next);
        }

        return assigned;
    }

    private static bool IsUsableCustomId(int id)
    {
        int floor = CustomIdFloor();
        return floor > 0 && id >= floor && id <= MaxEncounterId;
    }

    private static int NextFreeId(HashSet<int> used)
    {
        int next = CustomIdFloor();
        foreach (int value in used)
        {
            if (value >= next)
                next = value + 1;
        }

        while (used.Contains(next))
            next++;

        if (next > MaxEncounterId)
            throw new InvalidOperationException("自定义遭遇数字 Id 已超过 ushort 上限");

        return next;
    }

    private static void ApplyToEncounterDetails(
        EncounterDetails details,
        GameData gameData,
        IReadOnlyList<CustomEncounterRegistration> registrations,
        Dictionary<string, int> assigned)
    {
        int floor = CustomIdFloor();

        int maxId = floor - 1;
        foreach (int id in assigned.Values)
            maxId = Math.Max(maxId, id);

        int length = Math.Max(floor, maxId + 1);

        // Encounter
        Il2CppStructArray<EncounterDetail> currentDetails = details.encounterDetails;
        int vanillaEncounterLength = Math.Min(
            _baseEncounterCount, currentDetails?.Length ?? 0);

        var encounterDetails = new EncounterDetail[length];
        for (int i = 0; i < vanillaEncounterLength; i++)
            encounterDetails[i] = currentDetails[i];

        var encounterIds = new Il2CppStringArray(length);
        Il2CppStringArray currentIds = details.encounterIds;
        for (int i = 0; i < vanillaEncounterLength; i++)
            encounterIds[i] = currentIds != null && i < currentIds.Length ? currentIds[i] : null;

        // LootTable 三张表与 Encounter 保持同下标。
        LootIotaTable[] iotaTables = ExpandLootIotaTables(gameData.lootIotaTables, length);
        LootTraitTable[] traitTables = ExpandLootTraitTables(gameData.lootTraitTables, length);
        LootFirstClearTable[] firstClearTables =
            ExpandLootFirstClearTables(gameData.lootFirstClearTables, length);

        foreach (CustomEncounterRegistration registration in registrations
                     .OrderBy(r => r.StringId, StringComparer.Ordinal))
        {
            if (!assigned.TryGetValue(registration.StringId, out int id))
                continue;

            EncounterDetail detail = registration.Detail;
            detail.Id = new EncounterId { Value = id };
            detail.LootTableIndex = id;

            encounterDetails[id] = detail;
            encounterIds[id] = registration.StringId;

            iotaTables[id] = CreateLootIotaTable(registration.LootTable, id, length);
            traitTables[id] = CreateLootTraitTable(registration.LootTable);
            firstClearTables[id] = CreateLootFirstClearTable(registration.LootTable);
        }

        details.encounterDetails = encounterDetails;
        details.encounterIds = encounterIds;

        gameData.lootIotaTables = iotaTables;
        gameData.lootTraitTables = traitTables;
        gameData.lootFirstClearTables = firstClearTables;

        details.OnAfterDeserialize();

        _appliedArrayPtr = IL2CPP.Il2CppObjectBaseToPtr(details.encounterDetails);
    }

    private static LootIotaTable[] ExpandLootIotaTables(
        Il2CppReferenceArray<LootIotaTable> current,
        int length)
    {
        var result = new LootIotaTable[length];
        int copy = Math.Min(_baseLootIotaCount, current?.Length ?? 0);

        for (int i = 0; i < copy; i++)
            result[i] = current[i];

        for (int i = copy; i < length; i++)
            result[i] = CreateEmptyLootIotaTable();

        return result;
    }

    private static LootTraitTable[] ExpandLootTraitTables(
        Il2CppReferenceArray<LootTraitTable> current,
        int length)
    {
        var result = new LootTraitTable[length];
        int copy = Math.Min(_baseLootTraitCount, current?.Length ?? 0);

        for (int i = 0; i < copy; i++)
            result[i] = current[i];

        for (int i = copy; i < length; i++)
            result[i] = CreateEmptyLootTraitTable();

        return result;
    }

    private static LootFirstClearTable[] ExpandLootFirstClearTables(
        Il2CppReferenceArray<LootFirstClearTable> current,
        int length)
    {
        var result = new LootFirstClearTable[length];
        int copy = Math.Min(_baseLootFirstClearCount, current?.Length ?? 0);

        for (int i = 0; i < copy; i++)
            result[i] = current[i];

        for (int i = copy; i < length; i++)
            result[i] = CreateEmptyLootFirstClearTable();

        return result;
    }

    private static LootIotaTable CreateEmptyLootIotaTable()
        => new()
        {
            TotalWeight = 0,
            Rows = new LootIotaTableRow[0]
        };

    private static LootTraitTable CreateEmptyLootTraitTable()
        => new()
        {
            TotalWeight = 0,
            Rows = new LootTraitTableRow[0]
        };

    private static LootFirstClearTable CreateEmptyLootFirstClearTable()
        => new()
        {
            Rows = new LootFirstClearTableRow[0]
        };

    private static LootIotaTable CreateLootIotaTable(
        CustomLootTableRegistration lootTable,
        int lootTableIndex,
        int lootTableLength)
    {
        LootIotaTableRow[] rows =
            (LootIotaTableRow[])lootTable.IotaRows.Clone();

        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].TraitTableIndex < 0)
            {
                rows[i].TraitTableIndex = lootTableIndex;
            }
            else if (rows[i].TraitTableIndex >= lootTableLength)
            {
                throw new ArgumentException(
                    $"IotaRows[{i}].TraitTableIndex {rows[i].TraitTableIndex} " +
                    $"超出最终的 lootTraitTables 长度 {lootTableLength}");
            }
        }

        return new LootIotaTable
        {
            TotalWeight = lootTable.IotaTotalWeight,
            Rows = rows
        };
    }

    private static LootTraitTable CreateLootTraitTable(
        CustomLootTableRegistration lootTable)
        => new()
        {
            TotalWeight = lootTable.TraitTotalWeight,
            Rows = (LootTraitTableRow[])lootTable.TraitRows.Clone()
        };

    private static LootFirstClearTable CreateLootFirstClearTable(
        CustomLootTableRegistration lootTable)
        => new()
        {
            Rows = (LootFirstClearTableRow[])lootTable.FirstClearRows.Clone()
        };

    private static void ApplyTranslations(
        IReadOnlyList<CustomEncounterRegistration> registrations,
        Dictionary<string, int> assigned)
    {
        DynamicStringMapping mapping = ResourcesUtil.DynamicStringMapping;
        if (mapping == null)
            return;

        foreach (CustomEncounterRegistration registration in registrations)
        {
            if (!assigned.TryGetValue(registration.StringId, out int id))
                continue;

            var encounterId = new EncounterId { Value = id };
            mapping.encounterIdTypeMapping
                .AddOrSet(encounterId, registration.StringId, registration.Name);
            mapping.encounterOpponentNameTypeMapping
                .AddOrSet(encounterId, registration.StringId, registration.OpponentName);
        }
    }

    // ---------------- Persistence (game save format / location) ----------------

    private static void EnsureLoaded()
    {
        if (_loaded)
            return;

        if (!TryLoadFromSave(out Dictionary<string, int> mapping))
            return;

        EncounterIds.Clear();
        foreach (KeyValuePair<string, int> pair in mapping)
            EncounterIds[pair.Key] = pair.Value;

        _loaded = true;
    }

    private static void SaveIfDirty()
    {
        if (!_dirty || !_loaded)
            return;

        if (!SaveToSaveFile(EncounterIds))
            return;

        _dirty = false;
    }

    private static bool TryGetSaveDirectory(out string directory)
    {
        directory = null;

        _NH save = SaveUtil.Instance;
        if (save == null)
            return false;

        _NH._OH<SingleFileSaveDataV2> container = save._DEb;
        if (container == null)
            return false;

        string fullPath = container._JEb;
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

            var il2cppBytes = new Il2CppStructArray<byte>(bytes.Length);
            for (int i = 0; i < bytes.Length; i++)
                il2cppBytes[i] = bytes[i];

            var span = new Il2CppSystem.ReadOnlySpan<byte>(il2cppBytes);
            SingleFileSaveDataV2 save =
                MemoryPackSerializer.Deserialize<SingleFileSaveDataV2>(span, _NH._dEb);

            GeneralSaveStateV5 general = save?.GeneralSaveState;
            Il2CppDictionary values = general?.StoryChoiceToResult;
            if (values == null)
                return true;

            int count = values.Count;
            var keys = new Il2CppStringArray(count);
            values.Keys.CopyTo(keys, 0);

            for (int i = 0; i < count; i++)
            {
                string key = keys[i];
                if (!CustomIdUtil.IsValid(key, out _))
                    continue;

                if (!values.TryGetValue(key, out string value))
                    continue;

                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int numericId) ||
                    numericId <= 0 ||
                    numericId > MaxEncounterId)
                    continue;

                mapping[key] = numericId;
            }

            return true;
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError($"读取自定义遭遇存档失败: {e.Message}");
            return false;
        }
    }

    private static bool SaveToSaveFile(IReadOnlyDictionary<string, int> mapping)
    {
        if (!TryGetSaveDirectory(out string directory))
        {
            Plugin.Instance?.Log.LogError("无法确定游戏存档目录，自定义遭遇 Id 映射未能保存");
            return false;
        }

        try
        {
            SingleFileSaveDataV2 save = SingleFileSaveDataV2.CreateDefault();
            if (save == null)
                return false;

            GeneralSaveStateV5 general = save.GeneralSaveState;
            var values = new Il2CppDictionary();
            foreach (KeyValuePair<string, int> pair in mapping)
            {
                if (!CustomIdUtil.IsValid(pair.Key, out _) ||
                    pair.Value <= 0 ||
                    pair.Value > MaxEncounterId)
                    continue;

                values.Add(pair.Key, pair.Value.ToString(CultureInfo.InvariantCulture));
            }

            general.StoryChoiceToResult = values;
            save.GeneralSaveState = general;

            Il2CppStructArray<byte> data = MemoryPackSerializer.Serialize(ref save, _NH._dEb);
            byte[] bytes = new byte[data.Length];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = data[i];

            string path = Path.Combine(directory, SaveFileName);
            string temp = Path.Combine(directory, TempSaveFileName);
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, true);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError($"保存自定义遭遇存档失败: {e.Message}");
            return false;
        }
    }
}

/// <summary>
/// 已经构造好的自定义遭遇注册请求。
/// 由 <see cref="CustomEncounterUtil"/> 从 JSON + 模板装配，交给
/// <see cref="EncounterIdRegistry"/> 分配 Id 并直接插入 EncounterDetails。
/// </summary>
public readonly struct CustomEncounterRegistration
{
    public string StringId { get; }

    /// <summary>Id 字段由注册表在插入时填写。</summary>
    public EncounterDetail Detail { get; }

    public DynamicStringMapping.TextMappingValues Name { get; }

    public DynamicStringMapping.TextMappingValues OpponentName { get; }

    /// <summary>
    /// 与遭遇同下标追加的三张 LootTable。
    /// 代码层面必填：JSON 省略 LootTable 时由 CustomEncounterUtil 复制模板数据。
    /// </summary>
    public CustomLootTableRegistration LootTable { get; }

    public CustomEncounterRegistration(
        string stringId,
        EncounterDetail detail,
        DynamicStringMapping.TextMappingValues name,
        DynamicStringMapping.TextMappingValues opponentName,
        CustomLootTableRegistration lootTable)
    {
        StringId = stringId;
        Detail = detail;
        Name = name;
        OpponentName = opponentName;
        LootTable = lootTable;
    }
}

/// <summary>
/// 已经构造好的三张 LootTable 行数据。
/// 实际写入时由 <see cref="EncounterIdRegistry"/> 使用与 Encounter 相同的下标，
/// 并把 IotaRows 中未指定的 TraitTableIndex 填成该下标。
/// </summary>
public readonly struct CustomLootTableRegistration
{
    public LootIotaTableRow[] IotaRows { get; }

    public int IotaTotalWeight { get; }

    public LootTraitTableRow[] TraitRows { get; }

    public int TraitTotalWeight { get; }

    public LootFirstClearTableRow[] FirstClearRows { get; }

    public bool IsValid =>
        IotaRows != null &&
        TraitRows != null &&
        FirstClearRows != null;

    public CustomLootTableRegistration(
        LootIotaTableRow[] iotaRows,
        int iotaTotalWeight,
        LootTraitTableRow[] traitRows,
        int traitTotalWeight,
        LootFirstClearTableRow[] firstClearRows)
    {
        IotaRows = iotaRows;
        IotaTotalWeight = iotaTotalWeight;
        TraitRows = traitRows;
        TraitTotalWeight = traitTotalWeight;
        FirstClearRows = firstClearRows;
    }
}
