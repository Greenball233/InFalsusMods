using BepInEx.Logging;

namespace InFalsusConsole;

public class WritableWrapper : IWritable
{
    private Action<string> _write, _writeLine;

    public WritableWrapper(Action<string> write, Action<string> writeLine)
    {
        _write = write ?? throw new ArgumentNullException(nameof(write));
        _writeLine = writeLine ?? throw new ArgumentNullException(nameof(writeLine));
    }

    public void Write(string text)
    {
        _write.Invoke(text);
    }

    public void WriteLine(string text = null)
    {
        throw new NotImplementedException();
    }
}