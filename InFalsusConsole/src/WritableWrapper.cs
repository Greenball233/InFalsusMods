using BepInEx.Logging;

namespace InFalsusConsole;

public class WritableWrapper : IWritable
{
    private Action<string> _write, _writeLine, _writeError, _writeErrorLine;

    public WritableWrapper(Action<string> write, Action<string> writeLine, Action<string> writeError, Action<string> writeErrorLine)
    {
        _write = write ?? throw new ArgumentNullException(nameof(write));
        _writeLine = writeLine ?? throw new ArgumentNullException(nameof(writeLine));
        _writeError = writeError ?? throw new ArgumentNullException(nameof(writeError));
        _writeErrorLine = writeErrorLine ?? throw new ArgumentNullException(nameof(writeErrorLine));
    }

    public void Write(string text)
    {
        _write.Invoke(text);
    }

    public void WriteLine(string text = null)
    {
        _writeLine.Invoke(text);
    }

    public void WriteError(string text)
    {
        _writeError.Invoke(text);
    }

    public void WriteErrorLine(string text = null)
    {
        _writeErrorLine.Invoke(text);
    }
}