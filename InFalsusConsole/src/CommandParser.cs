using System.Text;

namespace InFalsusConsole;

public static class CommandParser
{
    public static string[] ParseCommand(string command, bool removeEmpty)
    {
        List<string> args = new();
        bool isInQuote = false;
        StringBuilder sb = new StringBuilder();
        for (var i = 0; i < command.Length; i++)
        {
            var c = command[i];
            if (c == '\\' && i + 1 < command.Length && (command[i + 1] == '"' || command[i + 1] == '\\'))
            {
                sb.Append(command[++i]);
                continue;
            }

            if (c == '\"')
            {
                isInQuote = !isInQuote;
                continue;
            }

            if (c == ' ' && !isInQuote)
            {
                args.Add(sb.ToString());
                sb.Clear();
                continue;
            }

            sb.Append(c);
        }

        args.Add(sb.ToString());
        return removeEmpty ? args.Where(s => !string.IsNullOrEmpty(s)).ToArray() : args.ToArray();
    }
}
