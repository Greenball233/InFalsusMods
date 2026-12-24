# AGENTS.md

## 逆向 / 类型信息来源约定

**不要使用 `Dump5/dump.cs`。**  
需要查看游戏类型、字段、方法签名时，使用 `ilspycmd` 对 `BepInEx/interop` 下的 DLL 做**定向**反编译。

### 推荐做法

```powershell
# $(GameDir)的值根据ProjectSettings.props展开

# 查看单个类型
ilspycmd -t ifapp.Game.Data.EncounterDetails "$(GameDir)\BepInEx\interop\Game.Data.dll"

# 列出类型
ilspycmd -l c,s,e "$(GameDir)\BepInEx\interop\Game.Data.dll"
```

- 优先使用 `BepInEx/interop/*.dll`，不要用 `Dump/DummyDll`：
  - interop DLL 保留了正确的 `[FieldOffset]` 和 IL2CPP 字段布局。
  - DummyDll 的字段偏移是托管布局，不可信。
- 不要整包反编译后读入大段输出；按类型/成员定向查询，减少上下文占用。
- 需要方法逻辑、RVA、调用关系时，对 `GameAssembly.dll` 用 IDA 做定向反编译。
- 不要把 `dump.cs` 当作类型结构或字段偏移的依据；如需定位原生地址，使用 IDA / `script.json` 等非 `dump.cs` 的方式。

## 构建与 Hook 约定

1. **不要自行执行 `dotnet build`，也不要提示开发者执行构建。**
   - 项目 Debug 构建会自动把输出复制到游戏 `BepInEx/plugins`，可能覆盖开发者临时移除或替换的模组 DLL。

2. **尽量使用 Harmony；Native Detour 要谨慎，尤其是常用 hook 位点。**
   - 优先选择可与其他模组兼容的 Harmony 补丁。
   - 仅在签名不适合 Harmony（如 `ref`/`out` 值类型、结构体返回等）、性能敏感或确有必要时使用 Native Detour。
   - 针对常用 hook 位点（场景切换、选曲、过场动画、结算、成绩读写、UI 高频刷新等）使用 Native Detour 前要评估与其他模组的冲突风险。
