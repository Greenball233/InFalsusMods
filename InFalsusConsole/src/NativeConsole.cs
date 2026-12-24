namespace InFalsusConsole;

/// <summary>
/// 进程内唯一的原生 Win32 控制台窗口（静态入口）。
/// 自动包含 <see cref="BasicCommandSet"/>（help / sets / load / unload / clear / exit），
/// 其他指令集通过静态方法注册/加载/卸载。
/// </summary>
public static class NativeConsole
{
    private static readonly object SetsLock = new();
    private static readonly List<CommandSet> LoadedSets = new();
    private static readonly Dictionary<string, CommandSet> AvailableSets = new(StringComparer.OrdinalIgnoreCase);

    static NativeConsole()
    {
        LoadedSets.Add(BasicCommandSet.Create());
        _prompt = LoadedSets[0].Prompt ?? "> ";
    }

    public static string Title { get; private set; } = "InFalsus Console";
    public static string Banner { get; private set; }

    private static string _prompt;
    public static string Prompt
    {
        get
        {
            lock (SetsLock)
                return _prompt;
        }
        set
        {
            lock (SetsLock)
                _prompt = string.IsNullOrEmpty(value) ? "> " : value;
        }
    }

    public static bool IsOpen => NativeConsoleRuntime.IsConsoleOpen;

    public static IReadOnlyList<CommandSet> LoadedCommandSets
    {
        get
        {
            lock (SetsLock)
                return LoadedSets.ToArray();
        }
    }

    public static IReadOnlyList<CommandSet> AvailableCommandSets
    {
        get
        {
            var result = new Dictionary<string, CommandSet>(StringComparer.OrdinalIgnoreCase);
            lock (SetsLock)
            {
                foreach (var set in AvailableSets.Values)
                    result[set.Name] = set;
            }

            foreach (var set in CommandSetRegistry.GetAll())
            {
                if (!result.ContainsKey(set.Name))
                    result[set.Name] = set;
            }

            return result.Values.ToArray();
        }
    }

    /// <summary>
    /// 把一个指令集登记到全局可用列表中（不会立即生效），之后可用 load &lt;name&gt; 加载。
    /// </summary>
    public static void RegisterCommandSet(CommandSet commandSet)
    {
        if (commandSet == null)
            throw new ArgumentNullException(nameof(commandSet));

        if (string.Equals(commandSet.Name, BasicCommandSet.Name, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"指令集名称 \"{BasicCommandSet.Name}\" 为保留名。", nameof(commandSet));

        lock (SetsLock)
        {
            if (AvailableSets.TryGetValue(commandSet.Name, out var existing) &&
                !ReferenceEquals(existing, commandSet))
            {
                throw new ArgumentException($"已存在同名指令集: {commandSet.Name}", nameof(commandSet));
            }

            AvailableSets[commandSet.Name] = commandSet;
        }
    }

    /// <summary>登记并立即加载一个指令集。</summary>
    public static void LoadCommandSet(CommandSet commandSet)
    {
        if (commandSet == null)
            throw new ArgumentNullException(nameof(commandSet));

        RegisterCommandSet(commandSet);
        if (!TryLoadCommandSet(commandSet.Name, out string error))
            throw new InvalidOperationException(error);
    }

    public static bool LoadCommandSet(string name)
    {
        return TryLoadCommandSet(name, out _);
    }

    public static bool UnloadCommandSet(string name)
    {
        return TryUnloadCommandSet(name, out _);
    }

    public static bool TryLoadCommandSet(string name, out string error)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            error = "指令集名称不能为空。";
            return false;
        }

        name = name.Trim();
        lock (SetsLock)
        {
            if (LoadedSets.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                error = $"指令集已加载: {name}";
                return false;
            }

            CommandSet commandSet;
            if (!AvailableSets.TryGetValue(name, out commandSet) &&
                !CommandSetRegistry.TryGet(name, out commandSet))
            {
                error = $"找不到指令集: {name}";
                return false;
            }

            if (string.Equals(commandSet.Name, BasicCommandSet.Name, StringComparison.OrdinalIgnoreCase))
            {
                error = "基础指令集 base 已始终加载。";
                return false;
            }

            if (TryFindCommandConflictsLocked(commandSet, out string conflictError))
            {
                error = conflictError;
                return false;
            }

            AvailableSets[commandSet.Name] = commandSet;
            LoadedSets.Add(commandSet);
            RefreshPromptLocked();
            error = null;
            return true;
        }
    }

    private static bool TryFindCommandConflictsLocked(CommandSet incoming, out string error)
    {
        var conflicts = new List<string>();

        foreach (CommandSet loaded in LoadedSets)
        {
            foreach (ConsoleCommand incomingCommand in incoming.Commands)
            {
                foreach (string token in EnumerateTokens(incomingCommand))
                {
                    ConsoleCommand existingCommand = loaded.Find(token);
                    if (existingCommand != null)
                    {
                        conflicts.Add(
                            $"\"{token}\"（{incoming.Name}.{incomingCommand.Name} 与 {loaded.Name}.{existingCommand.Name}）");
                    }
                }
            }
        }

        if (conflicts.Count == 0)
        {
            error = null;
            return false;
        }

        // 去重并保持稳定顺序
        string[] distinct = conflicts.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        error = $"指令集 \"{incoming.Name}\" 与已加载指令集存在同名指令/别名: {string.Join("; ", distinct)}";
        return true;
    }

    private static IEnumerable<string> EnumerateTokens(ConsoleCommand command)
    {
        yield return command.Name;
        foreach (string alias in command.Aliases)
            yield return alias;
    }

    public static bool TryUnloadCommandSet(string name, out string error)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            error = "指令集名称不能为空。";
            return false;
        }

        name = name.Trim();
        if (string.Equals(name, BasicCommandSet.Name, StringComparison.OrdinalIgnoreCase))
        {
            error = "基础指令集 base 不能卸载。";
            return false;
        }

        lock (SetsLock)
        {
            int index = LoadedSets.FindIndex(
                s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index <= 0)
            {
                error = $"指令集未加载: {name}";
                return false;
            }

            LoadedSets.RemoveAt(index);
            RefreshPromptLocked();
            error = null;
            return true;
        }
    }

    public static bool IsCommandSetLoaded(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        lock (SetsLock)
        {
            return LoadedSets.Any(
                s => string.Equals(s.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// 打开控制台（使用当前已加载的指令集）。
    /// 窗口已存在时更新标题/横幅并聚焦。
    /// </summary>
    public static Task Show(string title = null, string banner = null, bool focus = true)
    {
        if (!string.IsNullOrWhiteSpace(title))
            Title = title.Trim();
        Banner = banner;

        return NativeConsoleRuntime.ShowAsync(focus);
    }

    /// <summary>打开控制台，并登记/加载传入的指令集。</summary>
    public static Task Show(string title, CommandSet commandSet, string banner = null, bool focus = true)
    {
        if (commandSet == null)
            throw new ArgumentNullException(nameof(commandSet));

        RegisterCommandSet(commandSet);
        if (!IsCommandSetLoaded(commandSet.Name) &&
            !TryLoadCommandSet(commandSet.Name, out string error))
        {
            throw new InvalidOperationException(error);
        }

        string effectiveBanner = banner ?? commandSet.Banner;
        if (!string.IsNullOrWhiteSpace(title))
            Title = title.Trim();
        Banner = effectiveBanner;

        return NativeConsoleRuntime.ShowAsync(focus);
    }

    public static Task Show(string title, IEnumerable<CommandSet> commandSets, string banner = null, bool focus = true)
    {
        if (commandSets != null)
        {
            foreach (var commandSet in commandSets)
            {
                if (commandSet == null)
                    continue;
                RegisterCommandSet(commandSet);
                if (!IsCommandSetLoaded(commandSet.Name) &&
                    !TryLoadCommandSet(commandSet.Name, out string error))
                {
                    throw new InvalidOperationException(error);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(title))
            Title = title.Trim();
        Banner = banner;

        return NativeConsoleRuntime.ShowAsync(focus);
    }

    public static Task Show(
        string title,
        IEnumerable<ConsoleCommand> commands,
        string banner = null,
        string prompt = "> ",
        bool focus = true)
    {
        var commandSet = new CommandSet(title, banner) { Prompt = prompt ?? "> " }.AddRange(commands);
        return Show(title, commandSet, banner, focus);
    }

    /// <summary>仅关闭控制台窗口，不退出游戏。</summary>
    public static void Close()
    {
        NativeConsoleRuntime.Close(true);
    }

    public static void Write(string text)
    {
        NativeConsoleRuntime.Write(text);
    }

    public static void WriteLine(string text = null)
    {
        NativeConsoleRuntime.WriteLine(text);
    }

    public static void PrintHelp(bool groupBySet = true)
    {
        NativeConsoleRuntime.PrintHelp(groupBySet);
    }

    public static void PrintCommandSets()
    {
        NativeConsoleRuntime.PrintCommandSets();
    }

    public static void ClearScreen()
    {
        NativeConsoleRuntime.ClearScreen();
    }

    internal static ConsoleCommand FindCommand(string token, out CommandSet source)
    {
        CommandSet[] snapshot;
        lock (SetsLock)
            snapshot = LoadedSets.ToArray();

        // 加载时会校验同名指令/别名，正常不会出现冲突；这里仍从后往前查找以保持确定性。
        for (int i = snapshot.Length - 1; i >= 0; i--)
        {
            var command = snapshot[i].Find(token);
            if (command != null)
            {
                source = snapshot[i];
                return command;
            }
        }

        source = null;
        return null;
    }

    private static void RefreshPromptLocked()
    {
        for (int i = LoadedSets.Count - 1; i >= 0; i--)
        {
            string prompt = LoadedSets[i].Prompt;
            if (!string.IsNullOrEmpty(prompt))
            {
                _prompt = prompt;
                return;
            }
        }

        _prompt = "> ";
    }
}
