using ifapp.Game.Data;
using InFalsusCustomResourcesPatcher.Data.Common;
using Newtonsoft.Json.Linq;

namespace InFalsusCustomResourcesPatcher.Data.Utils;

public static class DynamicStringMappingHelper
{
    public static string GetIdStrById<T>(this DynamicStringMapping.StringTypeMapping<T> map, T id)
    {
        if (map == null) return null;
        for (int i = 0; i < map.Ids.Count; i++)
        {
            if ((map.Ids[i] == null && id == null) || map.Ids[i].Equals(id))
            {
                return map.IdStr[i];
            }
        }

        return null;
    }

    /// <summary>
    /// 同时写入 StringTypeMapping 的序列化列表和运行时 Mapping。
    ///
    /// 只写 Mapping 不够：DynamicStringMapping.OnAfterDeserialize / StringTypeMapping._TZA()
    /// 会从 Ids / IdStr / IdValues 重建 Mapping，届时只存在于 Mapping 里的条目会丢失。
    /// 因此这里先同步列表，再让游戏自己重建 Mapping，保证结构体值以原生方式拷贝。
    /// </summary>
    public static void AddOrSet<T>(
        this DynamicStringMapping.StringTypeMapping<T> map,
        T id,
        string idStr,
        DynamicStringMapping.TextMappingValues text)
    {
        if (map == null)
            return;

        if (map.Mapping == null)
            map._TZA();

        // _uLA 是在 Ids 里找 index，这里直接用同一个 IndexOf 拿到 index。
        // 这样更新/新增分支与 _uLA 完全一致。
        int index = map.Ids?.IndexOf(id) ?? -1;

        DynamicStringMapping.StringTypeMapping<T> target = map;
        DynamicStringMapping._uLA(id, idStr, text, ref target);

        // _uLA 不维护 Ids；只有 index < 0（新增分支）时才补。
        if (index < 0 && target.Ids != null && target.Ids.Count != target.IdValues.Count)
            target.Ids.Add(id);

        target._TZA();

        Plugin.Instance?.Log.LogDebug(
            $"[TraitText] {(index < 0 ? "新增" : $"更新[{index}]")}映射 {idStr}: " +
            $"ids={target.Ids?.Count ?? -1}, idStr={target.IdStr?.Count ?? -1}, " +
            $"idValues={target.IdValues?.Count ?? -1}, mapping={target.Mapping?.Count ?? -1}");
    }

    public static DynamicStringMapping.TextMappingValues CreateLocalizedTextInstance(string content = "")
        => LocalizedTextConverter.CreateUniform(content);
}

/// <summary>自定义文本的 JToken -> TextMappingValues 转换。</summary>
public static class LocalizedTextConverter
{
    /// <summary>
    /// 一门语言的描述，由四部分组成：
    /// <list type="bullet">
    /// <item><see cref="Name"/>：ToJson 输出的键名，也是读取时的首选键名；</item>
    /// <item><see cref="Aliases"/>：读取时额外接受的键名（大小写不敏感），如 "en"、"zh-CN"；</item>
    /// <item><see cref="Get"/> / <see cref="Set"/>：映射到 <see cref="DynamicStringMapping.TextMappingValues"/> 的具体字段。</item>
    /// </list>
    /// 游戏新增语言时，通常只需在 <see cref="Fields"/> 里追加一项（若该语言应作为回退来源，
    /// 再把它加进 <see cref="FallbackOrder"/>）。
    /// </summary>
    private sealed class LanguageField
    {
        public LanguageField(
            string name,
            string[] aliases,
            Func<DynamicStringMapping.TextMappingValues, string> get,
            Action<DynamicStringMapping.TextMappingValues, string> set)
        {
            Name = name;
            Aliases = aliases;
            Get = get;
            Set = set;
        }

        /// <summary>规范字段名，即 ToJson 使用的键名。</summary>
        public string Name { get; }

        /// <summary>读取 JSON 时额外接受的别名。</summary>
        public string[] Aliases { get; }

        public Func<DynamicStringMapping.TextMappingValues, string> Get { get; }

        public Action<DynamicStringMapping.TextMappingValues, string> Set { get; }
    }

    /// <summary>
    /// 所有语言字段；数组顺序同时决定 ToJson 的键顺序。
    /// 新增游戏内语言时改这里即可。
    /// </summary>
    private static readonly LanguageField[] Fields =
    {
        new("English", new[] { "en", "en-US" },
            t => t.English, (t, v) => t.English = v),
        new("Japanese", new[] { "ja", "jp" },
            t => t.Japanese, (t, v) => t.Japanese = v),
        new("Korean", new[] { "ko", "kr" },
            t => t.Korean, (t, v) => t.Korean = v),
        new("TraditionalChinese", new[] { "ChineseTC", "zh-Hant", "zh-TW", "zh_TW" },
            t => t.TraditionalChinese, (t, v) => t.TraditionalChinese = v),
        new("SimplifiedChinese", new[] { "ChineseSC", "zh-Hans", "zh-CN", "zh_CN" },
            t => t.SimplifiedChinese, (t, v) => t.SimplifiedChinese = v)
    };

    /// <summary>别名（含规范名）-> 语言字段，大小写不敏感。</summary>
    private static readonly Dictionary<string, LanguageField> AliasMap = BuildAliasMap();

    /// <summary>缺失语言时的回退顺序，取第一个非空值补齐其余语言。</summary>
    private static readonly string[] FallbackOrder =
    {
        "English",
        "SimplifiedChinese",
        "TraditionalChinese",
        "Japanese",
        "Korean"
    };

    public static DynamicStringMapping.TextMappingValues ToTextMappingValues(JToken token)
    {
        if (token == null || token.Type is JTokenType.Null or JTokenType.Undefined)
            return null;

        if (token.Type == JTokenType.String)
            return DynamicStringMappingHelper.CreateLocalizedTextInstance(token.Value<string>() ?? "");

        if (token.Type != JTokenType.Object)
            return null;

        var obj = (JObject)token;

        // 逐属性读取，同一语言出现多个键时以 JSON 中靠前的键为准（与旧实现一致）。
        var read = new Dictionary<LanguageField, string>();
        foreach (JProperty property in obj.Properties())
        {
            if (property.Value.Type != JTokenType.String)
                continue;

            if (AliasMap.TryGetValue(property.Name, out LanguageField field))
                read.TryAdd(field, property.Value.Value<string>());
        }

        string fallback = ReadFallback(read);

        var text = new DynamicStringMapping.TextMappingValues();
        foreach (LanguageField field in Fields)
            field.Set(text, read.TryGetValue(field, out string value) ? value : fallback);

        return text;
    }

    public static JObject ToJson(DynamicStringMapping.TextMappingValues text)
    {
        if (text == null)
            return null;

        var json = new JObject();
        foreach (LanguageField field in Fields)
            json[field.Name] = field.Get(text);

        return json;
    }

    /// <summary>把所有语言字段都设为同一内容。</summary>
    public static DynamicStringMapping.TextMappingValues CreateUniform(string content = "")
    {
        var text = new DynamicStringMapping.TextMappingValues();
        foreach (LanguageField field in Fields)
            field.Set(text, content);

        return text;
    }

    private static Dictionary<string, LanguageField> BuildAliasMap()
    {
        var map = new Dictionary<string, LanguageField>(StringComparer.OrdinalIgnoreCase);
        foreach (LanguageField field in Fields)
        {
            map[field.Name] = field;
            foreach (string alias in field.Aliases)
                map[alias] = field;
        }

        return map;
    }

    private static string ReadFallback(Dictionary<LanguageField, string> read)
    {
        foreach (string name in FallbackOrder)
        {
            LanguageField field = AliasMap[name];
            if (read.TryGetValue(field, out string value) && !string.IsNullOrEmpty(value))
                return value;
        }

        return "";
    }
}