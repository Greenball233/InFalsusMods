namespace InFalsusConsole;

/// <summary>
/// 自动加载的通用基础指令集（name = base，不可卸载）。
/// </summary>
public static class BasicCommandSet
{
    public const string Name = "base";

    public static CommandSet Create()
    {
        var set = new CommandSet(Name, "InFalsus Console")
        {
            Prompt = "> ",
            Description = "通用基础指令集"
        };

        set.Add(
            "help",
            c =>
            {
                bool groupBySet = true;
                if (c.Arguments.Length > 0)
                {
                    if (!bool.TryParse(
                            c.Arguments[0], out groupBySet))
                    {
                        c.WriteLineError("非法的布尔值" + c.Arguments[0]);
                        return;
                    }
                }
                NativeConsole.PrintHelp(groupBySet);
            },
            "列出可用命令。参数表示是否按命令组分组显示命令。",
            "help, ? groupBySet",
            true,
            "?");

        set.Add(
            "sets",
            _ => NativeConsole.PrintCommandSets(),
            "列出已注册与已加载的指令集",
            "sets");

        set.Add(
            "load",
            ctx =>
            {
                if (ctx.Arguments.Length == 0)
                {
                    ctx.WriteLine("用法: load <name...>");
                    ctx.WriteLine("可用指令集:");
                    NativeConsole.PrintCommandSets();
                    return;
                }

                foreach (string name in ctx.Arguments)
                {
                    if (NativeConsole.TryLoadCommandSet(name, out string error))
                        ctx.WriteLine($"已加载指令集: {name}");
                    else
                        ctx.WriteLineError(error);
                }
            },
            "加载指令集",
            "load <name...>");

        set.Add(
            "unload",
            ctx =>
            {
                if (ctx.Arguments.Length == 0)
                {
                    ctx.WriteLine("用法: unload <name...>");
                    return;
                }

                foreach (string name in ctx.Arguments)
                {
                    if (NativeConsole.TryUnloadCommandSet(name, out string error))
                        ctx.WriteLine($"已卸载指令集: {name}");
                    else
                        ctx.WriteLineError(error);
                }
            },
            "卸载指令集（base 不可卸载）",
            "unload <name...>");

        set.Add(
            "clear",
            _ => NativeConsole.ClearScreen(),
            "清空控制台",
            "clear, cls",
            true,
            "cls");

        set.Add(
            "exit",
            ctx =>
            {
                ctx.WriteLine("正在关闭控制台（游戏继续运行）...");
                NativeConsole.Close();
            },
            "仅关闭控制台，不退出游戏",
            "exit, quit",
            true,
            "quit");

        return set;
    }
}
