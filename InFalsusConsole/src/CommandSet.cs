namespace InFalsusConsole;

/// <summary>
/// 一个控制台会话可用的命令集。用 <see cref="Add(string, Action{CommandContext}, string, string, bool, string[])"/> 构建。
/// </summary>
public sealed class CommandSet
{
    private readonly Dictionary<string, ConsoleCommand> _byToken = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ConsoleCommand> _commands = new();

    public string Name { get; }
    public string Banner { get; set; }
    public string Description { get; set; }
    public string Prompt { get; set; } = "> ";
    public IReadOnlyList<ConsoleCommand> Commands => _commands;

    public CommandSet(string name, string banner = null)
    {
        Name = string.IsNullOrWhiteSpace(name) ? "Console" : name.Trim();
        Banner = banner;
    }

    public CommandSet Add(
        string name,
        Action<CommandContext> handler,
        string description = null,
        string usage = null,
        bool runOnMainThread = true,
        params string[] aliases)
    {
        return Add(new ConsoleCommand(name, handler, description, usage, runOnMainThread, aliases));
    }

    public CommandSet Add(ConsoleCommand command)
    {
        if (command == null)
            throw new ArgumentNullException(nameof(command));

        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!tokens.Add(command.Name) || _byToken.ContainsKey(command.Name))
            throw new ArgumentException($"命令或别名重复: {command.Name}", nameof(command));

        foreach (var alias in command.Aliases)
        {
            if (!tokens.Add(alias) || _byToken.ContainsKey(alias))
                throw new ArgumentException($"命令或别名重复: {alias}", nameof(command));
        }

        _byToken[command.Name] = command;
        foreach (var alias in command.Aliases)
            _byToken[alias] = command;

        _commands.Add(command);
        return this;
    }

    public CommandSet AddRange(IEnumerable<ConsoleCommand> commands)
    {
        if (commands == null)
            throw new ArgumentNullException(nameof(commands));

        foreach (var command in commands)
            Add(command);
        return this;
    }

    public ConsoleCommand Find(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;
        return _byToken.TryGetValue(token, out var command) ? command : null;
    }
}
