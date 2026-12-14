extern alias GameAssembly;

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using ifapp.Game.Data;
using Il2CppInterop.Runtime;
using InFalsusCustomResourcesPatcher.Listeners;
using InFalsusCustomResourcesPatcher.Listeners.Logic;
using Newtonsoft.Json;
using B = GameAssembly::_b;

namespace InFalsusQoL.Features;

/// <summary>
/// 扫描官方章节（按 PackInfo.Slug 白名单），读取歌曲/难度信息，调用游戏自己的
/// 谱面加载入口 <c>_s._VA(string)</c>（内部走 <c>_S._Gab</c> 解析），然后按
/// <c>LogicalNotePlayer._pb</c> 的规则累加判定点总数，并输出 JSON。
/// </summary>
internal static class OfficialChartJudgementCountDump
{
    private const string ConfigSection = "OfficialChartJudgementCountDump";

    /// <summary>
    /// 来自 InFalsus-Resource 拆出的 pack_data.json。
    /// "all" 是游戏的初始/基础章节，不是“全部歌曲”的虚拟包，照常收录。
    /// </summary>
    private static readonly string[] OfficialPackSlugs =
    {
        "all",
        "act-1",
        "act-2",
        "act-2-5",
        "act-3",
        "act-4",
        "dlc-vsingers-0",
        "dlc-chunithm-0"
    };

    private static readonly HashSet<string> OfficialPackSlugSet =
        new(OfficialPackSlugs, StringComparer.OrdinalIgnoreCase);

    private static ConfigEntry<bool> _enabled;
    private static string _outputPath;

    private static bool _waitingForData;
    private static bool _prepared;
    private static bool _finished;

    private static readonly List<ChartDump> WorkQueue = new();
    private static readonly Dictionary<string, ChartDump> UniqueCharts = new(StringComparer.Ordinal);
    private static int _nextWorkIndex;
    private static DumpReport _report;

    internal static bool IsWaitingForData => _waitingForData;
    internal static bool IsPrepared => _prepared;
    internal static bool IsFinished => _finished;
    internal static int TotalCharts => WorkQueue.Count;
    internal static int CompletedCharts => _nextWorkIndex;

    internal static void Init(ConfigFile config)
    {
        _enabled = config.Bind(
            ConfigSection,
            "Enabled",
            true,
            "启动后扫描官方章节谱面，计算并输出每个谱面的判定点总数。");
        _outputPath = Path.Combine(
            Paths.ConfigPath,
            "InFalsusQoL",
            "official_chart_judgement_counts.json");

        BaseListener.Listen<AfterSaveAndAssetListener>(OnDataReady);
    }

    private static void OnDataReady()
    {
        if (_enabled == null || !_enabled.Value)
            return;

        if (_waitingForData || _prepared || _finished)
            return;

        _waitingForData = true;
        Plugin.Instance?.Log.LogInfo(
            "[QoL][OfficialChartDump] 资源与存档已就绪，稍后开始扫描官方章节谱面");
    }

    /// <summary>
    /// 读取 PackData / SongData，按 Slug 白名单收集官方章节的歌曲与谱面。
    /// 必须在主线程调用。
    /// </summary>
    internal static bool TryPrepare()
    {
        if (_prepared)
            return true;

        SongData songData = DataAccess._JAb;
        ifapp.Game.PackData packData = DataAccess._lAb;
        if (songData == null || packData == null)
            return false;

        var allSongs = songData.allSongInfo;
        var packs = packData.PackInfo;
        if (allSongs == null || packs == null)
            return false;

        _report = new DumpReport
        {
            GeneratedAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            OfficialPackSlugs = OfficialPackSlugs,
            Charts = new SortedDictionary<string, ChartDump>(StringComparer.Ordinal),
            Summary = new DumpSummary()
        };

        var seenPacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenSongIds = new HashSet<int>();
        var seenPackSlug = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var songOccurrenceCount = 0;

        for (int packIndex = 0; packIndex < packs.Length; packIndex++)
        {
            PackInfo pack = packs[packIndex];
            string slug = pack.Slug ?? string.Empty;
            if (!OfficialPackSlugSet.Contains(slug))
                continue;

            // 同一个官方 Slug 理论上只出现一次；防止异常数据重复扫描。
            if (!seenPackSlug.Add(slug))
                continue;

            seenPacks.Add(slug);

            var songIds = pack.SongIds;
            if (songIds == null)
                continue;

            for (int songIndex = 0; songIndex < songIds.Length; songIndex++)
            {
                int songId = songIds[songIndex].Value;
                if (songId < 0 || songId >= allSongs.Length)
                {
                    Plugin.Instance?.Log.LogWarning(
                        $"[QoL][OfficialChartDump] Pack '{slug}' 引用了越界 SongId={songId}，已跳过");
                    continue;
                }

                SongInfo songInfo = allSongs[songId];
                if (songInfo == null)
                    continue;

                string baseName = songInfo.BaseName ?? string.Empty;
                if (string.IsNullOrEmpty(baseName))
                {
                    Plugin.Instance?.Log.LogWarning(
                        $"[QoL][OfficialChartDump] SongId={songId} 没有 BaseName，已跳过");
                    continue;
                }

                songOccurrenceCount++;
                seenSongIds.Add(songId);

                var chartInfos = songInfo.ChartInfos;
                if (chartInfos == null)
                    continue;

                for (int chartIndex = 0; chartIndex < chartInfos.Length; chartIndex++)
                {
                    SongChartInfo chartInfo = chartInfos[chartIndex];
                    if (!chartInfo.Available)
                        continue;

                    byte difficultyFlag = (byte)chartInfo.Difficulty;
                    int difficultyIndex = DifficultyFlagToIndex(difficultyFlag);
                    if (difficultyIndex < 0)
                    {
                        Plugin.Instance?.Log.LogWarning(
                            $"[QoL][OfficialChartDump] SongId={songId} 的谱面 DifficultyFlag={difficultyFlag} 无法识别，已跳过");
                        continue;
                    }

                    string chartId = chartInfo.Id ?? string.Empty;
                    if (string.IsNullOrEmpty(chartId))
                        chartId = $"{baseName}{difficultyIndex.ToString(CultureInfo.InvariantCulture)}";

                    string chartKey =
                        $"{baseName}{difficultyIndex.ToString(CultureInfo.InvariantCulture)}.spc";

                    // 同一首歌的同一难度只解析一次；若多个官方 Pack 引用同一首歌，
                    // 不会重复消耗解析时间/重复计入全局总数，同时在 PackSlugs 里记录归属。
                    string uniqueKey =
                        $"{songId.ToString(CultureInfo.InvariantCulture)}:{difficultyIndex.ToString(CultureInfo.InvariantCulture)}";
                    if (!UniqueCharts.TryGetValue(uniqueKey, out ChartDump chartDump))
                    {
                        chartDump = new ChartDump
                        {
                            SongId = songId,
                            BaseName = baseName,
                            ChartId = chartId,
                            DifficultyIndex = difficultyIndex,
                            Difficulty = chartInfo.Difficulty.ToString(),
                            DifficultyFlag = difficultyFlag,
                            Rating = chartInfo.Rating,
                            ChartKey = chartKey,
                            Available = true,
                            PackSlugs = new List<string>()
                        };
                        UniqueCharts[uniqueKey] = chartDump;
                        WorkQueue.Add(chartDump);
                    }

                    if (!chartDump.PackSlugs.Contains(slug))
                        chartDump.PackSlugs.Add(slug);
                }
            }
        }

        foreach (string slug in OfficialPackSlugs)
        {
            if (!seenPacks.Contains(slug))
            {
                Plugin.Instance?.Log.LogWarning(
                    $"[QoL][OfficialChartDump] 白名单章节 Slug '{slug}' 未在当前 PackData 中找到");
            }
        }

        _report.Summary.PackCount = seenPacks.Count;
        _report.Summary.SongOccurrenceCount = songOccurrenceCount;
        _report.Summary.UniqueSongCount = seenSongIds.Count;
        _report.Summary.ChartCount = WorkQueue.Count;

        _prepared = true;
        _waitingForData = false;

        Plugin.Instance?.Log.LogInfo(
            $"[QoL][OfficialChartDump] 开始扫描: packs={seenPacks.Count}, " +
            $"songs={songOccurrenceCount}, uniqueSongs={seenSongIds.Count}, charts={WorkQueue.Count}");

        return true;
    }

    /// <summary>
    /// 解析一个谱面并填入结果。由 Runner 每帧调用一次，避免一次性卡住主线程。
    /// </summary>
    internal static void Step()
    {
        if (!_prepared || _finished)
            return;

        if (_nextWorkIndex >= WorkQueue.Count)
        {
            Finish();
            return;
        }

        ChartDump chart = WorkQueue[_nextWorkIndex++];
        try
        {
            ParseChart(chart);
        }
        catch (Exception e)
        {
            Exception error = e;
            while (error.InnerException != null)
                error = error.InnerException;

            chart.Error = error.GetType().Name + ": " + error.Message;
            Plugin.Instance?.Log.LogWarning(
                $"[QoL][OfficialChartDump] 解析谱面失败 Song={chart.BaseName} " +
                $"Difficulty={chart.Difficulty} Chart={chart.ChartKey}: {chart.Error}");
        }

        if (_nextWorkIndex == WorkQueue.Count || _nextWorkIndex % 25 == 0)
        {
            Plugin.Instance?.Log.LogInfo(
                $"[QoL][OfficialChartDump] 进度 {_nextWorkIndex}/{WorkQueue.Count}");
        }

        if (_nextWorkIndex >= WorkQueue.Count)
            Finish();
    }

    private static void ParseChart(ChartDump chart)
    {
        // 使用游戏自己的谱面加载/解析入口：
        // _s._VA(name) 内部从 Addressables 读取谱面，并交给 _S._Gab 解析成逻辑谱面。
        B._R loaded = B._s._VA(chart.ChartKey);
        if (loaded == null)
            throw new InvalidOperationException("_s._VA 返回 null");

        var tuple = loaded._rC;
        if (tuple == null)
            throw new InvalidOperationException("逻辑谱面 tuple 为 null");

        // 不要通过 ValueTuple.Item1 读取 _t：Il2CppInterop 对嵌套在 ValueTuple
        // 里的值类型字段会二次装箱，读出来是对象头而不是 _t 的 float 字段。
        // 直接取 boxed ValueTuple 的未装箱数据指针，按 _t 的 FieldOffset 读取 BPM。
        IntPtr tupleData = IL2CPP.il2cpp_object_unbox(tuple.Pointer);
        double defaultBpm = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(tupleData, 0));

        var notes = tuple.Item2;
        var events = tuple.Item3;

        if (notes == null)
            throw new InvalidOperationException("逻辑谱面 notes 为 null");
        int noteCount = notes.Count;
        int tapCount = 0;
        int holdCount = 0;
        int flickCount = 0;
        int skyAreaCount = 0;
        int otherCount = 0;
        int totalPoints = 0;

        for (int i = 0; i < noteCount; i++)
        {
            B._fA note = notes[i];
            int type = (int)note._be;
            int startMs = note._Be;
            int endMs = note._ce;
            int points = CountNoteJudgementPoints(type, startMs, endMs, defaultBpm, events);

            totalPoints += points;
            switch (type)
            {
                case 1: // tap
                    tapCount += points;
                    break;
                case 2: // hold
                    holdCount += points;
                    break;
                case 4: // flick
                    flickCount += points;
                    break;
                case 5: // skyarea
                    skyAreaCount += points;
                    break;
                default:
                    otherCount += points;
                    break;
            }
        }

        chart.NoteCount = noteCount;
        chart.JudgementPointCount = totalPoints;
        chart.TapCount = tapCount;
        chart.HoldCount = holdCount;
        chart.FlickCount = flickCount;
        chart.SkyAreaCount = skyAreaCount;
        chart.OtherCount = otherCount;
    }

    /// <summary>
    /// 复刻 LogicalNotePlayer._pb（RVA 0x529B30）的判定点生成数量逻辑。
    /// </summary>
    private static int CountNoteJudgementPoints(
        int type,
        int startMs,
        int endMs,
        double defaultBpm,
        Il2CppSystem.Collections.Generic.List<B._eA> events)
    {
        // _pb 在事件列表中顺序扫描：遇到第一个时间大于 note.Start 的 BPM 事件就停止；
        // 否则记录 BPM 事件的值作为当前 BPM。
        double bpm = defaultBpm;
        if (events != null)
        {
            for (int i = 0; i < events.Count; i++)
            {
                B._eA ev = events[i];
                int eventType = (int)ev._UD;
                if (eventType != 1 && eventType != 2)
                    continue;

                if (ev._uD > startMs)
                    break;

                bpm = ev._wD;
            }
        }

        if (bpm >= 249.99)
            bpm *= 0.5;

        if (double.IsNaN(bpm) || double.IsInfinity(bpm) || bpm <= 0.0)
            throw new InvalidOperationException("无效 BPM: " + bpm.ToString(CultureInfo.InvariantCulture));

        double interval = 60000.0 / bpm * 0.5;
        double duration = (double)(endMs - startMs);

        switch (type)
        {
            case 1: // tap
            case 3: // 内部占位/指令类型，_pb 固定生成 1 个
            case 4: // flick
                return 1;

            case 2: // hold：起点 1 个 + 每 interval 一个 tick + 剩余 >= 2ms 时补终点
            {
                int count = 1;
                double elapsed = 0.0;

                if (duration >= interval)
                {
                    do
                    {
                        elapsed += interval;
                        count++;
                    }
                    while (duration >= elapsed + interval);
                }

                if (duration - elapsed >= 2.0)
                    count++;

                return count;
            }

            case 5: // skyarea：没有单独起点，每隔 interval 一个 tick + 剩余 >= 2ms 时补终点
            {
                int count = 0;
                double elapsed = 0.0;

                if (duration >= interval)
                {
                    do
                    {
                        elapsed += interval;
                        count++;
                    }
                    while (duration >= elapsed + interval);
                }

                if (duration - elapsed >= 2.0)
                    count++;

                return count;
            }

            default:
                return 0;
        }
    }

    private static int DifficultyFlagToIndex(byte flag) => flag switch
    {
        1 => 0, // Minimal
        2 => 1, // Evolved
        4 => 2, // Ultimate
        8 => 3, // Forbidden
        _ => -1
    };

    private static void Finish()
    {
        if (_finished)
            return;

        _finished = true;
        _prepared = false;

        try
        {
            int failed = 0;
            int totalNotes = 0;
            int totalPoints = 0;

            foreach (ChartDump chart in UniqueCharts.Values)
            {
                if (!string.IsNullOrEmpty(chart.Error))
                {
                    failed++;
                    continue;
                }

                totalNotes += chart.NoteCount;
                totalPoints += chart.JudgementPointCount;
            }

            _report.Summary.NoteCount = totalNotes;
            _report.Summary.JudgementPointCount = totalPoints;
            _report.Summary.FailedChartCount = failed;

            // 按 chartId 作为顶层键输出；同名 chartId 只应出现一次。
            var chartsById = new SortedDictionary<string, ChartDump>(StringComparer.Ordinal);
            foreach (ChartDump chart in UniqueCharts.Values)
            {
                if (string.IsNullOrEmpty(chart.ChartId))
                    continue;

                if (!chartsById.TryAdd(chart.ChartId, chart))
                {
                    Plugin.Instance?.Log.LogWarning(
                        $"[QoL][OfficialChartDump] 重复 ChartId={chart.ChartId}，已保留先出现的谱面");
                }
            }

            _report.Charts = chartsById;

            string json = JsonConvert.SerializeObject(_report, Formatting.Indented);
            string directory = Path.GetDirectoryName(_outputPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string tempPath = _outputPath + ".tmp";
            File.WriteAllText(tempPath, json, new UTF8Encoding(false));
            File.Move(tempPath, _outputPath, true);

            Plugin.Instance?.Log.LogInfo(
                $"[QoL][OfficialChartDump] 完成: packs={_report.Summary.PackCount}, " +
                $"uniqueSongs={_report.Summary.UniqueSongCount}, " +
                $"charts={_report.Summary.ChartCount}, failed={failed}, " +
                $"totalNotes={totalNotes}, totalJudgementPoints={totalPoints}");
            Plugin.Instance?.Log.LogInfo(
                "[QoL][OfficialChartDump] 输出文件: " + _outputPath);
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError("[QoL][OfficialChartDump] 写入结果失败: " + e);
        }
    }

    private sealed class DumpReport
    {
        public string GeneratedAtUtc { get; set; }
        public string[] OfficialPackSlugs { get; set; }
        public DumpSummary Summary { get; set; }
        public SortedDictionary<string, ChartDump> Charts { get; set; }
    }

    private sealed class DumpSummary
    {
        public int PackCount { get; set; }
        public int SongOccurrenceCount { get; set; }
        public int UniqueSongCount { get; set; }
        public int ChartCount { get; set; }
        public int NoteCount { get; set; }
        public int JudgementPointCount { get; set; }
        public int FailedChartCount { get; set; }
    }

    private sealed class ChartDump
    {
        public int SongId { get; set; }
        public string BaseName { get; set; }
        public string ChartId { get; set; }
        public int DifficultyIndex { get; set; }
        public string Difficulty { get; set; }
        public int DifficultyFlag { get; set; }
        public int Rating { get; set; }
        public string ChartKey { get; set; }
        public bool Available { get; set; }
        public List<string> PackSlugs { get; set; }
        public int NoteCount { get; set; }
        public int JudgementPointCount { get; set; }
        public int TapCount { get; set; }
        public int HoldCount { get; set; }
        public int FlickCount { get; set; }
        public int SkyAreaCount { get; set; }
        public int OtherCount { get; set; }
        public string Error { get; set; }
    }
}
