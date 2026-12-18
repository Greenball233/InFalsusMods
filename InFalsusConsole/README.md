# InFalsusConsole

为 BepInEx 6 IL2CPP 插件提供进程内唯一的 Win32 原生控制台窗口（静态入口），支持运行时分发、加载和卸载指令集。

- 插件 GUID：`com.greenball233.console`
- `NativeConsole` 为静态类：通过 `NativeConsole.Show(...)` 打开窗口，通过 `NativeConsole.LoadCommandSet(...)` / `UnloadCommandSet(...)` 等静态方法传入和管理指令集。
- 命令解析使用 `CommandParser.ParseCommand(command, removeEmpty)`，支持引号与 `\"` / `\\` 转义。
- 命令默认投递到 Unity 主线程同步执行，可直接操作游戏对象；也可指定 `runOnMainThread: false` 在输入线程执行。
- `Ctrl+C` / `Ctrl+Break` 只关闭控制台窗口，游戏继续运行。
- 关闭按钮（X / Alt+F4）通过移除 `SC_CLOSE` 系统菜单项禁用，避免误关导致游戏被 `CTRL_CLOSE_EVENT` 终止。
- **Windows 11 终端兼容**：打开控制台前会检测 `HKCU\Console\%%Startup` 委派设置，必要时在 `AllocConsole` 期间临时切到经典 conhost 并在创建后立即恢复；随后校验窗口类必须为 `ConsoleWindowClass`。若仍被委派给 Windows Terminal 等伪控制台宿主，会中止打开而不是留下不安全的控制台。

## 通用基础指令集

`BasicCommandSet`（name = `base`）会自动加载且不可卸载：

| 命令 | 说明 |
|---|---|
| `help` / `?` | 列出当前已加载指令集中的全部命令 |
| `sets` | 列出所有已注册/可用指令集，`*` 表示已加载 |
| `load <name...>` | 加载指令集；若与已加载指令集存在同名指令或别名则报错并拒绝加载 |
| `unload <name...>` | 卸载指令集（`base` 不可卸载） |
| `clear` / `cls` | 清空控制台 |
| `exit` / `quit` | 仅关闭控制台，不退出游戏 |

被加载的指令集，其 `Prompt` 会更新当前提示符；卸载后回退到上一个已加载指令集的提示符。

同名指令规则：

- 同一个 `CommandSet` 内命令名/别名重复，`Add(...)` 直接抛 `ArgumentException`。
- 不同指令集之间命令名/别名重复，`LoadCommandSet` / `Show` 抛 `InvalidOperationException`，控制台内 `load` 输出 `[错误]` 并拒绝加载，不会覆盖已有命令。
- `base` 基础指令集的命令名与别名（`help`/`?`/`sets`/`load`/`unload`/`clear`/`cls`/`exit`/`quit`）同样视为占用，不能在其他指令集中重复定义。

## 使用示例

其他模组在 `.csproj` 中引用本项目（`Private="false"`），并在插件类上加：

```csharp
[BepInDependency("com.greenball233.console")]
```

创建并打开控制台：

```csharp
using InFalsusConsole;

var commands = new CommandSet("my-mod", "My Mod Console")
{
    Description = "我的模组命令集"
}
.Add(
    "echo",
    ctx => ctx.WriteLine(string.Join(" | ", ctx.Arguments)),
    "回显参数",
    "echo <text...>")
.Add(
    "hp",
    ctx =>
    {
        if (ctx.Arguments.Length == 0 || !int.TryParse(ctx.Arguments[0], out int value))
        {
            ctx.WriteLine("用法: hp <value>");
            return;
        }
        // 默认在主线程执行，可直接访问游戏对象
        ctx.WriteLine($"HP -> {value}");
    },
    "设置 HP",
    "hp <value>",
    true,
    "set-hp");

// 方式 1：打开并立即加载此指令集
NativeConsole.Show("My Mod Console", commands);

// 方式 2：先注册，之后在控制台里用 `load my-mod` 加载 / `unload my-mod` 卸载
NativeConsole.RegisterCommandSet(commands);
```

也可以直接加载/卸载：

```csharp
NativeConsole.LoadCommandSet(commands);      // 登记并立即加载
NativeConsole.LoadCommandSet("my-mod");      // 加载已登记的指令集
NativeConsole.UnloadCommandSet("my-mod");    // 卸载；后续还可用 load 重新加载
```

通过构造器直接传命令列表：

```csharp
NativeConsole.Show(
    "Other Console",
    new[]
    {
        new ConsoleCommand("ping", ctx => ctx.WriteLine("pong"), "测试", "ping")
    },
    banner: "Other Console",
    prompt: "other> ");
```

常用静态成员：

```csharp
NativeConsole.Show("Title", "Banner");   // 打开 / 聚焦当前窗口
NativeConsole.WriteLine("hello");        // 向控制台输出（未打开时静默丢弃）
NativeConsole.Close();                   // 仅关闭控制台，不退出游戏
NativeConsole.IsOpen;                    // 控制台窗口是否已打开
NativeConsole.PrintHelp();               // 手动打印帮助
NativeConsole.PrintCommandSets();        // 手动打印指令集列表
```

## 配置

`BepInEx/config/com.greenball233.console.cfg`：

| 配置项 | 默认 | 说明 |
|---|---|---|
| `General.OpenSampleConsoleOnStartup` | `false` | 启动时打开示例控制台（`echo` / `time` / `version`），用于验证 |
