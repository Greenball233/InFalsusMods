using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace InFalsusConsole.Native;

internal static class Win32ProcessApi
{
    private const uint CreateNewConsole = 0x00000010;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string lpReserved;
        public string lpDesktop;
        public string lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessW(
        string lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string lpCurrentDirectory,
        ref StartupInfo lpStartupInfo,
        out ProcessInformation lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    internal static IntPtr StartNewConsoleProcess(string executablePath, string arguments, out uint processId)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            throw new ArgumentException("Executable path is empty.", nameof(executablePath));

        var commandLine = new StringBuilder();
        commandLine.Append('"').Append(executablePath).Append('"');
        if (!string.IsNullOrEmpty(arguments))
            commandLine.Append(' ').Append(arguments);

        var startupInfo = new StartupInfo
        {
            cb = Marshal.SizeOf<StartupInfo>()
        };

        if (!CreateProcessW(
                executablePath,
                commandLine,
                IntPtr.Zero,
                IntPtr.Zero,
                false,
                CreateNewConsole,
                IntPtr.Zero,
                null,
                ref startupInfo,
                out ProcessInformation processInfo))
        {
            int error = Marshal.GetLastWin32Error();
            throw new Win32Exception(error, "CreateProcessW 启动控制台辅助进程失败。");
        }

        processId = processInfo.dwProcessId;
        CloseHandle(processInfo.hThread);
        return processInfo.hProcess;
    }

    internal static void CloseHandleSafe(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
            CloseHandle(handle);
    }
}
