param(
    [switch]$UpdateBaseline,
    [string]$ValheimDir = 'E:\steam\steamapps\common\Valheim',
    [string]$JotunnDll = '',
    # 可选：Gate d 的测试输出目录（-p:OutDir）。不给 ⇒ 仍走 tests.csproj 的默认共享目录，行为与历史逐字一致。
    [string]$TestOutDir = '',
    # 可选：白名单门（b/d）首红记码继续，替代旧日「逐字节临时副本改 b/d 的 exit」做法。
    [switch]$KnownRedContinue,
    # [dist 污染工具缺陷·方案 C] 只跳过 Gate e（不调 build.ps1 重打包、不校验双 zip），其余门照跑。
    # 默认 false ⇒ 行为与历史一致。**发布验收必须不带 -SkipGateE**（打包与双 zip 把关由发布链独占）。
    [switch]$SkipGateE
)

# [dist 污染工具缺陷·方案 C · 发布把关铁律]
# 回归（dev/regression.ps1）默认带 -SkipGateE / -NoPackage，目的是「不碰 dist 发布物」；
# 代价＝回归不再验打包与双 zip 一致性。**该把关不被削弱的前提：发布验收必须不带这两个开关**——
# 发布/发朋友前的打包验收一律无参跑 `dev/check.ps1`（Gate e 会无参调 dev/build.ps1 重打得新鲜双 zip 再逐项校验）
# 与 `dev/build.ps1`（不带 -NoPackage）。本铁律由 tests/DistPackagingGuardTests.cs 锁住，不得删。

$ErrorActionPreference = 'Stop'

# PowerShell 5.1 的坑（实证）：原生命令写 stderr 时，若调用方在 PS 内用 `2>&1 | Tee-Object` 收日志，
# stderr 会被包成 NativeCommandError **终止错误** —— 白名单红（Gate b 的 GateTool FAIL 行）会直接抛出，
# 根本走不到记码那一步。故只在该开关下把 EAP 降到 Continue（`throw` 在任何 EAP 下仍是终止错误）。
if ($KnownRedContinue) { $ErrorActionPreference = 'Continue' }

$root = Split-Path -Parent $PSScriptRoot
$sw = [System.Diagnostics.Stopwatch]::StartNew()

# ---- 门禁结果收敛（2026-12-07 批 C：把旧日「临时副本改 b/d exit」正式工具化）----
# 默认（无参数）：任一非零立即 `exit <该门退出码>` —— 与历史行为逐字节一致。
# -KnownRedContinue：**只**对白名单门（b 的 catch 棘轮 12>11、d 的 StatCap 3 红）记码放行并继续；
# 其余门（a 构建/PE、c 数据、c-e 互审、e 打包、f 文档与外放包）一旦红仍立即停手 —— 那些门红=真坏了，
# 继续跑只会拿上一步的陈旧产物骗绿。
$recordableGates = @('b', 'd')
$knownRed = [System.Collections.Generic.List[string]]::new()

function Assert-Gate {
    param([string]$Gate, [int]$Code)
    if ($Code -eq 0) { return }
    if (-not ($KnownRedContinue -and ($recordableGates -contains $Gate))) { exit $Code }
    $knownRed.Add($Gate + '=' + $Code) | Out-Null
    Write-Output ("[KnownRed] Gate " + $Gate + " exit=" + $Code + " ⇒ 白名单红，记码放行继续")
}

# 工具链环境隔离（E 盘）
$env:DOTNET_ROOT = 'E:\tools\dotnet'
$env:NUGET_PACKAGES = 'E:\tools\nuget-packages'
$env:DOTNET_CLI_HOME = 'E:\tools\dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

$dotnet = Join-Path $env:DOTNET_ROOT 'dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) {
    throw "未找到 .NET 8 SDK: $dotnet"
}

$propsPath = Join-Path $root 'Directory.Build.props'
[xml]$propsXml = Get-Content -LiteralPath $propsPath -Raw -Encoding UTF8
$version = $propsXml.SelectSingleNode('//ModVersion').InnerText.Trim()
if ([string]::IsNullOrWhiteSpace($version)) {
    throw "Directory.Build.props 中 <ModVersion> 为空"
}

Write-Output "=== [Gate a] Build Core & Plugin (Release, WarningsAsErrors) + PE Metadata Check ==="
$coreProj = Join-Path $root 'src\Core\DouluoDalu.Core.csproj'
$pluginProj = Join-Path $root 'DouluoDalu.csproj'
$gateProj = Join-Path $root 'dev\GateTool\GateTool.csproj'

& $dotnet build $coreProj -c Release --disable-build-servers -p:ValheimDir="$ValheimDir"
Assert-Gate 'a-core' $LASTEXITCODE

$buildArgs = @('build', $pluginProj, '-c', 'Release', '--disable-build-servers', "-p:ValheimDir=$ValheimDir")
if (-not [string]::IsNullOrWhiteSpace($JotunnDll)) { $buildArgs += "-p:JotunnDll=$JotunnDll" }
& $dotnet @buildArgs
Assert-Gate 'a-plugin' $LASTEXITCODE

& $dotnet build $gateProj -c Release --disable-build-servers
Assert-Gate 'a-gatetool' $LASTEXITCODE

$gateDll = Join-Path $root 'dev\GateTool\bin\Release\GateTool.dll'
$pluginDll = Join-Path $root 'bin\Release\DouluoDalu.dll'
$coreDll = Join-Path $root 'src\Core\bin\Release\DouluoDalu.Core.dll'

& $dotnet exec $gateDll check-pe $pluginDll $coreDll $version
Assert-Gate 'a-pe' $LASTEXITCODE

Write-Output "=== [Gate b] Roslyn AST Catch Dual Ratchet (empty / silent) ==="
$catchBase = Join-Path $root 'dev\baselines\catch_baseline.json'
$catchArgs = @('exec', $gateDll, 'check-catches', $root, $catchBase)
if ($UpdateBaseline) { $catchArgs += '--update-baseline' }
& $dotnet @catchArgs
Assert-Gate 'b' $LASTEXITCODE

Write-Output "=== [Gate c] M2 Four-Table + PCM .wav Check (check-data-v2) ==="
# 唯一数据门禁：四张真源表（wuhun / active / passive / presentation）+ data/Sounds/*.wav。
# 与 xUnit 的 FourCsvValidator 测试同源，但这里额外核 16-bit PCM 容器可读性与全量 `.wav` 零孤儿零漏检。
# 旧 check-data（5 表 + sound_orphan_baseline.json）已随工单 12 退役；
# 四表清单由 GateTool 从 Core 真源 CoreTableCatalog.CoreTableFiles 反射读取。
& $dotnet exec $gateDll check-data-v2 $root $coreDll
Assert-Gate 'c' $LASTEXITCODE

Write-Output "=== [Gate c/e] Four-Table Whitelist Single-Source Interlock (check-table-whitelist) ==="
# 四表白名单四方互审：Core 真源 ↔ CoreTableCatalog.cs / DataPaths.cs / FourCsvValidator.cs /
# build.ps1 / check.ps1 / regression.ps1 指纹断言 / 指纹单测，任一处顺序或集合漂移立即失败。
& $dotnet exec $gateDll check-table-whitelist $root $coreDll
Assert-Gate 'ce' $LASTEXITCODE

Write-Output "=== [Gate d] Offline xUnit Tests (--no-restore) ==="
$testProj = Join-Path $root 'tests\DouluoDalu.Tests.csproj'
$testAssets = Join-Path $root 'tests\obj\project.assets.json'
if (-not (Test-Path -LiteralPath $testAssets)) {
    & $dotnet restore $testProj --source $env:NUGET_PACKAGES --disable-build-servers
    Assert-Gate 'd-restore' $LASTEXITCODE
}
# -TestOutDir（可选）：tests.csproj 默认把输出放在 `$(_TestsHomeRoot)\test-bin\DouluoDalu.Tests\<cfg>\`，
# 那是**全机所有 worktree 共写的同一个 bin**（Gate d 唯一的跨树共享写点）。给了本参数就追加 -p:OutDir
# 把产物切到隔离目录；**不给则命令行动线与历史逐字一致**（不加 -p:OutDir、不建目录、不打印），行为不变。
$testArgs = @('test', $testProj, '-c', 'Release', '--no-restore', '--disable-build-servers')
if (-not [string]::IsNullOrWhiteSpace($TestOutDir)) {
    $isolatedOut = [System.IO.Path]::GetFullPath($TestOutDir)
    if (-not (Test-Path -LiteralPath $isolatedOut)) {
        [void](New-Item -ItemType Directory -Force -Path $isolatedOut)
    }
    Write-Output ("[Gate d] 隔离输出目录（-p:OutDir）= " + $isolatedOut)
    $testArgs += "-p:OutDir=$isolatedOut"
}
& $dotnet @testArgs
Assert-Gate 'd' $LASTEXITCODE

if ($SkipGateE) {
    Write-Output "=== [Gate e] SKIPPED -SkipGateE: 未调 build.ps1 重打包、未校验双 zip（仅限本地回归；发布验收必须不带 -SkipGateE）==="
    $manualCount = -1
    $managerCount = -1
} else {
Write-Output "=== [Gate e] Single-Source Version & Dual-Zip Whitelist Check ==="
$buildScript = Join-Path $root 'dev\build.ps1'
$pkgArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $buildScript, '-ValheimDir', $ValheimDir)
if (-not [string]::IsNullOrWhiteSpace($JotunnDll)) { $pkgArgs += @('-JotunnDll', $JotunnDll) }
& powershell.exe @pkgArgs
Assert-Gate 'e' $LASTEXITCODE

# 1) 单源版本一致性校验：Directory.Build.props / manifest.json / DLL FileVersionInfo / CHANGELOG.md / zip 文件名
$manifestPath = Join-Path $root 'dist\DouluoDalu\manifest.json'
$manifestObj = ([System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8)) | ConvertFrom-Json
if ($manifestObj.version_number -ne $version) {
    throw "manifest.json version_number ($($manifestObj.version_number)) != Directory.Build.props ModVersion ($version)"
}

$fvi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($pluginDll)
if ($fvi.ProductVersion -ne $version -or -not ($fvi.FileVersion.StartsWith($version + '.'))) {
    throw "DLL FileVersionInfo mismatch: ProductVersion=$($fvi.ProductVersion), FileVersion=$($fvi.FileVersion), expected $version"
}

$changelogPath = Join-Path $root 'dist\DouluoDalu\CHANGELOG.md'
$changelogLines = [System.IO.File]::ReadAllLines($changelogPath, [System.Text.Encoding]::UTF8)
$firstHeadingVer = $null
foreach ($cl in $changelogLines) {
    if ($cl -match '^\s*##\s+([0-9]+\.[0-9]+\.[0-9]+)\b') {
        $firstHeadingVer = $Matches[1]
        break
    }
}
if ($firstHeadingVer -ne $version) {
    throw "CHANGELOG.md first version heading ($firstHeadingVer) != ModVersion ($version)"
}

$manualZip = Join-Path $root ("dist\魂环修炼-$version-手动解压版.zip")
$managerZip = Join-Path $root ("dist\魂环修炼-$version-管理器导入版.zip")
if (-not (Test-Path -LiteralPath $manualZip)) { throw "缺少手动解压发布包: $manualZip" }
if (-not (Test-Path -LiteralPath $managerZip)) { throw "缺少管理器导入发布包: $managerZip" }

# 2) 使用 System.IO.Compression.ZipFile 核查两份 zip 必含条目与严禁泄露项
Add-Type -AssemblyName System.IO.Compression.FileSystem

# M2 四表真源：发包 Data/ 必含项，从 src/Core/CoreTableCatalog.cs 唯一真源解析（M3 工单 09 收口，禁止手写数组），
# 必须与 dev/build.ps1 的 `$csvFiles` 一致（旧五表已随工单 12 退役，Gate e 只认四表白名单）；
# GateTool `check-table-whitelist` 已强制互审脚本引用与真源一致。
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
$dataNames = Get-CoreTableFiles

# 全面工坊化波 0 · S1b：内置技能库文件（`Data/` 下**不是 CSV** 的随包只读资产）第二清单。
# 与四表严格分离（四表必须恰 4 张）；本清单必须与 dev/build.ps1 的 `$builtinLibraryFiles` 一致，
# 且两份 zip 的必含项都要含它（S1b 自身实现：required 清单漏了内置库 = 打包静默丢资产）。
# GateTool `check-table-whitelist` 第 9 项已互审本脚本与真源一致（禁止手写文件名）。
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
$builtinNames = Get-BuiltinLibraryFiles

# M4 工单 09：自绘图标 71 键真源（物品图标 14 + HUD 状态格白剪影 57），从 src/Core/IconCatalog.cs 解析（仿 Get-CoreTableFiles，禁止手写死清单）；
# 必须与 dev/build.ps1 的 `$iconKeys` 一致；GateTool `check-table-whitelist` 第 8 项互审强制两者与真源一致。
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
# 必须与 dev/build.ps1 的 `$vfxKeys` 一致；GateTool `check-table-whitelist` 第 10 项互审强制两者与真源一致。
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
$docNames = @('README.md', '玩家手册.md', '配置说明.md', 'CHANGELOG.md')

$manualRequired = @('BepInEx/plugins/DouluoDalu/DouluoDalu.dll')
foreach ($d in $dataNames) { $manualRequired += "BepInEx/plugins/DouluoDalu/Data/$d" }
foreach ($d in $builtinNames) { $manualRequired += "BepInEx/plugins/DouluoDalu/Data/$d" }
foreach ($k in $iconKeys) { $manualRequired += "BepInEx/plugins/DouluoDalu/Data/Icons/$k.png" }
foreach ($k in $vfxKeys) { $manualRequired += "BepInEx/plugins/DouluoDalu/Data/Vfx/$k.png" }
foreach ($doc in $docNames) { $manualRequired += $doc }

$managerRequired = @('manifest.json', 'icon.png', 'plugins/DouluoDalu/DouluoDalu.dll')
foreach ($d in $dataNames) { $managerRequired += "plugins/DouluoDalu/Data/$d" }
foreach ($d in $builtinNames) { $managerRequired += "plugins/DouluoDalu/Data/$d" }
foreach ($k in $iconKeys) { $managerRequired += "plugins/DouluoDalu/Data/Icons/$k.png" }
foreach ($k in $vfxKeys) { $managerRequired += "plugins/DouluoDalu/Data/Vfx/$k.png" }
foreach ($doc in $docNames) { $managerRequired += $doc }

function Assert-ZipWhitelist([string]$zipPath, [string[]]$requiredEntries, [string]$dataSoundsPrefix, [string]$dataIconsPrefix, [string]$dataVfxPrefix, [string]$expectedVer) {
    $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $entries = @($zip.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
        $entrySet = New-Object System.Collections.Generic.HashSet[string] ([System.StringComparer]::Ordinal)
        foreach ($e in $entries) { [void]$entrySet.Add($e) }

        foreach ($req in $requiredEntries) {
            if (-not $entrySet.Contains($req)) {
                throw "Zip '$zipPath' missing required entry: $req"
            }
        }

        foreach ($e in $entries) {
            if ($e -match '\.(pdb|deps\.json|cs|xlsx)$' -or $e -match '(^|/)README_EN\.md$') {
                throw "Zip '$zipPath' contains forbidden file: $e"
            }
            $isRequired = $requiredEntries -contains $e
            $isAllowedSound = $e.StartsWith($dataSoundsPrefix, [System.StringComparison]::Ordinal) -and ($e -match '\.wav$')
            $isAllowedIcon = $e.StartsWith($dataIconsPrefix, [System.StringComparison]::Ordinal) -and ($e -match '\.png$')
            $isAllowedVfx = $e.StartsWith($dataVfxPrefix, [System.StringComparison]::Ordinal) -and ($e -match '\.png$')
            # README 配图（build.ps1 把 dist/DouluoDalu/images 复制到两个 zip 的根目录 images/ 子目录，README 以相对路径 images/xxx.png 引用）
            $isAllowedImage = $e.StartsWith('images/', [System.StringComparison]::Ordinal) -and ($e -match '\.png$')
            if (-not $isRequired -and -not $isAllowedSound -and -not $isAllowedIcon -and -not $isAllowedVfx -and -not $isAllowedImage) {
                throw "Zip '$zipPath' contains unapproved entry outside whitelist: $e"
            }
        }

        if ($entrySet.Contains('manifest.json')) {
            $me = $zip.GetEntry('manifest.json')
            $sr = New-Object System.IO.StreamReader($me.Open(), [System.Text.Encoding]::UTF8)
            try {
                $mObj = ($sr.ReadToEnd()) | ConvertFrom-Json
                if ($mObj.version_number -ne $expectedVer) {
                    throw "Zip '$zipPath' manifest.json version_number ($($mObj.version_number)) != $expectedVer"
                }
            }
            finally {
                $sr.Dispose()
            }
        }
        return $entries.Count
    }
    finally {
        $zip.Dispose()
    }
}

$manualCount = Assert-ZipWhitelist $manualZip $manualRequired 'BepInEx/plugins/DouluoDalu/Data/Sounds/' 'BepInEx/plugins/DouluoDalu/Data/Icons/' 'BepInEx/plugins/DouluoDalu/Data/Vfx/' $version
$managerCount = Assert-ZipWhitelist $managerZip $managerRequired 'plugins/DouluoDalu/Data/Sounds/' 'plugins/DouluoDalu/Data/Icons/' 'plugins/DouluoDalu/Data/Vfx/' $version
}

Write-Output "=== [Gate f] Skill-Docs <-> Four-Table Sync (gen_skill_docs --check) ==="
# 文档↔四表一致性（只读，不写盘）：docs/魂技一览.md 与 docs/技能定制表.md 必须逐字节等于
# dev/gen_skill_docs.py 从四表现算的渲染结果。生成器内部先跑 Fail-Fast 不变量（四表行数 / skill_id 主键 /
# 枚举词表与 effects 键白名单（正则取自 src/Core/SkillV2Enums.cs）/ anim_spec 动作名对基线），任一条不满足即红。
# 修法：改了 data/*.csv 或模板后跑 `python dev/gen_skill_docs.py` 重新生成，再提交。
$docsGen = Join-Path $root 'dev\gen_skill_docs.py'
if (-not (Test-Path -LiteralPath $docsGen)) {
    throw "缺少文档生成器: $docsGen"
}

# python 探测：py -3 -> python -> py -3.12 -> 明确报错（禁止静默跳过，否则门禁形同不存在）
# 注：本机 py 启动器的默认 3.14 安装缺失时 `py -3` 会失败，故多一层 `py -3.12` 兜底；
# 探测期间的失败输出必须不打断脚本，故临时把 ErrorActionPreference 降到 Continue。
$pythonExe = $null
$pythonArgs = @()
$eapPrev = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    foreach ($probe in @(@('py', '-3'), @('python', $null), @('py', '-3.12'))) {
        $exe = $probe[0]
        $pre = @()
        if ($probe[1]) { $pre = @($probe[1]) }
        $cmd = Get-Command $exe -ErrorAction SilentlyContinue
        if (-not $cmd) { continue }
        & $exe @pre -c "import sys; sys.exit(0 if sys.version_info[0] == 3 else 1)" 2>$null 1>$null
        if ($LASTEXITCODE -eq 0) {
            $pythonExe = $exe
            $pythonArgs = $pre
            break
        }
    }
}
finally {
    # 无论探测是否抛/被打断，都必须把 ErrorActionPreference 还原回入口值（默认 Stop；-KnownRedContinue 时为 Continue）
    $ErrorActionPreference = $eapPrev
}
if (-not $pythonExe) {
    throw "Gate f 需要 Python 3（探测顺序：py -3 / python / py -3.12），均不可用。请安装 Python 3、或加进 PATH、或装 py 启动器。"
}
$pythonCmd = (@($pythonExe) + $pythonArgs) -join ' '
Write-Output ("[Gate f] python = " + $pythonCmd)

& $pythonExe @pythonArgs $docsGen --check --root $root
if ($LASTEXITCODE -ne 0) {
    Write-Output "[Gate f] FAIL 文档与四表不同步（修法：$pythonCmd dev/gen_skill_docs.py）"
}
Assert-Gate 'f-docs' $LASTEXITCODE

# M8-18a：AI 外放包产物同步（只读，不写盘）：dev/ai-schema-pack/ 四个产物（schema.json / vocabulary.md /
# examples.json / README.md）必须逐字节等于 src/Core/SkillSchemaExporter.cs 现取 04 元数据/枚举真源生成的输出。
# 修法：改动导出器或 04 真源后跑 `GateTool gen-schema-pack <root> <coreDll>` 重新生成再提交。
& $dotnet exec $gateDll gen-schema-pack $root $coreDll --check
if ($LASTEXITCODE -ne 0) {
    Write-Output "[Gate f] FAIL AI 外放包产物不同步（修法：GateTool gen-schema-pack）"
}
Assert-Gate 'f-schema' $LASTEXITCODE

# 工坊五层模型参数元数据外放产物（只读，不写盘）：dev/ai-schema-pack/forge-schema.json 必须逐字节等于
# src/Core/ForgeFieldMetaTable.cs 现取生成的输出。
# 修法：改动元数据表或导出器后跑 `GateTool gen-forge-schema <root> <coreDll>` 重新生成再提交。
& $dotnet exec $gateDll gen-forge-schema $root $coreDll --check
if ($LASTEXITCODE -ne 0) {
    Write-Output "[Gate f] FAIL 工坊参数元数据外放产物不同步（修法：GateTool gen-forge-schema）"
}
Assert-Gate 'f-forge-schema' $LASTEXITCODE

# 工坊参数表（只读，不写盘）：docs/工坊参数表.md 必须逐字节等于 dev/gen_forge_docs.py 从
# dev/ai-schema-pack/forge-schema.json 现渲染的结果。生成器内部先跑 Fail-Fast 不变量（field_count 一致 /
# 层名闭集与层序 / Select 必有枚举或目录引用 / 隐藏字段必有自动规则）。
# 修法：改了元数据表或 json 后跑 `python dev/gen_forge_docs.py` 重新生成，再提交。
# python 探测链与上方 f-docs 同一份（py -3 -> python -> py -3.12，不可用时 f-docs 段已 throw）。
$forgeDocsGen = Join-Path $root 'dev\gen_forge_docs.py'
if (-not (Test-Path -LiteralPath $forgeDocsGen)) {
    throw "缺少工坊参数表生成器: $forgeDocsGen"
}
& $pythonExe @pythonArgs $forgeDocsGen --check --root $root
if ($LASTEXITCODE -ne 0) {
    Write-Output "[Gate f] FAIL 工坊参数表与 forge-schema.json 不同步（修法：$pythonCmd dev/gen_forge_docs.py）"
}
Assert-Gate 'f-forge-docs' $LASTEXITCODE

$sw.Stop()
if ($SkipGateE) {
    Write-Output "GATE E SKIPPED -> v$version（未重打包/未校验双 zip；发布验收必须不带 -SkipGateE）"
} else {
    Write-Output "VERSION & ZIP OK -> v$version (manual=$manualCount entries, manager=$managerCount entries)"
}
if ($knownRed.Count -gt 0) {
    # 记码模式且有白名单红：不得打印 PASSED（逐字保留给真全绿），退出码取首笔 ——
    # 让调用方仍然看得见「这不是全绿」，而不是靠人记得去翻 [KnownRed] 行。
    Write-Output ("[KnownRed] gate exits: " + ($knownRed -join ' '))
    Write-Output ("ALL CHECKS COMPLETED in " + [Math]::Round($sw.Elapsed.TotalSeconds, 2) + "s（" + $knownRed.Count + " 个白名单门记码放行）")
    exit ([int]($knownRed[0].Substring($knownRed[0].IndexOf('=') + 1)))
}
Write-Output ("ALL CHECKS PASSED in " + [Math]::Round($sw.Elapsed.TotalSeconds, 2) + "s")
