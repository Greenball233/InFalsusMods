namespace InFalsusCustomResourcesPatcher.Data.Traits;

/// <summary>
/// 自定义 Trait / TraitIcon 字符串 Id 的字符集规则。
/// 仅允许：A-Z、a-z、0-9、'-'、'_'。
/// </summary>
internal static class CustomIdUtil
{
    internal static bool IsValid(string id, out string reason)
    {
        reason = null;

        if (string.IsNullOrEmpty(id))
        {
            reason = "Id 不可为空";
            return false;
        }

        foreach (char c in id)
        {
            if ((c >= 'A' && c <= 'Z') ||
                (c >= 'a' && c <= 'z') ||
                (c >= '0' && c <= '9') ||
                c == '-' ||
                c == '_')
            {
                continue;
            }

            reason = $"包含非法字符 '{c}'，仅允许大小写字母、数字、'-' 和 '_'";
            return false;
        }

        return true;
    }

    internal static bool IsValid(string id) => IsValid(id, out _);
}
