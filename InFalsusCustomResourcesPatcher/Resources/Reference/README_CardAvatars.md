# CardAvatars

卡牌界面角色头像替换。

```text
CardAvatars/
├─ Nia.txt
├─ Nia.png
├─ Mei.txt
├─ Mei.png
├─ Ayame.txt
├─ Ayame.png
├─ Iris.txt
├─ Iris.png
├─ Story.txt
└─ Story.png
```

- `txt`：第一行作为**卡牌界面专用**角色名；空文件表示空名字；文件不存在表示卡牌界面保留原名字。
- `png`：卡牌界面角色头像。
- 卡牌名字与 `Characters/<角色>.txt` 完全独立，不会互相覆盖。

### 名字格式

优先尝试 JSON object：

```json
{
  "English": "Nia",
  "Japanese": "ニア",
  "Korean": "니아",
  "TraditionalChinese": "妮亞",
  "SimplifiedChinese": "妮亚"
}
```

JSON 解析失败时，读第一行作为名字，所有语言使用同一个字符串：

```text
Nia
```

## 卡牌头像参数

逆向确认 `RecipeSelectedLayerMaterials.characterIconMaterials` 的五个槽位：

```text
0 Nia
1 Mei
2 Ayame
3 Iris
4 Story
```

五张原始材质：

```text
blueprintcharacter-nia
blueprintcharacter-mei
blueprintcharacter-ayame
blueprintcharacter-iris
blueprintcharacter-story
```

五张贴图均为：

```text
256x256 DXT5
```

输入 PNG 限制比例：

```text
1 : 1
```

插件会把 PNG 缩放到 256x256 后替换卡牌头像材质。

注意：卡牌槽位里没有 Freya；Freya 不在当前 `characterIconMaterials` 的五个槽位中。

## 作用范围

- 卡牌界面角色头像
- 卡牌界面角色名（与 `Characters` 共用 `Strings` 替换）
- 不修改卡面大图 / `CardArtMapping`
- 不修改 Encounter 头像 / `CharacterUniversalIconMapping`
