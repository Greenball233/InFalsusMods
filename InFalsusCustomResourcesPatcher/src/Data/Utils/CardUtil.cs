using System.Drawing;
using BepInEx.Logging;
using ifapp.Game.Data;
using InFalsusCustomResourcesPatcher.Data.Traits;
using InFalsusCustomResourcesPatcher.Diagnostics;
using Str;

namespace InFalsusCustomResourcesPatcher.Data.Utils;

public static class CardUtil
{
    /// <summary>
    /// 以基础卡为模板创建一张卡，Pow/Fort 使用游戏默认值 100。
    /// </summary>
    public static CardInstance Make(int cardBaseId, params short[] traitIds)
        => Make(cardBaseId, null, 100, 100, 0, 0, traitIds);

    /// <summary>
    /// 以基础卡为模板创建一张卡。
    /// CardId 和 SecondsSinceEpochUtc 由 CardInventory.Add 填写，这里保持 0。
    /// </summary>
    public static CardInstance Make(
        int cardBaseId,
        CardColorType? color, 
        double basePower,
        double baseFortitude,
        int rangeOffsetStart,
        int rangeOffsetEnd,
        params short[] traitIds)
    {
        GameData gameData = ResourcesUtil.GameData;
        if (gameData == null)
            throw new InvalidOperationException("GameData 尚未加载");

        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<CardInstance> baseCards = gameData.baseCards;
        if (baseCards == null || (uint)cardBaseId >= (uint)baseCards.Length)
            throw new ArgumentOutOfRangeException(nameof(cardBaseId), cardBaseId, "无效的基础卡 Id");

        CardInstance card = baseCards[cardBaseId];
        if (card.CardBaseId <= 0)
            throw new ArgumentException("基础卡数据无效: " + cardBaseId, nameof(cardBaseId));
        if (color != null) card.CardColorType = (CardColorType) color;

        traitIds ??= Array.Empty<short>();
        short[] validTraitIds = traitIds
            .Where(id => TraitIdRegistry.TryGetAny(id, out _))
            .Distinct()
            .ToArray();

        if (validTraitIds.Length > 3)
            throw new ArgumentOutOfRangeException(nameof(traitIds), "一张卡最多只能有 3 个特性");

        // CardInstance 是 explicit layout，TraitSlotType/TraitId 又和 fixed buffer 重叠。
        // 这里按字段偏移顺序赋值，避免某个较大的嵌套结构整体写入时覆盖后面的字段。
        card.CardId = 0; // 0x00
        card.BasePower = basePower; // 0x10
        card.BaseFortitude = baseFortitude; // 0x18
        // 范围是相对自身位置的槽位偏移：
        // Start 只能是 -4..0，End 只能是 0..4，0 表示自身。
        card.BaseRangeOffsetStart = Math.Clamp(rangeOffsetStart, -4, 0); // 0x20
        card.BaseRangeOffsetEnd = Math.Clamp(rangeOffsetEnd, 0, 4); // 0x24

        // TraitSlotType: 0x28 / 0x2A / 0x2C
        // 原游戏在有 trait 的槽位写 3，空槽写 0。
        const short traitSlotFilled = 3;
        card.TraitSlotType1 = validTraitIds.Length > 0 ? traitSlotFilled : (short)0;
        card.TraitSlotType2 = validTraitIds.Length > 1 ? traitSlotFilled : (short)0;
        card.TraitSlotType3 = validTraitIds.Length > 2 ? traitSlotFilled : (short)0;

        // TraitId: 0x2E / 0x30 / 0x32
        card.TraitId1 = validTraitIds.Length > 0 ? validTraitIds[0] : (short)0;
        card.TraitId2 = validTraitIds.Length > 1 ? validTraitIds[1] : (short)0;
        card.TraitId3 = validTraitIds.Length > 2 ? validTraitIds[2] : (short)0;

        card.SecondsSinceEpochUtc = 0; //由 Add 控制，不需要管

        return card;
    }

    // private static ManualLogSource _cardNameOutputSource = null;
    //
    // public static void LogAllCardBases()
    // {
    //     if (!ResourcesUtil.Initialized) return;
    //     if (_cardNameOutputSource == null)
    //     {
    //         _cardNameOutputSource = Logger.CreateLogSource("Card Name Dump");
    //         var listener = new FilteredDiskLogListener("AllCardNames.txt", _cardNameOutputSource);
    //         Logger.Listeners.Add(listener);
    //     }
    //     DynamicStringMapping mapping = ResourcesUtil.DynamicStringMapping;
    //     var cardBases = ResourcesUtil.GameData.baseCards;
    //     _cardNameOutputSource.LogInfo("全部卡牌信息：");
    //     foreach (CardInstance card in cardBases)
    //     {
    //         if (card.CardBaseId < 0) continue;
    //         _cardNameOutputSource.LogInfo($"{card.CardBaseId} {mapping.Get(DynamicStringTypeFlags.CardName, Strings.Localization.ChineseSC, card.CardBaseId).CreateString()}");
    //     }
    // }
}
