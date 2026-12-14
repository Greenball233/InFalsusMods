using System.Runtime.Serialization;
using _K;
using ifapp.Game.Data;
using ifapp.Game.NovelEngine.Model;
using InFalsusCustomResourcesPatcher.Data.Common;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace InFalsusCustomResourcesPatcher.Data.Encounters;

/// <summary>
/// Encounters 目录中单个自定义遭遇的 JSON 定义（纯数据）。
///
/// 只描述“要在原版遭遇基础上改什么”；模板解析、字段校验和
/// <see cref="CustomEncounterRegistration"/> 的装配由 <see cref="CustomEncounterUtil"/> 负责。
/// </summary>
[Serializable]
public sealed class CustomEncounterDefinition
{
    public string Id { get; set; }

    [JsonConverter(typeof(LocalizedTextJsonValueConverter))]
    public DynamicStringMapping.TextMappingValues Name { get; set; }

    [JsonConverter(typeof(LocalizedTextJsonValueConverter))]
    public DynamicStringMapping.TextMappingValues OpponentName { get; set; }

    /// <summary>用于复制角色 / 姿势 / 服装 / 表情 / Bind / 卡牌的模板遭遇。0 表示自动选择。</summary>
    public int TemplateEncounterId { get; set; }

    /// <summary>
    /// 遭遇类型。字符串只接受小写 "connect" / "reflect"，
    /// 也接受数字 0 / 1。省略时沿用模板。
    /// </summary>
    [JsonConverter(typeof(EncounterTypeJsonConverter))]
    public _Kh? Type { get; set; }

    public int? ChronologicalIndex { get; set; }

    /// <summary>
    /// 可选。省略时复制模板遭遇的三张 LootTable；
    /// 无论是否填写，代码都会把三张表与遭遇使用同一个新下标同步追加。
    /// 显式写空表则使用空掉落。
    /// </summary>
    public CustomEncounterLootTableDefinition LootTable { get; set; }

    public int? BaseRolls { get; set; }

    public int? DifficultyRating { get; set; }

    /// <summary>
    /// 玩家侧外观。省略时复制模板；填写时只覆盖显式给出的字段。
    /// </summary>
    public CustomEncounterAppearance Player { get; set; }

    /// <summary>
    /// 对手侧外观。省略时复制模板；填写时只覆盖显式给出的字段。
    /// </summary>
    public CustomEncounterAppearance Opponent { get; set; }

    /// <summary>
    /// 最多 5 张敌方卡。null 项表示沿用模板对应位置的卡。
    /// 不填或为空数组时全部沿用模板。
    /// </summary>
    public List<CustomEncounterCardDefinition> Cards { get; set; }

    [OnDeserialized]
    private void OnDeserialized(StreamingContext context)
    {
        Cards ??= new List<CustomEncounterCardDefinition>();
    }
}

/// <summary>单侧（玩家 / 对手）外观。未填字段沿用模板；reflect 时按规则镜像。</summary>
[Serializable]
public sealed class CustomEncounterAppearance
{
    public CharacterIdentifier? Character { get; set; }

    public CharacterPose? Pose { get; set; }

    public CharacterOutfitPart? Outfit { get; set; }

    public CharacterExpression? Expression { get; set; }

    public BindType? Bind { get; set; }
}

/// <summary>单张敌方卡覆盖。</summary>
[Serializable]
public sealed class CustomEncounterCardDefinition
{
    /// <summary>原版基础卡 Id。不填则沿用模板卡。</summary>
    public int? CardBaseId { get; set; }
    
    public JToken Color { get; set; }

    public double? Power { get; set; }

    public double? Fortitude { get; set; }

    public int? RangeStart { get; set; }

    public int? RangeEnd { get; set; }

    /// <summary>最多 3 个 Trait；数字只接受原版 TraitId，字符串接受自定义 Trait 字符串 Id。</summary>
    public List<JToken> Traits { get; set; }
}

/// <summary>
/// 与自定义遭遇一起追加的三张 LootTable。
/// 三张表会使用和遭遇相同的数字 Id 作为 LootTableIndex。
/// </summary>
[Serializable]
public sealed class CustomEncounterLootTableDefinition
{
    public List<CustomLootIotaRow> IotaRows { get; set; } = new();

    public List<CustomLootTraitRow> TraitRows { get; set; } = new();

    public List<CustomLootFirstClearRow> FirstClearRows { get; set; } = new();

    [OnDeserialized]
    private void OnDeserialized(StreamingContext context)
    {
        IotaRows ??= new List<CustomLootIotaRow>();
        TraitRows ??= new List<CustomLootTraitRow>();
        FirstClearRows ??= new List<CustomLootFirstClearRow>();
    }
}

/// <summary>对应 <see cref="LootIotaTableRow"/>。</summary>
[Serializable]
public sealed class CustomLootIotaRow
{
    public int Weight { get; set; }

    public int IotaId { get; set; }

    public int MinPotency { get; set; }

    public int MaxPotency { get; set; }

    /// <summary>该 iota 额外带几条 Trait，通常 0..3。</summary>
    public int TraitRolls { get; set; }

    /// <summary>
    /// 可选。不填时默认指向本次新增的 LootTraitTable 下标；
    /// 显式填写时必须是一个最终有效的 lootTraitTables 下标。
    /// </summary>
    public int? TraitTableIndex { get; set; }
}

/// <summary>对应 <see cref="LootTraitTableRow"/>。</summary>
[Serializable]
public sealed class CustomLootTraitRow
{
    public int Weight { get; set; }

    /// <summary>数字只接受原版 TraitId，字符串接受自定义 Trait 字符串 Id。</summary>
    public JToken TraitId { get; set; }
}

/// <summary>对应 <see cref="LootFirstClearTableRow"/>。</summary>
[Serializable]
public sealed class CustomLootFirstClearRow
{
    public int Count { get; set; }

    public int IotaId { get; set; }

    public int Potency { get; set; }

    public JToken TraitId1 { get; set; }

    public JToken TraitId2 { get; set; }

    public JToken TraitId3 { get; set; }
}

/// <summary>
/// EncounterDetail.Type：
/// connect = 0（对手是其他角色），reflect = 1（对手是玩家角色的镜像）。
/// 字符串只接受小写，数字只接受 0 / 1。
/// </summary>
public sealed class EncounterTypeJsonConverter : JsonConverter
{
    public override bool CanConvert(Type objectType)
        => objectType == typeof(_Kh) || objectType == typeof(_Kh?);

    public override object ReadJson(
        JsonReader reader,
        Type objectType,
        object existingValue,
        JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null)
            return null;

        if (reader.TokenType == JsonToken.Integer)
        {
            long raw = Convert.ToInt64(reader.Value);
            return raw switch
            {
                0 => _Kh._rAb,
                1 => _Kh._RAb,
                _ => throw new JsonSerializationException(
                    $"Type 数字只能是 0 / 1，当前为 {raw}")
            };
        }

        if (reader.TokenType == JsonToken.String)
        {
            string value = (string)reader.Value;
            return value switch
            {
                "connect" => _Kh._rAb,
                "reflect" => _Kh._RAb,
                _ => throw new JsonSerializationException(
                    $"Type 字符串只允许小写 \"connect\" / \"reflect\"，当前为 \"{value}\"")
            };
        }

        throw new JsonSerializationException(
            $"Type 必须是 \"connect\" / \"reflect\" 或 0 / 1，当前为 {reader.TokenType}");
    }

    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
    {
        if (value is not _Kh type)
        {
            writer.WriteNull();
            return;
        }

        writer.WriteValue(type == _Kh._RAb ? "reflect" : "connect");
    }
}
