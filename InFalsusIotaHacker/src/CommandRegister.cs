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
                    c.WriteErrorLine("空的参数");
                    return;
                }

                SaveModifier.AddCards(c.Arguments, c.WriteLine, c.WriteLine);
            }, "添加卡牌。[]表示可选参数。其中card的具体格式为：cardBaseId,power,fortitude,rangeStart(-4~0),rangeEnd(0~4),[trait],[trait],[trait]\n例：cardadd 60,1000,20000,-4,1,36,ChromaticIsolation-Blue 45",
            "cardadd card1 [card2] [...]", aliases: "carda"));
        set.Add(new ConsoleCommand("iotarefresh", c =>
        {
            if (c.Arguments.Length > 0)
            {
                c.WriteErrorLine("多余的参数");
                return;
            }

            SaveModifier.RefreshIotaInventory(c);
        }, "刷新粒子库", aliases: "iotar"));
        set.Add(new ConsoleCommand("arcadeunlock", c =>
        {
            try
            {
                SaveModifier.UnlockAllDiveRecordSongs();
                c.WriteLine("解锁成功！");
            }
            catch (Exception e)
            {
                c.WriteErrorLine("无法解锁");
                c.WriteLine(e.ToString());
            }
        }, "解锁探潜记录里的全部曲目", aliases: "arcunl"));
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