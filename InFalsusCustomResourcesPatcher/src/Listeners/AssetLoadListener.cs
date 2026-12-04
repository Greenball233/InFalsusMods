using HarmonyLib;
using ifapp.Game.Data;

namespace InFalsusCustomResourcesPatcher.Listeners;

public class AssetLoadListener : BaseListener
{
    private static Action<bool> SetActive;

    [HarmonyPatch(typeof(DataAccess), nameof(DataAccess._tLA))]
    [HarmonyPostfix]
    private static void Postfix()
    {
        SetActive(true);
    }

    protected override void Patch(Harmony harmony, Action<bool> setActive)
    {
        SetActive = setActive;
        harmony.PatchAll(typeof(AssetLoadListener));
    }
}