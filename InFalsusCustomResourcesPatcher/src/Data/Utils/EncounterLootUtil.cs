using ifapp.Game.Data;
using ifapp.Game.Data.Crafting;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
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
        if (enc == null)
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

        var enc = DataAccess._hAb;
        if (enc == null)
            return false;

        return enc._bmA(encounterId, out id);
    }

    public static string GetEncounterStringId(int encounterId)
    {
        var enc = DataAccess._hAb;
        if (enc == null)
            return null;

        var id = new EncounterId { Value = encounterId };
        if (!enc._YLA(id))
            return null;

        return enc._AmA(id);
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