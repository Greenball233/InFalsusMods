using System.Reflection;
using HarmonyLib;
using InFalsusKuukakuPhase4Patch.Config;

namespace InFalsusKuukakuPhase4Patch;

/// <summary>
/// 故事模式 Kuukaku 遭遇在第四阶段结束时会走到 <c>_E._Qe._kYA(int phase, GameScene, _VD)</c>，
/// 原逻辑大致是：
/// <code>
/// if (phase != 4) return;
/// _Uh uh = _VD._UEA;
/// if (uh == null || uh._LCb._ZZA &lt;= 0) return;
/// uh._LCb._ZZA = 0; // 玩家 HP 直接置 0
/// // 之后给左右 PlayerContainer 播一套 KO 表现
/// </code>
/// 这里在 phase == 4 时跳过整个特判，避免玩家被脚本杀。
/// </summary>
public static class KuukakuPhase4Patch
{
    private static readonly MethodInfo PrefixMethod = typeof(KuukakuPhase4Patch).GetMethod(
        nameof(BeforePhaseChanged),
        BindingFlags.Static | BindingFlags.NonPublic);

    private static Assembly GameAssembly =>
        Type.GetType("ifapp.Game.Scenes.CoreScene, Game", false)?.Assembly;

    private static Harmony _harmony;
    private static bool _installed;
    private static bool _assemblyHookAdded;

    public static void Init(Harmony harmony)
    {
        _harmony = harmony;
        if (TryInstall())
            return;

        AddAssemblyLoadHook();
    }

    private static bool TryInstall()
    {
        if (_installed)
            return true;

        Type sceneType = FindSceneType();
        MethodInfo target = sceneType?
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "_kYA" && m.GetParameters().Length == 3);
        if (target == null)
            return false;

        _harmony.Patch(target, prefix: new HarmonyMethod(PrefixMethod));
        _installed = true;
        Plugin.Instance?.Log.LogInfo("[Kuukaku] 已拦截第四阶段血量特判");
        return true;
    }

    private static Type FindSceneType()
    {
        Type sceneType = GameAssembly?.GetType("_E._Qe", false);
        if (sceneType != null)
            return sceneType;

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                sceneType = assembly.GetType("_E._Qe", false);
            }
            catch
            {
                sceneType = null;
            }

            if (sceneType != null)
                return sceneType;
        }

        return null;
    }

    private static void AddAssemblyLoadHook()
    {
        if (_assemblyHookAdded)
            return;

        _assemblyHookAdded = true;
        AppDomain.CurrentDomain.AssemblyLoad += (_, __) =>
        {
            if (_harmony != null && !_installed)
                TryInstall();
        };
    }

    private static bool BeforePhaseChanged(int __0)
    {
        try
        {
            if (!Configuration.DisableKuukakuPhase4DeathConfig.Value)
                return true;

            if (__0 != 4)
                return true;

            Plugin.Instance?.Log.LogInfo("[Kuukaku] 第四阶段结束：跳过把玩家 HP 置 0 的特判");
            return false;
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
            return true;
        }
    }
}
