param(
    [switch]$Install,
    [string]$ValheimDir = 'E:\steam\steamapps\common\Valheim',
    [string]$JotunnDll = '',
    # [dist 污染工具缺陷·方案 C] 只跳过打包段（不写 dist 双 zip），构建与 -Install 照常。
    # 默认 false ⇒ 行为与历史一致；发布/打包验收必须不带本开关（见 dev/check.ps1 头部）。
    [switch]$NoPackage
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot

# 1) 工具链与 NuGet 缓存路径自动探测（换电脑无需硬绑 E 盘；当前电脑 E 盘结构完全不变）
#    dotnet 三级 fallback：① DOTNET_ROOT 环境变量 → ② PATH 里的 dotnet → ③ E:\tools\dotnet
#    ①② 要求确认真含 .NET 8 SDK（避免误用「只有运行时、没有 SDK」的系统 dotnet）。
#    NuGet 缓存 / CLI 家目录：E 盘目录存在才用 E 盘值，否则用用户目录默认。
$dotnetExe = $null
$sdkRoot = $null

function Test-Net8Sdk {
    param([string]$DotnetPath)
    if (-not (Test-Path -LiteralPath $DotnetPath)) { return $false }
    $sdks = @(& $DotnetPath --list-sdks 2>$null)
    foreach ($line in $sdks) {
        if ($line -match '^8\.') { return $true }
    }
    return $false
}

# ① 环境变量 DOTNET_ROOT
if (-not [string]::IsNullOrWhiteSpace($env:DOTNET_ROOT)) {
    $candidate = Join-Path $env:DOTNET_ROOT 'dotnet.exe'
    if (Test-Net8Sdk $candidate) {
        $dotnetExe = $candidate
        $sdkRoot = $env:DOTNET_ROOT
    }
}

# ② PATH 里的 dotnet（确认真含 .NET 8 SDK 才采用，跳过仅运行时的系统 dotnet）
if (-not $dotnetExe) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd -and (Test-Net8Sdk $cmd.Source)) {
        $dotnetExe = $cmd.Source
        $sdkRoot = Split-Path -Parent $dotnetExe
    }
}

# ③ fallback E:\tools\dotnet（本地不变，只查存在）
if (-not $dotnetExe) {
    $fallbackRoot = 'E:\tools\dotnet'
    $candidate = Join-Path $fallbackRoot 'dotnet.exe'
    if (Test-Path -LiteralPath $candidate) {
        $dotnetExe = $candidate
        $sdkRoot = $fallbackRoot
    }
}

if (-not $dotnetExe) {
    throw "未找到 .NET 8 SDK：请安装 .NET 8 SDK 或设置 DOTNET_ROOT 环境变量"
}

# 同步 DOTNET_ROOT：①/② 用探测到的 SDK 根；③ fallback 时 $sdkRoot 即 E:\tools\dotnet（原值不变）
$env:DOTNET_ROOT = $sdkRoot

# NuGet 缓存 / CLI 家目录：E 盘目录存在才用 E 盘值，否则用用户目录默认
if (Test-Path -LiteralPath 'E:\tools\nuget-packages') {
    $env:NUGET_PACKAGES = 'E:\tools\nuget-packages'
} else {
    $env:NUGET_PACKAGES = Join-Path $env:USERPROFILE '.nuget\packages'
}
if (Test-Path -LiteralPath 'E:\tools\dotnet-home') {
    $env:DOTNET_CLI_HOME = 'E:\tools\dotnet-home'
} else {
    $env:DOTNET_CLI_HOME = Join-Path $env:USERPROFILE '.dotnet-home'
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

$dotnet = $dotnetExe

# 2) 从单源真相 Directory.Build.props 读取版本号
$propsPath = Join-Path $root 'Directory.Build.props'
if (-not (Test-Path -LiteralPath $propsPath)) {
    throw "缺少单源版本文件: $propsPath"
}
[xml]$propsXml = Get-Content -LiteralPath $propsPath -Raw -Encoding UTF8
$versionNode = $propsXml.SelectSingleNode('//ModVersion')
if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
    throw "Directory.Build.props 中未定义 <ModVersion>"
}
$version = $versionNode.InnerText.Trim()

# 3) -Install 前置检查：游戏进程未运行时才允许覆盖 DLL
if ($Install) {
    $running = Get-Process -Name 'valheim' -ErrorAction SilentlyContinue
    if ($running) {
        Write-Error "检测到 valheim.exe 正在运行（PID: $(($running | Select-Object -ExpandProperty Id) -join ', ')），请先退出游戏后再执行 -Install。"
        exit 1
    }
}

# 4) 构建纯逻辑 Core 与单一插件 Release DLL
$coreProj = Join-Path $root 'src\Core\DouluoDalu.Core.csproj'
$pluginProj = Join-Path $root 'DouluoDalu.csproj'

Write-Output "=== Build DouluoDalu.Core (Release) ==="
& $dotnet build $coreProj -c Release --disable-build-servers -p:ValheimDir="$ValheimDir"
if ($LASTEXITCODE -ne 0) {
    Write-Error "DouluoDalu.Core 编译失败 ($LASTEXITCODE)"
    exit $LASTEXITCODE
}

Write-Output "=== Build DouluoDalu v$version (Release, netstandard2.1) ==="
$msbuildArgs = @('build', $pluginProj, '-c', 'Release', '--disable-build-servers', "-p:ValheimDir=$ValheimDir")
if (-not [string]::IsNullOrWhiteSpace($JotunnDll)) {
    $msbuildArgs += "-p:JotunnDll=$JotunnDll"
}
& $dotnet @msbuildArgs
if ($LASTEXITCODE -ne 0) {
    Write-Error "DouluoDalu 编译失败 ($LASTEXITCODE)"
    exit $LASTEXITCODE
}

$outDll = Join-Path $root 'bin\Release\DouluoDalu.dll'
$outPdb = Join-Path $root 'bin\Release\DouluoDalu.pdb'
if (-not (Test-Path -LiteralPath $outDll)) {
    throw "未找到构建产物: $outDll"
}
Write-Output "BUILD OK -> $outDll (version=$version)"

# 5) 同步检查 manifest.json 版本号并保持 dist/DouluoDalu 干净
$pkgMetaDir = Join-Path $root 'dist\DouluoDalu'
$manifestPath = Join-Path $pkgMetaDir 'manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath)) {
    throw "缺少清单文件: $manifestPath"
}
$manifestRaw = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8)
$manifestObj = $manifestRaw | ConvertFrom-Json
if ($manifestObj.version_number -ne $version) {
    $updated = [regex]::Replace(
        $manifestRaw,
        '("version_number"\s*:\s*")[^"]*(")',
        ('${1}' + $version + '${2}'),
        1
    )
    [System.IO.File]::WriteAllText($manifestPath, $updated, (New-Object System.Text.UTF8Encoding($false)))
    Write-Output "SYNC manifest.json -> $version"
}

# 清理 dist/DouluoDalu 下可能残留的旧打包临时文件（仅保留仓库追踪的基础元文件）
foreach ($staleDir in @('plugins', 'Data')) {
    $p = Join-Path $pkgMetaDir $staleDir
    if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force }
}
$allowedMetaFiles = @('manifest.json', 'icon.png', 'README.md', 'README_EN.md', 'CHANGELOG.md')
Get-ChildItem -LiteralPath $pkgMetaDir -File | Where-Object { $allowedMetaFiles -notcontains $_.Name } | ForEach-Object {
    Remove-Item -LiteralPath $_.FullName -Force
}

# 6) 准备白名单资产与文档
# M2 四表真源：发包 Data/ 只放这 4 张 CSV（+ Sounds/*.wav）。
# 清单从 src/Core/CoreTableCatalog.cs 唯一真源解析（M3 工单 09 收口，禁止在此手写数组）；
# GateTool `check-table-whitelist` 会强制互审本脚本与 dev/check.ps1 / dev/regression.ps1 指纹断言一致。
function Get-CoreTableFiles {
    $catalogPath = Join-Path $root 'src\Core\CoreTableCatalog.cs'
    if (-not (Test-Path -LiteralPath $catalogPath)) {
        throw "缺少四表白名单唯一真源: $catalogPath"
    }
    $catalogText = [System.IO.File]::ReadAllText($catalogPath, [System.Text.Encoding]::UTF8)
    $arrayMatch = [regex]::Match($catalogText, 'CoreTableFiles\s*=\s*\{(?<body>[^}]*)\}')
    if (-not $arrayMatch.Success) {
        throw "无法从 $catalogPath 解析 CoreTableFiles 数组"
    }
    $names = @([regex]::Matches($arrayMatch.Groups['body'].Value, '"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    if ($names.Count -ne 4) {
        throw "CoreTableCatalog.CoreTableFiles 解析结果不是 4 张表（实际 $($names.Count)）"
    }
    return ,$names
}
$csvFiles = Get-CoreTableFiles
$dataSrcDir = Join-Path $root 'data'
foreach ($csv in $csvFiles) {
    $p = Join-Path $dataSrcDir $csv
    if (-not (Test-Path -LiteralPath $p)) {
        throw "缺少数据表: $p"
    }
}

# 全面工坊化波 0 · S1b：内置技能库文件（`Data/` 下**不是 CSV** 的随包只读资产）第二清单。
# 与四表**严格分离**（规格 §3.1）：四表解析结果必须是恰 4 张 CSV，内置库另立清单、单独断言「不是 1 个」；
# 两者都不许在本脚本手写文件名（GateTool `check-table-whitelist` 第 9 项互审，禁止手写白名单）。
function Get-BuiltinLibraryFiles {
    $catalogPath = Join-Path $root 'src\Core\CoreTableCatalog.cs'
    if (-not (Test-Path -LiteralPath $catalogPath)) {
        throw "缺少内置库清单唯一真源: $catalogPath"
    }
    $catalogText = [System.IO.File]::ReadAllText($catalogPath, [System.Text.Encoding]::UTF8)
    $arrayMatch = [regex]::Match($catalogText, 'BuiltinLibraryFiles\s*=\s*\{(?<body>[^}]*)\}')
    if (-not $arrayMatch.Success) {
        throw "无法从 $catalogPath 解析 BuiltinLibraryFiles 数组"
    }
    $names = @([regex]::Matches($arrayMatch.Groups['body'].Value, '"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    if ($names.Count -ne 1) {
        throw "CoreTableCatalog.BuiltinLibraryFiles 解析结果不是 1 个（实际 $($names.Count)）"
    }
    return ,$names
}
$builtinLibraryFiles = Get-BuiltinLibraryFiles
foreach ($builtin in $builtinLibraryFiles) {
    $p = Join-Path $dataSrcDir $builtin
    if (-not (Test-Path -LiteralPath $p)) {
        throw "缺少内置技能库文件: $p"
    }
}

# M4 工单 09：自绘图标 71 键真源（物品图标 14 + HUD 状态格白剪影 57），从 src/Core/IconCatalog.cs 解析（仿 Get-CoreTableFiles，禁止手写死清单）；
# GateTool `check-table-whitelist` 第 8 项互审强制本脚本与 dev/check.ps1 均消费 IconCatalog 且键集一致。
function Get-IconKeys {
    $iconCatalogPath = Join-Path $root 'src\Core\IconCatalog.cs'
    if (-not (Test-Path -LiteralPath $iconCatalogPath)) {
        throw "缺少图标键清单唯一真源: $iconCatalogPath"
    }
    $iconCatalogText = [System.IO.File]::ReadAllText($iconCatalogPath, [System.Text.Encoding]::UTF8)
    $iconArrayMatch = [regex]::Match($iconCatalogText, 'IconKeys\s*=\s*\{(?<body>[^}]*)\}')
    if (-not $iconArrayMatch.Success) {
        throw "无法从 $iconCatalogPath 解析 IconKeys 数组"
    }
    $iconNames = @([regex]::Matches($iconArrayMatch.Groups['body'].Value, '"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    if ($iconNames.Count -ne 71) {
        throw "IconCatalog.IconKeys 解析结果不是 71 键（实际 $($iconNames.Count)）"
    }
    return ,$iconNames
}
$iconKeys = Get-IconKeys

# 旋转法阵随包素材真源（data/Vfx：常驻 8 键 = 骨架 3 + 元素徽章 5；Slice 13 加瞬时纹样 2 键= skeleton_line/skeleton_cone；加元素纹层 4 键 element_fire/frost/lightning/poison，加自身法阵 1 键 skeleton_self，共 15 键），从 src/Core/VfxCatalog.cs 解析（ExpectedKeyCount 同源，仿 Get-IconKeys，禁止手写死清单）；
# GateTool `check-table-whitelist` 第 10 项互审强制本脚本与 dev/check.ps1 均消费 VfxCatalog 且键集一致。
function Get-VfxKeys {
    $vfxCatalogPath = Join-Path $root 'src\Core\VfxCatalog.cs'
    if (-not (Test-Path -LiteralPath $vfxCatalogPath)) {
        throw "缺少法阵素材键清单唯一真源: $vfxCatalogPath"
    }
    $vfxCatalogText = [System.IO.File]::ReadAllText($vfxCatalogPath, [System.Text.Encoding]::UTF8)
    $vfxArrayMatch = [regex]::Match($vfxCatalogText, 'VfxKeys\s*=\s*\{(?<body>[^}]*)\}')
    if (-not $vfxArrayMatch.Success) {
        throw "无法从 $vfxCatalogPath 解析 VfxKeys 数组"
    }
    $vfxExpectedMatch = [regex]::Match($vfxCatalogText, 'ExpectedKeyCount\s*=\s*(\d+)')
    if (-not $vfxExpectedMatch.Success) {
        throw "无法从 $vfxCatalogPath 解析 ExpectedKeyCount"
    }
    $vfxExpectedCount = [int]$vfxExpectedMatch.Groups[1].Value
    $vfxNames = @([regex]::Matches($vfxArrayMatch.Groups['body'].Value, '"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    if ($vfxNames.Count -ne $vfxExpectedCount) {
        throw "VfxCatalog.VfxKeys 解析结果与 ExpectedKeyCount 不一致（实际 $($vfxNames.Count)，ExpectedKeyCount=$vfxExpectedCount）"
    }
    return ,$vfxNames
}
$vfxKeys = Get-VfxKeys

$playerDocs = @(
    @{ Name = 'README.md'; Source = (Join-Path $pkgMetaDir 'README.md') },
    @{ Name = 'CHANGELOG.md'; Source = (Join-Path $pkgMetaDir 'CHANGELOG.md') },
    @{ Name = '玩家手册.md'; Source = (Join-Path $root 'docs\玩家手册.md') },
    @{ Name = '配置说明.md'; Source = (Join-Path $root 'docs\配置说明.md') }
)
foreach ($doc in $playerDocs) {
    if (-not (Test-Path -LiteralPath $doc.Source)) {
        throw "缺少玩家白名单文档: $($doc.Source)"
    }
}
$iconPath = Join-Path $pkgMetaDir 'icon.png'
if (-not (Test-Path -LiteralPath $iconPath)) {
    throw "缺少图标文件: $iconPath"
}

# 7) 清空暂存目录并按白名单打双形态发布包
#    [dist 污染工具缺陷·方案 C] -NoPackage：只跳过打包段（不写 dist\*.zip、不碰 dist 现存发布物），
#    构建（§4）与 -Install 装机（§8）照常。默认 false ⇒ 行为与历史一致。
#    发布/打包验收必须不带 -NoPackage（见 dev/check.ps1 头部）。
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Copy-DataWhitelist([string]$targetDataDir) {
    New-Item -ItemType Directory -Force -Path $targetDataDir | Out-Null
    foreach ($csv in $csvFiles) {
        Copy-Item -LiteralPath (Join-Path $dataSrcDir $csv) -Destination (Join-Path $targetDataDir $csv) -Force
    }
    # 全面工坊化波 0 · S1b：内置技能库随包（第二清单）。漏拷 = 端内启动即 LogError「内置技能库缺失」
    # + 内置技能整批消失，故此处与四表同权重（Gate e 双 zip 必含项也会拦）。
    foreach ($builtin in $builtinLibraryFiles) {
        Copy-Item -LiteralPath (Join-Path $dataSrcDir $builtin) -Destination (Join-Path $targetDataDir $builtin) -Force
    }
    $soundsSrc = Join-Path $dataSrcDir 'Sounds'
    if (Test-Path -LiteralPath $soundsSrc) {
        $wavs = Get-ChildItem -LiteralPath $soundsSrc -Filter '*.wav' -File -Recurse -ErrorAction SilentlyContinue
        if ($wavs) {
            $soundsDst = Join-Path $targetDataDir 'Sounds'
            New-Item -ItemType Directory -Force -Path $soundsDst | Out-Null
            Copy-Item -Path (Join-Path $soundsSrc '*') -Destination $soundsDst -Recurse -Force
        }
    }
    $iconsSrc = Join-Path $dataSrcDir 'Icons'
    if (-not (Test-Path -LiteralPath $iconsSrc)) {
        throw "缺少图标目录: $iconsSrc"
    }
    foreach ($key in $iconKeys) {
        $iconFile = Join-Path $iconsSrc ($key + '.png')
        if (-not (Test-Path -LiteralPath $iconFile)) {
            throw "缺少图标文件: $iconFile"
        }
    }
    $iconsDst = Join-Path $targetDataDir 'Icons'
    New-Item -ItemType Directory -Force -Path $iconsDst | Out-Null
    foreach ($key in $iconKeys) {
        Copy-Item -LiteralPath (Join-Path $iconsSrc ($key + '.png')) -Destination (Join-Path $iconsDst ($key + '.png')) -Force
    }
    # 旋转法阵随包素材（data/Vfx，独立于 Icons 71 键硬锁）：fail-closed —— 键集与目录文件双向一致，
    # 缺任一键 throw、存在清单外游离文件（含非 .png）也 throw（防止打包出「多图/错名图」而版本号不变）。
    $vfxSrc = Join-Path $dataSrcDir 'Vfx'
    if (-not (Test-Path -LiteralPath $vfxSrc)) {
        throw "缺少法阵素材目录: $vfxSrc"
    }
    $vfxFiles = @(Get-ChildItem -LiteralPath $vfxSrc -File -ErrorAction SilentlyContinue)
    foreach ($key in $vfxKeys) {
        $vfxFile = Join-Path $vfxSrc ($key + '.png')
        if (-not (Test-Path -LiteralPath $vfxFile)) {
            throw "缺少法阵素材文件: $vfxFile"
        }
    }
    foreach ($vf in $vfxFiles) {
        if (-not $vf.Name.EndsWith('.png')) {
            throw "data/Vfx 存在非 png 游离文件: $($vf.Name)"
        }
        $vfKey = [System.IO.Path]::GetFileNameWithoutExtension($vf.Name)
        if ($vfxKeys -notcontains $vfKey) {
            throw "data/Vfx 存在清单外游离 png: $($vf.Name)"
        }
    }
    if ($vfxFiles.Count -ne $vfxKeys.Count) {
        throw "data/Vfx 文件数 ($($vfxFiles.Count)) 与 VfxCatalog.VfxKeys 键数 ($($vfxKeys.Count)) 不一致"
    }
    $vfxDst = Join-Path $targetDataDir 'Vfx'
    New-Item -ItemType Directory -Force -Path $vfxDst | Out-Null
    foreach ($key in $vfxKeys) {
        Copy-Item -LiteralPath (Join-Path $vfxSrc ($key + '.png')) -Destination (Join-Path $vfxDst ($key + '.png')) -Force
    }
}

function Copy-PlayerDocs([string]$targetDir) {
    foreach ($doc in $playerDocs) {
        Copy-Item -LiteralPath $doc.Source -Destination (Join-Path $targetDir $doc.Name) -Force
    }
}

# README 配图（images/ 目录）：README.md / README_EN.md 以相对路径 images/xxx.png 引用。
# 源目录 = dist/DouluoDalu/images，递归复制到目标目录下生成 images/ 子目录，使 README 相对路径能对上。
function Copy-Images([string]$targetDir) {
    $imagesSrc = Join-Path $pkgMetaDir 'images'
    if (-not (Test-Path -LiteralPath $imagesSrc)) {
        throw "缺少 README 配图目录: $imagesSrc"
    }
    $imagesDst = Join-Path $targetDir 'images'
    New-Item -ItemType Directory -Force -Path $imagesDst | Out-Null
    Copy-Item -Path (Join-Path $imagesSrc '*') -Destination $imagesDst -Recurse -Force
}

function New-CleanZipFromDir([string]$sourceDir, [string]$zipPath) {
    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }
    $baseLen = $sourceDir.TrimEnd('\', '/').Length + 1
    $zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $files = Get-ChildItem -LiteralPath $sourceDir -File -Recurse | Sort-Object FullName
        foreach ($f in $files) {
            $rel = $f.FullName.Substring($baseLen).Replace('\', '/')
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $rel, [System.IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally {
        $zip.Dispose()
    }
}

# 形态 1：手动解压版 -> BepInEx/plugins/DouluoDalu/{DouluoDalu.dll,Data/*} + 顶层 4 份玩家文档
if ($NoPackage) {
    Write-Output "PACKAGE SKIPPED (-NoPackage)：未重打 dist 双 zip（构建与 -Install 照常；发布验收不得带 -NoPackage）"
} else {
    $stageRoot = Join-Path $root 'obj\pkg-staging'
    if (Test-Path -LiteralPath $stageRoot) {
        Remove-Item -LiteralPath $stageRoot -Recurse -Force
    }
    $manualStage = Join-Path $stageRoot 'manual'
    $managerStage = Join-Path $stageRoot 'manager'
    New-Item -ItemType Directory -Force -Path $manualStage, $managerStage | Out-Null

    $manualPluginDir = Join-Path $manualStage 'BepInEx\plugins\DouluoDalu'
    New-Item -ItemType Directory -Force -Path $manualPluginDir | Out-Null
    Copy-Item -LiteralPath $outDll -Destination (Join-Path $manualPluginDir 'DouluoDalu.dll') -Force
    Copy-DataWhitelist (Join-Path $manualPluginDir 'Data')
    Copy-PlayerDocs $manualStage
    Copy-Images $manualStage

    # 形态 2：管理器导入版 -> manifest.json + icon.png + 4 份玩家文档 + plugins/DouluoDalu/{DouluoDalu.dll,Data/*}
    $managerPluginDir = Join-Path $managerStage 'plugins\DouluoDalu'
    New-Item -ItemType Directory -Force -Path $managerPluginDir | Out-Null
    Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $managerStage 'manifest.json') -Force
    Copy-Item -LiteralPath $iconPath -Destination (Join-Path $managerStage 'icon.png') -Force
    Copy-PlayerDocs $managerStage
    Copy-Images $managerStage
    Copy-Item -LiteralPath $outDll -Destination (Join-Path $managerPluginDir 'DouluoDalu.dll') -Force
    Copy-DataWhitelist (Join-Path $managerPluginDir 'Data')

    $manualZip = Join-Path $root ("dist\魂环修炼-$version-手动解压版.zip")
    $managerZip = Join-Path $root ("dist\魂环修炼-$version-管理器导入版.zip")

    New-CleanZipFromDir $manualStage $manualZip
    New-CleanZipFromDir $managerStage $managerZip

    # 清空暂存目录
    if (Test-Path -LiteralPath $stageRoot) {
        Remove-Item -LiteralPath $stageRoot -Recurse -Force
    }

    Write-Output "PACKAGE -> $manualZip"
    Write-Output "PACKAGE -> $managerZip"
}

# 8) 可选本地调试安装（保留 .pdb 用于堆栈行号排错，仅限本地安装）
if ($Install) {
    $dest = Join-Path $ValheimDir 'BepInEx\plugins\DouluoDalu'
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    Copy-Item -LiteralPath $outDll -Destination (Join-Path $dest 'DouluoDalu.dll') -Force
    if (Test-Path -LiteralPath $outPdb) {
        Copy-Item -LiteralPath $outPdb -Destination (Join-Path $dest 'DouluoDalu.pdb') -Force
    }
    Copy-DataWhitelist (Join-Path $dest 'Data')
    Write-Output "INSTALLED -> $dest (DLL + PDB + Data)"
}
