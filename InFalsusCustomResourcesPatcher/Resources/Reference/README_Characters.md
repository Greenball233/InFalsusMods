# Characters

主界面左侧立绘 + 结算界面左侧立绘替换。

```text
Characters/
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

- `txt`：第一行作为**主界面 / 非卡牌语境**的角色名；空文件表示空名字；文件不存在表示不替换名字。
- `png`：立绘贴图。
- 卡牌界面的名字由 `CardAvatars/<角色>.txt` 独立控制。

### 名字格式

支持两种格式，优先尝试 JSON object：

```json
{
  "English": "Nia",
  "Japanese": "ニア",
  "Korean": "니아",
  "TraditionalChinese": "妮亞",
  "SimplifiedChinese": "妮亚"
}
```

JSON 解析失败时，读第一行作为名字，并让**所有语言使用同一个字符串**：

```text
Nia
```

空 txt 表示所有语言的名字都是空字符串。

## 立绘参数

逆向确认：

```text
Nia    2048x2048 DXT5
Mei    2048x2048 DXT5
Ayame  4096x4096 BC7
Iris   4096x4096 BC7
Story  4096x4096 BC7
```

输入 PNG 限制比例：

```text
6500 : 8186
```

逆向确认 `StandingCharacterContainer.self` / `characterContainers[0]` 的 `sizeInPixels` 是 6500x8186。
其余层是小的脸部/绑定特效层，插件默认只替换第 0 层并隐藏其它层。

游戏内是正方形贴图，但按 6500x8186 使用。插件会：

1. 校验 PNG 比例是否为 6500:8186；
2. 拉伸成正方形；
3. 按角色缩放到 2048x2048 或 4096x4096；
4. 用生成的 Texture2D 替换全局立绘资源。

输入尺寸不要求正好 6500x8186，只要比例一致即可；但尺寸过大会明显增加内存占用。
推荐使用 1625x2046 或 3250x4092；6500x8186 也支持，但加载峰值内存较高。

## 作用范围

- 主界面左侧立绘
- 结算界面左侧立绘
- 与 `StandingCharacterContainerAssets` 共用的 Encounter 立绘也可能一起变化
- 不修改 Encounter 头像 / `CharacterUniversalIconMapping`
- 不修改卡面大图 / `CardArtMapping`
