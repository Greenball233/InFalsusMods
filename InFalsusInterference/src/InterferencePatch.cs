extern alias GameAssembly;

using System.Reflection;
using BepInEx;
using UnityEngine;
using HarmonyLib;
using InFalsusInterference.Config;
using _b;
using _l;
using ifapp.Game.Data;
using ifapp.Game.UI.Common;
using Lowiro.LayerCanvas;
using GameScene = GameAssembly::ifapp.Game.Scenes.GameScene;
using SongSelectScene = GameAssembly::ifapp.Game.Scenes.SongSelectScene;
using ResultsScene = GameAssembly::ifapp.Game.Scenes.ResultsScene;
using ArcadeModeRewardContainer = GameAssembly::ifapp.Game.ArcadeModeRewardContainer;
using SongTransitionLayer = GameAssembly::ifapp.Game.UI.LayerCanvas.LayerCanvasSongTransitionLayer;
using LD = GameAssembly::_d._lD;

namespace InFalsusInterference;

/// <summary>
/// 简化版：所有歌曲构造 <c>_aI</c> 时运行。
/// 故事模式恒不启用；其他模式在配置开启时直接把本局运行时 <c>_aI</c> 调成 mode 4，
/// 并写入配置的 Interference 等级。
/// Freeplay 中会清空 Encounter 的 Encounter 数据，强制回到无 Encounter；
/// 同时 Freeplay 结算改为显示 Interference 结算。
/// 不直接修改存档数据。
/// </summary>
internal static class InterferencePatch
{
    private const CharacterIdentifier DefaultOpponent = (CharacterIdentifier)21;

    private static Harmony _harmony;
    private static bool _installed;
    private static bool _assemblyHookAdded;
    private static bool _runActive;
    private static bool _runWasFreeplay;
    private static bool _resultsRewardLogged;
    private static int _runLevel = 1;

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

        MethodInfo initializeTarget = AccessTools.Method(typeof(LD), nameof(LD._FY));
        MethodInfo startTarget = AccessTools.Method(typeof(GameScene), nameof(GameScene.Start));
        if (initializeTarget == null || startTarget == null)
            return false;

        MethodInfo postfix = typeof(InterferencePatch).GetMethod(
            nameof(AfterInitialize),
            BindingFlags.Static | BindingFlags.NonPublic);
        MethodInfo prefix = typeof(InterferencePatch).GetMethod(
            nameof(BeforeGameSceneStart),
            BindingFlags.Static | BindingFlags.NonPublic);
        if (postfix == null || prefix == null)
            return false;

        _harmony.Patch(initializeTarget, postfix: new HarmonyMethod(postfix));
        _harmony.Patch(startTarget, prefix: new HarmonyMethod(prefix));

        PatchOptionalSongSelect();
        PatchOptionalTransition();
        PatchOptionalResults();

        _installed = true;
        Plugin.Instance?.Log.LogInfo("[Interference] 已安装非故事模式 Interference 补丁");
        return true;
    }

    private static void PatchOptionalSongSelect()
    {
        try
        {
            MethodInfo bm = AccessTools.Method(typeof(SongSelectScene), nameof(SongSelectScene._bM));
            if (bm != null)
            {
                MethodInfo before = typeof(InterferencePatch).GetMethod(
                    nameof(BeforeSongSelectContext),
                    BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo after = typeof(InterferencePatch).GetMethod(
                    nameof(AfterSongSelectContext),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (before != null && after != null)
                    _harmony.Patch(bm, prefix: new HarmonyMethod(before), postfix: new HarmonyMethod(after));
            }

            // 另一个入口会直接调用 _oB::_yM 写入当前 Freeplay 上下文。
            Type handlerType = typeof(SongSelectScene).GetNestedType(
                nameof(SongSelectScene._oB), BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo ym = handlerType?.GetMethod(
                nameof(SongSelectScene._oB._yM),
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo afterYm = typeof(InterferencePatch).GetMethod(
                nameof(AfterSongSelectContext),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (ym != null && afterYm != null)
                _harmony.Patch(ym, postfix: new HarmonyMethod(afterYm));
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning($"[Interference] 选曲界面 Encounter 屏蔽补丁安装失败：{e.Message}");
        }
    }

    private static void PatchOptionalTransition()
    {
        try
        {
            // 不要直接补丁 _zLA/_ZLA：CustomSong 对这两个方法做了原生 detour，会冲突。
            // Freeplay 过场流程会在 _zLA 内调用 EncounterElements._gmA 隐藏额外元素，
            // 补丁它的 Postfix 即可安全地切回 Interference 过场元素。
            Type elementsType = typeof(SongTransitionLayer).GetNestedType(
                nameof(SongTransitionLayer.EncounterElements),
                BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo target = elementsType != null
                ? AccessTools.Method(elementsType, nameof(SongTransitionLayer.EncounterElements._gmA))
                : null;
            MethodInfo after = typeof(InterferencePatch).GetMethod(
                nameof(AfterTransitionElementsHidden),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (target != null && after != null)
                _harmony.Patch(target, postfix: new HarmonyMethod(after));
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning($"[Interference] 过场动画补丁安装失败：{e.Message}");
        }
    }

    private static void PatchOptionalResults()
    {
        try
        {
            MethodInfo after = typeof(InterferencePatch).GetMethod(
                nameof(AfterResultsReward),
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo beforeStart = typeof(InterferencePatch).GetMethod(
                nameof(BeforeResultsStart),
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo afterLayout = typeof(InterferencePatch).GetMethod(
                nameof(AfterArcadeRewardLayout),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (after == null || beforeStart == null)
                return;

            foreach (string name in new[] { nameof(ResultsScene._kK), nameof(ResultsScene._KK) })
            {
                MethodInfo target = AccessTools.Method(typeof(ResultsScene), name);
                if (target != null)
                    _harmony.Patch(target, postfix: new HarmonyMethod(after));
            }

            // 每次 _qB 刷新 Interference 面板后都清理一次附加标签，
            // 避免后续刷新再次显示“未连接回想 / 无变化”。
            if (afterLayout != null)
            {
                MethodInfo layoutTarget = AccessTools.Method(
                    typeof(ArcadeModeRewardContainer),
                    nameof(ArcadeModeRewardContainer._qB));
                if (layoutTarget != null)
                    _harmony.Patch(layoutTarget, postfix: new HarmonyMethod(afterLayout));
            }

            // 不要补丁 _GK：它带 ref 值类型参数，经 Harmony 转 managed 后参数无法正确封送。
            // 改在 ResultsScene.Start 之前还原结算上下文。
            MethodInfo startTarget = AccessTools.Method(typeof(ResultsScene), nameof(ResultsScene.Start));
            if (startTarget != null)
                _harmony.Patch(startTarget, prefix: new HarmonyMethod(beforeStart));
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning($"[Interference] 结算界面补丁安装失败：{e.Message}");
        }
    }

    private static void AddAssemblyLoadHook()
    {
        if (_assemblyHookAdded)
            return;

        _assemblyHookAdded = true;
        AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
    }

    private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
    {
        if (_harmony != null && !_installed)
            TryInstall();
    }

    private static void AfterInitialize(LD __instance)
    {
        try
        {
            if (!Configuration.Enabled.Value)
                return;

            if (IsStory())
                return;

            _aI state = __instance._Yy();
            if (state == null)
                return;

            int level = Math.Clamp(Configuration.Level.Value, 1, 5);
            _BI previousMode = state._OMb;

            state._OMb = _BI._Jnb;
            state._Rvb = level;

            Plugin.Instance?.Log.LogInfo(
                $"[Interference] 非故事模式：mode {(int)previousMode} -> 4，Level={level}");
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static void BeforeGameSceneStart()
    {
        try
        {
            _runActive = false;
            _runWasFreeplay = false;
            _resultsRewardLogged = false;
            if (!Configuration.Enabled.Value)
                return;

            _oH context = GameScene._WL;

            if (context._Sib.underlyingValue != 0)
                return;

            _runLevel = Math.Clamp(Configuration.Level.Value, 1, 5);
            bool wasEncounter = IsFreeplayEncounter(context);
            bool wasFreeplay = wasEncounter || context._uib == _BI._jnb;

            _runActive = true;
            _runWasFreeplay = wasFreeplay;

            // Dive Record / Interference 原模式保持游戏自己的初始化流程。
            if (!wasFreeplay)
                return;

            // Freeplay Encounter：清空 Encounter 数据，强制回到无 Encounter 的 Freeplay。
            if (wasEncounter && NormalizeFreeplayContext(context))
            {
                Plugin.Instance?.Log.LogInfo(
                    "[Interference] 已清空 Freeplay Encounter 数据，强制回归无 Encounter");
            }

            // Freeplay 也按 Dive Record / Interference 模式构造上下文：
            // mode 4、清掉 Freeplay 专用 SpecialScene，并按曲目启用对应异象场景。
            // 注意：_tib 是值类型属性，default 会得到 null 包装对象并触发 setter NRE；
            // 非故事上下文该字段本就为默认值，无需赋值。
            context._Tib = default;
            context._uib = _BI._Jnb;
            context._zib = default;
            context._Uib = default;

            if (context._Xib.IsDiveRecord)
            {
                string baseName = context._Xib.BaseName;
                byte sceneId = GetSpecialSceneId(baseName);
                if (sceneId != 0)
                {
                    context._Uib = (_UH)sceneId;
                    Plugin.Instance?.Log.LogInfo(
                        $"[Interference] Freeplay DiveRecord 曲：{baseName} -> 启用异象 SpecialScene={sceneId}");
                }
            }

            GameScene._WL = context;
            Plugin.Instance?.Log.LogInfo(
                $"[Interference] Freeplay 游玩上下文已切换为 Interference 模式，Level={_runLevel}");
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static void AfterTransitionElementsHidden()
    {
        try
        {
            if (!Configuration.Enabled.Value)
                return;

            _oH context = GameScene._WL;
            if (context._Sib.underlyingValue != 0)
                return;

            // 正在进入 Freeplay 无 Encounter 的游玩场景（GameScene.Start 之前）。
            if (context._uib != _BI._jnb || context._Tib.Value != 0)
                return;

            SongTransitionLayer transition = SongTransitionLayer._a;
            if (transition == null)
                return;

            int level = Math.Clamp(Configuration.Level.Value, 1, 5);
            SongTransitionLayer.EncounterElements elements = transition.encounterElements;

            // 这里镜像原生 EncounterElements._Tjb(SongInfo, difficulty) 的 UI 部分，但不直接调用它：
            // _Tjb 会读取 ArcadeModeSaveStateV2.GetArcadeModeSongState(SongInfo)，
            // 对自制谱会向存档字典插入默认项，而且使用的是存档里的 InterferenceLevel 而不是插件配置。
            // 因此只切换相同的 LayerGroup，不访问存档对象。
            SetLayerGroupActive(elements.freePlayEncounterTopBanner, false);
            SetLayerGroupActive(elements.universalContainer, false);
            SetLayerGroupActive(elements.scenarioContainer, false);
            SetLayerGroupActive(elements.remembranceContainer, false);
            SetLayerGroupActive(elements.diveRecordFreeplayBanner, false);
            SetLayerGroupActive(elements.assistModeContainer, false);
            SetLayerGroupActive(elements.diveRecordTopBanner, true);

            var containers = elements.diveRecordInterferenceContainers;
            if (containers != null)
            {
                for (int i = 0; i < containers.Length; i++)
                    SetLayerGroupActive(containers[i], i == level);
            }

            Plugin.Instance?.Log.LogInfo(
                $"[Interference] 过场动画切换为 Interference 模式，Level={level}");
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static void SetLayerGroupActive(LayerGroup group, bool active)
    {
        if (group == null)
            return;

        var gameObject = group.gameObject;
        if (gameObject != null)
            gameObject.SetActive(active);
    }

    private static void BeforeSongSelectContext(object[] __args)
    {
        try
        {
            if (!Configuration.Enabled.Value)
                return;

            if (__args == null || __args.Length == 0)
                return;

            if (__args[0] is EncounterId encounter && encounter.IsValid())
            {
                __args[0] = new EncounterId(0);
                Plugin.Instance?.Log.LogInfo(
                    $"[Interference] 选曲界面屏蔽 Freeplay Encounter：{encounter.Value} -> 0");
            }
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static void AfterSongSelectContext()
    {
        try
        {
            if (!Configuration.Enabled.Value)
                return;

            _oH context = SongSelectScene._Mq;
            if (context._Sib.underlyingValue != 0)
                return;

            if (IsFreeplayEncounter(context) && NormalizeFreeplayContext(context))
            {
                SongSelectScene._Mq = context;
                Plugin.Instance?.Log.LogInfo(
                    "[Interference] 已清空选曲界面 Freeplay Encounter 数据，回归无 Encounter");
            }
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static void BeforeResultsStart()
    {
        try
        {
            if (!_runActive || !_runWasFreeplay)
                return;

            _oH context = ResultsScene._lO;
            if (context._Sib.underlyingValue != 0)
                return;

            // 游玩阶段用 Dive Record/Interference 上下文，结算阶段还原为 Freeplay，
            // 避免走 Dive Record 的存档结算与退出导航。
            if (context._uib == _BI._Jnb)
            {
                context._uib = _BI._jnb;
                ResultsScene._lO = context;
                Plugin.Instance?.Log.LogInfo(
                    "[Interference] 结算上下文已还原为 Freeplay 存档/退出路径");
            }
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static void AfterResultsReward(ResultsScene __instance)
    {
        try
        {
            if (!_runActive || !_runWasFreeplay)
                return;

            _oH context = ResultsScene._lO;
            if (context._Sib.underlyingValue != 0 || context._uib != _BI._jnb)
                return;

            ArcadeModeRewardContainer container = __instance?.arcadeModeRewardContainer;
            if (container == null)
                return;

            // 保持 Freeplay 原本的结算/存档流程，只把奖励容器切换成 Interference 展示。
            // _kK/_KK 会反复刷新 Freeplay 奖励容器，因此每次都重新覆盖成 Interference，
            // 否则下一帧 Freeplay 元素会重新出现并与 Interference 元素叠加。
            ArcadeModeSongStateV2.InterferenceLevel level =
                (ArcadeModeSongStateV2.InterferenceLevel)Math.Clamp(_runLevel, 1, 5);

            // 复刻原生 _kK 的 Interference 结算布局：
            // 关闭 Freeplay/无 Encounter 分支开启的奖励区，只保留 Arcade/Interference 面板。
            ApplyInterferenceResultLayout(__instance, container);
            container._OB();
            container._qB(level, 0f, level, 0f);
            HideAdditionalInterferenceLabel(container);

            if (!_resultsRewardLogged)
            {
                _resultsRewardLogged = true;
                Plugin.Instance?.Log.LogInfo(
                    $"[Interference] Freeplay 结算已切换为 Interference 结算，Level={(int)level}");
            }
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static void AfterArcadeRewardLayout(ArcadeModeRewardContainer __instance)
    {
        try
        {
            if (!_runActive || !_runWasFreeplay)
                return;

            _oH context = ResultsScene._lO;
            if (context._Sib.underlyingValue != 0 || context._uib != _BI._jnb)
                return;

            HideAdditionalInterferenceLabel(__instance);
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static void ApplyInterferenceResultLayout(ResultsScene scene, ArcadeModeRewardContainer container)
    {
        if (scene == null || container == null)
            return;

        // 对应原生 _kK 的结算展示状态：
        SetComponentActive(scene.encounterBacking, false);
        SetComponentActive(scene.nonEncounterBacking, true);
        SetComponentActive(scene.arcadeModeRewardContainer, true);

        // Freeplay 无 Encounter 分支通过 _KK -> IotaDropsContainer._Uj() 开启了
        // EncounterFailedContainer（“未连接回想”），并隐藏左右按钮。
        // 强制显示 Interference 结算时，需要把整个 IotaDropsContainer 及其
        // 无 Encounter / Assist 提示全部关闭，避免与 Arcade 奖励面板叠加。
        var drops = scene.iotaDropsContainer;
        if (drops != null)
        {
            SetComponentActive(drops.encounterFailedContainer, false);
            SetComponentActive(drops.assistModeContainer, false);
            SetComponentActive(drops, false);
        }

        // 原生 _kK 最后会重新显示底部结算横幅。
        var bottomBanner = scene.resultsBottomBannerContainer;
        if (bottomBanner != null)
            SetComponentActive(bottomBanner.self, true);
    }

    private static void HideAdditionalInterferenceLabel(ArcadeModeRewardContainer container)
    {
        if (container == null)
            return;

        SetComponentActive(container.additionalLabelContainer, false);
        SetComponentActive(container.additionalLabelContainerText, false);
    }

    private static void SetComponentActive(Component component, bool active)
    {
        if (component == null)
            return;

        var gameObject = component.gameObject;
        if (gameObject != null && gameObject.activeSelf != active)
            gameObject.SetActive(active);
    }

    private static bool IsFreeplayEncounter(_oH context)
    {
        if (context._Sib.underlyingValue != 0)
            return false;

        return context._uib == _BI._inb || context._uib == _BI._Inb;
    }

    private static bool NormalizeFreeplayContext(_oH context)
    {
        if (!IsFreeplayEncounter(context))
            return false;

        ChartDifficultyFlag difficulty = context._yib;

        // 与游戏自身的无 Encounter Freeplay 初始化保持一致：
        // 清掉 EncounterId / 卡片 / 角色 / 场景等数据，只保留歌曲与难度。
        context._WxA();
        context._yib = difficulty;
        context._uib = _BI._jnb;

        CharacterIdentifier playerCharacter = context._Yib;
        _qI save = _qI._gOb;
        if (save != null)
        {
            playerCharacter = save._rAb();
            if (save._zAb())
            {
                ArcadeModeSaveStateV2 arcadeState = save._OAb();
                if (arcadeState != null)
                    playerCharacter = arcadeState.selectedCharacter;
            }
        }

        context._UxA(playerCharacter, DefaultOpponent);
        context._aIb = 0;
        return true;
    }

    private static byte GetSpecialSceneId(string baseName)
    {
        if (string.IsNullOrEmpty(baseName))
            return 0;

        return baseName.ToLowerInvariant() switch
        {
            "latentduality" => 6,
            "enigma" => 7,
            "codeleviathan" => 8,
            "coldsea" => 9,
            "kuukaku" => 13,
            "tokonagi" => 14,
            "memoire" => 15,
            "phylaxron" => 16,
            "kiretsu" => 17,
            "zetta" => 18,
            "tactom" => 19,
            "chronophobia" => 20,
            _ => 0
        };
    }

    private static bool IsStory()
    {
        // Freeplay（含回想）的 StoryIdentifier 为 0；故事歌曲/故事遭遇为非 0。
        return GameScene._WL._Sib.underlyingValue != 0;
    }
}
