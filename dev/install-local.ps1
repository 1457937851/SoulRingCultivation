# 本地自测装包：把 bin\Release 产物 + data\ 真源（四表 CSV + 内置技能库 + Sounds\*.wav + Icons\*.png + Vfx\*.png）
# 一并同步到游戏插件目录 BepInEx\plugins\DouluoDalu\，装完按 SHA-256 逐个指纹核对。
#
# 为什么要有这个脚本（教训）：技能名实对齐波端内回归时只手工 cp 了 DouluoDalu.dll + .pdb，
# 忘了同步 Data\ 下的四张 CSV，游戏首发仍读旧表 —— 表现是「技能名改了但界面还是旧的」，
# 排查方向会被带到代码层（误判为改名没生效）。本脚本把 DLL 与 Data 绑成一次装包动作，
# 并在结尾用指纹证明「插件目录里的字节 == 仓库真源字节」。
#
# 用法:
#   powershell -NoProfile -ExecutionPolicy Bypass -File dev\install-local.ps1            # 真实装包（游戏必须未运行）
#   powershell -NoProfile -ExecutionPolicy Bypass -File dev\install-local.ps1 -DryRun    # 只报告不写（游戏运行中也可跑）
#   powershell -NoProfile -ExecutionPolicy Bypass -File dev\install-local.ps1 -WhatIf    # -DryRun 的别名
#   可选参数: -ValheimDir <游戏根> -SourceRoot <仓库根> -PluginFolderName <插件子目录名>
param(
    [switch]$DryRun,
    [switch]$WhatIf,
    [string]$ValheimDir = 'E:\steam\steamapps\common\Valheim',
    [string]$SourceRoot = '',
    [string]$PluginFolderName = 'DouluoDalu'
)

$ErrorActionPreference = 'Stop'

# -DryRun / -WhatIf 只报告不写；两者等价（本脚本不用 CmdletBinding，避免 -WhatIf 与公共参数撞名）
$planOnly = ($DryRun -or $WhatIf)

function Write-Section([string]$text) {
    Write-Output ''
    Write-Output "=== $text ==="
}
function Write-Step([string]$text) { Write-Output "  $text" }
function Write-WarnMsg([string]$text) { Write-Host "WARN  $text" -ForegroundColor Yellow }
function Write-ErrMsg([string]$text) { Write-Host "ERROR $text" -ForegroundColor Red }

function Get-Sha256([string]$path) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
    try { return (Get-FileHash -LiteralPath $path -Algorithm SHA256 -ErrorAction Stop).Hash }
    catch { return $null }
}

# 相对路径统一用正斜杠（与仓库其它脚本/清单一致）
function Get-RelPath([string]$baseDir, [string]$fullPath) {
    $base = $baseDir.Replace('\', '/').TrimEnd('/')
    $full = $fullPath.Replace('\', '/')
    if ($full.StartsWith($base, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $full.Substring($base.Length).TrimStart('/')
    }
    return (Split-Path -Leaf $full)
}

# 四表清单唯一真源（与 dev\build.ps1 / dev\check.ps1 同源解析 src\Core\CoreTableCatalog.cs，禁止手写数组）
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

# 内置技能库清单（全面工坊化波 0 · S1b）：与四表**严格分离**的第二清单，同样从
# src\Core\CoreTableCatalog.cs 解析，禁止手写文件名（dev\build.ps1 / dev\check.ps1 用同一份真源）。
# J 片补缺口：以前本脚本只认四表，内置库落在「data\ 下未纳入同步的文件」告警里被静默跳过 ——
# 插件目录缺 skill_baseline_v4.json 时宿主降级成空库，而 19 个武魂的 CSV 行已退役 ⇒
# 装出来的包「一个技能都没有」，端内极易误判成技能改动没生效。它的必装等级与四表相同。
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
    if ($names.Count -lt 1) {
        throw "CoreTableCatalog.BuiltinLibraryFiles 解析结果为空（内置技能库必须有清单项）"
    }
    return ,$names
}

# 旋转法阵随包素材清单（data\Vfx 15 键 = 常驻 8 + 瞬时纹样 2 + 元素纹层 4 + 自身法阵 1）：从 src\Core\VfxCatalog.cs 解析（ExpectedKeyCount 同源），
# 与 dev\build.ps1 / dev\check.ps1 同一份真源（禁止手写文件名）。以前本脚本只遍历 Sounds / Icons，
# 漏了 Vfx ⇒ 装机后插件 Data\Vfx 缺失，占位/AI 法阵贴图装不上（运行期只能退回程序化兜底）。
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

Write-Output '### dev\install-local.ps1 —— 本地自测装包（DLL + Data 全量同步 + 指纹核对）'
if ($planOnly) {
    Write-Output 'MODE  DryRun（只报告，不写任何文件）'
} else {
    Write-Output 'MODE  真实装包（会覆盖插件目录）'
}

# ---------- 1) 定位仓库根与游戏根 ----------
Write-Section '1) 环境定位'
if ([string]::IsNullOrWhiteSpace($SourceRoot)) {
    $root = Split-Path -Parent $PSScriptRoot
} else {
    $resolved = Resolve-Path -LiteralPath $SourceRoot -ErrorAction SilentlyContinue
    if ($null -eq $resolved) {
        Write-ErrMsg "指定的仓库根不存在: $SourceRoot"
        exit 1
    }
    $root = $resolved.Path
}
$root = $root.Replace('\', '/').TrimEnd('/')
if (-not (Test-Path -LiteralPath (Join-Path $root 'Directory.Build.props'))) {
    Write-ErrMsg "仓库根不含 Directory.Build.props，疑似路径不对: $root"
    exit 1
}
Write-Step "仓库根: $root"

$gameRootResolved = Resolve-Path -LiteralPath $ValheimDir -ErrorAction SilentlyContinue
if ($null -eq $gameRootResolved) {
    Write-ErrMsg "游戏根不存在: $ValheimDir（可用 -ValheimDir 指定）"
    exit 1
}
$gameRoot = $gameRootResolved.Path.Replace('\', '/').TrimEnd('/')
if (-not (Test-Path -LiteralPath (Join-Path $gameRoot 'BepInEx\plugins'))) {
    Write-ErrMsg "游戏根下没有 BepInEx\plugins，疑似不是 Valheim 目录: $gameRoot"
    exit 1
}
Write-Step "游戏根: $gameRoot"

$pluginDir = Join-Path $gameRoot ("BepInEx\plugins\" + $PluginFolderName)
$pluginDir = $pluginDir.Replace('\', '/')
$pluginDataDir = (Join-Path $pluginDir 'Data').Replace('\', '/')
Write-Step "插件目录: $pluginDir"
Write-Step "插件数据目录: $pluginDataDir"

# 单源版本号（Directory.Build.props），仅用于提示产物是否陈旧
$propsPath = Join-Path $root 'Directory.Build.props'
[xml]$propsXml = Get-Content -LiteralPath $propsPath -Raw -Encoding UTF8
$versionNode = $propsXml.SelectSingleNode('//ModVersion')
if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
    Write-ErrMsg "Directory.Build.props 中未定义 <ModVersion>"
    exit 1
}
$version = $versionNode.InnerText.Trim()
Write-Step "版本号(单源): $version"

# ---------- 2) 游戏运行检测 ----------
Write-Section '2) 游戏运行检测'
$running = @(Get-Process -Name 'valheim' -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    $pids = ($running | Select-Object -ExpandProperty Id) -join ', '
    if ($planOnly) {
        Write-WarnMsg "检测到 valheim.exe 正在运行（PID: $pids）——DryRun 不写任何文件，继续只读核对；"
        Write-WarnMsg '        去掉 -DryRun 后本次装包会被直接拒绝（必须先完全退出游戏）。'
    } else {
        Write-ErrMsg "检测到 valheim.exe 正在运行（PID: $pids），拒绝装包。"
        Write-ErrMsg '        插件 DLL 被游戏占用时覆盖会失败或让 BepInEx 读到半截文件，请先完全退出游戏再执行。'
        exit 1
    }
} else {
    Write-Step 'OK   未检测到 valheim.exe'
}

# ---------- 3) 组装同步清单 ----------
Write-Section '3) 同步清单（仓库真源 -> 插件目录）'
$dllSrc = Join-Path $root 'bin\Release\DouluoDalu.dll'
$pdbSrc = Join-Path $root 'bin\Release\DouluoDalu.pdb'
$dataSrcDir = Join-Path $root 'data'

$syncEntries = New-Object System.Collections.Generic.List[object]
$syncEntries.Add([pscustomobject]@{ Kind = 'DLL'; Relative = 'DouluoDalu.dll'; Source = $dllSrc; Required = $true }) | Out-Null
$syncEntries.Add([pscustomobject]@{ Kind = 'DLL'; Relative = 'DouluoDalu.pdb'; Source = $pdbSrc; Required = $false }) | Out-Null

$coreTables = Get-CoreTableFiles
foreach ($csv in $coreTables) {
    $src = Join-Path $dataSrcDir $csv
    $syncEntries.Add([pscustomobject]@{ Kind = 'CSV'; Relative = ('Data/' + $csv); Source = $src; Required = $true }) | Out-Null
}

# 内置技能库：必装等级与四表相同（Kind=LIB 便于报告里一眼区分「CSV 表」与「非 CSV 随包资产」）
$builtinLibraryFiles = Get-BuiltinLibraryFiles
foreach ($lib in $builtinLibraryFiles) {
    $src = Join-Path $dataSrcDir $lib
    $syncEntries.Add([pscustomobject]@{ Kind = 'LIB'; Relative = ('Data/' + $lib); Source = $src; Required = $true }) | Out-Null
}

foreach ($sub in @('Sounds', 'Icons')) {
    $subDir = Join-Path $dataSrcDir $sub
    if (-not (Test-Path -LiteralPath $subDir)) {
        Write-ErrMsg "缺少真源目录: $subDir"
        exit 1
    }
    $files = @(Get-ChildItem -LiteralPath $subDir -File -Recurse -ErrorAction SilentlyContinue)
    if ($files.Count -eq 0) {
        Write-ErrMsg "真源目录为空: $subDir"
        exit 1
    }
    foreach ($f in $files) {
        $rel = 'Data/' + $sub + '/' + (Get-RelPath $subDir $f.FullName)
        $syncEntries.Add([pscustomobject]@{ Kind = 'Asset'; Relative = $rel; Source = $f.FullName; Required = $true }) | Out-Null
    }
    Write-Step ("真源目录 {0}: {1} 个文件" -f $sub, $files.Count)
}

# 旋转法阵随包素材（data\Vfx 15 键（含元素纹层 + 自身法阵））：按 VfxCatalog.VfxKeys 入册并 fail-closed 核对目录（缺键/游离文件/非 png 均报错），
# 口径与 dev\build.ps1 打包段一致；入册的 Kind=Asset 会被「data\ 下未纳入同步」告警与第 5 步指纹核对自动覆盖。
$vfxKeys = Get-VfxKeys
$vfxSrcDir = Join-Path $dataSrcDir 'Vfx'
if (-not (Test-Path -LiteralPath $vfxSrcDir)) {
    Write-ErrMsg "缺少真源目录: $vfxSrcDir"
    exit 1
}
$vfxFiles = @(Get-ChildItem -LiteralPath $vfxSrcDir -File -ErrorAction SilentlyContinue)
foreach ($key in $vfxKeys) {
    $vfxFile = Join-Path $vfxSrcDir ($key + '.png')
    if (-not (Test-Path -LiteralPath $vfxFile)) {
        Write-ErrMsg ("缺少法阵素材文件: {0}" -f $vfxFile)
        exit 1
    }
}
foreach ($vf in $vfxFiles) {
    if (-not $vf.Name.EndsWith('.png')) {
        Write-ErrMsg ("data\Vfx 存在非 png 游离文件: {0}" -f $vf.Name)
        exit 1
    }
    $vfKey = [System.IO.Path]::GetFileNameWithoutExtension($vf.Name)
    if ($vfxKeys -notcontains $vfKey) {
        Write-ErrMsg ("data\Vfx 存在清单外游离 png: {0}" -f $vf.Name)
        exit 1
    }
}
if ($vfxFiles.Count -ne $vfxKeys.Count) {
    Write-ErrMsg ("data\Vfx 文件数 ({0}) 与 VfxCatalog.VfxKeys 键数 ({1}) 不一致" -f $vfxFiles.Count, $vfxKeys.Count)
    exit 1
}
foreach ($key in $vfxKeys) {
    $rel = 'Data/Vfx/' + $key + '.png'
    $src = Join-Path $vfxSrcDir ($key + '.png')
    $syncEntries.Add([pscustomobject]@{ Kind = 'Asset'; Relative = $rel; Source = $src; Required = $true }) | Out-Null
}
Write-Step ("真源目录 Vfx: {0} 个文件（VfxCatalog.VfxKeys {1} 键）" -f $vfxFiles.Count, $vfxKeys.Count)
Write-Step ("四表 CSV: {0} 个（{1}）" -f $coreTables.Count, ($coreTables -join ', '))
Write-Step ("内置技能库: {0} 个（{1}）" -f $builtinLibraryFiles.Count, ($builtinLibraryFiles -join ', '))
Write-Step ("同步条目合计: {0}" -f $syncEntries.Count)

# data\ 下未纳入同步的其它文件 -> 只告警（避免"仓库真源有了但没同步过去"的静默缺口）
$knownRel = @{}
foreach ($e in $syncEntries) { $knownRel[$e.Relative] = $true }
$unsynced = @()
if (Test-Path -LiteralPath $dataSrcDir) {
    foreach ($f in @(Get-ChildItem -LiteralPath $dataSrcDir -File -Recurse -ErrorAction SilentlyContinue)) {
        $rel = 'Data/' + (Get-RelPath $dataSrcDir $f.FullName)
        if (-not $knownRel.ContainsKey($rel)) { $unsynced += $rel }
    }
}
if ($unsynced.Count -gt 0) {
    Write-WarnMsg ("data\ 下有未纳入同步的文件（不会装包）: " + ($unsynced -join ', '))
}

# ---------- 4) 计划 / 执行 ----------
Write-Section '4) 文件同步'
$missingRequired = @()
$copyList = @()
$sameList = @()
foreach ($e in $syncEntries) {
    $srcHash = Get-Sha256 $e.Source
    if ($null -eq $srcHash) {
        if ($e.Required) {
            $missingRequired += $e.Relative
            Write-Step ("MISS  {0}  <- 仓库缺该文件: {1}" -f $e.Relative, $e.Source)
        } else {
            Write-Step ("SKIP  {0}  (可选文件不存在，跳过: {1})" -f $e.Relative, $e.Source)
        }
        continue
    }
    $dstPath = Join-Path $pluginDir $e.Relative.Replace('/', '\')
    $dstHash = Get-Sha256 $dstPath
    if ($srcHash -eq $dstHash) {
        $sameList += $e.Relative
        Write-Step ("SAME  {0}  (已一致，无需写入)" -f $e.Relative)
    } else {
        $copyList += $e
        $state = if ($null -eq $dstHash) { '目标缺失' } else { '内容不同' }
        if ($planOnly) {
            Write-Step ("PLAN  {0}  ({1}，DryRun 不写)" -f $e.Relative, $state)
        } else {
            $dstDir = Split-Path -Parent $dstPath
            if (-not (Test-Path -LiteralPath $dstDir)) {
                New-Item -ItemType Directory -Force -Path $dstDir | Out-Null
            }
            Copy-Item -LiteralPath $e.Source -Destination $dstPath -Force
            Write-Step ("COPY  {0}  ({1}，已写入)" -f $e.Relative, $state)
        }
    }
}
Write-Step ("统计: 需写入 {0}，已一致 {1}，缺真源 {2}" -f $copyList.Count, $sameList.Count, $missingRequired.Count)

# 插件目录里的退役/残留文件（例如已退场的旧五表）只报告不删除
$stale = @()
if (Test-Path -LiteralPath $pluginDataDir) {
    foreach ($f in @(Get-ChildItem -LiteralPath $pluginDataDir -File -Recurse -ErrorAction SilentlyContinue)) {
        $rel = 'Data/' + (Get-RelPath $pluginDataDir $f.FullName)
        if (-not $knownRel.ContainsKey($rel)) { $stale += $rel }
    }
}
if ($stale.Count -gt 0) {
    Write-WarnMsg ("插件 Data 下有仓库真源里不存在的残留文件（脚本不删，确认无用可手工清理）: " + ($stale -join ', '))
}

# ---------- 5) 指纹核对 ----------
Write-Section '5) 指纹核对（SHA-256，仓库真源 vs 插件目录；四表 CSV 与内置技能库同等待遇）'
$mismatch = @()
# 内置技能库与四表同一趟核对（J 片）：缺文件与内容陈旧在端内是同一个症状「技能不见了」，
# 所以它必须一起进 OK/MISMATCH 输出并计入 $mismatch（漏装 = 端内试玩的结论全作废）。
foreach ($table in ($coreTables + $builtinLibraryFiles)) {
    $rel = 'Data/' + $table
    $srcHash = Get-Sha256 (Join-Path $dataSrcDir $table)
    $dstHash = Get-Sha256 (Join-Path $pluginDataDir $table)
    if ($null -ne $srcHash -and $srcHash -eq $dstHash) {
        Write-Output ("OK         {0}  {1}" -f $rel, $srcHash.Substring(0, 16).ToLowerInvariant())
    } else {
        $mismatch += $rel
        $shown = if ($null -eq $dstHash) { '<缺失>' } else { $dstHash.Substring(0, 16).ToLowerInvariant() }
        Write-Output ("MISMATCH   {0}  仓库={1} 插件={2}" -f $rel, $(if ($null -eq $srcHash) { '<缺失>' } else { $srcHash.Substring(0, 16).ToLowerInvariant() }), $shown)
    }
}
foreach ($binName in @('DouluoDalu.dll', 'DouluoDalu.pdb')) {
    $binSrc = Join-Path (Join-Path $root 'bin\Release') $binName
    $binSrcHash = Get-Sha256 $binSrc
    $binDstHash = Get-Sha256 (Join-Path $pluginDir $binName)
    if ($null -eq $binSrcHash) {
        if ($binName -eq 'DouluoDalu.pdb') {
            Write-Output ("SKIP       {0}  （仓库无 pdb，可选，不阻断）" -f $binName)
        } else {
            $mismatch += $binName
            Write-Output ("MISMATCH   {0}  仓库=<缺失> 插件={1}" -f $binName, $(if ($null -eq $binDstHash) { '<缺失>' } else { $binDstHash.Substring(0, 16).ToLowerInvariant() }))
        }
    } elseif ($binSrcHash -eq $binDstHash) {
        Write-Output ("OK         {0}  {1}" -f $binName, $binSrcHash.Substring(0, 16).ToLowerInvariant())
    } else {
        $mismatch += $binName
        Write-Output ("MISMATCH   {0}  仓库={1} 插件={2}" -f $binName, $binSrcHash.Substring(0, 16).ToLowerInvariant(), $(if ($null -eq $binDstHash) { '<缺失>' } else { $binDstHash.Substring(0, 16).ToLowerInvariant() }))
    }
}
$dllSrcHash = Get-Sha256 $dllSrc
$assetTotal = 0
$assetBad = 0
foreach ($e in $syncEntries) {
    if ($e.Kind -ne 'Asset') { continue }
    $assetTotal++
    $srcHash = Get-Sha256 $e.Source
    $dstHash = Get-Sha256 (Join-Path $pluginDir $e.Relative.Replace('/', '\'))
    if ($null -eq $srcHash -or $srcHash -ne $dstHash) {
        $assetBad++
        $mismatch += $e.Relative
        Write-Output ("MISMATCH   {0}" -f $e.Relative)
    }
}
Write-Output ("资源文件(Sounds+Icons+Vfx): {0}/{1} 一致" -f ($assetTotal - $assetBad), $assetTotal)

# 产物是否陈旧（仅提示，不阻断）：DLL 文件版本 vs 单源版本号
if ($null -ne $dllSrcHash) {
    try {
        $dllVer = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dllSrc).FileVersion
        Write-Step ("产物 FileVersion: {0}；单源 ModVersion: {1}" -f $dllVer, $version)
        if ($null -ne $dllVer -and -not $dllVer.StartsWith($version)) {
            Write-WarnMsg "产物 FileVersion 与单源 ModVersion 前缀不一致，可能 bin\Release 是旧构建，建议先跑 dev\build.ps1。"
        }
    } catch {
        Write-Step '（无法读取 DLL 文件版本，跳过陈旧检测）'
    }
}

# ---------- 6) 结论 ----------
Write-Section '6) 结论'
if ($missingRequired.Count -gt 0) {
    Write-ErrMsg ("缺少必需真源，装包不完整: " + ($missingRequired -join ', '))
    Write-ErrMsg '请先跑 dev\build.ps1 生成 bin\Release\DouluoDalu.dll，并确认 data\ 四表与内置技能库齐全。'
    exit 1
}
if ($planOnly) {
    if ($mismatch.Count -eq 0) {
        Write-Output 'DryRun 通过：插件目录当前已与仓库真源一致，真实装包不会有任何写入。'
    } else {
        Write-Output ("DryRun 通过：真实装包将修正 {0} 处差异（{1}）。" -f $mismatch.Count, ($mismatch -join ', '))
    }
    Write-Output '提示：确认无误后去掉 -DryRun 重跑（游戏必须先退出）。'
    exit 0
}
if ($mismatch.Count -gt 0) {
    Write-ErrMsg ("装包后指纹核对仍有 {0} 处不一致: {1}" -f $mismatch.Count, ($mismatch -join ', '))
    exit 1
}
Write-Output ("装包完成：DLL + {0} 张 CSV + {1} 个内置技能库 + {2} 个资源文件全部一致（版本 {3}）。" -f $coreTables.Count, $builtinLibraryFiles.Count, $assetTotal, $version)
exit 0
