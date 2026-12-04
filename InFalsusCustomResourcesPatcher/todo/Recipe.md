# Card 种类 / Recipe 追加调查

本文调查两件事：

- 自定义追加 **Card 种类**（`GameData.baseCards`）
- 自定义追加 **Recipe**（`RecipeSpecificationDetails.sparseRecipes`）以及 Recipe 的**解锁/可见性**

相关文档：

- 遭遇解锁提示：`UnlockScenario.md`
- 遭遇与掉落：`Encounter.md`、`LootTable.md`
- 角色绑定 / 技能等级：`Character.md`

---

## 结论

| 目标 | 可行性 | 说明 |
|---|---|---|
| 运行时追加新 Recipe | **可行** | 扩展 `sparseRecipes`，保持 `RecipeId == 数组下标`，再调用 `OnAfterDeserialize()` |
| 运行时追加新 Card 种类 | **可行** | 扩展 `GameData.baseCards` / `baseCardIdToName`，并补 `recipeIdToBaseCardId` |
| 新 Recipe 默认可见 | **可行** | 不把 `RecipeId` 写进任何 `RewardData.RewardInfo.RecipeIds` |
| 新 Recipe 按剧情解锁 | **可行** | 把 `RecipeId` 挂到已有 `StoryIdentifier`，要求 `StoryDetails._ppA(...) & 4 != 0` |
| RecipeId 与 CardBaseId 必须相同 | **强制 / 自定义内容必须同步** | 原版有效项也是同步值；代码虽走 `recipeIdToBaseCardId` 映射，但项目规则要求自定义 Recipe 强制 `RecipeId == CardBaseId` |
| 单独的“Recipe 已解锁”存档标记 | **不存在** | `RecipeSaveStateV2` 只存制作进度，不是解锁表 |
| 通过 `RecipeBonusEffectType.RecipeUnlock` 解锁 | **不可用** | 该枚举值已 `[Obsolete]` |
| 在配方列表里显示“未解锁占位” | **不支持** | 未满足条件的 Recipe 直接不出现在列表中 |

核心结论：

1. **Recipe 是否可见不是由存档里的解锁位决定，而是每次从 `RewardData` + `StoryDetails` 重新计算的。**
2. 没有剧情映射的 Recipe 不受剧情门禁影响（仍会受 UI 过滤器影响）。
3. 有剧情映射的 Recipe，必须对应剧情状态通过 `StoryDetails._ppA(story, save) & 4`，否则完全不出现在配方列表。
4. `RecipeSaveStateV2` 只保存该 Recipe 的探索/精通/挑战进度，不保存“是否已解锁”。
5. 新 Recipe 的存档进度是**按需创建**的，不需要迁移旧存档。

### 最小可行实现

项目规则：自定义 Recipe 必须和自定义 Card 种类**强制同步**，由同一个管理类统一分配 ID、扩容和写入。

```text
1. 由统一管理类分配 newId
   - newId = max(sparseRecipes.Length, baseCards.Length, recipeIdToBaseCardId.Length)
   - 多条自定义内容按顺序使用 newId、newId+1、newId+2……
2. 同一次事务里写入两个数组：
   - sparseRecipes[newId] = 新 RecipeDetails，RecipeDetails.Id = newId
   - baseCards[newId]     = 新 CardInstance，CardInstance.CardBaseId = newId
3. 同步写入映射和名称：
   - recipeIdToBaseCardId[newId] = newId
   - baseCardIdToName[newId] = 显示名
   - DynamicStringMapping.recipeIdTypeMapping / cardNameTypeMapping
4. 同步写入美术：
   - CardArtEntry { CardBaseId = newId, RecipeId = newId, ... }
5. 调用 RecipeSpecificationDetails.OnAfterDeserialize()
6. 调用 CardArtMapping.OnAfterDeserialize()
7. 校验：
   - sparseRecipes[newId].Id == newId
   - baseCards[newId].CardBaseId == newId
   - recipeIdToBaseCardId[newId] == newId
8. 需要剧情门禁时，再改 RewardData.RewardInfo[].RecipeIds
```

不允许：

- 只加 Recipe，映射到已有 Card 种类；
- Recipe 和 Card 使用两个不同 ID；
- 由不同调用方分别扩展 `sparseRecipes` 和 `baseCards`。

具体职责划分见下文“统一管理类（强制同步）”。

---

## 核心结构

### RecipeId

```csharp
// ifapp.Game.Data
public struct RecipeId
{
    public int Value; // 0x0
}
```

- `RecipeId.IsValid` 只判断 `Value > 0`。
- 没有 16 位上限，但很多缓存数组按 `maxRecipeId + 1` 分配，ID 不要开得过大。

### RecipeDetails

```csharp
// ifapp.Game.Data.Crafting
public struct RecipeDetails // 大小 0x70 / 112 字节
{
    public RecipeId Id;                       // 0x00
    public int ChronologicalIndex;            // 0x04
    public string IdStr;                      // 0x08
    public bool IsSR;                         // 0x10
    public string Name;                       // 0x18
    public CharacterIdentifier Character;     // 0x20
    public HexColor BaseColor;                // 0x21
    public int MaxIota;                       // 0x24
    public int RecipeTier;                    // 0x28
    public RecipeCellPair[] AllSegments;      // 0x30
    public RecipeCellPair[] SafeSegments;     // 0x38
    public RecipeBonusArea[] BonusAreas;      // 0x40
    public RecipeIslandArea[] IslandAreas;    // 0x48
    public CraftingChallengeDetails[] Challenges; // 0x50
    public CraftingChallengeReward[] Rewards; // 0x58
    public CraftingChallengeSolution[] ChallengeSolutions; // 0x60
    public int ChallengeAmount;               // 0x68
}
```

### RecipeSpecificationDetails

```csharp
// ifapp.Game.Data.Crafting
public class RecipeSpecificationDetails : ScriptableObject
{
    public string CommitId;

    private IotaDetails[] sparseIotas;        // 0x20，按 IotaId 直接索引
    private RecipeDetails[] sparseRecipes;    // 0x28，按 RecipeId 直接索引

    public Dictionary<Hex, HexColor>[] RecipeIdToHexColorLookup; // 0x30
    public HashSet<Hex>[] RecipeIdToHexSafeSegments;             // 0x38

    private IotaDetails[] _YGb;               // 0x40，有效 Iota 缓存
    private RecipeDetails[] _zGb;             // 0x48，有效 Recipe 缓存
    // ...
}
```

关键点：

- `sparseRecipes` 是**按 RecipeId 直接索引**的稀疏数组。
  - `RecipeSpecificationDetails._GqA(RecipeId)` 直接读 `sparseRecipes[id]`。
  - 因此自定义 Recipe 必须满足 `sparseRecipes[newId].Id == newId`。
- `_zGb` 是 `OnAfterDeserialize()` 从 `sparseRecipes` 重新过滤出的有效 Recipe 列表，配方 UI 和可见性判断使用的是 `_zGb`。
- `RecipeIdToHexColorLookup` / `RecipeIdToHexSafeSegments` 长度是 `maxRecipeId + 1`，也由 `OnAfterDeserialize()` 重建。
- 如果 `sparseIotas` 或 `sparseRecipes` 为 null，`OnAfterDeserialize()` 内部的 `_EqA()` 会直接跳过重建。

### GameData 中的 Recipe / Card 映射

```csharp
// ifapp.Game.Data
public class GameData : ScriptableObject
{
    private CardInstance[] baseCards;          // 0x20
    private string[] baseCardIdToName;         // 0x28
    private TraitSpecification[] traits;       // 0x30
    private string[] traitIndexToName;         // 0x38
    private int[] recipeIdToBaseCardId;        // 0x40
    // ...
}
```

- `baseCards`：按 `CardBaseId` 索引的卡牌模板。
- `recipeIdToBaseCardId`：按 `RecipeId` 索引，得到该 Recipe 制作出的卡牌基础种类。
- `GameData._umA(RecipeId)` 直接返回 `recipeIdToBaseCardId[recipeId]`。
- `GameData._smA(CardBaseId)` 直接返回 `baseCards[cardBaseId]`。

制作核心 `_Df._kDA()`（0x6A3EF0）会：

1. 调用 `GameData._umA(recipe.Id)` 得到 `CardBaseId`；
2. 用 `GameData._smA(CardBaseId)` 取基础卡模板；
3. 把 Recipe 的段位、Bonus、Trait 等应用到最终 `CardInstance`。

所以：

- **Recipe 必须能通过 `recipeIdToBaseCardId` 找到合法 `CardBaseId`。**
- **`baseCards` 数组必须至少覆盖到该 `CardBaseId`。**

### RecipeId 与 CardBaseId 的实际关系

结论：**原版数据里有效 RecipeId 和 CardBaseId 是同步下标；项目规定自定义内容也必须强制同步，并由同一个管理类统一写入两个数组。**

本次 `GameData` / `RecipeSpecificationDetails` 数据实测（CommitId `007d2f88...`）：

| 数组 | 长度 | 说明 |
|---|---:|---|
| `GameData.baseCards` | 77 | 包含 `CardBaseId = 0` 的无效占位 |
| `GameData.recipeIdToBaseCardId` | 76 | 稀疏映射，无效位置填 `0` |
| `RecipeSpecificationDetails.sparseRecipes` | 73 | 只到 RecipeId 72，末尾还有空洞 |
| `CardArtMapping.cardArtEntries` | 42 | 有效条目同样是 `RecipeId == CardBaseId` |

实际数据里，**有效 Recipe 的 `recipeIdToBaseCardId[i] == i`**，例如：

```text
recipe 1  -> base 1
recipe 2  -> base 2
...
recipe 7  -> base 7
recipe 8  -> 0   // 无效占位
recipe 9  -> base 9
...
recipe 19 -> base 19
recipe 20..32 -> 0 // 无效占位
recipe 33 -> base 33
...
```

代码本身只认 `recipeIdToBaseCardId`，并不检查 `recipeId == cardBaseId`。  
但本项目**强制规定**：所有自定义 Recipe 必须满足下面的同步关系：

```text
newId
  == sparseRecipes[newId].Id
  == baseCards[newId].CardBaseId
  == recipeIdToBaseCardId[newId]
  == CardArtMapping 条目的 CardBaseId / RecipeId
```

也就是说：

- **不允许**只加 Recipe 然后映射到已有 Card 种类；
- **不允许** Recipe 和 Card 使用两个不同的 ID；
- 每个自定义 Recipe 必须同时拥有一张同 ID 的自定义 Card 种类；
- 两个数组的扩容、写入、映射、名称、美术必须由**同一个管理类**完成，禁止分散修改。

### 统一管理类（强制同步）

建议实现一个专用的 `CustomRecipeCardRegistry`（名称可调整），由它独占以下职责：

1. 计算并分配新的 `newId`；
2. 扩容并写入 `RecipeSpecificationDetails.sparseRecipes`；
3. 扩容并写入 `GameData.baseCards`；
4. 扩容并写入 `GameData.baseCardIdToName`；
5. 写入 `GameData.recipeIdToBaseCardId[newId] = newId`；
6. 写入 `DynamicStringMapping.recipeIdTypeMapping` / `cardNameTypeMapping`；
7. 写入 `CardArtMapping.cardArtEntries`（同一条目同时带 `CardBaseId = newId` 和 `RecipeId = newId`）；
8. 调用 `RecipeSpecificationDetails.OnAfterDeserialize()`；
9. 调用 `CardArtMapping.OnAfterDeserialize()`；
10. 做同步校验，失败则整体回滚或拒绝注入；
11. 记录原版边界 / asset 指针 / 已注入状态，避免重复追加，并支持 Asset 重载后重新注入（参考 `TraitIdRegistry` 的做法）。

伪代码：

```csharp
public sealed class CustomRecipeCardRegistry
{
    private readonly List<CustomRecipeCardDefinition> _definitions = new();
    private int _nextId;
    private int _firstCustomId;
    private int _baseRecipeLength;
    private int _baseCardLength;
    private bool _applied;

    public void Apply()
    {
        if (_applied)
            return; // Asset 重载后由外部 ResetApplyState() 重置

        var spec = ResourcesUtil.RecipeSpecificationDetails;
        var gameData = ResourcesUtil.GameData;

        // 只在第一次注入时记录原版边界；asset 重载后重新记录。
        _baseRecipeLength = spec.sparseRecipes.Length;
        _baseCardLength = gameData.baseCards.Length;

        // 强制同步：新 ID 必须同时超过三个数组的当前长度。
        _nextId = Math.Max(
            _baseRecipeLength,
            Math.Max(_baseCardLength, gameData.recipeIdToBaseCardId.Length));

        _firstCustomId = _nextId;
        int count = _definitions.Count;
        int newRecipeLength = _nextId + count;
        int newCardLength = _nextId + count;

        var newRecipes = ResizeRecipes(spec.sparseRecipes, newRecipeLength);
        var newCards = ResizeBaseCards(gameData.baseCards, newCardLength);
        var newMap = ResizeIntArray(gameData.recipeIdToBaseCardId, newRecipeLength);
        var newNames = ResizeStringArray(gameData.baseCardIdToName, newCardLength);

        foreach (var def in _definitions)
        {
            int id = _nextId++;

            // 1) Recipe
            newRecipes[id] = BuildRecipe(def, id);

            // 2) Card
            newCards[id] = BuildBaseCard(def, id);

            // 3) 强制同步映射
            newMap[id] = id;
            newNames[id] = def.DisplayName;

            // 4) 名称 / 美术
            AddRecipeText(id, def);
            AddBaseCardText(id, def);
            AddCardArt(id, def);
        }

        spec.sparseRecipes = newRecipes;
        gameData.baseCards = newCards;
        gameData.recipeIdToBaseCardId = newMap;
        gameData.baseCardIdToName = newNames;

        spec.OnAfterDeserialize();
        DataAccess._LAb.OnAfterDeserialize();

        Validate();
        _applied = true;
    }

    private void Validate()
    {
        var spec = ResourcesUtil.RecipeSpecificationDetails;
        var gameData = ResourcesUtil.GameData;

        for (int id = _firstCustomId; id < _nextId; id++)
        {
            if (spec.sparseRecipes[id].Id.Value != id)
                throw new InvalidOperationException($"RecipeId 不同步: {id}");

            if (gameData.baseCards[id].CardBaseId != id)
                throw new InvalidOperationException($"CardBaseId 不同步: {id}");

            if (gameData.baseCards[id].CardColorType == CardColorType.Colorless)
                throw new InvalidOperationException($"自定义 Card 颜色无效: {id}");

            if (gameData.recipeIdToBaseCardId[id] != id)
                throw new InvalidOperationException($"Recipe->Card 映射不同步: {id}");
        }
    }
}
```

这样同步关系由代码结构保证，而不是靠调用方自觉：

- 调用方只注册 `CustomRecipeCardDefinition`；
- 不允许外部直接改 `sparseRecipes` / `baseCards` / `recipeIdToBaseCardId`；
- 所有 ID 分配都在同一个类里完成。

### 扩容与空洞

- `sparseRecipes` 当前长度 73，`baseCards` 当前长度 77，`recipeIdToBaseCardId` 当前长度 76。
- 强制同步时，新 ID 从 `max(三者长度)` 开始，例如当前是 77。
- 扩展 `sparseRecipes` 到 78 时，73..76 是空洞：
  - `RecipeDetails.Id` 保持 0（无效），不要填成自定义内容；
  - `baseCards` 在 73..76 本来就是无效占位；
  - `recipeIdToBaseCardId` 在 73..76 保持 0。
- 新内容写在 `newId = 77`，三个位置全部写 77。
- 多个自定义条目按顺序分配 77、78、79……，保证同一批次内也同步。

**不能只扩展 `sparseRecipes`，也不能只写 `recipeIdToBaseCardId`。**  
三个数组 + 名称 + 美术必须在同一个事务里一起写，任何一个失败都不要留下半成品。

---

## Recipe 的解锁 / 可见性

### 实际可见性判断

`RecipeSpecificationDetails._HqA()`（0x4D51F0）负责构建配方列表。它会先调用 `_NH._zoA(HashSet<RecipeId>)`（0x4CE820）得到“当前可用 Recipe 集合”。

`_NH._zoA` 的伪代码：

```csharp
foreach (RecipeDetails recipe in RecipeSpecificationDetails.Recipes)
{
    // RewardData._heb: RecipeId -> StoryIdentifier
    if (RewardData._heb.TryGetValue(recipe.Id, out StoryIdentifier story))
    {
        // 必须通过剧情状态检查，bit 4 通常表示剧情已可进入/已完成
        if ((StoryDetails._ppA(story, saveManager) & 4) == 0)
            continue; // 不在可用集合中
    }

    available.Add(recipe.Id);
}
```

随后 `_HqA` 只把满足以下条件的 Recipe 加入列表：

1. `recipe.Id` 在 `available` 集合中；
2. 通过 `RecipeFilterParameters._BNA(recipe, saveData)` 过滤器。

因此：

- **没有 `RewardData` 映射**：Recipe 始终可见（只要过滤器允许）。
- **有 `RewardData` 映射**：Recipe 是否可见完全取决于对应剧情节点。
- 剧情未解锁时，Recipe **直接隐藏**，不会显示锁图标或占位。

### `RewardData` 映射

`RewardInfo`：

```csharp
public struct RewardInfo
{
    public StoryIdentifier StoryIdentifier; // 0x00
    public SongId[] SongIds;                // 0x08
    public RecipeId[] RecipeIds;            // 0x10
    public EncounterId[] EncounterIds;      // 0x18
}
```

`RewardData.OnAfterDeserialize()` 会重建：

- `StoryIdentifier -> RewardInfo`
- `SongId -> StoryIdentifier`
- `RecipeId -> StoryIdentifier`  ← Recipe 可见性使用这一张
- `EncounterId -> StoryIdentifier`
- `StoryIdentifier -> EncounterId`

要按剧情解锁自定义 Recipe：

1. 找到目标 `StoryIdentifier` 对应的 `RewardInfo`；
2. 把自定义 `RecipeId` 追加到 `RewardInfo.RecipeIds`；
3. 调用 `RewardData.OnAfterDeserialize()` 重建缓存。

```csharp
var reward = DataAccess._iAb; // RewardData
// 修改 RewardInfo[].RecipeIds
reward.OnAfterDeserialize();
```

注意：

- 把 `RecipeId` 挂到 `RewardInfo` 只是建立“门禁关系”，**不会自动解锁剧情**；剧情解锁仍由 `StoryDetails` / `StoryState` 驱动。
- 只能复用已有 `StoryIdentifier`，或者先完成真正的新剧情节点调查。
- 如果 `StoryIdentifier` 在 `StoryDetails` 中不存在，`_ppA` 很可能返回 0，Recipe 会永远隐藏。
- 剧情解锁本身详见 `UnlockScenario.md`。

### 没有单独的“Recipe 解锁位”

证据：

- `RecipeSaveStateV2` 只有 `Dictionary<RecipeId, RecipeSaveDataV2>`，没有 `unlocked` 字段。
- `RecipeSaveDataV2` 只有探索、挑战、精通、直觉等进度，没有解锁标记。
- `RecipeBonusEffectType.RecipeUnlock = 14` 已标记 `[Obsolete]`。
- `SingleTimeGrant` 中与制作相关的旧枚举也已 `[Obsolete("Unused")]`。
- `_NH._zoA` 只从 `RewardData` + `StoryDetails` 计算，不读取任何 Recipe 解锁集合。

所以，**不存在“把某 Recipe 标记为已解锁”的存档 API**。  
要么让它默认可见，要么把它挂到剧情映射上。

### 角色技能等级不是“解锁”，但会影响制作

`RecipeDetails._BqA()` / `_cqA()` 会检查 `CharacterSkillLevels`：

- `_cqA(skillLevel, character, color, tier)` 判断角色该颜色/等级是否足够。
- `_BqA(recipe, skillLevels, index)` 被 `ChallengeContainerRow._QC()` 使用，决定挑战是否可用。
- `CraftingLayer` / `IotaScrollAreaContainer` 也会用 `_cqA` 判断颜色/段位是否可用。

这属于**角色成长门槛**，不是配方列表的解锁条件。  
自定义 Recipe 如果改了 `RecipeTier`、`BaseColor` 或 `Character`，需要确认对应角色技能等级下仍能正常制作。

### 存档中的 Recipe 状态

- `GeneralSaveStateV5.LastSelectedRecipeId`（0x48）保存上次选中的 Recipe。
  - `_NH._BoA(RecipeId)` 写入。
  - `_NH._coA()` 读取。
- `RecipeSaveStateV2` 按 `RecipeId` 保存制作进度。
  - `_NH._qoA(RecipeDetails)` 取进度；不存在时用 `RecipeSaveDataV2.SetupAsDefault()` 创建并 `AddOrUpdate`。
  - `_NH._roA(RecipeDetails, RecipeSaveDataV2)` 写回。
- `_HqA()` 在构建列表时会先对**每个有效 Recipe** 调用 `_qoA()`，再执行过滤/可见性判断。因此即使是剧情未解锁、列表中不可见的 Recipe，也可能已经被写入一份默认 `RecipeSaveStateV2` 进度。
- 旧存档没有自定义 Recipe 的进度时，首次构建配方列表就会自动创建默认进度。
- 删除自定义 Recipe 后，旧存档里可能残留字典 key 或 `LastSelectedRecipeId`，需要实测是否安全。

---

## 卡牌材质与角色贴图映射

### 结论

先区分四件事，避免把“卡面贴图”和“卡牌隶属角色”混在一起：

| 显示内容 | 数据来源 | 总表 |
|---|---|---|
| 卡面大图 / 小图 | `RecipeId` / `CardBaseId` | `CardArtMapping` -> `Material` |
| 卡牌所属角色头像 | `RecipeDetails.Character` | `RecipeSelectedLayerMaterials.characterIconMaterials` |
| 主界面 / 结算左侧立绘 | 主界面选中角色 / `EncounterDetail.PlayerCharacter` | `StandingCharacterContainerAssets` |
| Encounter 左右立绘 / 双方头像 | `EncounterDetail.PlayerCharacter` / `OpponentCharacter` | `StandingCharacterContainerAssets` / `CharacterUniversalIconMapping` |

**卡面大图不会根据 `RecipeDetails.Character` 或 `CharacterIdentifier` 动态查找角色贴图。**

运行时只根据下面两个键查 `CardArtMapping`：

```text
CardBaseId  ->  Material / MaterialSmall
RecipeId    ->  Material / MaterialSmall
```

`RecipeDetails.Character` 只用于制作/技能归属，以及卡牌上的角色头像，不参与卡面大图材质选择。

### CardArtMapping

```csharp
public class CardArtMapping : ScriptableObject
{
    public CardArtEntry[] cardArtEntries;
    public AssetReferenceT<Material> fallbackArtMaterial;
    public AssetReferenceT<Material> fallbackArtSmallMaterial;

    // 运行时字典
    private Dictionary<int, AssetReferenceT<Material>>      _YzA; // CardBaseId -> Material
    private Dictionary<RecipeId, AssetReferenceT<Material>> _zzA; // RecipeId   -> Material
    private Dictionary<int, AssetReferenceT<Material>>      _ZzA; // CardBaseId -> MaterialSmall
    private Dictionary<RecipeId, AssetReferenceT<Material>> _aZA; // RecipeId   -> MaterialSmall
}
```

`CardArtEntry`：

```csharp
public struct CardArtEntry
{
    public int CardBaseId;
    public RecipeId RecipeId;
    public AssetReferenceT<Material> Material;
    public AssetReferenceT<Material> MaterialSmall;
}
```

构建逻辑：

- `CardBaseId >= 0` 时写入 `CardBaseId -> Material` 字典；
- `RecipeId != Invalid` 时写入 `RecipeId -> Material` 字典；
- 同一个条目可以同时提供两个键；
- `CardBaseId < 0` / `RecipeId` 无效时只跳过对应键。

### 实际调用点

| 调用 | 用途 |
|---|---|
| `CardArtMapping._MlA(RecipeId)` | 配方大卡 / `RecipeCard` |
| `CardArtMapping._NlA(RecipeId)` | 配方小卡 / 小材质 |
| `CardArtMapping._mlA(CardBaseId)` | 卡牌库存 / 战斗卡面 |
| `CardArtMapping._nlA(CardBaseId)` | 卡牌库存 / 战斗小材质 |

`RecipeCard._yL()` 中可以看到：

```csharp
var materialRef = CardArtMapping._MlA(recipe.Id); // 只传 RecipeId
```

没有传 `recipe.Character`，也没有按角色查贴图。

`_MlA` / `_mlA` 找不到条目时返回：

```text
fallbackArtMaterial
fallbackArtSmallMaterial
```

因此缺卡面不会空引用崩溃，但会显示 fallback。

### 卡牌角色 -> 角色图标 / 名字材质

除了卡面大图，配方卡还会显示“角色头像 / 角色名背板”。这条链路才是按 `RecipeDetails.Character` 查的：

```csharp
public class RecipeSelectedLayerMaterials : ScriptableObject
{
    public Material[] characterIconMaterials;          // 5
    public Material[] characterNameBackingMaterials;   // 5
    public ColorPair[] characterTextColorPairs;        // 5

    public Material _WX(CharacterIdentifier id);       // characterIconMaterials
    public Material _xX(CharacterIdentifier id);       // characterNameBackingMaterials
    public ColorPair _XX(CharacterIdentifier id);      // characterTextColorPairs
}
```

本次数据中这三个数组长度都是 **5**。

查询逻辑：

```csharp
// _xX / _WX 内部会先检查：
if (!(_ulA(character) /* character <= 4 */))
    return null;

return characterIconMaterials[(int)character];
```

`CenterRecipeCardContainer._Cu()` 中可以看到：

```csharp
var cardArt = CardArtMapping._MlA(recipe.Id);          // 卡面大图
var charIcon = recipeSelectedLayerMaterials._WX(recipe.Character); // 角色头像
var charName = recipeSelectedLayerMaterials._xX(recipe.Character); // 角色名背板
```

所以配方卡是**两条独立映射**：

```text
卡面大图：
RecipeId -> CardArtMapping -> Material

角色头像 / 名字：
RecipeDetails.Character -> RecipeSelectedLayerMaterials.characterIconMaterials[character]
                        -> characterNameBackingMaterials[character]
                        -> characterTextColorPairs[character]
```

`character <= 4` 才会返回材质；自定义角色 ID 大于 4 时，角色头像/名字材质会返回 `null`，UI 可能不显示或走 fallback。

### 角色贴图资源本身

角色立绘/模型贴图走的是另一条链路：

```csharp
public class CharacterOutfitAssetMappingDetails : ScriptableObject
{
    public CharacterPose[] Pose;
    public CharacterOutfitPart[] OutfitPart;
    public AssetReferenceT<Texture2D>[] BodyRef;
}
```

`_vlA(CharacterPose pose, CharacterOutfitPart outfitPart, out int index)` 用来在 `Pose` / `OutfitPart` 组合中定位 `BodyRef` 的贴图资源。

其他相关资产：

- `FullCharacterContainerAssets`：`CharacterIdentifier -> 角色 prefab`
- `CharacterUniversalIconMapping`：`CharacterIdentifier -> 角色图标`
- `CharacterHeightOffsetDetails` / `CharacterPreventBlinkingMap`

这些资源主要供 **剧情里的站立角色 / 角色容器 / 角色选择 UI** 使用。  
卡牌 UI 不走 `CharacterOutfitAssetMappingDetails`，而是直接使用 `CardArtMapping` 里预制的 `Material`。

也就是说：

```text
角色贴图资源
  -> 离线制作成卡面 Material
  -> 放进 CardArtMapping
  -> 运行时只按 CardBaseId / RecipeId 取 Material
```

没有运行时的“角色 ID -> 卡面贴图”自动解析。

### 自定义卡牌的贴图

如果要给自定义卡牌做新卡面：

1. 准备一个 `Material`（以及可选的 `MaterialSmall`）。
2. 在 `CardArtMapping.cardArtEntries` 追加条目：
   ```csharp
   new CardArtEntry
   {
       CardBaseId = customBaseId,   // 可选，-1 表示不按基础卡映射
       RecipeId = new RecipeId(customRecipeId), // 可选，Invalid 表示不按 Recipe 映射
       Material = customMaterial,
       MaterialSmall = customMaterialSmall,
   }
   ```
3. 调用 `CardArtMapping.OnAfterDeserialize()` 重建字典。
4. 如果 Material 想使用某个角色贴图，需要自己创建 Material / 引用对应 Texture；游戏不会根据 `RecipeDetails.Character` 自动替换。

---

## Recipe 挑战奖励与技能等级

### 结论

**没有独立的“技能点”存档字段。**  
角色/全局技能等级由**已完成 Recipe 挑战的奖励累计计算**，存档只保存挑战完成标记。

### 数据结构

`RecipeDetails`：

```csharp
public CraftingChallengeDetails[] Challenges;
public CraftingChallengeReward[] Rewards;
public CraftingChallengeSolution[] ChallengeSolutions;
public int ChallengeAmount;
```

`CraftingChallengeReward`：

```csharp
public struct CraftingChallengeReward
{
    public int ChallengeIndex; // 对应 Challenges[].ChallengeIndex
    public _ei RewardType;     // 技能类型
    public int Amount;         // 增加量
}
```

`RecipeSaveDataV2`：

```csharp
private int challengeCompleteFlags;
public bool GetChallengeComplete(RecipeDetails recipe, int index);
public void SetChallengeComplete(RecipeDetails recipe, int index, bool value);
```

### 计算流程

`_HqA` 构建 Recipe 列表后，`_zh` 在构建技能数据时会：

```csharp
foreach (var recipe in recipes)
{
    foreach (var challenge in recipe.Challenges)
    {
        if (!saveData.GetChallengeComplete(recipe, challenge.ChallengeIndex))
            continue;

        foreach (var reward in recipe.Rewards)
        {
            if (reward.ChallengeIndex != challenge.ChallengeIndex)
                continue;

            switch (reward.RewardType)
            {
                case 2..7:
                    characterLevels[recipe.Character].Field(reward.RewardType - 2) += reward.Amount;
                    break;
                case 15:
                    characterLevels[recipe.Character].AugmentResolve += reward.Amount;
                    break;
                case 8..14:
                    globalLevels.Field(reward.RewardType - 8) += reward.Amount;
                    break;
            }
        }
    }
}
```

核心函数：

```text
_zh._fnA()   // 0x4B3600
_zh._gnA()   // 0x4B38C0
_zh._GnA()   // 0x4B30B0
```

`RecipeSaveDataV2.GetChallengeComplete` 就是按 `challengeCompleteFlags` 查位。

### RewardType 映射

`CraftingChallengeReward.RewardType` 是 `_ei` 枚举（16 个值）：

| RewardType | 目标 |
|---:|---|
| 0, 1 | 无 |
| 2 | `CharacterSkillLevels.Infusion` |
| 3 | `CharacterSkillLevels.Synesthesia` |
| 4 | `CharacterSkillLevels.ExpandedIotaLimit` |
| 5 | `CharacterSkillLevels.OutOfBoundsTolerance` |
| 6 | `CharacterSkillLevels.OverlapTolerance` |
| 7 | `CharacterSkillLevels.DisconnectionTolerance` |
| 15 | `CharacterSkillLevels.AugmentResolve` |
| 8 | `GlobalSkillLevels.DiscoveryBoost` |
| 9 | `GlobalSkillLevels.IntuitionBoost` |
| 10 | `GlobalSkillLevels.CardInventoryExpansion` |
| 11 | `GlobalSkillLevels.IotaRetrievalBoost` |
| 12 | `GlobalSkillLevels.IotaStackBoost` |
| 13 | `GlobalSkillLevels.IotaPotencyBoost` |
| 14 | `GlobalSkillLevels.IotaPotencyMaximization` |

### 对自定义 Recipe 的影响

- 自定义 Recipe 通过 `Rewards` 配置技能奖励；完成对应挑战后，等级会累计到 `RecipeDetails.Character` 指向的角色。
- 如果 `Character` 是现有角色，奖励进入该角色的技能页。
- 如果 `Character` 是新值，需要同时扩展 `CharacterSelectLayer` 的技能槽位/UI/资产，否则可能越界或无法显示。
- 删除/修改 Recipe 或 Rewards 会改变重新计算出的技能等级；旧存档只保留挑战完成标记。
- 复用旧 `RecipeId` 会继承旧挑战完成状态。

---

## 自定义追加 Recipe

### 推荐做法

由统一管理类分配 `newId`，然后在 `sparseRecipes[newId]` 写入 Recipe。  
注意 `newId` 不是简单取 `sparseRecipes.Length`，而是三个数组长度的最大值（强制同步）。

```csharp
var spec = ResourcesUtil.RecipeSpecificationDetails;
var oldRecipes = spec.sparseRecipes;

// newId 由统一管理类分配，必须同时用作 RecipeId 和 CardBaseId
int newId = _nextId;
var newRecipes = new Il2CppReferenceArray<RecipeDetails>(newId + 1);

for (int i = 0; i < oldRecipes.Length; i++)
    newRecipes[i] = oldRecipes[i];

RecipeDetails template = oldRecipes[templateRecipeId];

// RecipeDetails 是 boxed 值类型，建议 new 一个再逐字段复制，
// 不要直接修改模板元素，否则会改到原 Recipe。
var custom = new RecipeDetails
{
    Id = new RecipeId(newId),
    ChronologicalIndex = 10000 + newId,
    IdStr = "custom-recipe-" + newId,
    IsSR = template.IsSR,
    Name = "Custom Recipe",
    Character = template.Character,
    BaseColor = template.BaseColor,
    MaxIota = template.MaxIota,
    RecipeTier = template.RecipeTier,
    AllSegments = template.AllSegments,       // 可以直接共享只读模板数组
    SafeSegments = template.SafeSegments,
    BonusAreas = template.BonusAreas,
    IslandAreas = template.IslandAreas,
    Challenges = template.Challenges,
    Rewards = template.Rewards,
    ChallengeSolutions = template.ChallengeSolutions,
    ChallengeAmount = template.ChallengeAmount,
};

newRecipes[newId] = custom;
spec.sparseRecipes = newRecipes;
spec.OnAfterDeserialize(); // 必须调用，重建 _zGb / 查找表
```

### Recipe 字段要求

| 字段 | 要求 |
|---|---|
| `Id` | `> 0`，且等于 `sparseRecipes` 下标 |
| `IdStr` | 唯一、非空，`_hqA(string)` 用它反查 Recipe |
| `Name` | 建议填写，至少作为可读名称 |
| `Character` | 合法 `CharacterIdentifier` |
| `BaseColor` | 合法 `HexColor`，影响过滤/技能门槛 |
| `MaxIota` | 合理值 |
| `RecipeTier` | 影响过滤、技能门槛、UI 显示 |
| `AllSegments` | **不能为 null**，默认存档进度会读取 |
| `SafeSegments` | **不能为 null** |
| `BonusAreas` / `IslandAreas` | 建议非 null，空数组也可 |
| `Challenges` / `Rewards` / `ChallengeSolutions` | 建议非 null |
| `ChallengeAmount` | 与挑战数组匹配 |

最安全的做法是**直接克隆现有 Recipe 的数组**，不要自己构造空的 null。

### 与 Card 的映射

```csharp
var gameData = ResourcesUtil.GameData;

// 强制同步：newId 同时作为 RecipeId 和 CardBaseId
if (gameData.recipeIdToBaseCardId.Length <= newId)
{
    var oldMap = gameData.recipeIdToBaseCardId;
    var newMap = new Il2CppStructArray<int>(newId + 1);
    for (int i = 0; i < oldMap.Length; i++)
        newMap[i] = oldMap[i];
    gameData.recipeIdToBaseCardId = newMap;
}

gameData.recipeIdToBaseCardId[newId] = newId;
```

- `recipeIdToBaseCardId` 必须覆盖到 `newId`，否则 `_umA` 会越界。
- 强制同步：映射值必须是 `newId`，不能是其他 CardBaseId。
- `baseCards[newId]` 必须已经存在且 `CardBaseId == newId`。
- 不允许“新 Recipe 产出已有卡种类”；如果确实想复用外观，应该克隆一张新 Card 种类到 `newId`。

### 名称 / 美术

Recipe 名称：

```csharp
var mapping = ResourcesUtil.DynamicStringMapping;
mapping.recipeIdTypeMapping.AddOrSet(
    new RecipeId(newId),
    "custom-recipe-" + newId,
    DynamicStringMappingHelper.CreateLocalizedTextInstance("自定义配方"));
```

- `DynamicStringTypeFlags.RecipeName = 16`，使用 `recipeIdTypeMapping`。
- 不补映射会显示 `Missing String Mapping` 或空文本。

Recipe / 卡面美术：

```csharp
var art = DataAccess._LAb; // CardArtMapping
// 扩展 art.cardArtEntries，追加 CardArtEntry
// 然后调用：
art.OnAfterDeserialize();
```

`CardArtEntry`：

```csharp
public struct CardArtEntry
{
    public int CardBaseId;      // >= 0 时按基础卡映射
    public RecipeId RecipeId;   // 有效时按 Recipe 映射
    public AssetReferenceT<Material> Material;
    public AssetReferenceT<Material> MaterialSmall;
}
```

- `CardBaseId < 0` 表示不按基础卡映射。
- `RecipeId` 无效表示不按 Recipe 映射。
- 找不到条目时会使用 `fallbackArtMaterial` / `fallbackArtSmallMaterial`，不会崩，但会显示占位美术。

---

## 自定义追加 Card 种类

Card 种类由 `GameData.baseCards` 决定。`CardInstance` 是 64 字节 Explicit Layout 结构。

### 关键规则

- `CardBaseId` 必须等于 `baseCards` 下标。
- `CardInstance.IsValid()` = `CardBaseId > 0 && CardColorType != Colorless`。
- `baseCards` 是 `Il2CppStructArray<CardInstance>`，可以直接扩容。
- `baseCardIdToName` 必须同步扩展到相同长度。
- 新卡名称使用 `DynamicStringMapping.cardNameTypeMapping`（int key）。
- 新卡美术使用 `CardArtMapping`（`CardBaseId >= 0` 的条目）。
- **强制同步：`newBaseId` 必须等于对应 Recipe 的 `newRecipeId`。**
  - 不允许 Recipe 和 Card 使用两个不同 ID；
  - `CardArtMapping` 条目同时写入 `CardBaseId = newBaseId` 和 `RecipeId = newBaseId`。

### 推荐做法

```csharp
var gameData = ResourcesUtil.GameData;
var oldCards = gameData.baseCards;

// 强制同步：newBaseId 必须由统一管理类分配，并等于 Recipe 的 newId。
int newBaseId = newId;
var newCards = new Il2CppStructArray<CardInstance>(newBaseId + 1);

for (int i = 0; i < oldCards.Length; i++)
    newCards[i] = oldCards[i];

CardInstance template = oldCards[templateBaseCardId];

// 复制模板后逐字段改，注意 CardInstance 是 Explicit Layout，
// 不要整体写入与 fixed buffer 重叠的嵌套结构。
CardInstance custom = template;
custom.CardId = 0;
custom.CardBaseId = newBaseId;
custom.TierIndex = template.TierIndex;
custom.IsSR = template.IsSR;
custom.CardColorType = template.CardColorType; // 不能是 Colorless
custom.BasePower = 100;
custom.BaseFortitude = 100;
custom.BaseRangeOffsetStart = template.BaseRangeOffsetStart;
custom.BaseRangeOffsetEnd = template.BaseRangeOffsetEnd;
custom.TraitSlotType1 = template.TraitSlotType1;
custom.TraitSlotType2 = template.TraitSlotType2;
custom.TraitSlotType3 = template.TraitSlotType3;
custom.TraitId1 = template.TraitId1;
custom.TraitId2 = template.TraitId2;
custom.TraitId3 = template.TraitId3;
custom.SecondsSinceEpochUtc = 0;

newCards[newBaseId] = custom;
gameData.baseCards = newCards;
```

名称数组：

```csharp
var oldNames = gameData.baseCardIdToName;
var newNames = new Il2CppStringArray(Math.Max(oldNames.Length, newBaseId + 1));
for (int i = 0; i < oldNames.Length; i++)
    newNames[i] = oldNames[i];
newNames[newBaseId] = "Custom Card";
gameData.baseCardIdToName = newNames;
```

动态名称：

```csharp
ResourcesUtil.DynamicStringMapping.cardNameTypeMapping.AddOrSet(
    newBaseId,
    "custom-card-" + newBaseId,
    DynamicStringMappingHelper.CreateLocalizedTextInstance("自定义卡牌"));
```

卡面美术：

```csharp
// 强制同步：同一个条目同时写 CardBaseId 和 RecipeId
// CardArtEntry { CardBaseId = newBaseId, RecipeId = new RecipeId(newBaseId), ... }
art.OnAfterDeserialize();
```

### 新存档与旧存档

`CardInventory.CreateDefault()` 会遍历 `GameData.baseCards`，把所有基础卡都以 `BasePower = BaseFortitude = 100` 加入新存档。

因此：

- **新存档**：只要在创建存档前完成注入，自定义 Card 种类会自动成为初始卡。
- **旧存档**：不会自动追加新基础卡。如果希望旧存档也拥有，需要显式调用 `CardInventory.Add()` 发放。
- 如果不想让自定义 Card 成为初始卡，就不要把它放进 `baseCards`；但 Recipe 的 `recipeIdToBaseCardId` 仍需要一个合法的基础卡目标。

> 这也意味着：Card 种类本身没有“解锁位”。基础卡是全量发放的，Recipe 才是制作/进度系统。

---

## 推荐注入顺序

1. 等 `AssetLoad` 完成（`GameData` / `RecipeSpecificationDetails` / `CardArtMapping` / `DynamicStringMapping` 已加载）。
2. 调用统一管理类 `Apply()`，由它一次性完成：
   - 分配同步的 `newId`；
   - 扩容 `GameData.baseCards` / `baseCardIdToName`；
   - 扩容 `GameData.recipeIdToBaseCardId`；
   - 扩容 `RecipeSpecificationDetails.sparseRecipes`；
   - 写入 `recipeIdToBaseCardId[newId] = newId`；
   - 写入 `CardArtMapping.cardArtEntries`（`CardBaseId` 和 `RecipeId` 都是 `newId`）；
   - 写入 `DynamicStringMapping` 的 RecipeName / CardName / 插画师名。
3. 调用 `RecipeSpecificationDetails.OnAfterDeserialize()`。
4. 调用 `CardArtMapping.OnAfterDeserialize()`。
5. 如需剧情解锁：修改 `RewardData.RewardInfo[].RecipeIds`，调用 `RewardData.OnAfterDeserialize()`。
6. 执行同步校验（`RecipeId == CardBaseId == recipeIdToBaseCardId[id]`）。
7. 进入 / 重开 `RecipeScene`，让 UI 重新构建列表。

**不要把这些步骤拆到多个调用方。**  
`sparseRecipes` 和 `baseCards` 的扩容必须由同一个管理类在同一个事务里完成，否则很容易出现只加了一半、ID 错位或映射为 0 的情况。

每次 Asset 重新加载后都需要重新注入。

---

## 风险与限制

1. **`RecipeId` 必须等于 `sparseRecipes` 下标**
   - `_GqA(RecipeId)` 是直接下标访问，不是按 `Id` 搜索。
   - 只能追加，不能中间插入。

2. **`IdStr` 必须唯一**
   - `_hqA(string, out RecipeId)` 会在有效 Recipe 缓存中按 `IdStr` 查找。
   - 空字符串或重复值可能导致查找失败/取错。

3. **`sparseRecipes` / `sparseIotas` 不能为 null**
   - `OnAfterDeserialize()` 只有在两者都非 null 时才重建缓存。
   - 如果 `sparseIotas` 意外为 null，新 Recipe 不会进入 `_zGb`。

4. **`OnAfterDeserialize()` 必须手动调用**
   - 直接改 `sparseRecipes` 不重建 `_zGb`，配方列表仍使用旧缓存。
   - 同理，`CardArtMapping` / `RewardData` / `DynamicStringMapping` 都有各自缓存。

5. **Recipe 数组长度是 `maxId + 1`**
   - 新 ID 不要开得过大，否则 `RecipeIdToHexColorLookup` 等数组会浪费大量内存。
   - 强制同步时使用 `max(sparseRecipes.Length, baseCards.Length, recipeIdToBaseCardId.Length)`。

6. **`recipeIdToBaseCardId` 必须覆盖新 ID**
   - 否则 `GameData._umA` 越界。
   - 强制同步下映射值必须是 `newId`，不能是其他 `CardBaseId`。

7. **`baseCards` 必须覆盖目标 `CardBaseId`**
   - 否则 `GameData._smA` 越界。
   - 自定义 `CardInstance.CardBaseId` 必须等于 `newId`，颜色不能是 `Colorless`。

8. **禁止分开管理 Recipe 和 Card**
   - 不允许一个调用方扩 `sparseRecipes`，另一个调用方扩 `baseCards`。
   - 必须由同一个管理类统一分配 `newId` 并写入两个数组。
   - 否则很容易出现 `RecipeId != CardBaseId`、映射为 0 或半成品注入。

9. **Recipe 里的数组不能为 null**
   - `RecipeSaveDataV2.SetupAsDefault()` 会读取段位数据。
   - 最安全的是克隆现有 Recipe 的数组。

10. **旧存档不会自动获得新基础卡**
   - 新存档由 `CardInventory.CreateDefault()` 全量发放。
   - 旧存档需要手动 `CardInventory.Add()`。

11. **删除自定义 Recipe 后的残留**
    - 旧存档可能残留 `RecipeSaveStateV2` 的字典 key。
    - `LastSelectedRecipeId` 也可能指向已删除 ID，需要运行时验证是否会安全回退。

12. **不补文本/美术不会崩，但会显示 fallback**
    - `CardArtMapping` 有 fallback 材质。
    - `DynamicStringMapping` 缺映射会显示 `Missing String Mapping`。
    - `baseCardIdToName` 缺项可能导致 UI 越界，建议同步扩展。

13. **角色技能门槛**
    - `RecipeTier` / `BaseColor` / `Character` 会参与 `_cqA` / `_BqA` 检查。
    - 改这些字段后要确认对应角色技能等级下仍可正常制作。

14. **自定义条目顺序必须稳定**
    - 强制同步下 ID 由统一管理类的分配顺序决定。
    - 如果中间插入/删除自定义条目，后续 ID 会整体漂移，旧存档的 `LastSelectedRecipeId` 和 `RecipeSaveStateV2` key 可能指向错误内容。
    - 建议按配置中的稳定 Key 分配固定顺序，或在条目定义里显式指定稳定的自定义 ID 段。

---

## 待运行时验证

1. 注入后自定义 Recipe/Card 的 `Id` / `CardBaseId` / `recipeIdToBaseCardId` 是否始终同步。
2. `OnAfterDeserialize()` 后 `RecipeScene` 是否立即看到新 Recipe，还是必须重开场景。
3. 新 Recipe 第一次打开时，`RecipeSaveStateV2` 是否会自动创建默认进度。
4. 新 Recipe 产出卡牌时，`recipeIdToBaseCardId` 映射是否被正确使用。
5. 自定义 `baseCards` 是否会在新存档中自动成为初始卡。
6. 旧存档添加新基础卡后，`CardInventory.Add()` 的 CardId 分配和 UI 显示是否正常。
7. 删除自定义 Recipe 后，旧存档的 `RecipeSaveStateV2` / `LastSelectedRecipeId` 是否安全。
8. `RewardData` 中挂到不存在的 `StoryIdentifier` 时，`_ppA` 是否安全返回 0。
9. `CardArtMapping` 中 RecipeId 条目和 CardBaseId 条目的优先级。
10. Asset 重新加载后，注入的 Recipe / Card / 文本 / 美术是否全部丢失，需要重新注入。
