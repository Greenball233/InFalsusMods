using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace InFalsusCustomResourcesPatcher.Common;

/// <summary>
/// 用标志性类型/插件主类拿 Assembly，避免按名字加载或触发 HarmonyX 全程序集扫描。
/// </summary>
internal static class TypeResolver
{
    public static Assembly GetPluginAssembly(string guid)
    {
        if (IL2CPPChainloader.Instance.Plugins.TryGetValue(guid, out PluginInfo info))
            return info.Instance?.GetType().Assembly;

        return null;
    }

    public static Type Find(Assembly assembly, string typeName)
        => assembly?.GetType(typeName, false);
}
