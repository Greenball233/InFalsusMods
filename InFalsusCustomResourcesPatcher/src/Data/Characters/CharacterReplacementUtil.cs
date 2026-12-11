extern alias GameAssembly;

using HarmonyLib;
using ifapp.Game.Data;
using Str;
using InFalsusCustomResourcesPatcher.Common;
using InFalsusCustomResourcesPatcher.Data.Common;
using InFalsusCustomResourcesPatcher.Scenes;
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
    private static readonly Dictionary<int, AppliedStandingMaterial> AppliedStandingMaterials = new();
    private static readonly Dictionary<CharacterIdentifier, Material> CardAvatarMaterials = new();
    private static readonly HashSet<int> ClonedStandingContainers = new();
    private static readonly Dictionary<int, Material> ClonedMaterials = new();
    private static readonly Dictionary<int, Texture> ClonedTextures = new();

    private sealed class AppliedStandingMaterial
    {
        public CharacterIdentifier Character;
        public Material Material;
    }

    private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>
        CloneMaterials(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material> source)
    {
        if (source == null)
            return null;

        var copy = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(
            source.Length);
        for (int i = 0; i < source.Length; i++)
        {
            Material material = CloneMaterial(source[i]);
            if (material != null)
                copy[i] = material;
        }

        return copy;
    }

    private static Material CloneMaterial(Material source)
    {
        if (source == null)
            return null;

        int sourceId = source.GetInstanceID();
        if (ClonedMaterials.TryGetValue(sourceId, out Material cached) &&
            cached != null)
        {
            return cached;
        }

        Material copy = Object.Instantiate(source);
        copy.name = source.name;
        ClonedMaterials[sourceId] = copy;
        KeepAlive.Add(copy);

        // Material 只复制对象本身还不够，它引用的贴图也来自 bundle；
        // bundle 卸载时贴图会被销毁，所以这里把贴图也复制一份。
        foreach (string propertyName in source.GetPropertyNames(MaterialPropertyType.Texture))
        {
            Texture texture = source.GetTexture(propertyName);
            if (texture == null)
                continue;

            int textureId = texture.GetInstanceID();
            if (ClonedTextures.TryGetValue(textureId, out Texture cachedTexture) &&
                cachedTexture != null)
            {
                copy.SetTexture(propertyName, cachedTexture);
                continue;
            }

            if (texture is Texture2D texture2D)
            {
                Texture2D textureCopy = Object.Instantiate(texture2D);
                textureCopy.name = texture2D.name;
                copy.SetTexture(propertyName, textureCopy);
                ClonedTextures[textureId] = textureCopy;
                KeepAlive.Add(textureCopy);
            }
            else
            {
                // Cubemap / RenderTexture 等暂不复制，只保持引用。
                copy.SetTexture(propertyName, texture);
                ClonedTextures[textureId] = texture;
                KeepAlive.Add(texture);
            }
        }

        return copy;
    }

    private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color>
        CloneColors(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color> source)
    {
        if (source == null)
            return null;

        var copy = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color>(
            source.Length);
        for (int i = 0; i < source.Length; i++)
            copy[i] = source[i];
        return copy;
    }

    private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<
        RecipeSelectedLayerMaterials.ColorPair> CloneColorPairs(
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<
            RecipeSelectedLayerMaterials.ColorPair> source)
    {
        if (source == null)
            return null;

        var copy = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<
            RecipeSelectedLayerMaterials.ColorPair>(source.Length);
        for (int i = 0; i < source.Length; i++)
            copy[i] = source[i];
        return copy;
    }

    private static GameObject _templateRoot;

    private static readonly GlobalAssetOverride<StandingCharacterContainerAssets> StandingOverride =
        new((source, copy) =>
            {
                // 只复制我们自己会改的数组；其它字段保留本次新加载原资源的引用。
                copy.CharacterToStandingSpritePrefab =
                    Il2CppArrayUtil.Clone(source.CharacterToStandingSpritePrefab);
            },
            " (Custom Characters)",
            reuseReplacement: true, isUsable: IsStandingAssetsUsable);

    private static readonly GlobalAssetOverride<RecipeSelectedLayerMaterials> CardMaterialsOverride =
        new((source, copy) =>
            {
                // 整个 RecipeSelectedLayerMaterials 的所有数组都深拷贝。
                // 只拷 characterIconMaterials 时，其它数组仍和原资源共享。
                // 只复制会改的数组；其它数组保留本次新加载原资源的引用。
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

            // From == To 是同一场景重载，不应该改变当前 RecipeScene 上下文。
            SceneTransitionWatcher.Transitioning += scene =>
            {
                if (string.Equals(scene.From, scene.To, StringComparison.Ordinal))
                    return;

                CharacterReplacementPatches.SetRecipeSceneActive(
                    scene.To == SceneTransition.RecipeScene);
            };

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
        // 不再替换 CharacterToStandingSpritePrefab。
        // 立绘统一在运行时 StandingCharacterContainer 实例上替换材质，
        // 避免克隆 prefab / 替换资产表带来的生命周期问题。
        return current;
    }

    /// <summary>
    /// 卡牌头像材质直接按 CharacterIdentifier 从原材质复制，
    /// 不改 RecipeSelectedLayerMaterials 这个 ScriptableObject 本身。
    /// </summary>
    public static RecipeSelectedLayerMaterials ResolveCardMaterials(
        RecipeSelectedLayerMaterials current)
    {
        if (!CharacterReplacementCatalog.HasCardAvatarReplacements ||
            current == null ||
            !HasCompleteCardIcons(current))
        {
            return current;
        }

        RecipeSelectedLayerMaterials replacement = CardMaterialsOverride.Get(current);
        if (replacement == null)
            return current;

        ApplyCardAvatarReplacements(replacement);
        return replacement;
    }

    public static bool TryGetCardAvatarMaterial(
        RecipeSelectedLayerMaterials materials,
        CharacterIdentifier character,
        out Material material)
    {
        material = null;

        if (materials == null ||
            !CharacterReplacementCatalog.TryGet(character, out CharacterReplacement replacement) ||
            replacement.CardAvatar == null)
        {
            return false;
        }

        var icons = materials.characterIconMaterials;
        if (icons == null)
            return false;

        int index = GetCharacterIndex(character, icons.Length);
        if ((uint)index >= (uint)icons.Length)
            return false;

        string expectedName = $"CustomCardAvatar_{character}";
        Material source = icons[index];

        if (source != null && source.name == expectedName)
        {
            material = source;
            return true;
        }

        if (CardAvatarMaterials.TryGetValue(character, out material) &&
            material != null &&
            material.name == expectedName)
        {
            return true;
        }

        material = MaterialTextureUtil.CloneWithTexture(
            source,
            replacement.CardAvatar,
            expectedName);
        if (material == null)
            return false;

        CardAvatarMaterials[character] = material;
        KeepAlive.Add(material);
        return true;
    }

    /// <summary>
    /// 用当前记录的原资源重建副本。资源重新加载后可主动调用。
    /// </summary>
    public static void Refresh()
    {
        AppliedStandingMaterials.Clear();
        CardAvatarMaterials.Clear();
        ClonedStandingContainers.Clear();
        ClonedMaterials.Clear();
        ClonedTextures.Clear();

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

        // 没配置自定义立绘的槽位也复制一份，避免 bundle 卸载后数组里留下
        // 已销毁的原始 prefab。典型情况是第 6 个 Freya 槽位。
        for (int i = 0; i < prefabs.Length; i++)
        {
            StandingCharacterContainer original = prefabs[i];
            if (original == null ||
                original.name.StartsWith("CustomStanding_", StringComparison.Ordinal))
            {
                continue;
            }

            StandingCharacterContainer clone = CloneStandingTemplate(original);
            if (clone != null)
                prefabs[i] = clone;
        }

        assets.CharacterToStandingSpritePrefab = prefabs;
    }

    private static StandingCharacterContainer CloneStandingTemplate(
        StandingCharacterContainer original)
    {
        GameObject clone = Object.Instantiate(original.gameObject);
        clone.name = original.name + " (Custom Characters)";
        DisableAudioComponents(clone, "立绘模板");

        StandingCharacterContainer container = clone.GetComponent<StandingCharacterContainer>();
        if (container == null)
        {
            Object.Destroy(clone);
            return null;
        }

        container.character = original.character;

        EnsureTemplateRoot();
        clone.transform.SetParent(_templateRoot.transform, false);

        int instanceId = container.GetInstanceID();
        if (ClonedStandingContainers.Add(instanceId))
            CloneStandingContainerMaterials(container);

        KeepAlive.Add(clone);
        return container;
    }

    private static StandingCharacterContainer BuildStandingContainer(
        StandingCharacterContainer original,
        CharacterReplacement replacement)
    {
        GameObject clone = Object.Instantiate(original.gameObject);
        clone.name = $"CustomStanding_{replacement.Character}";
        DisableAudioComponents(clone, "自定义立绘");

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
        CharacterReplacement replacement,
        bool force = false)
    {
        if (container == null ||
            replacement.Standing == null)
        {
            return false;
        }

        // prefab 资产没有有效 scene；不要改游戏原始 prefab。
        if (!container.gameObject.scene.IsValid())
            return false;

        Constrained2D target = SelectStandingLayer(container, replacement, out int layerIndex);
        if (target == null)
        {
            Plugin.Instance?.Log.LogError(
                $"角色 {replacement.Character} 找不到可替换的立绘层");
            return false;
        }

        int instanceId = container.GetInstanceID();
        if (ClonedStandingContainers.Add(instanceId))
            CloneStandingContainerMaterials(container);

        string expectedName = $"CustomStanding_{replacement.Character}";

        // 目标层已经是我们给同一个角色生成的材质时不重复建材质。
        if (target._H != null &&
            target._H.name == expectedName)
        {
            return true;
        }

        if (!force &&
            AppliedStandingMaterials.TryGetValue(instanceId, out AppliedStandingMaterial applied) &&
            applied.Character == replacement.Character &&
            applied.Material != null &&
            target._H == applied.Material)
        {
            return true;
        }

        Material sourceMaterial = target._H ?? FindFirstStandingMaterial(container);
        Material customMaterial = MaterialTextureUtil.CloneWithTexture(
            sourceMaterial,
            replacement.Standing,
            expectedName);
        if (customMaterial == null)
            return false;

        target._irA(customMaterial, true);
        target.gameObject.SetActive(true);

        if (replacement.HideOtherStandingLayers)
            HideOtherLayers(container, target, layerIndex);

        AppliedStandingMaterials[instanceId] = new AppliedStandingMaterial
        {
            Character = replacement.Character,
            Material = customMaterial
        };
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
        CharacterIdentifier character,
        bool force = false)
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
            ApplyStandingContainer(container, replacement, force);
    }

    /// <summary>
    /// 把该 Swappable 的全部角色容器都应用替换。
    /// 角色选择界面的 center/left/right 是三个 Swappable，邻位剪影不一定走当前 _lq，
    /// 所以这里按每个容器的 character 字段全部处理。
    /// </summary>
    public static void ApplyToSwappableAll(
        SwappableStandingCharacterContainer swappable,
        bool force = false)
    {
        if (swappable == null)
            return;

        var containers = swappable.characterToContainer;
        if (containers == null)
            return;

        for (int i = 0; i < containers.Length; i++)
        {
            StandingCharacterContainer container = containers[i];
            if (container != null)
                ApplyToStandingContainer(container, force: force);
        }
    }

    public static void ApplyToStandingContainer(
        StandingCharacterContainer container,
        bool force = false)
    {
        if (container == null)
            return;

        if (!CharacterReplacementCatalog.TryGet(
                container.character,
                out CharacterReplacement replacement))
        {
            return;
        }

        ApplyStandingContainer(container, replacement, force);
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

            Constrained2D target = SelectStandingLayer(entry, replacement, out _);
            if (target == null ||
                target._H == null ||
                !target._H.name.StartsWith("CustomStanding_", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasCompleteCardIcons(RecipeSelectedLayerMaterials materials)
    {
        var icons = materials?.characterIconMaterials;
        if (icons == null || icons.Length < 5)
            return false;

        for (int i = 0; i < 5; i++)
        {
            if (icons[i] == null)
                return false;
        }

        return true;
    }

    private static void ApplyCardAvatarReplacements(RecipeSelectedLayerMaterials materials)
    {
        var icons = materials.characterIconMaterials;
        if (icons == null)
            return;

        foreach (CharacterReplacement replacement in CharacterReplacementCatalog.All)
        {
            if (replacement.CardAvatar == null)
                continue;

            int index = GetCharacterIndex(replacement.Character, icons.Length);
            if ((uint)index >= (uint)icons.Length)
                continue;

            if (TryGetCardAvatarMaterial(materials, replacement.Character, out Material material))
                icons[index] = material;
        }

        materials.characterIconMaterials = icons;
    }

    private static bool IsCardMaterialsUsable(RecipeSelectedLayerMaterials materials)
    {
        if (!HasCompleteCardIcons(materials))
            return false;

        if (!AllMaterialsAlive(materials.colorToRecipeTitleBacking) ||
            !AllMaterialsAlive(materials.characterNameBackingMaterials) ||
            !AllMaterialsAlive(materials.colorToExpandedSideR) ||
            !AllMaterialsAlive(materials.colorToExpandedSideSR) ||
            !AllMaterialsAlive(materials.colorToTopLeftBracketR) ||
            !AllMaterialsAlive(materials.colorToTopLeftBracketSR) ||
            !AllMaterialsAlive(materials.colorToRecipeIconR) ||
            !AllMaterialsAlive(materials.colorToRecipeIconSR) ||
            !AllMaterialsAlive(materials.colorToMasteryBarFill) ||
            !AllMaterialsAlive(materials.masteryStateToIcon))
        {
            return false;
        }

        var icons = materials.characterIconMaterials;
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

    private static bool AllMaterialsAlive(
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material> materials)
    {
        if (materials == null)
            return false;

        for (int i = 0; i < materials.Length; i++)
        {
            if (materials[i] == null)
                return false;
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

            if (HasAudioComponent(layer.gameObject))
            {
                Plugin.Instance?.Log.LogWarning(
                    $"立绘层 {i} 上检测到 AudioSource/AudioListener，跳过隐藏以免影响 BGM");
                continue;
            }

            layer.gameObject.SetActive(false);
        }
    }

    private static bool IsAudioRelatedComponent(Component component)
    {
        if (component == null)
            return false;

        string typeName = component.GetType().Name.ToLowerInvariant();
        return typeName.Contains("audio")
               || typeName.Contains("fmod")
               || typeName.Contains("studioevent")
               || typeName.Contains("eventemitter")
               || typeName.Contains("sound")
               || typeName.Contains("music")
               || typeName.Contains("bgm")
               || typeName.Contains("snapshot");
    }

    private static bool HasAudioComponent(GameObject gameObject)
    {
        if (gameObject == null)
            return false;

        foreach (Component component in gameObject.GetComponentsInChildren<Component>(true))
        {
            if (IsAudioRelatedComponent(component))
                return true;
        }

        return false;
    }

    private static void DisableAudioComponents(GameObject gameObject, string context)
    {
        if (gameObject == null)
            return;

        foreach (Component component in gameObject.GetComponentsInChildren<Component>(true))
        {
            if (!IsAudioRelatedComponent(component))
                continue;

            if (component is Behaviour behaviour)
                behaviour.enabled = false;

            Plugin.Instance?.Log.LogWarning(
                $"{context} 克隆时检测到 {component.GetType().Name}，已禁用，避免复制音频源");
        }
    }

    private static void CloneStandingContainerMaterials(StandingCharacterContainer container)
    {
        Constrained2D self = container.self;
        if (self?._H != null)
            self._irA(CloneMaterial(self._H), true);

        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Constrained2D>
            layers = container.characterContainers;

        if (layers == null)
            return;

        for (int i = 0; i < layers.Length; i++)
        {
            Constrained2D layer = layers[i];
            if (layer?._H != null)
                layer._irA(CloneMaterial(layer._H), true);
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
