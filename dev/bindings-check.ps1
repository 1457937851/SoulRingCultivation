# 离线校验：DouluoDalu.dll 对 Valheim 游戏程序集（assembly_valheim / UnityEngine.* / mscorlib …）
# 以及前置程序集（BepInEx / 0Harmony / Jotunn）的每一条元数据引用，在当前游戏版本里是否仍逐条绑定。
#
# 为什么要有它（教训来源）：游戏更新后 Valheim 会改名、搬走或改签名若干类型/成员，而这类破坏在
# C# 编译期完全看不见（编译时对的是本地存档的引用程序集）。端内表现是插件加载即崩或
# MissingMethodException，排查方向会被带进业务代码。本脚本用 Mono.Cecil 只读元数据，在
# 「装包 / 起游戏」之前秒级给出结论。
#
# 硬边界：它只看元数据引用。Harmony 的字符串 patch 名、反射按字符串查的类型/成员名都不在视野内
# —— 这两类要另配一套字符串对照（尚未建）。
#
# 为什么独立、不并进 check.ps1 / build.ps1：valheim-bindings 是 net10.0 应用，而 dev\build.ps1
# 顶部把 DOTNET_ROOT 钉死成 E:\tools\dotnet（8.0.x）供整条 Gate 链使用。塞进同一条链会逼全链
# 平滑升运行时；而本检查只在「游戏更新之后」才需要跑，没有必要常驻门禁。
#
# 用法:
#   powershell -NoProfile -ExecutionPolicy Bypass -File dev\bindings-check.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File dev\bindings-check.ps1 -ModDll "E:\...\DouluoDalu.dll"
#   powershell -NoProfile -ExecutionPolicy Bypass -File dev\bindings-check.ps1 -GameFile "E:\pinned\assembly_valheim.dll" -FailOnAccess
#   可选参数: -ValheimDir <游戏根> -Require "BepInEx,0Harmony,Jotunn"
#
# 退出码（**只认退出码**：末行可能仍写 PASS 而 exit=1）：
#   0 = 被检查的引用全部绑定（≠ 一定能跑）
#   1 = 存在 MISSING（逐条 MISSING / used by / instead: 已现形）
#   2 = 输入错 / 缺必需程序集 / 读不动 —— **绝不能当通过**
param(
    [string]$ModDll = 'bin\Release\DouluoDalu.dll',
    [string]$ValheimDir = 'E:\steam\steamapps\common\Valheim',
    [switch]$FailOnAccess,
    [string]$GameFile = '',
    [string]$Require = 'BepInEx,0Harmony,Jotunn'
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot

# valheim-bindings 是 net10.0 应用。若继承 build.ps1 设的 DOTNET_ROOT（8.0.x）会直接 exit 150
# （"You must install or update .NET"），所以这里强制覆盖到 .NET 10 目录。
$env:DOTNET_ROOT = 'E:\tools\dotnet10'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

# 工具输出含中文目录名（plugins\前置：Jotunn），控制台按 UTF-8 解码才不会打出乱码路径
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }

$bindingsExe = 'E:\tools\vt-tools\bindings\valheim-bindings.exe'

function Write-Section([string]$text) {
    Write-Output ''
    Write-Output "=== $text ==="
}
function Write-ErrMsg([string]$text) { Write-Host "ERROR $text" -ForegroundColor Red }

# md5 + 字节数 + mtime：留档「这次校验用的是哪一对组合」，事后对账只认这一行
function Get-Fingerprint([string]$path) {
    $item = Get-Item -LiteralPath $path
    $md5 = (Get-FileHash -LiteralPath $path -Algorithm MD5).Hash.ToLowerInvariant()
    return ("md5={0} size={1} mtime={2}" -f $md5, $item.Length, $item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))
}

# -ModDll / -GameFile 都支持「相对仓库根」与「绝对路径」两种写法
function Resolve-InputPath([string]$path) {
    if ([System.IO.Path]::IsPathRooted($path)) { return [System.IO.Path]::GetFullPath($path) }
    return [System.IO.Path]::GetFullPath((Join-Path $root $path))
}

$modPath = Resolve-InputPath $ModDll
$managedDir = Join-Path $ValheimDir 'valheim_Data\Managed'
$coreDir = Join-Path $ValheimDir 'BepInEx\core'
$jotunnDir = Join-Path $ValheimDir 'BepInEx\plugins\前置：Jotunn'

$gameFileMode = ($GameFile.Trim() -ne '')
$gameFilePath = ''
$gameAsmPath = Join-Path $managedDir 'assembly_valheim.dll'
if ($gameFileMode) {
    $gameFilePath = Resolve-InputPath $GameFile
    # --game-file 对该程序集名优先于 --game-dir（实测：输出行会打印快照路径），故快照即替代品
    $gameAsmPath = $gameFilePath
}

Write-Section 'bindings-check：离线引用绑定校验（元数据层）'
Write-Output "[工具] $bindingsExe"
Write-Output "[环境] DOTNET_ROOT=$env:DOTNET_ROOT（强制 .NET 10，覆盖 build.ps1 的 8.0）"
Write-Output "[参数] FailOnAccess=$($FailOnAccess.IsPresent) Require=$Require GameFile=$gameFileMode"
if (Test-Path -LiteralPath $modPath -PathType Leaf) {
    Write-Output "[mod ] $modPath"
    Write-Output ("       " + (Get-Fingerprint $modPath))
}
else {
    Write-Output "[mod ] <缺失> $modPath"
}
if (Test-Path -LiteralPath $gameAsmPath -PathType Leaf) {
    Write-Output "[游戏] $gameAsmPath"
    Write-Output ("       " + (Get-Fingerprint $gameAsmPath))
}
else {
    Write-Output "[游戏] <缺失> $gameAsmPath"
}

# 输入校验：任一条不满足即按工具语义退 2（绝不能当通过）
$inputErrors = @()
if (-not (Test-Path -LiteralPath $bindingsExe -PathType Leaf)) { $inputErrors += "找不到校验工具: $bindingsExe" }
if (-not (Test-Path -LiteralPath $modPath -PathType Leaf)) { $inputErrors += "找不到 mod.dll: $modPath" }
if (-not (Test-Path -LiteralPath $managedDir -PathType Container)) { $inputErrors += "找不到游戏托管目录: $managedDir（-ValheimDir 指错了？）" }
if (-not (Test-Path -LiteralPath $coreDir -PathType Container)) { $inputErrors += "找不到 BepInEx 目录: $coreDir（-ValheimDir 指错了？）" }
if (-not (Test-Path -LiteralPath $jotunnDir -PathType Container)) { $inputErrors += "找不到 Jotunn 目录: $jotunnDir（-ValheimDir 指错了？）" }
if ($gameFileMode -and -not (Test-Path -LiteralPath $gameFilePath -PathType Leaf)) { $inputErrors += "找不到 -GameFile 快照: $gameFilePath" }

$required = @($Require.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
if ($required.Count -eq 0) { $inputErrors += "-Require 解析后为空（本 mod 需要 BepInEx,0Harmony,Jotunn）" }

if ($inputErrors.Count -gt 0) {
    foreach ($msg in $inputErrors) { Write-ErrMsg $msg }
    Write-Output '[exit 2] 输入校验失败，未调用校验工具 —— 绝不能当通过'
    exit 2
}

# 三处 --game-dir 必须全给：只给 Managed 会让 BepInEx/0Harmony/Jotunn 的引用落进
# "Not checked (not supplied)" 被静默放过（139 条引用照样 exit 0）。
$argList = New-Object System.Collections.Generic.List[string]
$argList.Add($modPath)
$argList.Add('--game-dir'); $argList.Add($managedDir)
$argList.Add('--game-dir'); $argList.Add($coreDir)
$argList.Add('--game-dir'); $argList.Add($jotunnDir)
foreach ($name in $required) { $argList.Add('--require'); $argList.Add($name) }
if ($gameFileMode) { $argList.Add('--game-file'); $argList.Add($gameFilePath) }
if ($FailOnAccess) { $argList.Add('--fail-on-access') }
$argArray = $argList.ToArray()

Write-Section '调用（可复制复现）'
Write-Output ('"' + $bindingsExe + '" "' + ($argArray -join '" "') + '"')
Write-Output ''

$sw = [System.Diagnostics.Stopwatch]::StartNew()
& $bindingsExe @argArray
$exitCode = $LASTEXITCODE
$sw.Stop()
if ($null -eq $exitCode) { $exitCode = 2 }

Write-Section '结论（只认退出码）'
switch ([int]$exitCode) {
    0 { Write-Output '[exit 0] 被检查的引用全部逐条绑定 —— 不等于一定能跑（字符串 patch 名 / 反射查名不在此范围）' }
    1 { Write-Output '[exit 1] 存在 MISSING 引用 —— 游戏程序集与本 mod 已不兼容，看上面逐条 MISSING / used by / instead:' }
    2 { Write-Output '[exit 2] 输入错 / 缺必需程序集 / 读不动 —— 绝不能当通过' }
    default { Write-Output ("[exit {0}] 非预期退出码 —— 按失败处理" -f $exitCode) }
}
Write-Output ("[耗时] 工具自身 " + [Math]::Round($sw.Elapsed.TotalSeconds, 2) + 's')
exit $exitCode
