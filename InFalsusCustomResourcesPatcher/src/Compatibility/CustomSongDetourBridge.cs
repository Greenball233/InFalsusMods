using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using InFalsusCustomResourcesPatcher.Common;
using InFalsusCustomResourcesPatcher.Scenes;

namespace InFalsusCustomResourcesPatcher.Compatibility;

/// <summary>
/// CustomSong 自己会给 CoreScene._bj 装 native detour。
///
/// 不 detach 它，也不 Harmony patch 它的 Detour（该方法会触发
/// “UnmanagedCallersOnly method from managed code”）。这里只挂到
/// CustomSong.CustomSongCore.OnSceneTransition 上旁听目标场景。
///
/// Plugin 已声明对 CustomSong 的 SoftDependency，ChainLoader 会保证它先加载，
/// 因此这里通常能直接找到它；找不到就跳过，绝不回退到 CoreScene._bj patch，
/// 避免破坏 CustomSong 的音频/场景生命周期。
/// </summary>
public static class CustomSongDetourBridge
{
    private const string CustomSongGuid = "RedDragon.CustomSong";
    private const string CustomSongCoreTypeName = "CustomSong.CustomSongCore";

    private static Harmony _harmony;
    private static bool _hooked;

    internal static Assembly FindCustomSongAssembly()
    {
        if (!IL2CPPChainloader.Instance.Plugins.TryGetValue(
                CustomSongGuid,
                out PluginInfo info))
        {
            return null;
        }

        return info.Instance?.GetType().Assembly;
    }

    public static void Init(Harmony harmony)
    {
        _harmony = harmony;

        // Plugin.cs 里已有 SoftDependency：如果安装了 CustomSong，
        // ChainLoader 会先加载它，因此这里通常能直接找到。
        if (!TryInstallCustomSongHook())
        {
            Plugin.Instance?.Log.LogInfo(
                "CustomSong 未安装或尚未注册，跳过其场景监听");
        }
    }

    private static bool TryInstallCustomSongHook()
    {
        if (_hooked)
            return true;

        Assembly customSongAssembly = FindCustomSongAssembly();
        if (customSongAssembly == null)
            return false;

        Type coreType = TypeResolver.Find(customSongAssembly, CustomSongCoreTypeName);
        MethodInfo onSceneTransition = coreType?.GetMethod(
            "OnSceneTransition",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        if (onSceneTransition == null)
        {
            Plugin.Instance?.Log.LogWarning(
                "检测到 CustomSong，但找不到 CustomSongCore.OnSceneTransition；跳过场景监听");
            _hooked = true;
            return true;
        }

        MethodInfo postfix = AccessTools.Method(
            typeof(CustomSongDetourBridge),
            nameof(OnCustomSongSceneTransition));

        _harmony.Patch(
            onSceneTransition,
            postfix: new HarmonyMethod(postfix));

        _hooked = true;
        Plugin.Instance?.Log.LogInfo(
            "检测到 CustomSong：已挂到 CustomSongCore.OnSceneTransition，保留其原生场景/音频逻辑");
        return true;
    }

    private static void OnCustomSongSceneTransition(
        [HarmonyArgument(0)] string destination)
    {
        try
        {
            if (string.IsNullOrEmpty(destination))
                return;

            SceneTransitionWatcher.NotifyExternal(null, destination);
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }
}
