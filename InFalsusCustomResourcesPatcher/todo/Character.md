# 自定义角色调查

本文分两部分：

1. **剧情数据文件里的角色相关**
2. **卡牌制作里的角色相关**
   - 2.1 `RecipeDetails.Character` 绑定
   - 2.2 角色技能等级 / 技能点解锁

> 当前实现状态：**只替换现有五个槽位的显示内容**（名字、主界面/结算左侧立绘、卡牌头像）已经实现，见
> `README.md` 的「角色显示替换」和 `Resources/Characters/README.md`、`Resources/CardAvatars/README.md`。
> 本文下面的“新增独立视觉角色”仍然未实现。

结论先行：

- **复用现有角色做“自定义 NPC / 自定义剧情角色”**：可行，风险低。
- **新增一个真正有独立模型、立绘、表情、语音、Bind 的角色**：需要新增资产 + 多处枚举/映射/补丁，成本很高，不是纯数据追加。
- **给自定义 Recipe 绑定一个已有角色**：可行，直接填 `RecipeDetails.Character`。
- **新增一个可制作角色（新的可玩角色）**：需要扩展角色选择 UI、技能数组、图标/资产映射，属于大型改动。
- **技能点不是独立货币**：没有发现 `SkillPoint` 这类存档字段。技能等级由“已完成配方挑战的奖励”累计派生，存档里只保存挑战完成标记。

---

# 第一部分：剧情数据文件中的角色

## 1.1 两个角色枚举

### `CharacterIdentifier`

```csharp
// ifapp.Game.Data
public enum CharacterIdentifier : byte
{
    Nia, Mei, Ayame, Iris, Story, Freya,
    Touko, Keats, Io, Hana, Raine, Wren,
    Aria, Fell, Extras, GhostMan,
    Lily, Lynn, Mireille, Jeremy, House,
    GhostManFemale, GhostManMale, GhostManStudent,
    Helvi, Tsuru
}
```

### `CharacterScriptIdentifier`

```csharp
// ifapp.Game.NovelEngine.Model
public enum CharacterScriptIdentifier : byte
{
    Nia, Mei, Ayame, Iris, Story, Freya,
    Touko, Keats, Io, Hana, Raine, Wren,
    Aria, Fell, Extras, GhostMan,
    Lily, Lynn, Mireille, Jeremy, House,
    GhostManFemale, GhostManMale, GhostManStudent,
    Helvi, Tsuru
}
```

两者值顺序完全一致，剧情脚本里的角色最终以 `CharacterScriptIdentifier` 存在。

关键限制：

- 枚举是**固定的 byte 值**，当前最大是 `Tsuru = 25`。
- 很多运行时数组、字典、UI 列表直接按这个值索引，不能简单在运行时“追加一个枚举成员”。

## 1.2 剧情脚本文件：`.sps`

本次数据中，剧情脚本不是 `StoryDetails` 里的字段，而是独立的 `.sps` 文本文件。

从 `StreamingAssetsMapping` 可以看到路径形态：

```text
scenario_wip/scenario_Y1-1/Y1-8-27C-1_Xt.sps
scenario_wip/scenario_Y1-1/Y1-8-27D-3_Ay.sps
scenario_wip/scenario_Y1-1/Y1-8-27D-3_Ni.sps
scenario_wip/scenario_Y1-2/Y1-9-19E-2_Ir.sps
```

文件名后缀通常对应角色：

```text
_Ni = Nia
_Me = Mei
_Ay = Ayame
_Ir = Iris
_St = Story
_Xt = Extras / 其他
```

加载链路：

```text
IPlatformProvider.TryLoadContent(path, out content)
  -> _O._wc.TryLoadContent
  -> StreamingAssetsMapping / Addressables 资源
  -> 读取 .sps 文本
StoryCommandSerializer2.DeserializeFile(...)
  -> StoryScriptReader 解析
  -> StoryDeserializationState2.Commands
```

`_O._wc.TryLoadContent` 会通过 `StreamingAssetsMapping` / 资源系统取文件，然后用 `System.Text.Encoding.GetString` 把字节转成文本。  
所以剧情脚本本质上是**文本脚本**，不是纯二进制剧情对象。

## 1.3 脚本里的角色命令

剧情脚本解析后会产生 `IStoryCommand`，角色相关的主要是：

```text
CharacterShowCommand
CharacterShowNamedCommand
CharacterExpressionCommand
CharacterClothesCommand
CharacterEyesClosedCommand
CharacterPoseCommand
CharacterBindCommand
CharacterBindInstantCommand
CharacterEffectCommand
CharacterParametersCommand
CharacterNameChangedEvent
CharacterSpawnedEvent
```

`StoryCharacterSpawnCommand` 的关键字段：

```csharp
public class StoryCharacterSpawnCommand
{
    public string TargetName;
    public CharacterScriptIdentifier CharacterId;
    public float2 NormalizedPosition;
    public float2 Anchor;
    public colorf Color;
    public float2 Scale;
}
```

`CharacterEntity`：

```csharp
public class CharacterEntity : StoryEntity
{
    public int CharacterIndex;
    public CharacterOutfitPart OutfitPart;
    public CharacterPose Pose;
    public CharacterExpression Emotion;
    public BindType BindType;
}

public class StoryEntity
{
    public long Id;
    public string Name;
    public float2 Position;
    public float2 Scale;
    public colorf Color;
    public colorf Tint;
    public colorf Overlay;
    public colorf Multiply;
    public float EffectStrength;
    public float2 TextureSizeInPixels;
}
```

所以剧情里的“角色”包含：

- `CharacterScriptIdentifier`：角色身份
- `CharacterIndex`：运行时角色容器/槽位
- `OutfitPart` / `Pose` / `Emotion` / `BindType`
- `Name` / 位置 / 缩放 / 颜色 / Tint / Overlay / Multiply

## 1.4 脚本角色名的解析是硬编码的

`CharacterScriptIdentifierExtensions.TryParse(string, out CharacterScriptIdentifier)` 不是查表，也不是泛型 `Enum.TryParse`。

本次反编译显示：

- 对输入字符串计算 FNV 风格哈希；
- 用大量 `if (hash == ...)` / `switch` 分支；
- 每个分支再和预置字符串对象比较；
- 匹配成功返回固定枚举值；
- 全部不匹配则返回 `false`，输出默认值。

这意味着：

- **自定义脚本角色名不能在运行时通过配置自动注册。**
- 如果要支持新的脚本名（例如 `CustomCharacter`），需要：
  - Harmony 前缀/后缀补丁 `TryParse`，或
  - 在自定义脚本里复用已有角色的名字。

复用已有角色时，可以完全使用现有解析逻辑，不需要改 `TryParse`。

## 1.5 角色资产映射

角色不是只靠 `CharacterIdentifier` 就能显示。当前有几个按角色索引的资产表：

### FullCharacterContainerAssets

```csharp
public class FullCharacterContainerAssets : ScriptableObject
{
    public CharacterContainerReference[] characterIdentifierToCharacterContainerPrefabReference;
    private Dictionary<CharacterIdentifier, Component> _Wbb;
}
```

`CharacterContainerReference`：

```csharp
public struct CharacterContainerReference
{
    public CharacterIdentifier Character;
    public AssetReferenceT<GameObject> Reference;
}
```

本次数据里该数组有 25 个条目（0..13, 15..25，缺少 14 的 prefab 项）。  
`_OmA<T>(CharacterIdentifier)` / `_pmA<T>()` 会按角色取 prefab / 组件。

### CharacterUniversalIconMapping

```csharp
public class CharacterUniversalIconMapping : ScriptableObject
{
    public AssetReferenceT<Texture2D>[] characterToIcon;           // 26
    public AssetReferenceT<Texture2D>[] characterToVariantPoseIcon; // 26
    public AssetReferenceT<Texture2D> fallbackIcon;
}
```

本次数据里两个数组都是 26 个条目，正好对应 26 个 `CharacterIdentifier`。

### 其他角色资产

| 类型 | 用途 |
|---|---|
| `CharacterOutfitAssetMappingDetails` | 姿势 / 服装部位 -> 身体贴图资源 |
| `BindDetails` / `BindDetailsOverrides` | 角色 Bind 颜色/材质 |
| `CharacterHeightOffsetDetails` | 角色高度偏移 |
| `CharacterPreventBlinkingMap` | 禁止眨眼映射 |
| `StandingCharacterContainerAssets` | 立绘容器 |
| `StoryAssetDetailsEntry` | 剧情背景/UI 资源键，例如 `text/title_bar.png` |

`StoryDetails.textureOriginalResolutionLookup` 只保存资源键与原始分辨率：

```csharp
public struct StoryAssetDetailsEntry
{
    public string AssetKey;
    public Vector2 OriginalResolution;
}
```

它**不包含角色列表**。角色引用在 `.sps` 脚本和上述角色资产映射里。

## 1.6 剧情文本与角色名

`StoryTranslationDetails` 是一个扁平翻译表：

```csharp
public class StoryTranslationDetails : ScriptableObject
{
    public List<StringMapping> Translations;
}

public struct StringMapping
{
    public string Id;
    public string English;
    public string Japanese;
    public string Korean;
    public string ChineseTC;
    public string ChineseSC;
}
```

- 文本按 `Id`（如 `001-001`）查找。
- 没有角色维度的翻译结构；角色台词只是文本内容。
- 角色显示名另外来自 `Str.Strings.Key`：当前有 `Nia=236`、`Mei=237`、`Ayame=238`、`Iris=239`、`Freya=241` 等固定 key。
- 剧情脚本里也可以通过 `CharacterNameChangedEvent` 改显示名，所以自定义 NPC 可以用“已有角色 ID + 自定义文本/名字”的方式实现。

## 1.7 自定义角色的可行做法

### 方案 A：复用现有角色（推荐）

适合自定义剧情 NPC、支线角色、临时对手：

- 选一个未使用或可复用的 `CharacterIdentifier`（例如 `Extras` / `GhostMan` 等）。
- 在自定义 `.sps` 里用已有脚本名。
- 用 `StoryTranslationDetails` 或脚本命令改名字/台词。
- 角色模型/立绘/图标全部复用现有资产。
- 不需要改枚举、`TryParse`、资产数组。

这是唯一可以主要靠数据完成的方案。

### 方案 B：新增独立视觉角色（高成本）

需要同时处理：

1. 新 `CharacterIdentifier` / `CharacterScriptIdentifier` 值（运行时枚举扩展或补丁）。
2. 补 `TryParse` 的字符串 -> 新值映射。
3. `FullCharacterContainerAssets` 增加 prefab 引用。
4. `CharacterUniversalIconMapping` 增加图标。
5. `CharacterOutfitAssetMappingDetails` / `BindDetails` / height / blink 等资产。
6. 角色 prefab、立绘、表情、姿势、服装、语音等资源。
7. 所有按 `CharacterIdentifier` 索引的 UI/数组/字典都要能处理新值，否则可能越界或 fallback。

这不是单纯改 `StoryDetails` 或 `.sps` 能完成的。

---

# 第二部分：卡牌制作中的角色

> 卡牌材质、卡面贴图、RewardData、挑战奖励与技能等级计算已经整理到 `Recipe.md`：
> - 「卡牌材质与角色贴图映射」
> - 「Recipe 挑战奖励与技能等级」
>
> 本节只保留“自定义角色”相关的结论。

## 2.1 RecipeDetails.Character

`RecipeDetails.Character`（偏移 `0x20`）是配方绑定的角色：

```csharp
public struct RecipeDetails
{
    public RecipeId Id;
    public string IdStr;
    public CharacterIdentifier Character; // 0x20
    public HexColor BaseColor;            // 0x21
    // ...
}
```

它用于：

- 制作/挑战 UI 的角色归属；
- `_BqA` / `_cqA` 的角色技能门槛检查；
- `RecipeDetails.Rewards` 的挑战奖励累计到哪个角色的技能等级。

它**不参与卡面材质选择**。卡面只按 `CardBaseId` / `RecipeId` 查 `CardArtMapping`。

## 2.2 角色技能等级

```csharp
public struct CharacterSkillLevels
{
    public byte Infusion;
    public byte Synesthesia;
    public byte ExpandedIotaLimit;
    public byte OutOfBoundsTolerance;
    public byte OverlapTolerance;
    public byte DisconnectionTolerance;
    public byte AugmentResolve;
}

public struct GlobalSkillLevels
{
    public byte DiscoveryBoost;
    public byte IntuitionBoost;
    public byte CardInventoryExpansion;
    public byte IotaRetrievalBoost;
    public byte IotaStackBoost;
    public byte IotaPotencyBoost;
    public byte IotaPotencyMaximization;
}
```

- `CharacterSelectLayer` 的 `_Dl` / `_el` / `_El` 是 `CharacterSkillLevels` 数组；当前 build 长度为 **5**（当前可选角色槽位）。
- `_fl` / `_Fl` 是 `GlobalSkillLevels`。
- **没有独立的技能点存档字段**：技能等级由已完成配方挑战的 `CraftingChallengeReward` 累计派生。
- 存档只保存 `RecipeSaveDataV2.challengeCompleteFlags`。
- 详细 `RewardType` 映射和计算流程见 `Recipe.md`。

## 2.3 自定义角色与配方

### 绑定现有角色（推荐）

- 直接把 `RecipeDetails.Character` 设为现有 `CharacterIdentifier`。
- 挑战奖励会累计到该角色技能等级。
- 不需要扩展角色数组或资产。

### 绑定新角色（高成本）

如果 `RecipeDetails.Character` 使用新的角色值：

1. `CharacterSelectLayer._Dl` / `_el` / `_El` 当前只有 5 个槽位，需要扩展。
2. `_KI` / `_jI` 等角色可用性/选择逻辑需要处理新角色。
3. `CharacterUniversalIconMapping` / `FullCharacterContainerAssets` / `BindDetails` 等资产需要新增。
4. 技能 UI、`GameSkillIconMapping`、`Strings.Key` 需要能显示新角色的技能页。
5. 所有按 `CharacterIdentifier` 索引的数组/字典都要检查越界和 fallback。

因此自定义 Recipe 建议只绑定现有角色；如果只是想让配方属于某个新 NPC，优先复用现有角色 ID + 自定义文本。

---

# 三个角色 / 贴图系统（不要混用）

这三个地方虽然都显示“角色”，但角色来源和总表不同：

| 场景 | 角色来源 | 立绘 / 头像总表 | 名称来源 |
|---|---|---|---|
| 主界面左侧立绘 | `GeneralSaveStateV5.SelectedCharacter` | `StandingCharacterContainerAssets.CharacterToStandingSpritePrefab` | `HubSceneAssets.CharacterToNameBacking` / `CharacterToNameColors` |
| 结算界面左侧立绘 | 当前 `EncounterDetail.PlayerCharacter`（`0x1C`） | `ResultsScene.characterContainerAssets`（`StandingCharacterContainerAssets`） | 角色名文本（`Strings` / 角色名映射） |
| Encounter 配置界面左右立绘 + 名称 | `EncounterDetail.PlayerCharacter` / `OpponentCharacter`（`0x1C` / `0x30`） | `HandSelectLayerV2.characterContainerAssets`（`StandingCharacterContainerAssets`） | `HandSelectLayerV2.leftCharacterName` / `rightCharacterName`；`characterToNameBacking` |
| 结算界面双方头像 | `EncounterDetail.PlayerCharacter` / `OpponentCharacter` | `CharacterUniversalIconMapping.characterToIcon`（`_wI`） | 角色名 / 对手名映射 |
| 卡牌所属角色头像 | `RecipeDetails.Character` | `RecipeSelectedLayerMaterials.characterIconMaterials`（`_WX`） | `characterNameBackingMaterials`（`_xX`）/ `characterTextColorPairs`（`_XX`） |

关键区别：

- **卡面大图**走 `CardArtMapping`（`RecipeId` / `CardBaseId` -> Material），和下面三套角色贴图都不混。
- 主界面立绘来源是“当前选中的可玩角色”，不是 Encounter。
- 结算界面左侧立绘来源是“当前遭遇配置的 PlayerCharacter”，不是主界面选中的角色。
- Encounter 配置界面左右两侧分别来自 `PlayerCharacter` / `OpponentCharacter`。
- 卡牌上的角色头像只来自 `RecipeDetails.Character`，与 `CardArtMapping` 的卡面 Material 无关。

## Encounter 如何确定结算界面左侧角色

链路可以整理为：

```text
当前 EncounterInstance / GameScene
  -> 当前 EncounterId
  -> EncounterDetails._amA(encounterId)
  -> EncounterDetail
       PlayerCharacter  (0x1C)  -> 结算界面左侧立绘
       OpponentCharacter(0x30)  -> 对手 / 右侧头像
       PlayerPose / PlayerOutfit / PlayerExpression / PlayerBind
       OpponentPose / OpponentOutfit / OpponentExpression / OpponentBind
  -> StandingCharacterContainerAssets.CharacterToStandingSpritePrefab[character]
  -> ResultsScene.characterContainer
```

也就是说：

- 结算界面左侧角色 = **当前 EncounterDetail.PlayerCharacter**。
- 不是 `RecipeDetails.Character`，也不是 `GeneralSaveStateV5.SelectedCharacter`。
- `PlayerCharacter` 同时决定左侧立绘、姿势、服装、表情、Bind。
- 对手头像/角色来自 `EncounterDetail.OpponentCharacter`，通过 `CharacterUniversalIconMapping` 取图标。

`EncounterDetail` 中相关字段：

```csharp
public struct EncounterDetail
{
    public CharacterIdentifier PlayerCharacter;   // 0x1C
    public CharacterPose PlayerPose;              // 0x20
    public CharacterOutfitPart PlayerOutfit;      // 0x24
    public CharacterExpression PlayerExpression;  // 0x28
    public BindType PlayerBind;                   // 0x2C
    public CharacterIdentifier OpponentCharacter; // 0x30
    public CharacterPose OpponentPose;            // 0x34
    public CharacterOutfitPart OpponentOutfit;    // 0x38
    public CharacterExpression OpponentExpression;// 0x3C
    public BindType OpponentBind;                 // 0x40
    // ...
}
```

所以如果自定义 Encounter 想让结算左侧显示某个角色，直接设置 `EncounterDetail.PlayerCharacter`（以及配套的 Pose/Outfit/Expression/Bind）即可；不需要改 `RecipeDetails.Character`。

---

# 风险与限制

1. **角色枚举是固定 byte 值**
   - 当前最大 `Tsuru = 25`。
   - 新增角色值需要同时处理所有按 `CharacterIdentifier` 索引的数组/字典。

2. **`CharacterScriptIdentifier.TryParse` 是硬编码哈希表**
   - 新增脚本角色名必须补丁或复用已有名字。
   - 不能只加枚举成员就自动识别新名字。

3. **角色资产是 GUID/prefab 引用**
   - `FullCharacterContainerAssets` 当前 25 个条目。
   - `CharacterUniversalIconMapping` 当前 26 个条目。
   - 新增独立视觉角色需要新增 prefab、图标、Bind、Outfit、高度、眨眼等资产。

4. **剧情脚本是 `.sps` 文本**
   - 由 `StreamingAssetsMapping` / `IPlatformProvider` 加载，`StoryCommandSerializer2` 解析。
   - `StoryDetails` 本身不保存角色列表。

5. **卡牌 / Reward / 技能等级相关风险见 `Recipe.md`**

---

# 待运行时验证

1. 自定义 `.sps` 文件能否通过 `StreamingAssetsMapping` / Addressables 注入并被 `TryLoadContent` 读取。
2. 自定义 `CharacterScriptIdentifier` 值在 `TryParse` 补丁后，所有角色命令是否正常。
3. `FullCharacterContainerAssets` 新增条目后，`_OmA<T>` / `_pmA<T>` 是否能正确加载。
4. `CharacterUniversalIconMapping` 数组扩展后，角色选择 UI 是否正常。
5. 卡牌材质、Reward 解锁、挑战奖励与技能等级计算见 `Recipe.md` 的待验证项。
