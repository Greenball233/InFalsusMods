using System.Reflection;
using ifapp.Game.Data;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InFalsusConsole;
using InFalsusCustomResourcesPatcher.Data.Traits;
using InFalsusCustomResourcesPatcher.Data.Utils;
using InFalsusIotaHacker.Config;
using JetBrains.Annotations;

namespace InFalsusIotaHacker;

/// <summary>
/// 按配置生成并写入玩家存档（Iota 与卡牌）。
/// </summary>
public static class SaveModifier
{
    private static List<(ushort id, short t1, short t2, short t3)> _generatedIotaInstance = new();
    private static bool _canOverride = false;
    private static bool _overrided = false;

    public static void InitTargetIotaInventory()
    {
        Plugin.Instance.Log.LogInfo("生成IotaInventory...");
        int[] encounterIds = Configuration.BaseEncounterIds;
        EncounterDetail[] targetEncounters = encounterIds.Select(EncounterLootUtil.GetEncounter).ToArray();
        var targetIotas = targetEncounters.SelectMany(e =>
                (EncounterLootUtil.GetLootTable(e)?.Rows ?? Array.Empty<LootIotaTableRow>())
                .Where(r => r.Weight > 0)
                .Select(r => r.IotaId.Value))
            .ToHashSet().OrderBy(s => s).ToArray();
        HashSet<short> basicTargetTraitIds = targetEncounters
            .SelectMany(e => (EncounterLootUtil.GetTraitTable(e)?.Rows ?? Array.Empty<LootTraitTableRow>())
                .Where(r => r.Weight > 0)
                .Select(r => r.TraitId))
            .Where(t => !t.IsInvalid).Select(t => t.Value).ToHashSet();
        var targetGroupedTraitIds =
            basicTargetTraitIds
                .Select(s => ((short traitId, TraitGroup group))(s, GetTraitGroup(TraitIdRegistry.GetAny(s))))
                .OrderBy(s => s.group)
                .ThenBy(s => s.traitId).GroupBy(t => t.group switch
                {
                    TraitGroup.RangeDominant => 0,
                    TraitGroup.RangeSubdominant => 0,
                    TraitGroup.RangelessDominant => 1,
                    TraitGroup.RangelessSubDominant => 1,
                    TraitGroup.Other => 2,
                    _ => throw new ArgumentOutOfRangeException()
                }).ToDictionary(g => g.Key, g => g.Select(t => t.traitId).ToList());
        Dictionary<int, int> mergeDic = new();
        var remainders = targetGroupedTraitIds.ToDictionary(p => p.Key, p => p.Value.Count % 3).Where(p => p.Value != 0)
            .ToDictionary(p => p.Key, p => p.Value);
        if (remainders.Count > 1)
        {
            int max = remainders.Keys.Max();
            for (int i = 1; i <= max; i++)
            {
                if (!remainders.TryGetValue(i, out var count)) continue;
                for (int j = 0; j < i; j++)
                {
                    if (!remainders.TryGetValue(j, out var count2)) continue;
                    if (count + count2 > 3) continue;
                    mergeDic.Add(i, j);
                    remainders.Remove(i);
                    remainders[j] = (count + count2) % 3;
                    if (remainders[j] == 0) remainders.Remove(j);
                    break;
                }
            }
        }

        foreach (var pair in targetGroupedTraitIds.OrderByDescending(p => p.Key))
        {
            int key = pair.Key;
            if (mergeDic.TryGetValue(key, out var value))
            {
                List<short> src = targetGroupedTraitIds[key];
                List<short> dest = targetGroupedTraitIds[value];
                int leftCount = src.Count / 3 * 3;
                int rem = src.Count - leftCount;
                dest.AddRange(src.Skip(leftCount));
                src.RemoveRange(leftCount, rem);
            }
            else
            {
                var list = pair.Value;
                int re = list.Count % 3;
                if (re != 0)
                {
                    int n = 3 - re;
                    for (int j = 0; j < n; j++)
                    {
                        list.Add(0);
                    }
                }
            }
        }

        var targetTraitIds = targetGroupedTraitIds.OrderBy(p => p.Key).SelectMany(p => p.Value).ToList();
        var additionalTraits = new List<short>();
        foreach (short trait in Configuration.AdditionalTraits ?? Array.Empty<short>())
        {
            if (trait == 0)
                continue;

            if (!TraitIdRegistry.IsVanillaTraitId(trait))
            {
                Plugin.Instance.Log.LogWarning(
                    $"AdditionalTraits 中的数字 TraitId {trait} 不是原版；自定义 Trait 请使用 AdditionalCustomTraits 的字符串 Id");
                continue;
            }

            if (TraitIdRegistry.TryGet(trait, out _))
                additionalTraits.Add(trait);
        }

        foreach (string traitId in Configuration.AdditionalCustomTraits ?? Array.Empty<string>())
        {
            if (TraitIdRegistry.TryResolveTraitId(traitId, out short trait))
                additionalTraits.Add(trait);
            else
                Plugin.Instance.Log.LogWarning($"AdditionalCustomTraits 中的 \"{traitId}\" 未找到对应 Trait");
        }

        additionalTraits = additionalTraits.Distinct().ToList();
        if (additionalTraits.Count > 0)
        {
            int re = additionalTraits.Count % 3;
            if (re != 0)
            {
                int n = 3 - re;
                for (int j = 0; j < n; j++)
                {
                    additionalTraits.Add(0);
                }
            }
        }

        targetTraitIds.AddRange(additionalTraits);

        Plugin.Instance.Log.LogInfo(string.Join(", ", targetTraitIds));
        if (targetTraitIds.Count % 3 != 0) throw new ArgumentException();

        _canOverride = false;
        _overrided = false;
        _generatedIotaInstance.Clear();
        foreach (ushort iotaId in targetIotas)
        {
            for (int i = 0; i < targetTraitIds.Count; i += 3)
            {
                _generatedIotaInstance.Add((iotaId, targetTraitIds[i], targetTraitIds[i + 1], targetTraitIds[i + 2]));
            }
        }

        _canOverride = true;
    }

    public static void OverrideSave()
    {
        if (!_canOverride) return;
        if (_overrided) return;
        _overrided = true;
        RefreshIotaInventory();
    }

    public static void RefreshIotaInventory(IWritable writable = null)
    {
        writable ??= (ManualLogSourceWriter)Plugin.Instance.Log;
        if (!_canOverride)
        {
            writable.WriteLineError("粒子库源未生成");
            return;
        }

        ushort countPerIota = Configuration.CountPerIota;
        ushort potencyPerIota = Configuration.PotencyPerIota;
        IotaInstance[] iotas = _generatedIotaInstance
            .Select(t => IotaUtil.Make(t.id, potencyPerIota, countPerIota, t.t1, t.t2, t.t3))
            .ToArray();
        SaveUtil.ReplaceAllIotas(iotas);
        writable.WriteLine("已成功更新粒子库");
    }

    public static void TryAddCard()
    {
        if (!Configuration.PushCardConfig.Value) return;
        Configuration.PushCardConfig.Value = false;
        Configuration.Save();
        AddCards(Configuration.CardInfoConfig.Value.Split(';',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    public static void AddCards(string[] values, Action<string> stdOut = null, Action<string> stdErr = null)
    {
        stdOut ??= Plugin.Instance.Log.LogInfo;
        stdErr ??= Plugin.Instance.Log.LogError;
        List<CardInstance> cards = new();
        for (var index = 0; index < values.Length; index++)
        {
            var value = values[index];
            string[] strings = value.Split(',', StringSplitOptions.TrimEntries);
            if (strings.Length < 5)
            {
                stdErr($"错误的卡牌信息{index + 1}：" + value);
                continue;
            }

            if (!int.TryParse(strings[0], out int cardBaseId) ||
                !double.TryParse(strings[1], out double basePower) ||
                !double.TryParse(strings[2], out double baseFortitude) ||
                !int.TryParse(strings[3], out int rangeOffsetStart) ||
                !int.TryParse(strings[4], out int rangeOffsetEnd) ||
                rangeOffsetStart < -4 || rangeOffsetStart > 0 ||
                rangeOffsetEnd > 4 || rangeOffsetEnd < 0)
            {
                stdErr($"错误的卡牌信息{index + 1}：" + value);
                continue;
            }

            bool traitsValid = true;
            List<short> traits = new List<short>();
            for (int i = 5; i < 8; i++)
            {
                if (strings.Length > i)
                {
                    if (TraitIdRegistry.TryResolveTraitId(strings[i], out var trait))
                    {
                        traits.Add(trait);
                    }
                    else
                    {
                        stdErr($"错误的卡牌信息{index + 1}：" + value);
                        traitsValid = false;
                        break;
                    }
                }
                else
                {
                    break;
                }
            }

            if (!traitsValid)
                continue;

            cards.Add(CardUtil.Make(cardBaseId, null, basePower, baseFortitude, rangeOffsetStart,
                rangeOffsetEnd, traits.ToArray()));
        }

        if (cards.Count < 1) return;
        stdOut($"成功添加{cards.Count}张卡牌");

        SaveUtil.AppendCards(cards);
    }

    private static TraitGroup GetTraitGroup(TraitSpecification trait)
    {
        TraitSpecificationEffect[] effects = trait.GetAllEffects();
        HashSet<TraitActivationCondition> traitActivationConditions =
            effects.Select(e => e.TraitActivationCondition).ToHashSet();
        if (traitActivationConditions.Count != 1) return TraitGroup.Other; // 杂项组
        TraitActivationCondition condition = traitActivationConditions.First();
        return condition switch
        {
            TraitActivationCondition.None => TraitGroup.Other,
            TraitActivationCondition.WhenActivates => TraitGroup.RangelessSubDominant, // 进入阶段
            TraitActivationCondition.WhenDeactivates => TraitGroup.RangelessSubDominant, // 离开阶段
            TraitActivationCondition.WhenEnteringThisCardRange => TraitGroup.RangeSubdominant, // 进入范围
            TraitActivationCondition.WhenExitingThisCardRange => TraitGroup.RangeSubdominant, // 离开范围
            TraitActivationCondition.WhenCardInRangeActivates => TraitGroup.RangeDominant, // 周期
            TraitActivationCondition.WhenCardInRangeDeactivates => TraitGroup.RangeDominant, // 回响
            TraitActivationCondition.WhileSelfActive => TraitGroup.RangelessSubDominant, // 阶段内
            TraitActivationCondition.WhileInThisCardRange => TraitGroup.RangeDominant, // 范围内
            TraitActivationCondition.WhileSelfNotActive => TraitGroup.RangelessSubDominant, // 阶段外
            TraitActivationCondition.WhileNotInThisCardRange => TraitGroup.RangelessDominant, // 范围外
            _ => throw new ArgumentOutOfRangeException()
        };
    }

    public static void UnlockAllDiveRecordSongs()
    {
        if (!ResourcesUtil.Initialized) return;
        List<SongInfo> targets = new();
        Il2CppReferenceArray<SongInfo> songDataAllSongInfo = ResourcesUtil.SongData.allSongInfo;
        for (int i = 0; i < songDataAllSongInfo.Length; i++)
        {
            SongInfo songInfo = songDataAllSongInfo[i];
            if (songInfo == null || songInfo.Id.IsInvalid || !songInfo.IsDiveRecord) continue;
            targets.Add(songInfo);
        }

        if (targets.Count < 1) return;

        if (!SaveUtil.TryGetArcadeModeSaveState(out var save)) return;
        TutorialFlagsV2[] flags =
        {
            TutorialFlagsV2.ArcadeModeSongSelect,
            TutorialFlagsV2.ArcadeModeSongSelectCurrencyObtained,
            TutorialFlagsV2.ArcadeModeDiveRecordScreenResults_FirstCurrency,
            TutorialFlagsV2.ArcadeModeDiveRecordScreenResults_FirstChallengeComplete,
            TutorialFlagsV2.ArcadeModeDiveRecordScreenResults_FirstChallengeFail,
            TutorialFlagsV2.ArcadeModeDiveRecordScreen,
            TutorialFlagsV2.ArcadeMode_Results_FirstCurrency,
            TutorialFlagsV2.ArcadeMode_Results_FirstClear,
            TutorialFlagsV2.ArcadeMode_Results_FirstFail,
            TutorialFlagsV2.ArcadeMode_Congratulations_AllSongsAnyDifficulty,
            TutorialFlagsV2.ArcadeMode_Congratulations_AllSongsAllDifficulty,
        };

        foreach (TutorialFlagsV2 flag in flags)
        {
            SaveUtil.SetTutorialFlag(flag);
        }

        save.arcadeCurrency = 9178;
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < targets.Count; i++)
        {
            var songInfo = targets[i];
            save.UpdateArcadeModeInterferenceLevel(
                ref songInfo,
                ArcadeModeSongStateV2.InterferenceLevel.None
            );
            save.UpdateArcadeStateForClear(ref songInfo, ChartDifficultyFlag.Forbidden);
        }

        SaveUtil.Save(_ => { });
    }
}

public enum TraitGroup
{
    RangeDominant = 0,
    RangeSubdominant,
    RangelessDominant,
    RangelessSubDominant,
    Other
}