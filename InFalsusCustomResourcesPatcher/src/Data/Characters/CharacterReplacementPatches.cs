extern alias GameAssembly;

using HarmonyLib;
using ifapp.Game.Data;
using Str;
using CenterRecipeCardContainer = GameAssembly::ifapp.Game.Scenes.Recipe.CenterRecipeCardContainer;
using CraftingConfirmationCharacterContainer = GameAssembly::ifapp.Game.CraftingConfirmationCharacterContainer;
using HubScene = GameAssembly::ifapp.Game.Scenes.HubScene;
using RecipeSelectedCardContainer = GameAssembly::ifapp.Game.Scenes.Recipe.RecipeSelectedCardContainer;
using RecipeSelectedLayer = GameAssembly::ifapp.Game.Scenes.Recipe.RecipeSelectedLayer;
using ResultsScene = GameAssembly::ifapp.Game.Scenes.ResultsScene;
using SwappableStandingCharacterContainer = GameAssembly::ifapp.Game.Scenes.SwappableStandingCharacterContainer;

namespace InFalsusCustomResourcesPatcher.Data.Characters;

internal static class CharacterReplacementPatches
{
    // ---------- 名字 ----------

    private static int _cardNameContextDepth;

    private static bool InCardNameContext => _cardNameContextDepth > 0;

    private static void EnterCardNameContext() => _cardNameContextDepth++;

    private static void ExitCardNameContext()
    {
        if (_cardNameContextDepth > 0)
            _cardNameContextDepth--;
    }

    [HarmonyPatch(typeof(Strings), nameof(Strings.Get), new[] { typeof(Strings.Key) })]
    [HarmonyPostfix]
    private static void StringsGetPostfix(Strings.Key key, ref string __result)
    {
        if (InCardNameContext)
        {
            if (CharacterReplacementCatalog.TryGetCardName(key, out string cardName))
                __result = cardName;
            return;
        }

        if (CharacterReplacementCatalog.TryGetHubName(key, out string hubName))
            __result = hubName;
    }

    /// <summary>
    /// Get(Key, out Localization) 不能用 HarmonyPatch 的 typeof(...).MakeByRefType()
    /// 写进特性，所以在 CharacterReplacementUtil.Init 里手动补丁。
    /// </summary>
    internal static void StringsGetWithLocalizationPostfix(
        Strings.Key key,
        ref string __result)
    {
        if (InCardNameContext)
        {
            if (CharacterReplacementCatalog.TryGetCardName(key, out string cardName))
                __result = cardName;
            return;
        }

        if (CharacterReplacementCatalog.TryGetHubName(key, out string hubName))
            __result = hubName;
    }

    [HarmonyPatch(typeof(HubScene), nameof(HubScene._uK))]
    [HarmonyPrefix]
    private static bool HubSceneNamePrefix(
        [HarmonyArgument(0)] CharacterIdentifier character,
        ref string __result)
    {
        if (CharacterReplacementCatalog.TryGetHubName(character, out string name))
        {
            __result = name;
            return false;
        }

        return true;
    }

    // ---------- 主界面 / 结算界面左侧立绘 ----------

    [HarmonyPatch(typeof(HubScene), nameof(HubScene.Awake))]
    [HarmonyPrefix]
    private static void HubSceneAwakePrefix(HubScene __instance)
    {
        __instance.characterContainerAssets =
            CharacterReplacementUtil.ResolveStandingAssets(__instance.characterContainerAssets);
    }

    [HarmonyPatch(typeof(ResultsScene), nameof(ResultsScene.Start))]
    [HarmonyPrefix]
    private static void ResultsSceneStartPrefix(ResultsScene __instance)
    {
        __instance.characterContainerAssets =
            CharacterReplacementUtil.ResolveStandingAssets(__instance.characterContainerAssets);
    }

    [HarmonyPatch(typeof(ResultsScene), nameof(ResultsScene.Start))]
    [HarmonyPostfix]
    private static void ResultsSceneStartPostfix(ResultsScene __instance)
    {
        // Start 里可能已经实例化了左侧立绘；这里按 container.character 兜底一次。
        CharacterReplacementUtil.ApplyToStandingContainer(__instance.characterContainer);
    }

    [HarmonyPatch(typeof(SwappableStandingCharacterContainer), nameof(SwappableStandingCharacterContainer._lq))]
    [HarmonyPostfix]
    private static void SwappableStandingCharacterContainerSwapPostfix(
        SwappableStandingCharacterContainer __instance,
        [HarmonyArgument(0)] CharacterIdentifier character)
    {
        // 主界面如果使用预先实例化的 characterToContainer，这条路径确保切换后也应用替换。
        CharacterReplacementUtil.ApplyToSwappable(__instance, character);
    }

    // ---------- 卡牌界面角色头像 ----------

    [HarmonyPatch(typeof(RecipeSelectedLayer), nameof(RecipeSelectedLayer.Awake))]
    [HarmonyPrefix]
    private static void RecipeSelectedLayerAwakePrefix(RecipeSelectedLayer __instance)
    {
        __instance.selectedLayerMaterials =
            CharacterReplacementUtil.ResolveCardMaterials(__instance.selectedLayerMaterials);
    }

    [HarmonyPatch(typeof(RecipeSelectedLayer), nameof(RecipeSelectedLayer._LX))]
    [HarmonyPrefix]
    private static void RecipeSelectedLayerListPrefix(RecipeSelectedLayer __instance)
    {
        EnterCardNameContext();
    }

    [HarmonyPatch(typeof(RecipeSelectedLayer), nameof(RecipeSelectedLayer._LX))]
    [HarmonyFinalizer]
    private static Exception RecipeSelectedLayerListFinalizer(Exception __exception)
    {
        ExitCardNameContext();
        return __exception;
    }

    [HarmonyPatch(typeof(RecipeSelectedLayer), nameof(RecipeSelectedLayer._mX))]
    [HarmonyPrefix]
    private static void RecipeSelectedLayerSetRecipePrefix(RecipeSelectedLayer __instance)
    {
        EnterCardNameContext();
        __instance.selectedLayerMaterials =
            CharacterReplacementUtil.ResolveCardMaterials(__instance.selectedLayerMaterials);
    }

    [HarmonyPatch(typeof(RecipeSelectedLayer), nameof(RecipeSelectedLayer._MX))]
    [HarmonyPrefix]
    private static void RecipeSelectedLayerSetRecipe2Prefix(RecipeSelectedLayer __instance)
    {
        EnterCardNameContext();
        __instance.selectedLayerMaterials =
            CharacterReplacementUtil.ResolveCardMaterials(__instance.selectedLayerMaterials);
    }

    [HarmonyPatch(typeof(CenterRecipeCardContainer), nameof(CenterRecipeCardContainer._Cu))]
    [HarmonyPrefix]
    private static void CenterRecipeCardContainerSetRecipePrefix(
        CenterRecipeCardContainer __instance)
    {
        EnterCardNameContext();
        __instance.selectedLayerMaterials =
            CharacterReplacementUtil.ResolveCardMaterials(__instance.selectedLayerMaterials);
    }

    [HarmonyPatch(typeof(RecipeSelectedLayer), nameof(RecipeSelectedLayer._mX))]
    [HarmonyFinalizer]
    private static Exception RecipeSelectedLayerSetRecipeFinalizer(Exception __exception)
    {
        ExitCardNameContext();
        return __exception;
    }

    [HarmonyPatch(typeof(RecipeSelectedLayer), nameof(RecipeSelectedLayer._MX))]
    [HarmonyFinalizer]
    private static Exception RecipeSelectedLayerSetRecipe2Finalizer(Exception __exception)
    {
        ExitCardNameContext();
        return __exception;
    }

    [HarmonyPatch(typeof(CenterRecipeCardContainer), nameof(CenterRecipeCardContainer._Cu))]
    [HarmonyFinalizer]
    private static Exception CenterRecipeCardContainerSetRecipeFinalizer(Exception __exception)
    {
        ExitCardNameContext();
        return __exception;
    }

    [HarmonyPatch(typeof(RecipeSelectedCardContainer), nameof(RecipeSelectedCardContainer._kX))]
    [HarmonyPrefix]
    private static void RecipeSelectedCardContainerSetRecipePrefix(
        RecipeSelectedCardContainer __instance)
    {
        EnterCardNameContext();
        __instance.selectedLayerMaterials =
            CharacterReplacementUtil.ResolveCardMaterials(__instance.selectedLayerMaterials);
    }

    [HarmonyPatch(typeof(RecipeSelectedCardContainer), nameof(RecipeSelectedCardContainer._kX))]
    [HarmonyFinalizer]
    private static Exception RecipeSelectedCardContainerSetRecipeFinalizer(Exception __exception)
    {
        ExitCardNameContext();
        return __exception;
    }

    [HarmonyPatch(typeof(CraftingConfirmationCharacterContainer), nameof(CraftingConfirmationCharacterContainer._wC))]
    [HarmonyPrefix]
    private static void CraftingConfirmationCharacterPrefix(
        CraftingConfirmationCharacterContainer __instance)
    {
        EnterCardNameContext();
    }

    [HarmonyPatch(typeof(CraftingConfirmationCharacterContainer), nameof(CraftingConfirmationCharacterContainer._wC))]
    [HarmonyFinalizer]
    private static Exception CraftingConfirmationCharacterFinalizer(Exception __exception)
    {
        ExitCardNameContext();
        return __exception;
    }
}
