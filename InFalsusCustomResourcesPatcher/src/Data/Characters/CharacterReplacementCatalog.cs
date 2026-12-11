using ifapp.Game.Data;
using InFalsusCustomResourcesPatcher.Common;
using InFalsusCustomResourcesPatcher.Data.Utils;
using Newtonsoft.Json.Linq;
using Str;
using UnityEngine;
using Object = UnityEngine.Object;

namespace InFalsusCustomResourcesPatcher.Data.Characters;

/// <summary>
/// 读取 Characters / CardAvatars 目录，并维护“角色 -> 显示替换”的总表。
///
/// 只处理现有五个槽位：Nia / Mei / Ayame / Iris / Story。
/// 不新增 CharacterIdentifier，也不改任何按角色索引的数组长度。
/// </summary>
public static class CharacterReplacementCatalog
{
    // 立绘：原图比例 6500:8186；使用时拉伸成正方形。
    private const double StandingAspect = 6500.0 / 8186.0;
    private const int StandingSizeNiaMei = 2048;
    private const int StandingSizeOther = 4096;

    // 卡牌头像：逆向确认原资源为 256x256 DXT5，比例 1:1。
    private const double CardAvatarAspect = 1.0;
    private const int CardAvatarSize = 256;

    private const double AspectTolerance = 0.005;

    private static readonly object Sync = new();

    // 逆向确认主界面/卡牌五个槽位是 Nia / Mei / Ayame / Iris / Story。
    // Freya 不在 characterIconMaterials 的 5 个卡牌槽位里。
    private static readonly HashSet<CharacterIdentifier> SupportedCharacters = new()
    {
        CharacterIdentifier.Nia,
        CharacterIdentifier.Mei,
        CharacterIdentifier.Ayame,
        CharacterIdentifier.Iris,
        CharacterIdentifier.Story
    };

    private static readonly Dictionary<CharacterIdentifier, CharacterReplacement> Replacements = new();
    private static readonly Dictionary<Strings.Key, CharacterReplacement> ReplacementsByKey = new();
    private static readonly HashSet<Strings.Key> CardNameKeys = new();
    private static readonly HashSet<Strings.Key> HubNameKeys = new();

    public static string CharactersPath => Path.Combine(Plugin.Instance.PluginRoot, "Characters");

    public static string CardAvatarsPath => Path.Combine(Plugin.Instance.PluginRoot, "CardAvatars");

    public static IReadOnlyCollection<CharacterReplacement> All
    {
        get
        {
            lock (Sync)
                return Replacements.Values.ToArray();
        }
    }

    public static bool HasStandingReplacements
    {
        get
        {
            lock (Sync)
                return Replacements.Values.Any(replacement => replacement.Standing != null);
        }
    }

    public static bool HasCardAvatarReplacements
    {
        get
        {
            lock (Sync)
                return Replacements.Values.Any(replacement => replacement.CardAvatar != null);
        }
    }

    public static void Init()
    {
        lock (Sync)
        {
            Replacements.Clear();
            ReplacementsByKey.Clear();
            CardNameKeys.Clear();
            HubNameKeys.Clear();

            LoadDirectory(CharactersPath, isCardAvatar: false);
            LoadDirectory(CardAvatarsPath, isCardAvatar: true);

            Plugin.Instance?.Log.LogInfo(
                $"角色显示替换已加载: {Replacements.Count} 个 " +
                $"[{string.Join(", ", Replacements.Keys.OrderBy(c => (int)c))}]");
        }
    }

    /// <summary>
    /// 主界面 / 非卡牌语境的名字，来自 Characters/*.txt。
    /// </summary>
    public static bool TryGetHubName(
        Strings.Key key,
        Strings.Localization localization,
        out string name)
    {
        name = null;

        CharacterReplacement replacement;
        lock (Sync)
        {
            if (!ReplacementsByKey.TryGetValue(key, out replacement) || !replacement.HasHubName)
                return false;

            name = ResolveName(replacement.HubNames, localization);
            return true;
        }
    }

    /// <summary>
    /// 卡牌语境的角色名，来自 CardAvatars/*.txt。
    /// </summary>
    /// <summary>主界面角色名是否配置了替换。</summary>
    public static bool IsHubNameKey(Strings.Key key) => HubNameKeys.Contains(key);

    /// <summary>卡牌上显示的角色名（不是卡牌名）是否配置了替换。</summary>
    public static bool IsCardNameKey(Strings.Key key) => CardNameKeys.Contains(key);

    public static bool TryGetCardName(
        Strings.Key key,
        Strings.Localization localization,
        out string name)
    {
        name = null;

        if (!CardNameKeys.Contains(key))
            return false;

        CharacterReplacement replacement;
        lock (Sync)
        {
            if (!ReplacementsByKey.TryGetValue(key, out replacement) || !replacement.HasCardName)
                return false;

            name = ResolveName(replacement.CardNames, localization);
            return true;
        }
    }

    public static bool TryGetHubName(
        CharacterIdentifier character,
        Strings.Localization localization,
        out string name)
    {
        name = null;

        CharacterReplacement replacement;
        lock (Sync)
        {
            if (!Replacements.TryGetValue(character, out replacement) || !replacement.HasHubName)
                return false;

            name = ResolveName(replacement.HubNames, localization);
            return true;
        }
    }

    private static string ResolveName(
        IReadOnlyDictionary<Strings.Localization, string> names,
        Strings.Localization localization)
    {
        if (localization == Strings.Localization.Unset)
            localization = Strings.Localization.English;

        if (names.TryGetValue(localization, out string name) &&
            !string.IsNullOrWhiteSpace(name))
            return name;

        if (names.TryGetValue(Strings.Localization.English, out name) &&
            !string.IsNullOrWhiteSpace(name))
            return name;

        return names.Values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";
    }

    public static bool TryGet(
        CharacterIdentifier character,
        out CharacterReplacement replacement)
    {
        lock (Sync)
            return Replacements.TryGetValue(character, out replacement);
    }

    private static void LoadDirectory(string directory, bool isCardAvatar)
    {
        if (!Directory.Exists(directory))
        {
            Plugin.Instance?.Log.LogInfo(
                $"{(isCardAvatar ? "CardAvatars" : "Characters")} 目录不存在，跳过: {directory}");
            return;
        }

        foreach (string file in Directory
                     .GetFiles(directory, "*.txt", SearchOption.TopDirectoryOnly)
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            LoadNameFile(file, isCardAvatar);
        }

        foreach (string file in Directory
                     .GetFiles(directory, "*.png", SearchOption.TopDirectoryOnly)
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            LoadPngFile(file, isCardAvatar);
        }
    }

    private static void LoadNameFile(string file, bool isCardAvatar)
    {
        CharacterReplacement replacement = GetOrCreate(Path.GetFileNameWithoutExtension(file));
        if (replacement == null)
            return;

        try
        {
            Dictionary<Strings.Localization, string> names = ParseLocalizedNames(file);

            if (isCardAvatar)
            {
                replacement.HasCardName = true;
                replacement.CardNames = names;

                // 只登记卡牌语境会用到的 Key，供 Strings.Get 做快速判断。
                if (replacement.StringKey != Strings.Key.NONE)
                    CardNameKeys.Add(replacement.StringKey);
                if (replacement.UpperStringKey != Strings.Key.NONE)
                    CardNameKeys.Add(replacement.UpperStringKey);
            }
            else
            {
                replacement.HasHubName = true;
                replacement.HubNames = names;

                if (replacement.StringKey != Strings.Key.NONE)
                    HubNameKeys.Add(replacement.StringKey);
                if (replacement.UpperStringKey != Strings.Key.NONE)
                    HubNameKeys.Add(replacement.UpperStringKey);
            }

            Plugin.Instance?.Log.LogInfo(
                $"{(isCardAvatar ? "卡牌角色名" : "主界面角色名")}替换 " +
                $"{replacement.Character}: " +
                $"{string.Join(", ", names.Select(pair => $"{pair.Key}={pair.Value}"))} " +
                $"({Path.GetFileName(file)})");
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError($"读取角色名失败: {file}");
            Plugin.Instance?.Log.LogError(e);
        }
    }

    /// <summary>
    /// 名字文件允许两种格式：
    /// 1. JSON object，字段和 LocalizedTextConverter 一致（English/Japanese/...）；
    /// 2. 普通文本，取第一行作为所有语言的名字。
    /// </summary>
    private static Dictionary<Strings.Localization, string> ParseLocalizedNames(string file)
    {
        string text = File.ReadAllText(file);

        try
        {
            JObject json = JObject.Parse(text);
            DynamicStringMapping.TextMappingValues values =
                LocalizedTextConverter.ToTextMappingValues(json);

            if (values != null)
            {
                return new Dictionary<Strings.Localization, string>
                {
                    [Strings.Localization.English] = values.English ?? "",
                    [Strings.Localization.Japanese] = values.Japanese ?? "",
                    [Strings.Localization.Korean] = values.Korean ?? "",
                    [Strings.Localization.ChineseTC] = values.TraditionalChinese ?? "",
                    [Strings.Localization.ChineseSC] = values.SimplifiedChinese ?? ""
                };
            }
        }
        catch
        {
            // 不是 JSON object，按普通文本处理。
        }

        string firstLine = text
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')[0]
            .Trim();

        return new Dictionary<Strings.Localization, string>
        {
            [Strings.Localization.English] = firstLine,
            [Strings.Localization.Japanese] = firstLine,
            [Strings.Localization.Korean] = firstLine,
            [Strings.Localization.ChineseTC] = firstLine,
            [Strings.Localization.ChineseSC] = firstLine
        };
    }

    private static void LoadPngFile(string file, bool isCardAvatar)
    {
        CharacterReplacement replacement = GetOrCreate(Path.GetFileNameWithoutExtension(file));
        if (replacement == null)
            return;

        Texture2D texture = LoadTexture(file, replacement.Character, isCardAvatar);
        if (texture == null)
            return;

        if (isCardAvatar)
            replacement.CardAvatar = texture;
        else
            replacement.Standing = texture;

        Plugin.Instance?.Log.LogInfo(
            $"{(isCardAvatar ? "卡牌头像" : "立绘")}替换 {replacement.Character}: " +
            $"{texture.width}x{texture.height} ({Path.GetFileName(file)})");
    }

    private static CharacterReplacement GetOrCreate(string rawCharacter)
    {
        if (!Enum.TryParse(rawCharacter?.Trim(), true, out CharacterIdentifier character))
        {
            Plugin.Instance?.Log.LogWarning($"未知角色文件，已跳过: {rawCharacter}");
            return null;
        }

        if (!SupportedCharacters.Contains(character))
        {
            Plugin.Instance?.Log.LogWarning($"只支持现有五个可玩角色，已跳过: {character}");
            return null;
        }

        lock (Sync)
        {
            if (Replacements.TryGetValue(character, out CharacterReplacement replacement))
                return replacement;

            Strings.Key key = GetStringKey(character);
            Strings.Key upperKey = GetUpperStringKey(character);
            if (key == Strings.Key.NONE)
                return null;

            replacement = new CharacterReplacement
            {
                Character = character,
                StringKey = key,
                UpperStringKey = upperKey
            };

            Replacements[character] = replacement;
            ReplacementsByKey[key] = replacement;
            if (upperKey != Strings.Key.NONE)
                ReplacementsByKey[upperKey] = replacement;

            return replacement;
        }
    }

    private static Texture2D LoadTexture(
        string file,
        CharacterIdentifier character,
        bool isCardAvatar)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(file);
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError($"读取贴图失败: {file}");
            Plugin.Instance?.Log.LogError(e);
            return null;
        }

        if (!PngTextureLoader.TryDecode(bytes, out PngTextureLoader.Image image, out string error))
        {
            Plugin.Instance?.Log.LogError($"PNG 解码失败: {file}: {error}");
            return null;
        }

        double expectedAspect = isCardAvatar ? CardAvatarAspect : StandingAspect;
        double actualAspect = (double)image.Width / image.Height;
        if (Math.Abs(actualAspect - expectedAspect) > AspectTolerance)
        {
            Plugin.Instance?.Log.LogError(
                $"{file} 比例不正确: {image.Width}x{image.Height} " +
                $"({actualAspect:F6}), 需要 {(isCardAvatar ? "CardAvatar" : "Standing")} " +
                $"比例 {expectedAspect:F6}");
            return null;
        }

        int size = isCardAvatar
            ? CardAvatarSize
            : (character is CharacterIdentifier.Nia or CharacterIdentifier.Mei
                ? StandingSizeNiaMei
                : StandingSizeOther);

        Texture2D source = PngTextureLoader.CreateTexture(
            image,
            Path.GetFileNameWithoutExtension(file));
        Texture2D result = source.ScaleTo(size, size);
        if (result == null || result.width != size || result.height != size)
        {
            Plugin.Instance?.Log.LogError(
                $"{file} 缩放到 {size}x{size} 失败");
            if (result != null && result != source)
                Object.Destroy(result);
            if (source != null)
                Object.Destroy(source);
            return null;
        }

        result.name = isCardAvatar
            ? $"CustomCardAvatar_{character}"
            : $"CustomStanding_{character}";
        result.filterMode = source.filterMode;
        result.wrapMode = source.wrapMode;

        if (result != source)
            Object.Destroy(source);

        return result;
    }

    private static Strings.Key GetStringKey(CharacterIdentifier character)
    {
        return character switch
        {
            CharacterIdentifier.Nia => Strings.Key.Nia,
            CharacterIdentifier.Mei => Strings.Key.Mei,
            CharacterIdentifier.Ayame => Strings.Key.Ayame,
            CharacterIdentifier.Iris => Strings.Key.Iris,
            CharacterIdentifier.Story => Strings.Key.Story,
            CharacterIdentifier.Freya => Strings.Key.Freya,
            _ => Strings.Key.NONE
        };
    }

    private static Strings.Key GetUpperStringKey(CharacterIdentifier character)
    {
        return character switch
        {
            CharacterIdentifier.Nia => Strings.Key.NiaUpper,
            CharacterIdentifier.Mei => Strings.Key.MeiUpper,
            CharacterIdentifier.Ayame => Strings.Key.AyameUpper,
            CharacterIdentifier.Iris => Strings.Key.IrisUpper,
            CharacterIdentifier.Story => Strings.Key.StoryUpper,
            CharacterIdentifier.Freya => Strings.Key.FreyaUpper,
            _ => Strings.Key.NONE
        };
    }
}