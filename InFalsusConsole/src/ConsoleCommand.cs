namespace InFalsusConsole;

public sealed class ConsoleCommand
{
    public string Name { get; }
    public string Description { get; }
    public string Usage { get; }
    public IReadOnlyList<string> Aliases { get; }
    public Action<CommandContext> Handler { get; }

    /// <summary>
    /// true 时 handler 会被调度到 Unity 主线程同步执行；false 时在控制台输入线程执行。
    /// 默认 true，方便直接操作游戏对象。
    /// </summary>
    public bool RunOnMainThread { get; }

    public ConsoleCommand(
        string name,
        Action<CommandContext> handler,
        string description = null,
        string usage = null,
        bool runOnMainThread = true,
        params string[] aliases)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("命令名不能为空。", nameof(name));
        if (handler == null)
            throw new ArgumentNullException(nameof(handler));

        Name = name.Trim();
        Handler = handler;
        Description = description ?? string.Empty;
        Usage = usage ?? string.Empty;
        RunOnMainThread = runOnMainThread;
        Aliases = (aliases ?? Array.Empty<string>())
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => a.Trim())
            .ToArray();
    }
}
