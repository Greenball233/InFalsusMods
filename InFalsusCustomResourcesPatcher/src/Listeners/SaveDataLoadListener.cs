using _l;
using HarmonyLib;
using Il2CppInterop.Runtime;

namespace InFalsusCustomResourcesPatcher.Listeners;

public class SaveDataLoadListener : BaseListener
{
    private static Action<bool> SetActive;

    [HarmonyPatch(typeof(_qI), nameof(_qI._KAb))]
    [HarmonyPostfix]
    private static void Postfix()
    {
        if (_qI._gOb == null)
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