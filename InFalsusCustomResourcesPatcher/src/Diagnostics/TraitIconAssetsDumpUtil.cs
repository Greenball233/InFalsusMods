using System.Text;
using BepInEx;
using ifapp.Game.UI.Common;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InFalsusCustomResourcesPatcher.Data.Traits;
using UnityEngine;

namespace InFalsusCustomResourcesPatcher.Diagnostics;

public static class TraitIconAssetsDumpUtil
{
    public static string DefaultDumpPath =>
        Path.Combine(Paths.BepInExRootPath, "TraitIconAssetsDump.txt");

    /// <summary>
    /// 导出 TraitIconAssets 中所有 Material 数组和单个 Material 的属性到默认路径。
    /// </summary>
    public static string Dump(Action<string> onDone = null)
        => Dump(DefaultDumpPath, onDone);

    /// <summary>
    /// 导出 TraitIconAssets 中所有 Material 数组和单个 Material 的属性。
    /// </summary>
    public static string Dump(string filePath, Action<string> onDone = null)
    {
        TraitIconAssets assets = TraitIconUtil.Load();
        if (assets == null)
            return null;

        string path = DumpToFile(assets, filePath);
        onDone?.Invoke(path);
        return path;
    }

    public static string DumpToFile(TraitIconAssets assets, string filePath)
    {
        if (assets == null)
            throw new ArgumentNullException(nameof(assets));

        string directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var sb = new StringBuilder();
        sb.AppendLine("TraitIconAssets: " + assets.name);
        sb.AppendLine();

        DumpArray(sb, "ActivationConditionToSmallFrame", assets.ActivationConditionToSmallFrame);
        DumpArray(sb, "ActivationConditionToLargeFrame", assets.ActivationConditionToLargeFrame);
        DumpArray(sb, "TraitEffectActiveToIcon", assets.TraitEffectActiveToIcon);
        DumpArray(sb, "TraitEffectPassiveToIcon", assets.TraitEffectPassiveToIcon);
        DumpArray(sb, "TraitTierToSmallIcon", assets.TraitTierToSmallIcon);
        DumpArray(sb, "TraitTierToLargeIcon", assets.TraitTierToLargeIcon);
        DumpArray(sb, "ActivationConditionToSmallFrameMini", assets.ActivationConditionToSmallFrameMini);
        DumpArray(sb, "ActivationConditionToLargeFrameMini", assets.ActivationConditionToLargeFrameMini);
        DumpArray(sb, "TraitEffectActiveToIconMini", assets.TraitEffectActiveToIconMini);
        DumpArray(sb, "TraitEffectPassiveToIconMini", assets.TraitEffectPassiveToIconMini);

        DumpSingle(sb, "EmptySmallFrame", assets.EmptySmallFrame);
        DumpSingle(sb, "EmptyLargeFrame", assets.EmptyLargeFrame);
        DumpSingle(sb, "GracelessSmallFrame", assets.GracelessSmallFrame);
        DumpSingle(sb, "GracelessLargeFrame", assets.GracelessLargeFrame);
        DumpSingle(sb, "WingedSmallFrame", assets.WingedSmallFrame);
        DumpSingle(sb, "WingedLargeFrame", assets.WingedLargeFrame);
        DumpSingle(sb, "EmptySmallFrameMini", assets.EmptySmallFrameMini);
        DumpSingle(sb, "EmptyLargeFrameMini", assets.EmptyLargeFrameMini);
        DumpSingle(sb, "GracelessSmallFrameMini", assets.GracelessSmallFrameMini);
        DumpSingle(sb, "GracelessLargeFrameMini", assets.GracelessLargeFrameMini);
        DumpSingle(sb, "WingedSmallFrameMini", assets.WingedSmallFrameMini);
        DumpSingle(sb, "WingedLargeFrameMini", assets.WingedLargeFrameMini);

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
        Plugin.Instance?.Log.LogInfo($"TraitIconAssets dump -> {filePath}");
        return filePath;
    }

    private static void DumpArray(
        StringBuilder sb,
        string name,
        Il2CppReferenceArray<Material> materials)
    {
        int length = materials?.Length ?? 0;
        sb.AppendLine($"===== {name} ({length}) =====");
        if (materials == null)
        {
            sb.AppendLine("<null>");
            sb.AppendLine();
            return;
        }

        for (int i = 0; i < length; i++)
        {
            sb.Append('[').Append(i).Append(']').AppendLine();
            MaterialDumpUtil.Dump(materials[i], sb, "  ");
            sb.AppendLine();
        }
    }

    private static void DumpSingle(StringBuilder sb, string name, Material material)
    {
        sb.AppendLine($"===== {name} =====");
        MaterialDumpUtil.Dump(material, sb);
        sb.AppendLine();
    }
}