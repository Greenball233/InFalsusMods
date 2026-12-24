using InFalsusConsole;
using InFalsusInterference.Config;
using Str;

namespace InFalsusInterference;

public static class CommandRegister
{
    public static void Init()
    {
        CommandSet set = new CommandSet("interference", "In Falsus Interference")
        {
            Description = "控制 Interference 模组的开关与等级。"
        };

        set.Add(new ConsoleCommand(
            "interference",
            HandleCommand,
            "查看或修改 Interference 配置",
            "interference [status|true|false|level <1-5>]", aliases: "interf"));

        try
        {
            NativeConsole.LoadCommandSet(set);
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogError("无法注册 Interference 控制台指令集。");
            Plugin.Instance?.Log.LogError(e);
        }
    }

    private static void HandleCommand(CommandContext context)
    {
        string[] args = context.Arguments;
        if (args.Length == 0 || string.Equals(args[0], "status", StringComparison.OrdinalIgnoreCase))
        {
            PrintStatus(context);
            return;
        }

        switch (args[0])
        {
            case "true":
                Configuration.Enabled.Value = true;
                Configuration.Save();
                context.WriteLine("已启用：是");
                return;

            case "false":
                Configuration.Enabled.Value = false;
                Configuration.Save();
                context.WriteLine("已启用：否");
                return;

            case "level":
                if (args.Length < 2 || !int.TryParse(args[1], out int level) || level < 1 || level > 5)
                {
                    context.WriteLine("用法: interference level <1-5>");
                    return;
                }

                Configuration.Level.Value = level;
                Configuration.Save();
                context.WriteLine($"新的等级：{GetLocalizedLevelText(level)} ({level})");
                return;

            default:
                context.WriteLine("用法: interference [status|true|false|level <1-5>]");
                return;
        }
    }

    private static void PrintStatus(CommandContext context)
    {
        context.WriteLine($"已启用：{(Configuration.Enabled.Value ? "是" : "否")}");
        context.WriteLine($"当前等级：{GetLocalizedLevelText(Configuration.Level.Value)} ({Configuration.Level.Value})");
    }

    private static string GetLocalizedLevelText(int level)
    {
        Strings.Key key = level switch
        {
            1 => Strings.Key.InterferenceLevelLowestUpper,
            2 => Strings.Key.InterferenceLevelLowUpper,
            3 => Strings.Key.InterferenceLevelMediumUpper,
            4 => Strings.Key.InterferenceLevelHighUpper,
            5 => Strings.Key.InterferenceLevelHighestUpper,
            _ => Strings.Key.InterferenceLevelNoneUpper
        };

        return Strings.Get(key);
    }
}
