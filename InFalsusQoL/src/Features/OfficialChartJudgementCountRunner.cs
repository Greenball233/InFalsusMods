using UnityEngine;

namespace InFalsusQoL.Features;

/// <summary>
/// 每帧只解析一个谱面；在 AfterSaveAndAsset 之后延迟若干帧开始，避免阻塞资源/存档初始化。
/// </summary>
public sealed class OfficialChartJudgementCountRunner : MonoBehaviour
{
    private const int InitialDelayFrames = 60;
    private const int PrepareRetryDelayFrames = 120;
    private const int MaxPrepareAttempts = 10;

    private int _delayFrames = InitialDelayFrames;
    private int _prepareAttempts;

    private void Update()
    {
        try
        {
            if (OfficialChartJudgementCountDump.IsFinished)
                return;

            if (OfficialChartJudgementCountDump.IsWaitingForData && !OfficialChartJudgementCountDump.IsPrepared)
            {
                if (_delayFrames > 0)
                {
                    _delayFrames--;
                    return;
                }

                if (!OfficialChartJudgementCountDump.TryPrepare())
                {
                    _prepareAttempts++;
                    if (_prepareAttempts >= MaxPrepareAttempts)
                    {
                        Plugin.Instance?.Log.LogWarning(
                            "[QoL][OfficialChartDump] 多次尝试后仍无法读取 SongData/PackData，取消本次扫描");
                        enabled = false;
                        return;
                    }

                    _delayFrames = PrepareRetryDelayFrames;
                    return;
                }

                _delayFrames = 0;
                return;
            }

            if (!OfficialChartJudgementCountDump.IsPrepared)
                return;

            OfficialChartJudgementCountDump.Step();
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError("[QoL][OfficialChartDump] 扫描过程异常: " + e);
            enabled = false;
        }
    }
}
