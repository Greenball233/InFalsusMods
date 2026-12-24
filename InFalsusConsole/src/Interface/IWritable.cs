namespace InFalsusConsole;

public interface IWritable
{
    public void Write(string text);
    public void WriteLine(string text = null);

    public void WriteError(string text);

    public void WriteErrorLine(string text = null);
}