using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using InFalsusCustomResourcesPatcher.Common;

namespace InFalsusCustomResourcesPatcher.Compatibility;

/// <summary>
/// 用反射调用 CustomSong 原本在 ResultsSkip.Detour 里执行的场景切换逻辑。
/// 这样移除它的 native detour 后，autoplay / replay / 结果页清理这些行为仍然存在。
/// </summary>
internal static class CustomSongTransitionCompat
{
    private static readonly Assembly CustomSongAssembly =
        TypeResolver.GetPluginAssembly("RedDragon.CustomSong");

    private static readonly Type ResultsSkipType =
        TypeResolver.Find(CustomSongAssembly, "CustomSong.Auto.ResultsSkip");

    private static readonly Type CoreType =
        TypeResolver.Find(CustomSongAssembly, "CustomSong.CustomSongCore");

    private static readonly Type ReplayCoreType =
        TypeResolver.Find(CustomSongAssembly, "CustomSong.Replay.ReplayCore");

    private static readonly Type ReplayScreenType =
        TypeResolver.Find(CustomSongAssembly, "CustomSong.Replay.ReplayScreen");

    private static readonly Type AutoResultsType =
        TypeResolver.Find(CustomSongAssembly, "CustomSong.Auto.AutoResults");

    public static bool Enabled => ResultsSkipType != null;

    /// <summary>
    /// 返回 true 表示 CustomSong 想把目标场景重定向到别的场景。
    /// </summary>
    public static bool TryHandle(string from, string to, out string redirected)
    {
        redirected = null;

        if (!Enabled)
            return false;

        try
        {
            InvokeStatic(CoreType, "OnSceneTransition", to);
            InvokeStatic(ReplayCoreType, "OnTransition", from, to);

            if (from == "ResultsScene" && to == "GameScene")
                InvokeStatic(ReplayScreenType, "RetryStarting");

            if (from == "ResultsScene")
                InvokeStatic(AutoResultsType, "OnLeavingResults");

            MethodInfo redirects = ResultsSkipType.GetMethod(
                "Redirects",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

            if (redirects != null)
            {
                object[] args = { from, to, IntPtr.Zero };
                bool shouldRedirect = (bool)redirects.Invoke(null, args);

                if (shouldRedirect)
                {
                    IntPtr destination = (IntPtr)args[2];
                    if (destination != IntPtr.Zero)
                    {
                        redirected = IL2CPP.Il2CppStringToManaged(destination);
                        return !string.IsNullOrEmpty(redirected);
                    }
                }
            }
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }

        return false;
    }

    private static void InvokeStatic(Type type, string methodName, params object[] args)
    {
        if (type == null)
            return;

        MethodInfo method = type.GetMethod(
            methodName,
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        method?.Invoke(null, args);
    }
}
