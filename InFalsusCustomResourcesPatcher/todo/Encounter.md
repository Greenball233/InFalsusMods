# Encounter 追加调查

## 结论

**可以在运行时追加新的 Encounter，不需要修改 Addressables / asset bundle。**

核心原因：`EncounterId` 本质上就是 `EncounterDetails.encounterDetails` 数组的**下标**。只要在数组末尾追加一项，并让 `EncounterDetail.Id` 等于新下标，同时同步扩展 `encounterIds`，再调用一次 `EncounterDetails.OnAfterDeserialize()` 重建缓存，游戏就能识别这个新遭遇。

但“能识别”不等于“能正常显示和战斗”。还需要补齐：

- `DynamicStringMapping` 的遭遇名 / 对手名
- 合法的卡牌、角色、姿势、掉落表
- 进入遭遇选择列表所需的 `EncounterScenarioType`
- 需要章节/剧情解锁时，还要处理 `RewardData` / `StoryDetails`

---

## 核心结构

### EncounterDetails

`Game.Data.EncounterDetails`：

```csharp
public class EncounterDetails : ScriptableObject
{
    public string CommitId;                     // 0x18
    private EncounterDetail[] encounterDetails; // 0x20
    private string[] encounterIds;              // 0x28
    private EncounterDetail[] _PAb;             // 0x30
}
```

Interop 中这些字段都是可读写属性，`OnAfterDeserialize()` 和 `_yLA()` 也可以直接调用。

### EncounterDetail

大小 **0x198 / 408 字节**，Explicit Layout：

| 偏移 | 字段 | 说明 |
|---|---|---|
| 0x00 | `EncounterId Id` | 数组下标 + 身份 |
| 0x04 | `_Kh Type` | `connect = 0`（对手是其他角色）/ `reflect = 1`（对手是玩家角色的镜像），影响战斗和 UI 表现 |
| 0x08 | `ChronologicalIndex` | 编年 / 显示序号 |
| 0x0C | `FarChance` | 战斗参数 |
| 0x10 | `MissChance` | 战斗参数 |
| 0x14 | `LootTableIndex` | 三张 LootTable 的共同下标 |
| 0x18 | `BaseRolls` | 掉落次数 |
| 0x1C | `PlayerCharacter` | 玩家角色，`CharacterIdentifier`(byte) |
| 0x20 | `PlayerPose` | 玩家姿势 |
| 0x24 | `PlayerOutfit` | 玩家服装 |
| 0x28 | `PlayerExpression` | 玩家表情 |
| 0x2C | `PlayerBind` | 玩家 Bind 颜色 |
| 0x30 | `OpponentCharacter` | 敌方角色 |
| 0x34 | `OpponentPose` | 敌方姿势 |
| 0x38 | `OpponentOutfit` | 敌方服装 |
| 0x3C | `OpponentExpression` | 敌方表情 |
| 0x40 | `OpponentBind` | 敌方 Bind 颜色 |
| 0x48 | `Card0` | 敌方卡 0，`CardInstance` 64 字节 |
| 0x88 | `Card1` | 敌方卡 1 |
| 0xC8 | `Card2` | 敌方卡 2 |
| 0x108 | `Card3` | 敌方卡 3 |
| 0x148 | `Card4` | 敌方卡 4 |
| 0x188 | `UnlockScenarioId` | 解锁提示用的 `StoryIdentifier` |
| 0x18C | `DifficultyRating` | 难度 |
| 0x190 | `EncounterScenarioType` | 0/1，**1 才会进入遭遇选择列表** |

> `Type` 的语义已用原版 `EncounterDetails.asset` 验证：
> `Type = 1` 的 32 个遭遇全部满足 `PlayerCharacter == OpponentCharacter`（镜像 / reflect）；
> `Type = 0` 的遭遇大多使用不同角色（connect）。
> `EncounterContainer._En` 也按 `Type` 选择显示玩家图标还是对手图标。
> 插件对 `Type = reflect` 会强制镜像 Player / Opponent 的 Character / Pose / Outfit / Expression / Bind。
>
> `ChronologicalIndex` 已确认是 Freeplay 回想列表的排序键：
> `EncounterSelectLayer._vd` 用 `Comparison<EncounterDetail>` 调用 `List.Sort`，
> 比较函数 `<>c::_Zd` 读取的是 `EncounterDetail + 8`；原版 31 个可选条目正好是 0..30。
>
> `FarChance` / `MissChance`：原版 106 个遭遇全部为 0；
> 只确认它们会随 `EncounterInstance` 序列化（+36 / +40），
> 没有找到除序列化/属性访问外的实际读取路径。
> 因此自定义遭遇的 JSON 不暴露这两个字段，构造时固定写 0。

### EncounterId

```csharp
public struct EncounterId
{
    public int Value;
}
```

`EncounterId.IsValid()` 只判断 `Value > 0`。

`EncounterDetails` 中的实际逻辑：

- `_YLA(id)`：
  - `id > 0`
  - `id < encounterDetails.Length`
  - `encounterDetails[id].Id > 0`
- `_ZLA(id)` / `_amA(id)`：直接取 `encounterDetails[id]`
- `_AmA(id)`：直接取 `encounterIds[id]`
- `_bmA(string, out id)`：在 `encounterIds` 里 `Array.IndexOf`，结果强转 `ushort`

所以：

- **Id 必须等于数组下标**
- 不能只加 `Id` 不加数组项
- `encounterIds` 必须和 `encounterDetails` 等长
- 字符串 ID 查找上限是 `65535`（实际使用中很难达到，可以暂时忽略）

---

## 运行时索引与缓存

`EncounterDetails._PAb` 是一个过滤后的数组，只包含 `Id > 0` 的遭遇。

`_zLA()` 返回 `_PAb` 的 `ReadOnlySpan<EncounterDetail>`。  
`_PAb` 只在以下路径中重建：

```csharp
EncounterDetails.OnAfterDeserialize()
  -> EncounterDetails._yLA()
```

`OnAfterDeserialize` 是 Unity 反序列化时自动调用的；**运行时修改数组后必须手动再调用一次**，否则 UI 和 `_BOA` 仍然使用旧缓存。

---

## 遭遇选择与可用性

### EncounterSelectLayer._vd

遭遇选择界面会：

1. 调用 `EncounterDetails._zLA()` 取 `_PAb`。
2. 对每个章节调用 `_NH._BOA(chapterIndex)` 得到该章节可用的 `EncounterId` 列表。
3. 只为列表里的遭遇创建 `EncounterContainer`。

### _NH._BOA 的可用性规则

`_NH._BOA(List<EncounterId>, chapterIndex)` 的关键逻辑：

- 只处理 `EncounterScenarioType == 1` 的遭遇。
- 如果该遭遇在 `RewardData` 中有 `EncounterId -> StoryIdentifier` 映射：
  - 需要 `StoryDetails._ppA(storyId, save) & 4 != 0`（通常表示剧情可进入/已解锁）
  - 且 `StoryIdentifier` 对应章节等于当前章节，或 `chapterIndex < 0` 时不过滤章节
- 如果**没有** `RewardData` 映射：
  - 只在 `chapterIndex <= 0` 时加入列表
  - 也就是通常只会出现在第一组 / Freeplay 组

结论：

| 情况 | 结果 |
|---|---|
| `EncounterScenarioType == 0` | 不会进入遭遇选择列表（通常是剧情脚本专用） |
| `EncounterScenarioType == 1`，无 `RewardData` 映射 | 进入 chapter 0 / Freeplay 组 |
| `EncounterScenarioType == 1`，有 `RewardData` 映射 | 进入对应剧情章节，但要求剧情状态通过检查 |
| 映射的剧情未解锁 | 不会显示 |

第一版自定义遭遇建议先使用“无映射”的方式，只保证它在 chapter 0 / Freeplay 组出现，风险最低。

### 章节分组与“新增章节”可行性（IDA 验证）

Freeplay 的遭遇列表按章节分组，但章节不是数据驱动的，而是硬编码在 `_l._YH` 里：

- `EncounterSelectLayer._vd` 从某个静态计数（当前为 5）循环 `chapterIndex = 0..4`，对每个章节调用 `_NH._BOA(list, chapterIndex)`，再为返回非空的章节创建 `EncounterChapterDividerContainer`。
- `_NH._BOA` 对无 `RewardData` 映射的遭遇只接受 `chapterIndex <= 0`；有映射时用 `_YH._ipA(storyId) == chapterIndex` 判断章节。
- `_YH._ipA` 通过 10 个静态 `StoryIdentifier` 常量做范围比较，显式返回 `0/1/2/3/4`；没有“动态章节数”或可扩展的章节表。
- `_YH._jpA` 也只处理 `0..4`，分别对应本地化文本 Id `504..508`；`_YH._IpA` 同样只处理 `0..4`，未知值回退到 chapter 1。
- `EncounterChapterDividerContainer._md(chapterIndex)` 直接调用 `_YH._IpA(chapterIndex)` 生成章节标题。

结论：

| 目标 | 可行性 |
|---|---|
| 自定义遭遇出现在 Freeplay chapter 0 组 | ✅ 已实现（`EncounterScenarioType = 1`、无 `RewardData` 映射） |
| 把自定义遭遇放进现有 chapter 1..4 | 需要 `RewardData` 映射到一个现有 `StoryIdentifier`，且剧情状态通过检查 |
| 新增 chapter 5 或更多章节分组 | ❌ 仅靠运行时托管注入不可行；`_YH._ipA` / `_YH._jpA` / `_YH._IpA` 和章节计数都写死在原生代码里，需要改 `GameAssembly.dll` 或替换 UI 构建逻辑 |

所以当前实现只做 Freeplay chapter 0 组，不尝试新增章节。

> 实现状态（2026-12）：Freeplay 追加、名称映射、Id 持久化、三张 LootTable 同步追加已实现，见
> `src/Data/Encounters/EncounterIdRegistry.cs` 与 `src/Data/Encounters/CustomEncounterUtil.cs`。

---

## 进入战斗

`GameScene.Start` / `_qk` 会通过：

```csharp
EncounterDetail* detail = EncounterDetails._amA(encounterId);
```

取得完整 408 字节结构，然后传给战斗初始化。战斗对象会把整个 `EncounterDetail` 拷贝进去，并读取：

- `Type`
- `PlayerCharacter` / `OpponentCharacter`
- `PlayerPose` / `OpponentPose`
- `LootTableIndex`
- `DifficultyRating`
- `Card0..Card4`

因此卡牌、角色、姿势等字段必须是合法值。

---

## 名称映射

`DynamicStringMapping` 中有两个和遭遇相关的映射：

```csharp
encounterIdTypeMapping            // 遭遇名，DynamicStringTypeFlags.EncounterName (64)
encounterOpponentNameTypeMapping  // 对手名，DynamicStringTypeFlags.EncounterOpponentName (16384)
```

`EncounterContainer` 和 `StartingOverlay` 会通过 `Strings.GetDynamic<EncounterId>` 查这两个映射。

不加映射会显示 `Missing String Mapping` 或空文本。

项目里已有：

```csharp
DynamicStringMappingHelper.AddOrSet<T>(map, id, idStr, text)
```

它本身是泛型的，可以直接用于 `EncounterId`。

---

## 推荐追加方案

1. 在 `AssetLoadListener` / `AfterSaveAndAssetListener` 之后执行注入。
2. 记录原版 `encounterDetails.Length` 作为边界。
3. 对每个自定义遭遇：
   - 从配置指定的模板遭遇复制一份 `EncounterDetail`。
   - 设置 `Id = 新下标`。
   - 设置 `EncounterScenarioType = 1`。
   - 设置 `ChronologicalIndex`、`DifficultyRating`、`LootTableIndex` 等。
   - 替换 `Card0..Card4`（可 clone 模板，也可用 `CardUtil.Make`）。
   - 角色 / 姿势 / 服装 / 表情 / Bind 在 JSON 中省略时从模板复制；显式填写 Player / Opponent 时五个字段必须完整。
   - `UnlockScenarioId` 默认置 0，避免误解锁提示；需要时再设置。
4. 扩展数组：

```csharp
var oldDetails = enc.encounterDetails;
var newDetails = new EncounterDetail[oldDetails.Length + count];
// 复制旧项 + 写入新项
enc.encounterDetails = newDetails;

var oldIds = enc.encounterIds;
var newIds = new Il2CppStringArray(oldIds.Length + count);
// 复制旧字符串 + 写入新字符串 ID
enc.encounterIds = newIds;
```

5. 必须调用：

```csharp
enc.OnAfterDeserialize(); // 内部会调用 _yLA() 重建 _PAb
```

6. 写名称：

```csharp
var id = new EncounterId(newId);
ResourcesUtil.DynamicStringMapping.encounterIdTypeMapping
    .AddOrSet(id, "custom-enc-xxx", nameText);

ResourcesUtil.DynamicStringMapping.encounterOpponentNameTypeMapping
    .AddOrSet(id, "custom-enc-xxx", opponentNameText);
```

7. 需要章节/剧情时，再扩展 `RewardData.RewardInfo` 并调用 `OnAfterDeserialize()`。
8. 每次进入游戏 / AssetLoad 都重新注入，避免 asset 重载后丢失。

---

## 风险与限制

1. **只能追加，不能中间插入**
   - `EncounterId` 是下标，中间插入会移动原版 ID，破坏存档、剧情引用和 `encounterIds`。

2. **必须重建 `_PAb`**
   - 只改 `encounterDetails` 不调用 `OnAfterDeserialize()`，UI 和 `_BOA` 仍然使用旧缓存。

3. **`encounterIds` 必须同步扩展**
   - 否则 `_AmA` 会越界，`_bmA` 也无法按字符串找到新遭遇。
   - 字符串 ID 必须唯一。

4. **Id / 数组长度要一致**
   - `Id` 必须等于数组下标。
   - `encounterIds` 必须和 `encounterDetails` 等长。

5. **名称映射必须补**
   - 遭遇名、对手名分别对应两个 mapping。
   - 不补会显示 `Missing String Mapping` 或空白。

6. **卡牌必须合法**
   - `CardBaseId > 0` 且颜色不是 `Colorless`。
   - 5 张卡建议全部填合法值，不要留默认空卡。

7. **角色 / 姿势 / 服装 / 表情 / Bind 必须合法**
   - 会用于角色图标、立绘、战斗表现。
   - 克隆原版遭遇最安全。
   - 新增 `CharacterIdentifier` 属于 Character 调查内容，不是单纯改字段就能完成。

8. **`LootTableIndex` 必须有效**
   - 三张 LootTable 数组都要有对应下标。
   - 详见 `LootTable.md`。

9. **`UnlockScenarioId` 有显示副作用**
   - 如果 clone 了原版遭遇并保留它，可能会在选择界面显示原版章节解锁提示。
   - 自定义遭遇建议默认置 0，按需设置。
   - 详见 `UnlockScenario.md`。

10. **存档兼容**
    - 新遭遇会以普通 `EncounterId` 写入 `EncounterResults`、`LastSelectedEncounterId`。
    - 卸载插件后这些 ID 可能失效。游戏里 `SongSelectScene._vN` 有 `_YLA` 检查，通常会回退到 0，但仍建议卸载时清理或避免持久化选中状态。

11. **运行时注入是临时的**
    - 不会修改 asset 文件，重启后需要重新注入。
    - 如果 asset 被重新加载，需要重新执行注入。
    - 建议像 `TraitIdRegistry` 一样记录原版边界，避免重复追加。

12. **UI 刷新时机**
    - 最好在 `AssetLoad` 完成后、进入 Hub / 遭遇选择界面之前注入。
    - 如果界面已经构建完成，可能需要重新打开界面才能看到新遭遇。

---

## 与 LootTable 的强耦合

从现有观察看，原版数据中 `EncounterDetail.LootTableIndex` 基本等于 `EncounterId` 本身。

因此实现上应把“新遭遇下标”和“新 LootTable 下标”视为同一个值：

- 新 Encounter 追加到下标 `N`
- 三张 LootTable 也都追加/补齐到下标 `N`
- `EncounterDetail.LootTableIndex = N`

不要给 Encounter 和 LootTable 使用两套独立计数器，否则容易出现：
- 遭遇存在但 LootTable 空引用
- LootTable 下标错位
- `LootDropState` 状态错位

详见 `LootTable.md`。

---

## 待运行时验证

以下内容目前来自静态分析，建议进游戏确认：

1. `EncounterDetail.LootTableIndex == EncounterId` 是否对所有原版遭遇成立。
2. chapter 0 / Freeplay 组在 UI 中的实际显示行为。
3. `EncounterDetails.OnAfterDeserialize()` 手动调用后，UI 是否能立即看到新遭遇。
4. asset 重新加载时，注入的 Encounter / 名称是否会丢失。
5. 新遭遇写入 `EncounterResults` 后，旧存档读取是否正常。
