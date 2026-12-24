using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx.Logging;
using InFalsusConsole.Native;

namespace InFalsusConsole;

/// <summary>
/// 游戏进程不附着额外控制台，而是启动一个独立的 PowerShell 辅助进程持有我们自己的控制台窗口，
/// 通过命名管道双向通信。这样 BepInEx 的控制台和本模组的交互控制台是两个独立窗口，
/// 关闭本模组窗口 / Ctrl+C 只会结束辅助进程，不会影响游戏进程。
/// </summary>
internal static class NativeConsoleRuntime
{
    private const string HostScriptResourceName = "InFalsusConsole.InFalsusConsoleHost.ps1";
    private const int ConnectTimeoutMs = 15000;

    private static readonly Lazy<string> HostScript = new(
        LoadHostScriptFromResource,
        LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly object Sync = new();
    private static readonly SemaphoreSlim OpenGate = new(1, 1);

    private static ManualLogSource _log = BepInEx.Logging.Logger.CreateLogSource("InFalsusConsole");
    private static ConsoleContext _context;

    internal static bool IsConsoleOpen => Volatile.Read(ref _context) != null;

    internal static void Initialize(ManualLogSource log)
    {
        if (log != null)
            _log = log;
    }

    internal static void LogError(string message)
    {
        _log?.LogError(message);
    }

    internal static void LogInfo(string message)
    {
        _log?.LogInfo(message);
    }

    internal static void LogWarning(string message)
    {
        _log?.LogWarning(message);
    }

    private sealed class ConsoleContext
    {
        public NamedPipeServerStream OutputPipe;
        public NamedPipeServerStream InputPipe;
        public StreamReader Reader;
        public StreamWriter Writer;
        public BlockingCollection<string> OutputQueue;
        public IntPtr ProcessHandle;
        public uint ProcessId;
        public volatile bool Open = true;
    }

    internal static async Task ShowAsync(bool focus)
    {
        lock (Sync)
        {
            if (_context != null)
            {
                WriteBanner();
                return;
            }
        }

        await OpenGate.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (Sync)
            {
                if (_context != null)
                {
                    WriteBanner();
                    return;
                }
            }

            ConsoleContext ctx;
            try
            {
                ctx = await OpenHelperConsoleAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogError("打开控制台失败: " + ex);
                return;
            }

            lock (Sync)
            {
                if (_context != null)
                {
                    CloseContextLocked(ctx, "控制台已被其他会话打开");
                    return;
                }

                _context = ctx;
                StartOutputThread(ctx);
                WriteBanner();
                StartInputLoop(ctx);
            }
        }
        finally
        {
            OpenGate.Release();
        }
    }

    internal static void Close(bool wait)
    {
        lock (Sync)
        {
            if (_context == null)
                return;
            CloseContextLocked(_context, "关闭控制台请求");
        }
    }

    /// <summary>游戏退出时调用，显式结束辅助控制台进程；即使未调用，管道断开/父进程监控也会让辅助进程退出。</summary>
    internal static void Shutdown()
    {
        lock (Sync)
        {
            if (_context == null)
                return;
            CloseContextLocked(_context, "游戏退出");
        }
    }

    internal static void ClearScreen()
    {
        SendRaw("c");
    }

    internal static void Write(string value)
    {
        if (value == null)
            return;

        SendText("w", value);
    }

    internal static void WriteLine(string value = null)
    {
        SendText("o", value ?? string.Empty);
    }

    private static void SendText(string tag, string value)
    {
        if (value == null)
            value = string.Empty;

        if (value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0)
        {
            string[] lines = value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string line in lines)
                SendRaw(tag + line);
            return;
        }

        SendRaw(tag + value);
    }

    private static void SendRaw(string line)
    {
        ConsoleContext ctx = Volatile.Read(ref _context);
        if (ctx == null || !ctx.Open)
            return;

        try
        {
            // 主线程只做入队，真正的管道写入交给后台输出线程，避免控制台慢时阻塞 Unity 主线程。
            ctx.OutputQueue?.Add(line);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static string LoadHostScriptFromResource()
    {
        using Stream stream = typeof(NativeConsoleRuntime).Assembly.GetManifestResourceStream(HostScriptResourceName);
        if (stream == null)
            throw new MissingManifestResourceException($"找不到内嵌的控制台辅助脚本资源: {HostScriptResourceName}");

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string EscapeSingleQuoted(string value)
    {
        return value.Replace("'", "''");
    }

    private static string GetPowerShellPath()
    {
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string path = Path.Combine(windowsDir, @"System32\WindowsPowerShell\v1.0\powershell.exe");
        return File.Exists(path) ? path : "powershell.exe";
    }

    private static async Task<ConsoleContext> OpenHelperConsoleAsync()
    {
        string baseName = $"InFalsusConsole_{Environment.ProcessId}_{Guid.NewGuid():N}";
        string outputPipeName = baseName + "_out";
        string inputPipeName = baseName + "_in";
        string scriptPipeName = baseName + "_script";

        // 使用多条单向命名管道，避免同一管道句柄上并发读写造成的阻塞。
        var outputPipe = new NamedPipeServerStream(
            outputPipeName,
            PipeDirection.Out,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.None);
        var inputPipe = new NamedPipeServerStream(
            inputPipeName,
            PipeDirection.In,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.None);
        var scriptPipe = new NamedPipeServerStream(
            scriptPipeName,
            PipeDirection.Out,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.None);

        IntPtr processHandle = IntPtr.Zero;
        try
        {
            // 脚本直接内嵌在 DLL 中，只通过固定长度的引导命令启动 PowerShell，
            // 实际脚本经由命名管道传入，避免 -EncodedCommand 受命令行长度上限影响。
            string bootstrap =
                "$ErrorActionPreference='Stop';" +
                $"$p=[System.IO.Pipes.NamedPipeClientStream]::new('.','{EscapeSingleQuoted(scriptPipeName)}',[System.IO.Pipes.PipeDirection]::In);" +
                $"$p.Connect({ConnectTimeoutMs});" +
                "$r=[System.IO.StreamReader]::new($p,[System.Text.Encoding]::UTF8);" +
                "$s=$r.ReadToEnd();$r.Dispose();$p.Dispose();" +
                $"& ([scriptblock]::Create($s)) " +
                $"-OutputPipeName '{EscapeSingleQuoted(outputPipeName)}' " +
                $"-InputPipeName '{EscapeSingleQuoted(inputPipeName)}' " +
                $"-ParentPid {Environment.ProcessId}";
            string encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(bootstrap));
            string args =
                $"-NoLogo -NoProfile -ExecutionPolicy Bypass -EncodedCommand {encodedCommand}";

            processHandle = Win32ProcessApi.StartNewConsoleProcess(
                GetPowerShellPath(),
                args,
                out uint processId);

            await SendHostScriptAsync(scriptPipe).ConfigureAwait(false);
            scriptPipe = null;

            await WaitForPipeConnectionAsync(outputPipe).ConfigureAwait(false);
            await WaitForPipeConnectionAsync(inputPipe).ConfigureAwait(false);

            var utf8 = new UTF8Encoding(false);
            var ctx = new ConsoleContext
            {
                OutputPipe = outputPipe,
                InputPipe = inputPipe,
                Reader = new StreamReader(inputPipe, utf8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096,
                    leaveOpen: true),
                Writer = new StreamWriter(outputPipe, utf8, bufferSize: 4096, leaveOpen: true) { AutoFlush = true },
                OutputQueue = new BlockingCollection<string>(),
                ProcessHandle = processHandle,
                ProcessId = processId
            };

            processHandle = IntPtr.Zero; // 所有权移交给 ctx
            outputPipe = null;
            inputPipe = null;
            return ctx;
        }
        catch
        {
            if (processHandle != IntPtr.Zero)
            {
                Win32ProcessApi.TerminateProcess(processHandle, 0);
                Win32ProcessApi.CloseHandleSafe(processHandle);
            }

            try
            {
                scriptPipe?.Dispose();
            }
            catch
            {
            }

            try
            {
                outputPipe?.Dispose();
            }
            catch
            {
            }

            try
            {
                inputPipe?.Dispose();
            }
            catch
            {
            }

            throw;
        }
    }

    private static async Task SendHostScriptAsync(NamedPipeServerStream scriptPipe)
    {
        await WaitForPipeConnectionAsync(scriptPipe).ConfigureAwait(false);

        byte[] payload = Encoding.UTF8.GetBytes(HostScript.Value);
        await scriptPipe.WriteAsync(payload, 0, payload.Length).ConfigureAwait(false);
        await scriptPipe.FlushAsync().ConfigureAwait(false);
        scriptPipe.Dispose();
    }

    private static async Task WaitForPipeConnectionAsync(NamedPipeServerStream pipe)
    {
        using var cts = new CancellationTokenSource(ConnectTimeoutMs);
        try
        {
            await pipe.WaitForConnectionAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"控制台辅助进程未在 {ConnectTimeoutMs} 毫秒内连接。");
        }
    }

    private static void StartOutputThread(ConsoleContext ctx)
    {
        var output = new Thread(() => OutputLoop(ctx))
        {
            IsBackground = true,
            Name = "InFalsusConsole.PipeOutput"
        };
        output.Start();
    }

    private static void OutputLoop(ConsoleContext ctx)
    {
        try
        {
            foreach (string line in ctx.OutputQueue.GetConsumingEnumerable())
            {
                if (!ctx.Open)
                    break;

                try
                {
                    ctx.Writer.WriteLine(line);
                }
                catch
                {
                    break;
                }
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            LogError("控制台输出线程异常: " + ex);
        }
    }

    private static void StartInputLoop(ConsoleContext ctx)
    {
        _ = Task.Run(() => InputLoopAsync(ctx));
    }

    private static async Task InputLoopAsync(ConsoleContext ctx)
    {
        try
        {
            while (ctx.Open)
            {
                WritePromptSafe();

                string line = await ctx.Reader.ReadLineAsync().ConfigureAwait(false);
                if (!ctx.Open || line == null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                await DispatchLineAsync(line.Trim()).ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        catch (Exception ex)
        {
            LogError("控制台输入线程异常: " + ex);
        }

        if (ctx.Open)
            CloseContextFromInput(ctx, "辅助控制台已关闭");
    }

    private static void CloseContextFromInput(ConsoleContext ctx, string reason)
    {
        lock (Sync)
        {
            if (_context != ctx)
                return;
            CloseContextLocked(ctx, reason);
        }
    }

    private static void CloseContextLocked(ConsoleContext ctx, string reason)
    {
        if (!ctx.Open && _context != ctx)
            return;

        ctx.Open = false;
        if (ReferenceEquals(_context, ctx))
            _context = null;

        try
        {
            ctx.OutputQueue?.CompleteAdding();
        }
        catch
        {
        }

        if (ctx.ProcessHandle != IntPtr.Zero)
        {
            try
            {
                Win32ProcessApi.TerminateProcess(ctx.ProcessHandle, 0);
            }
            catch
            {
                // ignored
            }

            Win32ProcessApi.CloseHandleSafe(ctx.ProcessHandle);
            ctx.ProcessHandle = IntPtr.Zero;
        }

        try
        {
            ctx.Writer?.Dispose();
        }
        catch
        {
        }

        try
        {
            ctx.Reader?.Dispose();
        }
        catch
        {
        }

        try
        {
            ctx.OutputPipe?.Dispose();
        }
        catch
        {
        }

        try
        {
            ctx.InputPipe?.Dispose();
        }
        catch
        {
        }

        ctx.Writer = null;
        ctx.Reader = null;
        ctx.OutputPipe = null;
        ctx.InputPipe = null;

        LogInfo($"控制台已关闭（{reason}），游戏继续运行。");
    }

    private static void WriteBanner()
    {
        string banner = NativeConsole.Banner;
        if (string.IsNullOrWhiteSpace(banner))
            banner = $"=== {NativeConsole.Title} ===";

        WriteLineSafe(banner);
        WriteLineSafe("输入 'help' 查看命令；Ctrl+C / 关闭窗口只会关闭此控制台，不会退出游戏。");
    }

    private static void WritePromptSafe()
    {
        ConsoleContext ctx = Volatile.Read(ref _context);
        if (ctx == null)
            return;

        SendText("p", NativeConsole.Prompt);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteLineSafe(string line)
    {
        WriteLine(line);
    }

    private static async Task DispatchLineAsync(string line)
    {
        string[] tokens;
        try
        {
            tokens = CommandParser.ParseCommand(line, true);
        }
        catch (Exception ex)
        {
            WriteLineSafe("[错误] 解析命令失败: " + ex.Message);
            return;
        }

        if (tokens.Length == 0)
            return;

        string commandName = tokens[0];
        string[] arguments = tokens.Length > 1 ? tokens[1..] : Array.Empty<string>();

        ConsoleCommand command = NativeConsole.FindCommand(commandName, out CommandSet source);
        if (command == null)
        {
            WriteLineSafe($"[错误] 未知命令: {commandName}。输入 'help' 查看可用命令。");
            return;
        }

        var context = new CommandContext(line, command.Name, arguments, source);
        await ExecuteCommandAsync(command, context).ConfigureAwait(false);
    }

    private static async Task ExecuteCommandAsync(ConsoleCommand command, CommandContext context)
    {
        try
        {
            if (command.RunOnMainThread)
                await ConsoleMainThreadDispatcher.InvokeAsync(() => command.Handler(context)).ConfigureAwait(false);
            else
                command.Handler(context);
        }
        catch (Exception ex)
        {
            WriteLineSafe("[错误] 命令执行失败: " + ex.Message);
            LogError($"命令 '{command.Name}' 执行失败: {ex}");
        }
    }

    internal static void PrintHelp(bool groupBySet = true)
    {
        WriteLineSafe("可用命令:");
        foreach (CommandSet set in NativeConsole.LoadedCommandSets)
        {
            string setDescription = string.IsNullOrWhiteSpace(set.Description) ? set.Banner : set.Description;
            if (groupBySet) WriteLineSafe(
                $"[{set.Name}]{(string.IsNullOrWhiteSpace(setDescription) ? string.Empty : " " + setDescription)}");

            foreach (ConsoleCommand command in set.Commands)
            {
                string usage = string.IsNullOrWhiteSpace(command.Usage) ? command.Name : command.Usage;
                string description = command.Description ?? string.Empty;
                List<string> descriptionLines = description.Split('\n').ToList();
                description = descriptionLines[0];
                if (descriptionLines.Count > 1)
                {
                    
                }

                if (command.Aliases.Count > 0)
                {
                    string aliasDescription = $"（别名: {string.Join(", ", command.Aliases)}）";
                    if (descriptionLines.Count > 1)
                    {
                        descriptionLines.Add(aliasDescription);
                    } else 
                    {
                        description += aliasDescription;
                    }
                }
                WriteLineSafe($"  {usage.PadRight(26)}  {description}");
                if (descriptionLines.Count > 1)
                {
                    int max = Math.Max(usage.Length, 26);
                    for (var i = 1; i < descriptionLines.Count; i++)
                    {
                        WriteLineSafe($"  {new string(' ', max)}  {descriptionLines[i]}");
                    }
                }
            }

            if (groupBySet) WriteLine();
        }
    }

    internal static void PrintCommandSets()
    {
        var map = new SortedDictionary<string, (CommandSet Set, bool Loaded)>(StringComparer.OrdinalIgnoreCase);
        foreach (var set in NativeConsole.LoadedCommandSets)
            map[set.Name] = (set, true);

        foreach (var set in NativeConsole.AvailableCommandSets)
        {
            if (!map.ContainsKey(set.Name))
                map[set.Name] = (set, false);
        }

        WriteLineSafe("指令集:");
        foreach (var pair in map)
        {
            CommandSet set = pair.Value.Set;
            string description = string.IsNullOrWhiteSpace(set.Description) ? set.Banner : set.Description;
            WriteLineSafe($"  {(pair.Value.Loaded ? "*" : " ")} {set.Name.PadRight(16)} {description}");
        }

        WriteLineSafe("  (* = 已加载；load <name> 加载，unload <name> 卸载)");
    }
}