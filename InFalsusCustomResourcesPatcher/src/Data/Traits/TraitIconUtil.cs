using _l;
using HarmonyLib;
using ifapp.Game.UI.Common;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InFalsusCustomResourcesPatcher.Common;
using InFalsusCustomResourcesPatcher.Data.Common;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

namespace InFalsusCustomResourcesPatcher.Data.Traits;

/// <summary>
/// TraitIconAssets 的获取 / 导出工具。
/// </summary>
public static class TraitIconUtil
{
    /// <summary>所有 TraitIcon 材质使用的 Shader。</summary>
    public const string ShaderName = "Unlit/StenciledUnlitSpriteVertexColorMaskable";


    public static string TraitIconsPath => Path.Combine(Plugin.Instance.PluginRoot, "TraitIcons");

    /// <summary>
    /// 收拢 _customTraitIconAssets 的初始化：
    /// - 已经存在：直接返回；
    /// - 不存在但 _originalTraitIconAssets 存在：复制一份原始资源；
    /// - 两者都不存在：返回 null。
    /// </summary>
    private static TraitIconAssets EnsureCustomTraitIconAssets()
    {
        if (_originalTraitIconAssets != null)
        {
            CaptureVanillaTraitIconCount(_originalTraitIconAssets);

            AssetsOverride.Get(_originalTraitIconAssets);
        }

        return _customTraitIconAssets;
    }

    /// <summary>
    /// 不能修改游戏原始 ScriptableObject。这里创建一份新的 TraitIconAssets，
    /// 并逐个字段深拷贝其中的数组，保证后续扩写自定义图标时不会动到本体。
    /// </summary>
    /// <summary>
    /// 把原始资源的序列化字段深拷贝到副本。
    /// Material 引用本身是 Unity 资产，不能复制；但所有数组都会创建新数组，
    /// 从而保证写入自定义图标时不会修改原始资源。
    /// </summary>
    private static void DeepCopyBaseAssets(TraitIconAssets source, TraitIconAssets target)
    {
        if (source == null || target == null || SameAsset(source, target))
            return;

        target.EmptySmallFrame = source.EmptySmallFrame;
        target.EmptyLargeFrame = source.EmptyLargeFrame;
        target.ActivationConditionToSmallFrame = CloneMaterials(source.ActivationConditionToSmallFrame);
        target.ActivationConditionToLargeFrame = CloneMaterials(source.ActivationConditionToLargeFrame);
        target.TraitEffectActiveToIcon = CloneMaterials(source.TraitEffectActiveToIcon);
        target.TraitEffectPassiveToIcon = CloneMaterials(source.TraitEffectPassiveToIcon);
        target.TraitTierToSmallIcon = CloneMaterials(source.TraitTierToSmallIcon);
        target.TraitTierToLargeIcon = CloneMaterials(source.TraitTierToLargeIcon);
        target.ActivationConditionToTierLargeIconYOffset =
            CloneFloats(source.ActivationConditionToTierLargeIconYOffset);
        target.GracelessSmallFrame = source.GracelessSmallFrame;
        target.GracelessLargeFrame = source.GracelessLargeFrame;
        target.WingedSmallFrame = source.WingedSmallFrame;
        target.WingedLargeFrame = source.WingedLargeFrame;
        target.EmptySmallFrameMini = source.EmptySmallFrameMini;
        target.EmptyLargeFrameMini = source.EmptyLargeFrameMini;
        target.ActivationConditionToSmallFrameMini = CloneMaterials(source.ActivationConditionToSmallFrameMini);
        target.ActivationConditionToLargeFrameMini = CloneMaterials(source.ActivationConditionToLargeFrameMini);
        target.TraitEffectActiveToIconMini = CloneMaterials(source.TraitEffectActiveToIconMini);
        target.TraitEffectPassiveToIconMini = CloneMaterials(source.TraitEffectPassiveToIconMini);
        target.GracelessSmallFrameMini = source.GracelessSmallFrameMini;
        target.GracelessLargeFrameMini = source.GracelessLargeFrameMini;
        target.WingedSmallFrameMini = source.WingedSmallFrameMini;
        target.WingedLargeFrameMini = source.WingedLargeFrameMini;
    }

    private static Il2CppReferenceArray<Material> CloneMaterials(Il2CppReferenceArray<Material> source)
        => Il2CppArrayUtil.Clone(source);

    private static Il2CppStructArray<float> CloneFloats(Il2CppStructArray<float> source)
    {
        if (source == null)
            return null;

        var copy = new Il2CppStructArray<float>(source.Length);
        for (int i = 0; i < source.Length; i++)
            copy[i] = source[i];

        return copy;
    }

    public static void Init(Harmony harmony)
    {
        harmony.PatchAll(typeof(TraitIconUtil));
        LoadTraitIcons();
    }

    /// <summary>
    /// 官方启动顺序（IDA 确认）：
    /// StartUpScene.Start -> Addressables.InitializeAsync().WaitForCompletion() -> DataAccess._tLA()。
    /// 因此 AssetLoadListener（_tLA Postfix）是稳定时机；这里只走 Addressables 冷加载。
    /// </summary>
    public static bool EnsureLoadedForTraitCreation()
    {
        // 绝对不要在这里手动加载 bundle：Addressables 之后加载同一个文件会失败
        // （another AssetBundle with the same files is already loaded），
        // 导致 StartUpScene 协程 NRE、游戏卡死。
        // 这里只查游戏已经加载好的资源，真正的提取交给 TraitIcon._qsA 前缀补丁。
        if (_originalTraitIconAssets == null)
            Load();

        if (_originalTraitIconAssets == null)
            return false;

        CaptureVanillaTraitIconCount(_originalTraitIconAssets);

        Refresh();
        return true;
    }

    /// <summary>
    /// Trait 追加/绑定更新后，重新尝试把还没有应用的自定义图标放进去。
    /// 资源尚未加载时是安全的空操作。
    /// </summary>
    public static void Refresh()
    {
        TryAppendPendingIconDefinitions(out _);
        TryAppendPendingIcons(out _);
    }

    private static void LoadTraitIcons()
    {
        // 已经成功追加过，或者上次已经解码并等待 TraitIconAssets 加载。
        if (_iconsLoaded)
            return;

        if (HasPendingIconDefinitions() || _pendingIcons.Count > 0)
        {
            TryAppendPendingIconDefinitions(out _);
            TryAppendPendingIcons(out _);
            return;
        }

        if (!Directory.Exists(TraitIconsPath))
        {
            _iconsLoaded = true;
            return;
        }

        Dictionary<string, TraitIconTextureSet> result = new();
        string[] directories = Directory.GetDirectories(TraitIconsPath);
        foreach (string directory in directories)
        {
            string infoPath = Path.Combine(directory, "info.json");
            if (File.Exists(infoPath))
            {
                try
                {
                    CustomTraitIconInfo customTraitIconInfo =
                        JsonConvert.DeserializeObject<CustomTraitIconInfo>(File.ReadAllText(infoPath));
                    if (string.IsNullOrWhiteSpace(customTraitIconInfo.Id))
                        throw new ArgumentException($"{Path.GetDirectoryName(directory)}非法info.json：Id不可为空");

                    customTraitIconInfo.Id = customTraitIconInfo.Id.Trim();
                    if (!CustomIdUtil.IsValid(customTraitIconInfo.Id, out string reason))
                        throw new ArgumentException(
                            $"{Path.GetDirectoryName(directory)}非法info.json：Id不合法（{reason}）");

                    if (result.ContainsKey(customTraitIconInfo.Id))
                        throw new ArgumentException($"{Path.GetDirectoryName(directory)}非法info.json：Id重复");
                    if (string.IsNullOrEmpty(customTraitIconInfo.Active))
                        throw new ArgumentException($"{Path.GetDirectoryName(directory)}非法info.json：Active贴图不可为空");
                    Texture2D active = ReadTexture(Path.Combine(directory, customTraitIconInfo.Active));
                    if (active == null) throw new ArgumentException($"{Path.GetDirectoryName(directory)}非法：Active贴图非法");
                    string[] strings = new[]
                    {
                        customTraitIconInfo.Passive, customTraitIconInfo.ActiveMini, customTraitIconInfo.PassiveMini
                    };
                    Texture2D[] qwq = { null, null, null };
                    for (var i = 0; i < strings.Length; i++)
                    {
                        var s = strings[i];
                        if (string.IsNullOrEmpty(s)) continue;
                        string texturePath = Path.Combine(directory, s);
                        if (!File.Exists(texturePath))
                        {
                            Plugin.Instance.Log.LogWarning($"{Path.GetDirectoryName(directory)}警告：{s}不存在，将使用fallback。");
                            continue;
                        }

                        Texture2D readTexture = ReadTexture(texturePath);
                        if (readTexture == null)
                        {
                            Plugin.Instance.Log.LogWarning($"{Path.GetDirectoryName(directory)}警告：{s}不存在，将使用fallback。");
                            continue;
                        }

                        qwq[i] = readTexture;
                    }

                    result.Add(customTraitIconInfo.Id, (active, qwq[0], qwq[1], qwq[2]));
                }
                catch (Exception e)
                {
                    Plugin.Instance.Log.LogError(e);
                    Plugin.Instance.Log.LogError($"{Path.GetDirectoryName(directory)}不合法，将跳过");
                }
            }
        }

        if (result.Count == 0)
        {
            _iconsLoaded = true;
            return;
        }

        lock (IconIdSync)
        {
            foreach (KeyValuePair<string, TraitIconTextureSet> pair in result)
            {
                if (!CustomIcons.TryGetValue(pair.Key, out CustomTraitIconEntry entry))
                {
                    entry = new CustomTraitIconEntry();
                    CustomIcons[pair.Key] = entry;
                }

                entry.Textures = pair.Value;
            }
        }

        // 数字 Id 不依赖 TraitIconAssets 是否已经加载：Trait 创建时就需要拿到 _WI 值。
        // 材质写入仍然等到 TraitIconAssets 可用后再做。
        AssignPendingIconIds();

        Plugin.Instance.Log.LogInfo(
            "自定义 TraitIcon Id: " + string.Join(", ",
                CustomTraitIconIds
                    .OrderBy(pair => pair.Value)
                    .Select(pair => $"{pair.Key}={pair.Value}")));

        if (TryAppendPendingIconDefinitions(out int[] ids))
        {
            foreach (int id in ids)
            {
                if (id >= 0 && id < _customTraitIconAssets!.TraitEffectActiveToIcon.Length)
                {
                    Plugin.Instance.Log.LogInfo(
                        $"{id} {_customTraitIconAssets.TraitEffectActiveToIcon[id]?.name}");
                }
            }
        }
        else
        {
            Plugin.Instance.Log.LogInfo(
                $"TraitIconAssets 暂未加载或尚未建立绑定，{result.Count} 个自定义图标将在需要时追加");
        }
    }

    private static Texture2D ReadTexture(string filePath)
    {
        if (PngTextureLoader.TryLoad(filePath, out Texture2D texture, out string error))
            return texture;

        Plugin.Instance.Log.LogError($"{filePath} 加载失败: {error}");
        return null;
    }

    /// <summary>
    /// 只查游戏已经加载好的 TraitIconAssets 实例，绝不自己加载 bundle。
    /// 必须在 _tLA Postfix / GenerateNewTraits 之后调用。
    /// </summary>
    public static TraitIconAssets Load()
    {
        if (_originalTraitIconAssets != null)
            return _originalTraitIconAssets;

        try
        {
            foreach (TraitIconAssets assets in Resources.FindObjectsOfTypeAll<TraitIconAssets>())
            {
                if (assets != null && !AssetsOverride.IsReplacement(assets))
                {
                    AssetsOverride.SetOriginal(assets);
                    CaptureVanillaTraitIconCount(assets);
                    return assets;
                }
            }
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning($"查找已加载的 TraitIconAssets 失败: {e.Message}");
        }

        LogLoadDeferred("TraitIconAssets 还没有被游戏加载，稍后再补写自定义图标");
        return null;
    }

    /// <summary>
    /// TraitIconAssets 尚未加载属于正常启动顺序，不是错误，只在 Debug 级别提示一次。
    /// </summary>
    private static void LogLoadDeferred(string message)
    {
        if (_loadWarningLogged)
            return;

        _loadWarningLogged = true;
        Plugin.Instance?.Log.LogDebug(message);
    }

    private static Shader FindSourceTraitIconShader()
    {
        try
        {
            TraitIconAssets source = _originalTraitIconAssets ?? _customTraitIconAssets;
            if (source == null)
                return null;

            Il2CppReferenceArray<Material>[] arrays =
            {
                source.TraitEffectActiveToIcon,
                source.TraitEffectPassiveToIcon,
                source.TraitEffectActiveToIconMini,
                source.TraitEffectPassiveToIconMini
            };

            foreach (Il2CppReferenceArray<Material> materials in arrays)
            {
                if (materials == null)
                    continue;

                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    if (material != null && material.shader != null)
                        return material.shader;
                }
            }
        }
        catch
        {
            // Addressables 卸载期间原对象可能已失效，交给 Shader.Find / 下一轮重试。
        }

        return null;
    }

    public static Shader GetTraitIconShader()
    {
        // 新版游戏把 Shader 放进 Addressables，且不再在 globalgamemanagers 预加载，
        // Shader.Find 可能返回 null；优先从当前已加载的 TraitIconAssets 原材质取 Shader。
        Shader shader = FindSourceTraitIconShader();
        if (shader != null)
            return shader;

        return Shader.Find(ShaderName);
    }

    /// <summary>
    /// 用 TraitIcon 的源 Shader 创建一张新材质，只替换主贴图。
    /// 其他参数使用游戏默认值。
    /// </summary>
    public static Material CreateIconMaterial(Texture mainTexture, string name = "Icon-Custom")
    {
        return CreateIconMaterial(mainTexture, GetTraitIconShader(), name);
    }

    private static Material CreateIconMaterial(Texture mainTexture, Shader shader, string name)
    {
        if (shader == null)
        {
            Plugin.Instance?.Log.LogError($"找不到 Shader: {ShaderName}");
            return null;
        }

        var material = MaterialTextureUtil.CreateWithTexture(
            shader,
            mainTexture,
            name,
            renderQueue: 3000);

        // material.SetFloat("_Lowiro_MaskingParameterIndex", 0f);
        // material.SetFloat("_Lowiro_AlphaMaskThreshold", 0f);
        // material.SetFloat("_Lowiro_EffectType", 0f);
        // material.SetFloat("_ZTest", 4f);
        //
        // material.SetVector("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f));
        // material.SetColor("_Color", Color.white);
        // material.SetVector("_Lowiro_TilingRepeat", new Vector4(0f, 0f, 1f, 1f));
        // material.SetColor("_Lowiro_EffectColor", new Color(1f, 1f, 1f, 0f));
        // material.SetVector("_Lowiro_AlphaMaskTexture_ST", new Vector4(1f, 1f, 0f, 0f));

        // _MainTex_TexelSize / _MainTex_HDR 会在设置纹理后由 Unity 自动更新。
        return material;
    }

    /// <summary>
    /// 原版 _WI 枚举的兜底上界。实际数量以 <see cref="_WI"/> 枚举最大值为准，
    /// 通过 <see cref="GetVanillaTraitIconCount"/> 计算。
    /// </summary>
    public const int DefaultBaseTraitIconCount = 17;

    /// <summary>
    /// 原版 TraitIcon 数量：_WI 枚举最大值 + 1，且不低于
    /// <see cref="DefaultBaseTraitIconCount"/>。不依赖 TraitIconAssets 是否已加载。
    /// </summary>
    private static int GetVanillaTraitIconCount()
    {
        int count = DefaultBaseTraitIconCount;
        foreach (object value in Enum.GetValues(typeof(_WI)))
            count = Math.Max(count, Convert.ToByte(value) + 1);

        return count;
    }

    /// <summary>本次运行内 TraitIcon 字符串 Id -> 数字 Id（含尚未写入材质的 Pending 项）。</summary>
    public static IReadOnlyDictionary<string, int> CustomTraitIconIds
    {
        get
        {
            lock (IconIdSync)
            {
                return CustomIcons
                    .Where(pair => pair.Value.NumericId >= 0)
                    .ToDictionary(pair => pair.Key, pair => pair.Value.NumericId, StringComparer.Ordinal);
            }
        }
    }

    /// <summary>
    /// 数字 Id 是否存在。Pending 也算存在：只要 TraitIcons 目录里有定义，
    /// 数字 Id 就会在 TraitIconAssets 加载前预先分配。
    /// </summary>
    private static bool TryGetAssignedIconId(string iconId, out int numericId)
    {
        lock (IconIdSync)
        {
            if (CustomIcons.TryGetValue(iconId, out CustomTraitIconEntry entry) &&
                entry.NumericId >= 0)
            {
                numericId = entry.NumericId;
                return true;
            }
        }

        numericId = -1;
        return false;
    }

    private static int GetOrAssignIconId(string iconId, int baseId)
    {
        lock (IconIdSync)
        {
            if (!CustomIcons.TryGetValue(iconId, out CustomTraitIconEntry entry))
            {
                entry = new CustomTraitIconEntry();
                CustomIcons[iconId] = entry;
            }

            if (entry.NumericId >= 0)
                return entry.NumericId;

            int next = Math.Max(0, baseId);
            foreach (CustomTraitIconEntry other in CustomIcons.Values)
            {
                if (other.NumericId >= next)
                    next = other.NumericId + 1;
            }

            entry.NumericId = next;
            return next;
        }
    }

    private static bool HasPendingIconDefinitions()
    {
        lock (IconIdSync)
            return CustomIcons.Values.Any(entry => entry.IsPending);
    }

    private static bool HasAppliedIconDefinitions()
    {
        lock (IconIdSync)
            return CustomIcons.Values.Any(entry => entry.Applied);
    }

    private static int PendingIconDefinitionCount()
    {
        lock (IconIdSync)
            return CustomIcons.Values.Count(entry => entry.IsPending);
    }

    private static bool IsIconApplied(string iconId)
    {
        lock (IconIdSync)
            return CustomIcons.TryGetValue(iconId, out CustomTraitIconEntry entry) && entry.Applied;
    }

    private static bool TryGetIconTextures(string iconId, out TraitIconTextureSet textures)
    {
        lock (IconIdSync)
        {
            if (CustomIcons.TryGetValue(iconId, out CustomTraitIconEntry entry) && entry.HasTextures)
            {
                textures = entry.Textures;
                return true;
            }
        }

        textures = default;
        return false;
    }

    /// <summary>
    /// 游戏原生 TraitIcon 的图标数量。自定义图标从该数字之后开始分配。
    /// 默认由 <see cref="_WI"/> 枚举推导，不依赖 TraitIconAssets 是否已经加载；
    /// AssetLoad 后如果读到更大的原版数组长度，就抬高上界。
    /// </summary>
    public static int BaseTraitIconCount => _baseTraitIconCount;

    /// <summary>在 AssetLoad 完成后尝试从已经加载的原版 TraitIconAssets 记录上界。</summary>
    internal static void CaptureVanillaTraitIconCount()
    {
        TraitIconAssets original = _originalTraitIconAssets ?? Load();
        if (original != null)
            CaptureVanillaTraitIconCount(original);
    }

    /// <summary>
    /// 从原版 TraitIconAssets 记录上界。TraitIconAssets 的四个原版数组视为同步，
    /// 因此只读取 TraitEffectActiveToIcon 的长度。
    /// </summary>
    internal static void CaptureVanillaTraitIconCount(TraitIconAssets original)
    {
        if (original == null || SameAsset(original, _customTraitIconAssets))
            return;

        int instanceId = original.GetInstanceID();
        if (_baseTraitIconCount >= 0 && instanceId == _capturedTraitIconAssetsId)
            return;

        int length = original.TraitEffectActiveToIcon?.Length ?? 0;
        if (length <= 0)
        {
            Plugin.Instance?.Log.LogError("原版 TraitIconAssets.TraitEffectActiveToIcon 为空，无法确定原版图标上界");
            return;
        }

        // 以 _WI 枚举算出的原版上界为下限，避免把已经被扩容的数组误当成原版数量。
        _baseTraitIconCount = Math.Max(_baseTraitIconCount, length);
        _capturedTraitIconAssetsId = instanceId;
    }

    /// <summary>
    /// TraitIcon Id 字符串 -> 游戏内自定义数字 Id（TraitIconAssets 数组下标）。
    /// 分配数字 Id 和写入材质在同一个方法里完成；失败返回 -1。
    /// 新代码建议使用 <see cref="GetOrAssignCustomTraitIconId"/>，它会在失败时抛出明确异常。
    /// </summary>
    public static int GetOrAssignTraitIconId(string iconId)
        => TryApplyTraitIcon(iconId, out int numericId) ? numericId : -1;

    /// <summary>
    /// TraitIcon Id 字符串 -> 本次运行内已经分配的自定义数字 Id。
    /// Pending（TraitIconAssets 尚未加载、材质还没写入）也算存在。
    /// 不会分配新的 Id，也不会接受原版图标 Id。
    /// </summary>
    public static bool TryGetCustomTraitIconId(string iconId, out int numericId)
    {
        numericId = -1;
        if (string.IsNullOrWhiteSpace(iconId))
            return false;

        string normalized = iconId.Trim();
        if (!CustomIdUtil.IsValid(normalized, out string reason))
        {
            Plugin.Instance?.Log.LogError($"自定义 TraitIcon Id \"{iconId}\" 不合法：{reason}");
            return false;
        }

        if (!TryGetAssignedIconId(normalized, out int mapped))
            return false;

        int baseCount = BaseTraitIconCount;
        if (baseCount < 0)
            return false;

        if (mapped < baseCount || mapped > byte.MaxValue)
        {
            Plugin.Instance?.Log.LogError(
                $"TraitIcon \"{iconId}\" 的数字 Id {mapped} 不是自定义 TraitIcon 范围");
            return false;
        }

        numericId = mapped;
        return true;
    }

    /// <summary>
    /// TraitIcon Id 字符串 -> 自定义数字 Id；没有时分配一个。
    /// 失败时抛异常。
    /// </summary>
    public static int GetOrAssignCustomTraitIconId(string iconId)
    {
        if (string.IsNullOrWhiteSpace(iconId))
            throw new ArgumentException("自定义 TraitIcon Id 不可为空");

        string normalized = iconId.Trim();
        if (!CustomIdUtil.IsValid(normalized, out string reason))
            throw new ArgumentException($"自定义 TraitIcon Id \"{iconId}\" 不合法：{reason}");

        int baseCount = BaseTraitIconCount;
        if (baseCount < 0)
            throw new InvalidOperationException("原版 TraitIcon 上界尚未初始化");

        int numericId = GetOrAssignTraitIconId(normalized);
        if (numericId < baseCount || numericId > byte.MaxValue)
            throw new ArgumentException($"TraitIcon \"{iconId}\" 没有可用的自定义数字 Id");

        return numericId;
    }

    /// <summary>
    /// 批量分配并写入多个 TraitIcon，数组只扩容一次。
    /// 返回每个 Id 对应的数字 Id；失败的位置为 -1。
    /// </summary>
    public static bool TryApplyTraitIcons(IEnumerable<string> iconIds, out int[] numericIds)
    {
        var ids = iconIds?
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList() ?? new List<string>();

        numericIds = Array.Empty<int>();
        if (ids.Count == 0)
            return true;

        numericIds = Enumerable.Repeat(-1, ids.Count).ToArray();
        foreach (string id in ids)
        {
            if (CustomIdUtil.IsValid(id, out string reason))
                continue;

            Plugin.Instance?.Log.LogError($"自定义 TraitIcon Id \"{id}\" 不合法：{reason}");
            return false;
        }

        var assets = EnsureCustomTraitIconAssets();
        if (assets == null)
        {
            bool allMapped = true;
            for (int i = 0; i < ids.Count; i++)
            {
                if (!TryGetAssignedIconId(ids[i], out numericIds[i]))
                {
                    numericIds[i] = -1;
                    allMapped = false;
                }
            }

            return allMapped;
        }

        int baseCount = BaseTraitIconCount;
        if (baseCount < 0)
            return false;

        int next = Math.Max(baseCount, assets.TraitEffectActiveToIcon?.Length ?? 0);

        var definitions = new List<(string IconId, int NumericId, TraitIconTextureSet Textures)>();

        for (int i = 0; i < ids.Count; i++)
        {
            string iconId = ids[i];

            if (!TryGetAssignedIconId(iconId, out int numericId))
                numericId = GetOrAssignIconId(iconId, next);

            numericIds[i] = numericId;
            next = Math.Max(next, numericId + 1);

            if (!IsIconApplied(iconId) &&
                TryGetIconTextures(iconId, out TraitIconTextureSet textures))
            {
                definitions.Add((iconId, numericId, textures));
            }
        }

        if (definitions.Count > 0 && !WriteIconDefinitions(definitions))
            return false;

        return true;
    }

    /// <summary>
    /// 写入指定 TraitIcon Id 的材质，并返回/分配对应数字 Id。
    /// </summary>
    public static bool TryApplyTraitIcon(string iconId, out int numericId)
    {
        numericId = -1;

        if (string.IsNullOrWhiteSpace(iconId))
            return false;

        string normalized = iconId.Trim();
        if (!CustomIdUtil.IsValid(normalized, out string reason))
        {
            Plugin.Instance?.Log.LogError($"自定义 TraitIcon Id \"{iconId}\" 不合法：{reason}");
            return false;
        }

        iconId = normalized;
        TryGetIconTextures(iconId, out TraitIconTextureSet textures);

        // 分配数字 Id 不依赖 TraitIconAssets 是否已经加载；
        // 只要存在贴图定义就可以先拿到稳定的 _WI 值。
        if (!TryGetAssignedIconId(iconId, out numericId))
        {
            if (textures.Active == null)
                return false;

            int baseCount = BaseTraitIconCount;
            if (baseCount < 0)
                return false;

            int next = Math.Max(
                baseCount,
                _customTraitIconAssets?.TraitEffectActiveToIcon?.Length ?? 0);
            numericId = GetOrAssignIconId(iconId, next);
        }

        // TraitIconAssets 尚未加载：保留 pending 定义，等 PatchTraitIcon / Refresh 再写材质。
        if (!IsIconApplied(iconId) &&
            textures.Active != null &&
            EnsureCustomTraitIconAssets() != null)
        {
            return WriteIconDefinitions(new[] { (iconId, numericId, textures) });
        }

        return true;
    }

    /// <summary>
    /// 一次性扩容数组并写入多个图标，避免逐个写入时重复复制数组。
    /// </summary>
    private static bool WriteIconDefinitions(
        IReadOnlyList<(string IconId, int NumericId, TraitIconTextureSet Textures)> definitions)
    {
        if (definitions.Count == 0)
            return true;

        var assets = EnsureCustomTraitIconAssets();
        if (assets == null)
            return false;

        int newLength = assets.TraitEffectActiveToIcon?.Length ?? 0;
        foreach (var definition in definitions)
        {
            if (definition.NumericId >= newLength)
                newLength = definition.NumericId + 1;
        }

        // 四组数组各扩容一次，而不是每个 icon 扩容一次。
        Il2CppReferenceArray<Material> activeIcons = ExpandMaterials(assets.TraitEffectActiveToIcon, newLength);
        Il2CppReferenceArray<Material> passiveIcons = ExpandMaterials(assets.TraitEffectPassiveToIcon, newLength);
        Il2CppReferenceArray<Material> activeMiniIcons = ExpandMaterials(assets.TraitEffectActiveToIconMini, newLength);
        Il2CppReferenceArray<Material> passiveMiniIcons =
            ExpandMaterials(assets.TraitEffectPassiveToIconMini, newLength);

        var written = new List<int>();

        foreach (var definition in definitions)
        {
            TraitIconTextureSet textures = definition.Textures;
            TraitIconMaterialSet materials = GetOrCreateMaterialSet(definition.NumericId, textures);
            if (materials.Active == null || materials.Passive == null ||
                materials.ActiveMini == null || materials.PassiveMini == null)
            {
                Plugin.Instance?.Log.LogWarning(
                    $"自定�?TraitIcon \"{definition.IconId}\" 材质生成失败，保留 pending");
                continue;
            }

            activeIcons[definition.NumericId] = materials.Active;
            passiveIcons[definition.NumericId] = materials.Passive;
            activeMiniIcons[definition.NumericId] = materials.ActiveMini;
            passiveMiniIcons[definition.NumericId] = materials.PassiveMini;

            lock (IconIdSync)
            {
                if (!CustomIcons.TryGetValue(definition.IconId, out CustomTraitIconEntry entry))
                {
                    entry = new CustomTraitIconEntry();
                    CustomIcons[definition.IconId] = entry;
                }

                entry.NumericId = definition.NumericId;
                entry.Textures = textures;
                entry.Applied = true;
            }

            if (!written.Contains(definition.NumericId))
                written.Add(definition.NumericId);
        }

        assets.TraitEffectActiveToIcon = activeIcons;
        assets.TraitEffectPassiveToIcon = passiveIcons;
        assets.TraitEffectActiveToIconMini = activeMiniIcons;
        assets.TraitEffectPassiveToIconMini = passiveMiniIcons;

        _iconsLoaded = !HasPendingIconDefinitions() && _pendingIcons.Count == 0;

        Plugin.Instance?.Log.LogInfo(
            $"TraitIconAssets write: ids=[{string.Join(", ", written)}], " +
            $"length={newLength}, remaining={PendingIconDefinitionCount()}");

        return written.Count > 0;
    }

    private static TraitIconMaterialSet GenerateTraitIconMaterial(
        string name,
        TraitIconTextureSet textures,
        Shader shader)
    {
        var normalActiveIcon = textures.Active.ScaleTo(512, 512);
        var normalPassiveIcon = (textures.Passive ?? normalActiveIcon).ScaleTo(512, 512);
        var miniActiveIcon = (textures.ActiveMini ?? normalActiveIcon).ScaleTo(128, 128);
        var miniPassiveIcon  = (textures.PassiveMini ?? miniActiveIcon).ScaleTo(128, 128);

        string normalActiveIdStr = "Icon-CustomIconNormalActive-" + name;
        normalActiveIcon.name = normalActiveIdStr;
        Material normalActiveMaterial = CreateIconMaterial(normalActiveIcon, shader, normalActiveIdStr);

        string normalPassiveIdStr = "Icon-CustomIconNormalPassive-" + name;
        if (normalPassiveIcon != normalActiveIcon) normalPassiveIcon.name = normalPassiveIdStr;
        Material normalPassiveMaterial = CreateIconMaterial(normalPassiveIcon, shader, normalPassiveIdStr);

        string miniActiveIdStr = "Icon-CustomIconMiniActive-" + name;
        if (miniActiveIcon != normalActiveIcon && miniActiveIcon != normalPassiveIcon)
            miniActiveIcon.name = miniActiveIdStr;
        Material miniActiveMaterial = CreateIconMaterial(miniActiveIcon, shader, miniActiveIdStr);

        string miniPassiveIdStr = "Icon-CustomIconMiniPassive-" + name;
        if (miniPassiveIcon != normalPassiveIcon && miniPassiveIcon != normalPassiveIcon &&
            miniPassiveIcon != miniActiveIcon) miniPassiveIcon.name = miniPassiveIdStr;
        Material miniPassiveMaterial = CreateIconMaterial(miniPassiveIcon, shader, miniPassiveIdStr);
        return (normalActiveMaterial, normalPassiveMaterial, miniActiveMaterial, miniPassiveMaterial);
    }

    private static bool MaterialsUseShader(TraitIconMaterialSet materials, Shader shader)
    {
        if (materials.Active == null || materials.Passive == null ||
            materials.ActiveMini == null || materials.PassiveMini == null)
            return false;

        return MaterialsUseShader(materials.Active, shader) &&
               MaterialsUseShader(materials.Passive, shader) &&
               MaterialsUseShader(materials.ActiveMini, shader) &&
               MaterialsUseShader(materials.PassiveMini, shader);
    }

    private static bool MaterialsUseShader(Material material, Shader shader)
    {
        return material != null &&
               material.shader != null &&
               material.shader.Pointer == shader.Pointer;
    }

    private static TraitIconMaterialSet GetOrCreateMaterialSet(int numericId, TraitIconTextureSet textures)
    {
        Shader shader = GetTraitIconShader();
        if (shader == null)
            return default;

        if (_customMaterialSets.TryGetValue(numericId, out TraitIconMaterialSet materials) &&
            MaterialsUseShader(materials, shader))
            return materials;

        materials = GenerateTraitIconMaterial(numericId.ToString(), textures, shader);
        _customMaterialSets[numericId] = materials;
        return materials;
    }

    public static bool AppendTraitIcons(IEnumerable<TraitIconTextureSet> newIcons, out int[] ids)
    {
        ids = Array.Empty<int>();

        var list = newIcons.ToList();
        if (list.Count == 0)
            return true;

        var assets = EnsureCustomTraitIconAssets();
        if (assets == null)
        {
            // 资源还没被游戏加载出来，先存着，等 TraitIcon 初始化时再追加。
            _pendingIcons.AddRange(list);
            return false;
        }

        int baseCount = BaseTraitIconCount;
        if (baseCount < 0)
        {
            _pendingIcons.AddRange(list);
            return false;
        }

        Shader shader = GetTraitIconShader();
        if (shader == null)
        {
            _pendingIcons.AddRange(list);
            return false;
        }

        int baseIndex = Math.Max(baseCount, assets.TraitEffectActiveToIcon?.Length ?? 0);
        var materials = list.Select((t, i) =>
            GenerateTraitIconMaterial((baseIndex + i).ToString(), t, shader));
        ids = AppendMaterialsTo(baseIndex, materials.ToArray());
        return ids.Length > 0;
    }

    /// <summary>
    /// 预先给所有 pending 的自定义图标分配数字 Id。
    /// 只依赖 <see cref="BaseTraitIconCount"/>，不要求 TraitIconAssets 已经加载，
    /// 这样 Trait 创建阶段拿到的 _WI 值与之后真正写入材质时一致。
    /// </summary>
    private static void AssignPendingIconIds()
    {
        int next = BaseTraitIconCount;
        if (next < 0)
            return;

        List<string> iconIds;
        lock (IconIdSync)
        {
            iconIds = CustomIcons
                .Where(pair => pair.Value.HasTextures)
                .Select(pair => pair.Key)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
        }

        foreach (string iconId in iconIds)
        {
            int numericId = GetOrAssignIconId(iconId, next);
            next = Math.Max(next, numericId + 1);
        }
    }

    /// <summary>
    /// 一次性分配并写入所有 pending 的自定义图标。
    /// 数组扩容只发生一次。
    /// </summary>
    private static bool TryAppendPendingIconDefinitions(out int[] ids)
    {
        ids = Array.Empty<int>();

        if (!HasPendingIconDefinitions())
            return _iconsLoaded;

        var assets = EnsureCustomTraitIconAssets();
        if (assets == null)
            return false;

        int baseCount = BaseTraitIconCount;
        if (baseCount < 0)
            return false;

        int next = Math.Max(baseCount, assets.TraitEffectActiveToIcon?.Length ?? 0);

        List<(string IconId, int NumericId, TraitIconTextureSet Textures)> definitions;
        lock (IconIdSync)
        {
            // 按 Icon Id 排序，保证首次分配的数字 Id 稳定。
            definitions = CustomIcons
                .Where(pair => pair.Value.IsPending)
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => (pair.Key, pair.Value.NumericId, pair.Value.Textures))
                .ToList();
        }

        foreach (var definition in definitions)
            next = Math.Max(next, definition.NumericId + 1);

        if (definitions.Count == 0)
            return false;

        if (!WriteIconDefinitions(definitions))
            return false;

        ids = definitions
            .Select(d => d.NumericId)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        return true;
    }

    private static bool TryAppendPendingIcons(out int[] ids)
    {
        ids = Array.Empty<int>();

        if (_pendingIcons.Count == 0)
            return _iconsLoaded;

        var assets = EnsureCustomTraitIconAssets();
        if (assets == null)
            return false;

        int baseCount = BaseTraitIconCount;
        if (baseCount < 0)
            return false;

        Shader shader = GetTraitIconShader();
        if (shader == null)
            return false;

        int baseIndex = Math.Max(baseCount, assets.TraitEffectActiveToIcon?.Length ?? 0);
        var materials = _pendingIcons.Select((t, i) =>
            GenerateTraitIconMaterial((baseIndex + i).ToString(), t, shader));
        ids = AppendMaterialsTo(baseIndex, materials.ToArray());
        _pendingIcons.Clear();
        return true;
    }

    private static int[] AppendMaterialsTo(int index, TraitIconMaterialSet[] materials)
    {
        var assets = EnsureCustomTraitIconAssets();
        if (assets == null)
            return Array.Empty<int>();

        int newLength = Math.Max(assets.TraitEffectActiveToIcon?.Length ?? 0, index + materials.Length);

        // 四组数组各扩容一次，然后批量写入。
        Il2CppReferenceArray<Material> activeIcons = ExpandMaterials(assets.TraitEffectActiveToIcon, newLength);
        Il2CppReferenceArray<Material> passiveIcons = ExpandMaterials(assets.TraitEffectPassiveToIcon, newLength);
        Il2CppReferenceArray<Material> activeMiniIcons = ExpandMaterials(assets.TraitEffectActiveToIconMini, newLength);
        Il2CppReferenceArray<Material> passiveMiniIcons =
            ExpandMaterials(assets.TraitEffectPassiveToIconMini, newLength);

        for (int i = 0; i < materials.Length; i++)
        {
            int target = index + i;
            activeIcons[target] = materials[i].Active;
            passiveIcons[target] = materials[i].Passive;
            activeMiniIcons[target] = materials[i].ActiveMini;
            passiveMiniIcons[target] = materials[i].PassiveMini;
        }

        assets.TraitEffectActiveToIcon = activeIcons;
        assets.TraitEffectPassiveToIcon = passiveIcons;
        assets.TraitEffectActiveToIconMini = activeMiniIcons;
        assets.TraitEffectPassiveToIconMini = passiveMiniIcons;
        _iconsLoaded = true;

        Plugin.Instance?.Log.LogInfo(
            $"TraitIconAssets modified: instance={assets.GetInstanceID()}, index={index}, deltaLength={materials.Length}" +
            $"active={assets.TraitEffectActiveToIcon?.Length ?? 0}, " +
            $"passive={assets.TraitEffectPassiveToIcon?.Length ?? 0}, " +
            $"activeMini={assets.TraitEffectActiveToIconMini?.Length ?? 0}, " +
            $"passiveMini={assets.TraitEffectPassiveToIconMini?.Length ?? 0}");

        return materials.Select((_, i) => index + i).ToArray();
    }

    private static Il2CppReferenceArray<Material> ExpandMaterials(
        Il2CppReferenceArray<Material> source,
        int newLength)
        => Il2CppArrayUtil.Expand(source, newLength);

    // 注意：这里的副本生命周期不能直接套用 GlobalAssetOverride。
    // Addressables 卸载 bundle 时会连依赖材质一起卸载，所以必须把新本体原地深拷贝到
    // 同一个 _customTraitIconAssets，保持已引用副本的 TraitIcon 不失效；
    // 同时 _originalTraitIconAssets 只在 Load / PatchTraitIcon / CaptureVanillaTraitIconCount
    // 等特定时机读取，不能由通用替换器随意改写。
    private static readonly GlobalAssetOverride<TraitIconAssets> AssetsOverride =
        new(DeepCopyBaseAssets,
            " (Custom)",
            reuseReplacement: true,
            isUsable: HasValidBaseMaterials, findOriginal: FindLoadedOriginal);

    private static TraitIconAssets _originalTraitIconAssets => AssetsOverride.Original;
    private static TraitIconAssets _customTraitIconAssets => AssetsOverride.Replacement;

    private static readonly List<TraitIconTextureSet> _pendingIcons = new();

    /// <summary>
    /// 自定义 TraitIcon 的统一运行时状态（Pending / Applied 共用）。
    /// Pending：已经从 TraitIcons 目录读到贴图并分配了数字 Id，但 TraitIconAssets
    /// 尚未加载，材质还没写入。获取数字 Id 时 Pending 也算存在。
    /// </summary>
    private static readonly Dictionary<string, CustomTraitIconEntry> CustomIcons =
        new(StringComparer.Ordinal);

    private static readonly object IconIdSync = new();

    /// <summary>按数字 Id 缓存自定义材质，重新加载资源时直接复用，避免重复生成纹理。</summary>
    private static readonly Dictionary<int, TraitIconMaterialSet> _customMaterialSets = new();

    private static bool _iconsLoaded;
    private static bool _loadWarningLogged;
    private static int _baseTraitIconCount = GetVanillaTraitIconCount();
    private static int _capturedTraitIconAssetsId = int.MinValue;

    [HarmonyPatch(typeof(TraitIcon), nameof(TraitIcon._jFb))]
    [HarmonyPrefix]
    private static void PatchTraitIcon(TraitIcon __instance)
    {
        TraitIconAssets current = __instance.traitIconAssets;

        // TraitIconAssets 会随 Addressables 场景依赖一起卸载/重新加载。资源重新加载后，
        // 副本里的原生材质引用会失效，表现为所有原生图标退回 prefab 默认材质。
        // 检测到新的原始实例时，把本体深拷贝到同一个副本里，并补回自定义图标。
        // 从 GlobalAssetOverride 取出可用副本；失效时它会自动找新原资源并原地重建。
        TraitIconAssets assets = current != null
            ? AssetsOverride.Get(current)
            : AssetsOverride.EnsureReplacement();

        if (assets != null)
        {
            // 深拷贝后 applied 图标不会自动回来，直接在 Get 返回的副本上补回。
            if (HasAppliedIconDefinitions() && !HasAllAppliedIcons(assets))
                RestoreAppliedIcons();
        }

        if (HasPendingIconDefinitions() || _pendingIcons.Count > 0)
            Refresh();

        if (_customTraitIconAssets != null)
            __instance.traitIconAssets = _customTraitIconAssets;
    }

    private static bool SameAsset(TraitIconAssets a, TraitIconAssets b)
    {
        if (a == null || b == null)
            return a == null && b == null;

        return a.GetInstanceID() == b.GetInstanceID();
    }

    /// <summary>
    /// 由于Material物体会随着bundle的卸载而被销毁，因此必须想办法深拷贝
    /// 原始资源重新加载后，把新本体的字段深拷贝到现有副本。
    /// 副本对象本身保持不变，因此已经引用副本的 TraitIcon 会自动拿到新材质。
    /// </summary>
    private static void RebuildCustomTraitIconAssets(TraitIconAssets source)
    {
        if (source == null || AssetsOverride.IsReplacement(source))
            return;

        bool changed = !AssetsOverride.IsOriginal(source);
        CaptureVanillaTraitIconCount(source);

        TraitIconAssets assets = AssetsOverride.Get(source);
        if (assets == null)
        {
            Plugin.Instance?.Log.LogError("重建 TraitIconAssets 副本失败");
            return;
        }

        if (HasAppliedIconDefinitions() && !HasAllAppliedIcons(assets))
            RestoreAppliedIcons();

        if (changed)
        {
            Plugin.Instance?.Log.LogInfo(
                $"检测到新的 TraitIconAssets 实例，已重新深拷贝（base={_baseTraitIconCount}）");
        }

        RestoreAppliedIcons();
    }

    private static TraitIconAssets FindLoadedOriginal()
    {
        try
        {
            foreach (TraitIconAssets assets in Resources.FindObjectsOfTypeAll<TraitIconAssets>())
            {
                if (assets == null || AssetsOverride.IsReplacement(assets))
                    continue;

                if (HasValidBaseMaterials(assets))
                    return assets;
            }
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning($"查找 TraitIconAssets 失败: {e.Message}");
        }

        return null;
    }

    private static bool HasValidBaseMaterials(TraitIconAssets assets)
    {
        Il2CppReferenceArray<Material> activeIcons = assets.TraitEffectActiveToIcon;

        // 原版 TraitIconAssets 的四个数组视为同步，不需要逐个校验。
        // 只检查第一项是否还有效，作为 bundle 卸载后材质引用是否失效的标记。
        return activeIcons != null && activeIcons.Length > 0 && activeIcons[0] != null;
    }

    private static bool HasAllAppliedIcons(TraitIconAssets assets)
    {
        Il2CppReferenceArray<Material> activeIcons = assets.TraitEffectActiveToIcon;

        List<int> appliedIds;
        lock (IconIdSync)
        {
            appliedIds = CustomIcons.Values
                .Where(entry => entry.Applied)
                .Select(entry => entry.NumericId)
                .ToList();
        }

        foreach (int numericId in appliedIds)
        {
            if (activeIcons == null || numericId < 0 || numericId >= activeIcons.Length ||
                activeIcons[numericId] == null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 当前 TraitIconAssets 是新加载的原始资源时，把已经成功写入过的自定义图标补进去。
    /// 自定义材质是运行时创建的，会跨 bundle 卸载继续存在，因此直接复用。
    /// </summary>
    private static void RestoreAppliedIcons()
    {
        List<(string IconId, int NumericId, TraitIconTextureSet Textures)> definitions;
        lock (IconIdSync)
        {
            definitions = CustomIcons
                .Where(pair => pair.Value.Applied)
                .Select(pair => (pair.Key, pair.Value.NumericId, pair.Value.Textures))
                .ToList();
        }

        if (definitions.Count == 0)
            return;

        if (WriteIconDefinitions(definitions))
        {
            Plugin.Instance?.Log.LogInfo(
                $"TraitIconAssets 已恢复 {definitions.Count} 个自定义图标");
        }
        else
        {
            Plugin.Instance?.Log.LogWarning("TraitIconAssets 恢复自定义图标失败");
        }
    }

    [Serializable]
    public class CustomTraitIconInfo
    {
        public string Id { get; set; }
        public string Active { get; set; }
        public string Passive { get; set; }
        public string ActiveMini { get; set; }
        public string PassiveMini { get; set; }
    }

    /// <summary>单个自定义 TraitIcon 的运行时状态。</summary>
    private sealed class CustomTraitIconEntry
    {
        public TraitIconTextureSet Textures { get; set; }
        public int NumericId { get; set; } = -1;
        public bool Applied { get; set; }

        public bool HasTextures => Textures.Active != null;
        public bool IsPending => HasTextures && NumericId >= 0 && !Applied;
    }
}

/// <summary>
/// 一套 TraitIcon 贴图：普通/小尺寸 × 激活/被动。
/// </summary>
public readonly struct TraitIconTextureSet
{
    public readonly Texture2D Active;
    public readonly Texture2D Passive;
    public readonly Texture2D ActiveMini;
    public readonly Texture2D PassiveMini;

    public TraitIconTextureSet(Texture2D active, Texture2D passive, Texture2D activeMini, Texture2D passiveMini)
    {
        Active = active;
        Passive = passive;
        ActiveMini = activeMini;
        PassiveMini = passiveMini;
    }

    public static implicit operator TraitIconTextureSet((Texture2D, Texture2D, Texture2D, Texture2D) str) =>
        new(str.Item1, str.Item2, str.Item3, str.Item4);
}

/// <summary>
/// 一套 TraitIcon 材质：普通/小尺寸 × 激活/被动。
/// </summary>
public readonly struct TraitIconMaterialSet
{
    public readonly Material Active;
    public readonly Material Passive;
    public readonly Material ActiveMini;
    public readonly Material PassiveMini;

    public TraitIconMaterialSet(Material active, Material passive, Material activeMini, Material passiveMini)
    {
        Active = active;
        Passive = passive;
        ActiveMini = activeMini;
        PassiveMini = passiveMini;
    }

    public static implicit operator TraitIconMaterialSet((Material, Material, Material, Material) str) =>
        new(str.Item1, str.Item2, str.Item3, str.Item4);
}