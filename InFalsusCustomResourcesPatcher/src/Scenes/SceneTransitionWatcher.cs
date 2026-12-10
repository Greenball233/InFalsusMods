extern alias GameAssembly;

using System.Reflection;
using HarmonyLib;
using InFalsusCustomResourcesPatcher.Compatibility;
using UnityEngine.SceneManagement;
using CoreScene = GameAssembly::ifapp.Game.Scenes.CoreScene;

namespace InFalsusCustomResourcesPatcher.Scenes;

public readonly struct SceneTransition
{
    public const string HubScene = "HubScene";
    public const string RecipeScene = "RecipeScene";
    
    /// <summary>要卸载的场景。</summary>
    public string From { get; }

    /// <summary>最终加载的场景（可能被 CustomSong 重定向）。</summary>
    public string To { get; }

    /// <summary>原始请求加载的场景，重定向前。</summary>
    public string OriginalTo { get; }

    public SceneTransition(string from, string to, string originalTo)
    {
        From = from;
        To = to;
        OriginalTo = originalTo;
    }
}

/// <summary>
/// 场景加载前的监听，仿照 CustomSong 对 CoreScene._bj 的拦截。
/// 每次场景切换都会触发，不是 BaseListener 的一次性激活。
/// </summary>
public static class SceneTransitionWatcher
{
    private static readonly HashSet<string> TargetScenes = new(StringComparer.Ordinal);

    private static Harmony _harmony;
    private static bool _filterEnabled;
    private static bool _installed;
    private static bool _assemblyHookAdded;

    /// <summary>每次目标场景切换前触发。</summary>
    public static event Action<SceneTransition> Transitioning;

    /// <summary>
    /// 只监听目标场景（To）。不调用时监听所有场景。
    /// 传空数组表示过滤开启但不监听任何场景。
    /// </summary>
    public static void SetSceneFilter(params string[] sceneNames)
    {
        TargetScenes.Clear();
        _filterEnabled = true;

        if (sceneNames == null)
            return;

        foreach (string sceneName in sceneNames)
        {
            if (!string.IsNullOrEmpty(sceneName))
                TargetScenes.Add(sceneName);
        }
    }

    public static void ClearSceneFilter()
    {
        _filterEnabled = false;
        TargetScenes.Clear();
    }

    public static bool IsTargetScene(string sceneName)
    {
        return TargetScenes.Count == 0 || TargetScenes.Contains(sceneName);
    }

    public static bool Install(Harmony harmony)
    {
        if (_installed)
            return true;

        _harmony = harmony;

        MethodInfo target = AccessTools.Method(
            typeof(CoreScene),
            nameof(CoreScene._bj));

        if (target == null)
        {
            AddAssemblyLoadHook();
            return false;
        }

        MethodInfo prefix = typeof(SceneTransitionWatcher).GetMethod(
            nameof(BeforeTransition),
            BindingFlags.Static | BindingFlags.NonPublic);

        harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        _installed = true;
        return true;
    }

    private static void AddAssemblyLoadHook()
    {
        if (_assemblyHookAdded)
            return;

        _assemblyHookAdded = true;
        AppDomain.CurrentDomain.AssemblyLoad += (_, __) =>
        {
            if (_harmony != null && !_installed)
                Install(_harmony);
        };
    }

    /// <summary>
    /// CustomSong 自己已经接管 CoreScene._bj 时，由它的 Detour 前缀把场景信息送进来。
    /// 这条路径不调用 CustomSongTransitionCompat，避免再次触发 CustomSong 的逻辑。
    /// </summary>
    public static void NotifyExternal(string from, string to)
    {
        if (_filterEnabled && !IsTargetScene(to))
            return;

        Transitioning?.Invoke(new SceneTransition(from, to, to));
    }

    private static void BeforeTransition(object[] __args)
    {
        try
        {
            if (__args == null || __args.Length < 3)
                return;

            string from = ToManagedString(__args[1]);
            string originalTo = ToManagedString(__args[2]);
            string to = originalTo;

            // 先执行 CustomSong 原本在 detour 里做的事情。
            // 如果它要求重定向，就把目标场景改掉。
            if (CustomSongTransitionCompat.TryHandle(from, originalTo, out string redirected))
            {
                to = redirected;
                __args[2] = redirected;
            }

            if (_filterEnabled && !IsTargetScene(to))
                return;

            Transitioning?.Invoke(new SceneTransition(from, to, originalTo));
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static string ToManagedString(object value)
    {
        if (value == null)
            return null;

        return value as string ?? value.ToString();
    }
}
