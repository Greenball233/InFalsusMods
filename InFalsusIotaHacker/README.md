# Iota Hacker

《In Falsus》的 BepInEx 6 IL2CPP 玩家存档修改插件。

根据配置文件生成并写入玩家存档：

- 按指定的 Encounter / 回想掉落表生成 Iota 库存
- 给生成的 Iota 追加原版 Trait / 自定义 Trait
- 在回到主界面时可选地重置 Iota 库存
- 按配置向存档发放卡牌实例

本项目只负责“把已经构建好的内容写入存档”，自定义 Trait、Trait 图标、`SaveUtil`、`CardUtil`、`IotaUtil` 等基础设施由 `InFalsusCustomResourcesPatcher` 提供。

- 插件 GUID：`com.greenball233.iotahacker`
- 前置插件：`com.greenball233.customresourcespatcher`（硬依赖）

---

## 功能状态

| 功能 | 状态 | 说明 |
|---|---|---|
| 按遭遇掉落生成 Iota 库存 | ✅ 已实现 | 读取 `BaseEncounterIds` 对应的 LootIotaTable |
| 从遭遇掉落表收集 Trait | ✅ 已实现 | 读取 LootTraitTable 中 `Weight > 0` 的项 |
| 追加原版 Trait | ✅ 已实现 | 使用数字 TraitId |
| 追加自定义 Trait | ✅ 已实现 | 使用 `AdditionalCustomTraits` 字符串 Id |
| 自动组合 3 Trait 的 Iota | ✅ 已实现 | 按 Trait 类型分组并打包成三元组，不足时用 0 占位 |
| 设置 Iota 数量 / 效能 | ✅ 已实现 | `CountPerIota` / `PotencyPerIota` |
| 第一次主界面时重置 Iota 库存 | ✅ 已实现 | 由 `OverrideIotaInventoryConfig` 控制 |
| 向存档发放卡牌实例 | ✅ 已实现 | 基于已有原版基础卡，通过 `CardInfo` 配置 |
| 游戏内主动重置 Iota 库存          |  ❌ 未实现      | 未规划如何对接 UI 层                           |
| 自定义 Recipe 追加 | ❌ 不在本项目 | 属于 `InFalsusCustomResourcesPatcher` 的后续功能 |
| 自定义 Card 种类追加 | ❌ 不在本项目 | 只能基于已有基础卡发放实例 |

---

## 已实现功能

### 1. 生成 Iota 库存

相关配置：

```ini
[Traits]
BaseEncounterIds=83,84,85,105
```

流程：

1. 根据 `BaseEncounterIds` 获取目标 Encounter。
2. 从每个 Encounter 的 `LootIotaTable` 中收集 `Weight > 0` 的 Iota 基础 Id。
3. 从 `LootTraitTable` 中收集 `Weight > 0` 的 Trait。
4. 按 Trait 的激活条件分组，尽量把 Trait 打包成每 3 个一组。
5. 把 `AdditionalTraits` / `AdditionalCustomTraits` 追加到 Trait 列表，并补齐到 3 的倍数。
6. 对每个目标 Iota 与每组 Trait 做组合，生成 `IotaInstance`。
7. 调用 `SaveUtil.ReplaceAllIotas` 覆盖玩家 Iota 库存。

相关实现：

- `src/SaveModifier.cs`
  - `InitTargetIotaInventory`
  - `OverrideSave`
  - `GetTraitGroup`
- `InFalsusCustomResourcesPatcher` 中的：
  - `EncounterLootUtil`
  - `TraitIdRegistry`
  - `IotaUtil`
  - `SaveUtil`

### 2. 追加 Trait

| 配置项 | 说明 |
|---|---|
| `AdditionalTraits` | 只接受原版数字 TraitId |
| `AdditionalCustomTraits` | 自定义 Trait 的字符串 Id，对应 `InFalsusCustomResourcesPatcher/Resources/Traits` |

数字 TraitId 如果不是原版，会被拒绝并记录警告。
自定义 Trait 找不到时也会记录警告并跳过。

### 3. 覆盖 Iota 库存

```ini
[Iotas]
OverrideIotaInventoryConfig=false
CountPerIota=100
PotencyPerIota=999
```

- `OverrideIotaInventoryConfig`：每次回到主界面时是否重置 Iota 库存。
- `CountPerIota`：每种 Iota 的数量。
- `PotencyPerIota`：每种 Iota 的效能。
- 不同 Trait 组合会被视为不同种类。

应用时机：

- 资源与存档加载完成后（`AfterSaveAndAssetListener`）生成目标库存。
- 回到主界面时，如果自定义 Trait 刷新成功，会重新生成目标库存。
- 如果 `OverrideIotaInventoryConfig` 为 `true`，随后执行一次库存覆盖。

### 4. 发放卡牌

```ini
[Card]
PushCard=false
CardInfo=
```

`PushCard` 为 `true` 时，在资源与存档加载完成后按 `CardInfo` 发放卡牌；处理完成后会自动改回 `false` 并保存配置。

`CardInfo` 格式：

```text
cardBaseId,power,fortitude,rangeStart(-4~0),rangeEnd(0~4),[trait],[trait],[trait]
```

- `;` 分隔多张卡牌
- `,` 分隔参数
- Trait 可以写原版数字 TraitId，也可以写自定义 Trait 字符串 Id
- 每张卡最多 3 个 Trait，最少 0 个Trait，`[]`表示可选参数
- `rangeStart` 只能为 `-4..0`
- `rangeEnd` 只能为 `0..4`

示例：

```text
1,100,100,-1,1,17,ChromaticIsolation-Blue
```

---

## 配置

配置文件：

```text
BepInEx/config/com.greenball233.iotahacker.cfg
```

| 配置项 | 默认值 | 说明 |
|---|---|---|
| `Traits.BaseEncounterIds` | `83,84,85,105` | 取用哪些遭遇/回想的掉落特性，可为空 |
| `Traits.AdditionalTraits` | `17,52,53,54,55,56,64,65,66,67,68` | 额外追加的原版 TraitId |
| `Traits.AdditionalCustomTraits` | `ChromaticIsolation-Yellow,ChromaticIsolation-Green,ChromaticIsolation-Blue,ChromaticIsolation-Purple` | 额外追加的自定义 Trait 字符串 Id |
| `Iotas.OverrideIotaInventoryConfig` | `false` | 每次回到主界面时重置 Iota 库存 |
| `Iotas.CountPerIota` | `100` | 每种 Iota 的数量 |
| `Iotas.PotencyPerIota` | `999` | 每种 Iota 的效能 |
| `Card.PushCard` | `false` | 是否按 `CardInfo` 发放卡牌，处理后自动设回 `false` |
| `Card.CardInfo` | 空 | 要发放的卡牌定义 |

---

## 项目结构

```text
InFalsusIotaHacker/
├─ src/                              C# 源码
│  ├─ Plugin.cs                      插件入口、监听注册
│  ├─ SaveModifier.cs                存档内容生成与写入
│  ├─ Config/
│  │  └─ Configuration.cs            配置绑定
│  └─ Common/
│     └─ System/
│        └─ NullableAttribute.cs     编译辅助
├─ bin/
├─ obj/
└─ InFalsusIotaHacker.csproj
```

---

## 构建与安装

在仓库根目录构建：

```powershell
dotnet build InFalsusIotaHacker.sln
```

输出目录：

```text
<GameDir>/BepInEx/plugins/InFalsusIotaHacker/
```

需要同时安装：

```text
BepInEx/plugins/InFalsusCustomResourcesPatcher/
```

否则硬依赖会导致本插件无法加载。

---

## 注意事项

- 本项目在构建时会自动尝试将构建产物复制到游戏 `plugins` 目录，无需手动复制，但需确保游戏不再运行，否则无法覆盖文件。
- `InFalsusCustomResourcesPatcher` 必须在资源加载完成后成功刷新自定义 Trait；如果失败，本插件在回到主界面时会跳过后续存档生成。
- `AdditionalTraits` 只接受原版数字 TraitId；自定义 Trait 请使用 `AdditionalCustomTraits`。
- `OverrideIotaInventoryConfig` 会覆盖整个 Iota 库存，可能删除玩家原有的其他 Iota，请谨慎开启。
- `PushCard` 无论卡牌信息是否全部合法，处理时都会设回 `false`。
- Iota 覆盖是整表替换，不会自动合并相同 Iota 堆叠。

---

## 相关项目

- `InFalsusCustomResourcesPatcher`：自定义 Trait / Trait 图标、`SaveUtil` 等共享基础设施（本项目的硬依赖）
- `InFalsusKuukakuPhase4Patch`：独立的 Kuukaku 第四阶段血量特判补丁
