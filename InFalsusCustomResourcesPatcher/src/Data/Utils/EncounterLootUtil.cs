using ifapp.Game.Data;
using ifapp.Game.Data.Crafting;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InFalsusCustomResourcesPatcher.Data.Encounters;
using Debug = UnityEngine.Debug;

namespace InFalsusCustomResourcesPatcher.Data.Utils;

/// <summary>
/// Encounter / LootIotaTable / LootTraitTable 的原结构访问。
/// </summary>
public static class EncounterLootUtil
{
    // ---------- Encounter ----------

    public static bool TryGetEncounter(int encounterId, out EncounterDetail detail)
    {
        detail = default;
        EncounterId packed = new EncounterId(encounterId);
        if (!packed.IsValid())
            return false;

        var enc = ResourcesUtil.EncounterDetails;
        if (enc?.encounterDetails == null)
            return false;

        if ((uint)encounterId >= (uint)enc.encounterDetails.Length)
            return false;

        detail = enc.encounterDetails[encounterId];
        return true;
    }

    public static EncounterDetail GetEncounter(int encounterId)
    {
        if (!TryGetEncounter(encounterId, out var detail)) Debug.LogError("无法找到Encounter: " + encounterId);
        return detail;
    }

    public static bool TryGetEncounter(string encounterId, out EncounterId id)
    {
        id = default;

        var enc = DataAccess._FKb;
        if (enc == null)
            return false;

        return enc._sYA(encounterId, out id);
    }

    public static string GetEncounterStringId(int encounterId)
    {
        var enc = DataAccess._FKb;
        if (enc == null)
            return null;

        var id = new EncounterId { Value = encounterId };
        if (!enc._PYA(id))
            return null;

        return enc._RYA(id);
    }

    // ---------- LootIotaTable ----------

    public static LootIotaTable GetLootTable(in EncounterDetail detail)
    {
        return GetLootTable(detail.LootTableIndex);
    }

    public static LootIotaTable GetLootTable(int lootTableId)
    {
        var tables = ResourcesUtil.GameData.lootIotaTables;
        if (tables == null)
            return null;

        if ((uint)lootTableId >= (uint)tables.Length)
            return null;

        return tables[lootTableId];
    }

    public static Il2CppStructArray<LootIotaTableRow> GetLootRows(int encounterId)
    {
        if (TryGetEncounter(encounterId, out var detail))
        {
            return GetLootTable(detail)?.Rows;
        }

        return null;
    }

    public static bool TryGetLootRow(
        int encounterId,
        int rowIndex,
        out LootIotaTableRow row)
    {
        row = default;

        var rows = GetLootRows(encounterId);
        if (rows == null || (uint)rowIndex >= (uint)rows.Length)
            return false;

        row = rows[rowIndex];
        return true;
    }

    /// <summary>按遭遇取它的 LootIotaTable（内部使用 EncounterDetail.LootTableIndex）。</summary>
    public static bool TryGetLootTableForEncounter(int encounterId, out LootIotaTable table)
    {
        table = null;
        if (!TryGetEncounter(encounterId, out EncounterDetail detail))
            return false;

        table = GetLootTable(detail.LootTableIndex);
        return table != null;
    }

    public static bool TryGetLootTableForEncounter(string encounterId, out LootIotaTable table)
    {
        table = null;
        if (!TryResolveEncounterId(encounterId, out EncounterId id))
            return false;

        return TryGetLootTableForEncounter(id.Value, out table);
    }

    public static LootIotaTable GetLootTableForEncounter(int encounterId)
    {
        if (!TryGetLootTableForEncounter(encounterId, out LootIotaTable table))
            Debug.LogError("无法找到 Encounter 的 LootTable: " + encounterId);

        return table;
    }

    public static LootIotaTable GetLootTableForEncounter(string encounterId)
    {
        if (!TryGetLootTableForEncounter(encounterId, out LootIotaTable table))
            Debug.LogError("无法找到 Encounter 的 LootTable: " + encounterId);

        return table;
    }

    /// <summary>
    /// 按统一的 LootTableIndex 同时取出三张表。
    /// 自定义遭遇的三张表与原版使用同一索引空间。
    /// </summary>
    public static bool TryGetLootTables(
        int lootTableIndex,
        out LootIotaTable iotaTable,
        out LootTraitTable traitTable,
        out LootFirstClearTable firstClearTable)
    {
        iotaTable = GetLootTable(lootTableIndex);
        traitTable = GetTraitTable(lootTableIndex);
        firstClearTable = GetFirstClearTable(lootTableIndex);

        return iotaTable != null && traitTable != null && firstClearTable != null;
    }

    public static bool TryGetLootTables(
        int lootTableIndex,
        out EncounterLootTables tables)
    {
        tables = default;
        if (!TryGetLootTables(
                lootTableIndex,
                out LootIotaTable iotaTable,
                out LootTraitTable traitTable,
                out LootFirstClearTable firstClearTable))
        {
            return false;
        }

        tables = new EncounterLootTables(iotaTable, traitTable, firstClearTable);
        return true;
    }

    public static bool TryGetLootTablesForEncounter(
        int encounterId,
        out EncounterLootTables tables)
    {
        tables = default;
        if (!TryGetEncounter(encounterId, out EncounterDetail detail))
            return false;

        return TryGetLootTables(detail.LootTableIndex, out tables);
    }

    public static bool TryGetLootTablesForEncounter(
        string encounterId,
        out EncounterLootTables tables)
    {
        tables = default;
        if (!TryResolveEncounterId(encounterId, out EncounterId id))
            return false;

        return TryGetLootTables(id.Value, out tables);
    }

    private static bool TryResolveEncounterId(string encounterId, out EncounterId id)
    {
        if (TryGetEncounter(encounterId, out id))
            return true;

        if (EncounterIdRegistry.CustomEncounterIds.TryGetValue(encounterId, out int numericId))
        {
            id = new EncounterId { Value = numericId };
            return true;
        }

        id = default;
        return false;
    }

    public static EncounterLootTables GetLootTablesForEncounter(int encounterId)
    {
        if (!TryGetLootTablesForEncounter(encounterId, out EncounterLootTables tables))
            Debug.LogError("无法找到 Encounter 的 LootTable: " + encounterId);

        return tables;
    }

    public static EncounterLootTables GetLootTablesForEncounter(string encounterId)
    {
        if (!TryGetLootTablesForEncounter(encounterId, out EncounterLootTables tables))
            Debug.LogError("无法找到 Encounter 的 LootTable: " + encounterId);

        return tables;
    }

    // ---------- LootTraitTable ----------

    public static LootTraitTable GetTraitTable(in LootIotaTableRow row)
    {
        var tables = ResourcesUtil.GameData.lootTraitTables;
        if (tables == null)
            return null;

        int index = row.TraitTableIndex;
        if ((uint)index >= (uint)tables.Length)
            return null;

        return tables[index];
    }

    public static LootTraitTable GetTraitTable(in EncounterDetail encounter)
    {
        return GetTraitTable(encounter.LootTableIndex);
    }

    public static LootTraitTable GetTraitTable(int traitTableIndex)
    {
        var tables = ResourcesUtil.GameData.lootTraitTables;
        if (tables == null || (uint)traitTableIndex >= (uint)tables.Length)
            return null;

        return tables[traitTableIndex];
    }

    public static Il2CppStructArray<LootTraitTableRow> GetTraitRows(
        in LootIotaTableRow row)
    {
        return GetTraitTable(row)?.Rows;
    }

    public static Il2CppStructArray<LootTraitTableRow> GetTraitRows(
        int traitTableIndex)
    {
        return GetTraitTable(traitTableIndex)?.Rows;
    }

    // ---------- LootFirstClearTable ----------

    public static LootFirstClearTable GetFirstClearTable(in EncounterDetail detail)
        => GetFirstClearTable(detail.LootTableIndex);

    public static LootFirstClearTable GetFirstClearTable(int index)
    {
        var tables = ResourcesUtil.GameData.lootFirstClearTables;
        if (tables == null || (uint)index >= (uint)tables.Length)
            return null;

        return tables[index];
    }

    public static Il2CppStructArray<LootFirstClearTableRow> GetFirstClearRows(int index)
    {
        return GetFirstClearTable(index)?.Rows;
    }

    // ---------- IotaDetails ----------

    public static IotaDetails GetIota(ushort iotaId)
    {
        var iotas = ResourcesUtil.RecipeSpecificationDetails.sparseIotas;
        if (iotas == null || (uint)iotaId >= (uint)iotas.Length)
            return null;

        return iotas[iotaId];
    }

    public static IotaDetails GetIota(in LootIotaTableRow row)
        => GetIota(row.IotaId.Value);
}

/// <summary>同一个 LootTableIndex 下的三张表。</summary>
public readonly struct EncounterLootTables
{
    public LootIotaTable IotaTable { get; }

    public LootTraitTable TraitTable { get; }

    public LootFirstClearTable FirstClearTable { get; }

    public bool IsValid =>
        IotaTable != null &&
        TraitTable != null &&
        FirstClearTable != null;

    public EncounterLootTables(
        LootIotaTable iotaTable,
        LootTraitTable traitTable,
        LootFirstClearTable firstClearTable)
    {
        IotaTable = iotaTable;
        TraitTable = traitTable;
        FirstClearTable = firstClearTable;
    }
}