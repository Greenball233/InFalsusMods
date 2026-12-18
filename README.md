# InFalsusIotaHacker

《In Falsus》的 BepInEx 6 IL2CPP 插件集合。

仓库目前包含四个插件，共享同一套全局构建配置：

- 自定义资源 / Trait 基础设施
- 根据配置修改玩家存档
- Kuukaku 第四阶段血量特判补丁
- Win32 原生控制台与命令分发基础设施

---

## 项目简介

| 项目 | 插件 GUID | 依赖 | 说明 |
|---|---|---|---|
| [`InFalsusCustomResourcesPatcher`](InFalsusCustomResourcesPatcher/README.md) | `com.greenball233.customresourcespatcher` | 无 | 自定义 Trait / Trait 图标、角色显示替换、存档与卡牌/Iota 工具、监听器基础设施 |
| [`InFalsusIotaHacker`](InFalsusIotaHacker/README.md) | `com.greenball233.iotahacker` | 硬依赖 `InFalsusCustomResourcesPatcher` | 根据配置生成 Iota 库存、追加 Trait、发放卡牌 |
| [`InFalsusKuukakuPhase4Patch`](InFalsusKuukakuPhase4Patch/README.md) | `com.greenball233.kuukakupatch` | 无 | 跳过故事模式 Kuukaku 第四阶段把玩家 HP 置 0 的特判 |
| [`InFalsusConsole`](InFalsusConsole/README.md) | `com.greenball233.console` | 无 | 可复用的 Win32 原生控制台会话与命令分发，支持多命令集与 Win11 conhost 强制 |

依赖关系：

```text
InFalsusIotaHacker
  └─ 硬依赖 InFalsusCustomResourcesPatcher

InFalsusKuukakuPhase4Patch
  └─ 独立插件，不依赖其他项目

InFalsusConsole
  └─ 独立插件，可供其他模组按需依赖
```

---

## 仓库结构

```text
InFalsusIotaHacker/
├─ InFalsusCustomResourcesPatcher/
│  ├─ src/                       C# 源码
│  ├─ Resources/                 构建时复制到插件输出目录
│  ├─ todo/                      未实现功能的调查文档
│  └─ InFalsusCustomResourcesPatcher.csproj
├─ InFalsusIotaHacker/
│  ├─ src/
│  └─ InFalsusIotaHacker.csproj
├─ InFalsusKuukakuPhase4Patch/
│  ├─ src/
│  └─ InFalsusKuukakuPhase4Patch.csproj
├─ InFalsusConsole/
│  ├─ src/
│  ├─ README.md
│  └─ InFalsusConsole.csproj
├─ Directory.Build.props         全局属性与游戏程序集引用
├─ Directory.Build.targets       全局 NuGet 依赖与构建后复制
├─ ProjectSettings.props         本地游戏路径（gitignored）
├─ global.json                   .NET SDK 版本
└─ InFalsusMods.sln
```

每个项目都把自己的源码放在项目内的 `src/` 中，与 `bin/`、`obj/`、`Resources/` 等目录分开。

---

## 依赖管理

本仓库采用 **全局集中配置**，各个 `.csproj` 只保留项目自身的少量差异。

### `Directory.Build.props`

MSBuild 会自动在仓库根目录查找并导入 `Directory.Build.props`，因此所有子项目都会继承其中的配置。

当前主要包含：

- 导入 `ProjectSettings.props`，获取 `$(GameDir)`
- 统一设置：
  - `TargetFramework=net6.0`
  - `LangVersion=latest`
  - `Nullable=disable`
  - `ImplicitUsings=enable`
  - `DebugType=pdbonly`
  - `CopyLocalLockFileAssemblies=true`
- 定义输出路径：
  - `DllOutputDest=$(GameDir)\BepInEx\plugins\$(MSBuildProjectName)`
  - `ResourcesSource=Resources`
  - `ResourcesDest=$(DllOutputDest)`
- 统一引用：
  - BepInEx：`BepInEx.Core`、`BepInEx.Unity.IL2CPP`、`Il2CppInterop.Runtime`
  - 游戏 interop：`Game`（别名 `GameAssembly`）、`Game.Data`、`Game.Common`、`Game.UI.Common`、`Game.NovelEngine`、`Game.Input`、`Str`
  - Unity / Il2Cpp：`Il2Cppmscorlib`、`Il2CppSystem`、`UnityEngine.*`、`Unity.Addressables` 等
  - `MemoryPack`

因此新增插件项目时，不需要重复添加这些 `<Reference>`。

### `Directory.Build.targets`

同样会自动应用到所有项目，当前负责：

- 统一添加 NuGet 包：
  - `HarmonyX 2.10.2`
  - `Newtonsoft.Json 14.0.1-beta2`
  - `SemanticVersioning 2.0.2`
- 构建后自动复制到 `$(DllOutputDest)`：
  - 插件 DLL
  - PDB
  - 输出目录中的 `Newtonsoft.Json.dll`
- 如果项目根目录存在 `Resources/`，会递归复制到插件输出目录

### 各个 `.csproj` 保持最小

因为公共配置都在根目录，各个 `.csproj` 只需要声明项目名称、版本和少量项目专属设置。

例如一个最小插件项目可以只有：

```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <AssemblyName>MyPlugin</AssemblyName>
        <RootNamespace>MyPlugin</RootNamespace>
        <Version>0.1.0</Version>
    </PropertyGroup>
</Project>
```

如果项目需要引用另一个插件项目：

```xml
<ItemGroup>
    <ProjectReference Include="..\OtherPlugin\OtherPlugin.csproj" Private="false" />
</ItemGroup>
```

`Private="false"` 用于避免把被依赖插件的 DLL 再复制一份到当前插件目录。被依赖插件仍由 BepInEx 从自己的插件目录加载。

当前 `InFalsusIotaHacker.csproj` 就是一个例子：

```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <AssemblyName>InFalsusIotaHacker</AssemblyName>
        <RootNamespace>InFalsusIotaHacker</RootNamespace>
        <Version>0.1.0</Version>
        <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    </PropertyGroup>
    <ItemGroup>
        <ProjectReference Include="..\InFalsusCustomResourcesPatcher\InFalsusCustomResourcesPatcher.csproj" Private="false" />
    </ItemGroup>
</Project>
```

### 添加新项目

1. 在仓库根目录创建项目文件夹。
2. 添加最小 `.csproj`，源码放进项目内的 `src/`。
3. 如需资源文件，放在项目根的 `Resources/`。
4. 加入解决方案：

```powershell
dotnet sln InFalsusIotaHacker.sln add .\MyPlugin\MyPlugin.csproj
```

5. 如果依赖其他插件项目，添加 `ProjectReference`，并在插件代码里加对应的 `[BepInDependency]`。

---

## GameDir 配置：`ProjectSettings.props`

游戏路径由仓库根目录的 `ProjectSettings.props` 指定。

当前默认值：

```xml
<Project>
    <PropertyGroup>
        <GameDir Condition="'$(GameDir)' == ''">F:\SteamLibrary\steamapps\common\In Falsus</GameDir>
    </PropertyGroup>
</Project>
```

`Directory.Build.props` 会导入它，并用 `$(GameDir)` 定位：

```text
$(GameDir)\BepInEx\core
$(GameDir)\BepInEx\interop
```

### 示例

如果游戏安装在其它位置，例如 `D:\SteamLibrary\steamapps\common\In Falsus`：

```xml
<Project>
    <PropertyGroup>
        <GameDir Condition="'$(GameDir)' == ''">D:\SteamLibrary\steamapps\common\In Falsus</GameDir>
    </PropertyGroup>
</Project>
```

也可以在构建时覆盖：

```powershell
dotnet build InFalsusIotaHacker.sln /p:GameDir="D:\SteamLibrary\steamapps\common\In Falsus"
```

### 注意

- `ProjectSettings.props` 已被 `.gitignore` 忽略，克隆仓库后需要自行创建。
- `$(GameDir)` 指向的游戏目录必须包含：
  - `BepInEx/core/`
  - `BepInEx/interop/`
- 如果缺少 interop DLL，构建会因为找不到游戏程序集引用而失败。

---

## 构建与安装

在仓库根目录构建整个解决方案：

```powershell
dotnet build InFalsusIotaHacker.sln
```

构建产物会自动复制到：

```text
<GameDir>/BepInEx/plugins/<项目名>/
```

例如：

```text
BepInEx/plugins/InFalsusCustomResourcesPatcher/
BepInEx/plugins/InFalsusIotaHacker/
BepInEx/plugins/InFalsusKuukakuPhase4Patch/
```

构建和复制前请确保游戏没有运行，否则可能无法覆盖正在使用的 DLL。

---

## Thunderstore 打包（只打包，不发布）

打包使用 `ThunderPipe.Sdk`（MSBuild SDK）。`Release` 构建结束时，会自动把每个插件打成 Thunderstore 规范的 zip：

```powershell
dotnet build InFalsusMods.sln -c Release
```

产物统一输出到仓库根的 `artifacts/thunderstore/`：

```text
artifacts/thunderstore/
├─ greenball233-InFalsusCustomResourcesPatcher-0.1.0.zip
├─ greenball233-InFalsusIotaHacker-0.1.0.zip
└─ greenball233-InFalsusKuukakuPhase4Patch-0.1.0.zip
```

每个 zip 包含打包时自动生成的 `manifest.json`、项目下的 `README.md`，以及存在时的 `icon.png` / `CHANGELOG.md` / `LICENSE`（这些元数据在 zip 根目录）。插件文件统一放在 `BepInEx/plugins/<项目名>/` 下，和 Debug 构建复制到游戏目录的结构一致；`InFalsusCustomResourcesPatcher` 还会带上 `Newtonsoft.Json.dll` 以及 `Resources/` 下的内容（保持 `Traits/`、`TraitIcons/` 等原有相对路径）。

### 配置位置

- `Directory.Build.props`
  - `ThunderstoreTeam`：Thunderstore 团队名
  - `ThunderPipeOutputDir`：zip 输出目录
  - `RunThunderPipePackAfterBuild`：仅 `Release` 时为 `true`，Debug 构建不会打包
  - 公共 `ThunderstorePackageFile`：`README.md` / `icon.png` / `LICENSE` / `CHANGELOG.md`，文件存在才打包
  - 公共 `ThunderstoreDependency`：`BepInEx-BepInExPack_IL2CPP`
- 各项目 `.csproj`
  - `<Sdk Name="ThunderPipe.Sdk" Version="0.1.3"/>`
  - `Description`：写进 `manifest.json`
  - `ThunderstoreFile`：要打进包的 DLL 与资源（`Destination` 为空表示放在 zip 根目录）
  - `ThunderstoreDependency`：额外依赖，例如 `InFalsusIotaHacker` 对 `InFalsusCustomResourcesPatcher` 的硬依赖

### 注意

- `ThunderPipe.Sdk` 是 MSBuild SDK，必须用 `<Sdk Name="ThunderPipe.Sdk" .../>` 引入；写成 `PackageReference` 不会加载它的 targets，`ThunderPipePack` 目标不会存在。
- 当前使用 `0.1.3`，对应 .NET 8 SDK；仓库 `global.json` 已改为 `8.0.0`（`rollForward: latestMajor`）。如果要升级到 `1.0.0+`，需要 .NET 10 SDK，并把三个 `.csproj` 里的 SDK 版本一起改。
- **这只影响构建工具链，不影响目标框架**：三个项目仍然是 `net6.0`，产物是 net6 程序集（`TargetFrameworkAttribute` 为 `.NETCoreApp,Version=v6.0`），由 `Directory.Build.props` 的 `TargetFramework` 决定。
- Thunderstore 发布需要 `icon.png`，在每个项目目录放一个即可被自动打进包；目前仓库里还没有，打包本身不受影响，但正式发布前需要补上。
- 本仓库没有配置发布：没有设置 `ThunderstoreToken`，`RunThunderPipePublishAfterBuild` 也未开启。
- `manifest.json` 的版本来自项目的 `<Version>`；发版时记得同步更新依赖中引用的版本，例如 `InFalsusIotaHacker.csproj` 里的 `greenball233-InFalsusCustomResourcesPatcher-0.1.0`。

---

## 运行依赖关系

- `InFalsusIotaHacker` 在代码中声明了：

```csharp
[BepInDependency("com.greenball233.customresourcespatcher")]
```

  BepInEx 会保证 `InFalsusCustomResourcesPatcher` 先加载。

- `InFalsusKuukakuPhase4Patch` 不依赖其他两个插件，可以单独安装。

- 项目引用使用 `Private="false"`，避免同一个插件 DLL 出现两份拷贝。

---

## 文档

- [InFalsusCustomResourcesPatcher](InFalsusCustomResourcesPatcher/README.md)
- [InFalsusIotaHacker](InFalsusIotaHacker/README.md)
- [InFalsusKuukakuPhase4Patch](InFalsusKuukakuPhase4Patch/README.md)

`InFalsusCustomResourcesPatcher/todo/` 中的文档是尚未实现功能的可行性调查，不代表已经实现。
