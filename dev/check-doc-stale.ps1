#requires -Version 5.1
<#
dev/check-doc-stale.ps1 -- 文档/断言陈旧面独立校对报告（R-rb2 C2-9）

定位：独立报告工具，**明确不挂 Gate a-f**（不接入 dev/check.ps1、不参与任何 Gate 退出码）。
为什么：Gate f 四段是「生成物 <-> 生成器现算」的逐字节等值校验、有确定重生成命令可修；
本脚本是「人写文档 <-> 源码常量」的松散比对，红了没有重生成命令，只能人改 => 只出报告，
否则会把「需拍板的债」变成阻断所有施工的永久红。本脚本恒 exit 0（除非参数文件致命错误）。

覆盖 8 类（spec cleanup-debt-2026-12-15 C2-9）：
  1. 数值/字面锁比对（CSV 行数 / 配置版本 / yearMul 表 / 项目交接数字与 Gate 数）
  2. 旧技能名黑名单（码点构造，扫描 regression.ps1 去注释代码 + w4 runbook）
  3. 旧五表名扫描（docs/）
  4. dd_* 命令存在性（对 ConsoleCommands.cs 注册表）
  5. 码点扫描（守魄 U+5B88 U+9B44 正字；U+5B88 U+5FA1(误写) U+5B88 U+5FA1 应为 0 命中）
  6. 指纹/白名单清单（CoreTableCatalog <-> regression 指纹行 + 数据 md5 + SelfTest 行数常量）
  7. Gate b 白名单行号清单（dev/baselines/catch_baseline.json + 12 行号锚抽查）
  8. 注释内 file:数字 / :行号 漂移扫描（只报疑点，须现读确认，不可径直断言过期）
另：R6-1 重跑日志（UTF-16LE BOM FF FE）复核 PASS/FAIL 与族 A 44 / shock 并集 49 计数。
     **禁止按 UTF-8 读该日志**（grep 返 0 是最坏的假绿）。

用法：
  powershell -NoProfile -ExecutionPolicy Bypass -File dev\check-doc-stale.ps1 [-OutFile <path>]
#>
param(
    [string]$RepoRoot = '',
    [string]$W4Runbook = 'E:/tools/dd-backlog/in-client-regression-w4-runbook.md',
    [string]$R6Log = 'E:/tools/dd-backlog/skill-rewrite/_regression-r6-ingame/logs/15-runbook-rerun.log',
    [string]$OutFile = ''
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
$script:report = New-Object System.Collections.Generic.List[string]
$script:counts = @{}
$script:linesCache = @{}

function Add-Rpt([string]$line) { $script:report.Add($line) | Out-Null }
function Add-Issue([int]$cat, [string]$level, [string]$msg) {
    if (-not $script:counts.ContainsKey($cat)) { $script:counts[$cat] = 0 }
    $script:counts[$cat] = [int]$script:counts[$cat] + 1
    Add-Rpt ("  [{0}][{1}] {2}" -f $cat, $level, $msg)
}
function CodeStr([int[]]$codes) {
    $sb = New-Object System.Text.StringBuilder
    foreach ($c in $codes) { [void]$sb.Append([char]$c) }
    return $sb.ToString()
}
function Read-TextAuto([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $t = $null
    if ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xFE) {
        $t = [System.Text.Encoding]::Unicode.GetString($bytes, 2, $bytes.Length - 2)
    } elseif ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFE -and $bytes[1] -eq 0xFF) {
        $t = [System.Text.Encoding]::BigEndianUnicode.GetString($bytes, 2, $bytes.Length - 2)
    } elseif ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        $t = [System.Text.Encoding]::UTF8.GetString($bytes, 3, $bytes.Length - 3)
    } else {
        $t = [System.Text.Encoding]::UTF8.GetString($bytes)
    }
    return ($t -replace "`r`n", "`n")
}
function Get-FileLines([string]$path) {
    if ($script:linesCache.ContainsKey($path)) { return $script:linesCache[$path] }
    $t = Read-TextAuto $path
    if ($null -eq $t) { $script:linesCache[$path] = @(); return @() }
    $ls = @($t -split "`n")
    $script:linesCache[$path] = $ls
    return $ls
}
function Resolve-RepoFile([string]$name) {
    $name = $name -replace '\\', '/'
    $cands = New-Object System.Collections.Generic.List[string]
    $cands.Add((Join-Path $RepoRoot $name)) | Out-Null
    if ($name.Contains('/')) {
        if ($name -match '^Core/') { $cands.Add((Join-Path $RepoRoot ('src/' + $name))) | Out-Null }
        if ($name -match '^src/Core/') { }
    } else {
        $cands.Add((Join-Path $RepoRoot ('src/' + $name))) | Out-Null
        $cands.Add((Join-Path $RepoRoot ('src/Core/' + $name))) | Out-Null
        $cands.Add((Join-Path $RepoRoot ('tests/' + $name))) | Out-Null
        $cands.Add((Join-Path $RepoRoot ('dev/' + $name))) | Out-Null
    }
    foreach ($c in $cands) { if (Test-Path -LiteralPath $c) { return $c } }
    $base = Split-Path -Leaf $name
    $hit = Get-ChildItem -LiteralPath $RepoRoot -Recurse -File -Filter $base -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '\\(\.git|bin|obj)\\' } | Select-Object -First 1
    if ($null -ne $hit) { return $hit.FullName }
    return $null
}
function Strip-PsComments([string]$text) {
    $t = [regex]::Replace($text, '(?s)<#.*?#>', '')
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($l in ($t -split "`n")) {
        if ($l.TrimStart().StartsWith('#')) { continue }
        $out.Add($l) | Out-Null
    }
    return ($out -join "`n")
}
function Md5Of([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return '<missing>' }
    $md5 = [System.Security.Cryptography.MD5]::Create()
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $hash = $md5.ComputeHash($bytes)
    $md5.Dispose()
    return ([System.BitConverter]::ToString($hash) -replace '-', '').ToLowerInvariant()
}

Add-Rpt "=== dev/check-doc-stale.ps1 (R-rb2 C2-9) ==="
Add-Rpt ("RepoRoot = " + $RepoRoot)
Add-Rpt ("W4Runbook = " + $W4Runbook)
Add-Rpt ("R6Log     = " + $R6Log)
Add-Rpt "（独立报告：不挂 Gate a-f；恒 exit 0；只报疑点，施工前须现读确认）"

$regPath = Join-Path $RepoRoot 'dev\regression.ps1'
$regText = Read-TextAuto $regPath
$regCode = ''
if ($null -ne $regText) { $regCode = Strip-PsComments $regText }

# ============================== [1/8] 数值/字面锁比对 ==============================
Add-Rpt ""
Add-Rpt "=== [1/8] 数值/字面锁比对 ==="
$csvSpecs = @(
    @{ Name = 'wuhun'; File = 'data\wuhun.csv' },
    @{ Name = 'active'; File = 'data\active_skill_defs.csv' },
    @{ Name = 'passive'; File = 'data\passive_skill_defs.csv' },
    @{ Name = 'presentation'; File = 'data\skill_presentation.csv' }
)
$csvCounts = @{}
foreach ($sp in $csvSpecs) {
    $p = Join-Path $RepoRoot $sp.File
    if (Test-Path -LiteralPath $p) {
        $rows = @(Get-Content -LiteralPath $p -Encoding UTF8 | Where-Object { $_.Trim().Length -gt 0 })
        $csvCounts[$sp.Name] = [Math]::Max(0, $rows.Count - 1)
    } else {
        $csvCounts[$sp.Name] = -1
        Add-Issue 1 'WARN' ("CSV 缺失: " + $sp.File)
    }
}
Add-Rpt ("  INFO 实读 CSV 行数: wuhun={0} active={1} passive={2} presentation={3}" -f $csvCounts['wuhun'], $csvCounts['active'], $csvCounts['passive'], $csvCounts['presentation'])
if ($null -eq $regText) {
    Add-Issue 1 'WARN' 'dev/regression.ps1 不存在，跳过其字面锁比对'
} else {
    $expWuhun = 'Wuhun data loaded from csv: ' + $csvCounts['wuhun']
    if (-not $regText.Contains($expWuhun)) { Add-Issue 1 'WARN' ("regression.ps1 缺 '" + $expWuhun + "'（CSV 行数口径禁改 56，除非数据变了）") }
    $expSelf = "[SelfTest] PASS CSV health check (wuhun=$($csvCounts['wuhun']), active=$($csvCounts['active']), passive=$($csvCounts['passive']), presentation=$($csvCounts['presentation']))"
    if (-not $regText.Contains($expSelf)) { Add-Issue 1 'WARN' ("regression.ps1 SelfTest 断言与 CSV 行数不符；期望串: " + $expSelf) }
    $expLoaded = '[Skills] loaded 57 wuhun pools (active=1, passive=504, presentation=' + $csvCounts['presentation'] + ')'
    if (-not $regText.Contains($expLoaded)) { Add-Issue 1 'WARN' ("regression.ps1 缺 loaded 57 断言；期望串: " + $expLoaded) }
    if ($regText.Contains('loaded 56 wuhun pools')) { Add-Issue 1 'WARN' 'regression.ps1 仍含旧 loaded 56 wuhun pools' }
    # 禁误改：步长=15 / 上限=60 仍有效
    if ($regText -notmatch '年限倍率步长\s*=\s*15') { Add-Issue 1 'WARN' 'regression.ps1 缺 年限倍率步长=15 断言（禁误删：ConsoleCommands.cs 仍读 cfg）' }
    if ($regText -notmatch '年限倍率上限\s*=\s*60') { Add-Issue 1 'WARN' 'regression.ps1 缺 年限倍率上限=60 断言（禁误删：ConsoleCommands.cs 仍读 cfg）' }
}
# cfg 版本（真源 ConfigDefaultMigrationRules.cs）
$rulePath = Join-Path $RepoRoot 'src\Core\ConfigDefaultMigrationRules.cs'
$ruleText = Read-TextAuto $rulePath
if ($null -ne $ruleText) {
    $mm = [regex]::Match($ruleText, 'CurrentDefaultsVersion\s*=\s*(\d+)')
    if ($mm.Success) {
        $curVer = $mm.Groups[1].Value
        Add-Rpt ("  INFO ConfigDefaultMigrationRules.CurrentDefaultsVersion = " + $curVer)
        if ($null -ne $regText -and ($regText -notmatch ('默认值迁移版本\s*=\s*' + $curVer + '\b'))) {
            Add-Issue 1 'WARN' ("regression.ps1 未断言 默认值迁移版本=" + $curVer)
        }
        $ddText = Read-TextAuto (Join-Path $RepoRoot 'src\DouluoDalu.cs')
        if ($null -ne $ddText) {
            $needle = [string]([char]0xFF08) + $curVer + ' = ' + (CodeStr @(0x5DF2,0x6309,0x5F53,0x524D,0x9ED8,0x8BA4,0x503C,0x8BC4,0x4F30,0x8FC7)) + [string]([char]0xFF09)
            if (-not $ddText.Contains($needle)) {
                Add-Issue 1 'WARN' ("DouluoDalu.cs 描述串未写成当前版本号（期望含 " + $needle + "）")
            }
        }
    } else {
        Add-Issue 1 'WARN' 'ConfigDefaultMigrationRules.cs 未找到 CurrentDefaultsVersion'
    }
} else {
    Add-Issue 1 'WARN' 'src/Core/ConfigDefaultMigrationRules.cs 不存在'
}
# yearMul 期望表（公式现算，真源 ArchetypeRules.RingYearCoefficient）
if ($null -ne $regText) {
    $ymMatches = [regex]::Matches($regText, '@\{\s*Year\s*=\s*(\d+);\s*Expected\s*=\s*([0-9.]+)\s*\}')
    $denom = [Math]::Log10(1500000.0 / 10.0)
    if ($ymMatches.Count -eq 0) {
        Add-Issue 1 'WARN' 'regression.ps1 未找到 yearMul 期望表（@{ Year = N; Expected = X }）'
    }
    foreach ($m in $ymMatches) {
        $y = [double]$m.Groups[1].Value
        $exp = [double]$m.Groups[2].Value
        if ($y -le 10.0) { $v = 0.2 } else {
            $v = [Math]::Log10($y / 10.0) / $denom
            if ($v -lt 0.2) { $v = 0.2 }
            if ($v -gt 1.0) { $v = 1.0 }
        }
        if ([Math]::Abs($v - $exp) -gt 0.005) {
            Add-Issue 1 'WARN' ("yearMul(" + $y + ") 期望 " + $exp + " 与 RingYearCoefficient 现算 " + [Math]::Round($v, 4) + " 不符")
        }
    }
    Add-Rpt ("  INFO 已比对 yearMul 期望行 " + $ymMatches.Count + " 条（RingYearCoefficient 公式现算，容差 0.005）")
}
# 项目交接 数字/Gate 定性（只报陈旧；数字刷新归 ⑨）
$handoffPath = Join-Path $RepoRoot 'docs\项目交接.md'
$handoff = Read-TextAuto $handoffPath
if ($null -ne $handoff) {
    $props = Read-TextAuto (Join-Path $RepoRoot 'Directory.Build.props')
    if ($null -ne $props) {
        $vm = [regex]::Match($props, '<ModVersion>([^<]+)</ModVersion>')
        if ($vm.Success) {
            $ver = $vm.Groups[1].Value.Trim()
            if ($handoff -notmatch ('当前版本：\*\*' + [regex]::Escape($ver) + '\*\*')) {
                Add-Issue 1 'INFO' ("docs/项目交接.md 版本数字陈旧（真源 ModVersion=" + $ver + "；数字刷新移 ⑨，本脚本只报）")
            }
        }
    }
    $ccPath = Join-Path $RepoRoot 'src\ConsoleCommands.cs'
    $ccText = Read-TextAuto $ccPath
    if ($null -ne $ccText) {
        $cmdCount = ([regex]::Matches($ccText, 'Register(?:ReadOnly|AdminCheat)\("dd_[A-Za-z0-9_]+"')).Count
        $hm = [regex]::Match($handoff, '(\d+)\s*个\s*`dd_\*`')
        if ($hm.Success -and $hm.Groups[1].Value -ne [string]$cmdCount) {
            Add-Issue 1 'INFO' ("docs/项目交接.md 命令数陈旧（文中 " + $hm.Groups[1].Value + " vs 注册表 " + $cmdCount + "）")
        }
    }
    if ($handoff -match 'Gate a[\u2013-]e') {
        Add-Issue 1 'WARN' 'docs/项目交接.md 仍含 Gate a-e（应已定性订正为 a-f）'
    }
}
if ($null -ne $regText) {
    $cfg = Read-TextAuto (Join-Path $RepoRoot 'src\ConsoleCommands.cs')
    if ($null -ne $cfg -and $cfg -notmatch 'CfgSkillYearStepPct|年限倍率步长') {
        Add-Issue 1 'WARN' 'ConsoleCommands.cs 不再读年限倍率 cfg（禁误改清单可能需复核）'
    }
}

# ============================== [2/8] 旧技能名黑名单 ==============================
Add-Rpt ""
Add-Rpt "=== [2/8] 旧技能名黑名单（码点构造） ==="
$oldNames = @(
    (CodeStr @(0x8840,0x8089,0x80A0,0x9B42,0x80B4)),
    (CodeStr @(0x77AC,0x56DE,0x7075,0x996E,0x9B42,0x80B4)),
    (CodeStr @(0x8010,0x529B,0x9165,0x70B9,0x9B42,0x80B4)),
    (CodeStr @(0x56DE,0x9B42,0x7096,0x83DC,0x9B42,0x80B4)),
    (CodeStr @(0x706B,0x7403)),
    (CodeStr @(0x65A7,0x5203,0x98CE,0x66B4)),
    (CodeStr @(0x96F7,0x9706,0x91CD,0x51FB)),
    (CodeStr @(0x9AA8,0x5899)),
    (CodeStr @(0x7070,0x70EC,0x9AA8,0x57A3)),
    (CodeStr @(0x6B7B,0x5FD7,0x62A4,0x5370)),
    (CodeStr @(0x6495,0x54AC))
)
$w4Text = Read-TextAuto $W4Runbook
$oldTotal = 0
foreach ($nm in $oldNames) {
    $token = $nm
    if ($null -ne $regText) {
        $hits = @()
        foreach ($ln in ($regCode -split "`n")) {
            if (-not $ln.Contains($token)) { continue }
            if ($ln -match 'trueinput left') { continue }
            $hits += $ln
        }
        if ($hits.Count -gt 0) { $oldTotal += $hits.Count; Add-Issue 2 'WARN' ("regression.ps1(活代码) 命中旧名 [" + $token + "] x" + $hits.Count) }
    }
    if ($null -ne $w4Text) {
        $hits2 = @()
        foreach ($ln in ($w4Text -split "`n")) {
            if (-not $ln.Contains($token)) { continue }
            if ($ln.Contains('DdWhirlwindChannel')) { continue }
            $hits2 += $ln
        }
        if ($hits2.Count -gt 0) { $oldTotal += $hits2.Count; Add-Issue 2 'WARN' ("w4 runbook 命中旧名 [" + $token + "] x" + $hits2.Count) }
    }
}
Add-Rpt ("  INFO 旧名黑名单命中合计 = " + $oldTotal)

# ============================== [3/8] 旧五表名 ==============================
Add-Rpt ""
Add-Rpt "=== [3/8] 旧五表名扫描（docs/） ==="
$fivePat = 'skills\.csv|skill_actions\.csv|skill_archetypes\.csv|skill_sounds\.csv|' + (CodeStr @(0x6280,0x80FD,0x8868,0x005F,0x0076,0x0031))
$docsDir = Join-Path $RepoRoot 'docs'
$fiveHits = 0
$fiveFiles = 0
if (Test-Path -LiteralPath $docsDir) {
    $mdFiles = @(Get-ChildItem -LiteralPath $docsDir -Recurse -File -Filter '*.md' -ErrorAction SilentlyContinue)
    foreach ($f in $mdFiles) {
        $ls = @(Get-FileLines $f.FullName)
        $hitLines = @()
        for ($i = 0; $i -lt $ls.Count; $i++) {
            if ($ls[$i] -match $fivePat) { $hitLines += ($i + 1) }
        }
        if ($hitLines.Count -gt 0) {
            $fiveFiles++
            $fiveHits += $hitLines.Count
            $rel = $f.FullName.Substring($RepoRoot.Length).TrimStart('\')
            if ($fiveFiles -le 20) {
                Add-Rpt ("  INFO 旧五表引用: " + $rel + " 行 " + (($hitLines | Select-Object -First 8) -join ','))
            }
        }
    }
} else {
    Add-Issue 3 'WARN' 'docs/ 不存在'
}
Add-Rpt ("  INFO docs 旧五表名命中文件数 = " + $fiveFiles + "，命中行数 = " + $fiveHits + "（旧设计文档债另立文档小批）")

# ============================== [4/8] dd_* 命令存在性 ==============================
Add-Rpt ""
Add-Rpt "=== [4/8] dd_* 命令存在性（ConsoleCommands.cs 注册表） ==="
$ccPath2 = Join-Path $RepoRoot 'src\ConsoleCommands.cs'
$ccText2 = Read-TextAuto $ccPath2
if ($null -eq $ccText2) {
    Add-Issue 4 'WARN' 'src/ConsoleCommands.cs 不存在'
} else {
    $cmdSet = @{}
    foreach ($m in [regex]::Matches($ccText2, 'Register(?:ReadOnly|AdminCheat)\("(dd_[A-Za-z0-9_]+)"')) {
        $cmdSet[$m.Groups[1].Value] = $true
    }
    Add-Rpt ("  INFO 注册表命令数 = " + $cmdSet.Count + "（期望 165 = 68 只读 + 97 管理）")
    $retired = @{}
    if ($null -ne $regText) {
        $dm = [regex]::Match($regText, '\$deadCmd\s+in\s+@\(([^)]+)\)')
        if ($dm.Success) {
            foreach ($q in [regex]::Matches($dm.Groups[1].Value, "'(dd_[A-Za-z0-9_]+)'")) {
                $retired[$q.Groups[1].Value] = $true
            }
        }
    }
    $w4Scan = ''
    if ($null -ne $w4Text) {
        # 历史头部按旧例留档；扫描全文但把明确标注的失效登记行降级为 INFO
        $w4Scan = $w4Text
    }
    $scanPairs = @()
    if ($null -ne $regText) { $scanPairs += @{ Label = 'regression.ps1(活代码)'; Text = $regCode } }
    if ($null -ne $w4Text) { $scanPairs += @{ Label = 'w4 runbook'; Text = $w4Scan } }
    $unknownFound = 0
    foreach ($sp in $scanPairs) {
        $toks = @{}
        foreach ($m in [regex]::Matches($sp.Text, '\bdd_[a-z0-9_]+\b')) { $toks[$m.Value] = $true }
        foreach ($tk in ($toks.Keys | Sort-Object)) {
            if ($cmdSet.ContainsKey($tk)) { continue }
            if ($retired.ContainsKey($tk)) { continue }
            if ($tk -match '^dd_(icon_|food_recipe$|custom_|heal$|stamina$|cd$|soulbound$|bone_year$)') { continue }
            $unknownFound++
            if ($tk -eq 'dd_castqueue') {
                Add-Issue 4 'INFO' ($sp.Label + ' 含已注销 dd_castqueue（已按 runbook §十/R-rb2 标注失效，仅历史/登记字样）')
            } else {
                Add-Issue 4 'WARN' ($sp.Label + ' 引用了未注册命令: ' + $tk)
            }
        }
    }
    Add-Rpt ("  INFO 未注册 dd_* 词元命中（含白名单过滤后） = " + $unknownFound)
}

# ============================== [5/8] 码点扫描 ==============================
Add-Rpt ""
Add-Rpt "=== [5/8] 码点扫描（守魄 正字 / U+5B88 U+5FA1(误写) 误写） ==="
$shoupo = CodeStr @(0x5B88,0x9B44)
$shouyu = CodeStr @(0x5B88,0x5FA1)
$scanRoots = @((Join-Path $RepoRoot 'src'), (Join-Path $RepoRoot 'tests'), (Join-Path $RepoRoot 'docs'), (Join-Path $RepoRoot 'dev'), (Join-Path $RepoRoot 'data'))
$shouyuHits = 0
$shoupoFiles = New-Object System.Collections.Generic.List[string]
foreach ($rt in $scanRoots) {
    if (-not (Test-Path -LiteralPath $rt)) { continue }
    $files = @(Get-ChildItem -LiteralPath $rt -Recurse -File -ErrorAction SilentlyContinue | Where-Object {
        $_.Extension -in @('.cs', '.md', '.json', '.csv', '.ps1', '.py', '.tsv') -and $_.FullName -notmatch '\\(bin|obj|cu\\shots)\\'
    })
    foreach ($f in $files) {
        $t = Read-TextAuto $f.FullName
        if ($null -eq $t) { continue }
        if ($t.Contains($shouyu)) {
            $shouyuHits++
            $rel = $f.FullName.Substring($RepoRoot.Length).TrimStart('\')
            Add-Issue 5 'WARN' ("U+5B88 U+5FA1(误写)(U+5FA1) 命中: " + $rel)
        }
        if ($t.Contains($shoupo)) {
            $rel = $f.FullName.Substring($RepoRoot.Length).TrimStart('\')
            if (-not $shoupoFiles.Contains($rel)) { $shoupoFiles.Add($rel) | Out-Null }
        }
    }
}
if ($null -ne $w4Text -and $w4Text.Contains($shouyu)) { Add-Issue 5 'WARN' 'w4 runbook 含 U+5B88 U+5FA1(误写)(U+5FA1)' }
Add-Rpt ("  INFO U+5B88 U+5FA1(误写)(U+5FA1) 命中文件数 = " + $shouyuHits + "（期望 0）；守魄(U+9B44) 命中文件数 = " + $shoupoFiles.Count)
if ($shoupoFiles.Count -eq 0) { Add-Issue 5 'WARN' '全仓未检出 守魄(U+5B88 U+9B44) 正字（数据侧可能已变）' }

# ============================== [6/8] 指纹/白名单清单 ==============================
Add-Rpt ""
Add-Rpt "=== [6/8] 指纹/白名单清单 ==="
$catalogText = Read-TextAuto (Join-Path $RepoRoot 'src\Core\CoreTableCatalog.cs')
$expectedFiles = @('wuhun.csv', 'active_skill_defs.csv', 'passive_skill_defs.csv', 'skill_presentation.csv', 'skill_baseline_v4.json')
if ($null -eq $catalogText) {
    Add-Issue 6 'WARN' 'src/Core/CoreTableCatalog.cs 不存在'
} else {
    foreach ($ef in $expectedFiles) {
        if (-not $catalogText.Contains('"' + $ef + '"')) { Add-Issue 6 'WARN' ('CoreTableCatalog.cs 缺 ' + $ef) }
    }
    $fpList = '[Coop] fingerprint inputs=[' + ($expectedFiles -join ',') + ']'
    if ($null -ne $regText -and (-not $regText.Contains($fpList))) {
        Add-Issue 6 'WARN' ('regression.ps1 指纹输入断言与 CoreTableCatalog 清单不符；期望: ' + $fpList)
    }
    foreach ($ef in $expectedFiles) {
        $dp = Join-Path $RepoRoot ('data\' + $ef)
        Add-Rpt ("  INFO md5 " + $ef + " = " + (Md5Of $dp))
    }
    # SelfTest 行数常量 vs 实际 CSV
    $ddText2 = Read-TextAuto (Join-Path $RepoRoot 'src\DouluoDalu.cs')
    if ($null -ne $ddText2) {
        $pairs = @(
            @('ExpectedWuhunRows', 'wuhun'), @('ExpectedActiveRows', 'active'),
            @('ExpectedPassiveRows', 'passive'), @('ExpectedPresentationRows', 'presentation')
        )
        foreach ($pp in $pairs) {
            $mm = [regex]::Match($ddText2, $pp[0] + '\s*=\s*(\d+)')
            if ($mm.Success -and $csvCounts.ContainsKey($pp[1]) -and $csvCounts[$pp[1]] -ge 0) {
                if ($mm.Groups[1].Value -ne [string]$csvCounts[$pp[1]]) {
                    Add-Issue 6 'WARN' ($pp[0] + '=' + $mm.Groups[1].Value + ' 与实读 CSV 行数 ' + $csvCounts[$pp[1]] + ' 不符')
                }
            }
        }
    }
    # 联机指纹文件数 5 项（CoopSyncManager 注释/实现）
    $coop = Read-TextAuto (Join-Path $RepoRoot 'src\CoopSyncManager.cs')
    if ($null -ne $coop -and ($coop -notmatch 'CoreTableFiles')) { Add-Issue 6 'WARN' 'CoopSyncManager.cs 未见 CoreTableFiles 引用' }
}

# ============================== [7/8] Gate b 行号清单 ==============================
Add-Rpt ""
Add-Rpt "=== [7/8] Gate b 白名单行号清单（catch_baseline.json + 12 锚） ==="
$baselinePath = Join-Path $RepoRoot 'dev\baselines\catch_baseline.json'
if (-not (Test-Path -LiteralPath $baselinePath)) {
    Add-Issue 7 'WARN' 'dev/baselines/catch_baseline.json 不存在'
} else {
    try {
        $bj = Read-TextAuto $baselinePath | ConvertFrom-Json
        $ccEntry = $bj.Files.'src/ConsoleCommands.cs'
        if ($null -eq $ccEntry) { Add-Issue 7 'WARN' 'catch_baseline.json 无 src/ConsoleCommands.cs 条目' }
        else {
            Add-Rpt ("  INFO catch_baseline ConsoleCommands: Empty=" + $ccEntry.Empty + " Silent=" + $ccEntry.Silent)
        }
    } catch {
        Add-Issue 7 'WARN' ('catch_baseline.json 解析失败: ' + $_.Exception.Message)
    }
}
$gateBLines = @(504, 523, 644, 1000, 2081, 2525, 2536, 2575, 3563, 3600, 3643, 4486)
if ($null -ne $ccText2) {
    $ccLines = @(Get-FileLines $ccPath2)
    $bad = 0
    foreach ($ln in $gateBLines) {
        if ($ln -ge 1 -and $ln -le $ccLines.Count) {
            $txt = $ccLines[$ln - 1]
            if ($txt.Trim().Length -eq 0 -or ($txt -notmatch '\bcatch\b')) {
                $bad++
                Add-Issue 7 'WARN' ("Gate b 白名单行号 " + $ln + " 现读不是 catch 行（疑漂移/已修）：" + $txt.Trim().Substring(0, [Math]::Min(80, $txt.Trim().Length)))
            }
        } else {
            $bad++
            Add-Issue 7 'WARN' ("Gate b 白名单行号 " + $ln + " 越界（ConsoleCommands.cs 共 " + $ccLines.Count + " 行）")
        }
    }
    Add-Rpt ("  INFO 12 锚抽查: 异常 " + $bad + " 条（行号清单 504,523,644,1000,2081,2525,2536,2575,3563,3600,3643,4486）")
}

# ============================== [8/8] 注释内 file:数字 / :行号 漂移 ==============================
Add-Rpt ""
Add-Rpt "=== [8/8] 注释内 file:数字 / :行号 漂移（只报疑点，须现读确认） ==="
$refPat = '([A-Za-z0-9_./]+\.(?:cs|ps1|py|md|json|csv)):(\d+)(?:-(\d+))?'
$refTotal = 0
$refBad = 0
# 8a) 源码注释里的显式 file:line
$srcFiles = @()
foreach ($sub in @('src', 'src\Core')) {
    $d = Join-Path $RepoRoot $sub
    if (Test-Path -LiteralPath $d) { $srcFiles += @(Get-ChildItem -LiteralPath $d -File -Filter '*.cs' -ErrorAction SilentlyContinue) }
}
foreach ($f in $srcFiles) {
    $ls = @(Get-FileLines $f.FullName)
    for ($i = 0; $i -lt $ls.Count; $i++) {
        $line = $ls[$i]
        $tr = $line.TrimStart()
        if (-not $tr.StartsWith('//')) { continue }
        foreach ($m in [regex]::Matches($line, $refPat)) {
            $refTotal++
            $rf = Resolve-RepoFile $m.Groups[1].Value
            $a = [int]$m.Groups[2].Value
            $b = $a
            if ($m.Groups[3].Success) { $b = [int]$m.Groups[3].Value }
            if ($null -eq $rf) { continue }  # 源外反编译/引擎文件（Player.cs/Attack.cs 等）不判为文档债
            $tl = @(Get-FileLines $rf)
            if ($a -lt 1 -or $b -gt $tl.Count) {
                $refBad++
                Add-Issue 8 'INFO' ("注释引用行越界: " + $m.Value + " (目标共 " + $tl.Count + " 行) @ " + $f.Name + ":" + ($i + 1))
            }
        }
    }
}
# 8b) w4 runbook 的 file:line 引用（越界/文件缺失/行空白 = 疑点）
if ($null -ne $w4Text) {
    $w4Lines = @($w4Text -split "`n")
    for ($i = 0; $i -lt $w4Lines.Count; $i++) {
        foreach ($m in [regex]::Matches($w4Lines[$i], $refPat)) {
            $refTotal++
            $rf = Resolve-RepoFile $m.Groups[1].Value
            if ($null -eq $rf) {
                $refBad++
                if ($refBad -le 40) { Add-Issue 8 'INFO' ("w4 引用文件未解析: " + $m.Value + " @ w4L" + ($i + 1)) }
                continue
            }
            $a = [int]$m.Groups[2].Value
            $b = $a
            if ($m.Groups[3].Success) { $b = [int]$m.Groups[3].Value }
            $tl = @(Get-FileLines $rf)
            if ($a -lt 1 -or $b -gt $tl.Count) {
                $refBad++
                if ($refBad -le 40) { Add-Issue 8 'INFO' ("w4 引用越界: " + $m.Value + " (目标共 " + $tl.Count + " 行) @ w4L" + ($i + 1)) }
            }
        }
    }
}
Add-Rpt ("  INFO 扫描显式 file:line 引用合计 " + $refTotal + " 条；自动可判异常(缺失/越界) " + $refBad + " 条（其余行号漂移需按内容锚人工现读确认）")
Add-Issue 8 'INFO' '注释内 bare :行号（同文件/跨文件）无法可靠自动判漂移：只报疑点，请按 §0 行号锚纪律现读确认'

# ============================== R6-1 日志复核（UTF-16LE） ==============================
Add-Rpt ""
Add-Rpt "=== [附] R6-1 重跑日志复核（强制 UTF-16LE 解码；禁止 UTF-8 grep 假绿） ==="
if (-not (Test-Path -LiteralPath $R6Log)) {
    Add-Rpt ("  WARN 日志不存在，跳过: " + $R6Log)
} else {
    $rawBytes = [System.IO.File]::ReadAllBytes($R6Log)
    $isUtf16Le = ($rawBytes.Length -ge 2 -and $rawBytes[0] -eq 0xFF -and $rawBytes[1] -eq 0xFE)
    Add-Rpt ("  INFO BOM = " + ([System.BitConverter]::ToString($rawBytes, 0, [Math]::Min(2, $rawBytes.Length))) + "；UTF-16LE(BOM FF FE) = " + $isUtf16Le)
    if (-not $isUtf16Le) { Add-Issue 9 'WARN' 'R6-1 日志不是 UTF-16LE BOM FF FE（编码可能变化，需复核解码）' }
    $logText = Read-TextAuto $R6Log
    $logLines = @($logText -split "`n")
    $passN = 0; $failN = 0
    $famANames = @{}; $shockNames = @{}
    foreach ($l in $logLines) {
        if ($l.StartsWith('PASS')) { $passN++; continue }
        if ($l.StartsWith('FAIL')) {
            $failN++
            $rest = $l.Substring(4).TrimStart()
            $parts = [regex]::Split($rest, '\s{2,}')
            $nm = ''
            if ($parts.Count -gt 0) { $nm = $parts[0].Trim() }
            if ($nm -match '^(f30|f31|f32|f33)' -or $nm.Contains('truebody')) { $famANames[$nm] = $true }
            if ($nm.Contains('shock')) { $shockNames[$nm] = $true }
        }
    }
    $union = @{}
    foreach ($k in $famANames.Keys) { $union[$k] = $true }
    foreach ($k in $shockNames.Keys) { $union[$k] = $true }
    Add-Rpt ("  INFO PASS=" + $passN + " FAIL=" + $failN + "（期望 627 / 224）")
    Add-Rpt ("  INFO 族 A 严格(F30-F33 前缀或名含 truebody)=" + $famANames.Count + "（期望 44）；shock 名=" + $shockNames.Count + "（期望 5：t13 3 + f08 2）；并集=" + $union.Count + "（期望 49）")
    if ($passN -ne 627 -or $failN -ne 224) { Add-Issue 9 'WARN' 'R6-1 日志 PASS/FAIL 计数与基线 627/224 不符' }
    if ($famANames.Count -ne 44 -or $union.Count -ne 49) { Add-Issue 9 'WARN' 'R6-1 族 A 44 / 并集 49 口径不符（请核判据词表）' }
}

# ============================== summary ==============================
Add-Rpt ""
Add-Rpt "=== SUMMARY ==="
$totalWarn = 0
foreach ($k in ($script:counts.Keys | Sort-Object)) {
    Add-Rpt ("  class " + $k + ": " + $script:counts[$k] + " 条")
}
Add-Rpt "（本工具不挂 Gate a-f；报告仅提示陈旧面，施工前须现读确认；exit 0）"

if (-not [string]::IsNullOrWhiteSpace($OutFile)) {
    $script:report | Set-Content -LiteralPath $OutFile -Encoding UTF8
    Write-Output ("REPORT -> " + $OutFile)
}
foreach ($line in $script:report) { Write-Output $line }
exit 0
