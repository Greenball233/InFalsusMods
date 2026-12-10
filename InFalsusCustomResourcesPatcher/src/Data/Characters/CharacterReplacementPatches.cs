extern alias GameAssembly;

using HarmonyLib;
using ifapp.Game.Data;
using Str;
using UnityEngine;
using CenterRecipeCardContainer = GameAssembly::ifapp.Game.Scenes.Recipe.CenterRecipeCardContainer;
using RecipeSelectedLayerMaterials = GameAssembly::ifapp.Game.Scenes.Recipe.RecipeSelectedLayerMaterials;
using CharacterSelectLayer = GameAssembly::ifapp.Game.Scenes.CharacterSelectLayer;
using HubScene = GameAssembly::ifapp.Game.Scenes.HubScene;
using RecipeSelectedLayer = GameAssembly::ifapp.Game.Scenes.Recipe.RecipeSelectedLayer;
using ResultsScene = GameAssembly::ifapp.Game.Scenes.ResultsScene;
using SwappableStandingCharacterContainer = GameAssembly::ifapp.Game.Scenes.SwappableStandingCharacterContainer;

namespace InFalsusCustomResourcesPatcher.Data.Characters;

internal static class CharacterReplacementPatches
{
    // ---------- 名字 ----------

    private static int _cardNameContextDepth;
    private static int _hubNameContextDepth;

    private static bool InCardNameContext => _cardNameContextDepth > 0;

    private static bool InHubNameContext => _hubNameContextDepth > 0;

    private static void EnterCardNameContext() => _cardNameContextDepth++;

    private static void ExitCardNameContext()
    {
        if (_cardNameContextDepth > 0)
            _cardNameContextDepth--;
    }

    private static void EnterHubNameContext() => _hubNameContextDepth++;

    private static void ExitHubNameContext()
    {
        if (_hubNameContextDepth > 0)
            _hubNameContextDepth--;
    }

    private static Strings.Localization ResolveLocalization()
    {
        Strings.Localization localization = Strings.targetLocalization;
        return localization == Strings.Localization.Unset
            ? Strings.Localization.English
            : localization;
    }

    private static readonly HashSet<Strings.Key> LoggedHubNameKeys = new();

    private static void ApplyHubName(Strings.Key key, ref string result)
    {
        if (!CharacterReplacementCatalog.TryGetHubName(
                key,
                ResolveLocalization(),
                out string name))
        {
            return;
        }

        result = name;

        if (LoggedHubNameKeys.Add(key))
            Plugin.Instance?.Log.LogInfo($"主界面角色名已替换: {key} -> {name}");
    }

    [HarmonyPatch(typeof(Strings), nameof(Strings.Get), new[] { typeof(Strings.Key) })]
    [HarmonyPostfix]
    private static void StringsGetPostfix(Strings.Key key, ref string __result)
    {
        if (InCardNameContext)
        {
            if (CharacterReplacementCatalog.TryGetCardName(
                    key,
                    ResolveLocalization(),
                    out string cardName))
            {
                __result = cardName;
            }

            return;
        }

        if (InHubNameContext)
            ApplyHubName(key, ref __result);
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
            if (CharacterReplacementCatalog.TryGetCardName(
                    key,
                    ResolveLocalization(),
                    out string cardName))
            {
                __result = cardName;
            }

            return;
        }

        if (InHubNameContext)
            ApplyHubName(key, ref __result);
    }

    // ---------- 主界面角色名 ----------
    //
    // HubScene._uK(CharacterIdentifier) 不是名字 getter，它返回每角色的 BGM
    // 资源路径（1_Nia.wav / 2_Mei.wav / 3_Ayame.wav / 4_Iris.wav / 5_Story.wav），
    // HubScene.Awake 用它构建 _d._Zb 播放列表，所以绝对不能替换。
    //
    // 名字显示走 FastText.SetText(Strings.Key)，在 _tK / _wK 里通过
    // _bh._TlA(character) 取 Key。只在这两个方法期间标记上下文，
    // 让 Strings.Get 的 postfix 替换角色名。

    [HarmonyPatch(typeof(HubScene), nameof(HubScene._tK))]
    [HarmonyPrefix]
    private static void HubSceneSetCharacterPrefix()
    {
        EnterHubNameContext();
    }

    [HarmonyPatch(typeof(HubScene), nameof(HubScene._tK))]
    [HarmonyFinalizer]
    private static Exception HubSceneSetCharacterFinalizer(Exception __exception)
    {
        ExitHubNameContext();
        return __exception;
    }

    [HarmonyPatch(typeof(HubScene), nameof(HubScene._wK))]
    [HarmonyPrefix]
    private static void HubSceneRefreshCharacterNamePrefix()
    {
        EnterHubNameContext();
    }

    [HarmonyPatch(typeof(HubScene), nameof(HubScene._wK))]
    [HarmonyFinalizer]
    private static Exception HubSceneRefreshCharacterNameFinalizer(Exception __exception)
    {
        ExitHubNameContext();
        return __exception;
    }

    // ---------- 主界面 / 结算界面左侧立绘 ----------

    [HarmonyPatch(typeof(HubScene), nameof(HubScene.Awake))]
    [HarmonyPrefix]
    private static void HubSceneAwakePrefix(HubScene __instance)
    {
        var assets = CharacterReplacementUtil.ResolveStandingAssets(
            __instance.characterContainerAssets);
        if (assets != null)
            __instance.characterContainerAssets = assets;
    }

    [HarmonyPatch(typeof(ResultsScene), nameof(ResultsScene.Start))]
    [HarmonyPrefix]
    private static void ResultsSceneStartPrefix(ResultsScene __instance)
    {
        var assets = CharacterReplacementUtil.ResolveStandingAssets(
            __instance.characterContainerAssets);
        if (assets != null)
            __instance.characterContainerAssets = assets;
    }

    [HarmonyPatch(typeof(ResultsScene), nameof(ResultsScene.Start))]
    [HarmonyPostfix]
    private static void ResultsSceneStartPostfix(ResultsScene __instance)
    {
        // Start 里可能已经实例化了左侧立绘；这里按 container.character 兜底一次。
        CharacterReplacementUtil.ApplyToStandingContainer(
            __instance.characterContainer,
            force: true);
    }

    [HarmonyPatch(typeof(SwappableStandingCharacterContainer), nameof(SwappableStandingCharacterContainer._lq))]
    [HarmonyPrefix]
    private static void SwappableStandingCharacterContainerSwapPrefix(
        SwappableStandingCharacterContainer __instance)
    {
        // 切换前强制把该 Swappable 的全部角色容器重新赋值一次，避免 bundle 卸载后
        // 容器里还留着旧材质或原始材质。
        CharacterReplacementUtil.ApplyToSwappableAll(__instance, force: true);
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

    // ---------- 角色选择界面 ----------

    private static void ApplyCharacterSelectContainers(
        CharacterSelectLayer layer,
        bool force = false)
    {
        CharacterReplacementUtil.ApplyToSwappableAll(
            layer.centerCharacterContainer,
            force);
        CharacterReplacementUtil.ApplyToSwappableAll(
            layer.leftCharacterContainer,
            force);
        CharacterReplacementUtil.ApplyToSwappableAll(
            layer.rightCharacterContainer,
            force);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._iI))]
    [HarmonyPrefix]
    private static void CharacterSelectLayerShowPrefix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance, force: true);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._II))]
    [HarmonyPrefix]
    private static void CharacterSelectLayerSelectPrefix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance, force: true);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._jI))]
    [HarmonyPrefix]
    private static void CharacterSelectLayerUpdatePrefix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance, force: true);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._GI))]
    [HarmonyPrefix]
    private static void CharacterSelectLayerUpdate2Prefix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance, force: true);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._MI))]
    [HarmonyPrefix]
    private static void CharacterSelectLayerUpdate3Prefix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance, force: true);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._mI))]
    [HarmonyPrefix]
    private static void CharacterSelectLayerRefreshPrefix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance, force: true);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer.Awake))]
    [HarmonyPrefix]
    private static void CharacterSelectLayerAwakePrefix(CharacterSelectLayer __instance)
    {
        var assets = CharacterReplacementUtil.ResolveStandingAssets(
            __instance.characterContainerAssets);
        if (assets != null)
            __instance.characterContainerAssets = assets;
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer.Awake))]
    [HarmonyPostfix]
    private static void CharacterSelectLayerAwakePostfix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._iI))]
    [HarmonyPostfix]
    private static void CharacterSelectLayerShowPostfix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._II))]
    [HarmonyPostfix]
    private static void CharacterSelectLayerSelectPostfix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._jI))]
    [HarmonyPostfix]
    private static void CharacterSelectLayerUpdatePostfix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._GI))]
    [HarmonyPostfix]
    private static void CharacterSelectLayerUpdate2Postfix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._MI))]
    [HarmonyPostfix]
    private static void CharacterSelectLayerUpdate3Postfix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance);
    }

    [HarmonyPatch(typeof(CharacterSelectLayer), nameof(CharacterSelectLayer._mI))]
    [HarmonyPostfix]
    private static void CharacterSelectLayerRefreshPostfix(CharacterSelectLayer __instance)
    {
        ApplyCharacterSelectContainers(__instance);
    }

    // ---------- 卡牌界面角色头像 ----------

    [HarmonyPatch(typeof(RecipeSelectedLayerMaterials), nameof(RecipeSelectedLayerMaterials._WX))]
    [HarmonyPrefix]
    private static bool RecipeSelectedLayerMaterialsIconPrefix(
        RecipeSelectedLayerMaterials __instance,
        [HarmonyArgument(0)] CharacterIdentifier character,
        ref Material __result)
    {
        if (!CharacterReplacementUtil.TryGetCardAvatarMaterial(
                __instance,
                character,
                out Material material))
        {
            return true;
        }

        __result = material;
        return false;
    }

    [HarmonyPatch(typeof(RecipeSelectedLayer), nameof(RecipeSelectedLayer.Awake))]
    [HarmonyPrefix]
    private static void RecipeSelectedLayerAwakePrefix(RecipeSelectedLayer __instance)
    {
        var materials =
            CharacterReplacementUtil.ResolveCardMaterials(__instance.selectedLayerMaterials);
        if (materials != null)
            __instance.selectedLayerMaterials = materials;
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

        var materials =
            CharacterReplacementUtil.ResolveCardMaterials(__instance.selectedLayerMaterials);
        if (materials != null)
            __instance.selectedLayerMaterials = materials;
    }

    [HarmonyPatch(typeof(RecipeSelectedLayer), nameof(RecipeSelectedLayer._MX))]
    [HarmonyPrefix]
    private static void RecipeSelectedLayerSetRecipe2Prefix(RecipeSelectedLayer __instance)
    {
        EnterCardNameContext();

        var materials =
            CharacterReplacementUtil.ResolveCardMaterials(__instance.selectedLayerMaterials);
        if (materials != null)
            __instance.selectedLayerMaterials = materials;
    }

    [HarmonyPatch(typeof(CenterRecipeCardContainer), nameof(CenterRecipeCardContainer._Cu))]
    [HarmonyPrefix]
    private static void CenterRecipeCardContainerSetRecipePrefix(
        CenterRecipeCardContainer __instance)
    {
        EnterCardNameContext();

        var materials =
            CharacterReplacementUtil.ResolveCardMaterials(__instance.selectedLayerMaterials);
        if (materials != null)
            __instance.selectedLayerMaterials = materials;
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

}
