using System.Runtime.Serialization;
using _K;
using ifapp.Game.Data;
using InFalsusCustomResourcesPatcher.Data.Common;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace InFalsusCustomResourcesPatcher.Data.Traits;

/// <summary>Traits 目录中单个 JSON 的结构（纯数据定义）。</summary>
[Serializable]
public sealed class CustomTraitDefinition
{
    private CustomTraitEffectDefinition _effect0;
    private CustomTraitEffectDefinition _effect1;
    private CustomTraitEffectDefinition _effect2;

    public string Id { get; set; }

    /// <summary>
    /// 数字 = 原版 <see cref="_uH"/> 图标；字符串 = TraitIcons 目录中的自定义图标 Id。
    /// 不支持数字到自定义图标。
    /// </summary>
    public JToken Icon { get; set; }

    public byte Tier { get; set; } = 1;

    [JsonConverter(typeof(LocalizedTextJsonValueConverter))]
    public DynamicStringMapping.TextMappingValues Name { get; set; }

    [JsonConverter(typeof(LocalizedTextJsonValueConverter))]
    public DynamicStringMapping.TextMappingValues Description { get; set; }

    public List<CustomTraitEffectDefinition> Effects { get; set; } = new();

    // 兼容 TraitSpecification 的直接字段写法。只有 setter，因此不会被序列化。
    [JsonProperty("Effect0")]
    private CustomTraitEffectDefinition Effect0Compat
    {
        set => _effect0 = value;
    }

    [JsonProperty("Effect1")]
    private CustomTraitEffectDefinition Effect1Compat
    {
        set => _effect1 = value;
    }

    [JsonProperty("Effect2")]
    private CustomTraitEffectDefinition Effect2Compat
    {
        set => _effect2 = value;
    }

    [OnDeserialized]
    private void OnDeserialized(StreamingContext context)
    {
        Effects ??= new List<CustomTraitEffectDefinition>();

        if (Effects.Count == 0)
        {
            if (_effect0 != null)
                Effects.Add(_effect0);
            if (_effect1 != null)
                Effects.Add(_effect1);
            if (_effect2 != null)
                Effects.Add(_effect2);
        }

        if (Effects.Count > 3)
            throw new JsonSerializationException("最多只能有 3 个 Effect");
    }
}

[Serializable]
public sealed class CustomTraitEffectDefinition
{
    private JToken _compatibilityEffect;
    private JToken _compatibilityActivation;
    private long? _compatibilityParameter;
    private bool _effectSpecified;
    private bool _activationSpecified;
    private bool _parameterSpecified;
    private ushort _effect;
    private TraitActivationCondition _activation;
    private long _parameter;

    /// <summary>ushort 数字或 <see cref="TraitEffectId"/> 里的常量名。</summary>
    [JsonConverter(typeof(TraitEffectValueConverter))]
    public ushort Effect
    {
        get => _effect;
        set
        {
            _effect = value;
            _effectSpecified = true;
        }
    }

    /// <summary><see cref="TraitActivationCondition"/> 的数字或枚举名。</summary>
    [JsonConverter(typeof(NamedEnumValueConverter<TraitActivationCondition>))]
    public TraitActivationCondition Activation
    {
        get => _activation;
        set
        {
            _activation = value;
            _activationSpecified = true;
        }
    }

    public long Parameter
    {
        get => _parameter;
        set
        {
            _parameter = value;
            _parameterSpecified = true;
        }
    }

    // 兼容 TraitSpecificationEffect 的直接字段写法。只有 setter，因此不会被序列化。
    [JsonProperty("TraitEffect")]
    private JToken TraitEffectCompat
    {
        set => _compatibilityEffect = value;
    }

    [JsonProperty("TraitActivationCondition")]
    private JToken TraitActivationConditionCompat
    {
        set => _compatibilityActivation = value;
    }

    [JsonProperty("Parameter0")]
    private long Parameter0Compat
    {
        set => _compatibilityParameter = value;
    }

    [OnDeserialized]
    private void OnDeserialized(StreamingContext context)
    {
        if (!_effectSpecified && _compatibilityEffect != null)
            Effect = TraitEffectNameMap.ResolveEffect(_compatibilityEffect);

        if (!_activationSpecified && _compatibilityActivation != null)
            Activation = TraitEffectNameMap.ResolveActivation(_compatibilityActivation);

        if (!_parameterSpecified && _compatibilityParameter.HasValue)
            _parameter = _compatibilityParameter.Value;
    }
}

public sealed class TraitEffectValueConverter : JsonConverter
{
    public override bool CanConvert(Type objectType)
        => objectType == typeof(ushort);

    public override object ReadJson(
        JsonReader reader,
        Type objectType,
        object existingValue,
        JsonSerializer serializer)
    {
        return TraitEffectNameMap.ResolveEffect(JToken.Load(reader));
    }

    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
    {
        writer.WriteValue((ushort)value);
    }
}

internal static class TraitEffectNameMap
{
    private static readonly Dictionary<string, ushort> Names =
        typeof(TraitEffectId)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(ushort))
            .ToDictionary(
                field => field.Name,
                field => (ushort)field.GetRawConstantValue()!,
                StringComparer.OrdinalIgnoreCase);

    internal static ushort ResolveEffect(JToken token)
    {
        if (token == null || token.Type is JTokenType.Null or JTokenType.Undefined)
            return TraitEffectId.None;

        if (token.Type == JTokenType.Integer)
        {
            long raw = token.Value<long>();
            if (raw is < ushort.MinValue or > ushort.MaxValue)
                throw new JsonSerializationException($"Effect 超出 ushort 范围，当前为 {raw}");
            // 未知数字按游戏未来可能追加的 Effect 处理，不在这里报错/告警。
            return (ushort)raw;
        }

        if (token.Type == JTokenType.String)
        {
            string value = token.Value<string>()?.Trim();
            if (ushort.TryParse(value, out ushort parsed))
                return parsed;

            if (!string.IsNullOrEmpty(value) && Names.TryGetValue(value, out ushort named))
                return named;

            throw new JsonSerializationException($"未知的 Effect 名称: {value}");
        }

        throw new JsonSerializationException($"不合法的 Effect 字段类型: {token}");
    }

    internal static TraitActivationCondition ResolveActivation(JToken token)
    {
        if (token == null || token.Type is JTokenType.Null or JTokenType.Undefined)
            return TraitActivationCondition.None;

        if (token.Type == JTokenType.Integer)
        {
            long raw = token.Value<long>();
            if (raw < byte.MinValue || raw > byte.MaxValue)
                throw new JsonSerializationException($"Activation 超出 byte 范围，当前为 {raw}");

            byte numeric = (byte)raw;
            if (Enum.IsDefined(typeof(TraitActivationCondition), numeric))
                return (TraitActivationCondition)numeric;
            throw new JsonSerializationException($"未知的 Activation 数字: {numeric}");
        }

        if (token.Type == JTokenType.Float)
            throw new JsonSerializationException($"Activation 必须是整数，当前为 {token}");

        if (token.Type == JTokenType.String)
        {
            string value = token.Value<string>()?.Trim();
            if (Enum.TryParse(value, false, out TraitActivationCondition parsed) &&
                Enum.IsDefined(typeof(TraitActivationCondition), parsed))
                return parsed;
            throw new JsonSerializationException($"未知的 Activation: {value}");
        }

        throw new JsonSerializationException($"未知的 Activation: {token}");
    }

    internal static string GetName(ushort effectId)
        => Names.FirstOrDefault(pair => pair.Value == effectId).Key ?? effectId.ToString();
}