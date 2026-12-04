using System.Reflection;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using InFalsusCustomResourcesPatcher.Common;
using InFalsusCustomResourcesPatcher.Scenes;

namespace InFalsusCustomResourcesPatcher.Compatibility;

/// <summary>
/// CustomSong 会在第一帧把 CoreScene._bj 用 Dobby 做 native detour。
/// 这里等它安装完成后立刻 Detach，恢复原函数，再安装我们自己的 Harmony patch。
/// </summary>
public static class CustomSongDetourBridge
{
    private const string ResultsSkipTypeName = "CustomSong.Auto.ResultsSkip";

    private static Harmony _harmony;

    public static void Init(Harmony harmony)
    {
        _harmony = harmony;

        Assembly customSongAssembly = TypeResolver.GetPluginAssembly("RedDragon.CustomSong");
        if (customSongAssembly == null)
        {
            SceneTransitionWatcher.Install(harmony);
            return;
        }

        Type resultsSkip = TypeResolver.Find(customSongAssembly, ResultsSkipTypeName);
        MethodInfo install = resultsSkip == null
            ? null
            : AccessTools.Method(resultsSkip, "Install");
        if (install == null)
        {
            SceneTransitionWatcher.Install(harmony);
            return;
        }

        MethodInfo postfix = AccessTools.Method(typeof(CustomSongDetourBridge), nameof(AfterCustomSongInstall));
        harmony.Patch(install, postfix: new HarmonyMethod(postfix));

        // 兼容热重载 / 加载顺序：如果它已经安装过了，现在就拆。
        if (TryDetachTransition(resultsSkip))
        {
            SceneTransitionWatcher.Install(harmony);
        }
    }

    private static void AfterCustomSongInstall()
    {
        try
        {
            Assembly customSongAssembly = TypeResolver.GetPluginAssembly("RedDragon.CustomSong");
            Type resultsSkip = TypeResolver.Find(customSongAssembly, ResultsSkipTypeName);
            TryDetachTransition(resultsSkip);
            SceneTransitionWatcher.Install(_harmony);
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static bool TryDetachTransition(Type resultsSkip)
    {
        try
        {
            if (resultsSkip == null)
                return false;

            FieldInfo field = resultsSkip.GetField(
                "_transition",
                BindingFlags.Static | BindingFlags.NonPublic);

            object hook = field?.GetValue(null);
            if (hook == null)
                return false;

            MethodInfo detach = hook.GetType().GetMethod(
                "Detach",
                BindingFlags.Instance | BindingFlags.Public);

            if (detach == null)
                return false;

            detach.Invoke(hook, null);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
            return false;
        }
    }
}
