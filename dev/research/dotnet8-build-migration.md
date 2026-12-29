# `.NET 8 SDK` 编译 `netstandard2.1` 与离线单元测试迁移实测调研报告

- **调研对象**：`E:\steam\steamapps\common\Valheim\DouluoDaluMod`（当前基线 `v0.81.1`，43 个 `src/*.cs` 文件）
- **调研时间**：2026-04-17
- **目标宿主环境**：Valheim 1.0.21（Unity 6000.0.75f1 / Mono）、BepInEx 5.4.23.3（HarmonyX 2.9.0.0）、Jotunn 2.30.0
- **本机工具链**：`.NET 8 SDK 8.0.428`（`E:\tools\dotnet\dotnet.exe`，MSBuild 17.11.71，内置 `NETStandard.Library.Ref 2.1.0` 与 `Microsoft.NETCore.App.Ref 8.0.34`；`NUGET_PACKAGES=E:\tools\nuget-packages` 当前为 0 文件空目录；C 盘仅剩 9.59 GB、E 盘剩 489.86 GB）
- **执行纪律**：只读查证，**未修改仓库内任何已有文件**；全部编译/元数据/AST/单测探针均在临时目录 `E:\tools\tmp-build-probe\` 完成，环境变量严格隔离至 E 盘，测完已彻底清理。

---

## 核心结论摘要

1. **完全可无缝迁移，且零玩家侧运行时依赖**：补齐 `dev/build.ps1` 里的引用（注意**绝不能**引用游戏目录的 `netstandard.dll`）并处理 `GenerateAssemblyInfo` 冲突后，`.NET 8 SDK 8.0.428` 可直接以 **0 错误**编译全部 43 个 `src/*.cs` 为 `netstandard2.1` DLL（冷构建 4.05 s，热 server 重建 1.87 s，增量构建 0.81 s）。PE/Metadata 实测确认新产物仅引用 `netstandard (v2.1.0.0)` 与宿主已有的 16 个游戏/BepInEx/Jotunn 程序集，标注 `.NETStandard,Version=v2.1`，且保留全部 `[BepInPlugin]` / `[BepInDependency]` 特性。
2. **三个已实测验证的迁移陷阱**：
   - **陷阱 1（必爆 `CS0579`）**：`DouluoDalu.csproj` 开着 `<GenerateAssemblyInfo>true</GenerateAssemblyInfo>`，与 `src/DouluoDalu.cs:11-14` 手写 `[assembly: AssemblyTitle/Version/FileVersion]` 直接冲突；
   - **陷阱 2（必爆 3,962 个 `CS0518`）**：若照抄 `dev/build.ps1` 把 `valheim_Data\Managed\netstandard.dll` 加进 SDK 风格 `.csproj`，会覆盖 SDK 的 `NETStandard.Library.Ref\2.1.0` 导致 `System.Object`/`System.Void` 全部丢失；
   - **陷阱 3（中文路径 + 依赖传递）**：`Jotunn.dll` 位于中文目录 `BepInEx\plugins\前置：Jotunn\Jotunn.dll`，但 MSBuild 通配符 `$(ValheimDir)\BepInEx\plugins\**\Jotunn.dll` 已实测可正确定位；同时 `UnityEngine.dll` 虽不进入最终 IL 引用表，但因 `BepInEx.dll` 依赖其转发 `MonoBehaviour`，编译期必须保留引用（否则报 120 个 `CS0012`）。
3. **离线单测与静态门禁均可 100% 离线、零 NuGet 落地**：
   - 本机 `E:\tools\nuget-packages` 为空，但 `.NET 8 SDK` 自带 `NETStandard.Library.Ref`、`Microsoft.NETCore.App.Ref` 与 `Roslyn\bincore\Microsoft.CodeAnalysis.CSharp.dll`。
   - 实测零 NuGet `net8.0` 测试运行器跑通 `netstandard2.1` 纯逻辑库：用例执行 **0.45 ms**（进程总耗时 **143 ms**），`E:\tools\nuget-packages` 保持 **0 文件**；若团队偏好标准 `dotnet test` / xUnit，则需首次联网拉取约 15–30 MB NuGet 包至 `E:\tools\nuget-packages`，之后 `--no-restore` 离线运行。
   - 实测利用 SDK 自带 `Microsoft.CodeAnalysis.CSharp.dll` 做 Roslyn 语法树扫描，**237 ms** 扫完全部 43 个源码文件，精准检出 **481 个 `catch`（其中 294 个空 `catch {}`，100% 为无参裸 `catch`）**，可直接做按文件棘轮基线门禁。
4. **实测顺手抓出的 4 个现网真实缺陷**（仅靠静态检查/单测即可拦截）：
   - `src/DdItemMigration.cs:60`（`CS0472`）：`inv.AddItem(ni)` 返回 `bool`，代码写 `if (added == null) continue;`，背包满时迁移失败仍会执行下一行 `inv.RemoveItem`，**永久删除旧魂环/魂骨**；
   - `src/WuhunData.cs:112`：`wuhun.csv` 中 `two_handed` 在第 5 列（`parts[4]`），代码读了 `parts[5]`（`base_panel_mult="1.00"`），导致 CSV 加载后 `W19`/`W20`/`W21` 的 `TwoHanded` 恒为 `false`；
   - `src/SkillCustomActions.cs:132,151`：L132 先把英文逗号 `,` 全部替换成 `;`，再按 `;` 切分，导致 L151 的 `seg:0.2,0.8` 永远被拆成 `"seg:0.2"` 与 `"0.8"`，无法解析自定义起止点且会把 `"0.8"` 误当作 `Trigger`；
   - `data/skill_sounds.csv:15,17`：`W01|嗜血`、`W01|铁壁` 为孤儿键（W01 剑无此二技能，属 W02 斧等武魂）；同时 `dist/DouluoDalu-0.81.1.zip` 泄漏了 15 份内部开发/测试文档（含 `通宵测试总结.md`）。

---

## 1. 现状对比表（`DouluoDalu.csproj` vs `dev/build.ps1`）

### 1.1 19 个程序集引用逐项核对

实测核对命令（读取 `dev/build.ps1` 全部 19 项路径并校验磁盘存在性与程序集版本）：

```powershell
$game = 'E:\steam\steamapps\common\Valheim'
$managed = Join-Path $game 'valheim_Data\Managed'
$core = Join-Path $game 'BepInEx\core'
$jotunn = (Get-ChildItem (Join-Path $game 'BepInEx\plugins') -Recurse -Filter 'Jotunn.dll' | Select-Object -First 1).FullName
# 实测解析结果：$jotunn = 'E:\steam\steamapps\common\Valheim\BepInEx\plugins\前置：Jotunn\Jotunn.dll'
```

| # | 程序集 DLL | 实际路径（相对于 `ValheimDir`） | 磁盘状态 / 程序集版本 / 大小 | `dev/build.ps1` | 现有 `DouluoDalu.csproj` | 最终 IL 是否引用 | 迁移到 `.NET 8 SDK` 处置建议 |
|---|---|---|---|---|---|---|---|
| 1 | `Jotunn.dll` | `BepInEx\plugins\前置：Jotunn\Jotunn.dll` | 存在 / `2.30.0.0` / 504.5 KB | 是（递归搜索） | **缺失**（导致 2 条 `CS0246`） | 是 | **必加**；用 MSBuild 通配符自动发现并支持 `-p:JotunnDll=...` 覆盖 |
| 2 | `assembly_valheim.dll` | `valheim_Data\Managed\assembly_valheim.dll` | 存在 / `0.0.0.0` / 2517.5 KB | 是 | 是 | 是 | 保留（`<Private>false</Private>`） |
| 3 | `assembly_utils.dll` | `valheim_Data\Managed\assembly_utils.dll` | 存在 / `0.0.0.0` / 237.0 KB | 是 | **缺失**（导致 `Vector2i` 2 条 `CS0246`） | 是 | **必加** |
| 4 | `assembly_guiutils.dll` | `valheim_Data\Managed\assembly_guiutils.dll` | 存在 / `0.0.0.0` / 37.0 KB | 是 | **缺失**（导致 `GuiBar` 2 条 `CS0246`） | 是 | **必加** |
| 5 | `SoftReferenceableAssets.dll` | `valheim_Data\Managed\SoftReferenceableAssets.dll` | 存在 / `0.0.0.0` / 42.5 KB | 是 | **缺失** | 否（当前源码 0 引用） | 可选保留（`Private=false` 无副作用，以备未来引用 Valheim `SoftReference`） |
| 6 | `UnityEngine.dll` | `valheim_Data\Managed\UnityEngine.dll` | 存在 / `0.0.0.0` / 166.9 KB | 是 | 是 | 否（仅编译期转发） | **必留**！实测去掉会因 `BepInEx.BaseUnityPlugin` 报 120 条 `CS0012` |
| 7 | `UnityEngine.CoreModule.dll` | `valheim_Data\Managed\UnityEngine.CoreModule.dll` | 存在 / `0.0.0.0` / 1758.9 KB | 是 | 是 | 是 | 保留 |
| 8 | `UnityEngine.UI.dll` | `valheim_Data\Managed\UnityEngine.UI.dll` | 存在 / `1.0.0.0` / 260.5 KB | 是 | 是 | 是 | 保留 |
| 9 | `UnityEngine.UIModule.dll` | `valheim_Data\Managed\UnityEngine.UIModule.dll` | 存在 / `0.0.0.0` / 44.4 KB | 是 | 是 | 是 | 保留 |
| 10 | `UnityEngine.TextRenderingModule.dll` | `valheim_Data\Managed\UnityEngine.TextRenderingModule.dll` | 存在 / `0.0.0.0` / 44.9 KB | 是 | 是 | 是 | 保留 |
| 11 | `UnityEngine.IMGUIModule.dll` | `valheim_Data\Managed\UnityEngine.IMGUIModule.dll` | 存在 / `0.0.0.0` / 202.4 KB | 是 | **缺失** | 是 | **必加**（`GUI`/`GUILayout`/`GUIStyle`） |
| 12 | `UnityEngine.InputLegacyModule.dll` | `valheim_Data\Managed\UnityEngine.InputLegacyModule.dll` | 存在 / `0.0.0.0` / 41.4 KB | 是 | 是 | 是 | 保留 |
| 13 | `UnityEngine.PhysicsModule.dll` | `valheim_Data\Managed\UnityEngine.PhysicsModule.dll` | 存在 / `0.0.0.0` / 178.4 KB | 是 | **缺失** | 是 | **必加**（`Physics`/`Rigidbody`/`Collider`） |
| 14 | `UnityEngine.AnimationModule.dll` | `valheim_Data\Managed\UnityEngine.AnimationModule.dll` | 存在 / `0.0.0.0` / 209.4 KB | 是 | **缺失**（导致 `Animator` 9 条 `CS1069`） | 是 | **必加** |
| 15 | `UnityEngine.AudioModule.dll` | `valheim_Data\Managed\UnityEngine.AudioModule.dll` | 存在 / `0.0.0.0` / 101.4 KB | 是 | **缺失**（导致 `AudioClip` 3 条 `CS1069`） | 是 | **必加** |
| 16 | `UnityEngine.ParticleSystemModule.dll` | `valheim_Data\Managed\UnityEngine.ParticleSystemModule.dll` | 存在 / `0.0.0.0` / 163.4 KB | 是 | **缺失** | 是 | **必加** |
| 17 | `netstandard.dll` | `valheim_Data\Managed\netstandard.dll` | 存在 / `2.1.0.0` / 88.0 KB（Mono 转发外观） | 是（老 `csc.exe` 必需） | 否（由 SDK 自动提供） | 是（经由 `NETStandard.Library.Ref`） | **禁止手动引用**！实测手动加入会导致 3,962 个 `CS0518` 编译崩溃 |
| 18 | `BepInEx.dll` | `BepInEx\core\BepInEx.dll` | 存在 / `5.4.23.3` / 127.0 KB | 是 | 是 | 是 | 保留 |
| 19 | `0Harmony.dll` | `BepInEx\core\0Harmony.dll` | 存在 / `2.9.0.0` / 200.0 KB | 是 | 是 | 是 | 保留 |

> **关键差异总结**：`DouluoDalu.csproj` 停留在早期 `0.2.0` 时期，仅包含 9 个引用，缺失 9 个必需业务程序集（`Jotunn`、`assembly_utils`、`assembly_guiutils`、`UnityEngine.IMGUIModule`、`UnityEngine.PhysicsModule`、`UnityEngine.AnimationModule`、`UnityEngine.AudioModule`、`UnityEngine.ParticleSystemModule` 以及可选的 `SoftReferenceableAssets`）。而第 17 项 `valheim_Data\Managed\netstandard.dll` 是旧 .NET Framework 4.0 `csc.exe` 的权宜引用，在 `.NET 8 SDK` 下必须省略，交由 `E:\tools\dotnet\packs\NETStandard.Library.Ref\2.1.0` 自动提供。

---

### 1.2 6 处分散版本号现状核查

实测全文检索 `0.81.1` 与 `0.2.0` 所得精确位置：

| # | 文件与行号 | 当前硬编码内容 | 用途 | 状态 |
|---|---|---|---|---|
| 1 | `DouluoDalu.csproj:16-18` | `<Version>0.2.0</Version>` / `<AssemblyVersion>0.2.0.0</AssemblyVersion>` / `<FileVersion>0.2.0.0</FileVersion>` | MSBuild 程序集属性源 | **严重过期**（停留在 `0.2.0`） |
| 2 | `src/DouluoDalu.cs:13-14` | `[assembly: AssemblyVersion("0.81.1.0")]` / `[assembly: AssemblyFileVersion("0.81.1.0")]` | PE 程序集与文件版本 | 现行值，但与 `GenerateAssemblyInfo=true` 冲突 |
| 3 | `src/DouluoDalu.cs:23` | `public const string Version = "0.81.1";`（供 L18 `[BepInPlugin]` 与 L171 启动日志使用） | BepInEx 插件元数据与运行日志 | 现行值 |
| 4 | `dev/build.ps1:71` | `$zip = Join-Path $root 'dist\DouluoDalu-0.81.1.zip'` | 发布压缩包文件名 | 现行值，每次发版需手改 |
| 5 | `dist/DouluoDalu/manifest.json:3` | `"version_number": "0.81.1",` | Thunderstore / r2modman 清单 | 现行值，每次发版需手改 |
| 6 | `dev/regression.ps1:71` | `Assert 'version' $logText 'DouluoDalu 0.81.1'` | 自动化回归版本断言 | 现行值，每次发版需手改 |

> 另：`dist/DouluoDalu/CHANGELOG.md:3`（`## 0.81.1`）为发版日志标题，`docs/项目交接.md` 多处提及当前版本，属文档层而非编译/校验脚本层。

---

### 1.3 编译器选项与生成特性逐项对比

| 选项 / 行为维度 | `dev/build.ps1`（旧 `csc.exe` v4.0.30319） | 现有 `DouluoDalu.csproj`（`.NET 8 SDK 8.0.428`） | 实际影响与迁移建议 |
|---|---|---|---|
| **语言版本** | 固定 **C# 5.0**（无字符串插值、`?.`、`nameof`、模式匹配、`switch` 表达式等） | `<LangVersion>latest</LangVersion>`（当前 SDK 8.0.428 = **C# 12.0**） | 建议显式锁定 `<LangVersion>12.0</LangVersion>`，避免后续装 .NET 9/10 SDK 时语言语义漂移 |
| **优化与目标平台** | 显式 `/target:library /platform:anycpu /optimize+` | Release 默认 `OutputType=Library`、`PlatformTarget=AnyCPU`、`Optimize=true` | 等价；构建脚本须明确传 `-c Release` |
| **告警抑制 `/nowarn`** | 显式 `/nowarn:1591` | 未配置（未开 `GenerateDocumentationFile`，不触发 `CS1591`） | 需加 `<MSBuildWarningsAsMessages>MSB3277</MSBuildWarningsAsMessages>` 消除 `System.Net.Http`/`System.IO.Compression` 传递冲突噪点 |
| **可空注解 `Nullable`** | 不支持（C# 5 无此特性） | `<Nullable>disable</Nullable>` | 迁移期保持 `disable`，待重构核心模块时可按文件或 `DouluoDalu.Core` 逐步开启 `enable` |
| **确定性构建 `Deterministic`** | **关闭**（实测旧 DLL `DeterministicRepro=False`，每次编译时间戳与 `<PrivateImplementationDetails>{GUID}` 均变化） | **默认开启**（实测新 DLL `DeterministicRepro=True`，相同源码产出逐字节可复现二进制） | 保留默认 `true`，利于回归对比与分发哈希校验 |
| **调试符号 PDB** | 未传 `/debug`（实测旧 DLL `HasCodeViewPdb=False`，无 PDB） | Release 默认 `DebugType=portable`（产出 `151 KB` `DouluoDalu.pdb`） | 本地开发保留 `portable`（Unity 6 / Mono 堆栈可显示准确行号）；打包发布 zip 时默认不打进 `.pdb` 或由白名单控制 |
| **依赖清单 `.deps.json`** | 不生成 | 默认生成 `DouluoDalu.deps.json`（464 B，BepInEx 不会读取） | 建议设 `<GenerateDependencyFile>false</GenerateDependencyFile>` 保持输出目录整洁 |
| **`GenerateAssemblyInfo` 冲突** | 不自动生成，完全依赖 `src/DouluoDalu.cs:11-14` 手写 `[assembly: ...]` | `<GenerateAssemblyInfo>true</GenerateAssemblyInfo>`，在 `obj/Release/DouluoDalu.AssemblyInfo.cs` 生成 `AssemblyTitle`/`AssemblyVersion`/`AssemblyFileVersion`（值为 `0.2.0.0`） | **直接导致 3 个 `CS0579` 编译错误**！过渡期设 `false`；单源化后删除 `src/DouluoDalu.cs:11-14` 改回 `true` 由 MSBuild 统一生成 |
| **默认源码收集** | `Get-ChildItem src\*.cs` 显式列出 43 文件 | SDK 默认递归扫描项目目录下所有 `**/*.cs` | **注意**：若将来在仓库下新建 `tests/` 或 `tools/` 子项目，根 `DouluoDalu.csproj` 必须关闭默认收集或排除 `tests/**` / `dev/**`，否则会把测试代码误编进插件 DLL！ |

---

## 2. 实测 `.NET 8 SDK` 编译全部 43 个 `src/*.cs`（目标 `netstandard2.1`）

全部实测均在 `E:\tools\tmp-build-probe\` 中设置以下隔离环境变量执行（`E:\tools\nuget-packages` 全程保持 0 文件）：

```powershell
$env:DOTNET_ROOT = 'E:\tools\dotnet'
$env:NUGET_PACKAGES = 'E:\tools\nuget-packages'
$env:DOTNET_CLI_HOME = 'E:\tools\dotnet-home'
$env:TEMP = 'E:\tools\tmp-build-probe\t'
$env:TMP = 'E:\tools\tmp-build-probe\t'
$env:NUGET_HTTP_CACHE_PATH = 'E:\tools\tmp-build-probe\nuget-http'
$env:NUGET_PLUGINS_CACHE_PATH = 'E:\tools\tmp-build-probe\nuget-plugins'
$env:NUGET_SCRATCH = 'E:\tools\tmp-build-probe\nuget-scratch'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
```

### 2.1 探针 1：复现现有 `DouluoDalu.csproj` 原样配置

- **命令**：`E:\tools\dotnet\dotnet.exe build E:\tools\tmp-build-probe\probe1-as-is\DouluoDalu.csproj -c Release --disable-build-servers`
- **结果**：**编译失败（ExitCode=1）**，耗时 4.82 s（MSBuild 报告 `00:00:04.55`），共 **21 个错误、2 个警告**。
- **错误归类明细**：

| 错误码 | 数量 | 根因 | 实测原始报错摘录 |
|---|---|---|---|
| `CS0579` | 3 | `GenerateAssemblyInfo=true` 生成的 `DouluoDalu.AssemblyInfo.cs`（版本 `0.2.0.0`）与 `src/DouluoDalu.cs:11-14` 手写特性重复 | `DouluoDalu.AssemblyInfo.cs(15,12): error CS0579: “System.Reflection.AssemblyFileVersionAttribute”特性重复`<br>`(18,12): error CS0579: “System.Reflection.AssemblyTitleAttribute”特性重复`<br>`(19,12): error CS0579: “System.Reflection.AssemblyVersionAttribute”特性重复` |
| `CS0246` | 6 | 缺少 `Jotunn.dll`（2 条）、`assembly_utils.dll`（2 条）、`assembly_guiutils.dll`（2 条） | `JotunnItems.cs(2,7): error CS0246: 未能找到类型或命名空间名“Jotunn”`<br>`JotunnItems.cs(115,41): error CS0246: 未能找到类型或命名空间名“PrefabManager”`<br>`BoneUIPatches.cs(11,97)` & `SkillSystem.cs(201,107)`: `error CS0246: 未能找到类型或命名空间名“Vector2i”`<br>`ConsoleCommands.cs(1216,61)` & `(1235,37)`: `error CS0246: 未能找到类型或命名空间名“GuiBar”` |
| `CS1069` | 12 | 缺少 `UnityEngine.AnimationModule.dll`（9 条 `Animator`）与 `UnityEngine.AudioModule.dll`（3 条 `AudioClip`） | `AnimPin.cs(17,17)/(26,38)`, `AnimBrowser.cs(31,17)`, `DdBuffs.cs(300,17)/(329,17)`, `SoulSkillFx.cs(139,40)`, `SkillChoreography.cs(25,40)/(301,16)`, `SkillProjectiles.cs(303,19)`: `error CS1069: 未能在命名空间“UnityEngine”中找到类型名“Animator”`<br>`SkillSounds.cs(30,52)/(226,23)/(245,24)`: `error CS1069: ...“AudioClip”` |

*(注：因元数据绑定阶段已在上述类型处中断，缺失 `IMGUIModule`/`PhysicsModule`/`ParticleSystemModule` 的方法体级错误尚未展开；另报 2 条 `MSB3277` 警告，与下节相同。)*

---

### 2.2 探针 2：补齐引用 + `GenerateAssemblyInfo=false`（不引游戏 `netstandard.dll`）

- **命令**：`E:\tools\dotnet\dotnet.exe build E:\tools\tmp-build-probe\probe2-fixed\DouluoDalu.csproj -c Release ...`
- **结果**：**编译成功（ExitCode=0）**，**0 个错误**，**19 个警告**（其中 2 条为 MSBuild `MSB3277`，加 `<MSBuildWarningsAsMessages>MSB3277</MSBuildWarningsAsMessages>` 后降至 **17 个 C# 警告**，与 `csc.exe` 完全一致）。

#### 编译耗时实测对比

| 构建场景 | 命令参数 | 实测耗时 | 说明 |
|---|---|---|---|
| 旧 `csc.exe` 基线 | `/nologo /target:library /platform:anycpu /optimize+ /nowarn:1591` | **0.87 s**（866 ms） | 无还原、无分析器、无 PDB、非确定性 |
| `.NET 8 SDK` 首次冷构建 | `dotnet build -c Release --disable-build-servers` | **4.05 s**（其中本地还原仅 **71 ms**，0 网络请求） | 包含解析本地 `NETStandard.Library.Ref 2.1.0` |
| `.NET 8 SDK` 禁用编译服务全量重建 | `dotnet build -c Release --no-restore --no-incremental --disable-build-servers` | **4.15 s** | CI / 干净进程模式 |
| `.NET 8 SDK` 热编译服务全量重建 | `dotnet build -c Release --no-restore --no-incremental`（VBCSCompiler 驻留） | **1.87 s**（1868 ms） | 日常开发全量编译体感 |
| `.NET 8 SDK` 增量构建（无改动） | `dotnet build -c Release --no-restore --disable-build-servers` | **0.81 s**（809 ms） | MSBuild 增量跳过 |

#### 全部 19 个编译警告按警告码分类统计

| 警告码 | 数量 | 是否新引入 | 严重性 | 完整位置清单与根因 |
|---|---|---|---|---|
| `MSB3277` | 2 | `.NET 8 SDK` MSBuild 特有 | 无害（可降级为消息） | `System.Net.Http`（`NETStandard.Library.Ref 4.1.2.0` vs `assembly_valheim/Jotunn 4.2.0.0`）与 `System.IO.Compression`（`4.1.3.0` vs `assembly_utils/assembly_valheim/Jotunn 4.2.0.0`）。Mod 未直接使用此二库；实测加 `<MSBuildWarningsAsMessages>MSB3277</MSBuildWarningsAsMessages>` 即归零。 |
| `CS0169` | 9 | 旧 `csc.exe` 已有 | 低（死字段） | `DouluoHud.cs:18-23`（`panel`, `line1`, `line2`, `line3`, `line4`, `xpText`）、`CharSheetPanel.cs:32-33`（`spiritFill`, `spiritText`）、`BonePanel.cs:40`（`s_tooltipAt`） |
| `CS0414` | 4 | 旧 `csc.exe` 已有 | 低（只写未读） | `DouluoDalu.cs:146-147`（`s_lastWeaponTier`, `s_lastWeaponTarget`）、`AnimBrowser.cs:42`（`s_rebuildAt`）、`SoundBrowser.cs:37`（`s_rebuildAt`） |
| `CS0618` | 2 | 旧 `csc.exe` 已有 | 中（Unity 6 废弃 API） | `SkillCategoryFx.cs:213` 与 `ConsoleCommands.cs:2138`：`Rigidbody.velocity` 在 Unity 6 已标记过时，建议改用 `Rigidbody.linearVelocity` |
| `CS0472` | **1** | 旧 `csc.exe` 已有 | **高（真实丢物品 Bug！）** | **`DdItemMigration.cs:60`**：`var added = inv.AddItem(ni); if (added == null) continue;` —— `Inventory.AddItem(ItemData)` 返回 `bool`，`bool == null` 恒为 `false`！玩家背包满时旧物品迁移失败仍会执行下一行 `inv.RemoveItem(it, it.m_stack)`，**直接删掉玩家的旧魂环/魂骨**！应改为 `if (!added) continue;` |
| `CS0162` | 1 | 旧 `csc.exe` 已有 | 低（死分支） | `SkillSystem.cs:1950`：L1948 硬编码 `if (false)` 注释掉自动补弩箭逻辑导致后续代码不可达 |

#### 补充对照探针（Probe 2B / 2C / 2E）实测结果

- **探针 2B（误加 Valheim 的 `netstandard.dll`）**：`ExitCode=1`，爆出 **3,962 个错误**（全是 `CS0518: 预定义类型“System.Object”/“System.Void”未定义或导入`）。原因：`valheim_Data\Managed\netstandard.dll` 是 Mono 运行时转发壳（`TypeDefs=1, MethodDefs=0`），在 SDK 编译期会破坏 `NETStandard.Library.Ref` 的类型定义。
- **探针 2C（最小引用 + 消除噪点）**：去掉 `SoftReferenceableAssets.dll` 与 `netstandard.dll`、保留 `UnityEngine.dll`（17 个显式引用）+ `<MSBuildWarningsAsMessages>MSB3277</MSBuildWarningsAsMessages>` + `<GenerateDependencyFile>false</GenerateDependencyFile>` → **ExitCode=0，0 错误，17 警告**，输出目录仅产生 `DouluoDalu.dll`（417,792 B）和 `DouluoDalu.pdb`（151,456 B），无 `.deps.json`。（对照实测：去掉 `UnityEngine.dll` 会立即报 120 个 `CS0012`，确证其为编译期必留项。）
- **探针 2E（中文路径 `Jotunn.dll` 自动发现）**：在 `.csproj` 中使用 `<_FoundJotunn Include="$(ValheimDir)\BepInEx\plugins\**\Jotunn.dll" />` 配合 `<JotunnDll>@(_FoundJotunn->'%(FullPath)')</JotunnDll>` → 成功命中 `BepInEx\plugins\前置：Jotunn\Jotunn.dll`，**ExitCode=0**（耗时 2.53 s）。为防多副本冲突，落地时建议取第一项：`$([System.String]::Copy('$(JotunnDll)').Split(';')[0])`。

---

### 2.3 探针 3：产物 DLL PE/Metadata 深度兼容性核验

使用 `.NET 8` 原生 `System.Reflection.Metadata` / `PEReader` 编写零依赖检测器，直接对比旧 `csc.exe` 产物、新 `.NET 8 SDK` 产物及宿主程序集：

| 检查项 | 旧 `csc.exe` 产物（`dist/DouluoDalu/plugins/DouluoDalu.dll`） | 新 `.NET 8 SDK` 产物（`probe2-fixed/bin/Release/DouluoDalu.dll`） | 宿主运行环境实测值 | 兼容性判定 |
|---|---|---|---|---|
| 文件大小 | 422,912 B | 417,792 B（略小 5.1 KB） | — | 正常 |
| `MetadataVersion` | `v4.0.30319` | `v4.0.30319` | `assembly_valheim` / `Jotunn` / `netstandard` 均为 `v4.0.30319` | **完全一致** |
| `Machine` / `CorFlags` | `I386` / `ILOnly`（AnyCPU） | `I386` / `ILOnly`（AnyCPU） | 与所有宿主程序集一致 | **完全一致** |
| `DeterministicRepro` | `False` | `True` | `assembly_valheim` / `BepInEx` / `Jotunn` 均为 `True` | **优于旧版** |
| `TargetFrameworkAttribute` | **缺失** | **`.NETStandard,Version=v2.1`** | Valheim Mono 内置 `netstandard.dll v2.1.0.0` | **完全匹配** |
| `AssemblyVersion` / `FileVersion` | `0.81.1.0` / `0.81.1.0` | `0.81.1.0` / `0.81.1.0` | — | **完全一致** |
| `[BepInPlugin]` | `(com.douluodalu.valheim, Douluo Dalu, 0.81.1)` | `(com.douluodalu.valheim, Douluo Dalu, 0.81.1)` | BepInEx 5.4.23.3 | **完全一致** |
| `[BepInDependency]` | `(com.jotunn.jotunn, ...)` | `(com.jotunn.jotunn, ...)` | Jotunn 2.30.0 | **完全一致** |
| **核心 BCL 程序集引用** | `mscorlib (v2.0.0.0)` + `mscorlib (v4.0.0.0)` | **`netstandard (v2.1.0.0)`**（唯一 BCL 门面） | `valheim_Data\Managed\netstandard.dll (v2.1.0.0)` | **零额外运行时依赖** |
| **外部游戏/Mod 引用（16 项）** | `0Harmony 2.9.0.0`, `BepInEx 5.4.23.3`, `Jotunn 2.30.0.0`, `assembly_valheim`, `assembly_utils`, `assembly_guiutils`, 10 个 `UnityEngine.*` 模块 | **完全相同的 16 项**，版本号逐项一致，**无任何 `System.Runtime 8.0` 或第三方 NuGet 渗入** | 全部已在游戏/BepInEx/Jotunn 目录中 | **100% 兼容** |
| `TypeDefs` 差异（128 vs 136） | 旧版特有 `<>c__DisplayClass1/3`、带随机 GUID 的 `<PrivateImplementationDetails>{E176A9D2-...}` | Roslyn 生成 `<>c`/`<>O`/`<>c__DisplayClass*`、确定性 `<PrivateImplementationDetails>`、内嵌 `Microsoft.CodeAnalysis.EmbeddedAttribute` 与 `RefSafetyRulesAttribute` | 均内嵌于 DLL 自身，不引入外部类型依赖 | **100% 安全** |

**结论**：新产物与 Valheim 1.0.21（Unity 6）+ BepInEx 5.4.23.3 + Jotunn 2.30.0 在元数据级别 **100% 二进制兼容**，玩家侧零额外 DLL 或运行时依赖。

---

## 3. 离线单元测试（`tests/`）可行性与纯逻辑耦合盘点

### 3.1 `src/` 纯逻辑候选类逐项耦合清单

下表逐一审阅全部 13 个目标类（并补充 3 个高价值关联纯逻辑模块 `L`、`SoulBuffs`、`DouluoPlugin.ParseCaps`），给出精确耦合点与改造难度：

| 模块 / 类（文件与行号） | 已有纯逻辑范围 | `UnityEngine` 耦合点（精确行号） | `DouluoPlugin.Cfg*` / BepInEx / Valheim 耦合点（精确行号） | 离线可测评级 |
|---|---|---|---|---|
| **`PassiveNative`**<br>`src/PassiveNative.cs:1-298` | `Of(effectId, skillName)`、`BaseOf`、`Normalize`、98 条名字覆盖规则 + 25 个基础表 | **无**（连 `using UnityEngine;` 都没有） | **无** | **A — 零改动直接离线测** |
| **`L`（本地化）**<br>`src/Localization.cs:1-210` | `T(key)`、`F(key, args)`、`SoulCategoryName`、`UseEnglish` | **无** | **无** | **A — 零改动直接离线测** |
| **`DouluoPlugin.ParseCaps`**<br>`src/DouluoDalu.cs:332-354` | `ParseCaps(string)`、`CapForSlot(int)` | **无** | 寄居在继承 `BaseUnityPlugin` 的 `DouluoPlugin` 类内（需移出静态类） | **A- — 挪到静态类即零依赖** |
| **`SkillCustomActions`**<br>`src/SkillCustomActions.cs:1-184` | `DdActionSpec` 数据结构、`Parse(string)` 动作语法解析、`ParseFloat` | `L157` `Mathf.Min`、`L162` `Mathf.Max`（仅 2 处，可换 `Math.Min`/`Math.Max`） | `L59,76,78` `DouluoPlugin.Log`（仅文件加载 `EnsureLoaded` 使用，与 `Parse` 无关） | **B — 替换 2 处 `Mathf` 即纯逻辑**（实测发现 **L132/L151 `seg:0.2,0.8` 解析 Bug**！） |
| **`BoneSpecial`**<br>`src/BoneSpecial.cs:1-144` | `All` 8 种词条表、`Get`、`Value(def, year)`、`Roll` 怪物名匹配、`Display`/`DisplayCsv` | `L72` `Mathf.Clamp`、`L91` `UnityEngine.Random.Range`（仅兜底随机时触发） | 依赖纯类 `L.UseEnglish`（零 Unity/BepInEx） | **B — 替换 1 处 `Mathf` + 注入 `Func<int,int>` RNG** |
| **`SoulModels`**<br>`src/SoulModels.cs:1-78` | 19 种器武魂中文模型名表、`Count`、`Names`、`NameAt`、`EffectiveTier`、`CurrentName`、`RollModelTier` | `L52,68` `Mathf.Clamp`、`L60` `UnityEngine.Random.Range` | `L64,71` 参数类型耦合 `SoulState`（实际只读 `SoulId`/`ModelTier`/`SoulName` 三个字符串/整数） | **B — 替换 2 处 `Mathf` + 拆纯重载** |
| **`SoulMath`**<br>`src/DouluoDalu.cs:641-675` | `Need(level)`、`LevelCap(rings, maxLevel)`、`OverflowXp(year, level)`、`ApplyXp(...)` | `L645` `Mathf.Pow`/`Mathf.Max`、`L657` `Mathf.Max`、`L671` `Mathf.Min` | `L645` `DouluoPlugin.CfgXpCurveBase/Pow.Value`（**无 null 保护，离线调必 NRE**）、`L657` `DouluoPlugin.CfgRingOverflow.Value`（**无 null 保护**） | **B — 3 处 `Mathf` 换 `MathF`/`Math` + 参数化配置重载** |
| **`Affix`**<br>`src/Affix.cs:1-264` | `All` 20 条词缀、`ById`、`ToCsv`/`FromCsv`、`Display`、`ElementOf`/`ElementName`、`PassiveBonusOf`/`PassiveBonusName`、`HpMultiplier`/`DmgMultiplier`/`SpeedMultiplier`、`CountForYear`/`Roll`、`ApplyToSoul` | `L102,103,116` `UnityEngine.Random.Range`、`L259` `Mathf.Min` | `L66-67` `CfgAffixTiers/Elite`（有 null 兜底）、**`L104` `DouluoPlugin.CfgAffixMax.Value`（无 null 保护！）**、`L254` `ApplyToSoul(SoulState)` 间接依赖 `SoulState` | **B — 查询/解析/倍率全纯；`Roll`/`ApplyToSoul` 需去 2 处耦合** |
| **`WuhunData`**<br>`src/WuhunData.cs:1-154` | `WuhunDef`、56 个内置 `Embedded` 表、CSV 行解析、`ById`、`Roll`/`RollIn` | `L102` `Application.dataPath`、`L137,143,151` `UnityEngine.Random` | `L101` `BepInEx.Paths.PluginPath`、`L115,120` `DouluoPlugin.Log` | **B — 抽 `ParseCsvLines(IEnumerable<string>)` + 注入 RNG**（顺手可测出 **L112 `parts[5]` 列偏移 Bug**） |
| **`SoulBone`**<br>`src/SoulBone.cs:1-346` | `BoneEntry`、`Slots`/`SlotHp`/`SlotDmg`、`Parse`/`Save`/`Get`/`TotalHp`/`TotalDmg`、`Absorb`/`Unequip` 核心状态变更 | `L26,36` `Mathf.Min`、`L58` `Mathf.Max`/`Time.time`、`L160` `Time.time`、`L299,304` `UnityEngine.Random`、`L313,323` `Sprite`/`Vector3`/`Quaternion` | `L24-25,34-35,158-159` `CfgBone*`（均有 null 兜底）；`L161` `Player.m_localPlayer` + `SkillSystem.ApplyOverweight`；`L168-265` `ItemDrop.ItemData`/`Player` 背包交互；`L296-325` `JotunnItems`/`ItemDrop.DropItem` | **C — 上半部数据结构/序列化（L9-125）易抽纯；下半部物品/掉落留插件层** |
| **`MonsterYear`**<br>`src/MonsterYear.cs:184-365` | `ParseRange`/`ParsePair`（L212-235 完全纯）、`RollWeighted`、`HpMult`/`DmgMult`、`TierName`、`YearText`、`BuildHudPrefix` | `L241,252` `UnityEngine.Random.value`、`L253-255,262,269` `Mathf.*`、`L282-290,314-326` `UnityEngine.Color`/`ColorUtility.ToHtmlStringRGB`；文件上半部（L7-182）含 `MonoBehaviour` 与 Harmony 补丁 | `L186-199` `Heightmap.Biome` + 9 个 `CfgYearRange*.Value`（**无 null 保护**）、`L241` `CfgEliteChance.Value`（**无 null 保护**）、`L250,261,268` `CfgYearSkew/HpCurve/DmgCurve`（有 null 兜底）、`L331-365` `EnsureInfo(Character)` 耦合 `ZNetView`/`Heightmap` | **C — 拆纯计算类（`ParseRange`/`HpMult`/`DmgMult`/`TierName`/`RollWeighted`）与 Unity/Harmony 壳** |
| **`SkillSystem` 纯子集**<br>`src/SkillSystem.cs:245-305,360-575,760-795` | `SkillDef`、`LearnedSkill.ToSaved`/`FromSaved`、`SplitCsv`、`ParseLearned`/`SaveLearned`、`PoolFallback`/`PoolOf`、`NormalizeLearned`、`EffectiveRingYear`、`SkillYearMultiplier`、`RingYearLabel`、`GrantFromRing` | `L293,295,510,511,770` `Mathf.Max`、`L782,784` `Mathf.Log10`/`Mathf.Min`、`L443,445,498` `UnityEngine.Random` | 寄居于 2,100 行大文件（含 5 个 Harmony 补丁、`Paths.PluginPath`、`Player`/`ObjectDB`/`ZNetScene`）；`L568-569` `NormalizeLearned` 调 `soul.Save()` + `DouluoPlugin.Log.LogInfo`（**Log 为 null 会 NRE**）；`L780-781` `CfgSkillYearStepPct/MaxPct`（有 null 兜底） | **C — 核心公式与序列化极适合抽进 `Core`（约 250 行）** |
| **`SkillCustom.BaseDamage`**<br>`src/SkillCustom.cs:15-34` | `SpiritMul(soul)`、`BaseDamage(soul, skill)` | `L18` `Mathf.Max` | `L26` `DouluoPlugin.CfgSkillDmgBase/Scale.Value`（**无 null 保护，且被 `try { ... } catch { return 100f; }` 静默吞成 100f！**）、`L27` `SkillSystem.SkillYearMultiplier`、`L29` `SoulSkillFx.Of(soul.SoulId)`（`SoulSkillFx.cs` 仅 L20 用了 1 处 `Mathf.Abs`） | **B/C — 需抽入纯伤害计算器，并移除掩盖异常的 `catch { return 100f; }`** |
| **`SoulState`**<br>`src/DouluoDalu.cs:793-1460` | 全部角色魂师数值模型：`RefreshBoneBonus`、`RefreshPassiveBonus`、`AddResistance`/`ResistanceOf`、`CooldownText`/`LoadCooldowns`、`RingYearsTotal`、`MasteryPct`、`PassiveScale`、`Title(level)` | `L858,864,873,893,903,980` **`Time.time`**；`L858,952-968,1019,1054-1061,1096,1151-1164,1327,1367` `Mathf.*` | `L1005` `private Player player;`、`L1009,1017-1019,1026,1041,1046,1051,1107` 多处 `DouluoPlugin.Cfg*.Value`（**无 null 保护**）、`L1116-1240` `Ensure`/`Save` 直接读写 `Player.m_customData`、`L1244-1360` `Awaken`/`Reroll`/`OnLevelUp` 耦合 `MessageHud`/`Inventory`/`SkillSystem` | **D — 状态字段与纯规则应从 `Player` 持久化/UI 解耦（抽 `SoulStateData` + `IDictionary<string,string>` 编解码）** |
| **`DdBuffs`**<br>`src/DdBuffs.cs:1-244` | `DdStat`、`DdBuffDef`、`DdActiveBuff`、`s_defs` 11 种定义、`SpiritMul`、`Apply` 叠层刷新逻辑、`Tick` 过期清理、`Get` 汇总、`RollCritMultiplier`、`UnitOf` | `L49,117,140,207-212,220,224` **`Time.time`**；`L49,90,113,117,152,224,237` `Mathf.*`；`L239` `UnityEngine.Random.value`；`L246-355` 含 3 个 `MonoBehaviour`（`DdTempoScale`/`DdAttackSlow`/`DdVulnerable`） | `L98,237` `CfgBuffsEnabled`/`CfgBuffCritCapPct`（有 null 兜底）、`L119-121,145-154,179-184` `Player.m_localPlayer` + `Animator` + `SkillCustom.ApplySelfStats` | **C — 将时间参数 `float now` 显式传入并分离 `Animator`/`SE_Stats` 同步即可全纯测** |
| **`SoulBuffs`**<br>`src/SoulBuffs.cs:1-155` | `IsBuffSkill`（纯）、`Apply`/`ApplyTextBuffs` 关键词解析、`ConsumeNextAttackPct`/`ActiveCritPct`/`ActiveResPct` | `L30,96,139,151,157` `Time.time`、`L77,84` `Mathf.Max` | `L28-84` `CfgBuff*`（均有 null 兜底）；文件末尾 L160-173 含 Harmony 补丁 `PatchBuffArmor` | **B — 传 `float now` + 移出 `PatchBuffArmor` 即纯逻辑** |

> **关键发现（为什么 `SelfTest` 无法替代离线单测）**：当前 `src/DouluoDalu.cs:677-791` 虽然写了一个内置 `SelfTest`，但它只能在启动完整 Valheim 客户端进世界后跑（受限于 `DouluoPlugin.Cfg*`、`Time.time`、`UnityEngine.Random`、`DouluoPlugin.Log`），单次验证周期动辄 1–2 分钟；而把上述模块中**反复出现的三类轻量耦合**剥离后：
> 1. `UnityEngine.Mathf` → `System.Math` / `System.MathF`（`netstandard2.1` 原生内置 `MathF.Pow`/`MathF.Log10`/`Math.Clamp`！）；
> 2. `Time.time` / `UnityEngine.Random` → 传入 `float now` 与 `Func<int,int>` / `Func<float>`（默认委托回退到 `Time.time` / `UnityEngine.Random`）；
> 3. `DouluoPlugin.Cfg*` → 统一改为纯值类型参数对象 `SoulConfigValues`（游戏启动/配置变更时由 `DouluoPlugin` 同步快照，单测直接 `new SoulConfigValues()` 传任意边界配置）。

---

### 3.2 架构选型对比：独立 `DouluoDalu.Core` vs 条件编译 / 内部 Seam

| 评估维度 | 方案 A1：独立 `DouluoDalu.Core`（`netstandard2.1`，双 DLL 分发） | 方案 A2：`src/Core/` 源码隔离 + 双项目编译（单 DLL 分发） | 方案 B：留在主项目 + `#if !UNITY` 条件编译 / 内部 Seam |
|---|---|---|---|
| **编译期强制零 Unity/BepInEx 隔离** | **极强**：`DouluoDalu.Core.csproj` 不引用任何 Unity/BepInEx DLL，误写一行 `Mathf` 或 `Player` 立刻编译报错 | **极强**：`DouluoDalu.Core.csproj`（供 `tests/` 引用）编译 `src/Core/*.cs` 强制零依赖；`DouluoDalu.csproj` 直接 `<Compile Include="src\Core\*.cs" />` 编进单 DLL | **弱**：需靠人工维护 `#if` 分支，容易在真实构建和单测构建之间出现语义分叉 |
| **玩家侧分发结构** | `plugins/DouluoDalu/` 下放 `DouluoDalu.dll` + `DouluoDalu.Core.dll`（2 个 DLL；BepInEx 5.4 会跳过无 `[BepInPlugin]` 的库 DLL，Mono 自动同目录解析） | **仍为单文件 `DouluoDalu.dll`**（零分发结构变化，彻底杜绝任何插件管理器只拷单个 DLL 的隐患） | 单文件 `DouluoDalu.dll` |
| **联机 / 玩家侧运行时依赖** | 零额外依赖（仅依赖宿主 `netstandard 2.1`） | 零额外依赖 | 零额外依赖 |
| **代码维护成本与重构工作量** | 中等（首期抽离约 **1.5–2.5 天**：先搬 8 个最干净的算法/解析类，再渐进剥离 `SoulState`/`DdBuffs`） | 中等（与 A1 相同，且不改 `dev/build.ps1` / `regression.ps1` 的单 DLL 拷贝假设） | 低但技术债高（`#if` 满天飞，IDE/重构体验差，无法测试 `SoulState`/`SkillSystem` 等与 Harmony 混在同一文件的类） |
| **推荐结论** | 若未来计划拆出独立工具/服务端校验，选 A1 | **最推荐（单人开发 + 发朋友联机最优解）**：同时获得编译期硬隔离 + 单 DLL 零风险分发 | 不推荐作为长期方案，仅可作过渡期的局部重载手段 |

> **实施提示（针对方案 A2）**：如果 `DouluoDalu.Core.csproj` 与 `DouluoDalu.csproj` 共用 `src/Core/*.cs`，二者互相不 `ProjectReference`，因此不存在重复类型定义；而 `tests/DouluoDalu.Tests.csproj` 只 `ProjectReference` `DouluoDalu.Core.csproj`，即可在零 Unity 运行时下以毫秒级测试全部核心规则。

---

### 3.3 `tests/` 测试框架与 NuGet 离线依赖评估

实测本机环境状态：
- `E:\tools\nuget-packages` 当前项目数：**0**（完全空白）；
- `E:\tools\dotnet\packs\` 已内置：`NETStandard.Library.Ref 2.1.0`、`Microsoft.NETCore.App.Ref 8.0.34`、`Microsoft.AspNetCore.App.Ref 8.0.34`、`Microsoft.WindowsDesktop.App.Ref 8.0.34`。

| 维度 | 方案 T1：零 NuGet `net8.0` 轻量测试运行器（`dotnet run` / 自建断言库） | 方案 T2：标准 `xUnit` + `Microsoft.NET.Test.Sdk`（`dotnet test`） |
|---|---|---|
| **是否需要联网拉 NuGet** | **完全不需要**（100% 离线气隙可跑） | **首次 `dotnet restore` 必须联网**；之后可用 `--no-restore` 离线运行 |
| **对 `E:\tools\nuget-packages` 的影响** | **0 字节**（实测探针 4 跑完后目录仍为 0 文件） | 新增约 20–30 个包（`xunit`、`xunit.runner.visualstudio`、`Microsoft.NET.Test.Sdk`、`Microsoft.TestPlatform.*` 等），约占 **20–35 MB**（在 E 盘，不碰 C 盘） |
| **实测运行速度（探针 4）** | 直接运行 Exe：**143 ms**（其中 6 条断言耗时 **0.45 ms**）；冷构建 4.96 s，增量构建 < 1 s | `dotnet test --no-build` 约 0.8–1.5 s（VSTest 宿主拉起开销） |
| **生态与工具集成** | 无标准 TRX/JUnit 输出、无 IDE Test Explorer 集成；但 80 行 C# 即可支持 `[Fact]` 反射发现、按名称过滤、失败堆栈与非零退出码 | 原生支持 `dotnet test --filter`、TRX/JUnit 报告、VS/Rider/VS Code Test Explorer、`[Theory]`/`[InlineData]` |
| **推荐选择** | 若要求**绝对零外部 NuGet 依赖**或网络受限环境，T1 立即可用且极快 | 若机器允许一次性联网拉包到 `E:\tools\nuget-packages`（E 盘剩 489 GB），**优先选 T2（xUnit）**，更契合 Matt Pocock 规范的 `[Theory]` 参数化与标准 `dotnet test` 门禁；若希望今日零联网先落地，可先用 T1 的 `[Fact]` 风格，后续 5 分钟切换为 xUnit |

*(实测探针 4 命令与输出摘录：`DouluoDalu.Tests.exe` -> `ZERO-NUGET TESTS: 6 passed, 0 failed in 0.45 ms`，`ExitCode=0`，`WallMs=143`，`E:\tools\nuget-packages count: 0`。)*

---

## 4. 静态门禁可行性评估

### 4.1 版本号单源化

**精确落地方案（零 NuGet，纯 MSBuild + PowerShell）**：
1. 在仓库根目录创建 `Directory.Build.props`（或直接以 `DouluoDalu.csproj` 的 `<Version>` 为唯一真相源，例如 `<ModVersion>0.81.1</ModVersion>`）：
   - 自动推导 `<Version>$(ModVersion)</Version>`、`<AssemblyVersion>$(ModVersion).0</AssemblyVersion>`、`<FileVersion>$(ModVersion).0</FileVersion>`、`<InformationalVersion>$(ModVersion)</InformationalVersion>`；
   - 开启 `<GenerateAssemblyInfo>true</GenerateAssemblyInfo>`，**删除** `src/DouluoDalu.cs:11-14` 手写 `[assembly: ...]`；
   - 在 `.csproj` 中加一个 10 行 MSBuild Target（使用内置 `WriteCodeFragment` 或 `WriteLinesToFile`）在 `obj/` 生成 `BuildInfo.g.cs`：
     ```csharp
     namespace DouluoDalu { internal static class BuildInfo { public const string Version = "0.81.1"; } }
     ```
   - `src/DouluoDalu.cs:23` 改为 `public const string Version = BuildInfo.Version;`（编译期 `const`，完全满足 `[BepInPlugin(Guid, "Douluo Dalu", Version)]` 特性常量要求！）。
2. `dev/build.ps1` 与 `dev/regression.ps1` 通过 XML 读取 `<Version>`（或 `<ModVersion>`）：
   - `dev/build.ps1` 自动生成 `dist\DouluoDalu-$version.zip`，并把 `manifest.json` 的 `version_number` 校验（或受控同步）为 `$version`；
   - `dev/regression.ps1:71` 改为 `Assert 'version' $logText "DouluoDalu $version"`。
3. **静态门禁校验脚本（`dev/check_version.ps1`）**：核对 `Directory.Build.props` / `DouluoDalu.csproj`、`dist/DouluoDalu/manifest.json`、产物 DLL 的 `FileVersionInfo`、以及 `CHANGELOG.md` 首个 `## x.y.z` 标题是否一致；不一致即 `exit 1`。

---

### 4.2 禁新增空 `catch {}`（294 处历史债的基线棘轮门禁）

#### 实测精确基线（探针 5：SDK 内置 Roslyn 语法树扫描）

我们利用 `.NET 8 SDK` 自带的 `E:\tools\dotnet\sdk\8.0.428\Roslyn\bincore\Microsoft.CodeAnalysis.CSharp.dll`（**0 NuGet 依赖**）对全部 43 个 `src/*.cs` 做真实 AST 解析：

- **扫描耗时**：**237 ms**（全量 43 文件）
- **实测精确统计**：
  - 全部 `CatchClauseSyntax`：**481 个**
  - **空 `catch` 块（`Block.Statements.Count == 0`）：精确 294 个**，且 **294/294 全为无参裸 `catch {}`**（`catch (T) {}` 为 0 个）
  - 非空但未写日志的 `catch`：79 个（多为 `catch { return false; }` 或 `catch { return 100f; }`）
  - 带日志记录的 `catch`：108 个
  - 涉及文件：35 个文件含空 `catch`，8 个文件当前已为 0（`Affix.cs`, `BoneSpecial.cs`, `PassiveNative.cs`, `SoulModels.cs`, `Localization.cs`, `SkillCustomActions.cs`, `SkillDamageSuppress.cs`, `WuhunData.cs`）
- **Top 12 历史重灾区文件**：
  `SkillSystem.cs` (37)、`ConsoleCommands.cs` (24)、`SkillProjectiles.cs` (24)、`SkillArchetype.cs` (21)、`SelfVerify.cs` (17)、`SkillChoreography.cs` (17)、`SkillCustom.cs` (15)、`DouluoDalu.cs` (13)、`ProcAssets.cs` (11)、`MonsterYear.cs` (10)、`BeastMorph.cs` (9)、`CharSheetPanel.cs` (9)。

#### 为什么不能直接靠 `.editorconfig` + 内置 `CA1031` / `NetAnalyzers`？

- 探针 2D 实测：开启 SDK 内置 `<EnableNETAnalyzers>true</EnableNETAnalyzers>` + `<AnalysisLevel>latest-recommended</AnalysisLevel>` 会立即炸出 **1,057 条警告**（`CA1305` 381 条、`CA1051` 247 条、`CA2211` 139 条、`CA1806` 130 条），信噪比极低。
- 单独在根 `.editorconfig` 开启 `dotnet_diagnostic.CA1031.severity = error` 同样**不精准**：`CA1031` 拦截的是“捕获通用 `Exception`”，会把现存 108 个写了 `DouluoPlugin.Log.LogWarning(...)` 的合理防御性 `catch (Exception e)` 也全部判错，却区分不了“空 catch”与“已记录日志的 catch”。

#### 推荐精准门禁方案：Roslyn AST 棘轮基线检查（零 NuGet，237 ms）

- 使用 60 行 C# 工具（引用 `$(NetCoreRoot)\sdk\...\Roslyn\bincore\Microsoft.CodeAnalysis.CSharp.dll` 或用 PowerShell `Add-Type` 直接加载该 DLL，零 NuGet）读取一份提交到仓库的 JSON 基线文件（如 `dev/baselines/empty_catch_baseline.json`，记录每个 `.cs` 文件允许的空 `catch` 上限，初始总计 294，未登记的新文件默认上限为 **0**）：
  - 若任意文件 `当前空 catch 数 > 基线上限` → **立即阻断构建（exit 1）**并打印新增空 `catch` 的精确 `文件:行号`；
  - 若任意文件 `当前空 catch 数 < 基线上限` → 提示运行 `-UpdateBaseline` 收紧棘轮（只降不升），直至逐步清零。
- 配合 `.editorconfig` 针对关键 C# 编译器告警升级为错误：至少将 **`CS0472`（恒假判空）、`CS0162`（不可达代码）** 设为 `error`（修完现有 2 处后），后续再把 `CS0169`/`CS0414`/`CS0618` 逐步收严为 `error`。

---

### 4.3 CSV 5 表跨表一致性检查

对 `data/` 下全部 5 张表做真实全量解析与外键校验，得出精确现状与已存在的数据瑕疵：

| 数据表 | 分隔符 | 有效数据行 | 主键 / 外键结构 | 今日实测问题（门禁一上线即可抓出） |
|---|---|---|---|---|
| `data/wuhun.csv` | `,` | 56 行（56 个唯一 `wuhun_id`） | PK: `wuhun_id`；`col[4]=two_handed`（`W19,W20,W21` 为 `1`） | 表本身无重复/缺列；但源码 `WuhunData.cs:112` 误读 `parts[5]` 导致 `TwoHanded` 失效 |
| `data/skills.csv` | `,`（带引号支持） | 1,008 行（504 active + 504 passive，覆盖全部 56 武魂） | FK: `wuhun_id` ∈ `wuhun.csv`；复合键 `(wuhun_id, type, name_base)` | **发现 3 组同武魂主动/被动同名**：`B15\|死亡分裂`（L622/L624）、`B16\|攀爬`（L634/L641）、`B20\|死亡分裂`（L856/L858）。导致以 `wuhunId\|skillName` 为键的 `skill_actions.csv` 只能存 1,005 行，且 `SkillSystem.HasSkill`（仅按 `Name` 查重）与 `NormalizeLearned`（按 `Name#Type` 查重）语义冲突！ |
| `data/skill_actions.csv` | `\|` | 1,005 行 | FK: `wuhunId\|skillName` ∈ `skills.csv` | 0 孤儿、0 重复；当前 0 行使用 `seg:A,B`（故 `SkillCustomActions.cs:132` 的逗号截断 Bug 暂未在现表引爆，一旦 Excel 填入即坏） |
| `data/skill_archetypes.csv` | `\|` | 504 行 | FK: `wuhunId\|skillName` ∈ `skills.csv (type=active)`；`archetypeIndex` ∈ `0..17`（`DdArchetype` 枚举） | **全通过**：0 孤儿、0 误映射被动、0 重复、504 个主动技 100% 覆盖、`archetypeIndex` 全部落在 `0..16` |
| `data/skill_sounds.csv` | `\|` | 12 行 | FK: `wuhunId\|baseName`（允许 `#phase` 后缀，如 `SkillProjectiles.cs:450,494` 调用的 `W01\|万剑归宗#spawn` / `#fire`） | **发现 2 条真实孤儿配置**：L15 `W01\|嗜血`、L17 `W01\|铁壁`（W01 剑并无此二技能，属 W02 斧等武魂，疑为笔误导致 `W02\|铁壁` 缺失） |

**静态门禁落地方案（`dev/check_data.ps1`，纯 PowerShell < 0.3 s）**：
1. 校验 5 表 UTF-8 可读、列数完整、数值列（`dmg_scale`/`cd`/`spirit_cost`/`volume`/`pitch`/`archetypeIndex`）可按 `InvariantCulture` 解析且在合法区间；
2. 校验 `skills.csv` 每行 `wuhun_id` ∈ `wuhun.csv`、`type` ∈ `{active, passive}`、每武魂主动+被动唯一性（或明确允许/禁止同武魂主动被动同名）；
3. 校验 `skill_actions.csv` / `skill_archetypes.csv` / `skill_sounds.csv`（剥离 `#spawn`/`#fire` 后）全量命中 `skills.csv`，且 `skill_archetypes.csv` 与 `skills.csv` 的 `active` 行一一对应；
4. 校验 `skill_sounds.csv` 中若引用 `file:xxx.wav`，对应文件在 `data/Sounds/` 下真实存在；
5. 校验 `WuhunData.Embedded` 与 `wuhun.csv` 行数与 ID 集合同步一致。

---

### 4.4 发布包文档白名单检查

#### 现网 `dist/DouluoDalu-0.81.1.zip` 实测内容审计（共 27 项）

`dev/build.ps1:63-64` 当前采用**黑名单**复制：
```powershell
Get-ChildItem (Join-Path $root 'docs\*.md') | Where-Object { $_.Name -notlike '项目交接*' } | Copy-Item -Destination $pkg -Force
```
导致实测 `dist/DouluoDalu-0.81.1.zip` 内**混入了 15 份非玩家向内部文档**（合计约 392 KB 未压缩 Markdown，远超玩家手册本身）：

| 类别 | 现 zip 内条目 | 建议处置 |
|---|---|---|
| **必需发布产物（9 项）** | `manifest.json`, `icon.png`, `README.md`, `README_EN.md`, `CHANGELOG.md`, `plugins\DouluoDalu.dll`, `Data\wuhun.csv`, `Data\skills.csv`, `Data\skill_actions.csv`, `Data\skill_archetypes.csv`, `Data\skill_sounds.csv`（计 11 项） | **纳入白名单**（若有 `Data\Sounds\*.wav` 亦纳入） |
| **可选玩家文档（2 项）** | `玩家手册.md` (36.5 KB), `配置说明.md` (8.1 KB) | 可在白名单中显式允许（视 Issue #06 拍板） |
| **已泄漏的内部/开发/测试文档（14 项）** | `通宵测试总结.md`, `BuffDebuff体系设计_第三批.md`, `技能定制实现_第一批.md`, `技能定制实现_第二批.md`, `技能定制实现_第三批.md`, `斗罗大陆mod设计文档.md`, `技能定制表.md` (140.8 KB), `被动加成映射.md` (52.5 KB), `魂技一览.md` (69.5 KB), `数值表.md`, `魂技大类.md`, `魂技伤害公式.md`, `魂环外观.md`, `技能音效表.md` | **必须剔除！** |

#### 额外打包隐患
`dev/build.ps1` 在打包前**从未清空** `dist\DouluoDalu\` 目录，仅覆盖拷贝新文件，因此任何历史残留文件（旧 DLL、旧 `.pdb`、误拷文档）都会被 `Compress-Archive` 静默打进新 zip。

#### 推荐门禁方案
- 构建脚本改用**干净暂存目录**（如先清空 `dist\staging\` 再按显式白名单拷贝并压缩为 `dist\DouluoDalu-<Version>.zip`）；
- 门禁脚本（`dev/check_package.ps1`）使用 .NET `System.IO.Compression.ZipFile` 打开产出 zip，校验：
  1. 必须存在：`manifest.json`, `icon.png`, `README.md`, `CHANGELOG.md`, `plugins/DouluoDalu.dll`, `Data/*.csv`（5 表）；
  2. 禁止出现：任何不在白名单内的 `*.md`、`*.pdb`、`*.deps.json`、`*.xlsx`、`*.cs`；
  3. `manifest.json` 的 `version_number` 与 zip 文件名版本号一致。

---

## 5. 迁移风险清单与推荐迁移步骤

### 5.1 迁移风险清单

| 风险级别 | 风险项 | 触发条件 / 实测依据 | 缓解措施 |
|---|---|---|---|
| **高** | 误将 `valheim_Data\Managed\netstandard.dll` 写入 SDK `.csproj` | 探针 2B 实测触发 **3,962 个 `CS0518`** | `.csproj` 明确注释禁止手动引用 `netstandard.dll`，交由 `NETStandard.Library.Ref 2.1.0` |
| **高** | `GenerateAssemblyInfo=true` 与 `src/DouluoDalu.cs:11-14` 冲突 | 探针 1 实测触发 **3 个 `CS0579`** | 切换时一步到位：删 `src/DouluoDalu.cs:11-14`，改由 `Directory.Build.props` + `<GenerateAssemblyInfo>true</GenerateAssemblyInfo>` 单源生成 |
| **高** | 新增 `tests/` 子目录后被根 `DouluoDalu.csproj` 默认通配符误编入插件 DLL | SDK 风格项目默认 `Compile Include="**/*.cs"` | 根 `DouluoDalu.csproj` 显式 `<EnableDefaultCompileItems>false</EnableDefaultCompileItems>` + `<Compile Include="src\**\*.cs" />` |
| **高** | `C:\Program Files\dotnet\dotnet.exe` 优先级高于 User PATH + C 盘仅剩 9.59 GB | 系统 Machine PATH 排位在先；若误调 C 盘 dotnet 或不设 `NUGET_PACKAGES`/`DOTNET_CLI_HOME`，会构建失败或撑爆 C 盘 | 所有脚本统一通过 `$env:DOTNET_ROOT\dotnet.exe`（回退 `E:\tools\dotnet\dotnet.exe`）调用，并在脚本入口强制校验/设置 `DOTNET_ROOT`、`NUGET_PACKAGES`、`DOTNET_CLI_HOME` |
| **中** | `Jotunn.dll` 路径含中文目录且不同玩家/机器安装目录各异 | 本机实测路径 `BepInEx\plugins\前置：Jotunn\Jotunn.dll` | `.csproj` 用 MSBuild 递归通配符自动定位首项 + 支持 `-p:ValheimDir=... -p:JotunnDll=...` 外部覆盖；找不到时由 `<Error Condition="!Exists('$(JotunnDll)')" ... />` 给出明确中文报错 |
| **中** | `UnityEngine.dll` 被误删导致编译失败 | 探针 2C 实测去掉后因 `BepInEx.BaseUnityPlugin` 爆 120 个 `CS0012` | 在 `.csproj` 给 `UnityEngine` 引用加注释说明原因 |
| **中** | C# 12 部分新语法在 `netstandard2.1` 下缺少编译期辅助类型（`record`/`init`/`required`） | `netstandard2.1` 无 `IsExternalInit` / `RequiredMemberAttribute` | 属编译期拦截（不会静默引发玩家崩溃）；若未来需要 `record`，可加 10 行 `internal static class IsExternalInit {}` polyfill，同时锁定 `<LangVersion>12.0</LangVersion>` |
| **中** | 双 DLL（`DouluoDalu.dll` + `DouluoDalu.Core.dll`）分发时玩家或旧脚本漏拷第二份 DLL | `dev/build.ps1` 与 `-Install` 历史只拷单个 `DouluoDalu.dll` | 优先采用 **方案 A2（`src/Core/*.cs` 编译进单 DLL，同时被 `DouluoDalu.Core.csproj` 独立编译供 `tests/` 引用）**；若用双 DLL，则打包/安装/门禁脚本同步校验两份 DLL |
| **低** | Harmony / Mono 运行时对新编译器产物的细微差异 | 探针 3 元数据已证 `netstandard 2.1.0.0` + 16 个宿主引用完全匹配，但仍需游戏内端到端实测 | 切换构建后立即跑通现有 54 项 `dev/regression.ps1` 回归（加载、Harmony 补丁 0 failed、魂环/魂骨/技能/HUD）作为验收门禁 |

---

### 5.2 推荐分阶段迁移步骤

#### Phase 0：工具链切换与单源版本号（半天，零行为改动）
1. 在仓库根目录创建 `Directory.Build.props`（集中定义 `<ModVersion>0.81.1</ModVersion>`、`<LangVersion>12.0</LangVersion>`、`<Deterministic>true</Deterministic>`、`<MSBuildWarningsAsMessages>MSB3277</MSBuildWarningsAsMessages>`、`<GenerateDependencyFile>false</GenerateDependencyFile>`）。
2. 更新 `DouluoDalu.csproj`：
   - 显式 `<EnableDefaultCompileItems>false</EnableDefaultCompileItems>` + `<Compile Include="src\**\*.cs" />`；
   - 补齐 17 个必需引用（含 `UnityEngine.dll` 与自动发现的 `Jotunn.dll`，**不引** `netstandard.dll`）；
   - 通过 MSBuild Target 生成 `BuildInfo.g.cs`，删除 `src/DouluoDalu.cs:11-14` 手写程序集特性，将 L23 改为 `BuildInfo.Version`。
3. 更新 `dev/build.ps1`（改调 `E:\tools\dotnet\dotnet.exe build -c Release`，自动读版本号、清空暂存目录并按白名单打包）与 `dev/regression.ps1`（自动读版本号断言）。
4. **退出门禁**：`dotnet build -c Release` 0 错误；PE 检查确认 `TargetFrameworkAttribute = .NETStandard,Version=v2.1`；启动游戏跑完 `dev/regression.ps1` 全部 54/54 通过。

#### Phase 1：清理现网高危编译器告警与数据瑕疵（半天）
1. 修复 `src/DdItemMigration.cs:60`（`CS0472`：`if (!added) continue;` 防止满包丢魂环/魂骨）；
2. 修复 `src/WuhunData.cs:112`（`parts[4]` 列偏移）与 `src/SkillCustomActions.cs:132,151`（先处理 `seg:` 再替换逗号）；
3. 清理 `data/skill_sounds.csv:15,17` 孤儿条目并确认 `skills.csv` 3 组同名主动/被动规范；
4. 清理其余 16 条编译器警告（2 处 `Rigidbody.linearVelocity`、1 处 `if (false)` 死代码、13 个未用字段），并启用 `.editorconfig` 将 `CS0472`/`CS0162`/`CS0169`/`CS0414` 升为 `error`。
5. **退出门禁**：`dotnet build -c Release` 实现 **0 错误、0 警告**。

#### Phase 2：上线四大确定性静态门禁（半天，零 NuGet）
1. 落地 `dev/check_version.ps1`（单源版本号一致性校验）；
2. 落地 `dev/check_data.ps1`（CSV 5 表跨表外键、数值、音效文件一致性校验）；
3. 落地 `dev/check_package.ps1`（zip 白名单 + 禁止内部文档/PDB 泄漏校验）；
4. 落地 `dev/check_empty_catch.ps1`（基于 SDK 内置 `Microsoft.CodeAnalysis.CSharp.dll` 的 AST 棘轮基线检查，锁定当前 35 文件 / 294 处上限，新文件上限为 0）；
5. 统一入口 `dev/check.ps1` 串联以上 4 项 + 构建，总耗时控制在 **< 5 秒**。

#### Phase 3：搭建离线毫秒级单元测试 `tests/` 与首批纯逻辑抽离（1–2 天）
1. 新建 `src/Core/` 目录 + `src/Core/DouluoDalu.Core.csproj`（`netstandard2.1`，零 Unity/BepInEx 引用）+ `tests/DouluoDalu.Tests.csproj`（`net8.0`，采用 xUnit 一次离线缓存到 `E:\tools\nuget-packages` 或零 NuGet 运行器，由 Issue #06 拍板）。
2. **第一批抽离（阻力最小，收益最高）**：
   - `PassiveNative`、`Localization (L)`、`RingCapsParser`（从 `DouluoPlugin.ParseCaps` 迁出）；
   - `SkillCustomActions.Parse`、`BoneSpecial`、`SoulModels`、`SoulMath`（引入 `SoulConfigValues`）、`Affix`（纯查询/解析/倍率/带 RNG 注入的 `Roll`）、`WuhunData`（CSV 解析）、`MonsterYearCore`（`ParseRange`/`HpMult`/`DmgMult`/`TierName`）、`SkillSerialization`（`LearnedSkill.ToSaved`/`FromSaved`/`ParseLearned`/`NormalizeLearned`/`EffectiveRingYear`/`SkillYearMultiplier`）。
3. 将 `DouluoDalu.cs` 中旧的 `SelfTest` 全部用例迁入 `tests/` 并补齐边界测试（满包、负数/0/超百万年份、旧存档缺列兼容、`seg:0.2,0.8` 解析、CSV 两手武器列解析等）。
4. **退出门禁**：离线单测全绿且执行时间 **< 1 秒**，并接入 `dev/check.ps1`。

#### Phase 4：渐进解耦 `SoulState` / `DdBuffs` / `SkillCustom.BaseDamage`（按需迭代）
1. 将 `SoulState` 拆分为纯数据与规则对象 `SoulProfile`（显式传入 `float now`、`SoulConfigValues`、`IDictionary<string,string>` 键值编解码）与游戏桥接层（读写 `Player.m_customData`、`MessageHud`）；
2. 将 `DdBuffs` / `SoulBuffs` 的时间依赖显式参数化（`float now`），`Animator`/`SE_Stats` 同步留在插件壳；
3. 抽离 `SkillDamageFormula` 替代 `SkillCustom.BaseDamage`（去掉掩盖故障的 `catch { return 100f; }`），全量覆盖魂技伤害公式单测。
