using ifapp.Game.Data;
using InFalsusCustomResourcesPatcher.Data.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace InFalsusCustomResourcesPatcher.Data.Common;

/// <summary>自定义文本的 JToken -> TextMappingValues 转换。</summary>
public sealed class LocalizedTextJsonValueConverter : JsonConverter
{
    public override bool CanConvert(Type objectType)
        => objectType == typeof(DynamicStringMapping.TextMappingValues);

    public override object ReadJson(
        JsonReader reader,
        Type objectType,
        object existingValue,
        JsonSerializer serializer)
    {
        return LocalizedTextConverter.ToTextMappingValues(JToken.Load(reader));
    }

    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
    {
        JObject token = LocalizedTextConverter.ToJson(value as DynamicStringMapping.TextMappingValues);
        if (token == null)
            writer.WriteNull();
        else
            token.WriteTo(writer);
    }
}

