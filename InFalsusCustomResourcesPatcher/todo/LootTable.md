# LootTable 追加调查

本文包含三张表：

- `LootIotaTable`
- `LootTraitTable`
- `LootFirstClearTable`

## 结论

**三张表都可以在运行时追加，不需要修改 asset bundle。**

但必须注意：它们不是三套独立下标，而是**用同一个 `EncounterDetail.LootTableIndex` 同时索引**。

从现有观察看，原版数据中 `LootTableIndex` 基本等于 `EncounterId` 本身。因此：

- 新 Encounter 追加到下标 `N`
- 三张 LootTable 都追加/补齐到下标 `N`
- `EncounterDetail.LootTableIndex = N`

**Encounter 增删和 LootTable 增删应该一起做，使用同一个下标。**

> 实现状态（2026-12）：三张表已随自定义 Encounter 同步追加，
> 使用相同下标，见 `src/Data/Encounters/EncounterIdRegistry.cs`。
> 自定义遭遇的 JSON 可以省略 `LootTable`，此时复制模板遭遇的三张表；
> 显式指定则覆盖模板。独立追加 LootTable（不跟随 Encounter）仍未实现。

---

## 三张表的平行关系

`GameData` 中的字段：

```csharp
private LootIotaTable[]       lootIotaTables;       // 0x48
private LootTraitTable[]      lootTraitTables;      // 0x50
private LootFirstClearTable[] lootFirstClearTables; // 0x58
```

Interop 中都是可写的 `Il2CppReferenceArray<T>`。

`ResultsScene.Start` 中的实际调用：

```csharp
lootIotaTable       = GameData._SmA(encounter.LootTableIndex);
lootTraitTable      = GameData._tmA(encounter.LootTableIndex);
lootFirstClearTable = GameData._TmA(encounter.LootTableIndex);
```

`EncounterLootContainer._nd` 显示掉落预览时，也使用同一个 `LootTableIndex` 调用 `_SmA` / `_tmA`。

因此不能只扩展其中一张表，否则三张表会错位。

---

## LootIotaTable

```csharp
public struct LootIotaTable
{
    public int TotalWeight;                 // 0x0
    public LootIotaTableRow[] Rows;         // 0x8
}

public struct LootIotaTableRow
{
    public int Weight;                      // 0x0
    public IotaId IotaId;                   // 0x4
    public int MinPotency;                  // 0x8
    public int MaxPotency;                  // 0xC
    public int TraitRolls;                  // 0x10
    public int TraitTableIndex;             // 0x14
}
```

用途：

- 每次掉落按 `Weight` 在“尚未掉过的行”里抽。
- `TotalWeight` 建议等于所有 `Weight` 之和。
- `IotaId` 必须能在 `RecipeSpecificationDetails.sparseIotas` 里找到。
- `MinPotency` / `MaxPotency` 是效能范围。
- `TraitRolls` 是该 iota 额外带几条 trait，通常 0..3。
- `TraitTableIndex` 在本次反编译的结算路径里没有看到直接使用；插件自己的 `EncounterLootUtil.GetTraitTable(row)` 会用它。为了兼容，建议填新表下标 `N` 或一个有效的 `lootTraitTables` 下标。

### 行数上限：64（仅 LootIotaTable）

`LootDropState` 中每张掉落表的状态是 `IotaDropTableState`，内部只有一个 `ulong` 位图。抽表逻辑使用：

```c
1LL << (rowIndex & 0x3F)
```

行号超过 64 会按 64 取模，状态会错乱。

**只有 `LootIotaTable` 受这个 64 行限制。**  
`LootTraitTable` 和 `LootFirstClearTable` 不经过这个位图，因此没有同样的硬上限。

**自定义 `LootIotaTable` 建议控制在 64 行以内。**

---

## LootTraitTable

```csharp
public struct LootTraitTable
{
    public LootTraitTableRow[] Rows;        // 0x0
    public int TotalWeight;                 // 0x8
}

public struct LootTraitTableRow
{
    public int Weight;                      // 0x0
    public TraitId TraitId;                 // 0x4
}
```

用途：

- `ResultsScene` 对每个 iota 行抽 trait 时，使用 `lootTraitTables[encounter.LootTableIndex]`。
- `TotalWeight` **必须正确**：抽 trait 时先按 `TotalWeight` 随机，再遍历行扣减 `Weight`。
- `TraitId` 必须有效；`TraitId.IsInvalid` 的行会被 UI 过滤。

### 行数限制

**没有 `LootIotaTable` 那种 64 行位图限制。**

trait 抽取路径使用：

- 按 `TotalWeight` 随机
- 遍历 `Rows` 扣减 `Weight`
- 选中的行索引用 `HashSet<int>` / `List<int>` 记录
- 每个 iota 行最多选出 3 个 trait

所以：

- 行数本身没有 64 上限
- 真正受限的是 `TotalWeight` 的 `int` 范围，以及每个 iota 行最多带 3 个 trait
- 实际可用行数仍受 UI 布局和内存影响，建议不要过度膨胀

---

## LootFirstClearTable

```csharp
public struct LootFirstClearTable
{
    public LootFirstClearTableRow[] Rows;   // 0x0
}

public struct LootFirstClearTableRow
{
    public int Count;                       // 0x0
    public IotaId IotaId;                   // 0x4
    public int Potency;                     // 0x8
    public TraitId TraitId1;                // 0xC
    public TraitId TraitId2;                // 0xE
    public TraitId TraitId3;                // 0x10
}
```

用途：

- 首次通关时追加固定掉落。
- 不需要 `Weight` / `TotalWeight`。

### 行数限制

**没有 `LootIotaTable` 那种 64 行位图限制。**

首次通关路径会直接遍历 `Rows`，每条 `LootFirstClearTableRow` 都按 `Count` / `IotaId` / `Potency` / `TraitId1..3` 发放，不经过 `IotaDropTableState`。

所以：

- 行数没有 64 上限
- 实际可用行数主要受 UI 布局、内存和“一次发放太多物品”的体验限制
- 仍建议保持 `Rows` 非 null

---

## 空引用风险（必须处理）

`ResultsScene` 和 `EncounterLootContainer` 都会直接访问 `Rows`，没有判空。

默认构造的 `LootIotaTable` / `LootTraitTable` / `LootFirstClearTable` 的 `Rows` 是 `null`，会导致空引用。

新追加的三张表必须至少给：

```csharp
Rows = new LootIotaTableRow[0];
// 或
Rows = Array.Empty<LootIotaTableRow>();
```

**即使是空的，也不能是 null。**

---

## LootDropState / 存档

`LootDropState` 按 `LootTableIndex` 保存每张掉落表的位图状态：

```csharp
LootDropState.Get(int lootTableIndex)
LootDropState.Set(int lootTableIndex, IotaDropTableState state)
```

`Get` 会在下标超过当前列表时自动扩容，补默认状态；`Set` 写回。

因此：

- 新表使用新下标是安全的。
- 不需要迁移旧存档。
- 如果复用已有下标，新表和旧遭遇会共享同一份掉落状态，可能不符合预期。
- **建议新遭遇使用新下标。**

---

## UI 显示

`EncounterLootContainer._nd` 会：

- 用 `_SmA(LootTableIndex)` 取 iota 表
- 遍历 `LootIotaTable.Rows`
- 用 `RecipeSpecificationDetails._FqA(IotaId)` 取 iota 详情
- 用 `_tmA(LootTableIndex)` 取 trait 表
- 遍历 `LootTraitTable.Rows`，显示有效 `TraitId`

所以：

- `IotaId` 必须有效
- `TraitId` 必须有效
- `Rows` 不能为 null
- `TotalWeight` 建议正确

---

## 推荐追加方案

```csharp
int newIndex = max(
    gameData.lootIotaTables.Length,
    gameData.lootTraitTables.Length,
    gameData.lootFirstClearTables.Length,
    encounterDetails.Length
);

// 1. 三个数组都扩容到 newIndex + 1，复制旧项
// 2. 新 LootIotaTable:
//    - TotalWeight = sum(weights)
//    - Rows = 非 null，建议 <= 64 行
// 3. 新 LootTraitTable:
//    - Rows = 非 null
//    - TotalWeight = sum(weights)
// 4. 新 LootFirstClearTable:
//    - Rows = 非 null（可以是空数组）
// 5. 赋值回 GameData
// 6. 新 Encounter 使用同一个 newIndex:
//    encounter.LootTableIndex = newIndex;
```

### 关于长度不一致

正常原版数据中三张 LootTable 数组和 `encounterDetails` 应该是对齐的。  
如果运行时发现长度不一致，建议以最大长度为基准：

- Encounter 数组不足时，用 `Id = 0` 的默认项补齐（`_PAb` 会过滤掉 `Id <= 0`）
- LootTable 数组不足时，用空表补齐（`Rows = Array.Empty<...>()`）
- 然后再在 `newIndex` 写入新内容

不要直接把新遭遇放在一个 LootTable 数组长度之外的下标。

---

## 与 Encounter 的联动

由于 `LootTableIndex` 在现有数据中基本等于 `EncounterId`：

- 删除/移动 Encounter 会破坏 LootTable 下标。
- 只追加，不插入、不删除中间项。
- 新 Encounter 和 LootTable 一起追加。
- `LootDropState` 也按这个下标保存，移动下标会导致旧存档状态错位。

建议维护一个统一的“自定义内容下标分配器”，确保：

```text
EncounterId == LootTableIndex == LootDropStateKey
```

---

## 风险与限制

1. **三张表必须同下标**
   - 只扩展 `lootIotaTables` 不够。

2. **Rows 不能为 null**
   - 三张表都一样。

3. **只有 LootIotaTable 行数建议 <= 64**
   - `IotaDropTableState` 的 `ulong` 位图限制。
   - `LootTraitTable` / `LootFirstClearTable` 没有这个硬上限。

4. **TotalWeight 必须正确**
   - `LootTraitTable` 的抽取直接依赖它。
   - `LootIotaTable` 的 `TotalWeight` 建议也保持为权重和。

5. **IotaId / TraitId 必须有效**
   - 新 iota 种类需要扩展 `sparseIotas`，属于另一项工作。
   - 新 Trait 可以复用现有自定义 Trait 系统。

6. **不要复用旧下标**
   - 会共享 `LootDropState`，且可能覆盖原版数据。

7. **首次通关表也要补**
   - 即使没有首次通关奖励，也要给空 `Rows`，不能 null。

8. **UI 刷新**
   - 修改后如果界面已经打开，需要重新打开或刷新界面。

---

## 待运行时验证

1. 原版 `LootTableIndex` 是否真的全部等于 `EncounterId`。
2. `LootIotaTable.TotalWeight` 是否只用于 UI 百分比，还是也参与抽取。
3. `TraitTableIndex` 在游戏其他路径中是否有实际作用。
4. `LootFirstClearTable` 的首次通关判定条件。
5. 新下标写入 `LootDropState` 后，旧存档读取和保存是否正常。
6. 空 `Rows` 是否在所有 UI 路径下都安全（当前反编译显示需要非 null，但建议实测）。
