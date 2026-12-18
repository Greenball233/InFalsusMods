namespace InFalsusConsole;

/// <summary>
/// 全局指令集注册表。注册后，任意控制台都可以通过基础指令 <c>load &lt;name&gt;</c> 加载。
/// </summary>
public static class CommandSetRegistry
{
    private static readonly object Sync = new();
    private static readonly Dictionary<string, CommandSet> Sets = new(StringComparer.OrdinalIgnoreCase);

    public static void Register(CommandSet commandSet)
    {
        if (commandSet == null)
            throw new ArgumentNullException(nameof(commandSet));

        lock (Sync)
        {
            if (Sets.ContainsKey(commandSet.Name))
                throw new ArgumentException($"指令集已注册: {commandSet.Name}", nameof(commandSet));
            Sets[commandSet.Name] = commandSet;
        }
    }

    public static bool TryRegister(CommandSet commandSet)
    {
        if (commandSet == null)
            throw new ArgumentNullException(nameof(commandSet));

        lock (Sync)
        {
            if (Sets.ContainsKey(commandSet.Name))
                return false;
            Sets[commandSet.Name] = commandSet;
            return true;
        }
    }

    public static bool Unregister(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        lock (Sync)
            return Sets.Remove(name.Trim());
    }

    public static bool TryGet(string name, out CommandSet commandSet)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            commandSet = null;
            return false;
        }

        lock (Sync)
            return Sets.TryGetValue(name.Trim(), out commandSet);
    }

    public static IReadOnlyList<CommandSet> GetAll()
    {
        lock (Sync)
            return Sets.Values.ToArray();
    }
}
