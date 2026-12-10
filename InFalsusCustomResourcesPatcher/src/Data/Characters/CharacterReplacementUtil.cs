extern alias GameAssembly;

using HarmonyLib;
using ifapp.Game.Data;
using Str;
using InFalsusCustomResourcesPatcher.Common;
using InFalsusCustomResourcesPatcher.Data.Common;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Constrained2D = ifapp.Game.UI.Common.Constrained2D;
using RecipeSelectedLayerMaterials = GameAssembly::ifapp.Game.Scenes.Recipe.RecipeSelectedLayerMaterials;
using StandingCharacterContainer = GameAssembly::ifapp.Game.Scenes.StandingCharacterContainer;
using StandingCharacterContainerAssets = GameAssembly::ifapp.Game.Scenes.StandingCharacterContainerAssets;
using SwappableStandingCharacterContainer = GameAssembly::ifapp.Game.Scenes.SwappableStandingCharacterContainer;

namespace InFalsusCustomResourcesPatcher.Data.Characters;

/// <summary>
/// 角色显示替换的运行时装配。
///
/// 只替换全局资源表里的五个索引，不新增 CharacterIdentifier：
/// - StandingCharacterContainerAssets.CharacterToStandingSpritePrefab
///   -> 主界面左侧立绘 + 结算界面左侧立绘
/// - RecipeSelectedLayerMaterials.characterIconMaterials
///   -> 卡牌界面角色头像
/// - Strings.Get(Key) -> 主界面 / 卡牌界面角色名
///
/// Encounter 头像（CharacterUniversalIconMapping）不在这里处理。
/// </summary>
public static class CharacterReplacementUtil
{
    private static readonly List<Object> KeepAlive = new();
    private static readonly Dictionary<int, Material> AppliedStandingMaterials = new();

    private static GameObject _templateRoot;

    private static readonly GlobalAssetOverride<StandingCharacterContainerAssets> StandingOverride =
        new((source, copy) =>
            {
                copy.CharacterToStandingSpritePrefab =
                    Il2CppArrayUtil.Clone(source.CharacterToStandingSpritePrefab);
                copy.CharacterToRemembranceBackingMaterials =
                    Il2CppArrayUtil.Clone(source.CharacterToRemembranceBackingMaterials);
            },
            " (Custom Characters)",
            reuseReplacement: true, isUsable: IsStandingAssetsUsable);

    private static readonly GlobalAssetOverride<RecipeSelectedLayerMaterials> CardMaterialsOverride =
        new((source, copy) =>
            {
                copy.characterIconMaterials =
                    Il2CppArrayUtil.Clone(source.characterIconMaterials);
            },
            " (Custom Characters)",
            reuseReplacement: true, isUsable: IsCardMaterialsUsable);

    public static void Init(Harmony harmony)
    {
        try
        {
            harmony.PatchAll(typeof(CharacterReplacementPatches));

            // Get(Key, out Localization) 的 out 参数无法写进 HarmonyPatch 特性。
            var getWithLocalization = AccessTools.Method(
                typeof(Strings),
                nameof(Strings.Get),
                new[] { typeof(Strings.Key), typeof(Strings.Localization).MakeByRefType() });
            if (getWithLocalization != null)
            {
                harmony.Patch(
                    getWithLocalization,
                    postfix: new HarmonyMethod(
                        typeof(CharacterReplacementPatches),
                        nameof(CharacterReplacementPatches.StringsGetWithLocalizationPostfix)));
            }
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError("角色显示替换 Harmony 补丁失败");
            Plugin.Instance?.Log.LogError(e);
        }
    }

    public static StandingCharacterContainerAssets ResolveStandingAssets(
        StandingCharacterContainerAssets current)
    {
        if (!CharacterReplacementCatalog.HasStandingReplacements)
            return current;

        StandingCharacterContainerAssets replacement = StandingOverride.Get(current);
        if (replacement == null)
            return current;

        ApplyStandingReplacements(replacement);
        return replacement;
    }

    public static RecipeSelectedLayerMaterials ResolveCardMaterials(
        RecipeSelectedLayerMaterials current)
    {
        if (!CharacterReplacementCatalog.HasCardAvatarReplacements)
            return current;

        RecipeSelectedLayerMaterials replacement = CardMaterialsOverride.Get(current);
        if (replacement == null)
            return current;

        ApplyCardAvatarReplacements(replacement);
        return replacement;
    }

    /// <summary>
    /// 用当前记录的原资源重建副本。资源重新加载后可主动调用。
    /// </summary>
    public static void Refresh()
    {
        AppliedStandingMaterials.Clear();

        StandingOverride.Refresh();
        if (StandingOverride.Replacement != null)
            ApplyStandingReplacements(StandingOverride.Replacement);

        CardMaterialsOverride.Refresh();
        if (CardMaterialsOverride.Replacement != null)
            ApplyCardAvatarReplacements(CardMaterialsOverride.Replacement);
    }

    private static void ApplyStandingReplacements(StandingCharacterContainerAssets assets)
    {
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<StandingCharacterContainer>
            prefabs = assets.CharacterToStandingSpritePrefab;

        if (prefabs == null)
            return;

        foreach (CharacterReplacement replacement in CharacterReplacementCatalog.All)
        {
            if (replacement.Standing == null)
                continue;

            int index = GetCharacterIndex(replacement.Character, prefabs.Length);
            if ((uint)index >= (uint)prefabs.Length)
                continue;

            StandingCharacterContainer original = prefabs[index];
            if (original == null)
                continue;

            // 已经是我们生成的模板，不要重复克隆。
            if (original.name.StartsWith("CustomStanding_", StringComparison.Ordinal))
                continue;

            StandingCharacterContainer custom =
                BuildStandingContainer(original, replacement);
            if (custom != null)
                prefabs[index] = custom;
        }

        assets.CharacterToStandingSpritePrefab = prefabs;
    }

    private static void ApplyCardAvatarReplacements(RecipeSelectedLayerMaterials materials)
    {
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>
            icons = materials.characterIconMaterials;

        if (icons == null)
            return;

        foreach (CharacterReplacement replacement in CharacterReplacementCatalog.All)
        {
            if (replacement.CardAvatar == null)
                continue;

            int index = GetCharacterIndex(replacement.Character, icons.Length);
            if ((uint)index >= (uint)icons.Length)
                continue;

            Material source = icons[index];
            if (source != null &&
                source.name.StartsWith("CustomCardAvatar_", StringComparison.Ordinal))
            {
                continue;
            }

            Material custom = MaterialTextureUtil.CloneWithTexture(
                source,
                replacement.CardAvatar,
                $"CustomCardAvatar_{replacement.Character}");
            if (custom == null)
                continue;

            icons[index] = custom;
            KeepAlive.Add(custom);
        }

        materials.characterIconMaterials = icons;
    }

    private static StandingCharacterContainer BuildStandingContainer(
        StandingCharacterContainer original,
        CharacterReplacement replacement)
    {
        GameObject clone = Object.Instantiate(original.gameObject);
        clone.name = $"CustomStanding_{replacement.Character}";

        StandingCharacterContainer container = clone.GetComponent<StandingCharacterContainer>();
        if (container == null)
        {
            Object.Destroy(clone);
            Plugin.Instance?.Log.LogError(
                $"克隆立绘失败：{original.name} 上没有 StandingCharacterContainer");
            return null;
        }

        container.character = original.character;

        // 放进常驻模板根节点，避免场景卸载时被销毁。
        // 根节点 inactive，所以模板本身不会渲染；GameObject.activeSelf 保持 true，
        // 游戏 Instantiate 出来的对象就是 active 的。
        EnsureTemplateRoot();
        clone.transform.SetParent(_templateRoot.transform, false);

        if (!ApplyStandingContainer(container, replacement))
        {
            Object.Destroy(clone);
            return null;
        }

        KeepAlive.Add(clone);
        return container;
    }

    /// <summary>
    /// 把替换立绘应用到已经实例化的 StandingCharacterContainer。
    /// 用于主界面 SwappableStandingCharacterContainer 和结算界面的运行时兜底。
    /// </summary>
    public static bool ApplyStandingContainer(
        StandingCharacterContainer container,
        CharacterReplacement replacement)
    {
        if (container == null || replacement.Standing == null)
            return false;

        // prefab 资产没有有效 scene；不要改游戏原始 prefab。
        if (!container.gameObject.scene.IsValid())
            return false;

        int instanceId = container.GetInstanceID();
        if (AppliedStandingMaterials.TryGetValue(instanceId, out Material applied) &&
            applied != null)
        {
            return true;
        }

        Constrained2D target = SelectStandingLayer(container, replacement, out int layerIndex);
        if (target == null)
        {
            Plugin.Instance?.Log.LogError(
                $"角色 {replacement.Character} 找不到可替换的立绘层");
            return false;
        }

        Material sourceMaterial = target._H ?? FindFirstStandingMaterial(container);
        Material customMaterial = MaterialTextureUtil.CloneWithTexture(
            sourceMaterial,
            replacement.Standing,
            $"CustomStanding_{replacement.Character}");
        if (customMaterial == null)
            return false;

        target._irA(customMaterial, true);
        target.gameObject.SetActive(true);

        if (replacement.HideOtherStandingLayers)
            HideOtherLayers(container, target, layerIndex);

        AppliedStandingMaterials[instanceId] = customMaterial;
        KeepAlive.Add(customMaterial);

        Plugin.Instance?.Log.LogInfo(
            $"角色立绘替换 {replacement.Character}: " +
            $"layers={container.characterContainers?.Length ?? 0}, " +
            $"layer={layerIndex}, source={sourceMaterial?.name ?? "<none>"}");

        return true;
    }

    /// <summary>
    /// 主界面 SwappableStandingCharacterContainer 切换角色后的兜底。
    /// 即使 HubScene 使用的是预先实例化的 characterToContainer，也能命中。
    /// </summary>
    public static void ApplyToSwappable(
        SwappableStandingCharacterContainer swappable,
        CharacterIdentifier character)
    {
        if (swappable == null ||
            !CharacterReplacementCatalog.TryGet(character, out CharacterReplacement replacement) ||
            replacement.Standing == null)
        {
            return;
        }

        var containers = swappable.characterToContainer;
        if (containers == null)
            return;

        int index = GetCharacterIndex(character, containers.Length);
        if ((uint)index >= (uint)containers.Length)
            return;

        StandingCharacterContainer container = containers[index];
        if (container != null)
            ApplyStandingContainer(container, replacement);
    }

    public static void ApplyToStandingContainer(StandingCharacterContainer container)
    {
        if (container == null)
            return;

        if (!CharacterReplacementCatalog.TryGet(
                container.character,
                out CharacterReplacement replacement))
        {
            return;
        }

        ApplyStandingContainer(container, replacement);
    }

    private static bool IsStandingAssetsUsable(StandingCharacterContainerAssets assets)
    {
        var prefabs = assets.CharacterToStandingSpritePrefab;
        if (prefabs == null)
            return false;

        foreach (CharacterReplacement replacement in CharacterReplacementCatalog.All)
        {
            if (replacement.Standing == null)
                continue;

            int index = GetCharacterIndex(replacement.Character, prefabs.Length);
            if ((uint)index >= (uint)prefabs.Length)
                continue;

            StandingCharacterContainer entry = prefabs[index];
            if (entry == null ||
                !entry.name.StartsWith("CustomStanding_", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsCardMaterialsUsable(RecipeSelectedLayerMaterials materials)
    {
        var icons = materials.characterIconMaterials;
        if (icons == null)
            return false;

        foreach (CharacterReplacement replacement in CharacterReplacementCatalog.All)
        {
            if (replacement.CardAvatar == null)
                continue;

            int index = GetCharacterIndex(replacement.Character, icons.Length);
            if ((uint)index >= (uint)icons.Length)
                continue;

            Material entry = icons[index];
            if (entry == null ||
                !entry.name.StartsWith("CustomCardAvatar_", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static int GetCharacterIndex(CharacterIdentifier character, int length)
    {
        int direct = (int)character;
        if ((uint)direct < (uint)length)
            return direct;

        // 五个卡牌槽位与 CharacterIdentifier 0..4 一致：Nia/Mei/Ayame/Iris/Story。
        // Freya(5) 不在卡牌槽位里，不能回退到 Story 槽。
        return -1;
    }

    private static Constrained2D SelectStandingLayer(
        StandingCharacterContainer container,
        CharacterReplacement replacement,
        out int layerIndex)
    {
        layerIndex = -1;

        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Constrained2D>
            layers = container.characterContainers;

        if (layers != null && layers.Length > 0)
        {
            layerIndex = Math.Clamp(replacement.StandingLayer, 0, layers.Length - 1);
            Constrained2D layer = layers[layerIndex];
            if (layer != null)
                return layer;

            for (int i = 0; i < layers.Length; i++)
            {
                layer = layers[i];
                if (layer == null)
                    continue;

                layerIndex = i;
                return layer;
            }
        }

        layerIndex = -1;
        return container.self;
    }

    private static void HideOtherLayers(
        StandingCharacterContainer container,
        Constrained2D keep,
        int keepIndex)
    {
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Constrained2D>
            layers = container.characterContainers;

        if (layers == null)
            return;

        for (int i = 0; i < layers.Length; i++)
        {
            Constrained2D layer = layers[i];
            if (layer == null || layer == keep || i == keepIndex)
                continue;

            layer.gameObject.SetActive(false);
        }
    }

    private static Material FindFirstStandingMaterial(StandingCharacterContainer container)
    {
        Material material = container.self?._H;
        if (material != null)
            return material;

        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Constrained2D>
            layers = container.characterContainers;

        if (layers != null)
        {
            for (int i = 0; i < layers.Length; i++)
            {
                material = layers[i]?._H;
                if (material != null)
                    return material;
            }
        }

        return null;
    }

    private static void EnsureTemplateRoot()
    {
        if (_templateRoot != null)
            return;

        _templateRoot = new GameObject("InFalsusCharacterReplacementTemplates");
        Object.DontDestroyOnLoad(_templateRoot);
        _templateRoot.SetActive(false);
    }
}
