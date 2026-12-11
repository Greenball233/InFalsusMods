# InFalsus Custom Resources Patcher

《In Falsus》的 BepInEx 6 IL2CPP 运行时资源补丁插件。

主要提供 **自定义 Trait / Trait 图标** 和一套供其他插件复用的 **存档、卡牌、粒子、遭遇数据工具**。
TODO: 自定义 Encounter与LootTable、Recipe、Card 种类、剧情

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
| 自定义 Encounter 追加 | ❌ 未实现 | 见 `todo/Encounter.md` |
| 自定义 LootTable 追加 | ❌ 未实现 | 见 `todo/LootTable.md` |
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
- 目前是只读工具，不包含运行时追加逻辑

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

---

## 未实现功能

以下内容来自 `todo/` 中的调查文档，目前**没有对应的运行时实现**。

### 1. 自定义 Encounter

对应文档：`todo/Encounter.md`

未实现：

- 追加 `EncounterDetails.encounterDetails`
- 同步扩展 `EncounterDetails.encounterIds`
- 保证 `EncounterDetail.Id == 数组下标`
- 调用 `EncounterDetails.OnAfterDeserialize()` 重建 `_PAb`
- 自动补遭遇名 / 对手名 `DynamicStringMapping`
- 自动生成合法的敌方卡牌、角色、姿势、掉落表配置
- 将新遭遇挂到 `RewardData` / 剧情章节
- 自定义内容下标分配器

当前只能通过 `EncounterLootUtil` **读取**现有 Encounter 和掉落数据。

### 2. 自定义 LootTable

对应文档：`todo/LootTable.md`

未实现：

- 扩展 `GameData.lootIotaTables`
- 扩展 `GameData.lootTraitTables`
- 扩展 `GameData.lootFirstClearTables`
- 保证 Encounter 与三张 LootTable 使用同一个 `LootTableIndex`
- 补齐非 null 的 `Rows`
- 自动计算 `TotalWeight`
- `LootIotaTable` 的 64 行限制检查
- 与 `LootDropState` 新存档状态联调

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
- `Reference/`

会一起复制到插件目录。

---
---

## 注意事项

   - 本项目在构建时会自动尝试将构建产物与资源文件复制到游戏`plugins`目录，无需手动复制，但需确保游戏不再运行，否则无法覆盖文件。
- 自定义 Trait / 图标在资源重新加载后需要重新注入，插件会在 `AfterSaveAndAssetListener` 和回到主界面时刷新。
- 自定义 Trait 数字 Id 会持久化到存档目录的 `custom_traits.sav`；修改 Trait 集合可能导致数字 Id 重排，插件会尝试重映射游戏本体存档。
- `todo/` 中的内容仅代表可行性调查，不代表已经实现。
