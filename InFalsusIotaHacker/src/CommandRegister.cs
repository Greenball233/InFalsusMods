using InFalsusConsole;

namespace InFalsusIotaHacker;

public static class CommandRegister
{
    public static void Init()
    {
        CommandSet set = new CommandSet("iotahacker", "In Falsus Iota Hacker");
        set.Add(new ConsoleCommand("cardadd", c =>
            {
                if (c.Arguments.Length < 1)
                {
                    c.WriteLine("错误：空的参数");
                    return;
                }

                SaveModifier.AddCards(c.Arguments, c.WriteLine, c.WriteLine);
            }, "添加卡牌。[]表示可选参数",
            "cardadd cardBaseId,power,fortitude,rangeStart(-4~0),rangeEnd(0~4),[trait],[trait],[trait] ...(另一张)"));
        set.Add(new ConsoleCommand("iotarefresh", c =>
        {
            if (c.Arguments.Length > 0)
            {
                c.WriteLine("错误：多余的参数");
                return;
            }

            SaveModifier.RefreshIotaInventory(c);
        }, "刷新粒子库"));
        set.Add(new ConsoleCommand("arcadeunlock", c =>
        {
            try
            {
                SaveModifier.UnlockAllDiveRecordSongs();
                c.WriteLine("解锁成功！");
            }
            catch (Exception e)
            {
                c.WriteLine("错误：无法解锁");
                c.WriteLine(e.ToString());
            }
        }, "解锁探潜记录里的全部曲目"));
        try
        {
            NativeConsole.LoadCommandSet(set);
        }
        catch (Exception e)
        {
            Plugin.Instance.Log.LogError("无法注册指令。");
            Plugin.Instance.Log.LogError(e);
        }
    }
}