using System.Runtime.CompilerServices;
using ifapp.Game.Common;
using ifapp.Game.Data;
using Il2CppInterop.Runtime;
using IotaHashSet = Il2CppSystem.Collections.Generic.HashSet<ifapp.Game.Data.IotaInstance>;
using SaveManager = _l._qI;
using SaveDataState = _l._TI;
using InterferenceLevel = ifapp.Game.Data.ArcadeModeSongStateV2.InterferenceLevel;

namespace InFalsusCustomResourcesPatcher.Data.Utils;

/// <summary>
/// 存档相关的读写操作。
/// 只负责把已经构建好的实例写入存档，不负责构建实例。
/// </summary>
public static class SaveUtil
{
    public static SaveManager Instance
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => SaveManager._gOb;
    }

    // ---------------- 通用 ----------------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetTutorialFlag(TutorialFlagsV2 flag)
    {
        SaveManager save = Instance;
        if (save == null)
            throw new InvalidOperationException("SaveManager is not ready yet.");

        save._Ybb(flag);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Save(Action<SaveDataState> callback)
    {
        SaveManager save = Instance;
        if (save == null)
            throw new InvalidOperationException("SaveManager is not ready yet.");

        save.Save(callback);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Save(this SaveManager manager, Action<SaveDataState> callback) =>
        manager._ubb(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<SaveDataState>>(callback));

    // ---------------- Card ----------------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CardInventory GetCardInventory(this SaveManager manager) => manager._nAb();

    public static bool TryGetCardInventory(out CardInventory inventory)
    {
        inventory = null;
        SaveManager save = Instance;
        if (save == null)
            return false;

        inventory = save.GetCardInventory();
        return inventory != null;
    }

    public static CardInventory GetCardInventory()
    {
        if (!TryGetCardInventory(out CardInventory inventory))
            throw new InvalidOperationException("CardInventory is not ready yet.");
        return inventory;
    }

    /// <summary>
    /// 把已经构建好的卡牌实例追加到存档，返回实际分配的 CardId。
    /// </summary>
    public static bool AppendCards(IEnumerable<CardInstance> cards, out int[] realIds)
    {
        if (cards == null)
            throw new ArgumentNullException(nameof(cards));

        realIds = Array.Empty<int>();
        if (!TryGetCardInventory(out CardInventory inventory))
            return false;

        CardInstance[] items = cards as CardInstance[] ?? cards.ToArray();
        if (items.Length == 0)
            return true;

        int[] ids = new int[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            CardInstance card = items[i];
            inventory.Add(ref card);
            ids[i] = card.CardId;
        }

        realIds = ids;
        Save(_ => Plugin.Instance?.Log.LogInfo($"追加 {items.Length} 张卡牌后保存成功"));
        return true;
    }

    public static bool AppendCards(IEnumerable<CardInstance> cards)
        => AppendCards(cards, out _);

    // ---------------- Iota ----------------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IotaInventory GetIotaInventory(this SaveManager manager) => manager._NAb();

    // 存档管理器还没初始化时会返回 false。
    public static bool TryGetIotaInventory(out IotaInventory inventory)
    {
        inventory = null;
        SaveManager save = Instance;
        if (save == null)
            return false;

        inventory = save.GetIotaInventory();
        return inventory != null;
    }

    public static IotaInventory GetIotaInventory()
    {
        if (!TryGetIotaInventory(out IotaInventory inventory))
            throw new InvalidOperationException("IotaInventory is not ready yet.");
        return inventory;
    }

    /// <summary>
    /// 备份当前库存，之后可以 RestoreIotas 回去。
    /// </summary>
    public static IotaInstance[] SnapshotIotas(IotaInventory inventory = null)
    {
        inventory ??= GetIotaInventory();

        var list = inventory.allIota;
        if (list == null)
            return Array.Empty<IotaInstance>();

        int length = list.length;
        var result = new IotaInstance[length];
        var buffer = list.buffer;

        for (int i = 0; i < length; i++)
            result[i] = buffer[i];

        return result;
    }

    /// <summary>
    /// 用已经构建好的 Iota 实例替换整个库存，返回替换前的库存。
    /// 注意：这是整表覆盖，不会自动合并相同 (base, potency, traits) 的堆叠。
    /// </summary>
    public static IotaInstance[] ReplaceAllIotas(IEnumerable<IotaInstance> stacks, bool tryRestore = true)
    {
        if (stacks == null)
            throw new ArgumentNullException(nameof(stacks));

        IotaInstance[] old = null;

        try
        {
            var inventory = GetIotaInventory();
            old = SnapshotIotas(inventory);

            // 必须用带容量的构造函数：无参构造不会初始化 buffer，Add 会 NRE。
            IotaInstance[] items = stacks as IotaInstance[] ?? stacks.ToArray();
            var list = new UnorderedListVal<IotaInstance>(Math.Max(8, items.Length));
            foreach (var stack in items)
                list.Add(stack);

            // 直接替换 IotaInventory 里的 allIota。
            inventory.allIota = list;

            // OnDeserialized 会 Clear 并重建 instanceExistsBaseIotaIdPotency。
            if (inventory.instanceExistsBaseIotaIdPotency == null)
                inventory.instanceExistsBaseIotaIdPotency = new IotaHashSet();
            inventory.OnDeserialized();

            // 标脏并排序（EnsureSorted 排完会把 dirty 清掉）。
            inventory.dirty = true;
            inventory.EnsureSorted();

            Save(_ => { Plugin.Instance.Log.LogInfo("替换Iota后保存成功"); });
        }
        catch (Exception e)
        {
            Plugin.Instance.Log.LogError("无法替换IotaInventory");
            Plugin.Instance.Log.LogError(e.Message);
            if (old != null && tryRestore)
            {
                ReplaceAllIotas(old, false);
            }
        }

        return old;
    }

    public static IotaInstance[] ReplaceAllIotas(params IotaInstance[] stacks)
        => ReplaceAllIotas((IEnumerable<IotaInstance>)stacks);

    public static void RestoreIotas(IEnumerable<IotaInstance> snapshot)
        => ReplaceAllIotas(snapshot);

    public static int TotalIotaCount(IotaInventory inventory = null)
    {
        inventory ??= GetIotaInventory();

        var list = inventory.allIota;
        if (list == null)
            return 0;

        int total = 0;
        int length = list.length;
        var buffer = list.buffer;

        for (int i = 0; i < length; i++)
            total += buffer[i].Count;

        return total;
    }

    // ---------------- ArcadeModeSongStateV2 ----------------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ArcadeModeSaveStateV2 GetArcadeModeSaveState(this SaveManager manager) => manager._OAb();

    public static bool TryGetArcadeModeSaveState(out ArcadeModeSaveStateV2 state)
    {
        state = null;
        SaveManager save = Instance;
        if (save == null)
            return false;

        state = save.GetArcadeModeSaveState();
        return state != null;
    }

    public static ArcadeModeSaveStateV2 GetArcadeModeSaveState()
    {
        if (!TryGetArcadeModeSaveState(out ArcadeModeSaveStateV2 state))
            throw new InvalidOperationException("ArcadeModeSaveStateV2 is not ready yet.");
        return state;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ArcadeModeSongStateV2 GetArcadeModeSongState(
        ArcadeModeSaveStateV2 saveState,
        ref SongInfo songInfo) => saveState.GetArcadeModeSongState(ref songInfo);

    public static void UpdateArcadeModeSongState(
        ArcadeModeSaveStateV2 saveState,
        ref SongInfo songInfo,
        InterferenceLevel level)
    {
        saveState.UpdateArcadeModeInterferenceLevel(ref songInfo, level);
        Save(_ => Plugin.Instance?.Log.LogInfo("更新 ArcadeModeSongStateV2 后保存成功"));
    }

    public static void ClearArcadeModeSongState(
        ArcadeModeSaveStateV2 saveState,
        ref SongInfo songInfo,
        ChartDifficultyFlag difficulty)
    {
        saveState.UpdateArcadeStateForClear(ref songInfo, difficulty);
        Save(_ => Plugin.Instance?.Log.LogInfo("更新 ArcadeModeSongStateV2 通关状态后保存成功"));
    }
}