# 开发环境说明（DEVELOPMENT）

本文档面向换电脑 / 新贡献者：如何从零搭起「魂环修炼（DouluoDalu）」MOD 的本地开发环境，以及日常构建、测试、端内回归的最小命令集。

## 1. 环境要求

| 组件 | 版本 | 说明 |
| --- | --- | --- |
| Valheim | Steam 版 | 游戏本体，安装目录通过 `-p:ValheimDir=` 传给构建脚本 |
| BepInEx | 5.4.22+ | 游戏 mod 框架，装到游戏目录 `BepInEx/` |
| Jotunn | 2.30.0+ | 本 mod 依赖的类库（`Jotunn.dll`） |
| .NET 8 SDK | 8.x | 编译与单元测试所需的 SDK |

> BepInEx / Jotunn 的版本为当前基线，具体以仓库 `DouluoDalu.csproj` 与 `dist/DouluoDalu/manifest.json` 为准。

## 2. 路径说明（自动探测，不必硬绑 E 盘）

`dev/build.ps1` 按三级顺序自动探测 dotnet：

1. 环境变量 `DOTNET_ROOT`：若已设置且 `%DOTNET_ROOT%\dotnet.exe` 存在 → 用它；
2. `PATH` 里的 `dotnet`：用 `Get-Command dotnet` 找到的实际路径；
3. fallback `E:\tools\dotnet\dotnet.exe`：若存在 → 用它（本机原有结构不变）。

都找不到时脚本会报错，提示安装 .NET 8 SDK 或设置 `DOTNET_ROOT` 环境变量。

NuGet 缓存（`NUGET_PACKAGES`）与 dotnet CLI 家目录（`DOTNET_CLI_HOME`）同样自动选择：

- `E:\tools\nuget-packages` 存在 → 用它，否则用 `%USERPROFILE%\.nuget\packages`；
- `E:\tools\dotnet-home` 存在 → 用它，否则用 `%USERPROFILE%\.dotnet-home`。

Valheim 目录通过 `-p:ValheimDir=<路径>` 传参覆盖；默认值仍是 `E:\steam\steamapps\common\Valheim`（本地不变，换电脑传参即可）。

## 3. 构建命令

```powershell
# 只编译（不重打 dist 双 zip）
powershell -NoProfile -ExecutionPolicy Bypass -File dev\build.ps1 -NoPackage

# 全套门禁 + 打包（发布/打包验收用，会重打 dist）
powershell -NoProfile -ExecutionPolicy Bypass -File dev\check.ps1 -KnownRedContinue

# 编译并装到游戏目录（本地调试）
powershell -NoProfile -ExecutionPolicy Bypass -File dev\build.ps1 -Install -NoPackage
```

> 注意：`build.ps1` 不带 `-NoPackage`、`check.ps1` 不带 `-SkipGateE` 时会重打 dist 发布包。日常开发请带 `-NoPackage` / `-SkipGateE`，避免污染发布件。

## 4. 测试

```powershell
# 用 PATH 里的 dotnet
dotnet test tests\DouluoDalu.Tests.csproj

# 或用本机 E 盘工具链
E:\tools\dotnet\dotnet.exe test tests\DouluoDalu.Tests.csproj
```

## 5. 端内回归

```powershell
dev\mtb\bin\mtb.cmd
```

`.mtb` 是本地配置（个人档案 / 世界 / Steam 路径），换电脑后需按你的环境修改以下项：

- `MTB_PROFILE_DIR`
- `MTB_WORLD`
- `MTB_CHARACTER`
- `MTB_STEAM`

## 6. 新电脑最快上手步骤

1. `git clone <仓库地址>` 拉取代码；
2. 安装 .NET 8 SDK；
3. 安装 Valheim（Steam 版）+ BepInEx + Jotunn；
4. 构建时传 Valheim 目录：`dev\build.ps1 -NoPackage -p:ValheimDir=<你的游戏目录>`；
5. 跑 `dev\check.ps1 -KnownRedContinue` 或 `dotnet test` 验证环境。
