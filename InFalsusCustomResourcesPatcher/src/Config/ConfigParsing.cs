namespace InFalsusCustomResourcesPatcher.Config;

/// <summary>
/// 配置字符串数组的通用解析工具。
/// </summary>
public static class ConfigParsing
{
    public delegate bool TryParseMethod<T>(string input, out T result);

    public static int[] ParseIntArray(string s, Func<int, bool> valueCheck = null)
    {
        return ParseArray(s, (string str, out int v) => int.TryParse(str, out v) && (valueCheck == null || valueCheck(v)));
    }

    public static short[] ParseShortArray(string s, Func<short, bool> valueCheck = null)
    {
        return ParseArray(s,
            (string str, out short v) => short.TryParse(str, out v) && (valueCheck == null || valueCheck(v)));
    }

    public static string[] ParseStringArray(string s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return Array.Empty<string>();

        return s.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    public static T[] ParseArray<T>(string input, TryParseMethod<T> parseMethod)
    {
        TryParseArray(input, parseMethod, out var result);
        return result;
    }

    public static bool TryParseArray<T>(string input, TryParseMethod<T> tryParseMethod, out T[] result)
    {
        result = Array.Empty<T>();
        if (input == null) return false;
        string[] strings = input.Split(',');
        List<T> output = new List<T>();
        foreach (string s in strings)
        {
            if (tryParseMethod(s, out var t)) output.Add(t);
            else return false;
        }

        result = output.ToArray();
        return true;
    }
}
