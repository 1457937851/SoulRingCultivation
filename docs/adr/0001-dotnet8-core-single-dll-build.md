# 使用 .NET 8 SDK 编译 netstandard2.1 与 src/Core 共编单 DLL 架构

Status: accepted

我们决定彻底淘汰旧 `csc.exe`（C# 5），改用本地 `.NET 8 SDK`（`E:\tools\dotnet\dotnet.exe`）将插件编译为 `netstandard2.1`；同时把纯领域逻辑拆入 `src/Core/`，由独立的 `DouluoDalu.Core.csproj`（零 Unity/BepInEx 引用）在编译期强制隔离供 `tests/`（`xUnit`）离线单测，而主项目 `DouluoDalu.csproj` 不通过 `<ProjectReference>` 引用它，而是直接以 `<Compile Include="src\Core\**\*.cs" />` 将其共编进单一发布产物 `DouluoDalu.dll`。

## Context & Constraints

- **非直觉的宿主程序集引用约束**：尽管构建目标是 `netstandard2.1`，`DouluoDalu.csproj` **严禁**引用游戏目录下的 `valheim_Data\Managed\netstandard.dll`（实测 Mono 外观壳会覆盖 SDK 的 `NETStandard.Library.Ref 2.1.0`，引发 3,962 个 `CS0518`），同时**必须保留**看似未被 IL 直接引用的 `UnityEngine.dll`（因为 `BepInEx.BaseUnityPlugin` 依赖其类型转发，去掉会报 120 个 `CS0012`）。`Jotunn.dll` 位于中文目录 `BepInEx\plugins\前置：Jotunn\Jotunn.dll`，需由 MSBuild 递归通配符自动定位。
- **工具链环境隔离**：系统 Machine PATH 中仅含 Runtime 的 `C:\Program Files\dotnet\dotnet.exe` 优先级高于 User PATH 且 C 盘空间紧缺，所有构建/测试脚本必须显式调用 `$env:DOTNET_ROOT\dotnet.exe`（回退 `E:\tools\dotnet\dotnet.exe`）并将 NuGet 缓存固定在 `E:\tools\nuget-packages`（首次恢复后离线 `--no-restore` 运行）。
- **单人开发与联机分发诉求**：玩家侧必须保持零额外运行时依赖与单 `DouluoDalu.dll` 分发，且根目录必须设置 `<EnableDefaultCompileItems>false</EnableDefaultCompileItems>`，防止新增 `tests/` 目录被误编进插件 DLL。

## Considered Options

1. **继续保留旧 `csc.exe`（C# 5）或保留回退脚本**：无法做离线毫秒级单测、无确定性构建、一旦源码使用 C# 6+ 语法即失效。
2. **拆分为 `DouluoDalu.Core.dll` + `DouluoDalu.dll` 双 DLL 分发**：需要玩家与管理器同时保证多份 DLL 同步安装，存在旧脚本或手动覆盖漏拷风险。
3. **留在单项目内用 `#if !UNITY` 条件编译切分单测**：无法从编译器层面硬性阻断 `UnityEngine` / `Player` 耦合渗入，且无法测试与 Harmony 补丁混居的逻辑，IDE/重构体验差。

## Consequences

- **严禁把 `DouluoDalu.Core` 改成主项目的 `<ProjectReference>`**：否则会分裂成双 DLL 分发并破坏单插件文件交付契约；必须保持 `DouluoDalu.csproj` 与 `DouluoDalu.Core.csproj` 共享 `src/Core/**/*.cs` 源码文件的双项目共编拓扑。
- **版本号由根目录 `Directory.Build.props` 单源驱动**：开启 `<GenerateAssemblyInfo>true</GenerateAssemblyInfo>` 并生成 `BuildInfo.g.cs`，删除源码手写 `[assembly: ...]`，同步驱动 DLL、`manifest.json` 与双 zip 包名。
- **语言特性受 `netstandard2.1` 运行时库上限约束**：锁定 `<LangVersion>12.0</LangVersion>`；部分依赖 `IsExternalInit` 等新运行时特性的语法（如 `record`）若需启用须补齐编译期内部 polyfill，且任何更改后都须保持产物 PE 元数据无 `System.Runtime 8.0` 渗入。
