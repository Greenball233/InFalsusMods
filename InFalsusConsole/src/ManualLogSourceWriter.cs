using System;
using System.Text;
using BepInEx.Logging;

namespace InFalsusConsole;

public class ManualLogSourceWriter : IWritable
{
    private readonly StringBuilder _sb = new StringBuilder();
    private readonly ManualLogSource _logger;

    public ManualLogSourceWriter(ManualLogSource logger)
    {
        _logger = logger;
    }

    public void Write(string text)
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
                    _sb.Append(tail);
                return;
            }

            var line = span.Slice(start, idx);

            if (!line.IsEmpty && line[^1] == '\r')
                line = line.Slice(0, line.Length - 1);

            if (_sb.Length > 0)
            {
                _sb.Append(line);
                _logger.LogInfo(_sb.ToString());
                _sb.Clear();
            }
            else
            {
                _logger.LogInfo(line.ToString());
            }

            start += idx + 1;
            if (start > span.Length)
                return;
        }
    }

    public void WriteLine(string text = null)
    {
        if (!string.IsNullOrEmpty(text))
        {
            Write(text);
        }

        Write("\n");
    }

    public static implicit operator ManualLogSourceWriter(ManualLogSource log)
    {
        return new ManualLogSourceWriter(log);
    }
}