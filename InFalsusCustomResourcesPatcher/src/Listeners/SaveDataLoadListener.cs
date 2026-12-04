using _K;
using HarmonyLib;
using Il2CppInterop.Runtime;

namespace InFalsusCustomResourcesPatcher.Listeners;

public class SaveDataLoadListener : BaseListener
{
    private static Action<bool> SetActive;

    [HarmonyPatch(typeof(_NH), nameof(_NH._RNA))]
    [HarmonyPostfix]
    private static void Postfix()
    {
        if (_NH._CEb == null)
        {
            Plugin.Instance.Log.LogError("存档未初始化");
            return;
        }

        SetActive(true);
    }

    protected override void Patch(Harmony harmony, Action<bool> setActive)
    {
        SetActive = setActive;
        harmony.PatchAll(typeof(SaveDataLoadListener));
    }
}