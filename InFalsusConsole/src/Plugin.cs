using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using InFalsusConsole.Compability;
using InFalsusConsole.Input;
using UnityEngine.InputSystem;

namespace InFalsusConsole;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("com.greenball233.infalsus.lagrangescore", BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BasePlugin
{
    public const string PluginGuid = "com.greenball233.console";
    public const string PluginName = "InFalsus Console";
    public const string PluginVersion = "0.2.0";

    public static Plugin Instance { get; private set; }

    public static ManualLogSource Logger { get; private set; }

    private ConfigEntry<bool> _openSampleOnStartup;
    private ConfigEntry<int> _openConsoleKey;

    public override void Load()
    {
        Instance = this;
        Logger = Log;
        NativeConsoleRuntime.Initialize(Log);
        ConsoleMainThreadDispatcher.Attach(AddComponent<ConsoleMainThreadDispatcher>());
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;

        _openSampleOnStartup = Config.Bind(
            "General",
            "OpenSampleConsoleOnStartup",
            false,
            "启动时打开示例控制台，用于验证原生控制台与命令分发。其他模组可通过 NativeConsole 静态方法使用。");
        _openConsoleKey = Config.Bind(
            "General",
            "OpenConsoleKey",
            (int)Key.Numpad5,
            "主动打开控制台的命令"
        );

        if (_openSampleOnStartup.Value)
            ShowSampleConsole();

        InputHarmony.Install();
        HotkeyListener.Register((Key)_openConsoleKey.Value, () =>
        {
            NativeConsole.Show("终端");
        });
        InFalsusSubtractiveScore.Init();

        Log.LogInfo("InFalsus Console 已加载。");
    }

    private static void OnProcessExit(object sender, EventArgs e)
    {
        NativeConsoleRuntime.Shutdown();
    }

    private void ShowSampleConsole()
    {
        try
        {
            var commands = new CommandSet("sample", "InFalsus Console 示例命令集")
                .Add(
                    "echo",
                    ctx => ctx.WriteLine(string.Join(" ", ctx.Arguments)),
                    "回显参数，支持引号与反斜杠转义",
                    "echo <text...>")
                .Add(
                    "time",
                    ctx => ctx.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")),
                    "显示当前本地时间",
                    "time")
                .Add(
                    "version",
                    ctx => ctx.WriteLine($"{PluginName} v{PluginVersion}"),
                    "显示模组版本",
                    "version");

            NativeConsole.Show("InFalsus Console Sample", commands);
        }
        catch (Exception ex)
        {
            Log.LogError("打开示例控制台失败: " + ex);
        }
    }
}