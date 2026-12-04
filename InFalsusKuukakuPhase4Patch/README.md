# InFalsus Kuukaku Phase 4 Patch

《In Falsus》的 BepInEx 6 IL2CPP 剧情战斗补丁。

用于跳过故事模式 Kuukaku 遭遇在第四阶段结束时把玩家 HP 直接置 0 的特判，避免玩家被脚本强制击杀。

- 插件 GUID：`com.greenball233.kuukakupatch`

---

## 功能状态

| 功能 | 状态 | 说明 |
|---|---|---|
| 拦截 Kuukaku 第四阶段血量归零特判 | ✅ 已实现 | Harmony Prefix 跳过目标阶段的 `_kYA` |
| 配置开关 | ✅ 已实现 | `Story.DisableKuukakuPhase4Death` |
| 配置关闭时恢复原版行为 | ✅ 已实现 | Prefix 返回 `true`，继续执行原逻辑 |
| 游戏程序集延迟加载时重试安装 | ✅ 已实现 | 通过 `AppDomain.AssemblyLoad` 等待 `_E._Qe` |

---

## 已实现功能

### 1. 第四阶段血量特判拦截

原版逻辑大致是：

```csharp
if (phase != 4) return;

_Uh uh = _VD._UEA;
if (uh == null || uh._LCb._ZZA <= 0) return;

uh._LCb._ZZA = 0; // 玩家 HP 直接置 0
// 之后给左右 PlayerContainer 播一套 KO 表现
```

补丁给 `_E._Qe._kYA(int phase, GameScene, _VD)` 安装 Harmony Prefix：

- 配置开启且 `phase == 4`：返回 `false`，跳过原方法。
- 配置关闭或 `phase != 4`：返回 `true`，继续执行原逻辑。
- 发生异常时记录日志并放行原逻辑。

相关实现：

- `src/KuukakuPhase4Patch.cs`
- `src/Plugin.cs`

### 2. 延迟安装

游戏类型 `_E._Qe` 可能尚未加载完成，因此：

1. 先尝试通过 `ifapp.Game.Scenes.CoreScene` 所在程序集查找 `_E._Qe`。
2. 找不到时扫描当前已加载程序集。
3. 仍未安装成功时注册 `AppDomain.AssemblyLoad`，在后续程序集加载时重试。

### 3. 配置

配置文件：

```text
BepInEx/config/com.greenball233.kuukakupatch.cfg
```

| 配置项 | 默认值 | 说明 |
|---|---|---|
| `Story.DisableKuukakuPhase4Death` | `true` | 开启后跳过 Kuukaku 第四阶段把玩家 HP 置 0 的特判 |

设为 `false` 即恢复游戏原始行为。

---

## 项目结构

```text
InFalsusKuukakuPhase4Patch/
├─ src/                              C# 源码
│  ├─ Plugin.cs                      插件入口、Harmony 初始化
│  ├─ KuukakuPhase4Patch.cs          Harmony 补丁与延迟安装
│  ├─ Config/
│  │  └─ Configuration.cs            配置绑定
│  └─ Common/
│     └─ System/
│        └─ NullableAttribute.cs     编译辅助
├─ bin/
├─ obj/
└─ InFalsusKuukakuPhase4Patch.csproj
```

---

## 构建与安装

在仓库根目录构建：

```powershell
dotnet build InFalsusIotaHacker.sln
```

本项目不依赖 `InFalsusCustomResourcesPatcher` 或 `InFalsusIotaHacker`，可以单独安装。

---

## 注意事项

- 本项目在构建时会自动尝试将构建产物复制到游戏 `plugins` 目录，无需手动复制，但需确保游戏不再运行，否则无法覆盖文件。
- 默认开启；如果希望保留原版剧情杀行为，请把配置改为 `false`。
- 如果其他插件也修改了同一个 `_kYA` 方法，补丁结果取决于加载顺序和其他补丁的行为。

---

## 相关项目

- `InFalsusCustomResourcesPatcher`：自定义 Trait / Trait 图标与共享工具
- `InFalsusIotaHacker`：根据配置修改玩家存档
