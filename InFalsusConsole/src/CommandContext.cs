namespace InFalsusConsole;

public sealed class CommandContext : IWritable
{
    public string RawLine { get; }
    public string CommandName { get; }

    /// <summary>去掉命令名后的参数（已按 <see cref="CommandParser"/> 解析）。</summary>
    public string[] Arguments { get; }

    /// <summary>该命令所属的指令集。</summary>
    public CommandSet SourceCommandSet { get; }

    internal CommandContext(string rawLine, string commandName, string[] arguments, CommandSet sourceCommandSet)
    {
        RawLine = rawLine;
        CommandName = commandName;
        Arguments = arguments ?? Array.Empty<string>();
        SourceCommandSet = sourceCommandSet;
    }

    public void Write(string text)
    {
        if (text != null)
            NativeConsole.Write(text);
    }

    public void WriteLine(string text = null)
    {
        NativeConsole.WriteLine(text);
    }
    
    public void WriteError(string text)
    {
        if (text != null)
            NativeConsole.Write("[错误] " + text);
    }

    public void WriteLineError(string text = null)
    {
        NativeConsole.WriteLine("[错误] " + text);
    }
}
