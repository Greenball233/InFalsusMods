using BepInEx.Configuration;

namespace InFalsusCustomResourcesPatcher.Config.AcceptableValueChecker;

public class AcceptableValueArray<T> : AcceptableValueBase
{
    private readonly ConfigParsing.TryParseMethod<T> _tryParseMethod;
    private readonly Func<T, bool> _valueCheck;
    private readonly Func<T, string> _formatValue;

    public AcceptableValueArray(ConfigParsing.TryParseMethod<T> parseMethod, Func<T, bool> valueCheck = null, Func<T, string> formatValue = null) :
        base(typeof(string))
    {
        _tryParseMethod = parseMethod;
        _valueCheck = valueCheck;
        _valueCheck ??= _ => true;
        _formatValue = formatValue;
        _formatValue ??= t => t.ToString();
    }
    
    private bool ParseMethod(string input, out T result)
    {
        if (!_tryParseMethod(input, out result)) return false;
        return _valueCheck(result);
    }

    public override object Clamp(object value)
    {
        return string.Join(",", ConfigParsing.ParseArray<T>(value as string, ParseMethod).Select(_formatValue));
    }

    public override bool IsValid(object value)
    {
        if (!(value is string str)) return false;
        return ConfigParsing.TryParseArray<T>(str, ParseMethod, out _);
    }

    public override string ToDescriptionString()
    {
        return "# 格式: 使用英文逗号分隔每一项，允许在每项与逗号之间插入任意数量的空格";
    }
}