using System.Reflection;
using BepInEx.Unity.IL2CPP;
using InFalsusConsole.Input;
using UnityEngine.InputSystem;

namespace InFalsusConsole.Compability;

public static class InFalsusSubtractiveScore
{
    public static void Init()
    {
        if (!IL2CPPChainloader.Instance.Plugins.TryGetValue("com.greenball233.infalsus.lagrangescore", out var plugin))
            return;
        var method = plugin.Instance?.GetType().Assembly.GetType("InFalsus.LagrangeScore.HotkeyListener")
            ?.GetMethod("Toggle", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, new Type[] { });
        if (method == null) return;
        HotkeyListener.Register(Key.F1, () =>
        {
            try
            {
                method.Invoke(null, null);
            }
            catch (Exception)
            {
                // ignored
            }
        });
    }
}