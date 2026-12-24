using System;
using System.Text;
using BepInEx.Logging;

namespace InFalsusConsole;

public class ManualLogSourceWriter : IWritable
{
    private readonly StringBuilder _sb = new(), _sbError = new();
    private readonly ManualLogSource _logger;

    public ManualLogSourceWriter(ManualLogSource logger)
    {
        _logger = logger;
    }

    public void Write(string text)
    {
        Parse(text, _sb, _logger.LogInfo);
    }

    public void WriteLine(string text = null)
    {
        if (!string.IsNullOrEmpty(text))
        {
            Write(text);
        }

        Write("\n");
    }
    
    public void WriteError(string text)
    {
        Parse(text, _sbError, _logger.LogError);
    }

    public void WriteErrorLine(string text = null)
    {
        if (!string.IsNullOrEmpty(text))
        {
            WriteError(text);
        }

        WriteError("\n");
    }

    private static void Parse(string text, StringBuilder remainedString, Action<string> output)
    {
        if (string.IsNullOrEmpty(text))
            return;

        ReadOnlySpan<char> span = text.AsSpan();
        int start = 0;

        while (true)
        {
            int idx = span.Slice(start).IndexOf('\n');
            if (idx < 0)
            {
                var tail = span.Slice(start);
                if (!tail.IsEmpty)
                    remainedString.Append(tail);
                return;
            }

            var line = span.Slice(start, idx);

            if (!line.IsEmpty && line[^1] == '\r')
                line = line.Slice(0, line.Length - 1);

            if (remainedString.Length > 0)
            {
                remainedString.Append(line);
                output(remainedString.ToString());
                remainedString.Clear();
            }
            else
            {
                output(line.ToString());
            }

            start += idx + 1;
            if (start > span.Length)
                return;
        }
    }

    public static implicit operator ManualLogSourceWriter(ManualLogSource log)
    {
        return new ManualLogSourceWriter(log);
    }
}