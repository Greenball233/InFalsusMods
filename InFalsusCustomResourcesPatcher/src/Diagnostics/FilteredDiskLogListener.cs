using BepInEx;
using BepInEx.Logging;

namespace InFalsusCustomResourcesPatcher.Diagnostics;

public class FilteredDiskLogListener : ILogListener
{
    /// <summary>
    ///     Creates a new disk log listener, only works when the target log source works.
    /// </summary>
    /// <param name="localPath">Path to the log.</param>
    /// <param name="targetLogSource"></param>
    /// <param name="displayedLogLevel">Log levels to display.</param>
    /// <param name="appendLog">Whether to append logs to an already existing log file.</param>
    /// <param name="delayedFlushing">
    ///     Whether to delay flushing to disk to improve performance. Useful to set this to false
    ///     when debugging crashes.
    /// </param>
    /// <param name="fileLimit">Maximum amount of concurrently opened log files. Can help with infinite game boot loops.</param>
    public FilteredDiskLogListener(string localPath, ILogSource targetLogSource,
        LogLevel displayedLogLevel = LogLevel.Info,
        bool appendLog = false,
        bool delayedFlushing = true,
        int fileLimit = 5)
    {
        DisplayedLogLevel = displayedLogLevel;
        TargetLogSource = targetLogSource;
        if (TargetLogSource == null) throw new ArgumentNullException(nameof(TargetLogSource));

        var counter = 1;

        FileStream fileStream;

        while (!Utility.TryOpenFileStream(Path.Combine(Paths.BepInExRootPath, localPath),
                   appendLog ? FileMode.Append : FileMode.Create, out fileStream,
                   share: FileShare.Read, access: FileAccess.Write))
        {
            ManualLogSource manualLogSource = Plugin.Instance?.Log;
            if (counter == fileLimit)
            {
                manualLogSource?.Log(LogLevel.Error, "Couldn't open a log file for writing. Skipping log file creation");

                return;
            }

            manualLogSource?.Log(LogLevel.Warning, $"Couldn't open log file '{localPath}' for writing, trying another...");

            localPath = $"LogOutput.{counter++}.log";
        }

        LogWriter = TextWriter.Synchronized(new StreamWriter(fileStream, Utility.UTF8NoBom));

        if (delayedFlushing) FlushTimer = new Timer(o => { LogWriter?.Flush(); }, null, 2000, 2000);

        InstantFlushing = !delayedFlushing;
    }


    public ILogSource TargetLogSource { get; protected set; }

    /// <summary>
    ///     Log levels to display.
    /// </summary>
    public LogLevel DisplayedLogLevel { get; }

    /// <summary>
    ///     Writer for the disk log.
    /// </summary>
    public TextWriter LogWriter { get; protected set; }

    /// <summary>
    ///     Timer for flushing the logs to a file.
    /// </summary>
    private Timer FlushTimer { get; }

    private bool InstantFlushing { get; }

    /// <inheritdoc />
    public LogLevel LogLevelFilter => DisplayedLogLevel;

    /// <inheritdoc />
    public void LogEvent(object sender, LogEventArgs eventArgs)
    {
        if (LogWriter == null)
            return;

        if (TargetLogSource == null || TargetLogSource != eventArgs.Source) return;

        LogWriter.WriteLine(eventArgs.ToString());

        if (InstantFlushing)
            LogWriter.Flush();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        FlushTimer?.Dispose();

        try
        {
            LogWriter?.Flush();
            LogWriter?.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    ~FilteredDiskLogListener()
    {
        Dispose();
    }
}