using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace InFalsusCustomResourcesPatcher.Data.Common;

public sealed class NamedEnumValueConverter<TEnum> : JsonConverter where TEnum : struct, Enum
{
    public override bool CanConvert(Type objectType)
        => objectType == typeof(TEnum);

    public override object ReadJson(
        JsonReader reader,
        Type objectType,
        object existingValue,
        JsonSerializer serializer)
    {
        JToken token = JToken.Load(reader);

        if (token.Type is JTokenType.Null or JTokenType.Undefined)
            return default(TEnum);

        if (token.Type == JTokenType.Integer)
        {
            long raw = token.Value<long>();
            Type underlyingType = Enum.GetUnderlyingType(typeof(TEnum));

            try
            {
                object numeric = Convert.ChangeType(raw, underlyingType);
                if (Enum.IsDefined(typeof(TEnum), numeric))
                    return Enum.ToObject(typeof(TEnum), numeric);
            }
            catch (OverflowException)
            {
            }

            throw new JsonSerializationException(
                $"未知的 {typeof(TEnum).Name} 数值: {token}");
        }

        if (token.Type == JTokenType.Float)
            throw new JsonSerializationException(
                $"{typeof(TEnum).Name} 必须是整数，当前为 {token}");

        if (token.Type == JTokenType.String)
        {
            string value = token.Value<string>()?.Trim();
            if (Enum.TryParse(value, false, out TEnum parsed) &&
                Enum.IsDefined(typeof(TEnum), parsed))
            {
                return parsed;
            }

            throw new JsonSerializationException(
                $"未知的 {typeof(TEnum).Name}: {value}");
        }

        throw new JsonSerializationException(
            $"未知的 {typeof(TEnum).Name}: {token}");
    }

    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
    {
        Type underlyingType = Enum.GetUnderlyingType(typeof(TEnum));
        writer.WriteValue(Convert.ChangeType(value, underlyingType));
    }
}