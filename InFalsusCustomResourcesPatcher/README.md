# InFalsus Custom Resources Patcher

《In Falsus》的 BepInEx 6 IL2CPP 运行时资源补丁插件。

主要提供 **自定义 Trait / Trait 图标 / 自定义 Encounter（含同步 LootTable）** 和一套供其他插件复用的 **存档、卡牌、粒子、遭遇数据工具**。
TODO: 自定义 LootTable、Recipe、Card 种类、剧情

- 插件 GUID：`com.greenball233.customresourcespatcher`

---

## 功能状态

| 功能 | 状态 | 说明 |
|---|---|---|
| 自定义 Trait | ✅ 已实现 | 从 `Traits/*.json` 读取并注入 `GameData.traits` |
| 自定义 Trait 图标 | ✅ 已实现 | 从 `TraitIcons/<Id>/info.json` + PNG 读取 |
| 自定义 Trait 数字 ID 分配 | ✅ 已实现 | `TraitIdRegistry` 管理 ID 分配  |
| 自定义 Trait 持久化与存档重映射 | ✅ 已实现 | 自定义 Trait 数字 Id 变化时根据存档目录下的`custom_traits.sav`修正游戏本体存档 |
| 存档读写工具 | ✅ 已实现 |  `SaveUtil`读取 / 替换 Iota 库存、追加卡牌等 |
| 基于原版基础卡创建卡牌实例 | ✅ 已实现 | `CardUtil.Make`，不能新增 Card 种类 |
| 读取 Encounter / LootTable / Iota 数据 | ✅ 已实现 | `EncounterLootUtil` 控制只读访问 |
| 动态字符串表编辑 | ✅ 已实现 | `DynamicStringMappingHelper.AddOrSet` |
| 自定义 Encounter 追加 | ✅ 已实现（仅 Freeplay） | 从 `Encounters/*.json` 读取并追加到 `EncounterDetails`；见 `todo/Encounter.md` |
| 自定义 LootTable 追加 | ✅ 随自定义 Encounter 同步追加 | 三张表与遭遇使用同一个下标；见 `todo/LootTable.md` |
| 自定义 Recipe 追加 | ❌ 未实现 | 见 `todo/Recipe.md` |
| 自定义 Card 种类追加 | ❌ 未实现 | 不能向 `GameData.baseCards` 追加新种类 |
| 自定义卡面 / `CardArtMapping` | ❌ 未实现 | 见 `todo/Recipe.md` |
| Recipe 解锁 / 可见性控制 | ❌ 未实现 | 见 `todo/Recipe.md`、`todo/UnlockScenario.md` |
| 自定义 Iota 种类追加 | ❌ 未实现 | 不能向 `RecipeSpecificationDetails.sparseIotas` 追加 |
| 角色显示替换 | ✅ 已实现 | 从 `Characters/<角色>.txt/.png`、`CardAvatars/<角色>.txt/.png` 读取；替换主界面角色名、主界面/结算左侧立绘、卡牌上的角色名和头像 |
| 新增独立角色 / 新 `CharacterIdentifier` | ❌ 未实现 | 见 `todo/Character.md` |
| 自定义剧情 / 章节 | ❌ 未实现 / 未确认 | 见 `todo/UnlockScenario.md` |

> “未实现”的部分当前只有静态调查文档，没有可用的运行时注入代码。

---

## 已实现功能

### 1. 自定义 Trait

自定义 Trait 定义放在：

```text
Resources/Traits/*.json
```

示例见：

```text
Resources/Reference/exampleTrait.jsonc
```

相关实现：

- `src/Data/Traits/CustomTraitUtil.cs`：读取 JSON、构建 Trait
- `src/Data/Traits/TraitIdRegistry.cs`：数字 Id 分配、注入、存档重映射
- `src/Data/Traits/CustomTraitCatalog.cs`：本次运行已载入的自定义 Trait 总表

自定义 Trait 会在资源与存档都加载完成（`AfterSaveAndAssetListener`）以及回到主界面时刷新；存档加载时还会处理自定义 TraitId 的重映射。

### 2. 自定义 Trait 图标

图标目录结构：

```text
Resources/TraitIcons/<图标字符串 Id>/
├─ info.json
├─ Icon-xxx.png
└─ Icon-xxx_mini.png
```

`info.json` 示例：

```json
{
  "Id": "ChromaticIsolation-Blue",
  "Active": "Icon-ChromaticIsolation-Blue.png",
  "ActiveMini": "Icon-ChromaticIsolation-Blue_mini.png"
}
```

注意：

- Trait JSON 的 `Icon` 写字符串时，才会查找自定义 `TraitIcons`。
- `Icon` 写数字时只对应原版图标，不会映射到自定义图标。
- 自定义图标会注入到复制出来的 `TraitIconAssets`，不会直接修改游戏原始资源。

相关实现：

- `src/Data/Traits/TraitIconUtil.cs`
- `src/Common/PngTextureLoader.cs`
- `src/Common/TextureScaler.cs`

### 3. 存档 / 卡牌 / Iota 工具

这部分主要给其他插件复用，例如 `InFalsusIotaHacker`。

`SaveUtil`：

- `TryGetCardInventory` / `GetCardInventory`
- `AppendCards`
- `TryGetIotaInventory` / `GetIotaInventory`
- `SnapshotIotas` / `ReplaceAllIotas` / `RestoreIotas`
- `TotalIotaCount`
- 统一的手动存档回调

`CardUtil.Make`：

- 基于**已存在的原版基础卡** `GameData.baseCards[cardBaseId]` 创建 `CardInstance`
- 可设置攻击、防御、范围偏移、最多 3 个 Trait
- 可通过 `SaveUtil.AppendCards` 发放到玩家存档
- 不负责新增 `CardBaseId`，也不负责 `CardArtMapping`

`IotaUtil.Make`：

- 用已有 `BaseIotaId`、效能、数量、Trait 列表构建 `IotaInstance`
- 不负责新增 Iota 种类

`EncounterLootUtil`：

- 读取 Encounter、LootIotaTable、LootTraitTable、LootFirstClearTable、IotaDetails
- `TryGetLootTableForEncounter(...)` / `GetLootTableForEncounter(...)` 按遭遇取 LootIotaTable
- `TryGetLootTables(index, ...)` / `TryGetLootTablesForEncounter(encounterId, ...)` 同时取出同一 `LootTableIndex` 下的三张表
- 支持数字 `EncounterId` 和自定义遭遇字符串 Id
- 写入逻辑在 `EncounterIdRegistry`，`EncounterLootUtil` 保持只读

`DynamicStringMappingHelper`：

- 同时写入 `DynamicStringMapping.StringTypeMapping` 的序列化列表和运行时映射
- 可用于后续 Recipe / Encounter / Card 名称注入，但目前尚未接到这些功能上

### 4. 监听与兼容基础设施

- `BaseListener`
- `AssetLoadListener`
- `SaveDataLoadListener`
- `AfterSaveAndAssetListener`
- `LogicListener` / `AndListener` / `OrListener` / `AllListener`
- `SceneTransitionWatcher`
- CustomSong 场景切换兼容

这些基础设施用于等待游戏资源、存档和场景切换完成后再执行注入。

### 5. 诊断工具

- 导出全部卡牌名称：`AllCardNames.txt`
- 导出 TraitIconAssets：`TraitIconAssetsDumpUtil`
- Material 结构导出：`MaterialDumpUtil`
- 过滤 ManualLogSource 的磁盘日志：`FilteredDiskLogListener`

### 6. 角色显示替换

只替换现有五个槽位：`Nia` / `Mei` / `Ayame` / `Iris` / `Story`。

```text
Resources/
├─ Characters/
│  ├─ Nia.txt
│  ├─ Nia.png
│  ├─ Mei.txt
│  ├─ Mei.png
│  └─ ...
└─ CardAvatars/
   ├─ Nia.txt
   ├─ Nia.png
   └─ ...
```

- `Characters/*.txt`：主界面角色名；支持 JSON object（English/Japanese/Korean/TraditionalChinese/SimplifiedChinese），JSON 失败时读第一行并让所有语言使用同一字符串。
- `Characters/*.png`：主界面 / 结算界面左侧立绘。
- `CardAvatars/*.txt`：卡牌上显示的角色名（不是卡牌名），格式同上。
- `CardAvatars/*.png`：卡牌界面角色头像。

逆向确认：

```text
立绘：
  Nia / Mei        2048x2048 DXT5
  Ayame / Iris / Story  4096x4096 BC7
  输入比例 6500:8186，使用时拉伸成正方形

卡牌头像：
  五个槽位 Nia / Mei / Ayame / Iris / Story
  256x256 DXT5
  输入比例 1:1
```

替换内容：

- 主界面角色名：只在主界面角色名上下文里替换 `Strings.Get`，不影响其他字符串。
- 卡牌上的角色名：patch `FastText.SetText(Strings.Key)`，只在 RecipeScene 内、且 Key 配置在 `CardAvatars/*.txt` 时替换；不拦 `Strings.Get`。
- 主界面左侧立绘 + 结算界面左侧立绘：替换
  `StandingCharacterContainerAssets.CharacterToStandingSpritePrefab` 的前五个槽位。
- 卡牌界面角色头像：替换
  `RecipeSelectedLayerMaterials.characterIconMaterials` 的五个槽位。

不处理：

- 新增 `CharacterIdentifier`
- 卡面大图 / `CardArtMapping`
- Encounter 头像 / `CharacterUniversalIconMapping`
- 剧情正文、语音、技能、Recipe、Encounter、存档

实现使用 `GlobalAssetOverride<T>` 管理副本和兜底：
`Get(current)` 取出副本，调用方直接修改，失效时自动找新原资源并原地重建。
Addressables 重新加载后不会直接修改游戏原始资源。

相关代码：

- `src/Data/Characters/CharacterReplacementCatalog.cs`
- `src/Data/Characters/CharacterReplacementUtil.cs`
- `src/Data/Characters/CharacterReplacementPatches.cs`
- `src/Data/Common/GlobalAssetOverride.cs`
- `src/Common/Il2CppArrayUtil.cs`
- `src/Common/MaterialTextureUtil.cs`

### 7. 自定义 Encounter（仅 Freeplay）

自定义遭遇定义放在：

```text
Resources/Encounters/*.json
```

示例见：

```text
Resources/Reference/example_encounter.jsonc
```

最小定义只需要 `Id` 和 `TemplateEncounterId`；名称、外观、LootTable、卡牌都会从模板复制：

```json
{
  "Id": "custom-enc-demo",
  "TemplateEncounterId": 0
}
```

以下字段都可以省略，省略时复制模板：

- `Name` / `OpponentName`：复制模板遭遇的对应本地化文本。
- `Player` / `Opponent`：复制模板的角色 / 姿势 / 服装 / 表情 / Bind。
- `LootTable`：复制模板的三张 LootTable。
- `Cards`：复制模板的五张敌方卡。

显式填写时只覆盖给出的字段，其余字段继续沿用模板；`reflect` 时还会按规则镜像到另一侧：

```json
"Player": {
  "Character": "Nia",
  "Pose": "Normal",
  "Outfit": "Uniform",
  "Expression": "Neutral",
  "Bind": "Default"
}
```

`Player` / `Opponent` 的 5 个字段对应 `EncounterDetail` 里的
`PlayerCharacter` / `PlayerPose` / `PlayerOutfit` / `PlayerExpression` / `PlayerBind`
（对手为 `Opponent*`）。可直接写枚举名或数字：

- `Character`：`CharacterIdentifier`，如 `Nia` / `Mei` / `Ayame` / `Iris` / `Story` 等。
- `Pose`：`CharacterPose`，`None = -1`、`Normal = 0`、`Variant = 1`、`Variant2 = 2`。
- `Outfit`：`CharacterOutfitPart`，`None = -1`、`Uniform = 0`、`Casual = 2` 等。
- `Expression`：`CharacterExpression`，`Neutral = 0`、`Thinking = 1` 等。
- `Bind`：`BindType`，`Default = 0`、`RedNormal = 1` 等。

完整枚举名 / 数字对照见 `Resources/Reference/README_EncounterEnums.md`。

具体组合是否真的有对应立绘/资产仍取决于原版数据，建议先用 `TemplateEncounterId` 复制一个可用的原版遭遇，再按需替换。

`LootTable` 的三组行分别对应：

- `IotaRows`：`Weight` / `IotaId` / `MinPotency` / `MaxPotency` / `TraitRolls` / 可选 `TraitTableIndex`，最多 64 行。
- `TraitRows`：`Weight` / `TraitId`，`TraitId` 支持数字（原版）或字符串（自定义 Trait 字符串 Id）。
- `FirstClearRows`：`Count` / `IotaId` / `Potency` / `TraitId1` / `TraitId2` / `TraitId3`。

权重总和必须大于 0（空表除外）；`Rows` 永远不会是 null。

可选数值字段（省略时沿用模板）：

- `Type`：`"connect"` = 0（对手是其他角色），`"reflect"` = 1（对手是玩家角色的镜像）。字符串只允许小写，也接受数字 0 / 1。
- `ChronologicalIndex`：Freeplay 回想列表的排序序号；已确认 `EncounterSelectLayer._vd` 会按它排序。
- `BaseRolls`：基础掉落次数，配合 LootTable 使用。
- `DifficultyRating`：难度评级，主要用于难度显示 / 结算表现。

### 遭遇名 / 对手名 / 角色名

- `Name`：遭遇名 → `DynamicStringMapping.encounterIdTypeMapping`
- `OpponentName`：对手名 → `DynamicStringMapping.encounterOpponentNameTypeMapping`
- `Player.Character` / `Opponent.Character`：`CharacterIdentifier`；角色显示名来自 `Strings.Key.<Character>` / `<Character>Upper`

`Type = "reflect"`（1）时，对手是玩家角色的镜像，名称按以下优先级解析：

1. 玩家侧修改了 `Name` 或 `Player.Character` → 使用玩家侧（`Name` 优先于角色翻译名）
2. 否则对手侧修改了 `OpponentName` 或 `Opponent.Character` → 使用对手侧
3. 两侧都修改 → 玩家侧优先
4. 两侧都没修改 → 直接使用有效角色的翻译名（玩家侧优先）；只有角色名查不到时才回退到模板名称

对手名由角色名派生时使用大写角色名（例如 `NIA` / `AYAME`）。
角色翻译名来自 `Strings.Key.<Character>` / `<Character>Upper`，会按当前语言读取。

`Type = "reflect"` 时外观也会镜像，不只是名称：

- 玩家侧显式 `Player` → 用玩家侧外观
- 否则对手侧显式 `Opponent` → 用对手侧外观
- 两侧都没有显式外观 → 用模板玩家侧外观
- 最终 `Player*` 和 `Opponent*` 的 Character / Pose / Outfit / Expression / Bind 完全一致
- 两侧都显式指定时，玩家侧优先
`Type = "connect"`（0）时，`Name` 和 `OpponentName` 各自独立，不会互相覆盖。

行为：

- 省略 `Name` / `OpponentName` / `Player` / `Opponent` / `Cards` 时，从模板遭遇复制对应数据。
- 显式填写 `Player` / `Opponent` 时，只覆盖给出的外观字段。
- 可以覆盖 `Type`、`ChronologicalIndex`、`FarChance`、`MissChance`、`BaseRolls`、`DifficultyRating` 和最多 5 张敌卡。
- `LootTable` 可省略；省略时复制模板的三张表。无论是否显式指定，代码都会把三张 LootTable 与遭遇使用同一个新下标同步追加，`EncounterDetail.LootTableIndex` 由插件写入，不能手动指定。
- 如果原版 Encounter 与三张 LootTable 长度不一致，会统一扩容到最大长度，缺失项补空表（`Rows` 非 null）。
- 未指定 `TemplateEncounterId` 时自动选择一个完整的原版 Freeplay 遭遇作为模板。
- 自定义遭遇固定 `EncounterScenarioType = 1`、`UnlockScenarioId = 0`，因此只会进入 Freeplay 的 chapter 0 分组，不会挂到剧情章节。
- 名称写入 `DynamicStringMapping.encounterIdTypeMapping` / `encounterOpponentNameTypeMapping`。
- 追加时同步扩展 `EncounterDetails.encounterIds`，并调用 `OnAfterDeserialize()` 重建 `_PAb`。
- 数字 Id 由 `EncounterIdRegistry` 分配并持久化到游戏存档目录的 `custom_encounters.sav`；已有映射会复用，新遭遇从原版上界之后追加。

当前不支持：

- 单独追加 LootTable（必须跟随自定义 Encounter 一起追加）。
- 新增 Iota 种类；`IotaId` 只能指向已有的 `sparseIotas`。
- 把自定义遭遇挂到 `RewardData` / 剧情章节。
- 新增 Freeplay 章节分组；原版章节范围硬编码在 `_YH._ipA` 中，详见 `todo/Encounter.md`。

相关实现：

- `src/Data/Encounters/CustomEncounterDefinition.cs`：JSON 结构
- `src/Data/Encounters/CustomEncounterUtil.cs`：模板解析、卡牌构建、校验
- `src/Data/Encounters/EncounterIdRegistry.cs`：Id 分配、持久化、EncounterDetails 注入、名称映射

---

## 未实现功能

以下内容来自 `todo/` 中的调查文档，目前**没有对应的运行时实现**。

### 1. 自定义 Encounter（剩余部分）

对应文档：`todo/Encounter.md`

以下已经实现（仅 Freeplay）：

- 追加 `EncounterDetails.encounterDetails`
- 同步扩展 `EncounterDetails.encounterIds`
- 保证 `EncounterDetail.Id == 数组下标`
- 调用 `EncounterDetails.OnAfterDeserialize()` 重建 `_PAb`
- 自动补遭遇名 / 对手名 `DynamicStringMapping`
- 名称 / 外观 / 卡牌等未显式指定的字段从模板复制
- `Player` / `Opponent` 只覆盖显式给出的字段
- 三张 LootTable 同步追加
- 自定义内容下标分配与持久化（`custom_encounters.sav`）

仍未实现：

- 将新遭遇挂到 `RewardData` / 剧情章节
- 新增 Freeplay 章节分组（原版 5 个章节范围硬编码在 `_YH` 中）

### 2. 自定义 LootTable

对应文档：`todo/LootTable.md`

以下已经实现（跟随自定义 Encounter）：

- 扩展 `GameData.lootIotaTables` / `lootTraitTables` / `lootFirstClearTables`
- 三张表与 Encounter 使用同一个新下标
- 补齐非 null 的 `Rows`（缺失项补空表）
- 自动计算 `TotalWeight`
- `LootIotaTable` 的 64 行限制检查
- `EncounterLootUtil.TryGetLootTables*` 同时读取三张表

仍未实现：

- 单独追加 LootTable（不跟随 Encounter）
- 新增 Iota 种类（`RecipeSpecificationDetails.sparseIotas`）
- 与 `LootDropState` 新存档状态的运行时联调

### 3. 自定义 Recipe / Card 种类

对应文档：`todo/Recipe.md`

未实现：

- 扩展 `RecipeSpecificationDetails.sparseRecipes`
- 扩展 `GameData.baseCards`
- 扩展 `GameData.baseCardIdToName`
- 扩展 `GameData.recipeIdToBaseCardId`
- 强制保证 `RecipeId == CardBaseId == recipeIdToBaseCardId[id]`
- 调用 `RecipeSpecificationDetails.OnAfterDeserialize()` 重建配方缓存
- 写入 Recipe / Card 名称
- 写入 `CardArtMapping.cardArtEntries` 及自定义卡面材质
- 调用 `CardArtMapping.OnAfterDeserialize()`
- 统一管理类 `CustomRecipeCardRegistry`

当前 `CardUtil.Make` 只能基于已有基础卡创建卡牌实例，不能创建新的 `CardBaseId`，也不能新增 Recipe。

### 4. Recipe 解锁 / 可见性

对应文档：`todo/Recipe.md`、`todo/UnlockScenario.md`

未实现：

- 修改 `RewardData.RewardInfo[].RecipeIds`
- 通过 `StoryIdentifier` 控制 Recipe 可见性
- 调用 `RewardData.OnAfterDeserialize()`
- 新 Recipe 按剧情章节解锁
- 新 Recipe 在配方列表中的默认可见状态配置

### 5. 自定义 Iota 种类

相关文档：`todo/LootTable.md`

未实现：

- 扩展 `RecipeSpecificationDetails.sparseIotas`
- 新增 `IotaDetails`
- 让新 Iota 参与配方、掉落和 UI 展示

当前 `IotaUtil.Make` 只能使用已有 `BaseIotaId` 创建实例。

### 6. 新增独立角色 / 新 `CharacterIdentifier`

对应文档：`todo/Character.md`

> 现有五个可玩角色的显示替换已经实现；这里列的是“新增角色值”仍然未实现的部分。

未实现：

- 新增 `CharacterIdentifier` 枚举值
- 新增 `CharacterScriptIdentifier` / `TryParse` 映射
- 扩展 `FullCharacterContainerAssets`
- 扩展 `CharacterUniversalIconMapping`
- 扩展 `CharacterOutfitAssetMappingDetails`、`BindDetails`、高度、眨眼等资产
- 新增角色立绘、模型、表情、语音、Bind
- 让新角色出现在角色选择 / 技能 / 配方 UI

目前可以复用的只是现有 `CharacterIdentifier`。自定义 Recipe 绑定现有角色的功能也依赖 Recipe 追加，尚未实现。

### 7. 自定义剧情 / 章节

对应文档：`todo/UnlockScenario.md`

未实现 / 尚未确认：

- 通过 `EncounterDetail.UnlockScenarioId` 显示章节解锁提示
- 将新 Encounter / Recipe 挂到已有 `StoryIdentifier`
- 新增真正的新剧情节点
- 新增章节标题或超过现有 5 个章节
- 新 `StoryIdentifier` 的剧情脚本资源加载
- `StoryDetails` 相关数组的运行时追加
- 新剧情在 `StoryStateV5` 中的存档兼容性

---

## 项目结构

```text
InFalsusCustomResourcesPatcher/
├─ src/                         C# 源码
│  ├─ Plugin.cs
│  ├─ Common/
│  ├─ Compatibility/
│  ├─ Config/
│  ├─ Data/
│  ├─ Diagnostics/
│  ├─ Listeners/
│  └─ Scenes/
├─ Resources/                   构建时复制到插件输出目录
│  ├─ Traits/
│  ├─ TraitIcons/
│  ├─ Encounters/
│  ├─ Characters/
│  ├─ CardAvatars/
│  └─ Reference/
├─ todo/                        尚未实现功能的调查文档
├─ bin/
├─ obj/
└─ InFalsusCustomResourcesPatcher.csproj
```

---

## 构建与安装

在仓库根目录构建：

```powershell
dotnet build InFalsusMods.sln
```

输出目录：

```text
<GameDir>/BepInEx/plugins/InFalsusCustomResourcesPatcher/
```

其中：

- `InFalsusCustomResourcesPatcher.dll`
- `Traits/`
- `TraitIcons/`
- `Encounters/`
- `Reference/`

会一起复制到插件目录。

---
---

## 注意事项

   - 本项目在构建时会自动尝试将构建产物与资源文件复制到游戏`plugins`目录，无需手动复制，但需确保游戏不再运行，否则无法覆盖文件。
- 自定义 Trait / 图标在资源重新加载后需要重新注入，插件会在 `AfterSaveAndAssetListener` 和回到主界面时刷新。
- 自定义 Trait 数字 Id 会持久化到存档目录的 `custom_traits.sav`；修改 Trait 集合可能导致数字 Id 重排，插件会尝试重映射游戏本体存档。
- 自定义遭遇数字 Id 会持久化到存档目录的 `custom_encounters.sav`；已有映射会复用，卸载插件后相关遭遇 Id 会失效。
- 自定义遭遇的 `LootTable` 可以省略（复制模板）；三张 LootTable 始终会使用与遭遇相同的数字 Id 同步追加，`EncounterDetail.LootTableIndex` 由插件写入，不能手动指定。
- `todo/` 中的内容仅代表可行性调查，不代表已经实现。
