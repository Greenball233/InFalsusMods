# UnlockScenario 追加调查

## 结论

需要分两种情况：

| 目标 | 可行性 | 说明 |
|---|---|---|
| 给新遭遇设置“解锁章节”提示 | **可行** | 给 `EncounterDetail.UnlockScenarioId` 填一个合法 `StoryIdentifier` 即可 |
| 不显示解锁提示 | **可行** | `UnlockScenarioId = default` |
| 真正新增一段全新剧情 / 新章节 / 新解锁内容 | **尚未确认，需进一步调查** | 仅改 `UnlockScenarioId` 不够，需要 StoryDetails + 剧情资源 + 可能的新章节 UI |

当前静态分析能确认的是：`UnlockScenarioId` 在主要路径中只负责**显示**，没有发现它直接驱动剧情解锁。

---

## UnlockScenarioId 是什么

`EncounterDetail.UnlockScenarioId` 位于偏移 `0x188`，类型是 `StoryIdentifier`（4 字节）。

本次反编译中，读取它的主要位置是：

```csharp
SongSelectRemembranceContainer._kN(in EncounterDetail encounter, bool selected)
// RVA 0x743D50
```

关键逻辑：

```c
v55 = encounter.UnlockScenarioId.underlyingValue;

if (StoryIdentifier._ePA(&v55)) {
    // 合法 StoryIdentifier
    int chapter = _YH._ipA(&encounter.UnlockScenarioId);
    TextParameters text = _YH._jpA(chapter);
    // 显示该章节的解锁提示
}
else {
    // 显示 fallback 文本，Strings key 156
}
```

因此：

- 该字段当前主要用于**显示“解锁哪个章节”**。
- 没有发现它在结算/存档里直接解锁剧情。
- 真正的剧情推进/解锁来自 `StoryDetails`、`RewardData` 和存档状态。

> 注意：这是静态分析结论，仍建议进游戏用新遭遇实测一次。

---

## StoryIdentifier 结构

`StoryIdentifier` 是 4 字节打包值，布局大致为：

| 位 | 字段 |
|---|---|
| 2 | Optional |
| 3..10 | CharacterIdentifier |
| 11..14 | TimeOfDayIndex |
| 15..18 | TimeOfDay |
| 19..23 | Day |
| 24..27 | Month |
| 28..31 | Year |

`StoryIdentifier._ePA()` 的合法性检查：

- Day 非 0
- Month 非 0
- Year 非 0

也就是说，只要构造一个年/月/日都非 0 的 `StoryIdentifier`，就会被认为是合法的。

可用构造函数：

```csharp
new StoryIdentifier(uint year, uint month, uint day, _ci timeOfDay)
```

或带更多字段的 7 参数版本：

```csharp
new StoryIdentifier(
    uint year,
    uint month,
    uint day,
    _ci timeOfDay,
    uint timeOfDayIndex,
    CharacterIdentifier character,
    bool optional
)
```

一般显示用途只需要 4 参数版本。

示例：

```csharp
detail.UnlockScenarioId = new StoryIdentifier(1, 9, 10, 0);
```

---

## 章节映射

`_YH._ipA(StoryIdentifier)` 根据打包值大小映射到 0..4 章。

静态阈值来自 `_YH.cctor`：

| 章节 | 条件（打包值） | 对应日期大致 |
|---|---|---|
| 0 | `< 0x19308000` | 1/9/6 之前 |
| 1 | `>= 0x19308000` | 1/9/6 起 |
| 2 | `>= 0x19D30000` | 1/9/26 起 |
| 3 | `>= 0x1B140000` | 1/11/2 起 |
| 4 | `>= 0x1B330000` | 1/11/6 起 |

阈值原始值：

```text
0x19308000 = Year 1, Month 9,  Day 6,  TimeOfDay 1
0x19D30000 = Year 1, Month 9,  Day 26, TimeOfDay 6
0x1B140000 = Year 1, Month 11, Day 2,  TimeOfDay 8
0x1B330000 = Year 1, Month 11, Day 6,  TimeOfDay 6
```

`_YH._jpA(chapter)` 只返回固定的 504..508 号章节标题文本。

所以：

- 自定义 `UnlockScenarioId` 可以落在任意已有章节，显示该章节标题。
- **不能通过这个字段新增章节标题**，章节标题是硬编码的 5 个 key。
- 非法值会走 fallback（`Strings` key 156）。

---

## 简单可用的做法

### 不显示解锁提示

```csharp
detail.UnlockScenarioId = default; // underlyingValue = 0
```

### 显示“解锁第一章”

```csharp
detail.UnlockScenarioId = new StoryIdentifier(1, 9, 10, 0);
```

### 显示“解锁第二章”

```csharp
detail.UnlockScenarioId = new StoryIdentifier(1, 9, 27, 0);
```

建议用 `_YH._ipA` 在运行时验证实际章节，而不是硬编码日期。

---

## RewardData 与 StoryDetails 的关系

如果只是显示章节提示，`UnlockScenarioId` 就够了。

如果希望新遭遇真正参与剧情/解锁流程，还需要注意两套映射：

### RewardData

`RewardData.RewardInfo` 中有：

```csharp
public struct RewardInfo
{
    public StoryIdentifier StoryIdentifier;
    public SongId[] SongIds;
    public RecipeId[] RecipeIds;
    public EncounterId[] EncounterIds;
}
```

`RewardData.OnAfterDeserialize()` 会重建：

- `EncounterId -> StoryIdentifier`
- `StoryIdentifier -> EncounterId`
- 以及其他 Song/Recipe 映射

`_NH._BOA` 判断遭遇是否出现在剧情章节时，用的就是这张 `EncounterId -> StoryIdentifier` 映射。

所以：

- 希望新遭遇进入某个已有剧情章节：可以追加 `RewardInfo`，把新 `EncounterId` 挂到已有 `StoryIdentifier`。
- 然后调用 `RewardData.OnAfterDeserialize()` 重建字典。
- 该剧情必须通过 `StoryDetails._ppA(...) & 4` 检查，否则不会显示。

### StoryDetails

`StoryDetails` 中包含：

```csharp
private StoryAssetDetailsEntry[] textureOriginalResolutionLookup;
private StoryScriptDetailsEntry[] orderedStoryEntries;
private StoryEntryUnlockRequirement[] orderedStoryEntryUnlockRequirements;
private StoryEntrySongPlayRequirement[] orderedStoryEntrySongPlayRequirements;
private StoryEntryEncounterRequirement[] orderedStoryEntryEncounterRequirements;
```

其中 `StoryScriptDetailsEntry`：

```csharp
public struct StoryScriptDetailsEntry
{
    public StoryIdentifier StoryIdentifier;
    public _Bi IntroVideoKey;
    public bool CanShowClock;
}
```

`StoryDetails._RpA(EncounterId, out StoryIdentifier)` 可以通过 `orderedStoryEntryEncounterRequirements` 把遭遇映射到剧情节点。

如果只是复用已有 `StoryIdentifier`，风险相对可控。  
如果要新建 `StoryIdentifier` 作为真正的剧情节点，则需要进一步确认剧情资源加载方式。

---

## 追加全新剧情时还需要调查的具体内容

以下是“真正新增一段剧情 / 新章节”目前**尚未确认**、需要进一步调查的点。

### 1. 剧情脚本/资源如何按 StoryIdentifier 加载

`StoryScriptDetailsEntry` 只有：

- `StoryIdentifier`
- `IntroVideoKey`
- `CanShowClock`

没有看到脚本资源路径。  
需要确认：

- 剧情脚本是从 Addressables 加载，还是从 StreamingAssets 读取？
- 资源 key 是否直接由 `StoryIdentifier` 拼出来？
- 新增 `StoryIdentifier` 后，如果找不到对应资源，会报错、跳过还是崩溃？

### 2. `StoryDetails.orderedStoryEntries` 是否允许运行时追加

需要确认：

- 追加 `StoryScriptDetailsEntry` 后，`OnAfterDeserialize` 重建的字典是否正确包含新节点？
- 顺序是否重要？
- 其他数组（UnlockRequirement / SongPlayRequirement / EncounterRequirement）是否必须同步追加？

### 3. 新 StoryIdentifier 在存档中的行为

`StoryStateV5` 以 `StoryIdentifier` 为 key 保存状态。需要确认：

- 未知 `StoryIdentifier` 在旧存档中读取时是否安全？
- 新剧情节点首次出现时，状态默认值是什么？
- 通关/已读标记如何写入？
- 删除自定义剧情后，残留的存档 key 是否会造成问题？

### 4. `StoryDetails._ppA` 对未知 StoryIdentifier 的返回值

`_NH._BOA` 使用：

```csharp
StoryDetails._ppA(storyId, save) & 4
```

需要确认：

- 对一个只在 `RewardData` 中存在、但 `StoryDetails` 中不存在的 `StoryIdentifier`，`_ppA` 返回什么？
- 是否会安全返回 0，还是可能异常？
- 如果返回 0，则该遭遇不会显示在剧情章节中。

### 5. 新增章节标题 / 章节数量

当前 `_YH._jpA(chapter)` 只有 504..508 五个固定文本 key，章节映射也是 0..4。

需要确认：

- 章节数量是否完全固定为 5？
- `EncounterSelectLayer` 的章节选择器是否允许超过 5 个章节？
- 新增章节标题需要改 `Strings` / `DynamicStringMapping` / UI prefab 吗？
- 是否可以在现有 5 章内“伪装”新剧情，而不新增章节？

### 6. `RewardData` 是只做显示/门槛，还是也负责实际解锁

需要确认：

- 通关遭遇后，是否会根据 `RewardData` 自动解锁对应 `StoryIdentifier`？
- 还是解锁完全由剧情脚本/存档状态驱动？
- `RewardInfo` 中的 `SongIds` / `RecipeIds` 是否会影响解锁流程？

### 7. 剧情与遭遇的触发关系

`StoryDetails.orderedStoryEntryEncounterRequirements` 用于剧情节点 -> 遭遇的映射。

需要确认：

- 新剧情节点要触发新遭遇时，是否只需要追加这个 requirement？
- 剧情脚本中是否还硬编码了 `EncounterId`？
- 是否存在 `StoryEntryUnlockRequirement` 的前置剧情依赖？

### 8. 剧情文本/本地化

需要确认：

- 剧情文本是走 `StoryTranslationDetails`、`DynamicStringMapping` 还是脚本内嵌？
- 新增剧情是否需要同步追加翻译数据？
- 缺翻译时的 fallback 行为是什么？

### 9. `UnlockScenarioId` 是否真的只用于显示

当前静态分析只发现 `SongSelectRemembranceContainer._kN` 读取它。

需要运行时确认：

- 通关后是否还有其他逻辑读取 `UnlockScenarioId`？
- 它是否会参与 `EncounterResult` / `StoryStateV5` 的写入？
- 如果只用于显示，那么“真正解锁”到底由什么触发？

### 10. AssetBundle / Addressables 覆盖方式

如果最终需要新增剧情资源，需要确认：

- 是否可以通过自定义 Addressables catalog / asset bundle 覆盖 `StoryDetails`、`StoryTranslationDetails`、剧情脚本资源？
- 还是只能做运行时内存注入？
- 资源更新后，旧存档是否兼容？

---

## 推荐分阶段方案

### 阶段 1：只做显示

- `UnlockScenarioId = default` 或已有章节的合法 `StoryIdentifier`
- 不碰 `StoryDetails`
- 风险最低

### 阶段 2：绑定已有剧情

- 追加 `RewardData.RewardInfo`，把新遭遇挂到已有 `StoryIdentifier`
- 调用 `RewardData.OnAfterDeserialize()`
- 用 `_NH._BOA` 验证章节显示和可用性
- 不新增剧情资源

### 阶段 3：真正新增剧情

在完成上述 10 项调查之前，不建议直接实现。  
优先确认：

1. 剧情脚本资源如何按 `StoryIdentifier` 加载
2. 新 `StoryIdentifier` 的存档行为
3. `StoryDetails._ppA` 对未知节点的行为
4. 章节数量/标题是否可扩展
5. `RewardData` 是否参与实际解锁

---

## 风险与限制

1. **`UnlockScenarioId` 不是万能解锁开关**
   - 它主要负责显示章节提示。

2. **章节标题固定**
   - 只有 5 个内置章节标题文本。

3. **新 StoryIdentifier 可能没有对应剧情资源**
   - 即使 `_ePA` 认为合法，也不代表游戏能加载剧情。

4. **存档残留**
   - 删除自定义剧情后，`StoryStateV5` 中可能残留未知 key。

5. **`RewardData` 映射会影响可用性**
   - 挂了映射后，遭遇只会在对应剧情通过 `_ppA & 4` 检查时出现。
   - 不想被剧情门槛限制时，不要加 `RewardData` 映射，让遭遇留在 chapter 0 / Freeplay。

6. **章节数量/UI 可能写死**
   - 新增章节可能需要改 UI prefab、章节选择器和文本 key。

---

## 当前建议

第一版自定义遭遇：

- `UnlockScenarioId = default`
- 不接 `RewardData` / `StoryDetails`
- 只保证它在 Freeplay / chapter 0 出现

如果确实需要显示解锁提示：

- 使用已有章节的合法 `StoryIdentifier`
- 不要用全新 `StoryIdentifier` 当作真实剧情节点

真正新增剧情内容应作为独立项目调查，不要和 Encounter / LootTable 追加混在一起做。
