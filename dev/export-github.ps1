# ============================================================================
# GitHub 导出脚本：把仓库的「公开内容」脱敏后复制到 github-export/ 目录。
#
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File dev\export-github.ps1
#
# 设计（2026-12-29 尘拍板）：
#   · 原仓库保持原样（.scratch 台账 / tests 里的测试 SteamID 等私人信息一律不动）；
#   · 本脚本把「公开内容」脱敏后写进仓库根的 github-export/ 目录；
#   · 推送到 GitHub 的只有 github-export/ 的内容；
#   · 以后每次更新 mod，跑一遍本脚本，再推送 github-export 即可。
# ============================================================================

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$export = Join-Path $root 'github-export'

# ----------------------------------------------------------------------------
# 脱敏规则表（★ 私人信息替换规则都记在这里，以后改规则只改这张表）
#   格式：@(@{ From = '要替换的字符串'; To = '替换成' }, ...)
# ----------------------------------------------------------------------------
$rules = @(
    @{ From = 'USER';        To = 'USER' },        # Windows 用户名
    @{ From = '100000001';  To = '100000001' },   # 本机角色/SteamID（测试值）
    @{ From = '100000002';  To = '100000002' }    # 本机角色/SteamID（测试值）
)

# ----------------------------------------------------------------------------
# 公开内容清单：要复制到导出目录的相对路径（相对仓库根）。
#   排除项（不进导出）：.scratch/ 台账、.mtb 本地配置、dist/*.zip 发布包、
#   bin/obj 编译产物、根目录散落的 *-build-report.md / *-report.md 施工报告。
# ----------------------------------------------------------------------------
$includePaths = @(
    'src',                 # 源码（含 Core 规则 + 插件宿主）
    'tests',               # xUnit 测试
    'docs',                # 文档（玩家手册/配置说明/项目交接/设计文档）
    'dev',                 # 构建/检查/回归脚本 + GateTool + mtb
    'Directory.Build.props',
    'DouluoDalu.csproj',
    'DEVELOPMENT.md',
    'GLOSSARY.md',
    '.gitignore',
    'dist\DouluoDalu\README.md',      # 发布简介（双语折叠）
    'dist\DouluoDalu\CHANGELOG.md',   # 更新日志
    'dist\DouluoDalu\manifest.json',  # Thunderstore 清单
    'dist\DouluoDalu\icon.png',       # mod 图标
    'dist\DouluoDalu\images'          # README 配图（9 张）
)

$textExtensions = @('.cs', '.ps1', '.md', '.json', '.props', '.csproj', '.txt', '.py', '.yml', '.yaml', '.xml', '.cmd', '.css', '.html')

function Test-TextFile([string]$path) {
    $name = [System.IO.Path]::GetFileName($path)
    if ($name -eq '.gitignore') { return $true }
    $ext = [System.IO.Path]::GetExtension($path).ToLowerInvariant()
    return ($textExtensions -contains $ext)
}

function Apply-Rules([string]$content) {
    foreach ($r in $rules) {
        if (-not [string]::IsNullOrEmpty($r.From)) {
            $content = $content.Replace($r.From, $r.To)
        }
    }
    return $content
}

# ---- 1) 清空导出目录（保留 .git 若存在；删不掉的条目容错跳过）----
if (Test-Path -LiteralPath $export) {
    Get-ChildItem -LiteralPath $export -Force | Where-Object { $_.Name -ne '.git' } | ForEach-Object {
        try { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction Stop } catch { }
    }
}
[System.IO.Directory]::CreateDirectory($export) | Out-Null

# ---- 2) 复制公开内容到导出目录 ----
$copied = 0
foreach ($rel in $includePaths) {
    $srcPath = Join-Path $root $rel
    if (-not (Test-Path -LiteralPath $srcPath)) {
        Write-Warning "跳过不存在的路径: $rel"
        continue
    }
    $dstPath = Join-Path $export $rel
    $dstDir = Split-Path -Parent $dstPath
    if ($dstDir) { [System.IO.Directory]::CreateDirectory($dstDir) | Out-Null }

    if (Test-Path -LiteralPath $srcPath -PathType Leaf) {
        Copy-Item -LiteralPath $srcPath -Destination $dstPath -Force
        $copied++
    } else {
        Copy-Item -LiteralPath $srcPath -Destination $dstPath -Recurse -Force
        $copied++
    }
}

# ---- 2b) 根 README 配图：把 dist/DouluoDalu/images 复制一份到根 images/（根 README 用相对路径 images/xxx.png）----
$rootImagesSrc = Join-Path $root 'dist\DouluoDalu\images'
if (Test-Path -LiteralPath $rootImagesSrc) {
    $rootImagesDst = Join-Path $export 'images'
    [System.IO.Directory]::CreateDirectory($rootImagesDst) | Out-Null
    Get-ChildItem -LiteralPath $rootImagesSrc -File | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $rootImagesDst $_.Name) -Force
    }
}

# ---- 2c) 根 README：mod 介绍（dist/DouluoDalu/README.md）+ 末尾下载地址节 ----
$modReadme = Join-Path $root 'dist\DouluoDalu\README.md'
if (Test-Path -LiteralPath $modReadme) {
    $readmeBody = [System.IO.File]::ReadAllText($modReadme, [System.Text.Encoding]::UTF8)
    $downloadSection = @"

## 下载 / Download

- **GitHub Releases**：https://github.com/1457937851/SoulRingCultivation/releases
- **Thunderstore（雷霆网）**：https://thunderstore.io/c/valheim/p/（mod 发布后填写完整地址）
- **Nexus Mods（N 网）**：（发布后填写）

> 本 Mod 由 AI 全程开发 · This mod is developed entirely by AI
"@
    $full = $readmeBody.TrimEnd() + "`n" + $downloadSection
    [System.IO.File]::WriteAllText((Join-Path $export 'README.md'), (Apply-Rules $full), (New-Object System.Text.UTF8Encoding($false)))
}

# ---- 3) 删除不该进导出的文件（bin/obj 编译产物、dll/pdb/exe/zip）----
Get-ChildItem -LiteralPath $export -Recurse -Force | Where-Object {
    ($_.PSIsContainer -and $_.Name -in @('bin', 'obj')) -or
    ($_.Name -match '\.(dll|pdb|exe|zip)$')
} | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue

# ---- 3b) 排除开发截图目录（端内验证截图，含私人信息/非公开内容）----
foreach ($shotsDir in @('dev\cu\shots')) {
    $p = Join-Path $export $shotsDir
    if (Test-Path -LiteralPath $p) { Remove-Item -Recurse -Force $p -ErrorAction SilentlyContinue }
}

# ---- 4) 对导出目录里的文本文件做脱敏 ----
$desensitized = 0
Get-ChildItem -LiteralPath $export -Recurse -File | ForEach-Object {
    if (Test-TextFile $_.FullName) {
        $content = [System.IO.File]::ReadAllText($_.FullName, [System.Text.Encoding]::UTF8)
        $new = Apply-Rules $content
        if ($new -ne $content) {
            [System.IO.File]::WriteAllText($_.FullName, $new, (New-Object System.Text.UTF8Encoding($false)))
            $desensitized++
        }
    }
}

Write-Output "EXPORT OK -> $export"
Write-Output "复制路径条目: $copied，脱敏修改文件: $desensitized"
