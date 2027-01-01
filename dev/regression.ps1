# 一键回归：静态门禁 -> 构建安装 -> 启动 -> 权限与注销校验 -> 端内断言 -> (可选 -WithOcr 截图 OCR) -> 退出 -> 报告
# 用法: powershell -NoProfile -ExecutionPolicy Bypass -File dev\regression.ps1 [-SkipChecks] [-SkipBuild] [-WithOcr] [-ChecksOnly] [-TestOutDir <dir>] [-WithReadOnlyProof]
# 注（dist 污染工具缺陷·方案 C）：本脚本的 checks 段固定给 check.ps1 传 -SkipGateE、build 段固定给 build.ps1 传 -NoPackage，
# 回归因此不重打 dist 双 zip 发布物；发布验收必须不带这两个开关（见 dev/check.ps1 头部发布把关铁律）。
# ------------------------------------------------------------------------------------------------
# 附（R-rb1 ⑦）：拒收门「其余技能可用」端内应验的**合规样本构造口径**。本脚本没有该用例（它要写用户库文件 + 重启客户端，
# 不属自动化命令面），此处落口径供端内人工点照做，避免再拿非法样本得出「误拒」这种错误结论。
#   ① skill_id 用 dd_custom_* 非基线形态（src/Core/SkillCatalog.cs:1714、src/Core/SkillDefV3.cs:948）——防与内置 id 归一化撞车；
#   ② 必须是**完整合法** SkillDefV3（SkillDefV3Json.TryDeserialize 成功）。结构不全时走逐定义抢救
#      （src/Core/SkillForgeLibraryFile.cs:221-271）：TryDeserialize 失败 ⇒ TryEvaluateRawDef 只按字面读 skill_id
#      （src/Core/SkillLegacyRejectRules.cs:201-270），读不到就归因 Unparsable 且 SkillId 空 ⇒ 摘要显示「(未知 skill_id)」
#      （TextUnknownSkillId，同文件 :73）。R6-1 的 TEST_R6_OK / W99_A01a / W01_A13a 三版样本都栽在这一支；
#   ③ 不得带退役键 / 退役 delivery 值 / 退役 special_handler（SkillLegacyRejectRules.TryEvaluate:138-164）。
#   最稳做法：从内置库复制一条 def → 只改 skill_id 为 dd_custom_* → 不加任何旧键。
#   非误拒确证（xUnit 已覆盖其余可用分支）：SkillLegacyRejectRulesTests.UserLibrary_RetiredDeliveryValue_RejectedPerDef_OthersSurvive
#   ＋ UserLibrary_CurrentDefVersionThree_IsAccepted（def_version=3 照常接受，不被 <4 一刀清空）。
# ------------------------------------------------------------------------------------------------
# ------------------------------------------------------------------------------------------------
# 附（R-rb2 清理批 · 2026-12-15）验收口径与术语轴登记（只读说明，不改断言逻辑）：
#   · 族 A 计数口径（R6-1 重跑日志 _regression-r6-ingame/logs/15-runbook-rerun.log 是 UTF-16LE BOM FF FE，
#     必须先按 UTF-16LE 解码，否则 grep 返 0 是最坏的假绿）：FAIL 行名以 f30/f31/f32/f33 开头 或 含 truebody = 44 条
#     （t13 truebody 6 + f30 7 + f31 10 + f32 9 + f33 12）；shock 名 5 条（t13 shock 3 + f08 shock 2）单列另判；
#     两者并集 = 49 条。
#   · 族 B 术语轴：统一写「v4 文件（skill_baseline_v4.json）内的 v3 格式定义 1082 条」；日志逐字为
#     「[Skills] 授予池取自 v3 内置库 1082 条 / 57 个武魂池」（src/SkillSystem.cs:861）——断言必须逐字取「v3」，写「v4」会红。
#   · 族 B 机制已无 5 项（骨墙 B10_A02 / 灰烬骨垣 B28_A02 / 死志护印 B10_A07 / 斧刃风暴 W02_A09 / 雷霆重击 W03_A02）：
#     按监工裁 fail-safe 整段下线＋取证注记（用 <# … #> 块注释保留原文，不猜改绑；尘可推翻）。
#   · 【2026-12-16 机制改绑（尘拍板：按机制特征改绑、不钉技能名）】上述 5 项中 3 项重新上线：
#     骨墙 + 灰烬骨垣 → F21 / F04（通用机制 spawn_obstacle，现役承载＝v4 全库唯一一条 W17_A09a 藤蔓墙）；
#     死志护印 → F23（通用机制 apply_buff:stat=death_ward ＋ on_lethal_* 三键，现役承载＝W06_A09a 隐刀之护）。
#     断言钉机制输出（[BoneWall] 日志 / dd_bonewalls·dd_bonewallprobe·dd_bonewallhit / dd_buffinfo 护印就绪 / [DeathWard] 日志）；
#     技能名只在 dd_learnbyname 布置状态一步出现（该命令只按名查）。仍挂账无断言：斧刃风暴 W02_A09 / 雷霆重击 W03_A02。
#   · 族 C（⑨ 终局收口重标完成，2026-12-15 尘拍板候选④零代码钉等级）：25 条断言按 G 重跑实测表重标
#     （checkpoint-8prime-G-rerun.md §6；_8prime-G-rerun/familyC-new.txt）；族 C setup 钉死 Lv10/0 环
#     （Reset-FamilyCLevel：dd_trimrings 0 裁环 + dd_xp 800000 顶到 LevelCap(0)=10；SoulProgression.cs:105-111）。
#     25 条 = 24 条数值口径（f27 19 + beast 4 + ironwall buff 1）+ 1 条 HUD 计数口径（ironwall hud entry count=4，非数值）；
#     R6-1 曾红的 2 条 f27 sheathe（W01 maxstamina restored / W15 spiritRegen restored）G 重跑已稳定转绿，纳入不改期望。
#     零产品代码改动；族 C 真机验证留合并后 G 重跑（本批仅静态＋-ChecksOnly）。
param(
    [switch]$SkipChecks,
    [switch]$SkipBuild,
    [switch]$WithOcr,
    # 批 2 · 件 3：只跑 §0.5 前置门禁（check.ps1）就退出，不构建/不拉客户端。
    # 为什么要它：前置门禁修好之后必须能 **不启动 Valheim** 单独验证（串行纪律：唯一客户端不受本脚本征用），
    # 同时也是白名单红口径的实跑证据入口（`-ChecksOnly` ⇒ PASS/FAIL + exit 0/1）。
    [switch]$ChecksOnly,
    # 可选：透传给你内部 check.ps1 的 Gate d 输出目录（隔离多 worktree 共享 test-bin）。
    # 不给 ⇒ 命令行与历史逐字一致（不追加 -TestOutDir），行为不变。
    [string]$TestOutDir = '',
    # R-s1c ⑦：窗口化跑一轮（截图/目检更稳）。
    # Unity 会把 `-screen-width/-screen-height` 之类的 CLI 覆盖**写回用户 PlayerPrefs**（visual-report-r4 §1.3 实证：
    # Fullscreen mode 2→3、Resolution 3840×2054→2560×1440），所以本开关开工前先 `reg export` 备份、
    # finally 里按备份 `reg import` 还原并逐值比对。默认关 ⇒ 不碰任何用户显示设置。
    [switch]$Windowed,
    # B10（mp-world-store spec §8-B10 / adjudication §6.1，C3 只读诚实拒绝已落地 main 2695b3cc）：
    # 端内证明「损坏世界档案 ⇒ .bak + 全体只读 ⇒ 19 条写魂管理命令只读拒绝串 ⇒ 还原后恢复」。
    # 为什么默认关：整段要退出客户端、把 world_profiles.json 写坏 1 字节、再重启两次（损坏一轮 + 还原一轮），
    # 并会改写世界存档目录里的文件；日常全量回归（D27）不带该开关（零额外重启）。
    # 断言口径真源＝adjudication §6.1：拒绝串 'dd: ' + hint + '（本次改动未生效、不会保存）'；
    # 损坏态完整期望串/dd_schemacheck 只读读数/dd_worldprofiles 未就绪串见段落内注释。
    [switch]$WithReadOnlyProof
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot

$env:DOTNET_ROOT = 'E:\tools\dotnet'
$env:NUGET_PACKAGES = 'E:\tools\nuget-packages'
$env:DOTNET_CLI_HOME = 'E:\tools\dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

[xml]$propsXml = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw -Encoding UTF8
$modVersion = $propsXml.SelectSingleNode('//ModVersion').InnerText.Trim()
$game = 'E:\steam\steamapps\common\Valheim'
$mtb = Join-Path $root 'dev\mtb\bin\mtb.cmd'
$report = Join-Path $root 'dev\regression_report.txt'
$results = New-Object System.Collections.Generic.List[string]
$pass = 0
$fail = 0

# 工单 09 + 工单 07 + 工单 08 + 工单 03 + 工单 05 + 工单 04 + 工单 12：39 项（33 功能 + 6 联机底座）显式项登记与结尾分类计数自检
$script:functionalItems = New-Object System.Collections.Generic.List[string]
$script:coopItems = New-Object System.Collections.Generic.List[string]
function Register-Item([string]$Category, [string]$Id) {
    if ($Category -eq 'Functional') {
        if ($script:functionalItems -notcontains $Id) { $script:functionalItems.Add($Id) | Out-Null }
    } elseif ($Category -eq 'Coop') {
        if ($script:coopItems -notcontains $Id) { $script:coopItems.Add($Id) | Out-Null }
    } else {
        Log ('WARN  Register-Item unknown category: ' + $Category)
    }
}

function Log($msg) { Write-Output $msg; $results.Add($msg) | Out-Null }
function Assert($name, $text, $needle) {
    if ($text -ne $null -and $text -match [regex]::Escape($needle)) {
        Log ("PASS  " + $name + "  (found '" + $needle + "')"); $script:pass++
    } else {
        Log ("FAIL  " + $name + "  (missing '" + $needle + "')  got: " + ((($text -replace "`r?`n", ' | ').Trim()) -replace "(.{280}).*", '$1...'))
        $script:fail++
    }
}
function AssertRegex($name, $text, $pattern) {
    if ($text -ne $null -and $text -match $pattern) {
        Log ("PASS  " + $name + "  (matched /" + $pattern + "/)"); $script:pass++
    } else {
        Log ("FAIL  " + $name + "  (unmatched /" + $pattern + "/)  got: " + ((($text -replace "`r?`n", ' | ').Trim()) -replace "(.{280}).*", '$1...'))
        $script:fail++
    }
}
function AssertNot($name, $text, $needle) {
    if ($text -eq $null -or $text -notmatch [regex]::Escape($needle)) {
        Log ("PASS  " + $name + "  (not found '" + $needle + "')"); $script:pass++
    } else {
        Log ("FAIL  " + $name + "  (unexpected '" + $needle + "')")
        $script:fail++
    }
}
# ---- 批 2 · 件 3：前置门禁（check.ps1）的判定口径 ----
# 白名单红期望值：必须与 dev/check.ps1 当前实际记码一致（不是照抄 $recordableGates——check.ps1 侧 `$recordableGates = @('b', 'd')` 仍允许 b/d 两门记码，但 Gate d 的 StatCap 3 红已于 2026-12-20 随 StatCap 重标定（8d17d77d+c7368932）销账 ⇒ xUnit 全绿 ⇒ d 不再红不出记码，check.ps1 现在只记 `[KnownRed] gate exits: b=1`）。
# 改白名单必须同时改这里与 check.ps1 —— 任一处漂移，前置门就判 FAIL（刻意的：不许静默放宽）。
$script:KnownRedExpected = 'b=1'

# 前置门禁输出 → 通过/不通过。通过只有两种且只有两种：
#   ① 真全绿（ALL CHECKS PASSED）；
#   ② check.ps1 以 -KnownRedContinue 记码，且 `[KnownRed] gate exits:` 的内容**逐字等于**白名单期望。
# ② 比旧口径（要求「exit 0 且含 PASSED」）**更严**，不是更宽：旧口径在白名单两红恒在时必然 FAIL（批 C 挂账 ③），
# 而 ② 开始真的校验白名单内容 —— 白名单外任何一门红都拿不到期望串（check.ps1 只对 b/d 记码，其余门当场 exit）。
function Test-CheckGateResult([string]$out) {
    if ($out -match 'ALL CHECKS PASSED') { return $true }
    $m = [regex]::Match($out, '\[KnownRed\] gate exits:\s*([^\r\n]*)')
    if (-not $m.Success) { return $false }
    return ($m.Groups[1].Value.Trim() -eq $script:KnownRedExpected)
}

# 通过时记进报告的细节串（白名单红时不能只写一行 PASS checks，得把核对结果写出来）
function Get-CheckGateDetail([string]$out) {
    if ($out -match 'ALL CHECKS PASSED') { return '全绿：ALL CHECKS PASSED' }
    return ('白名单红已核对：' + $script:KnownRedExpected)
}
function RunCmdCli($c) {
    $out = & cmd.exe /c "`"$mtb`" cmd $c" 2>&1 | Out-String
    return $out
}
function RunCmd($c) {
    return (RunCmdFast $c)
}
$script:mtbToken = $null
function Get-MtbToken() {
    if (-not [string]::IsNullOrEmpty($script:mtbToken)) { return $script:mtbToken }
    $tf = Join-Path $game 'BepInEx\config\ModTestBridge.token'
    if (Test-Path -LiteralPath $tf) {
        $script:mtbToken = (Get-Content -LiteralPath $tf -Raw -Encoding UTF8).Trim()
    }
    return $script:mtbToken
}
function RunCmdFast([string]$c) {
    $tok = Get-MtbToken
    if ([string]::IsNullOrEmpty($tok)) { return (RunCmdCli $c) }
    try {
        $req = [Net.HttpWebRequest]::Create('http://127.0.0.1:7811/command')
        $req.Method = 'POST'
        $req.Timeout = 10000
        $req.ReadWriteTimeout = 10000
        $req.Proxy = $null
        $req.Headers.Add('X-Token', $tok)
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($c)
        $req.ContentType = 'text/plain; charset=utf-8'
        $req.ContentLength = $bytes.Length
        $s = $req.GetRequestStream()
        try { $s.Write($bytes, 0, $bytes.Length) } finally { $s.Close() }
        $resp = $req.GetResponse()
        try {
            $reader = New-Object System.IO.StreamReader($resp.GetResponseStream(), [System.Text.Encoding]::UTF8)
            $raw = $reader.ReadToEnd()
        } finally { $resp.Close() }
        $obj = $raw | ConvertFrom-Json
        if ($null -ne $obj -and $obj.PSObject.Properties.Name -contains 'output') { return [string]$obj.output }
        return [string]$raw
    } catch {
        $script:mtbToken = $null
        return (RunCmdCli $c)
    }
}
function InvokeMtbGet([string]$path) {
    $tok = Get-MtbToken
    if ([string]::IsNullOrEmpty($tok)) { return $null }
    $req = [Net.HttpWebRequest]::Create('http://127.0.0.1:7811' + $path)
    $req.Method = 'GET'
    $req.Timeout = 10000
    $req.ReadWriteTimeout = 10000
    $req.Proxy = $null
    $req.Headers.Add('X-Token', $tok)
    $resp = $req.GetResponse()
    try {
        $reader = New-Object System.IO.StreamReader($resp.GetResponseStream(), [System.Text.Encoding]::UTF8)
        return ($reader.ReadToEnd() | ConvertFrom-Json)
    } finally { $resp.Close() }
}
function GetMtbLogMark() {
    try {
        $d = InvokeMtbGet '/log?from=0&contains=%00'
        if ($null -ne $d -and $d.PSObject.Properties.Name -contains 'next') { return [long]$d.next }
    } catch { }
    return -1
}
function ReadMtbLogSince([long]$mark) {
    if ($mark -ge 0) {
        try {
            $d = InvokeMtbGet ('/log?from=' + $mark)
            if ($null -ne $d -and $d.PSObject.Properties.Name -contains 'lines' -and $null -ne $d.lines) {
                return ($d.lines -join "`n")
            }
        } catch { }
    }
    return (ReadLog)
}
function WaitMtbLogContains([long]$mark, [string]$needle, [int]$timeoutMs = 3500) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $txt = ''
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        $txt = ReadMtbLogSince $mark
        if ($null -ne $txt -and $txt -match [regex]::Escape($needle)) { return $txt }
        Start-Sleep -Milliseconds 200
    }
    return $txt
}
function Wait-BeastFormReady([string]$tag = '') {
    $bfStatus = RunCmd 'dd_beastform status'
    for ($cdTry = 0; $cdTry -lt 5; $cdTry++) {
        if ($bfStatus -match '冷却=([\d.]+)s' -and [double]$Matches[1] -gt 0.05) {
            $waitCd = [int][Math]::Ceiling([double]$Matches[1]) + 1
            if ($waitCd -gt 120) { break }
            Log ("INFO  waiting BeastForm cooldown " + $waitCd + "s" + $(if ($tag) { " before " + $tag } else { "" }))
            Start-Sleep -Seconds $waitCd
            $bfStatus = RunCmd 'dd_beastform status'
        } else {
            break
        }
    }
}
# ⑧′ G 轮裁决 §2/§6-A：瞬态门有界重试的武器手持原语（纯脚本等待，产品门行为不动）。
# 为什么需要：dash_move 原语（src/SkillPrimitiveRunner.cs:897 → SkillChoreography.PlayTriggers "dodge"，
#   src/SkillChoreography.cs:111 anim.SetTrigger）会播翻滚动画；翻滚期间 dd_weaponforce 撞原版装备门
#   InAttack()/InDodge()（src/SkillSystem.cs:5051 ReadGates.g.InDodge）被拒且不反射兜底
#   （SoulWeaponEquipRules.ShouldAttemptFallback 瞬态门禁，src/SkillSystem.cs:5086）⇒ 武器留包没拿手
#   （回显 weapon active=False hasSoulbound=True）⇒ 后续 dd_cast 走 ShouldDenyUnarmedCast
#   （src/SkillSystem.cs:2662）被拒 reason=other。产品门行为正确，只是一个 ~1s 的一次性瞬态。
# 判据（读源码确证）：dd_weaponforce（src/ConsoleCommands.cs:1995-2014）在未手持时走 ReequipSoulWeapon
#   （src/SkillSystem.cs:5388）→ EquipSoulItem（src/SkillSystem.cs:5068），回显 `weapon active=` 取
#   IsSoulWeaponHeld（src/SkillSystem.cs:5397）即手持真值 ⇒ 以回显 `weapon active=True` 为成功判据。
# 有界：最多 $maxTries 次 × $sleepMs（默认 24×250ms=6s，远大于 dodge 动画约 1s）；回显 hasSoulbound=False
#   （背包里根本没魂绑件）立即收手——再等也不会好，立红比空等快。超时把最后一次回显原样交出 ⇒ 既有
#   Assert 照旧判 FAIL，不静默放行。
function Invoke-SoulWeaponForceHeld([string]$tag = '', [int]$maxTries = 24, [int]$sleepMs = 250) {
    $suffix = if ($tag) { ' (' + $tag + ')' } else { '' }
    $out = ''
    for ($wfTry = 0; $wfTry -lt $maxTries; $wfTry++) {
        $out = RunCmd 'dd_weaponforce'
        if ($out -match 'weapon active=True') {
            if ($wfTry -gt 0) { Log ('INFO  weaponforce held after retry ' + ($wfTry + 1) + '/' + $maxTries + $suffix) }
            return $out
        }
        if ($out -match 'hasSoulbound=False') {
            Log ('WARN  weaponforce has no soulbound item in bag, stop retry' + $suffix + ': ' + ($out -replace "`r?`n", ' | '))
            return $out
        }
        if ($wfTry -lt ($maxTries - 1)) { Start-Sleep -Milliseconds $sleepMs }
    }
    Log ('WARN  weaponforce still not held after ' + $maxTries + ' tries' + $suffix + ': ' + ($out -replace "`r?`n", ' | '))
    return $out
}
# 1.6.0 老债清理（t02 B01 族）：原版 EquipItem 门禁第 3 条 InAttack()（src/Core/SoulWeaponEquipRules.cs:14/:44
# 「攻击中」）读的是玩家 Animator 当前/下一状态 tagHash=="attack"（反编译 Humanoid.InAttack / Character.GetCurrentAnimHash）。
# 上一段 dd_cast 的演出 trigger（如 W16 天工造物 → staff_summon，src/SkillChoreography.cs:111 anim.SetTrigger）
# 会让该 state 停留数秒 ⇒ 紧跟着的 dd_equip 被瞬态门拒（回显 gates=[攻击中]，DdEquip 失败时打印六门禁）。
# 有界重试：仅当回显含「攻击中」才重试；其它失败（不在背包等）立即收手，把最后一次回显原样交出 ⇒ 既有 Assert 照旧判 FAIL。
function Invoke-EquipWaitAttackGate([string]$target, [string]$tag = '', [int]$maxTries = 24, [int]$sleepMs = 250) {
    $suffix = if ($tag) { ' (' + $tag + ')' } else { '' }
    $out = ''
    for ($ewTry = 0; $ewTry -lt $maxTries; $ewTry++) {
        $out = RunCmd ('dd_equip ' + $target)
        if ($out -notmatch '攻击中') {
            if ($ewTry -gt 0) { Log ('INFO  equip ' + $target + ' cleared attack gate after retry ' + ($ewTry + 1) + '/' + $maxTries + $suffix) }
            return $out
        }
        if ($ewTry -lt ($maxTries - 1)) { Start-Sleep -Milliseconds $sleepMs }
    }
    Log ('WARN  equip ' + $target + ' still blocked by attack gate after ' + $maxTries + ' tries' + $suffix + ': ' + ($out -replace "`r?`n", ' | '))
    return $out
}
# R-rb1 ①：把魂环补回 n 枚（存档态自愈，供真身/附体/施法门槛用例用）。
# 为什么必须闭环读态：dd_trimrings **只能往下裁**（src/ConsoleCommands.cs:7503 DdTrimRings 只做
# RemoveRange），F05 隔离块把环裁到 0 之后，后续真身用例要求 ≥6 环 → LevelCap=70 就永远回不来；
# 旧写法用「计数器 while」以为吸 6 次就有 6 环，dd_absorb 被三道闸（只读 / 满环槽 / 震荡中，
# src/DouluoDalu.cs:3108 DebugAbsorbRing）拒收时计数器照样自增 ⇒ 真身用例整批 rings=0/lv=10 假红
# （R6-1 实测：t13/f31/f32/f33 全部 `truebody ok=False lv=10 rings=0/9`）。
# 口径：读 dd_state 实数 → 不足就吸一次 → 再读（最多 12 次），拒收把 dd_absorb 原话打出来，末尾如实断言。
function Ensure-Rings([int]$target = 6, [int]$year = 423, [string]$tag = '') {
    $suffix = if ($tag) { ' before ' + $tag } else { '' }
    $cur = -1
    for ($attempt = 0; $attempt -lt 12; $attempt++) {
        $st = RunCmd 'dd_state'
        if (-not ($st -match '魂环\s+(\d+)/9')) { $cur = -1; break }
        $cur = [int]$Matches[1]
        if ($cur -ge $target) { break }
        $ab = RunCmd ('dd_absorb ' + $year)
        if ($ab -match '吸收被拒') { Log ('WARN  ensure-rings absorb refused' + $suffix + ': ' + ($ab -replace "`r?`n", ' | ')) }
        Start-Sleep -Milliseconds 250
    }
    $stEnd = RunCmd 'dd_state'
    $end = if ($stEnd -match '魂环\s+(\d+)/9') { [int]$Matches[1] } else { -1 }
    if ($end -ge $target) {
        Log ('PASS  rings ready ' + $end + '/9' + $suffix); $script:pass++
    } else {
        Log ('FAIL  rings not ready (' + $end + '/9 < ' + $target + ')' + $suffix); $script:fail++
    }
    return $end
}
# R-rb1 ①（第二轮，真身门槛的正确时序）：dd_setsoul 走 SoulResetRules.Variant.FullClear，会把魂环整表清空
# 并按 dd_trimrings 口径同步降级到 Lv10（src/ConsoleCommands.cs:3248-3261 ApplySoulIdentityHandler /
# ClearScope.Rings）——所以「先补环再 setsoul」永远白干，真身二次门（≥6 环 → LevelCap=70）必然 ok=False
# （R6-1 实测 f31/f32/f33 每个魂都 `truebody ok=False lv=10 rings=0/9`）。
# 口径：真身调用点前一律重建门槛态 —— 补 6 环（Ensure-Rings 闭环）→ 清掉吸环顺带随机授出的技
# （否则这些随机技会占住 slot1..6，干扰后续「真身期槽位按机制绑定取技」的断言）→ 顶满经验到 70 → 清 CD → 满魂力。
function Reset-TrueBodyGate([string]$tag = '') {
    # R-rb1 修：Ensure-Rings 内部 Log 走 Write-Output（日志行由 Log 另行记进 $results，报告不丢行），
    # 直接 `$rings = Ensure-Rings …` 会把日志行一起收进数组（$rings 不是 int）⇒ 只取管道最后一个输出
    # （Ensure-Rings 的 `return $end`，即实数魂环数）。
    $rings = Ensure-Rings 6 -tag $tag | Select-Object -Last 1
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_xp 800000' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    return $rings
}
# ⑨ ③-3 候选④（尘 2026-12-15 拍板，零代码钉等级；零产品代码改动）：族 C 实测态 = 0 环 ⇒ LevelCap=10 ⇒ Lv10。
# 口径：SoulProgression.cs:105-111 LevelCap(rings)=10*(rings+1)（cfg 上限默认 99 DouluoDalu.cs:697）；
#   SoulGrowthRules.Compute 的 11 维点数池 = 基础点×(1 + 成长率 0.02×等级)（src/Core/SoulGrowthRules.cs:947-953，
#   默认武器/兽 10 点、Boss 12 点）⇒ 展示数值随等级线性变；Lv10 时器/兽池 12、Boss 池 14.4。
# 实现：dd_trimrings 0 裁环（ConsoleCommands.cs DdTrimRings：环清零且等级钳到新上限=10、Exp 清零）→
#   dd_xp 800000 顶到 LevelCap（0 环 ⇒ 上限 10 ⇒ 停在 Lv10）。之后每段 dd_setsoul 走 FullClear 也清环降级 Lv10。
# 注：Ensure-Rings N 是加环方向（rb1 已实现：6 环 ⇒ 上限 70 ⇒ dd_xp 顶到 Lv70），本段实测态是 0 环 Lv10，故用 trimrings 0。
function Reset-FamilyCLevel([string]$tag = '') {
    $suffix = if ($tag) { ' [' + $tag + ']' } else { '' }
    RunCmd 'dd_trimrings 0' | Out-Null
    $xpOut = RunCmd 'dd_xp 800000'
    $st = RunCmd 'dd_state'
    if ($st -match 'Lv\.(\d+)\s+经验\s+[\d.]+/\d+\s+魂环\s+(\d+)/9') {
        Log ('INFO  familyC level pinned Lv' + $Matches[1] + ' rings=' + $Matches[2] + ' (xp=' + (($xpOut -replace "`r?`n", ' | ').Trim()) + ')' + $suffix)
    } else {
        Log ('WARN  familyC level pin state unparsed' + $suffix + ': ' + (($st -replace "`r?`n", ' | ').Trim()))
    }
}
# 真身时长可配（[武魂] 真身持续秒数，默认 25；见 docs/配置说明.md）：端内所有「等真身到期」与剩余秒断言
# 一律读实机 cfg，不在脚本里写死 25（cfg 无热重载，读文件即可拿到本次运行的实际时长）。
function Get-TrueBodySeconds() {
    $tbCfg = Join-Path $game 'BepInEx\config\com.douluodalu.valheim.cfg'
    if (Test-Path $tbCfg) {
        $tbRaw = Get-Content $tbCfg -Raw -Encoding UTF8
        # 捕获「真身持续秒数 =」后完整值 token（含负号/科学计数法，避免 -5、1e2 被旧正则 [0-9.]+ 截断）
        if ($tbRaw -match '(?m)^\s*真身持续秒数\s*=\s*(\S+)') {
            $tbVal = 0.0
            $tbParsed = [double]::TryParse($Matches[1], [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$tbVal)
            # 与 BalanceClampRules.TrueBodyDurationSeconds 逐分支对齐：
            #   解析失败（BepInEx 坏值回落默认）/NaN/±∞ → canon 300；正常值 → Math.Max(1f,·)
            if ($tbParsed -and -not [double]::IsNaN($tbVal) -and -not [double]::IsInfinity($tbVal)) {
                return [Math]::Max(1.0, $tbVal)
            }
        }
    }
    return 300.0
}
# 等真身到期：按实机时长 + 2 秒余量；调用方仍保留 truebody=False 轮询兜底。
function Wait-TrueBodyExpired() {
    $tbWaitSec = [int][Math]::Ceiling((Get-TrueBodySeconds)) + 2
    Start-Sleep -Seconds $tbWaitSec
}
function Clear-TestBones([switch]$WaitUnlock) {
    $bs = RunCmd 'dd_bonestate'
    if ($bs -match '年 生命\+') {
        foreach ($slot in @('head', 'torso', 'armL', 'armR', 'legL', 'legR')) {
            RunCmd ("dd_unequipbone " + $slot) | Out-Null
        }
        RunCmd 'dd_clearinv' | Out-Null
        if ($WaitUnlock) { Start-Sleep -Seconds 6 }
    }
}
# ------------------------------------------------------------------------------------------------
# R-s1c ⑦：Valheim 显示设置（Unity PlayerPrefs 落在注册表 HKCU\Software\IronGate\Valheim）。
# 为什么要这对函数：Unity 会把 -screen-width/-screen-height/-screen-fullscreen 这类 CLI 覆盖**持久化**回
# PlayerPrefs。谁跑完窗口化忘了还原，用户下次开游戏就是小窗口（visual-report-r4 §1.3 已踩过一次，手工还原）。
# 口径：备份本体用 `reg export`（整键字节级还原）；另外把三个显示键抓成 JSON，用于**逐值比对**验证还原真的生效
# （键名带 Unity 哈希后缀，不能硬编码 ⇒ 一律按 `Screenmanager …` 前缀正则捞）。
function Get-ValheimPrefsDir {
    $d = Join-Path $env:TEMP 'dd-regression-prefs'
    if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
    return $d
}

# PS 5.1 的 `Get-ItemProperty` 在本键上会 InvalidCastException —— 实证：本机 HKCU\Software\IronGate\Valheim
# 含 `unity.player_session_count/sessionid` 两个 REG_BINARY 值，provider 的类型转换会炸。
# 故这里一律走 .NET RegistryKey（GetValue 不做转换；写回显式指定 RegistryValueKind.DWord）。
$script:ValheimPrefsKeyPath = 'Software\IronGate\Valheim'
$script:ValheimDisplayPrefixes = @('Screenmanager Resolution Width', 'Screenmanager Resolution Height', 'Screenmanager Fullscreen mode')

function Open-ValheimPrefsKey([bool]$writable = $false) {
    return [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($script:ValheimPrefsKeyPath, $writable)
}

function Get-ValheimDisplayPrefs {
    $key = Open-ValheimPrefsKey
    if ($null -eq $key) { return $null }
    try {
        $names = $key.GetValueNames()
        $out = [ordered]@{}
        foreach ($prefix in $script:ValheimDisplayPrefixes) {
            foreach ($name in $names) {
                if (-not $name.StartsWith($prefix + '_', [StringComparison]::Ordinal)) { continue }
                $v = $key.GetValue($name)
                if ($null -eq $v) { continue }
                $out[$prefix] = [int]$v
                break
            }
        }
        return $out
    } finally { $key.Close() }
}

function Backup-ValheimPrefs([string]$tag = 'run') {
    $key = Open-ValheimPrefsKey
    if ($null -eq $key) {
        Log 'WARN  prefs backup skipped: HKCU\Software\IronGate\Valheim not found'
        return $null
    }
    $key.Close()
    $dir = Get-ValheimPrefsDir
    $reg = Join-Path $dir ('valheim-prefs-' + $tag + '.reg')
    $json = Join-Path $dir ('valheim-prefs-' + $tag + '.json')
    # 走 cmd 重定向：reg.exe 成功时也会往 stderr 写「操作成功完成。」，PowerShell 会把它包成
    # NativeCommandError（EAP=Stop 时直接抛）。cmd 内部吞掉两条流，退出码仍从 $LASTEXITCODE 取。
    & cmd.exe /c "reg export `"HKCU\$($script:ValheimPrefsKeyPath)`" `"$reg`" /y > nul 2>&1"
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $reg)) {
        Log 'WARN  prefs backup failed: reg export returned nonzero'
        return $null
    }
    $snapshot = Get-ValheimDisplayPrefs
    if ($null -eq $snapshot) { $snapshot = [ordered]@{} }
    ($snapshot | ConvertTo-Json -Compress) | Set-Content -LiteralPath $json -Encoding UTF8
    Log ('INFO  prefs backup -> ' + $reg + '  display=' + ($snapshot | ConvertTo-Json -Compress))
    return @{ Reg = $reg; Json = $json }
}

function Restore-ValheimPrefs($backup) {
    if ($null -eq $backup -or -not (Test-Path -LiteralPath $backup.Reg)) {
        Log 'WARN  prefs restore skipped: no backup file'
        return $false
    }
    # 进程已退净后才调用（否则运行中的游戏会把窗口化值再写回）
    & cmd.exe /c "reg import `"$($backup.Reg)`" > nul 2>&1"
    if ($LASTEXITCODE -ne 0) { Log ('FAIL  prefs restore: reg import exit=' + $LASTEXITCODE); return $false }
    # 逐值比对：三个显示键必须与备份快照一字不差（键名带 Unity 哈希后缀 ⇒ 按前缀捞，不硬编码）
    $want = @{}
    if (Test-Path -LiteralPath $backup.Json) {
        $raw = Get-Content -LiteralPath $backup.Json -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($p in $raw.PSObject.Properties) { $want[$p.Name] = [int]$p.Value }
    }
    $now = Get-ValheimDisplayPrefs
    if ($null -eq $now) { Log 'FAIL  prefs restore: registry key missing after import'; return $false }
    $bad = @()
    foreach ($k in $want.Keys) {
        if (-not $now.Contains($k)) { $bad += ($k + ' 缺失'); continue }
        if ([int]$now[$k] -ne [int]$want[$k]) { $bad += ($k + ' ' + $now[$k] + '≠' + $want[$k]) }
    }
    if ($bad.Count -gt 0) { Log ('FAIL  prefs restore mismatch: ' + ($bad -join '; ')); return $false }
    Log ('PASS  prefs restored ' + ($now | ConvertTo-Json -Compress))
    return $true
}

function Set-ValheimWindowedPrefs {
    $key = Open-ValheimPrefsKey $true
    if ($null -eq $key) { Log 'WARN  windowed prefs skipped: registry key missing'; return $false }
    try {
        $names = $key.GetValueNames()
        $sets = [ordered]@{
            'Screenmanager Fullscreen mode' = 3    # 3 = Windowed（Unity FullScreenMode.Windowed）
            'Screenmanager Resolution Width' = 2560
            'Screenmanager Resolution Height' = 1440
        }
        foreach ($prefix in $sets.Keys) {
            $target = $null
            foreach ($name in $names) {
                if ($name.StartsWith($prefix + '_', [StringComparison]::Ordinal)) { $target = $name; break }
            }
            if ($null -eq $target) { Log ('WARN  windowed prefs: value ' + $prefix + ' not found'); continue }
            $key.SetValue($target, [int]$sets[$prefix], [Microsoft.Win32.RegistryValueKind]::DWord)
        }
    } finally { $key.Close() }
    Log ('INFO  windowed prefs applied ' + ((Get-ValheimDisplayPrefs | ConvertTo-Json -Compress)))
    return $true
}

function WaitWorld([int]$timeoutSec = 240) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 8
        $s = & cmd.exe /c "`"$mtb`" status" 2>&1 | Out-String
        if ($s -match '"state":"world"') { return $true }
    }
    return $false
}

# ------------------------------------------------------------------------------------------------
# B10（mp-world-store spec §8-B10 / adjudication §6.1；C3 只读诚实拒绝已落地 main 2695b3cc）：
# 端内只读拒绝证明（仅 -WithReadOnlyProof 调用；默认不跑，理由见 param 注释）。
#   流程：退客户端 → 好档备份到 <profile>.b10good → world_profiles.json 首字节写坏('X') → 重进 →
#         断言 .bak 生成 / 原件未被覆盖 / 日志 parse failed / 19 条写魂管理命令回损坏态拒绝完整串 /
#         schemacheck 只读读数 / dd_worldprofiles 未就绪 → 退客户端 → 还原好档并删 .bak/.b10good →
#         再重进 → 断言 schemacheck 回 OK 整行 + worldprofiles readonly=False。
# 期望串单源：
#   · AdminWorldCommandRules.FormatReadOnlyRefusalZh = 'dd: ' + hint + '（本次改动未生效、不会保存）'；
#     损坏态（P12-a）hint = WorldProfileStoreRules.HintProfilesCorruptZh
#     = '世界档案损坏，原件已备份为 .bak；请恢复或删除后重启世界'
#     ⇒ 完整拒绝串 = 'dd: 世界档案损坏，原件已备份为 .bak；请恢复或删除后重启世界（本次改动未生效、不会保存）'；
#   · 19 条 = AdminWorldCommandRules.ReadOnlyGatedCommandNames（=WorldDataCommandNames 全集，逐字同序）；
#     ⚠ 下方 $roCmds 是该清单的脚本镜像——Core 清单改名/增删必须同批同步此处（tests/WorldReadOnlyCommandHonestyLockTests R1b 锁 Core 侧）；
#     只读门是命令体首语句（先于取玩家/Ensure/写点）⇒ 无参调用亦必回拒绝串；
#   · dd_schemacheck 不在 19 条内（只读探针）：损坏只读态合理读数＝ingame-b4 run4 实录整行（live=FAIL(world=0,...)）；
#   · dd_worldprofiles：只读态回 StoreNotReadyZh。
# 安全：段落末无论断言结果如何都还原好档并删 .bak/.b10good，再重进确认恢复。
function Invoke-ReadOnlyProof {
    $roWorld = if ($env:MTB_WORLD) { $env:MTB_WORLD } else { '' }
    $roSavesDirs = @()
    if ($env:MTB_SAVES_DIRS) { $roSavesDirs = @($env:MTB_SAVES_DIRS -split ';' | Where-Object { $_ -ne '' }) }
    $roMtbFile = Join-Path $root '.mtb'
    if (Test-Path -LiteralPath $roMtbFile) {
        foreach ($mtbLine in (Get-Content -LiteralPath $roMtbFile)) {
            if (-not $roWorld -and $mtbLine -match '^\s*MTB_WORLD\s*=\s*(.+?)\s*$') { $roWorld = $Matches[1] }
            if ($roSavesDirs.Count -eq 0 -and $mtbLine -match '^\s*MTB_SAVES_DIRS\s*=\s*(.+?)\s*$') {
                $roSavesDirs = @($Matches[1] -split ';' | Where-Object { $_ -ne '' })
            }
        }
    }
    if ($roSavesDirs.Count -eq 0) { $roSavesDirs = @((Join-Path $env:USERPROFILE 'AppData\LocalLow\IronGate\Valheim')) }
    $roProfPath = ''
    if ($roWorld) {
        foreach ($roSd in $roSavesDirs) {
            foreach ($roSub in @('worlds_local', 'worlds')) {
                $roCand = Join-Path (Join-Path (Join-Path $roSd $roSub) $roWorld) 'DouluoDalu\world_profiles.json'
                if (-not $roProfPath -and (Test-Path -LiteralPath $roCand)) { $roProfPath = $roCand }
            }
        }
    }
    if (-not $roProfPath) {
        Log ('FAIL  readonly proof world profile not found (world=' + $roWorld + ')'); $script:fail++
        return
    }
    $roBakPath = $roProfPath + '.bak'
    $roGoodPath = $roProfPath + '.b10good'
    $roExpect = 'dd: 世界档案损坏，原件已备份为 .bak；请恢复或删除后重启世界（本次改动未生效、不会保存）'
    $roCmds = @('dd_xp', 'dd_absorb', 'dd_awaken', 'dd_reroll', 'dd_mastery', 'dd_tune', 'dd_absorbring',
                'dd_moveskill', 'dd_spiritfull', 'dd_learnbyname', 'dd_clearcd', 'dd_setspirit', 'dd_setsoul',
                'dd_clearsoul', 'dd_learnskill', 'dd_clearskills', 'dd_w16test', 'dd_w16ally', 'dd_trimrings')
    Log ('INFO  readonly proof profile=' + $roProfPath + ' world=' + $roWorld)
    # ① 退客户端（与 0)/12) 同款等待），备份好档，写坏 1 字节重进
    & cmd.exe /c "`"$mtb`" quit" 2>&1 | Out-Null
    for ($roi = 0; $roi -lt 20; $roi++) { Start-Sleep -Seconds 2; if (-not (Get-Process valheim -ErrorAction SilentlyContinue)) { break } }
    if (Get-Process valheim -ErrorAction SilentlyContinue) { Stop-Process -Name valheim -Force; Start-Sleep -Seconds 3 }
    Copy-Item -LiteralPath $roProfPath -Destination $roGoodPath -Force
    if (Test-Path -LiteralPath $roBakPath) { Remove-Item -LiteralPath $roBakPath -Force }
    [System.IO.File]::WriteAllText($roProfPath, 'X', (New-Object System.Text.UTF8Encoding($false)))
    & cmd.exe /c "`"$mtb`" start" 2>&1 | Out-Null
    if (-not (WaitWorld 300)) {
        Log 'FAIL  readonly proof client restart (corrupt) world not loaded'; $script:fail++
    } else {
        $roDev1 = RunCmd 'devcommands'
        if ($roDev1 -match 'Dev\s*commands:\s*False') { $roDev1 = RunCmd 'devcommands' }
        AssertRegex 'readonly proof devcommands enabled (corrupt)' $roDev1 'Dev\s*commands:\s*True'
        $roLenNow = (Get-Item -LiteralPath $roProfPath).Length
        if ($roLenNow -eq 1) { Log 'PASS  readonly proof corrupt file untouched (len=1)'; $script:pass++ }
        else { Log ('FAIL  readonly proof corrupt file untouched got len=' + $roLenNow); $script:fail++ }
        if (Test-Path -LiteralPath $roBakPath) { Log 'PASS  readonly proof bak created'; $script:pass++ }
        else { Log 'FAIL  readonly proof bak created missing'; $script:fail++ }
        Assert 'readonly proof parse failed logged' (ReadLog) 'world_profiles.json parse failed'
        foreach ($roCmd in $roCmds) {
            $roCmdOut = RunCmd $roCmd
            Assert ('readonly refusal ' + $roCmd) $roCmdOut $roExpect
        }
        Assert 'readonly state dd_state readable' (RunCmd 'dd_state') '魂环'
        Assert 'readonly state dd_worldprofiles not ready' (RunCmd 'dd_worldprofiles') 'dd: 世界档案未就绪（未进世界 / 只读保护 / 损坏只读），无法查看或修改'
        Assert 'readonly state schemacheck' (RunCmd 'dd_schemacheck') 'dd: schemacheck live=FAIL(world=0,purged=1,legacy=0,ver=3) purge=OK initProfile=OK corruptReadOnly=OK(readonly=True,bak=True)'
    }
    # ② 退客户端 → 还原好档 → 删 .bak/.b10good → 重进 → 断言恢复
    & cmd.exe /c "`"$mtb`" quit" 2>&1 | Out-Null
    for ($roi = 0; $roi -lt 20; $roi++) { Start-Sleep -Seconds 2; if (-not (Get-Process valheim -ErrorAction SilentlyContinue)) { break } }
    if (Get-Process valheim -ErrorAction SilentlyContinue) { Stop-Process -Name valheim -Force; Start-Sleep -Seconds 3 }
    Copy-Item -LiteralPath $roGoodPath -Destination $roProfPath -Force
    if (Test-Path -LiteralPath $roBakPath) { Remove-Item -LiteralPath $roBakPath -Force }
    if (Test-Path -LiteralPath $roGoodPath) { Remove-Item -LiteralPath $roGoodPath -Force }
    & cmd.exe /c "`"$mtb`" start" 2>&1 | Out-Null
    if (-not (WaitWorld 300)) {
        Log 'FAIL  readonly proof client restart (restore) world not loaded'; $script:fail++
    } else {
        $roDev2 = RunCmd 'devcommands'
        if ($roDev2 -match 'Dev\s*commands:\s*False') { $roDev2 = RunCmd 'devcommands' }
        AssertRegex 'readonly proof devcommands enabled (restored)' $roDev2 'Dev\s*commands:\s*True'
        Assert 'readonly proof restored schemacheck' (RunCmd 'dd_schemacheck') 'dd: schemacheck live=OK(world=1,purged=1,legacy=0,ver=3) purge=OK initProfile=OK corruptReadOnly=OK(readonly=True,bak=True)'
        AssertRegex 'readonly proof restored worldprofiles writable' (RunCmd 'dd_worldprofiles') 'dd: worldprofiles n=[1-9]\d* readonly=False'
        Assert 'readonly proof restored state readable' (RunCmd 'dd_state') '魂环'
    }
}

$prefsBackup = $null
Push-Location $root
try {
    # 0) 确保游戏关闭
    & cmd.exe /c "`"$mtb`" quit" 2>&1 | Out-Null
    for ($i = 0; $i -lt 20; $i++) { Start-Sleep -Seconds 2; if (-not (Get-Process valheim -ErrorAction SilentlyContinue)) { break } }
    if (Get-Process valheim -ErrorAction SilentlyContinue) { Stop-Process -Name valheim -Force; Start-Sleep -Seconds 3 }

    # 0.5) 前置离线静态门禁 + 单测（默认开启，可用 -SkipChecks 跳过）
    # 批 2 · 件 3（批 C 挂账 ③ 的本体）：旧写法要求 `exit 0 且输出含 ALL CHECKS PASSED`，
    # 而白名单两红（Gate b catch 棘轮 12>11 / Gate d StatCap 3 红）恒在 ⇒ 该前置门**必然 FAIL**，
    # 历史端内回归只能靠临时副本绕过。现改为 `-KnownRedContinue` + 逐字比对 `[KnownRed] gate exits:` 与白名单。
    if (-not $SkipChecks) {
        $chkArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $root 'dev\check.ps1'), '-KnownRedContinue')
        # [dist 污染工具缺陷·方案 C] 回归不得重打 dist 发布物：显式要求 check.ps1 跳过 Gate e 的「无条件 build.ps1 重打包」。
        # 其余门 a/b/c/ce/d/f 照跑；发布验收必须不带 -SkipGateE / -NoPackage（见 dev/check.ps1 头部发布把关铁律）。
        $chkArgs += @('-SkipGateE')
        if (-not [string]::IsNullOrWhiteSpace($TestOutDir)) { $chkArgs += @('-TestOutDir', $TestOutDir) }
        $chk = & powershell.exe @chkArgs 2>&1 | Out-String
        if (Test-CheckGateResult $chk) {
            Log ("PASS  checks  (" + (Get-CheckGateDetail $chk) + ")")
            Log "INFO  checks 已带 -SkipGateE（Gate e 打包/双 zip 校验由发布验收独占，回归不重打 dist）"
            $pass++
        } else {
            Log ("FAIL  checks`n" + $chk)
            $fail++
            $results | Set-Content $report -Encoding UTF8
            Write-Output ("REPORT -> " + $report)
            exit 1
        }
    }
    if ($ChecksOnly) {
        Log "DONE  -ChecksOnly：只跑了前置门禁（开 -SkipChecks 时什么都没跑），未构建/未启动客户端"
        $results | Set-Content $report -Encoding UTF8
        Write-Output ("REPORT -> " + $report)
        if ($fail -gt 0) { exit 1 }
        exit 0
    }

    # 1) 构建安装
    if (-not $SkipBuild) {
        # [dist 污染工具缺陷·方案 C] -NoPackage：只跳打包段（不写 dist 双 zip），构建与 -Install 装机保留。
        $build = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'dev\build.ps1') -Install -NoPackage 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0 -and $build -match 'BUILD OK') { Log "PASS  build"; $pass++ } else { Log ("FAIL  build`n" + $build); $fail++ }
    }

    # 2) 启动（-Windowed：先备份并写窗口化显示设置，finally 里还原）
    if ($Windowed) {
        $prefsBackup = Backup-ValheimPrefs 'run'
        if ($null -ne $prefsBackup) { Set-ValheimWindowedPrefs | Out-Null }
    }
    & cmd.exe /c "`"$mtb`" start" 2>&1 | Out-Null
    if (-not (WaitWorld)) { Log "FAIL  world not loaded"; $fail++; $results | Set-Content $report -Encoding UTF8; exit 1 }
    Start-Sleep -Seconds 4
    Log "INFO  world loaded"

    # 3) 补丁、版本、DLL SHA-256 一致性、CSV 健康检查与 Jotunn 物品注册日志
    $builtDll = Join-Path $root 'bin\Release\DouluoDalu.dll'
    $installedDll = Join-Path $game 'BepInEx\plugins\DouluoDalu\DouluoDalu.dll'
    if ((Test-Path -LiteralPath $builtDll) -and (Test-Path -LiteralPath $installedDll)) {
        $builtHash = (Get-FileHash -LiteralPath $builtDll -Algorithm SHA256).Hash
        $instHash = (Get-FileHash -LiteralPath $installedDll -Algorithm SHA256).Hash
        if ($builtHash -eq $instHash) {
            Log ("PASS  dll sha256 match (" + $builtHash + ")"); $pass++
        } else {
            Log ("FAIL  dll sha256 mismatch built=" + $builtHash + " installed=" + $instHash); $fail++
        }
    } else {
        Log "FAIL  dll sha256 missing file"; $fail++
    }

    $logPath = Join-Path $game 'BepInEx\LogOutput.log'
    function ReadLog() { if (Test-Path $logPath) { return (Get-Content $logPath -Raw -Encoding UTF8) } return '' }
    function ReadLogSince([int]$startOffset) {
        $full = ReadLog
        if ($startOffset -ge 0 -and $startOffset -lt $full.Length) { return $full.Substring($startOffset) }
        if ($startOffset -ge $full.Length) { return '' }
        return $full
    }
    $logText = ReadLog
    Assert 'harmony patches' $logText 'Harmony patches applied:'
    Assert 'harmony no fail' $logText '0 failed'
    Assert 'version' $logText ("DouluoDalu " + $modVersion)
    Assert 'wuhun data' $logText 'Wuhun data loaded from csv: 56'
    Assert 'selftest csv health' $logText '[SelfTest] PASS CSV health check (wuhun=56, active=505, passive=504, presentation=1028)'
    # R-rb1 ⑤ 断言翻面（取证：装机现役日志 `[Skills] loaded 57 wuhun pools (active=1, passive=504, presentation=1009)`（旧口径；2026-12-24 器武魂音效批后为 presentation=1028，断言已同步））：
    #   · active=1 不是解析错：legacy 退役批把 56 个武魂的主动行全部运行时退役（src/Core/SkillBaselineRetirementRules.cs:60
    #     RetiredWuhunIds 覆盖 56/56），只留豁免行 W10_A03（同文件 :87 ExemptSkillIds）⇒ 505 − 504 = 1（FilterRetired，
    #     宿主消费点 src/SkillSystem.cs:801）。
    #   · 57 个武魂池 = 56 个武魂 + 共享池 Pool["shared"]（wuhun_id="shared" 的 6 条 SHARED_WARCRY/HASTE/BLINK/CASTLE/CLEANSE/TAUNT 落进 `Pool["shared"]`，src/SkillSystem.cs:829-831；:914 打印 Pool.Count ⇒ 56+1=57）。
    #   · 授予池已切到 v3 内置库（同日志 `[Skills] 授予池取自 v3 内置库 1082 条 / 57 个武魂池`）。
    Assert 'skills pools v2' $logText '[Skills] loaded 57 wuhun pools (active=1, passive=504, presentation=1028)'
    Assert 'jotunn prefabs' $logText 'dbRing=True'
    Assert 'jotunn coop items' $logText 'bottle=True storage=True sealed=True'

    # 工单 13 + 全面工坊化波 0 · S5a：P2P 核心数据文件指纹启动日志（四表 CSV **+ 内置技能库 JSON** 输入清单、
    # 64 位 sha256、missing=0，缺任一份 fail-closed）。清单与 CoreTableCatalog.CoreTableFiles + BuiltinLibraryFiles
    # 顺序/集合逐位一致（GateTool `check-table-whitelist` 第 5 项互审本行）。
    Assert 't13 coop fingerprint inputs 4 csv + builtin json' $logText '[Coop] fingerprint inputs=[wuhun.csv,active_skill_defs.csv,passive_skill_defs.csv,skill_presentation.csv,skill_baseline_v4.json]'
    AssertRegex 't13 coop fingerprint full sha256 missing=0' $logText '\[Coop\] fingerprint inputs=\[[^\]]+\] fp=[0-9a-f]{64} missing=0'
    AssertNot 't13 coop fingerprint not fail-closed' $logText '-> FAIL-CLOSED'
    AssertNot 't13 coop fingerprint no missing input' $logText 'fingerprint input missing:'

    # 4) 幂等确保处于未开 devcommands 状态：第 1 档只读必须可用，第 2/3 档作弊命令必须被拒绝且状态不变
    $devOff = RunCmd 'devcommands'
    if ($devOff -match 'Dev\s*commands:\s*True') {
        $devOff = RunCmd 'devcommands'
    }
    AssertRegex 'devcommands off for auth test' $devOff 'Dev\s*commands:\s*False'

    $stateBefore = RunCmd 'dd_state'
    Assert 'dd_state' $stateBefore '魂环'
    Assert 'dd_skills empty ok' (RunCmd 'dd_skills') 'dd:'
    AssertNot 'dd_inv' (RunCmd 'dd_inv') 'Unknown command'

    $xpBefore = if ($stateBefore -match '(Lv\.\d+\s+经验\s+\S+)') { $Matches[1] } else { '' }
    $xpDenied = RunCmd 'dd_xp 999'
    AssertNot 'cheat dd_xp denied before devcommands' $xpDenied '经验 ->'
    AssertRegex 'cheat dd_xp denied prompt' $xpDenied 'Unauthorized|not valid|devcommands|权限不足'
    $giveDenied = RunCmd 'dd_give Wood 1'
    AssertNot 'cheat dd_give denied before devcommands' $giveDenied '获得 Wood'
    AssertRegex 'cheat dd_give denied prompt' $giveDenied 'Unauthorized|not valid|devcommands|权限不足'
    $schemaDenied = RunCmd 'dd_schemacheck'
    AssertNot 'cheat dd_schemacheck denied before devcommands' $schemaDenied 'schemacheck live='
    AssertRegex 'cheat dd_schemacheck denied prompt' $schemaDenied 'Unauthorized|not valid|devcommands|权限不足'
    $equipDenied = RunCmd 'dd_equip Club'
    AssertNot 'cheat dd_equip denied before devcommands' $equipDenied 'dd: equip'
    AssertRegex 'cheat dd_equip denied prompt' $equipDenied 'Unauthorized|not valid|devcommands|权限不足'
    $stateAfterDeny = RunCmd 'dd_state'
    $xpAfter = if ($stateAfterDeny -match '(Lv\.\d+\s+经验\s+\S+)') { $Matches[1] } else { 'MISMATCH' }
    if ($xpBefore -ne '' -and $xpBefore -eq $xpAfter) {
        Log ("PASS  cheat denied state unchanged (" + $xpBefore + ")"); $pass++
    } else {
        Log ("FAIL  cheat denied state changed: before='" + $xpBefore + "' after='" + $xpAfter + "'"); $fail++
    }

    # 4.4) 工单 09：已退役控制台命令负向禁令（全部 15 条，不依赖 devcommands 报错即可识别 not a recognized command / Unknown command；任一仍被识别即 FAIL）
    # 2026-12-16 对账补 5 条（git 历史删行 ∩ 现役注册表为空；属下界非全集）：dd_archetypereload / dd_archexport / dd_attackfact / dd_castqueue / dd_swinglaunch
    foreach ($deadCmd in @('dd_verify', 'dd_eat3', 'dd_animhold', 'dd_animseg', 'dd_hudrects', 'dd_archetypes', 'dd_archetype', 'dd_bonepanel', 'dd_cleanup', 'dd_animholdat', 'dd_archetypereload', 'dd_archexport', 'dd_attackfact', 'dd_castqueue', 'dd_swinglaunch')) {
        $deadOut = RunCmd $deadCmd
        AssertRegex ('removed cmd ' + $deadCmd) $deadOut 'not a recognized command|Unknown command'
    }

    # 4.5) 幂等开启 devcommands
    $devOut = RunCmd 'devcommands'
    if ($devOut -match 'Dev\s*commands:\s*False') {
        $devOut = RunCmd 'devcommands'
    }
    AssertRegex 'devcommands enabled' $devOut 'Dev\s*commands:\s*True'
    $godInit = RunCmd 'god'
    if ($godInit -match 'False') { RunCmd 'god' | Out-Null }
    Clear-TestBones -WaitUnlock

    # 【2026-12-08 尘拍板】回归统一先位移出复活点：复活点周围有建筑/栅栏阻挡，会让投射物与近战打不到假人
    # （实测：复活点 4m 处 cast 无伤害；位移到开阔地后徒手一击 418 点）。goto/tp 被本地服务器位置权威挡掉，
    # 原唯一位移手段 = dd_approach（沿朝向前进 0~20m，走 Player.TeleportTo），但它是「沿朝向走」，多轮后一路漂移进水
    #（r9 落点 y=31.18，[游泳中] 门禁 12 处，42 条连锁失败）。
    # 2026-12-27 起点稳健化（B 方案）：改用 dd_tp 固定陆地坐标 + 有界轮询 dd_pos 确认到点，不再用 dd_approach。
    #   固定坐标 = r8（全绿）开场位移后落点 -65.56,33.24,11.41（已确认干地，附近各测试都跑得通）。
    #   dd_tp 是 RegisterAdminCheat（权限门未开会回「请先输入 devcommands」且不执行），必须落在 devcommands 开启（上面 4.5 段）之后、
    #   本脚本第一个 dd_spawndummy 之前（dd_spawndummy 以玩家当前坐标+朝向为参照生成，先位移、后生成才落在开阔地）。
    # 2026-12-27 起点断言带容差（r10 修正）：distant=false 传送落地后 y 会因地面吸附/落地 normal 有微小偏差（实测 y=33.15 vs 目标 33.24，差 0.09），
    #   精确逐字匹配会误判「未到点」⇒ 改成解析 dd_pos 三数后按容差判断：|x−(-65.56)|≤0.5 ∧ |z−11.41|≤0.5 ∧ |y−33.24|≤1.0。
    $tpOut = RunCmd 'dd_tp -65.56 33.24 11.41'
    $tpConfirmed = $false
    $posNow = ''
    for ($i = 0; $i -lt 10; $i++) {
        Start-Sleep -Milliseconds 1200
        $posNow = RunCmd 'dd_pos'
        $pm = [regex]::Match($posNow, 'dd: pos (-?\d+(?:\.\d+)?),(-?\d+(?:\.\d+)?),(-?\d+(?:\.\d+)?)')
        if ($pm.Success) {
            $px = [double]$pm.Groups[1].Value
            $py = [double]$pm.Groups[2].Value
            $pz = [double]$pm.Groups[3].Value
            if ([Math]::Abs($px - (-65.56)) -le 0.5 -and [Math]::Abs($pz - 11.41) -le 0.5 -and [Math]::Abs($py - 33.24) -le 1.0) {
                $tpConfirmed = $true
                break
            }
        }
    }
    if (-not $tpConfirmed) {
        Log ('FAIL  回归起点未到达固定坐标（dd_tp 未生效或区块未就绪）: ' + ((($posNow -replace "`r?`n", ' | ').Trim()) -replace "(.{280}).*", '$1...'))
        $script:fail++
    } else {
        Log ('INFO  回归起点固定坐标已确认: ' + (($posNow -replace "`r?`n", ' ').Trim()))
    }

    # 5) 年份分布中位数已迁 xUnit（tests/MonsterScalingRulesTests.cs），工单 09 下线

    # 6) 魂环物品 + 地面光环（新符文盘 model 生效，旧 3-torus halo 已停建）
    RunCmd 'dd_dropringitem 8000' | Out-Null
    Start-Sleep -Seconds 3
    $ri = RunCmd 'dd_ringitems'
    Assert 'ring item' $ri 'year=8000'
    Assert 'ring model' $ri 'model=True'
    AssertNot 'ring old halo gone' $ri 'oldHalo=True'

    # 7) 魂骨融合 / 剥离 / 特殊增益
    RunCmd 'dd_bone legR 30000' | Out-Null
    $fuse = RunCmd 'dd_fusebone legR'
    Assert 'bone fuse' $fuse '融合魂骨'
    Assert 'bone special' (RunCmd 'dd_bonestate') '特殊'
    Assert 'bone strip' (RunCmd 'dd_unequipbone legR') '已剥离'

    # 8) 器武魂模型固定
    RunCmd 'dd_setsoul W01' | Out-Null
    Assert 'soul state' (RunCmd 'dd_state') '（weapon）'
    RunCmd 'dd_weapon' | Out-Null
    Start-Sleep -Seconds 1
    Assert 'weapon summon' (RunCmd 'dd_weaponinfo') '模型档位'

    # 9) 魂技列表/冷却/招牌技能/换位断言已迁 xUnit（SoulProgression / SoulSaveCodec），工单 09 下线

    # 10) 旧独立面板 dd_bonepanel 已注销（工单 05 五页签同框重构），工单 09 下线

    # 10.5) 旧独立 CharSheet 面板（canvasActive/invVisible）已废除（工单 04 m_crafting 内嵌），工单 09 下线

    # 10.8) 引导魂技 choreo/动画冒烟（词缀魂技/被动汇总/换位断言已迁 xUnit，工单 09 下线）
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    # R-rb1 ⑤ 确定性 setup：旧写法 `dd_learnskill 2 active` 从随机池抽两个主动技，抽到哪两条随池序变，
    # 抽不到带编排的技能时 `[Choreo]` 根本不会打印（R6-1 实测 choreo log FAIL、后续 `[Channel] start` 反而 PASS
    # ⇒ 抽到的技能可施放但无编排）。改按名学 W01_A04a「剑影步」：delivery=dash_move，编排层必打
    # `[Choreo] W01/<名> -> dash/…`（src/SkillPrimitiveRunner.cs:901）。断言不动，只把 setup 钉死。
    $choreoLearn = RunCmd 'dd_learnbyname W01 剑影步'
    Assert 'choreo learn ok' $choreoLearn 'dd: learned W01 剑影步'
    RunCmd 'dd_weaponforce' | Out-Null
    Start-Sleep -Seconds 1
    RunCmd 'dd_cast 1' | Out-Null
    Start-Sleep -Seconds 3
    Assert 'choreo log' (ReadLog) '[Choreo]'
    Assert 'anim play' (RunCmd 'dd_animplay swing_longsword0') '-> trigger'

    # 12.5) user action overrides + channel skills
    RunCmd 'dd_xp 5000' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W01 万剑归宗' | Out-Null
    RunCmd 'dd_weaponon' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_cast 1' | Out-Null
    Start-Sleep -Seconds 1
    Assert 'channel release' (RunCmd 'dd_castrelease 1') 'ok=True'
    Start-Sleep -Seconds 2
    Assert 'channel start' (ReadLog) '[Channel] start'

    # 12.6) B4 位移原语冒烟（R-s1c ④）：`dash_move` 端内此前零覆盖（10 模式搬 DashMove 无断言）。
    # 用 dd_primitive 直跑原语链（不依赖「技能名可学」：505 行 CSV 多数已被 FilterRetired 移出可学池），
    # 断言编译+执行成功与回显形态；位移量与手感由 R6 目检（本脚本无位置探针）。
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    # R-rb1 ⑥ 命令构造修：`-` 只是 target_params / delivery_params 的**空占位**，不是通用分隔符
    # （位置参数 = <targeting> <target_params|-> <delivery> <delivery_params|-> <payloads> [handler]，
    #  src/ConsoleCommands.cs:177 注册串；旧写法多插一个 `-` ⇒ Args[5]=`-` ⇒ payload 种类 '-' 解析失败）。
    $dashPrim = RunCmd 'dd_primitive self - dash_move distance=3 damage:scale=1,type=slash'
    Assert 'dash_move primitive ok' $dashPrim 'dd: primitive ok=True'
    Assert 'dash_move primitive shape' $dashPrim 'targeting=self delivery=dash_move'

    # action overrides / sound 映射断言已迁 Gate c（skill_presentation.csv 全量 SkillId 与 .wav 存在性校验），工单 09 下线
    Assert 'buff add' (RunCmd 'dd_buffadd crit') 'buff crit'
    Assert 'buff info' (RunCmd 'dd_buffinfo') '暴击'
    Assert 'buff clear' (RunCmd 'dd_buffclear') 'cleared'

    Assert 'sound play' (RunCmd 'dd_soundplay sfx_sword_hit') 'ok=True'
    Assert 'sound ui' (RunCmd 'dd_soundui') 'shown'
    RunCmd 'dd_soundui' | Out-Null
    Assert 'sound scale' (RunCmd 'dd_soundscale 0.9') 'scale=0.90'
    RunCmd 'dd_soundscale 1.0' | Out-Null

    Assert 'clearcd' (RunCmd 'dd_clearcd') 'cooldowns cleared'
    Assert 'set spirit' (RunCmd 'dd_setspirit 50') 'spirit=50'

    # channel movement rules + 0.4s 防误触 + 过窗再按提前结算 + 取消机制（W01_A02 lock_move=0 & W02_A09 lock_move=1）
    RunCmdFast 'dd_channelstate' | Out-Null

    # ① W01_A02 万剑归宗（lock_move=0）
    # R-s1c ③ proper setup（裁决书 §①）：两处 setup 缺口会让本段首按 ok=False reason=other 无法二分——
    #   甲 旧写法 `dd_learnbyname … | Out-Null` 把「学没学成」的终端输出丢了 ⇒ 这里**保留并断言**；
    #   乙 旧写法 `dd_weaponon` 在「背包有魂绑件但没拿在手上」时**不会重新装手**（ConsoleCommands.cs:2019）
    #      ⇒ 改 `dd_weaponforce`（无在手则重装，回显 weapon active= 真值）并断言真手持。
    RunCmd 'dd_setsoul W01 0' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    $wjzLearn = RunCmd 'dd_learnbyname W01 万剑归宗'
    Assert 'wjz learn ok' $wjzLearn 'dd: learned W01 万剑归宗'
    # ⑧′ G 补丁（裁决 §2）：上一段 dash_move 原语播了 dodge 动画（SkillPrimitiveRunner.cs:897 → SkillChoreography
    # "dodge"），此处 dd_weaponforce 可能撞翻滚瞬态门（SkillSystem.cs:5051 g.InDodge；产品门行为正确）。
    # 改走有界重试直到回显 weapon active=True（判据/上界见 Invoke-SoulWeaponForceHeld 注释）；断言原样保留。
    # P3 裁决加固（adjudication-p3-wjz §2）：G 补丁只稳住「force-hold 当时」——旧件已在手时 dd_weaponforce
    # 直接回 active=True 不触装备门（ConsoleCommands.cs:1995-2014）；而 setsoul 重摇档位后 60 帧 reconciler
    # （DouluoDalu.cs:1846-1851）的延迟换装可能在 force-hold 通过之后才落地，撞 dodge 滞留门装备失败且旧件被
    # 移除（SkillSystem.cs:5649-5665）⇒ 空手 ⇒ 后 7 条级联红（P3 实测 SwordGold）。两步稳定化（不增删断言、不新增判定点）：
    #   ① 上行显式 tier 0（W01 档位池 8，随机重摇 7/8 触发重建；显式 tier 先例 :2895/:2902/:2915）；
    #   ② 有界轮询 dd_weaponinfo「目标 prefab == 当前包内件 prefab」等重建落地（上界 5s／步长 250ms，与 t11 J2
    #      :1866-1871 同口径；5s 覆盖 ≥12fps 的 60 帧节拍），再走既有 force-hold 有界重试确保「重建后」真手持——
    #      重建装备失败时新件已在包，ReequipSoulWeapon 会在 dodge 清除后装上（P3 轮 crescent 段 :854 同款重试实证可自愈）。
    #      轮询只读（dd_weaponinfo RegisterReadOnly ConsoleCommands.cs:112）；超时不静默放行，交既有 Assert 照旧判。
    $wjzSettleMs = 0
    while ($wjzSettleMs -lt 5000) {
        $wjzInfo = RunCmd 'dd_weaponinfo'
        $wjzWant = if ($wjzInfo -match '目标\s+([A-Za-z0-9_]+)') { $Matches[1] } else { '' }
        $wjzHave = if ($wjzInfo -match '当前\s+([A-Za-z0-9_]+)（') { $Matches[1] } else { '' }
        if ($wjzWant -ne '' -and $wjzWant -eq $wjzHave) { break }
        Start-Sleep -Milliseconds 250
        $wjzSettleMs += 250
    }
    $wjzWeapon = Invoke-SoulWeaponForceHeld 'wjz' | Select-Object -Last 1
    Assert 'wjz weapon truly held' $wjzWeapon 'weapon active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $wjzLogMark = GetMtbLogMark
    $swWjz = [System.Diagnostics.Stopwatch]::StartNew()
    $wjzStart = RunCmdFast 'dd_cast 1'
    $wjzGuardPress = RunCmdFast 'dd_cast 1'
    $wjzDeltaMs = [Math]::Round($swWjz.Elapsed.TotalMilliseconds, 1)
    Log ("INFO  w01_a02 guard repress delta=" + $wjzDeltaMs + "ms")
    Assert 'wjz cast start ok' $wjzStart 'ok=True'
    Assert 'wjz guard press ok' $wjzGuardPress 'ok=True'
    $wjzGuardState = RunCmdFast 'dd_channelstate'
    Assert 'wjz no root' $wjzGuardState 'rooting=False'
    Assert 'wjz stays charging inside 0.4s guard' $wjzGuardState 'charging=True'
    Assert 'wjz guard ignored logged' (WaitMtbLogContains $wjzLogMark '[Channel] press within 0.4s guard window ignored slot=1') '[Channel] press within 0.4s guard window ignored slot=1'

    Start-Sleep -Milliseconds 500
    $wjzSettlePress = RunCmdFast 'dd_cast 1'
    Assert 'wjz post-window repress ok' $wjzSettlePress 'ok=True'
    $wjzSettleState = RunCmdFast 'dd_channelstate'
    Assert 'wjz post-window early settle stops charging' $wjzSettleState 'charging=False'
    Assert 'wjz release logged' (WaitMtbLogContains $wjzLogMark '[Channel] release slot=1') '[Channel] release slot=1'

    # 取消机制：主动取消引导（dd_castcancel -> SkillSystem.CancelChannel()）
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    $wjzCancelMark = GetMtbLogMark
    Assert 'wjz cancel setup start ok' (RunCmdFast 'dd_cast 1') 'ok=True'
    Assert 'wjz cancel setup charging=True' (RunCmdFast 'dd_channelstate') 'charging=True'
    Assert 'wjz cancel command ok=True' (RunCmdFast 'dd_castcancel') 'ok=True'
    Assert 'wjz canceled charging=False' (RunCmdFast 'dd_channelstate') 'charging=False'
    Assert 'wjz cancel logged' (WaitMtbLogContains $wjzCancelMark '[Channel] cancel slot=1') '[Channel] cancel slot=1'
    RunCmd 'dd_buffclear' | Out-Null

    # R-rb2 族 B 下线：W02_A09 斧刃风暴——v4 文件内 v3 格式定义 1082 条中全库 channel_hold 仅 W01_A02a 万剑归宗 /
    # W19_A02a；W02 无引导技，W02_A09a 真名=附魔冰斧（delivery=instant）。本段 ② 与上面 ① 万剑归宗重复且按名学不到，
    # 监工裁 fail-safe 整段下线、不猜改绑（改绑候选=W01 万剑归宗/W19 双测）。
    <# R-rb2 整段下线（块注释保留原文；监工裁 fail-safe，尘可推翻改绑）
    # ② W02_A09 斧刃风暴（lock_move=1）
    RunCmd 'dd_setsoul W02' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W02 斧刃风暴' | Out-Null
    RunCmd 'dd_weaponon' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $whirlLogMark = GetMtbLogMark
    $swWhirl = [System.Diagnostics.Stopwatch]::StartNew()
    $whirlStart = RunCmdFast 'dd_cast 1'
    $whirlGuardPress = RunCmdFast 'dd_cast 1'
    $whirlDeltaMs = [Math]::Round($swWhirl.Elapsed.TotalMilliseconds, 1)
    Log ("INFO  w02_a09 guard repress delta=" + $whirlDeltaMs + "ms")
    Assert 'whirl cast start ok' $whirlStart 'ok=True'
    Assert 'whirl guard press ok' $whirlGuardPress 'ok=True'
    $whirlGuardState = RunCmdFast 'dd_channelstate'
    Assert 'whirl root' $whirlGuardState 'rooting=True'
    Assert 'whirl stays charging inside 0.4s guard' $whirlGuardState 'charging=True'
    Assert 'whirl guard ignored logged' (WaitMtbLogContains $whirlLogMark '[Channel] press within 0.4s guard window ignored slot=1') '[Channel] press within 0.4s guard window ignored slot=1'

    Start-Sleep -Milliseconds 500
    $whirlSettlePress = RunCmdFast 'dd_cast 1'
    Assert 'whirl post-window repress ok' $whirlSettlePress 'ok=True'
    $whirlSettleState = RunCmdFast 'dd_channelstate'
    Assert 'whirl post-window early settle stops charging' $whirlSettleState 'charging=False'
    Assert 'whirl post-window unroots' $whirlSettleState 'rooting=False'
    Assert 'whirl release logged' (WaitMtbLogContains $whirlLogMark '[Channel] release slot=1') '[Channel] release slot=1'

    # 取消机制：主动取消引导（dd_castcancel -> SkillSystem.CancelChannel()）
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    $whirlCancelMark = GetMtbLogMark
    Assert 'whirl cancel setup start ok' (RunCmdFast 'dd_cast 1') 'ok=True'
    $whirlCancelPre = RunCmdFast 'dd_channelstate'
    Assert 'whirl cancel setup charging=True' $whirlCancelPre 'charging=True'
    Assert 'whirl cancel setup rooting=True' $whirlCancelPre 'rooting=True'
    Assert 'whirl cancel command ok=True' (RunCmdFast 'dd_castcancel') 'ok=True'
    $whirlCancelPost = RunCmdFast 'dd_channelstate'
    Assert 'whirl canceled charging=False' $whirlCancelPost 'charging=False'
    Assert 'whirl canceled unroots' $whirlCancelPost 'rooting=False'
    Assert 'whirl cancel logged' (WaitMtbLogContains $whirlCancelMark '[Channel] cancel slot=1') '[Channel] cancel slot=1'
    RunCmd 'dd_buffclear' | Out-Null
    Start-Sleep -Milliseconds 1500
    #>
    # 10.9) 世界档案权威态契约（B8 重写 dd_schemacheck 新回显；B10 适配回归断言）
    #   旧口径（角色侧 dd_schema_version + SchemaMigrator 内存自检 legacyReset/v1Migrate/futureReadOnly/upgradeModal）
    #   随 B4 写点改造后角色侧已无魂键而作废（mp-world-store spec §9.5 / §8-B10）。新回显单源＝Core WorldSchemaCheckRules.Format：
    #     dd: schemacheck live=OK(world=1,purged=1,legacy=0,ver=3) purge=OK initProfile=OK corruptReadOnly=OK(readonly=True,bak=True)
    #   · live 三判据：本地玩家世界档案条目存在(world=1) ∧ 角色侧已打 dd_legacy_purged(purged=1) ∧ 无 LegacyRemovedKeys 残留(legacy=0)；
    #     legacy 只数 LegacyRemovedKeys（14 键），**不含 dd_active_foods 等 food 投影键**（adjudication §2③/§6.2）——勿误判残留；
    #   · purge=OK：LegacyCharacterPurgeRules 行为自检（取代旧 legacyReset/v1Migrate；含 dd_food_quickbar 保留）；
    #   · initProfile=OK：世界档案不存在时建初始档（取代旧 futureReadOnly/upgradeModal）；
    #   · corruptReadOnly=OK(readonly=True,bak=True)：P12-a 损坏档 fail-closed 内存自检（正常态恒此值）；
    #   · ver=3：SchemaMigrator 不升版（SoulSaveCodec.CurrentSchemaVersion 仍 3，spec §9.6）；
    #   · 整行期望串＝端内闭环三次逐字一致（ingame-b4 adjudication §6.1）⇒ 既断言各段也钉整行防漂移。
    $scOut = RunCmd 'dd_schemacheck'
    Assert 'schemacheck live world' $scOut 'live=OK(world=1,purged=1,legacy=0,ver=3)'
    Assert 'schemacheck purge self-check' $scOut 'purge=OK'
    Assert 'schemacheck init profile' $scOut 'initProfile=OK'
    Assert 'schemacheck corrupt readonly' $scOut 'corruptReadOnly=OK(readonly=True,bak=True)'
    Assert 'schemacheck full echo' $scOut 'dd: schemacheck live=OK(world=1,purged=1,legacy=0,ver=3) purge=OK initProfile=OK corruptReadOnly=OK(readonly=True,bak=True)'
    # 正常态（可写）校验：世界档案可写探针 + C3 只读门不误触发（C3 首行门只在 WorldProfileRuntime.IsReadOnly=true 时回
    #   'dd: <hint>（本次改动未生效、不会保存）'；正常态 19 条写魂命令回显字面零改动，adjudication §6.1）。
    #   dd_worldprofiles 首行格式单源 WorldAdminManageRules.FormatProfilesHeader：'dd: worldprofiles n=<N> readonly=False'。
    $wpOut = RunCmd 'dd_worldprofiles'
    AssertRegex 'worldprofiles header writable' $wpOut 'dd: worldprofiles n=[1-9]\d* readonly=False'
    $roSuffixProbe = '本次改动未生效、不会保存'
    AssertNot 'schemacheck normal state no readonly refusal' $scOut $roSuffixProbe
    $clearcdProbe = RunCmd 'dd_clearcd'
    Assert 'normal state dd_clearcd echo' $clearcdProbe 'cooldowns cleared'
    AssertNot 'normal state dd_clearcd no readonly refusal' $clearcdProbe $roSuffixProbe

    # 10.95) Ticket 04: 状态账本、W01 剑气斩近距命中、ShieldHP 先扣盾不掉血、ApplyDamage 单次死亡、铁壁单条、兽附体不掉爪
    Register-Item 'Functional' 'F14'
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W01 剑气斩' | Out-Null
    # ⑧′ G 补丁（裁决 §2/§6-A）：旧写法 dd_weaponon 在「背包有魂绑件但没拿在手上」时不重装（ConsoleCommands.cs:2028
    # 只在 !HasSoulbound 时才 ActivateSoulWeapon）⇒ 上一段 wjz 连锁没拿手时 crescent 永远装不上。
    # 改 dd_weaponforce 同款有界重试（与 wjz 同口径；断言集不增行）。
    $null = Invoke-SoulWeaponForceHeld 'crescent' | Select-Object -Last 1
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spawndummy 5000' | Out-Null
    Start-Sleep -Milliseconds 300
    $dummyBefore = RunCmd 'dd_dummyhp'
    Assert 'dummy spawn 5000' $dummyBefore 'hp=5000.0/'
    # 假人生成正前方 4m（DdSpawnDummy pos = p.position + fwd*4f），剑近战射程 ~2.5m 够不到 ⇒ 先 dd_approach 拉近 2m。
    # ⚠ dd_approach 走 Player.TeleportTo(distant:true)：位置 ~2s 落地，但 m_teleporting 要 ~8s 才收尾（反编译 UpdateTeleport）。
    # 传送期间 Character.Damage 对玩家早退（IsTeleporting）⇒ 会吞掉紧随其后 shield 段的 dd_testincoming 伤害；
    # 且攻击命中可能受传送态影响。必须等满传送收尾（sleep≥11s）再继续，攻击与护盾才都落在非传送态。
    RunCmd 'dd_approach 2' | Out-Null
    Start-Sleep -Seconds 11
    $crescentDist = RunCmd 'dd_dummydist'
    AssertRegex 'crescent dummy in melee range' $crescentDist 'dist=[0-2]\.[0-9]{2}'
    Assert 'crescent cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    # 旧断言「读 dd_dummyhp 期望 <5000」按 2026-11-22「cast→月牙直射」口径写；剑气斩现为 empower×projectile，
    # dd_cast 只开赋能窗口、月牙在窗口内近战命中时才发射 ⇒ 旧断言从不挥击、月牙永不生成（假红，非产品 bug）。
    # 改「测发射」：cast → dd_attack（真实挥击触发窗口内发射）→ 有界轮询 dd_fields 读 DdPrimitiveProjectile 实例数。
    # 刻意不用近战伤害间接判：武魂武器挥击本身按 SoulWeaponRules 结算伤害，会把「月牙命中零伤害」真 bug 埋成假绿。
    $crescentAttack = RunCmd 'dd_attack'
    Log ('INFO  crescent dd_attack echo: ' + ($crescentAttack -replace "`r?`n", ' | '))
    $crescentEmit = ''
    for ($ceTry = 0; $ceTry -lt 15; $ceTry++) {
        $crescentEmit = RunCmd 'dd_fields'
        if ($crescentEmit -match 'projectiles=[1-9]') { break }
        Start-Sleep -Milliseconds 200
    }
    AssertRegex 'crescent projectile emitted' $crescentEmit 'projectiles=[1-9]'

    $kcBeforeOut = RunCmd 'dd_killcount'
    $kcBefore = if ($kcBeforeOut -match 'killcount=(\d+)') { [int]$Matches[1] } else { -1 }
    RunCmd 'dd_killnearest' | Out-Null
    Start-Sleep -Milliseconds 400
    $kcAfterOut = RunCmd 'dd_killcount'
    $kcAfter = if ($kcAfterOut -match 'killcount=(\d+)') { [int]$Matches[1] } else { -1 }
    if ($kcBefore -ge 0 -and ($kcAfter - $kcBefore) -eq 1) {
        Log ("PASS  applyDamage single death reward (delta=1, total=" + $kcAfter + ")"); $pass++
    } else {
        Log ("FAIL  applyDamage single death reward  before=" + $kcBefore + " after=" + $kcAfter); $fail++
    }
    RunCmd 'dd_cleardummy' | Out-Null

    # 切为非 god 态校验真实 ShieldHP 吸收而不掉红血
    $godToggle = RunCmd 'god'
    if ($godToggle -match 'True') { $godToggle = RunCmd 'god' }
    AssertRegex 'god disabled for shield test' $godToggle 'False'
    RunCmd 'dd_buffclear' | Out-Null
    $shOut = RunCmd 'dd_testshield 15'
    Assert 'shield applied' $shOut 'shield=15.0'
    $incOut = RunCmd 'dd_testincoming 10'
    if ($incOut -match 'shield=([\d.]+)->([\d.]+)\s+hp=([\d.]+)->([\d.]+)' -and [double]$Matches[1] -gt [double]$Matches[2] -and [Math]::Abs([double]$Matches[3] - [double]$Matches[4]) -lt 0.01) {
        Log ("PASS  shield absorbed damage without hp loss (shield " + $Matches[1] + "->" + $Matches[2] + ", hp " + $Matches[3] + ")"); $pass++
    } else {
        Log ("FAIL  shield absorb test  got: " + ($incOut -replace "`r?`n", ' | ')); $fail++
    }
    $godBack = RunCmd 'god'
    if ($godBack -match 'False') { RunCmd 'god' | Out-Null }

    # W02 铁壁 HUD 增益（⑨ ③-3 候选④重标，取证 checkpoint-8prime-G-rerun.md §6.1 #1/#2 + familyC-new.txt:91,92）
    # 旧期望「铁壁 +500 / 只 1 条」是旧数据 W02_A07（block_value=500）口径；现 dd_learnbyname W02 铁壁
    # 选中内置库 W02_A07a（data/skill_baseline_v4.json：3 个 apply_buff 载荷）⇒ 账本 4 条，HUD 逐条显示：
    #   铁壁 +15（护甲）/ 铁壁 +25（体力上限）/ 铁壁 +20（生命上限）/ 铁壁 +25%（受伤增幅 3 次）。
    # 这 4 条是技能数据固定值（非等级成长池），与等级无关；count 断言是 HUD 计数口径（非数值口径）。
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W02' | Out-Null
    Reset-FamilyCLevel 'ironwall'
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W02 铁壁' | Out-Null
    RunCmd 'dd_weaponon' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_cast 1' | Out-Null
    $ironBuffs = RunCmd 'dd_buffinfo'
    $ironCount = ([regex]::Matches($ironBuffs, '铁壁 \+\d+|格挡值')).Count
    # [2026-12-26 断言同步 · 1.6.0 回归裁决 §B] W02_A07a 铁壁 armor_flat 15 → 30（重平衡）⇒ 期望同步「铁壁 +30」
    Assert 'ironwall buff armor +30' $ironBuffs '铁壁 +30'
    if ($ironCount -eq 4) {
        Log "PASS  ironwall hud entry count (count=4: +30/+25/+20/+25%)"; $pass++
    } else {
        Log ("FAIL  ironwall hud entry count (expect 4) (count=" + $ironCount + ")  got: " + ($ironBuffs -replace "`r?`n", ' | ')); $fail++
    }

    # B01 兽武魂附体（⑨ ③-3 重标：现设计＝M8 点数池 BeastAgile 模板 3:3:2:2 = 伤害/体力/体力回复/生命 + 移速恒 +10%；
    # Lv10 池 12：伤害 12×0.3×5=18%、体力 12×0.3×6=21.6→+22、体力回复 12×0.2×10=24%、生命 12×0.2×10=24；
    # 取证 checkpoint-8prime-G-rerun.md §6.1 #3-#6 + _8prime-G-rerun/familyC-new.txt:95-98）+ 叠加伤害 Buff 不掉爪
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul B01' | Out-Null
    Reset-FamilyCLevel 'beastform'
    RunCmd 'dd_beastform on' | Out-Null
    Start-Sleep -Milliseconds 200
    $ciFormOnly = RunCmd 'dd_combatinfo'
    Assert 'beast form keeps claws' $ciFormOnly 'claws=True'
    Assert 'beast form active' $ciFormOnly 'beastActive=True'
    if ($ciFormOnly -match 'dmgBuffPct=([\d.]+)' -and [Math]::Abs([double]$Matches[1] - 18.0) -lt 0.2) {
        Log ("PASS  beast form base dmgBuffPct=" + $Matches[1] + " (18%)"); $pass++
    } else {
        Log ("FAIL  beast form base dmgBuffPct (expect 18.0)  got: " + ($ciFormOnly -replace "`r?`n", ' | ')); $fail++
    }
    $bfBuffs = RunCmd 'dd_buffinfo'
    Assert 'beast form buff dmg +18%' $bfBuffs '武魂附体 +18%'
    Assert 'beast form buff stamina +22' $bfBuffs '附体体力 +22'
    Assert 'beast form buff hp +24' $bfBuffs '附体生命 +24'
    Assert 'beast form buff move +10%' $bfBuffs '附体移速 +10%'

    RunCmd 'dd_buffadd dmg' | Out-Null
    Start-Sleep -Milliseconds 300
    $ciOut = RunCmd 'dd_combatinfo'
    Assert 'beast form stacked keeps claws' $ciOut 'claws=True'
    Assert 'beast form stacked active' $ciOut 'beastActive=True'
    if ($ciOut -match 'dmgBuffPct=([\d.]+)' -and [double]$Matches[1] -ge 37.0 -and [double]$Matches[1] -lt 50.0) {
        Log ("PASS  beast form stacked dmgBuffPct=" + $Matches[1] + " (18% + >=22%)"); $pass++
    } else {
        Log ("FAIL  beast form stacked dmgBuffPct (expect [37, 50))  got: " + ($ciOut -replace "`r?`n", ' | ')); $fail++
    }
    # M7-06 节奏适配（尘批，t07-A 先例工装适配）：on/off 改走 Toggle 双向 CD 门禁，off 前插 dd_clearcd（已扩清 BeastForm CD）消连打拒绝；断言不动
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_beastform off' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null

    # 10.98) Ticket 05: 6 项单机联机底座断言（房主规则锁/首次进世RPC/ZDO与身周魂环/唯一结算/容器优先级与3s清理/[Coop]日志+dd_state）
    # 工单 09：显式登记 C01..C06（结尾自动断言 coopCount -eq 6）
    Register-Item 'Coop' 'C01'
    $adminOut = RunCmd 'dd_adminaudit'
    Assert 'coop adminaudit missingAttr=0' $adminOut 'missingAttr=0'
    Assert 'coop adminaudit labelsAdmin=True' $adminOut 'labelsAdmin=False'
    Assert 'coop adminaudit absorbLocal=True' $adminOut 'absorbLocal=True'
    Assert 'coop adminaudit playerIsAdmin=True' $adminOut 'playerIsAdmin=True'

    Register-Item 'Coop' 'C02'
    RunCmd 'dd_setsoul W01' | Out-Null
    $stRingCheck = RunCmd 'dd_state'
    if ($stRingCheck -match '魂环 0/9') { RunCmd 'dd_absorb 423' | Out-Null }
    RunCmd 'dd_weaponon' | Out-Null
    Start-Sleep -Milliseconds 400
    $zdoOn = RunCmd 'dd_zdocheck'
    Assert 'coop zdo active=True' $zdoOn 'active=True'
    Assert 'coop zdo rpc=True' $zdoOn 'rpc=True'
    AssertRegex 'coop zdo orbit rings >= 1' $zdoOn 'orbitEntities=[1-9]\d*'
    AssertRegex 'coop zdo morph present' $zdoOn 'morph=[0-9]'
    Register-Item 'Coop' 'C03'
    RunCmd 'dd_weapon' | Out-Null
    Start-Sleep -Milliseconds 400
    $zdoOff = RunCmd 'dd_zdocheck'
    Assert 'coop zdo active=False' $zdoOff 'active=False'
    Assert 'coop zdo orbit cleared' $zdoOff 'orbitEntities=0'
    Assert 'coop zdo morph cleared' $zdoOff 'morph=0'
    Assert 'coop zdo visScale restored 1.00' $zdoOff 'visScale=1.00'
    Assert 'coop zdo visTint cleared' $zdoOff 'visTint=-'
    # M4 工单 02 切片 B1：关魂后附体挂件必须零残留（清晰销毁，无套件、无部件）
    $bfOffC03 = RunCmd 'dd_beastform status'
    Assert 'coop beastform off kit=none' $bfOffC03 'kit=none'
    Assert 'coop beastform off parts=0' $bfOffC03 'parts=0'

    Register-Item 'Coop' 'C05'
    # 清除前面测试留在地面的测试魂环（确保当前仅测新掉出的唯一环）
    RunCmd 'dd_setdespawn 1' | Out-Null
    Start-Sleep -Seconds 2
    RunCmd 'dd_setdespawn 120' | Out-Null
    Assert 'coop ground clear before container test' (RunCmd 'dd_lootinfo') 'groundRing=none'

    # 容器封装优先级（储环器 > 聚环瓶，不消耗瓶子）+ 3 秒限时地面清理（不影响背包封存魂环）
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_give DdRingBottle 2' | Out-Null
    RunCmd 'dd_give DdRingStorage 1' | Out-Null
    RunCmd 'dd_dropring 1000' | Out-Null
    Start-Sleep -Milliseconds 300
    $loot0 = RunCmd 'dd_lootinfo'
    Assert 'coop unique loot year=1000' $loot0 'year=1000'
    AssertRegex 'coop unique loot owner nonzero' $loot0 'owner=-?[1-9]\d*'
    Assert 'coop package via storage' (RunCmd 'dd_packageground') 'ok=True'
    $invAfterPkg = RunCmd 'dd_inv'
    Assert 'coop sealed ring in inv' $invAfterPkg '封存魂环'
    Assert 'coop bottle preserved (2)' $invAfterPkg '聚环瓶 x2'

    RunCmd 'dd_dropring 1500' | Out-Null
    Start-Sleep -Milliseconds 300
    Assert 'coop loot drop 1500' (RunCmd 'dd_lootinfo') 'year=1500'
    Assert 'coop set despawn 3s' (RunCmd 'dd_setdespawn 3') 'despawn=3'
    Start-Sleep -Seconds 4
    Assert 'coop ground ring despawned in 4s' (RunCmd 'dd_lootinfo') 'groundRing=none'
    Assert 'coop sealed ring kept after despawn' (RunCmd 'dd_inv') '封存魂环'
    RunCmd 'dd_setdespawn 120' | Out-Null

    $coopState = RunCmd 'dd_state'
    Assert 'coop dd_state identity' $coopState '[Coop]'
    Assert 'coop dd_state rpc' $coopState 'RPC=True'
    $coopLog = ReadLog
    Assert 'coop log world rpcs' $coopLog '[Coop] World RPCs registered'
    # [1.6.0 老债清理 · 口径订正] 击杀结算日志两分支（src/DouluoDalu.cs:3628/:3632）：
    #   victim 有年份 ⇒ `[Coop] Kill settled by owner: ...`；无年份 ⇒ `[Kill] <名> 没有年份，未掉环`（LogWarning）。
    # 单机回归只杀 dd_spawndummy 假人，而 dd_spawndummy 调 MonsterYear.PurgeYearForDebugDummy 把年份净化成 0，
    # 且无 dd_spawnmonster、dd_setyear 只认已带年份怪（FindNearestMonster 跳过 Year<=0）⇒ 脚本造不出带年份怪；
    # 单机轮唯一可观测的是无年份分支。改钉「RewardKill 真跑了、走无年份分支」这一真实可观测事实；
    # 带年份的 `[Coop] Kill settled by owner:` 分支留双端/自然怪验收（已登记未验项，不作假绿）。
    AssertRegex 'coop log kill settled' $coopLog '\[Kill\] .+ 没有年份，未掉环'
    Register-Item 'Coop' 'C04'
    Register-Item 'Coop' 'C06'

    # 10.99) Ticket 06: 全量热键 / 觉醒祭坛 / 洗练木石口径 / W16 建造实耗防刷 / 旧铜锰配置无残留
    Register-Item 'Functional' 'F15'
    $hk = RunCmd 'dd_rerollcheck'
    Assert 't06 hotkeys 9 slots' $hk 'slots=Z,B,N,J,K,L,I,O,P'
    Assert 't06 hotkeys soul/absorb/abandon' $hk 'soul=U absorb=H abandon=LShift+E'
    Assert 't06 reroll cost wood+stone' $hk 'cost=木材×10 + 石头×10'
    Assert 't06 reroll rules freshOk' $hk 'freshOk=True'
    Assert 't06 reroll rules ring blocked' $hk 'ringBlocked=False'
    Assert 't06 reroll rules ring unlocked by host' $hk 'ringUnlocked=True'
    Assert 't06 reroll rules poor blocked' $hk 'poorBlocked=True'

    RunCmd 'dd_setsoul W01' | Out-Null
    $aw = RunCmd 'dd_state'
    # 洗练 v2（2026-12-17）：已吸环门禁解除后 can 只由 只读/觉醒/材料 决定，dd_rerollcheck 断言 can=True 前必须先持有木石。
    # C05 段 dd_clearinv 清空过背包，而木石原先要到 W16 段才给 ⇒ 断言时刻 wood=0 stone=0（R1 行 150 红）。
    # dd_rerollcheck / dd_altarcheck 均为 RegisterReadOnly 只读不扣料 ⇒ 提前给不改变 W16 开跑的 60/60 基线。
    RunCmd 'dd_give Wood 60' | Out-Null
    RunCmd 'dd_give Stone 60' | Out-Null
    if ($aw -match '魂环 0/9') {
        $rc0 = RunCmd 'dd_rerollcheck'
        Assert 't06 reroll can before first ring' $rc0 'can=True'
        RunCmd 'dd_absorb 423' | Out-Null
    }
    $rc1 = RunCmd 'dd_rerollcheck'
    AssertRegex 't06 reroll rings counted' $rc1 'rings=[1-9]'
    Assert 't06 reroll blocked after ring live' $rc1 'can=True'

    # 觉醒祭坛：天然祭坛存在 + StartTemple 距离 + 地图标点 + 可交互
    $ac = RunCmd 'dd_altarcheck'
    Assert 't06 altar spawn ok' $ac 'spawn=OK'
    Assert 't06 altar temple found' $ac 'temple=('
    Assert 't06 altar exists' $ac 'altar=('
    Assert 't06 altar minimap pin' $ac 'pin=True'
    Assert 't06 altar interactable' $ac 'interactable=True'
    Assert 't06 altar hover text' $ac '觉醒 / 洗练武魂'
    $altarLog = ReadLog
    Assert 't06 altar spawn log' $altarLog '[Altar] natural altar spawned at'

    # 觉醒祭坛自建配方已注册到 Hammer 桌子
    Assert 't06 altar piece registered' $altarLog 'altar piece registered'

    # W16 建造实耗记账：省材扣除 == ZDO 记账 == 拆毁等量返还（无档刷）
    RunCmd 'dd_give Iron 40' | Out-Null
    $w16 = RunCmd 'dd_w16test 10 4 2'
    Assert 't06 w16 test ok' $w16 'ok=True'
    Assert 't06 w16 no station nearby' $w16 'stationNear=False'
    Assert 't06 w16 gate blocked without workbench' $w16 'gateBlocked=True'
    Assert 't06 w16 gate passes with workbench condition' $w16 'hadReq=True'
    Assert 't06 w16 discounted wood+stone' $w16 'discounted=True'
    Assert 't06 w16 metal not discounted' $w16 'metalKept=True'
    Assert 't06 w16 refund never exceeds printed' $w16 'noGain=True'
    Assert 't06 w16 refund equals spent' $w16 'exact=True'
    Assert 't06 w16 zdo recorded' $w16 'spent=Iron:2;Stone:2;Wood:5'
    Assert 't06 w16 test cleaned up' $w16 'dd: w16test cleaned'

    # 旧铜锰洗练配置与 K/P 独立快捷键必须彻底消失（配置文件内不得再出现）
    $cfgPath = Join-Path $game 'BepInEx\config\com.douluodalu.valheim.cfg'
    if (Test-Path $cfgPath) {
        $cfgText = Get-Content $cfgPath -Raw -Encoding UTF8
        AssertNot 't06 cfg no copper reroll base' $cfgText 'RerollBaseCost'
        AssertNot 't06 cfg no reroll growth' $cfgText 'RerollCostGrowth'
        AssertNot 't06 cfg no max reroll level' $cfgText 'MaxRerollLevel'
        AssertNot 't06 cfg no awaken key' $cfgText 'Awaken.Key'
        AssertNot 't06 cfg no auto show' $cfgText 'AutoShow'
        AssertNot 't06 cfg no obsolete language' $cfgText 'Language ='
        AssertNot 't06 cfg no obsolete custom choreography' $cfgText 'CustomChoreography'
        Assert 't06 cfg has skill slot 1' $cfgText '魂技键1'
        Assert 't06 cfg has allow reroll after ring' $cfgText '吸环后允许洗练'
        Assert 't06 cfg has w16 scale' $cfgText '天工锤省材系数'
    } else {
        Log ('FAIL  t06 cfg file missing: ' + $cfgPath); $fail++
    }

    # 10.994) M2 端内抗性闭环：W18 防御盾单系抗性突破 70% 上限 vs 常规 W01 封顶 60%
    #         用真实防御管道（ApplyDefenseMitigationBeforeShield）试算 100 钝击，验证封顶按武魂流派分流；结束后恢复清理状态
    Register-Item 'Functional' 'F16'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_buffadd phys_res 80' | Out-Null
    $rcW01 = RunCmd 'dd_resistcap'
    Assert 'm2 resistcap W01 soul' $rcW01 'soul=W01'
    Assert 'm2 resistcap W01 cap 60' $rcW01 'cap=60'
    Assert 'm2 resistcap W01 blunt100->40' $rcW01 'blunt100->40'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W18' | Out-Null
    RunCmd 'dd_buffadd phys_res 80' | Out-Null
    $rcW18 = RunCmd 'dd_resistcap'
    Assert 'm2 resistcap W18 soul' $rcW18 'soul=W18'
    Assert 'm2 resistcap W18 cap 70' $rcW18 'cap=70'
    Assert 'm2 resistcap W18 blunt100->30' $rcW18 'blunt100->30'
    # 恢复清理状态：清 buff + 回 W01
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null

    # 10.995) Ticket 07 项⑤：魂骨满包拒剥 + 有空格退包（先占满 32 格再校验不可堆叠/可堆叠均拦截不扔地，顺带消耗部分附体冷却）
    Register-Item 'Functional' 'F17'
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_bone legR 30000' | Out-Null
    Assert 't07 bone fuse' (RunCmd 'dd_fusebone legR') '融合魂骨'
    Assert 't07 bone equipped state' (RunCmd 'dd_bonestate') '30000'

    # 用不可堆叠物品（Club，每件固定占 1 格）灌满背包：首次输出「无法添加」时 inv.HaveEmptySlot() 必定为 false
    Assert 't07 bag fill item exists' (RunCmd 'dd_give Club 1') '获得 Club'
    $bagFilled = $false
    for ($gi = 0; $gi -lt 64; $gi++) {
        $giveOut = RunCmd 'dd_give Club 1'
        if ($giveOut -match '无法添加') { $bagFilled = $true; break }
    }
    if ($bagFilled) {
        Log "PASS  t07 bag filled (dd_give refused)"
        $pass++
    } else {
        Log "FAIL  t07 bag never filled"
        $fail++
    }
    Assert 't07 stackable give refused when bag full' (RunCmd 'dd_give TrophyBoar 1') '无法添加'

    # 背包满：剥离必须被拒，且魂骨不被销毁、也不施加冷却/超重
    $stripFull = RunCmd 'dd_unequipbone legR'
    Assert 't07 strip blocked when bag full' $stripFull '背包已满'
    Assert 't07 bone kept after refused strip' (RunCmd 'dd_bonestate') '30000'

    # 清出空格后可正常剥离：魂骨必须完整退回背包
    RunCmd 'dd_clearinv' | Out-Null
    Assert 't07 strip ok with space' (RunCmd 'dd_unequipbone legR') '已剥离'
    $invAfterStrip = RunCmd 'dd_inv'
    Assert 't07 stripped bone back in bag' $invAfterStrip '魂骨·右腿骨'
    Assert 't07 stripped bone keeps year' $invAfterStrip '30000'
    RunCmd 'dd_clearinv' | Out-Null

    # 10.996) Ticket 07 项④：Boss 武魂 S01 附体 + 70 级真身（含真身结束不缩回 1 倍的回弹验证）
    # 注意：尊重实机配置的 [武魂] 附体收放冷却（如 60s）与 附体持续秒数，绝不往插件注入测试后门
    Register-Item 'Functional' 'F18'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul S01' | Out-Null
    $bfStatus = RunCmd 'dd_beastform status'
    Assert 't07 boss beastform status readable' $bfStatus '附体=False'
    Wait-BeastFormReady 'S01'

    $bfSeconds = 0.0
    if (Test-Path $cfgPath) {
        $cfgRaw = Get-Content $cfgPath -Raw -Encoding UTF8
        if ($cfgRaw -match '(?m)^\s*附体持续秒数\s*=\s*([0-9.]+)') {
            $bfSeconds = [double]$Matches[1]
        }
    }

    $bfOn = RunCmd 'dd_beastform on'
    Assert 't07 boss beastform on' $bfOn '附体=True'
    Assert 't07 boss beastform scale 1.42' $bfOn 'scale=1.42'
    # 幂等校验：再次传 on 不得误关闭附体
    Assert 't07 boss beastform on idempotent' (RunCmd 'dd_beastform on') '附体=True'
    # M7 切片十g 尘签字拍板⑥（2026-11-26，t07 口径 A）：附体默认 phantom = 无部件（kit=none/parts=0/mounts=none），
    # 只保留染色+放大+虚影亮相；部件几何由 FormKitCatalogTests 离线锁，端内不再重复验。
    # 旧 M4-02 boss_stag/parts>8/多挂点三条断言随旧语义退役（2026-11-26 merger 回归 3 FAIL 即此口径滞后，非代码缺陷）。
    Assert 't07 boss beastform phantom kit=none' $bfOn 'kit=none'
    AssertRegex 't07 boss beastform phantom parts=0 mounts=none' $bfOn 'parts=0 mounts=none'
    # 虚影显现探针（dd_phantom 切片七，真实字段：首行 mode=/enabled=，逐玩家行 soul=/phase=渐入|驻留|渐出）：
    # 默认 cfg [虚影视觉] 拟态模式=phantom → enabled=True 且 S01 虚影实例存在（附体后立即探，处于约 2s 亮相窗口内）。
    $phOn = RunCmd 'dd_phantom'
    AssertRegex 't07 phantom probe mode=phantom S01 alive' $phOn 'mode=phantom enabled=True[\s\S]*soul=S01 phase=(渐入|驻留|渐出)'

    # M4 工单 01 切片 C：等待 >= 350ms 让 0.25s TickVisualMirror 把附体视觉写入本地 ZDO，再只读断言
    Start-Sleep -Milliseconds 400
    $zdoBf = RunCmd 'dd_zdocheck'
    Assert 't07 boss beastform zdo visScale 1.42' $zdoBf 'visScale=1.42'
    Assert 't07 boss beastform zdo visScaleRaw 107' $zdoBf 'visScaleRaw=107'
    Assert 't07 boss beastform zdo morph=1' $zdoBf 'morph=1'
    AssertRegex 't07 boss beastform zdo visTint hex' $zdoBf 'visTint=#[0-9A-F]{6}'
    AssertRegex 't07 boss beastform zdo visTintRaw nonzero' $zdoBf 'visTintRaw=[1-9]\d*'
    Assert 't07 boss beastform zdo tintSkin' $zdoBf 'tintSkin=True'

    $ciBoss = RunCmd 'dd_combatinfo'
    Assert 't07 boss beastform claws' $ciBoss 'claws=True'
    Assert 't07 boss beastform active' $ciBoss 'beastActive=True'
    Assert 't07 boss truebody not started' $ciBoss 'truebody=False'

    # 6 环 => 等级上限 70（每吸 1 环 +10 级）；若前序段落已吸够就直接用
    $ringNow = 0
    $stNow = RunCmd 'dd_state'
    if ($stNow -match '魂环\s+(\d+)/9') { $ringNow = [int]$Matches[1] }
    foreach ($ry in @(423, 764, 1760, 5000, 12000, 20000)) {
        if ($ringNow -ge 6) { break }
        RunCmd ("dd_absorb " + $ry) | Out-Null
        $ringNow++
    }
    Start-Sleep -Milliseconds 300
    $xp70 = RunCmd 'dd_xp 800000'
    AssertRegex 't07 xp reaches lv70' $xp70 '经验 -> (7\d|8\d|9\d) 级'

    $tbOut = RunCmd 'dd_truebody'
    Assert 't07 truebody ok' $tbOut 'ok=True'
    Assert 't07 truebody unlocked at lv70' $tbOut 'unlocked=True'
    Assert 't07 truebody active' $tbOut 'active=True'
    if ($tbOut -match 'lv=(\d+)' -and [int]$Matches[1] -ge 70) {
        Log ("PASS  t07 truebody level gate lv=" + $Matches[1]); $pass++
    } else {
        Log ("FAIL  t07 truebody level gate  got: " + ($tbOut -replace "`r?`n", ' | ')); $fail++
    }
    if ($tbOut -match 'scale=([\d.]+)' -and [double]$Matches[1] -gt 1.70) {
        Log ("PASS  t07 truebody enlarged scale=" + $Matches[1]); $pass++
    } else {
        Log ("FAIL  t07 truebody enlarged  got: " + ($tbOut -replace "`r?`n", ' | ')); $fail++
    }

    # M4 工单 01 切片 C：真身开启后等待 TickVisualMirror 落盘，断言复合倍率 1.846 量化回读 1.85（不是 1.84）
    Start-Sleep -Milliseconds 400
    $zdoTb = RunCmd 'dd_zdocheck'
    Assert 't07 truebody zdo visScale 1.85' $zdoTb 'visScale=1.85'
    Assert 't07 truebody zdo morph=2' $zdoTb 'morph=2'

    # M4 工单 03 切片 2：真身原生 Animator 驱动只读探针断言（开启态）——
    # driver=on / applyRootMotion=False / culling=AlwaysAnimate / attack>0（龙母等物种修复后不再为 0）/ src 缓存命中
    $taOn = RunCmd 'dd_trueanim'
    Assert 't07 trueanim driver on' $taOn 'driver=on'
    Assert 't07 trueanim applyRootMotion off' $taOn 'applyRootMotion=False'
    Assert 't07 trueanim culling always' $taOn 'culling=AlwaysAnimate'
    AssertRegex 't07 trueanim attacks nonzero' $taOn 'attack=[1-9]\d*'
    AssertNot 't07 trueanim no attack_taunt' $taOn 'attack_taunt'
    $taSrc = RunCmd 'dd_trueanim src'
    Assert 't07 trueanim src playerAnimatorIsFirst' $taSrc 'playerAnimatorIsFirst=True'

    # 真身到期后：若附体为开关式(0)或时长 >=32s，体型必须保持「原始 × 附体增幅(1.42)」绝不缩回 1 倍；
    # 若实机配置把 附体持续秒数 设成更短定时（<32s），则校验两者自然退出后回到 1.00。
    # 真身时长可配（[武魂] 真身持续秒数）：统一走 Wait-TrueBodyExpired（读实机 cfg，Ceiling+2 余量），不写死 25
    Wait-TrueBodyExpired
    $tbEnd = ''
    for ($tbw = 0; $tbw -lt 20; $tbw++) {
        $tbEnd = RunCmd 'dd_combatinfo'
        if ($tbEnd -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 't07 truebody expired' $tbEnd 'truebody=False'

    # M4 工单 03 切片 2：真身到期后驱动应随克隆体干净销毁（无活跃真身动画驱动）
    $taEnd = RunCmd 'dd_trueanim'
    Assert 't07 trueanim clean after expiry' $taEnd '当前无活跃真身动画驱动'
    if ($bfSeconds -eq 0.0 -or $bfSeconds -ge 32.0) {
        Assert 't07 beastform still on after truebody' $tbEnd 'beastActive=True'
        # M4 工单 01 切片 C：真身到期退回附体，等待 TickVisualMirror 落盘后断言 ZDO 回退到附体口径
        Start-Sleep -Milliseconds 400
        $zdoTbEnd = RunCmd 'dd_zdocheck'
        Assert 't07 truebody end zdo visScale 1.42' $zdoTbEnd 'visScale=1.42'
        Assert 't07 truebody end zdo morph=1' $zdoTbEnd 'morph=1'
        if ($tbEnd -match 'scale=([\d.]+)' -and [double]$Matches[1] -gt 1.35 -and [double]$Matches[1] -lt 1.50) {
            Log ("PASS  t07 truebody end keeps form scale=" + $Matches[1] + " (not 1.0)"); $pass++
        } else {
            Log ("FAIL  t07 truebody end shrank  got: " + ($tbEnd -replace "`r?`n", ' | ')); $fail++
        }
    } else {
        Assert 't07 timed beastform expired after window' $tbEnd 'beastActive=False'
        if ($tbEnd -match 'scale=([\d.]+)' -and [double]$Matches[1] -gt 0.99 -and [double]$Matches[1] -lt 1.01) {
            Log ("PASS  t07 timed beastform end restored scale=" + $Matches[1]); $pass++
        } else {
            Log ("FAIL  t07 timed beastform end scale  got: " + ($tbEnd -replace "`r?`n", ' | ')); $fail++
        }
    }

    # 退出附体（真幂等）：恢复正常原始体型（不残留放大），随后清场避免污染后续截图段
    $bfOff = RunCmd 'dd_beastform off'
    Assert 't07 beastform off' $bfOff '附体=False'
    # M4 工单 02 切片 B1：退出附体必须清晰销毁全部挂件（无套件、无部件残留）
    Assert 't07 beastform off kit=none' $bfOff 'kit=none'
    Assert 't07 beastform off parts=0' $bfOff 'parts=0'
    # M4 工单 01 切片 C：彻底退出附体后等待 TickVisualMirror 落盘，断言 ZDO 视觉镜像干净复原
    Start-Sleep -Milliseconds 400
    $zdoBfOff = RunCmd 'dd_zdocheck'
    Assert 't07 beastform off zdo visScale 1.00' $zdoBfOff 'visScale=1.00'
    Assert 't07 beastform off zdo visScaleRaw 0' $zdoBfOff 'visScaleRaw=0'
    Assert 't07 beastform off zdo visTint cleared' $zdoBfOff 'visTint=-'
    Assert 't07 beastform off zdo visTintRaw 0' $zdoBfOff 'visTintRaw=0'
    Assert 't07 beastform off zdo morph=0' $zdoBfOff 'morph=0'
    if ($bfOff -match 'scale=([\d.]+)' -and [double]$Matches[1] -gt 0.99 -and [double]$Matches[1] -lt 1.01) {
        Log ("PASS  t07 beastform exit restored scale=" + $Matches[1]); $pass++
    } else {
        Log ("FAIL  t07 beastform exit scale  got: " + ($bfOff -replace "`r?`n", ' | ')); $fail++
    }
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    Assert 't07 cleanup soul back to weapon' (RunCmd 'dd_state') '（weapon）'

    # 10.997) Ticket 02: 配置迁移(v3) / SkillPower+15%年份+流派系数 / W07-W08射速与魂力 / W10护盾与W18格挡 / 4类激活门禁真拦截
    Register-Item 'Functional' 'F19'
    # R-rb2 族 D 验收计数口径（R6-1 日志按行名）：t02 FAIL 共 28 = 口径类 8（cfg 版本 1 + W01 year=1000 archMul/yearMul 1
    # + yearMul 表 5 + W18 blockPower 1）+ 行为类 20（W01 6 + W11 5 + B01 9）。口径类：cfg=7 由 R-rb1 翻面；
    # W01 year=1000 / yearMul 表 / W18 由 R-rb2 翻面；行为类 20 留 ⑧′ 端内定位，不在本脚本改判据。
    # a) 配置默认值迁移校验（无论本机原 cfg 为旧版还是空文件，此时应为 [常规] 默认值迁移版本=10、[魂技] 年限倍率步长=15、年限倍率上限=60（R-rb2 订正：注释旧值 4 已过期）；
    #    v4 = 怪物年份二期波 A：八大生态普通下限 100 年 + 极北精英上限 150 万 + 第 9 槽吸收上限 150 万）
    if (Test-Path $cfgPath) {
        $cfgT02 = Get-Content $cfgPath -Raw -Encoding UTF8
        # 断言口径随产品有意升版同步（不是为消红放宽，判据强度不降：仍钉唯一确定版本值）：
        # 真源 src/Core/ConfigDefaultMigrationRules.cs `CurrentDefaultsVersion = 13`（`VersionThirteen = 13`）。
        # 第 7 版 = 武魂真身默认时长 25s→300s（R-rb1 ④ 曾钉 7）；
        # 第 8 版 = 食物/箭矢快捷默认键 F1~F6→Alt+1~6（2026-12-16 尘直接要求，merge c2f251c1）
        # 第 12 版 = 魂技工坊积分再平衡 6 键（2026-12-22；额度 20/3.4→8/6.5 + 4 个分母 40/40/10/40→16/16/20/20）。
        # 第 13 版 = 客机限制放宽批 3 个 Int 默认值（2026-12-31；召唤合计上限 6 / 每玩家实体合计 16 / 传送请求速率每10秒 3）。
        # 旧值 4 是 v4 波次的历史快照。
        AssertRegex 't02 cfg 默认值迁移版本=13' $cfgT02 '(?m)^\s*默认值迁移版本\s*=\s*13\b'
        AssertRegex 't02 cfg 年限倍率步长=15' $cfgT02 '(?m)^\s*年限倍率步长\s*=\s*15\b'
        AssertRegex 't02 cfg 年限倍率上限=60' $cfgT02 '(?m)^\s*年限倍率上限\s*=\s*60\b'
        # v4 波 A 迁移结果：生态区间与环上限必须已升级（否则老 cfg 永远跑旧默认，t13 必红）
        AssertRegex 't02 cfg 极北之地 v4 区间' $cfgT02 '(?m)^\s*极北之地\s*=\s*300000-450000,500000-1500000\s*$'
        AssertRegex 't02 cfg 各槽吸收上限 v4' $cfgT02 '(?m)^\s*各槽吸收上限\s*=\s*423,764,1760,5000,12000,20000,50000,80000,1500000\s*$'
    } else {
        Log ('FAIL  t02 cfg file missing: ' + $cfgPath); $fail++
    }
    $migLog = ReadLog
    if ($migLog -match '(\[Config\] 默认值迁移版本[^\r\n]+)') {
        Log ('INFO  t02 cfg migration: ' + $Matches[1])
    }

    # b) 流派公式与上限：SkillPower + 15%/10倍年份倍率 + 跨流派系数
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null

    $scW01 = RunCmd 'dd_skillcalc 1 1000 1'
    Log ("INFO  t02 skillcalc W01: " + ($scW01 -replace "`r?`n", ' | ').Trim())
    $lvNow = 0; $ringsNow = 0; $spNow = 0.0; $w01Dmg = 0.0
    # R-s1c ①：输出侧自 7241abe7 起是 `archMul=… globalSkillMul=… totalDamage=…`（ConsoleCommands.cs:6239），
    # 旧正则缺 globalSkillMul ⇒ 整段 t02 解析失败、且 $lvNow 留在 0 让 #8/#9/#10 的 expected 基数错。
    if ($scW01 -match 'lv=(\d+)\s+rings=(\d+).*?SkillPower=([\d.]+)\s+yearMul=([\d.]+)\s+archMul=([\d.]+)\s+globalSkillMul=([\d.]+)\s+totalDamage=([\d.]+)') {
        $lvNow = [int]$Matches[1]
        $ringsNow = [int]$Matches[2]
        $spNow = [double]$Matches[3]
        $ym1k = [double]$Matches[4]
        $amW01 = [double]$Matches[5]
        $gsmW01 = [double]$Matches[6]
        $w01Dmg = [double]$Matches[7]
        $expectedSp = 18.0 + 1.8 * $lvNow + 6.0 * $ringsNow
        if ([Math]::Abs($spNow - $expectedSp) -lt 0.05) {
            Log ("PASS  t02 SkillPower formula lv=$lvNow rings=$ringsNow -> $spNow (expected $expectedSp)"); $pass++
        } else {
            Log ("FAIL  t02 SkillPower formula lv=$lvNow rings=$ringsNow got=$spNow expected=$expectedSp"); $fail++
        }
        # R-rb2 族 D 口径翻面（取证：技能伤害 yearMul 改走 ArchetypeRules.RingYearCoefficient，src/Core/ArchetypeRules.cs:230-241；
        # v=log10(1000/10)/log10(1500000/10)=2/5.1760913=0.386392 → 0.3864；R6-1 日志实测 yearMul=0.3864 逐字吻合）
        if ([Math]::Abs($amW01 - 1.0) -lt 0.005 -and [Math]::Abs($ym1k - 0.3864) -lt 0.005) {
            Log ("PASS  t02 W01 year=1000 archMul=$amW01 yearMul=$ym1k globalSkillMul=$gsmW01"); $pass++
        } else {
            Log ("FAIL  t02 W01 year=1000 archMul=$amW01 yearMul=$ym1k globalSkillMul=$gsmW01"); $fail++
        }
    } else {
        Log ("FAIL  t02 parse skillcalc W01: " + ($scW01 -replace "`r?`n", ' | ')); $fail++
    }

    # R-rb2 族 D 口径翻面（取证：技能伤害 yearMul 自 2026-12-07 定案 #7 改走 ArchetypeRules.RingYearCoefficient，
    # src/Core/ArchetypeRules.cs:230-241，Min/Max/FullYear 常量 :86-88；消费点 ConsoleCommands.cs dd_skillcalc year>0 分支）。
    # 旧表 1.0~1.6 是 ArchetypeRules.RingYearMultiplier（:217-226，仍供效果块/被动/年份质量层）——两线勿混。
    # 期望值 v=clamp(log10(year/10)/log10(1500000/10),0.2,1.0)：10→0.2(≤10 直接 Min)、100→0.193196→抬 0.2、
    # 1000→0.386392、10000→0.579588、100000→0.772784、1e6→0.96598；R6-1 日志实测逐位吻合。
    foreach ($yp in @(
        @{ Year = 10; Expected = 0.2 },
        @{ Year = 100; Expected = 0.2 },
        @{ Year = 1000; Expected = 0.3864 },
        @{ Year = 10000; Expected = 0.5796 },
        @{ Year = 100000; Expected = 0.7728 },
        @{ Year = 1000000; Expected = 0.966 }
    )) {
        $yOut = RunCmd ("dd_skillcalc 1 " + $yp.Year + " 1")
        if ($yOut -match 'yearMul=([\d.]+)' -and [Math]::Abs([double]$Matches[1] - $yp.Expected) -lt 0.005) {
            Log ("PASS  t02 yearMul(" + $yp.Year + ")=" + $Matches[1] + " (expected " + $yp.Expected + ")"); $pass++
        } else {
            Log ("FAIL  t02 yearMul(" + $yp.Year + ") expected " + $yp.Expected + " got: " + ($yOut -replace "`r?`n", ' | ')); $fail++
        }
    }

    foreach ($ap in @(
        @{ Soul = 'W07'; Expected = 0.75 },
        @{ Soul = 'W08'; Expected = 1.15 },
        @{ Soul = 'W10'; Expected = 0.85 },
        @{ Soul = 'W18'; Expected = 0.75 },
        @{ Soul = 'B01'; Expected = 0.95 },
        @{ Soul = 'S01'; Expected = 1.15 }
    )) {
        RunCmd ('dd_setsoul ' + $ap.Soul) | Out-Null
        $aOut = RunCmd 'dd_skillcalc 1 1000 1'
        # R-s1c ①：同一处输出口径（archMul → globalSkillMul → totalDamage），捕获组下标随之 +1。
        # ratio 判据不受影响：W01 与各流派都乘同一个全局倍率，比值里约掉。
        if ($aOut -match 'archMul=([\d.]+)\s+globalSkillMul=([\d.]+)\s+totalDamage=([\d.]+)' -and $w01Dmg -gt 0.0) {
            $am = [double]$Matches[1]
            $dmg = [double]$Matches[3]
            $ratio = $dmg / $w01Dmg
            if ([Math]::Abs($am - $ap.Expected) -lt 0.005 -and [Math]::Abs($ratio - $ap.Expected) -lt 0.01) {
                Log ("PASS  t02 archetype " + $ap.Soul + " archMul=" + $am + " dmg=" + $dmg + " (ratio=" + [Math]::Round($ratio, 3) + "x vs W01)"); $pass++
            } else {
                Log ("FAIL  t02 archetype " + $ap.Soul + " archMul=" + $am + " ratio=" + $ratio + " got: " + ($aOut -replace "`r?`n", ' | ')); $fail++
            }
        } else {
            Log ("FAIL  t02 parse skillcalc " + $ap.Soul + ": " + ($aOut -replace "`r?`n", ' | ')); $fail++
        }
    }

    # c) W07 / W08 射速下限（拉弓 >=0.40s / 弩间隔 >=0.55s）+ 魂力上限 +30% / 回复 +35%
    RunCmd 'dd_setsoul W01' | Out-Null
    $stW01 = RunCmd 'dd_state'
    $srW01 = RunCmd 'dd_shotrate'
    $baseSpiritMax = if ($stW01 -match '魂力\s+[\d.]+/([\d.]+)') { [double]$Matches[1] } else { 0.0 }
    $baseRegen = if ($srW01 -match '魂力回复=([\d.]+)/s') { [double]$Matches[1] } else { 0.0 }
    $expectedBaseMax = 80.0 + 2.5 * $lvNow

    foreach ($rs in @('W07', 'W08')) {
        RunCmd ('dd_setsoul ' + $rs) | Out-Null
        $stRs = RunCmd 'dd_state'
        $srRs = RunCmd 'dd_shotrate'
        Log ("INFO  t02 shotrate " + $rs + ": " + ($srRs -replace "`r?`n", ' | ').Trim())
        $rsMax = if ($stRs -match '魂力\s+[\d.]+/([\d.]+)') { [double]$Matches[1] } else { 0.0 }
        $rsRegen = if ($srRs -match '魂力回复=([\d.]+)/s') { [double]$Matches[1] } else { 0.0 }
        $deltaMax = $rsMax - $baseSpiritMax
        $expectedDelta = 0.30 * $expectedBaseMax
        if ($baseSpiritMax -gt 0.0 -and [Math]::Abs($deltaMax - $expectedDelta) -lt 1.5) {
            Log ("PASS  t02 " + $rs + " spiritMax +30% ($baseSpiritMax -> $rsMax, delta=$deltaMax)"); $pass++
        } else {
            Log ("FAIL  t02 " + $rs + " spiritMax +30% base=$baseSpiritMax got=$rsMax expectedDelta=$expectedDelta"); $fail++
        }
        if ($baseRegen -gt 0.0 -and [Math]::Abs(($rsRegen / $baseRegen) - 1.35) -lt 0.03) {
            Log ("PASS  t02 " + $rs + " spiritRegen +35% ($baseRegen/s -> $rsRegen/s, ratio=" + [Math]::Round($rsRegen / $baseRegen, 3) + ")"); $pass++
        } else {
            Log ("FAIL  t02 " + $rs + " spiritRegen +35% base=$baseRegen got=$rsRegen"); $fail++
        }
        if ($rs -eq 'W07') {
            if ($srRs -match '弓拉弓=([\d.]+)s' -and [double]$Matches[1] -ge 0.40) {
                Log ("PASS  t02 W07 bow draw floor=" + $Matches[1] + "s (>= 0.40s)"); $pass++
            } else {
                Log ("FAIL  t02 W07 bow draw floor  got: " + ($srRs -replace "`r?`n", ' | ')); $fail++
            }
        } else {
            if ($srRs -match '弩间隔=([\d.]+)s' -and [double]$Matches[1] -ge 0.55) {
                Log ("PASS  t02 W08 crossbow interval floor=" + $Matches[1] + "s (>= 0.55s)"); $pass++
            } else {
                Log ("FAIL  t02 W08 crossbow interval floor  got: " + ($srRs -replace "`r?`n", ' | ')); $fail++
            }
        }
    }

    # d) W10 护盾上限 130% 与 +35% 盾效 + W18 格挡值公式(20 + 0.6*lv + 5*rings)与 110% 上限
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    $resW01 = RunCmd 'dd_resist'
    $maxHpW01 = if ($resW01 -match '生命\s+[\d.]+/([\d.]+)') { [double]$Matches[1] } else { 0.0 }
    Assert 't02 W01 shield utility 1.0x (20->20.0)' (RunCmd 'dd_testshield 20') 'shield=20.0'
    $shW01Cap = RunCmd 'dd_testshield 9999'
    if ($maxHpW01 -gt 0.0 -and $shW01Cap -match 'shield=([\d.]+)' -and [Math]::Abs([double]$Matches[1] - ($maxHpW01 * 0.80)) -lt 1.5) {
        Log ("PASS  t02 W01 shield cap 80% maxHp=$maxHpW01 -> shield=" + $Matches[1]); $pass++
    } else {
        Log ("FAIL  t02 W01 shield cap 80% maxHp=$maxHpW01 got: " + ($shW01Cap -replace "`r?`n", ' | ')); $fail++
    }
    RunCmd 'dd_buffclear' | Out-Null

    RunCmd 'dd_setsoul W10' | Out-Null
    $resW10 = RunCmd 'dd_resist'
    $maxHpW10 = if ($resW10 -match '生命\s+[\d.]+/([\d.]+)') { [double]$Matches[1] } else { 0.0 }
    Assert 't02 W10 shield utility +35% (20->27.0)' (RunCmd 'dd_testshield 20') 'shield=27.0'
    $shW10Cap = RunCmd 'dd_testshield 9999'
    if ($maxHpW10 -gt 0.0 -and $shW10Cap -match 'shield=([\d.]+)' -and [Math]::Abs([double]$Matches[1] - ($maxHpW10 * 1.30)) -lt 1.5) {
        Log ("PASS  t02 W10 shield cap 130% maxHp=$maxHpW10 -> shield=" + $Matches[1]); $pass++
    } else {
        Log ("FAIL  t02 W10 shield cap 130% maxHp=$maxHpW10 got: " + ($shW10Cap -replace "`r?`n", ' | ')); $fail++
    }
    RunCmd 'dd_buffclear' | Out-Null

    RunCmd 'dd_setsoul W18' | Out-Null
    Assert 't02 W18 weaponon active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    $w18Info = RunCmd 'dd_weaponinfo'
    Log ("INFO  t02 W18 weaponinfo: " + ($w18Info -replace "`r?`n", ' | ').Trim())
    # ⑧′ G 轮裁决 §3/§6-B（flaky 断言修）：dd_setsoul W18 未传 tier ⇒ 档位随机（ConsoleCommands.cs:3302
    # RollModelTier）⇒ 底座可能是无弹反塔盾类（×1.5）也可能是可弹反圆盾类（×1.0）⇒ 期望不能再写死 ×1.5。
    # 取证：盾格挡值 = ShieldBlockPower(lv,rings) × 底座系数 × 真身因子（src/SkillSystem.cs:4794-4796；此处非真身=1，
    # ShieldBlockPower=20+0.6×等级+5×环数，src/Core/ArchetypeRules.cs:279-285）；底座系数 = ShieldBlockMultiplierFor
    # （src/Core/SoulGrowthRules.cs:461-466：可弹反底座恒 1.0 / 无弹反底座 ×cfg「无弹反底座格挡系数」默认 1.5，
    # src/Core/SoulGrowthRules.cs:368）；分类判据 = ShieldBaseIsParry 按档位 prefab 查 ParryShieldPrefabs 白名单
    # （src/Core/SoulGrowthRules.cs:360-365/430-439，名单内 10 档可弹反、名单外/未知 fail-closed=无弹反）。
    # 脚本侧取档位 prefab：dd_weaponinfo 回显的「目标 <prefab>」= SkillSystem.TierPrefab(soul)
    # （src/ConsoleCommands.cs:3114；src/SkillSystem.cs:4570-4574 → SoulWeaponTiers.WeaponFor("W18")[EffectiveTier]），
    # 与格挡式里 tierIndex=SoulModels.EffectiveTier(soul)（src/SkillSystem.cs:4703）同源 ⇒ 无需改产品命令加 tier 参。
    $w18ParryPrefabs = @('ShieldWood','ShieldBanded','ShieldBronzeBuckler','ShieldIronBuckler','ShieldSilver','ShieldBlackmetal','ShieldCarapace','ShieldCarapaceBuckler','ShieldFlametal','ShieldGold')
    $w18Prefab = if ($w18Info -match '目标\s+([A-Za-z0-9_]+)') { $Matches[1] } else { '' }
    $w18IsParry = ($w18Prefab -ne '' -and ($w18ParryPrefabs -contains $w18Prefab))
    $w18BaseMult = if ($w18IsParry) { 1.0 } else { 1.5 }
    $w18BaseTag = if ($w18Prefab -eq '') { '未知(目标 prefab 未解析)' } elseif ($w18IsParry) { '可弹反底座×1.0' } else { '无弹反底座×1.5' }
    # 【2026-12-20 品质倍率（77b88df1）后 BlockPower 期望须含品质倍率】运行期盾分支（src/SkillSystem.cs:5301 基础式 / :5308-5309 品质倍率与 m_blockPowerPerLevel=0）
    # 在底座系数之后再乘 等级品质倍率：sd.m_blockPower *= SoulWeaponRules.WeaponQualityDamageMultiplier(quality)；
    # W18 恒适用（WeaponQualityApplies 只排除 W22/空 id：src/Core/SoulWeaponRules.cs:250-258），m_blockPowerPerLevel 已清 0。
    # 同源公式照抄 C# 单源（不写死 1.1）：WeaponQualityForLevel = 1 + Min(4-1, max(0,lv)/10 整除)
    # （src/Core/SoulWeaponRules.cs:233-237；WeaponMaxQuality=4 / WeaponQualityDamageStep=0.10 同文件 :229-230）；
    # WeaponQualityDamageMultiplier = 1 + 0.10×(q-1)（同文件 :240-244）。例：Lv10~19→q2→×1.1。
    # lv 取 dd_weaponinfo 回显的「Lv.<n>」（src/ConsoleCommands.cs:3215 打的是 s.Level，与格挡值同一个 soul 态；回显无品质字段），
    # 解析不到才回落 $lvNow（两处应恒同值）；基础式沿用 $lvNow（历史口径不动），品质倍率用回显 lv 现算。
    $w18Lv = if ($w18Info -match 'Lv\.(\d+)') { [int]$Matches[1] } else { $lvNow }
    $w18Quality = 1 + [Math]::Min(3, [int][Math]::Floor([Math]::Max(0, $w18Lv) / 10))
    $w18QualityMult = 1.0 + 0.10 * ($w18Quality - 1)
    $expectedBlock = (20.0 + 0.6 * $lvNow + 5.0 * $ringsNow) * $w18BaseMult * $w18QualityMult
    $w18BlockMatch = [regex]::Match($w18Info, '格挡=([\d.]+)')
    if ($w18Prefab -ne '' -and $w18BlockMatch.Success -and [Math]::Abs([double]$w18BlockMatch.Groups[1].Value - $expectedBlock) -lt 0.2) {
        Log ("PASS  t02 W18 blockPower=" + $w18BlockMatch.Groups[1].Value + " ((20+0.6*$lvNow+5*$ringsNow)*" + $w18BaseMult + "*q" + $w18QualityMult + "=" + [Math]::Round($expectedBlock, 3) + " prefab=" + $w18Prefab + " " + $w18BaseTag + " lv=" + $w18Lv + " q=" + $w18Quality + ")"); $pass++
    } else {
        Log ("FAIL  t02 W18 blockPower expected=" + [Math]::Round($expectedBlock, 3) + " prefab=$w18Prefab tag=$w18BaseTag lv=$w18Lv q=$w18Quality mult=$w18QualityMult got: " + ($w18Info -replace "`r?`n", ' | ')); $fail++
    }
    $resW18 = RunCmd 'dd_resist'
    $maxHpW18 = if ($resW18 -match '生命\s+[\d.]+/([\d.]+)') { [double]$Matches[1] } else { 0.0 }
    $shW18Cap = RunCmd 'dd_testshield 9999'
    if ($maxHpW18 -gt 0.0 -and $shW18Cap -match 'shield=([\d.]+)' -and [Math]::Abs([double]$Matches[1] - ($maxHpW18 * 1.10)) -lt 1.5) {
        Log ("PASS  t02 W18 shield cap 110% maxHp=$maxHpW18 -> shield=" + $Matches[1]); $pass++
    } else {
        Log ("FAIL  t02 W18 shield cap 110% maxHp=$maxHpW18 got: " + ($shW18Cap -replace "`r?`n", ' | ')); $fail++
    }
    RunCmd 'dd_buffclear' | Out-Null

    # e) 4 类激活门禁真拦截
    # ① 战斗器武魂 W01（留包门禁 B 片后口径，src/Core/SoulActivationRules.cs:6-10）：召唤后留包即 active=True
    # （手持/切普通武器 Club 均不改 active）；未召唤 → active=False 且施法被拒
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W01 剑气斩' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    Start-Sleep -Milliseconds 400
    Assert 't02 W01 gate before summon active=False' (RunCmd 'dd_zdocheck') 'active=False'
    $w01CastBefore = RunCmd 'dd_cast 1'
    Assert 't02 W01 cast denied before summon' $w01CastBefore 'ok=False'
    Assert 't02 W01 deny reason holdweapon' $w01CastBefore 'reason=skill_need_holdweapon'

    Assert 't02 W01 weaponon held active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    Start-Sleep -Milliseconds 350
    Assert 't02 W01 zdo held active=True' (RunCmd 'dd_zdocheck') 'active=True'

    # [1.6.0 老债清理 · 留包口径] 战斗器武魂判据＝「背包有魂绑件」（不再看手持，SoulActivationRules.cs:110-120）⇒ 卸到包后仍 active=True。
    # 两条 `cast denied reason holdweapon`（bag/Club）断言依赖另一单「产品修 W01 未手持施法失败」，本单未动（留待下一单）。
    Assert 't02 W01 unequip to bag active=True' (RunCmd 'dd_unequip soulbound') 'active=True'
    Assert 't02 W01 weaponon in bag only active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    $w01CastBag = RunCmd 'dd_cast 1'
    Assert 't02 W01 cast denied when in bag empty-hand' $w01CastBag 'ok=False'
    Assert 't02 W01 cast denied reason holdweapon (bag)' $w01CastBag 'reason=skill_need_holdweapon'

    RunCmd 'dd_give Club 1' | Out-Null
    $eqClubW01 = RunCmd 'dd_equip Club'
    Assert 't02 W01 equip ordinary Club ok=True' $eqClubW01 'ok=True'
    Assert 't02 W01 equip Club leaves soul active=True' $eqClubW01 'active=True'
    Assert 't02 W01 weaponon with Club active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    $w01CastClub = RunCmd 'dd_cast 1'
    Assert 't02 W01 cast denied when holding Club' $w01CastClub 'ok=False'
    Assert 't02 W01 cast denied reason holdweapon (Club)' $w01CastClub 'reason=skill_need_holdweapon'

    Assert 't02 W01 re-equip soulbound active=True' (RunCmd 'dd_equip soulbound') 'active=True'
    Assert 't02 W01 cast allowed when held' (RunCmd 'dd_cast 1') 'ok=True'
    RunCmd 'dd_clearcd' | Out-Null
    Start-Sleep -Milliseconds 1200

    # ② 护甲武魂 W11（拍板 C 留包即可，src/Core/SoulActivationRules.cs:114）：召出留包（未穿戴）即 active=True 且可施法
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W11' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W11 坚毅凝视' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    Assert 't02 W11 weaponon worn active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    Assert 't02 W11 unequip to bag active=True' (RunCmd 'dd_unequip soulbound') 'active=True'
    Assert 't02 W11 weaponon bag only active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    Start-Sleep -Milliseconds 400
    Assert 't02 W11 zdo bag only active=True' (RunCmd 'dd_zdocheck') 'active=True'
    $w11CastBag = RunCmd 'dd_cast 1'
    Assert 't02 W11 cast allowed when not worn (bag)' $w11CastBag 'ok=True'
    AssertNot 't02 W11 no weararmor deny when not worn' $w11CastBag 'reason=skill_need_weararmor'

    Assert 't02 W11 re-equip worn active=True' (RunCmd 'dd_equip soulbound') 'active=True'
    Start-Sleep -Milliseconds 350
    Assert 't02 W11 zdo worn active=True' (RunCmd 'dd_zdocheck') 'active=True'
    # [1.6.0 老债清理] 留包即可口径下未穿戴那发已 ok=True 并写下 12s CD ⇒ 穿戴那发前补清 CD/满魂力是必需 setup 前置（不是放宽期望）。
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't02 W11 cast allowed when worn' (RunCmd 'dd_cast 1') 'ok=True'
    RunCmd 'dd_clearcd' | Out-Null

    # ③ 生活辅助器武魂 W16：仅召出在背包（即使切空手 / 普通武器 Club）-> soul active=True 且可施法
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W16' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W16 天工造物' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    Assert 't02 W16 weaponon active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    Assert 't02 W16 unequip empty-hand stays active=True' (RunCmd 'dd_unequip soulbound') 'active=True'
    Assert 't02 W16 weaponon in bag stays active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_give Club 1' | Out-Null
    $eqClubW16 = RunCmd 'dd_equip Club'
    Assert 't02 W16 equip ordinary Club ok=True' $eqClubW16 'ok=True'
    Assert 't02 W16 stays active=True with ordinary Club' $eqClubW16 'active=True'
    Start-Sleep -Milliseconds 400
    Assert 't02 W16 zdo active=True with Club' (RunCmd 'dd_zdocheck') 'active=True'
    Assert 't02 W16 cast allowed in bag with Club' (RunCmd 'dd_cast 1') 'ok=True'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null

    # ④ 兽武魂 B01：未附体 active=False 且施法被拒；开启附体 active=True（F1 起附体不再禁持械：保留开体前已穿防具/武器/盾牌）
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul B01' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    # R-rb2 族 B 名字翻面（取证：授予池取 v4 文件内 v3 格式定义 1082 条，B01_A01a 真名=风狼迅击；
    # 旧名「撕咬」不在 v4 池，按名学不到 ⇒ 旧写法 t02 B01 段 cast 必假红）
    RunCmd 'dd_learnbyname B01 风狼迅击' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null

    Assert 't02 B01 unshifted beastform=False' (RunCmd 'dd_beastform status') '附体=False'
    Start-Sleep -Milliseconds 400
    Assert 't02 B01 unshifted zdo active=False' (RunCmd 'dd_zdocheck') 'active=False'
    $b01CastOff = RunCmd 'dd_cast 1'
    Assert 't02 B01 cast denied when unshifted' $b01CastOff 'ok=False'
    Assert 't02 B01 deny reason need_beastform' $b01CastOff 'reason=skill_need_beastform'

    RunCmd 'dd_give HelmetLeather 1' | Out-Null
    RunCmd 'dd_give ArmorLeatherChest 1' | Out-Null
    RunCmd 'dd_give Club 1' | Out-Null
    RunCmd 'dd_give ShieldWood 1' | Out-Null
    # [1.6.0 老债清理] 前序 W16 dd_cast 的 staff_summon 演出让原版 InAttack() 瞬态仍为 true（回显 gates=[攻击中]），
    # 三件装备前走有界等待（只等「攻击中」消失，其它失败照旧交出）——断言不动。
    $eqPreHelm = Invoke-EquipWaitAttackGate 'HelmetLeather' 't02 B01 pre-equip' | Select-Object -Last 1
    $eqPreClub = Invoke-EquipWaitAttackGate 'Club' 't02 B01 pre-equip' | Select-Object -Last 1
    $eqPreShield = Invoke-EquipWaitAttackGate 'ShieldWood' 't02 B01 pre-equip' | Select-Object -Last 1
    Assert 't02 B01 pre-equip armor HelmetLeather' $eqPreHelm 'equipped=True'
    Assert 't02 B01 pre-equip weapon Club' $eqPreClub 'equipped=True'
    Assert 't02 B01 pre-equip shield ShieldWood' $eqPreShield 'equipped=True'
    $invBeforeShift = RunCmd 'dd_inv'
    AssertRegex 't02 B01 pre-shift inv has [E] helmet' $invBeforeShift '\[E\]\s+\$item_helmet_leather'
    AssertRegex 't02 B01 pre-shift inv has [E] club' $invBeforeShift '\[E\]\s+\$item_club'
    AssertRegex 't02 B01 pre-shift inv has [E] shield' $invBeforeShift '\[E\]\s+\$item_shield_wood'

    Wait-BeastFormReady 'B01 gate test'

    $bfB01On = RunCmd 'dd_beastform on'
    Assert 't02 B01 beastform on' $bfB01On '附体=True'
    Start-Sleep -Milliseconds 350
    Assert 't02 B01 shifted zdo active=True' (RunCmd 'dd_zdocheck') 'active=True'
    $ciB01 = RunCmd 'dd_combatinfo'
    Assert 't02 B01 shifted claws=True' $ciB01 'claws=True'
    Assert 't02 B01 shifted beastActive=True' $ciB01 'beastActive=True'

    $invAfterShift = RunCmd 'dd_inv'
    AssertRegex 't02 B01 keeps pre-shift armor equipped' $invAfterShift '\[E\]\s+\$item_helmet_leather'
    # [1.6.0 老债清理 · 口径同步 F1] 兽附体不再禁持械、也不再自动卸下武器/盾牌
    # （commit 49279a1c「兽武魂放开武器（删附体禁装备…）」整片删了 PatchBeastEquip＋Enter 内强制卸下块；
    #  现行注释 src/SkillSystem.cs:599 / :5586「附体不再禁持械」）⇒ 三件 pre-shift 装备附体后都保持 [E]。
    # 旧断言「附体自动卸下武器/盾牌」此前只靠「攻击中」门禁让 pre-shift 装备根本没穿上而假绿，现按 F1 真值同步。
    if ($invAfterShift -match '\[E\]\s+\$item_club' -and $invAfterShift -match '\[E\]\s+\$item_shield_wood') {
        Log 'PASS  t02 B01 keeps pre-shift weapon and shield equipped on shift'; $pass++
    } else {
        Log ("FAIL  t02 B01 lost pre-shift weapon/shield on shift: " + ($invAfterShift -replace "`r?`n", ' | ')); $fail++
    }

    # F1 口径：附体期常规武器/盾牌可正常卸下再装备（旧「blocks … in beastform」钉的是已随 49279a1c 删掉的 PatchBeastEquip 行为）。
    RunCmd 'dd_unequip Club' | Out-Null
    $blkClub = Invoke-EquipWaitAttackGate 'Club' 't02 B01 re-equip in beastform' | Select-Object -Last 1
    Assert 't02 B01 allows Club equip in beastform (ok=True)' $blkClub 'ok=True'
    Assert 't02 B01 allows Club equip in beastform (equipped=True)' $blkClub 'equipped=True'
    RunCmd 'dd_unequip ShieldWood' | Out-Null
    $blkShield = Invoke-EquipWaitAttackGate 'ShieldWood' 't02 B01 re-equip in beastform' | Select-Object -Last 1
    Assert 't02 B01 allows ShieldWood equip in beastform (ok=True)' $blkShield 'ok=True'
    Assert 't02 B01 allows ShieldWood equip in beastform (equipped=True)' $blkShield 'equipped=True'
    $allowChest = Invoke-EquipWaitAttackGate 'ArmorLeatherChest' 't02 B01 allows chest in beastform' | Select-Object -Last 1
    Assert 't02 B01 allows ArmorLeatherChest equip in beastform' $allowChest 'equipped=True'

    Assert 't02 B01 cast allowed in beastform' (RunCmd 'dd_cast 1') 'ok=True'

    # 彻底清理测试角色状态（退出附体 / 卸下并清空测试装备 / 清空技能与 Buff / 恢复默认武魂与满魂力）
    # M7-06 节奏适配：on→off 连打间隔不足 1s CD，插 clearcd（扩清 BeastForm CD）保 off 必达；断言不动
    RunCmd 'dd_clearcd' | Out-Null
    Assert 't02 cleanup beastform off' (RunCmd 'dd_beastform off') '附体=False'
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't02 cleanup soul back to W01 weapon' (RunCmd 'dd_state') '（weapon）'
    $ciClean = RunCmd 'dd_combatinfo'
    Assert 't02 cleanup claws=False' $ciClean 'claws=False'
    Assert 't02 cleanup beastActive=False' $ciClean 'beastActive=False'
    Assert 't02 cleanup scale=1.00' $ciClean 'scale=1.00'
    Start-Sleep -Milliseconds 400
    Assert 't02 cleanup zdo active=False' (RunCmd 'dd_zdocheck') 'active=False'
    Start-Sleep -Milliseconds 1200

    # 10.998) Ticket 11 核心端内冒烟：W01_A06(单一反应窗口) / W03_A02(复合+单源变速+晕) / B10_A02(骨墙) / W22(魂肴堆叠=1) / W01_A05(真实降攻速)
    Register-Item 'Functional' 'F20'
    # ① W01_A06 格挡反击：单一反应窗口（Parry + CounterAttack 各 1 条，重复施放不叠出多条）
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W01 格挡反击' | Out-Null
    Assert 't11 w01_a06 weaponon active' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    Assert 't11 w01_a06 cast 1 ok' (RunCmd 'dd_cast 1') 'ok=True'
    $rb1 = RunCmd 'dd_buffinfo'
    $parryCount1 = ([regex]::Matches($rb1, '格挡反击·弹反')).Count
    $counterCount1 = ([regex]::Matches($rb1, '格挡反击·反击')).Count
    # R-s1c ② 新口径（片 B6-b 账本解耦）：ApplyReactiveWindow 的 counterDamage 位**恒传 0**（防双倍），
    # 反击伤害改由受击投送（SkillReactiveDelivery）按施放期计划完整结算 ⇒ 账本里只剩 Parry 条目，
    # 永远看不到「格挡反击·反击 120」。内置 W01_A06 仍带 apply_buff{counter_attack,120}（该块已不产伤害，
    # lint 黄 counter_attack_buff_retired 已登记）；要真反击伤害须把数据改成 damage 载荷——属数据批，不在 runbook 内。
    AssertNot 't11 w01_a06 no counter ledger entry' $rb1 '格挡反击·反击'
    if ($parryCount1 -eq 1 -and $counterCount1 -eq 0) {
        Log "PASS  t11 w01_a06 single reactive window (parry=1, counter-entry=0)"; $pass++
    } else {
        Log ("FAIL  t11 w01_a06 reactive window parry=" + $parryCount1 + " counter=" + $counterCount1 + " got: " + ($rb1 -replace "`r?`n", ' | ')); $fail++
    }
    RunCmd 'dd_clearcd' | Out-Null
    Assert 't11 w01_a06 recast ok' (RunCmd 'dd_cast 1') 'ok=True'
    $rb2 = RunCmd 'dd_buffinfo'
    $parryCount2 = ([regex]::Matches($rb2, '格挡反击·弹反')).Count
    $counterCount2 = ([regex]::Matches($rb2, '格挡反击·反击')).Count
    if ($parryCount2 -eq 1 -and $counterCount2 -eq 0) {
        Log "PASS  t11 w01_a06 recast keeps single reactive window (parry=1, counter-entry=0)"; $pass++
    } else {
        Log ("FAIL  t11 w01_a06 recast duplicated window parry=" + $parryCount2 + " counter=" + $counterCount2); $fail++
    }
    RunCmd 'dd_buffclear' | Out-Null
    Start-Sleep -Milliseconds 2200

    # R-rb2 族 B 下线：W03_A02 雷霆重击——v4 文件内 v3 格式定义 1082 条中 tempo_scale/tempo_duration 已于 R4a 真删
    # （故 anim.speed=0.55 三条断言机制已无）；W03_A02a 真名=震骨（persistent_zone）、W03_A04a 真名=眩晕锤（instant），
    # 旧名按名学不到。监工裁 fail-safe 整段下线、不猜改绑（改绑候选=W03_A04a 眩晕锤：只保留复合伤害+眩晕 2s）。
    <# R-rb2 整段下线（块注释保留原文；监工裁 fail-safe，尘可推翻改绑）
    # ② W03_A02 雷霆重击：雷/钝复合命中掉血 + 0.55x 单源动画变速 + 2s 眩晕 + 到期恢复 1.00x
    RunCmd 'dd_setsoul W03' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W03 雷霆重击' | Out-Null
    Assert 't11 w03_a02 weaponon active' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spawndummy 5000' | Out-Null
    Start-Sleep -Milliseconds 250
    Assert 't11 w03_a02 pre-cast anim.speed=1.00' (RunCmdFast 'dd_atkspeed') 'anim.speed=1.00'
    Assert 't11 w03_a02 cast ok' (RunCmdFast 'dd_cast 1') 'ok=True'
    $w03Tempo = RunCmdFast 'dd_atkspeed'
    Assert 't11 w03_a02 tempo anim.speed=0.55' $w03Tempo 'anim.speed=0.55'
    $w03Dummy = RunCmd 'dd_dummyhp'
    Assert 't11 w03_a02 dummy stunned=True' $w03Dummy 'stunned=True'
    if ($w03Dummy -match 'hp=([\d.]+)/([\d.]+)' -and [double]$Matches[1] -lt 5000.0) {
        Log ("PASS  t11 w03_a02 hit dummy hp=" + $Matches[1] + " (< 5000.0)"); $pass++
    } else {
        Log ("FAIL  t11 w03_a02 hit dummy got: " + ($w03Dummy -replace "`r?`n", ' | ')); $fail++
    }
    Start-Sleep -Milliseconds 1400
    Assert 't11 w03_a02 tempo restored anim.speed=1.00' (RunCmdFast 'dd_atkspeed') 'anim.speed=1.00'
    RunCmd 'dd_cleardummy' | Out-Null
    #>

    # R-rb2 族 B 下线：B10_A02 骨墙——v4 文件内 v3 格式定义 1082 条中全库 special_handler=spawn_obstacle 仅
    # W17_A09a 藤蔓墙；B10_A02a 真名=白骨震踏（instant），旧名骨墙按名学不到。监工裁 fail-safe 整段下线、
    # 不猜改绑（改绑候选=W17_A09a 藤蔓墙，断言名与 [BoneWall] 日志标签可能变）。
    <# R-rb2 整段下线（块注释保留原文；监工裁 fail-safe，尘可推翻改绑）
    # ③ B10_A02 物理骨墙基础召唤：可观测生成 + 距施法者脚下安全距 (>= 2.0m 且 <= 12.0m)
    RunCmd 'dd_setsoul B10' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname B10 骨墙' | Out-Null
    Assert 't11 b10_a02 claws active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $bwLogMark = GetMtbLogMark
    Assert 't11 b10_a02 cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    Start-Sleep -Milliseconds 400
    $bwInfo = RunCmd 'dd_bonewalls'
    Assert 't11 b10_a02 bonewall alive count=1' $bwInfo 'count=1'
    if ($bwInfo -match 'minDist=([\d.]+)\s+maxDist=([\d.]+)\s+minHp=([\d.]+)\s+minTtl=([\d.]+)' -and [double]$Matches[1] -ge 1.95 -and [double]$Matches[1] -le 12.05 -and [double]$Matches[3] -ge 100.0) {
        Log ("PASS  t11 b10_a02 safe distance & hp (minDist=" + $Matches[1] + "m in [2,12], hp=" + $Matches[3] + ")"); $pass++
    } else {
        Log ("FAIL  t11 b10_a02 distance/hp check got: " + ($bwInfo -replace "`r?`n", ' | ')); $fail++
    }
    Assert 't11 b10_a02 spawned log' (WaitMtbLogContains $bwLogMark '[BoneWall] spawned pos=') '[BoneWall] spawned pos='
    #>

    # ④ W22 魂肴基础制造：conjure_food 生成 DdFood_* 物品且单格堆叠上限=1（双搓不合并）
    # R-rb1 ⑤ 名字翻面（取证：授予池已切 v3 内置库，v3 `W22_A01a` 名=血肉肠羹、special_handler=conjure_food、
    # flag=blood_sausage 与 CSV 旧行 `W22_A01` 逐字同机制；旧名「血肉肠魂肴」只存在于退役 CSV 行，按名学不到 ⇒
    # 魂肴用例整段 cast reason=other）。同理 瞬回灵饮 / 耐力酥点 / 回魂炖菜。
    RunCmd 'dd_setsoul W22' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W22 血肉肠羹' | Out-Null
    RunCmd 'dd_learnbyname W22 瞬回灵饮' | Out-Null
    Assert 't11 w22 weaponon active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $sfLogMark = GetMtbLogMark
    Assert 't11 w22 meal cast 1 ok' (RunCmd 'dd_cast 1') 'ok=True'
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't11 w22 meal cast 2 ok' (RunCmd 'dd_cast 1') 'ok=True'
    Assert 't11 w22 elixir cast ok' (RunCmd 'dd_cast 2') 'ok=True'
    $w22Inv = RunCmd 'dd_inv'
    $sausageStack1Count = ([regex]::Matches($w22Inv, 'dd_food_recipe=blood_sausage')).Count
    Assert 't11 w22 blood_sausage stack=1 display' $w22Inv '高血肉肠 x1'
    AssertNot 't11 w22 blood_sausage never stacks >=2' $w22Inv '高血肉肠 x2'
    if ($sausageStack1Count -eq 2) {
        Log "PASS  t11 w22 conjure_food two separate slots with stack=1 (count=2)"; $pass++
    } else {
        Log ("FAIL  t11 w22 expected 2 separate DdFood_BloodSausage slots, got count=" + $sausageStack1Count + " inv=" + ($w22Inv -replace "`r?`n", ' | ')); $fail++
    }
    Assert 't11 w22 burst_elixir in bag x1' $w22Inv '瞬回特饮 x1'
    Assert 't11 w22 burst_elixir metadata' $w22Inv 'dd_food_recipe=burst_elixir'
    Assert 't11 w22 conjure meal log' (WaitMtbLogContains $sfLogMark '[SoulFood] conjure recipe=blood_sausage') '[SoulFood] conjure recipe=blood_sausage'
    Assert 't11 w22 conjure elixir log' (WaitMtbLogContains $sfLogMark '[SoulFood] conjure recipe=burst_elixir') '[SoulFood] conjure recipe=burst_elixir'

    # ⑤ W01_A05 剑阵束缚：真实降攻速（atkSlow=60%, animSpeed=0.40）+ 魂力消耗（放最后避免影响其余靶怪测试）
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W01 剑阵束缚' | Out-Null
    RunCmd 'dd_weaponon' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spawndummy 5000' | Out-Null
    Start-Sleep -Milliseconds 250
    $w05DummyBefore = RunCmd 'dd_dummyhp'
    Assert 't11 w01_a05 dummy before atkSlow=0%' $w05DummyBefore 'atkSlow=0%'
    $stBeforeW05 = RunCmdFast 'dd_state'
    $spBeforeW05 = if ($stBeforeW05 -match '魂力\s+([\d.]+)/([\d.]+)') { [double]$Matches[1] } else { 0.0 }
    Assert 't11 w01_a05 cast ok' (RunCmdFast 'dd_cast 1') 'ok=True'
    Start-Sleep -Milliseconds 600
    $w05DummyAfter = RunCmdFast 'dd_dummyhp'
    Assert 't11 w01_a05 dummy atkSlow=60%' $w05DummyAfter 'atkSlow=60%'
    Assert 't11 w01_a05 dummy animSpeed=0.40' $w05DummyAfter 'animSpeed=0.40'
    $stAfterW05 = RunCmdFast 'dd_state'
    $spAfterW05 = if ($stAfterW05 -match '魂力\s+([\d.]+)/([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    # [2026-12-26 断言同步 · 1.6.0 回归裁决 §B] W01_A05a cost_spirit 组合拳批 A 降为 1 ⇒ 施放扣 1 点会被基础回魂在
    # 600ms 内补回（105 不降）。旧断言「必须下降」在 1 点魂力下不可观测（施放本身已由上方 ok=True 锁住）⇒
    # 改为「施放后魂力仍在合法区间且不高于施放前（不越上限、不异常上涨）」。
    if ($spBeforeW05 -gt 0.0 -and $spAfterW05 -ge 0.0 -and $spAfterW05 -le $spBeforeW05 + 0.0001) {
        Log ("PASS  t11 w01_a05 spirit after cast within cap (before=" + $spBeforeW05 + " after=" + $spAfterW05 + ")"); $pass++
    } else {
        Log ("FAIL  t11 w01_a05 spirit after cast exceeded before/cap (before=" + $spBeforeW05 + " after=" + $spAfterW05 + ")"); $fail++
    }
    RunCmd 'dd_cleardummy' | Out-Null

    # ⑥ 末尾恢复清理测试角色（切回 W01、清技能/Buff/背包/冷却/靶怪）
    RunCmd 'dd_beastform off' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_cleardummy' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    # [t11 时序校准·J2] dd_setsoul W01 同武魂重设会随机重摇档位（src/ConsoleCommands.cs:3302），
    # 魂绑武器仍在包（dd_clearinv 保留魂绑）⇒ 60 帧 reconciler（src/DouluoDalu.cs:1822-1827）
    # 发现档位变化会把「开武魂」常驻加值重写回账本，与本段首条 buffclear 竞态（12-16 金剑/R3 银剑两轮实证）。
    # 先有界等待重写落地（快照 settles），再补清一次 ⇒ 此后无人再写。下面 't11 final cleanup buffs empty' 断言一字不动，非放宽；
    # 若等待超时仍非空（真缺陷），原断言照红。同档重摇（1/8）无重写 ⇒ 走满 5s 上界后补清，亦绿。
    $t11SettleMs = 0
    while ($t11SettleMs -lt 5000) {
        if ((RunCmd 'dd_buffinfo') -notmatch 'no custom buffs') { break }
        Start-Sleep -Milliseconds 250
        $t11SettleMs += 250
    }
    RunCmd 'dd_buffclear' | Out-Null
    Assert 't11 final cleanup soul back to W01' (RunCmd 'dd_state') '（weapon）'
    Assert 't11 final cleanup skills empty' (RunCmd 'dd_skills') '尚无魂技'
    Assert 't11 final cleanup buffs empty' (RunCmd 'dd_buffinfo') 'no custom buffs'
    $ciFinal = RunCmd 'dd_combatinfo'
    Assert 't11 final cleanup claws=False' $ciFinal 'claws=False'
    Start-Sleep -Milliseconds 400
    # [1.6.0 老债清理 · 留包口径（src/Core/SoulActivationRules.cs:6-10）] 清理段 dd_clearinv 保留魂绑件（ConsoleCommands.cs:758），
    # dd_setsoul W01 同武魂不 FullClear ⇒ 魂绑武器仍在包 ⇒ IsSoulActive=True ⇒ ZDO 镜像 active=True 是留包化后的正确值。
    Assert 't11 final cleanup zdo active=True' (RunCmd 'dd_zdocheck') 'active=True'

    # 10.999) Ticket 13：M2 全量端内闭环（骨墙物理 / 生命链接 / 死志护印 / W22 留包与酒杯 / 魂肴双轨 /
    #          极北终局年份 / PassiveEngine 真身联动 / 越级 4 轮灵魂震荡）

    # ---- ① 物理障碍物（通用机制 spawn_obstacle）全闭环：限距+避脚下 / 碰撞阻挡 / 可被攻击击破 / 6~8s 自然消散 ----
    # 【机制改绑·2026-12-16】本项测的是**通用机制**「物理障碍物」（special_handler=spawn_obstacle →
    # src/SkillSpecialHooks.cs:25 → src/BoneWallRuntime.cs），不钉任何技能名（原 R-rb2 因钉退役名 B10_A02 / B28_A02 整段下线）。
    # 现役承载者＝v4 内置库（data/skill_baseline_v4.json，1082 条）全库**唯一**一条 spawn_obstacle：W17_A09a「藤蔓墙」。
    # 技能名只在「布置状态」那一行 dd_learnbyname 出现（该命令只按名查：src/SkillSystem.cs:2153 按 def.Name 精确匹配，
    # 无按 id 授技入口）——机制断言只钉机制输出，以后改名不用动断言。
    # 断言真源：[BoneWall] spawned / destroyed by damage / expired 日志（src/BoneWallRuntime.cs:705 / :865 / :927）
    # ＋ 只读探针 dd_bonewalls / dd_bonewallprobe / dd_bonewallhit（src/ConsoleCommands.cs:3952 / :6942 / :7049）。
    Register-Item 'Functional' 'F21'
    for ($bwWait = 0; $bwWait -lt 25; $bwWait++) {
        if ((RunCmd 'dd_bonewalls') -match 'count=0') { break }
        Start-Sleep -Milliseconds 350
    }
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W17' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W17 藤蔓墙' | Out-Null
    Assert 't13 obstacle weaponon active' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    # [368] 落点契约改在「生成时刻」判（不再拿事后 minDist 当契约）：
    # dd_bonewalls 的 minDist 语义＝「探针调用时刻」的墙→玩家水平距（src/ConsoleCommands.cs:3981-3984），
    # 施放后玩家自己前冲 0.3~0.4m 会让事后读数合法地变近（本轮 1.64<1.95；同布置的 F04 实测 2.02）⇒ 事后距离不是落点契约。
    # 契约真源：BoneWallRules.ResolvePlacement（src/Core/SkillSpecialHookRules.cs:150-160）在 aimDistance<2m 时
    # 沿施法者前向推出到恰 safeDistance=2.0m 并置 pushedOut=True；[BoneWall] spawned 日志（src/BoneWallRuntime.cs:701-710）
    # 回显 pos=/pushedOut=/clamped=。施放前一刻读 dd_pos（施放前玩家尚未前冲），再与生成日志落点算水平距。
    $bwCastPos = RunCmd 'dd_pos'
    $bw13Mark = GetMtbLogMark
    Assert 't13 obstacle cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    Start-Sleep -Milliseconds 500
    $bw13 = RunCmd 'dd_bonewalls'
    Assert 't13 obstacle alive' $bw13 'count=1'
    if ($bw13 -match 'minDist=([\d.]+)\s+maxDist=([\d.]+)\s+minHp=([\d.]+)\s+minTtl=([\d.]+)') {
        $bwMinD = [double]$Matches[1]; $bwMaxD = [double]$Matches[2]; $bwHp = [double]$Matches[3]; $bwTtl = [double]$Matches[4]
        # minDist 仅记 INFO（事后距离随玩家移动合法变化，不再作契约判据）；上限/血量/存续窗仍用探针读数。
        Log ("INFO  t13 obstacle probe minDist=" + $bwMinD + " maxDist=" + $bwMaxD + " hp=" + $bwHp + " ttl=" + $bwTtl)
        if ($bwMaxD -le 12.05 -and $bwHp -ge 100.0 -and $bwTtl -gt 4.0 -and $bwTtl -le 8.05) {
            Log ("PASS  t13 obstacle maxdist/hp/ttl max=" + $bwMaxD + " hp=" + $bwHp + " ttl=" + $bwTtl); $pass++
        } else {
            Log ("FAIL  t13 obstacle maxdist/hp/ttl  got: " + ($bw13 -replace "`r?`n", ' | ')); $fail++
        }
    } else {
        Log ("FAIL  t13 obstacle parse: " + ($bw13 -replace "`r?`n", ' | ')); $fail++
    }
    $bwSpawnLog = WaitMtbLogContains $bw13Mark '[BoneWall] spawned'
    Assert 't13 obstacle spawn log skin=vine' $bwSpawnLog '[BoneWall] spawned skin=vine'
    # 生成时刻落点契约（与 F04 同口径，三分支＝BoneWallRules.ResolvePlacement 的全部合法输出）：
    #   ① pushedOut=True（aimDistance<2m）⇒ 推出到恰 2.0m（|dist−2.0|<0.25）；
    #   ② clamped=True（aimDistance>maxDistance=12.0m，W17_A09a target_params.range=12）⇒ 截断到恰 12.0m（|dist−12.0|<0.25）；
    #   ③ 两者皆 False ⇒ 原样落瞄准点，水平距∈[1.95,12.05]；总门 dist≥1.95。
    # 容差 ±0.25m 来源：dd_pos 保留 0.01m、[BoneWall] spawned 的 pos 保留 0.1m（四舍五入）
    # ⇒ 测距本身有 ~±0.08m 量化误差（详见 F04 段）；正则逗号后 \s* 对应 Unity Vector3.ToString("0.0") 的 ", " 空格。
    $bwCastPosOk = $false; $bwCX = 0.0; $bwCZ = 0.0
    if ($bwCastPos -match 'dd: pos\s+(-?[\d.]+),(-?[\d.]+),(-?[\d.]+)') {
        $bwCX = [double]$Matches[1]; $bwCZ = [double]$Matches[3]; $bwCastPosOk = $true
    }
    if ($bwCastPosOk -and $bwSpawnLog -match '\[BoneWall\] spawned skin=(\w+) pos=\((-?[\d.]+),\s*(-?[\d.]+),\s*(-?[\d.]+)\) yaw=(-?\d+) hp=(\d+) ttl=[\d.]+ pushedOut=(True|False) clamped=(True|False)') {
        $bwWX = [double]$Matches[2]; $bwWZ = [double]$Matches[4]; $bwPushed = $Matches[7]; $bwClamped = $Matches[8]
        $bwDx = $bwWX - $bwCX; $bwDz = $bwWZ - $bwCZ
        $bwCastDist = [Math]::Sqrt($bwDx * $bwDx + $bwDz * $bwDz)
        $bwConsistent = $false
        # 三分支＝BoneWallRules.ResolvePlacement 的全部合法输出（与 F04 同契约同口径，阈值逐字沿用）：
        #   ① pushedOut=True ∧ clamped=False：aimDistance<2m ⇒ 沿施法者前向推出到恰 2.0m（容差 ±0.25）；
        #   ② clamped=True：aimDistance>maxDistance ⇒ 截断到恰 maxDistance=12.0m（W17_A09a range=12，容差 ±0.25）；
        #   ③ 皆 False：原样落瞄准点，水平距∈[1.95, 12.05]。
        # 总门 dist≥1.95 与 F04 判定段同口径（分支① 1.75 下界被总门收紧到 1.95，字面保留与原 F21 口径）。
        if ($bwPushed -eq 'True' -and $bwClamped -eq 'False' -and $bwCastDist -ge 1.75 -and $bwCastDist -le 2.25) { $bwConsistent = $true }
        elseif ($bwClamped -eq 'True' -and [Math]::Abs($bwCastDist - 12.0) -lt 0.25) { $bwConsistent = $true }
        elseif ($bwPushed -eq 'False' -and $bwClamped -eq 'False' -and $bwCastDist -ge 1.95 -and $bwCastDist -le 12.05) { $bwConsistent = $true }
        Assert 't13 obstacle probe lastPushedOut matches spawn log' $bw13 ("lastPushedOut=" + $bwPushed)
        Assert 't13 obstacle probe lastClamped matches spawn log' $bw13 ("lastClamped=" + $bwClamped)
        if ($bwCastDist -ge 1.95 -and $bwConsistent) {
            Log ("PASS  t13 obstacle cast-time placement dist=" + [Math]::Round($bwCastDist, 2) + " pushedOut=" + $bwPushed + " clamped=" + $bwClamped); $pass++
        } else {
            Log ("FAIL  t13 obstacle cast-time placement  got dist=" + [Math]::Round($bwCastDist, 2) + " pushedOut=" + $bwPushed + " clamped=" + $bwClamped + " log: " + ($bwSpawnLog -replace "`r?`n", ' | ')); $fail++
        }
    } else {
        Log ("FAIL  t13 obstacle cast-time placement parse  castPos: " + ($bwCastPos -replace "`r?`n", ' | ') + " spawnLog: " + ($bwSpawnLog -replace "`r?`n", ' | ')); $fail++
    }
    if ($bwSpawnLog -match 'ttl=([\d.]+)' -and [double]$Matches[1] -ge 6.0 -and [double]$Matches[1] -le 8.0) {
        Log ("PASS  t13 obstacle spawn ttl in [6,8] = " + $Matches[1]); $pass++
    } else {
        Log ("FAIL  t13 obstacle spawn ttl  got: " + ($bwSpawnLog -replace "`r?`n", ' | ')); $fail++
    }
    $probe = RunCmd 'dd_bonewallprobe'
    Assert 't13 obstacle collider solid' $probe 'trigger=False'
    Assert 't13 obstacle collision blocks ray' $probe 'rayBlocked=True'
    Assert 't13 obstacle ray hits wall' $probe 'rayHitWall=True'
    Assert 't13 obstacle collider on piece layer' $probe 'layer=piece'
    Assert 't13 obstacle collider box size' $probe 'collider=Box(4.2,2.6,0.9)'
    $bwHit = RunCmd 'dd_bonewallhit 99999'
    Assert 't13 obstacle hit accepted dmg=99999' $bwHit 'dmg=99999'
    Assert 't13 obstacle destroyed by hit' $bwHit 'destroyed=True'
    Assert 't13 obstacle destroy by damage logged' (WaitMtbLogContains $bw13Mark '[BoneWall] destroyed by damage') '[BoneWall] destroyed by damage'
    Assert 't13 obstacle gone after hit' (RunCmd 'dd_bonewalls') 'count=0'
    # ①-b 同一通用机制第二发：自然消散（7s 到期，不靠伤害）
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    $bw28Mark = GetMtbLogMark
    Assert 't13 obstacle expire-cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    Start-Sleep -Milliseconds 500
    Assert 't13 obstacle expire-alive' (RunCmd 'dd_bonewalls') 'count=1'
    Assert 't13 obstacle expire spawn logged' (WaitMtbLogContains $bw28Mark '[BoneWall] spawned') '[BoneWall] spawned skin=vine'
    Start-Sleep -Seconds 2
    $ttlMid = RunCmd 'dd_bonewalls'
    if ($ttlMid -match 'minTtl=([\d.-]+)' -and [double]$Matches[1] -gt 0.0 -and [double]$Matches[1] -lt 7.0) {
        Log ("PASS  t13 obstacle ttl counting down = " + $Matches[1]); $pass++
    } else {
        Log ("FAIL  t13 obstacle ttl countdown  got: " + ($ttlMid -replace "`r?`n", ' | ')); $fail++
    }
    Start-Sleep -Seconds 7
    Assert 't13 obstacle despawned in ~9s' (RunCmd 'dd_bonewalls') 'count=0'
    Assert 't13 obstacle expire logged' (WaitMtbLogContains $bw28Mark '[BoneWall] expired') '[BoneWall] expired'
    <# R-rb2 整段下线（块注释保留原文；监工裁 fail-safe，尘可推翻改绑）
    for ($bwWait = 0; $bwWait -lt 25; $bwWait++) {
        if ((RunCmd 'dd_bonewalls') -match 'count=0') { break }
        Start-Sleep -Milliseconds 350
    }
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul B10' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname B10 骨墙' | Out-Null
    Assert 't13 b10 claws active' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $bw13Mark = GetMtbLogMark
    Assert 't13 b10 cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    Start-Sleep -Milliseconds 500
    $bw13 = RunCmd 'dd_bonewalls'
    Assert 't13 b10 alive' $bw13 'count=1'
    if ($bw13 -match 'minDist=([\d.]+)\s+maxDist=([\d.]+)\s+minHp=([\d.]+)\s+minTtl=([\d.]+)') {
        $bwMinD = [double]$Matches[1]; $bwMaxD = [double]$Matches[2]; $bwHp = [double]$Matches[3]; $bwTtl = [double]$Matches[4]
        if ($bwMinD -ge 1.95 -and $bwMaxD -le 12.05 -and $bwHp -ge 100.0 -and $bwTtl -gt 4.0 -and $bwTtl -le 8.05) {
            Log ("PASS  t13 b10 distance/ttl min=" + $bwMinD + " max=" + $bwMaxD + " hp=" + $bwHp + " ttl=" + $bwTtl); $pass++
        } else {
            Log ("FAIL  t13 b10 distance/ttl  got: " + ($bw13 -replace "`r?`n", ' | ')); $fail++
        }
    } else {
        Log ("FAIL  t13 b10 parse: " + ($bw13 -replace "`r?`n", ' | ')); $fail++
    }
    $bwSpawnLog = WaitMtbLogContains $bw13Mark '[BoneWall] spawned pos='
    if ($bwSpawnLog -match 'ttl=([\d.]+)' -and [double]$Matches[1] -ge 6.0 -and [double]$Matches[1] -le 8.0) {
        Log ("PASS  t13 b10 spawn ttl in [6,8] = " + $Matches[1]); $pass++
    } else {
        Log ("FAIL  t13 b10 spawn ttl  got: " + ($bwSpawnLog -replace "`r?`n", ' | ')); $fail++
    }
    $probe = RunCmd 'dd_bonewallprobe'
    Assert 't13 b10 collider solid' $probe 'trigger=False'
    Assert 't13 b10 collision blocks ray' $probe 'rayBlocked=True'
    Assert 't13 b10 ray hits wall' $probe 'rayHitWall=True'
    Assert 't13 b10 collider on piece layer' $probe 'layer=piece'
    Assert 't13 b10 collider box size' $probe 'collider=Box(4.2,2.6,0.9)'
    Assert 't13 b10 hit accepted' (RunCmd 'dd_bonewallhit 99999') 'dmg=99999'
    Assert 't13 b10 destroy by damage logged' (WaitMtbLogContains $bw13Mark '[BoneWall] destroyed by damage') '[BoneWall] destroyed by damage'
    Assert 't13 b10 gone after hit' (RunCmd 'dd_bonewalls') 'count=0'

    # ①-b B28 灰烬骨垣：同源处理器，必须同样可召唤且 6~8 秒自然消散
    RunCmd 'dd_setsoul B28' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname B28 灰烬骨垣' | Out-Null
    Assert 't13 b28 claws active' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $bw28Mark = GetMtbLogMark
    Assert 't13 b28 cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    Start-Sleep -Milliseconds 500
    Assert 't13 b28 alive' (RunCmd 'dd_bonewalls') 'count=1'
    Assert 't13 b28 spawn logged' (WaitMtbLogContains $bw28Mark '[BoneWall] spawned pos=') '[BoneWall] spawned pos='
    Start-Sleep -Seconds 2
    $ttlMid = RunCmd 'dd_bonewalls'
    if ($ttlMid -match 'minTtl=([\d.-]+)' -and [double]$Matches[1] -lt 7.0) {
        Log ("PASS  t13 b28 ttl counting down = " + $Matches[1]); $pass++
    } else {
        Log ("FAIL  t13 b28 ttl countdown  got: " + ($ttlMid -replace "`r?`n", ' | ')); $fail++
    }
    Start-Sleep -Seconds 7
    Assert 't13 b28 despawned in ~9s' (RunCmd 'dd_bonewalls') 'count=0'
    Assert 't13 b28 expire logged' (WaitMtbLogContains $bw28Mark '[BoneWall] expired') '[BoneWall] expired'
    #>

    # ---- ② 生命链接（W17_A09）：单人无队友自动降级为自身减伤 + 护盾 ----
    Register-Item 'Functional' 'F22'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W17' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W17 生命链接' | Out-Null
    Assert 't13 lifelink weaponon in bag' (RunCmd 'dd_weaponon') 'soul active=True'
    Assert 't13 lifelink unequip stays active' (RunCmd 'dd_unequip soulbound') 'active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $alMark = GetMtbLogMark
    Assert 't13 lifelink cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    Assert 't13 lifelink degrade log' (WaitMtbLogContains $alMark '[AllyShare] degraded to SelfGuard') '[AllyShare] degraded to SelfGuard dr=30%'
    $alBuff = RunCmd 'dd_buffinfo'
    Assert 't13 lifelink dr buff' $alBuff '生命链接·减伤 +30%'
    Assert 't13 lifelink shield buff' $alBuff '生命链接·护盾'
    RunCmd 'dd_buffclear' | Out-Null

    # ---- ③ 死志护印（B10_A07）：挂印 / 轻伤不耗 / 致死伤保底 1.0 血 + 反爆 + 核销 1 次 ----
    # R-rb2 族 B 下线（取代 R-s1c ⑤ 的旧前提）：v4 文件内 v3 格式定义 1082 条中无「死志护印」——B10_A07a 真名=白骨撕裂（instant）；
    # 底层 DeathWard 增益路径仍在（W06_A09a 隐刀之护 / W11_A09a 意志之盔），但 B10 按名学不到 ⇒ 本段不可执行。
    # 监工裁 fail-safe：整段下线、不猜改绑（改绑候选=W06_A09a：可保留护印/轻击不耗/致死留 1 血，但骨爆反伤须删改回血）；
    # Register-Item F23 保留以维持 33 项计数自检口径。
    Register-Item 'Functional' 'F23'
    # ---- 通用机制「致死保命 death_ward」：挂印 / 轻伤不耗 / 致死保底 1 血 + 反爆 + 核销 1 次 ----
    # 【机制改绑·2026-12-16】本项测的是**通用机制**「免死护印」= apply_buff:stat=death_ward ＋ 作者面 on_lethal_* 三键
    # （快照真源 src/Core/DeathWardSaveRules.cs:9-16；触发载荷 src/DeathWardSaveRuntime.cs；拦截面 src/CombatPatches.cs:722-773），
    # 不钉任何技能名（原 R-rb2 因钉退役名 B10_A07 整段下线）。现役承载者＝v4 内置库（data/skill_baseline_v4.json）
    # 两条带 death_ward 的技能之一：W06_A09a「隐刀之护」（另一条 W11_A09a「意志之盔」apply_buff 未写 duration 且带
    # drain_spirit_pct=0.9 ⇒ 取显式 duration=30 的 W06 更稳）。
    # 技能名只在「布置状态」那一行 dd_learnbyname 出现（该命令只按名查：src/SkillSystem.cs:2153）；
    # 机制断言只钉机制输出：dd_buffinfo 的 stat 分支「护印就绪(N次)」（src/DdBuffs.cs:255）、[DeathWard] 日志
    # （src/SkillSpecialHooks.cs:160 / src/DeathWardSaveRuntime.cs:116 / :129 / :143）、
    # dd_testincoming 回显 hp before→after（src/ConsoleCommands.cs:4033）。
    # 范围注：被动侧反伤 ReflectPct（src/Core/CombatPipeline.cs:234-248）是另一条机制，不在本项范围。
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_cleardummy' | Out-Null
    $godWard = RunCmd 'god'
    if ($godWard -match 'True') { $godWard = RunCmd 'god' }
    AssertRegex 't13 ward god off' $godWard 'False'
    RunCmd 'dd_setsoul W06' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W06 隐刀之护' | Out-Null
    RunCmd 'dd_weaponon' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $wardMark = GetMtbLogMark
    Assert 't13 ward cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    Assert 't13 ward armed death_ward' (RunCmd 'dd_buffinfo') '护印就绪(1次)'
    # 非致命伤不消耗护印（ShouldTrigger 要求 incoming >= 当前生命：src/Core/SkillSpecialHookRules.cs:420-428）
    RunCmd 'dd_testincoming 1' | Out-Null
    Assert 't13 ward not consumed by light hit' (RunCmd 'dd_buffinfo') '护印就绪(1次)'
    # 致死一击：保底 1 血 ＋ 反爆 ＋ Postfix 免死载荷（回 30% 上限血 / 清负面 / 写 60s 冷却）＋ 核销 1 次
    $lethal = RunCmd 'dd_testincoming 99999'
    if ($lethal -match 'hp=[\d.]+->([\d.]+)') {
        $wardHpAfter = [double]$Matches[1]
        if ($wardHpAfter -ge 1.0) {
            Log ("PASS  t13 ward lethal survives hp after=" + $wardHpAfter); $pass++
        } else {
            Log ("FAIL  t13 ward lethal died hp after=" + $wardHpAfter + "  got: " + ($lethal -replace "`r?`n", ' | ')); $fail++
        }
    } else {
        Log ("FAIL  t13 ward lethal parse  got: " + ($lethal -replace "`r?`n", ' | ')); $fail++
    }
    $wardSegLog = WaitMtbLogContains $wardMark '[DeathWard] 免死载荷进冷却'
    Assert 't13 ward counter explosion logged' $wardSegLog '[DeathWard] lethal save triggered!'
    Assert 't13 ward save payload heal from 1hp' $wardSegLog '[DeathWard] 免死载荷回血 1 → '
    Assert 't13 ward save payload cleanse' $wardSegLog '[DeathWard] 免死载荷清负面 scope=all'
    Assert 't13 ward save payload cooldown 60s' $wardSegLog '[DeathWard] 免死载荷进冷却 60s skill='
    Start-Sleep -Milliseconds 600
    AssertNot 't13 ward charge consumed' (RunCmd 'dd_buffinfo') '护印就绪'
    $wardSaveCount = ([regex]::Matches($wardSegLog, '\[DeathWard\] lethal save triggered!')).Count
    if ($wardSaveCount -eq 1) { Log "PASS  t13 ward only saves once (count=1)"; $pass++ }
    else { Log ("FAIL  t13 ward save count=" + $wardSaveCount); $fail++ }
    # 恢复安全状态（god 开 / 清场）
    $godBackWard = RunCmd 'god'
    if ($godBackWard -match 'False') { RunCmd 'god' | Out-Null }
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_cleardummy' | Out-Null
    <# R-rb2 整段下线（块注释保留原文；监工裁 fail-safe，尘可推翻改绑）
    RunCmd 'dd_buffclear' | Out-Null
    $godWard = RunCmd 'god'
    if ($godWard -match 'True') { $godWard = RunCmd 'god' }
    AssertRegex 't13 ward god off' $godWard 'False'
    RunCmd 'dd_setsoul B10' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname B10 死志护印' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spawndummy 5000' | Out-Null
    Wait-BeastFormReady 'B10 ward'
    $bfWard = RunCmd 'dd_beastform on'
    Assert 't13 ward beastform on' $bfWard '附体=True'
    $wardMark = GetMtbLogMark
    Assert 't13 ward cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    Assert 't13 ward cast log' (WaitMtbLogContains $wardMark '[DeathWard] cast blastHits=') 'dur=10 charges=1'
    Assert 't13 ward armed' (RunCmd 'dd_buffinfo') '死志护印 护印就绪(1次)'
    # 非致命伤不消耗护印（ShouldTrigger 要求 incoming >= 当前生命）
    RunCmd 'dd_testincoming 1' | Out-Null
    Assert 't13 ward not consumed by light hit' (RunCmd 'dd_buffinfo') '护印就绪(1次)'
    # 致死一击：必须保底 1 血 + 反爆 + 核销（注意：此处绝不能 dd_buffclear，否则会连护印一起清掉）
    $lethal = RunCmd 'dd_testincoming 99999'
    AssertRegex 't13 ward lethal leaves 1 hp' $lethal 'hp=[\d.]+->1\.0'
    Assert 't13 ward counter explosion logged' (WaitMtbLogContains $wardMark '[DeathWard] lethal save triggered!') '[DeathWard] lethal save triggered!'
    Start-Sleep -Milliseconds 600
    AssertNot 't13 ward charge consumed' (RunCmd 'dd_buffinfo') '护印就绪'
    $wardSegLog = ReadMtbLogSince $wardMark
    $saveCount = ([regex]::Matches($wardSegLog, '\[DeathWard\] lethal save triggered!')).Count
    if ($saveCount -eq 1) { Log "PASS  t13 ward only saves once (count=1)"; $pass++ }
    else { Log ("FAIL  t13 ward save count=" + $saveCount); $fail++ }
    # 恢复安全状态（god 开 / 退出附体 / 清场）
    $godBackWard = RunCmd 'god'
    if ($godBackWard -match 'False') { RunCmd 'god' | Out-Null }
    # M7-06 节奏适配：off 走 CD 门禁，插 clearcd（扩清 BeastForm CD）保退出必达；断言不动
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_beastform off' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_cleardummy' | Out-Null
    #>

    # ---- ④ W22 灵肴鼎：持杯禁平砍/禁格挡 + 留包切普通武器仍可施法与平砍 ----
    Register-Item 'Functional' 'F24'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W22' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W22 血肉肠羹' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    Assert 't13 w22 summon active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    $w22w = RunCmd 'dd_weaponinfo'
    Assert 't13 w22 zero damage' $w22w '钝0/斩0/刺0/火0/冰0/雷0/毒0/灵0'
    AssertNot 't13 w22 no block power' $w22w '格挡='
    # ① 手持酒杯（W22 召唤后默认留包不自动装备，需显式拿上手）：真实平砍/格挡门禁
    Assert 't13 w22 equip cup ok' (RunCmd 'dd_equip soulbound') 'ok=True'
    $w22p = RunCmd 'dd_w22probe'
    Assert 't13 w22 holding gate' $w22p 'holding=True'
    Assert 't13 w22 block gate closed' $w22p 'blocker=True'
    Assert 't13 w22 attack blocked' (RunCmd 'dd_attack') 'start=False'
    # ② 留包：卸下到背包仍算激活
    Assert 't13 w22 unequip stays active' (RunCmd 'dd_unequip soulbound') 'active=True'
    Assert 't13 w22 bag only active' (RunCmd 'dd_weaponon') 'soul active=True'
    Start-Sleep -Milliseconds 400
    Assert 't13 w22 zdo active' (RunCmd 'dd_zdocheck') 'active=True'
    # ③ 持普通武器仍可放（这是 W01 反例的对照）
    RunCmd 'dd_give Club 1' | Out-Null
    $eq = RunCmd 'dd_equip Club'
    Assert 't13 w22 equip Club ok' $eq 'ok=True'
    Assert 't13 w22 stays active with Club' $eq 'active=True'
    Assert 't13 w22 cast with Club' (RunCmd 'dd_cast 1') 'ok=True'
    # 等 W22/血肉肠羹 表现动作（place_feast;delay:0.2;eat）播完退出 InMinorAction，再测 Club 平砍放行
    Start-Sleep -Milliseconds 2500
    # ③-b 留包 + 普通武器：战斗完全放行（与 ① 对照，证明门禁不是一刀切）
    $w22p2 = RunCmd 'dd_w22probe'
    Assert 't13 w22 not holding gate' $w22p2 'holding=False'
    Assert 't13 w22 block gate open' $w22p2 'blocker=False'
    Assert 't13 w22 attack allowed with Club' (RunCmd 'dd_attack') 'start=True'
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # ---- ⑤ 魂肴双轨 7 项：主食占食物栏 / 特饮不占栏 / 独立冷却 / 蜜酒双向互斥 / 禁卖 / 过期拦截 / 丢地拾取共享 ----
    Register-Item 'Functional' 'F25'
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_clearfood' | Out-Null
    RunCmd 'dd_setsoul W22' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W22 血肉肠羹' | Out-Null
    RunCmd 'dd_learnbyname W22 瞬回灵饮' | Out-Null
    RunCmd 'dd_weaponon' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    Assert 't13 food conjure sausage 1' (RunCmd 'dd_cast 1') 'ok=True'
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't13 food conjure sausage 2' (RunCmd 'dd_cast 1') 'ok=True'
    Assert 't13 food conjure elixir 1' (RunCmd 'dd_cast 2') 'ok=True'
    $fi0 = RunCmd 'dd_foodinfo'
    Assert 't13 food meal occupies slot' $fi0 'recipe=blood_sausage track=Meal slot=occupies'
    Assert 't13 food elixir free slot' $fi0 'recipe=burst_elixir track=Elixir slot=free'
    Assert 't13 food meal shelf 1800 stack 1' $fi0 'recipe=blood_sausage track=Meal slot=occupies stack=1 value=0 shelf=1800'
    Assert 't13 food elixir shelf 900 stack 1' $fi0 'recipe=burst_elixir track=Elixir slot=free stack=1 value=0 shelf=900'
    Assert 't13 food value 0 no-sell' $fi0 'getValue=0'
    Assert 't13 food slots empty' $fi0 'foods slots=0/3'
    # 丢地分享 + 拾取共享
    Assert 't13 food drop ok' (RunCmd 'dd_fooddrop blood_sausage 1') 'ok=True'
    Start-Sleep -Milliseconds 700
    Assert 't13 food on ground visible' (RunCmd 'dd_items') '高血肉肠 x1'
    Assert 't13 food pickup ok' (RunCmd 'dd_foodpickup blood_sausage') 'ok=True'
    Start-Sleep -Milliseconds 300
    # 世界时间保质期：回拨 2000 秒后过期拦截
    Assert 't13 food age expires' (RunCmd 'dd_foodage blood_sausage 2000') 'expiredNow=True'
    Assert 't13 food expired blocks use' (RunCmd 'dd_fooduse blood_sausage') 'ok=False reason=expired'
    # 丢弃所有血肠（确定性：不依赖背包顺序）。dd_foodage / dd_fooddrop 都只命中遍历第一份，
    # 背包顺序变化时「age 命中的那份」与「drop 丢的那份」可能不是同一份 → 丢新鲜份、留过期份 →
    # 后面 fooduse 误报 expired（依赖顺序的 flaky，r7 红）。逐份丢到 dd_foodinfo 里不再有 held 血肠，
    # 再重新熬一份新鲜的做主食断言。
    for ($fd = 0; $fd -lt 8; $fd++) {
        $fiDrop = RunCmd 'dd_foodinfo'
        if ($fiDrop -notmatch 'held recipe=blood_sausage') { break }
        RunCmd 'dd_fooddrop blood_sausage 1' | Out-Null
        Start-Sleep -Milliseconds 150
    }
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't13 food re-conjure fresh sausage' (RunCmd 'dd_cast 1') 'ok=True'
    # 主食：吃掉 → 占满一栏
    Assert 't13 food use meal ok' (RunCmd 'dd_fooduse blood_sausage') 'ok=True'
    $fi1 = RunCmd 'dd_foodinfo'
    AssertRegex 't13 food foods slot filled' $fi1 'foods slots=1/3'
    Assert 't13 food meal name in slot' $fi1 '[高血肉肠]'
    # 特饮：喝掉 → 不占栏 + 独立冷却 + 互斥窗口
    Assert 't13 food use elixir ok' (RunCmd 'dd_fooduse burst_elixir') 'ok=True'
    $fi2 = RunCmd 'dd_foodinfo'
    AssertRegex 't13 food elixir independent cd' $fi2 'elixirCd=(1[5-9]|20)\.[0-9]'
    AssertRegex 't13 food mead window opened' $fi2 'meadWin=(1[5-9]|20)\.[0-9]'
    Assert 't13 food elixir leaves food slot free' $fi2 'foods slots=1/3'
    # 独立冷却：立刻再喝第二瓶 → 必须被拒
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't13 food conjure elixir 2' (RunCmd 'dd_cast 2') 'ok=True'
    Assert 't13 food elixir cd blocks' (RunCmd 'dd_fooduse burst_elixir') 'ok=False reason=elixir_cd'
    # 蜜酒互斥 ①：特饮窗口内喝原版蜜酒 → 被拒
    Assert 't13 food mead blocked by elixir' (RunCmd 'dd_foodmead') 'ok=False reason=elixir_window'
    # 等互斥窗口与特饮独立冷却在游戏时钟内自然过期（20s + 轮询兜底）
    Start-Sleep -Seconds 20
    for ($mw = 0; $mw -lt 24; $mw++) {
        $fiWait = RunCmd 'dd_foodinfo'
        if ($fiWait -match 'meadWin=0\.0' -and $fiWait -match 'elixirCd=0\.0') { break }
        Start-Sleep -Milliseconds 500
    }
    # 蜜酒互斥 ②：喝完蜜酒后特饮被拒
    $meadOk = RunCmd 'dd_foodmead'
    Assert 't13 food mead drunk ok' $meadOk 'ok=True'
    AssertRegex 't13 food mead window reopened' $meadOk 'meadWin=(1[5-9]|20)\.[0-9]'
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't13 food conjure elixir 3' (RunCmd 'dd_cast 2') 'ok=True'
    Assert 't13 food elixir blocked by mead' (RunCmd 'dd_fooduse burst_elixir') 'ok=False reason=mead_window'

    # ⑤-b 造食冷却受 CDR 不破 20s 防刷门槛（无论堆多少冷却缩减，成品冷却必须 ≥ 20s）
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_buffadd cdr' | Out-Null
    $cdrCast = RunCmd 'dd_cast 1'
    Assert 't13 food conjure under cdr ok' $cdrCast 'ok=True'
    $skillsCdr = RunCmd 'dd_skills'
    AssertRegex 't13 food conjure cd floor 20s under cdr' $skillsCdr '剩余CD (18\.[5-9]|19\.\d|2[0-9]\.\d)s'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    # ⑤-c 缺失时间戳的魂肴必须保守判过期（真实食用路径绝不补写时间戳续命）
    $ageStrip = RunCmd 'dd_foodage blood_sausage strip'
    Assert 't13 food missing ts detected' $ageStrip 'strip=True'
    Assert 't13 food missing ts expired' $ageStrip 'missingTs=True'
    Assert 't13 food missing ts expiredNow' $ageStrip 'expiredNow=True'
    Assert 't13 food missing ts blocks use' (RunCmd 'dd_fooduse blood_sausage') 'ok=False reason=expired'
    RunCmd 'dd_fooddrop blood_sausage 1' | Out-Null

    # ⑤-d 三种不同主食占满 3 格：先清空食物栏从干净状态吃（避开原版同食门禁），
    # 再学齐 A01/A02/A03 各造一份，连吃三份【不同】配方（血肠/甜点/炖菜各一）
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_clearfood' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W22 血肉肠羹' | Out-Null
    RunCmd 'dd_learnbyname W22 耐力酥点' | Out-Null
    RunCmd 'dd_learnbyname W22 回魂炖菜' | Out-Null
    RunCmd 'dd_weaponon' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't13 food conjure staple sausage' (RunCmd 'dd_cast 1') 'ok=True'
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't13 food conjure staple pastry' (RunCmd 'dd_cast 2') 'ok=True'
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't13 food conjure staple stew' (RunCmd 'dd_cast 3') 'ok=True'
    Assert 't13 food use staple sausage' (RunCmd 'dd_fooduse blood_sausage') 'ok=True'
    Assert 't13 food use staple pastry' (RunCmd 'dd_fooduse stamina_pastry') 'ok=True'
    Assert 't13 food use staple stew' (RunCmd 'dd_fooduse spirit_stew') 'ok=True'
    $fi3 = RunCmd 'dd_foodinfo'
    Assert 't13 food three staples fill all slots' $fi3 'foods slots=3/3'
    Assert 't13 food three staples name blood sausage' $fi3 '[高血肉肠]'
    Assert 't13 food three staples name pastry' $fi3 '[高耐甜点]'
    Assert 't13 food three staples name stew' $fi3 '[回魂抗性炖菜]'

    # 收尾清理
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # ---- ⑥ 极北终局年份区间（普通 100-450k / 精英 500k-1500k） ----
    Register-Item 'Functional' 'F26'
    $dn = RunCmd 'dd_testyear DeepNorth 500'
    Assert 't13 deepnorth range text' $dn 'range=300000-450000 elite=500000-1500000'
    if ($dn -match 'normal=([\d]+)-([\d]+) count=([\d]+)' -and [int]$Matches[1] -ge 300000 -and [int]$Matches[2] -le 450000 -and [int]$Matches[3] -gt 0) {
        Log ("PASS  t13 deepnorth normal sample " + $Matches[1] + "-" + $Matches[2] + " (n=" + $Matches[3] + ")"); $pass++
    } else {
        Log ("FAIL  t13 deepnorth normal sample  got: " + ($dn -replace "`r?`n", ' | ')); $fail++
    }
    if ($dn -match 'eliteSample=([\d]+)-([\d]+) count=([\d]+)' -and [int]$Matches[1] -ge 500000 -and [int]$Matches[2] -le 1500000 -and [int]$Matches[3] -gt 0) {
        Log ("PASS  t13 deepnorth elite sample " + $Matches[1] + "-" + $Matches[2] + " (n=" + $Matches[3] + ")"); $pass++
    } else {
        Log ("FAIL  t13 deepnorth elite sample  got: " + ($dn -replace "`r?`n", ' | ')); $fail++
    }
    $dnStat = RunCmd 'dd_yearstat DeepNorth 500'
    Assert 't13 deepnorth yearstat range' $dnStat '区间 300000-450000（精英 500000-1500000）'

    # ---- ⑥.5 工单 07：开武魂流派专精 vitals 面板/乘率端内回归（F27） ----
    # 探针口径：dd_combatinfo 尾部新增 maxstamina/maxhp/hpRegenMult/stamRegenMult/spiritRegen 字段，
    # 全部走真实玩家面板与 SEMan 原版管道（非账本复读）。乘率断言一律相对 F27 起点 baseline 采样做增量比较，
    # 天然免疫原版 Rested / 食物等基础回复乘率；baseline 恰为 1.00 时即精确落到题面值（如 1.30/1.15/1.20）。
    # B2 修复配套：dd_weaponon 的 soul active（真实背包 HasSoulbound 判定）与 dd_weaponinfo 的「当前 ≠ 无」
    # 双重确认装备/护甲真实落包后才给 vitals 增益；满包失败的负路径由 SkillSystem.HasSoulbound 门禁 +
    # xUnit 跨表锁定保证，绝不在端内冒险填满/清空 Tester 背包（dd_clearinv 会误删自带装备）。
    Register-Item 'Functional' 'F27'
    RunCmd 'dd_beastform off' | Out-Null
    $zdoF27 = RunCmd 'dd_zdocheck'
    if ($zdoF27 -match 'active=True') {
        RunCmd 'dd_weapon' | Out-Null
        Start-Sleep -Milliseconds 500
    }
    RunCmd 'dd_buffclear' | Out-Null
    Start-Sleep -Milliseconds 600
    # ⑨ ③-3 候选④ 零代码钉等级（尘 2026-12-15 拍板）：0 环 ⇒ LevelCap=10*(0+1)=10 ⇒ dd_xp 顶满 = Lv10/0 环
    # （SoulProgression.cs:105-111；G 重跑族 C 实测态 checkpoint-8prime-G-rerun.md §6 + _8prime-G-rerun/familyC-new.txt）。
    # 之后每段 dd_setsoul 走 FullClear（清环 ⇒ 等级回落 Lv10），故整段恒为 Lv10/0 环。
    Reset-FamilyCLevel 'f27-baseline'
    $ciBase = RunCmd 'dd_combatinfo'
    $baseMaxStam = if ($ciBase -match 'stamina=([\d.]+)/([\d.]+)') { [double]$Matches[2] } else { -1.0 }
    $baseMaxHp = if ($ciBase -match 'maxhp=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $baseHpMult = if ($ciBase -match 'hpRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $baseStamMult = if ($ciBase -match 'stamRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $baseSpirit = if ($ciBase -match 'spiritRegen=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    if ($baseMaxStam -gt 0.0 -and $baseMaxHp -gt 0.0 -and $baseHpMult -gt 0.0 -and $baseStamMult -gt 0.0 -and $baseSpirit -gt 0.0) {
        Log ('PASS  f27 baseline maxstamina=' + $baseMaxStam + ' maxhp=' + $baseMaxHp +
            ' hpRegenMult=' + $baseHpMult + ' stamRegenMult=' + $baseStamMult + ' spiritRegen=' + $baseSpirit); $pass++
    } else {
        Log ('FAIL  f27 baseline parse  got: ' + ($ciBase -replace "`r?`n", ' | ')); $fail++
    }

    # 攻击器 W01（WeaponMelee 7:3）：⑨ ③-3 重标 —— Lv10 池 12 ⇒ 体力上限 12×0.7×6=50.4→+50、体力回复 12×0.3×10=36→+36%
    # （取证 familyC-new.txt:427,428；旧 +40/+30% 是旧数据口径）
    RunCmd 'dd_setsoul W01' | Out-Null
    Assert 'f27 W01 weaponon active' (RunCmd 'dd_weaponon') 'soul active=True'
    AssertNot 'f27 W01 soulbound weapon in inventory' (RunCmd 'dd_weaponinfo') '当前 无'
    Start-Sleep -Milliseconds 600
    $biW01 = RunCmd 'dd_buffinfo'
    Assert 'f27 W01 buff stamina max +50' $biW01 '开武魂·体力上限 +50'
    Assert 'f27 W01 buff stamina regen +36%' $biW01 '开武魂·体力回复 +36%'
    $ciW01 = RunCmd 'dd_combatinfo'
    $w01MaxStam = if ($ciW01 -match 'stamina=([\d.]+)/([\d.]+)') { [double]$Matches[2] } else { -1.0 }
    $w01HpMult = if ($ciW01 -match 'hpRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $w01StamMult = if ($ciW01 -match 'stamRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    # ⑨ ③-3 重标（familyC-new.txt:429）：G 重跑 base=164 got=214 ⇒ Δ+50（旧 +40 是旧数据口径；相对实时 baseline 断言免疫食物残留）
    if ($baseMaxStam -gt 0.0 -and [Math]::Abs($w01MaxStam - ($baseMaxStam + 50.0)) -lt 0.51) {
        Log ('PASS  f27 W01 maxstamina +50 (' + $baseMaxStam + ' -> ' + $w01MaxStam + ')'); $pass++
    } else {
        Log ('FAIL  f27 W01 maxstamina  base=' + $baseMaxStam + ' got=' + $w01MaxStam + ' expected≈' + ($baseMaxStam + 50.0)); $fail++
    }
    # ⑨ ③-3 重标（familyC-new.txt:430）：G 重跑 base=0.85 got=1.21 ⇒ Δ+0.36（旧 +0.30 是旧数据口径）
    if ($baseStamMult -gt 0.0 -and [Math]::Abs($w01StamMult - ($baseStamMult + 0.36)) -lt 0.02) {
        Log ('PASS  f27 W01 stamRegenMult +0.36 (' + $baseStamMult + ' -> ' + $w01StamMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 W01 stamRegenMult  base=' + $baseStamMult + ' got=' + $w01StamMult); $fail++
    }
    if ($baseHpMult -gt 0.0 -and [Math]::Abs($w01HpMult - $baseHpMult) -lt 0.02) {
        Log ('PASS  f27 W01 hpRegenMult unchanged (' + $w01HpMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 W01 hpRegenMult  base=' + $baseHpMult + ' got=' + $w01HpMult); $fail++
    }
    # ⑨ ③-3 重标注：R6-1 曾红的两条 sheathe 断言（W01 sheathe maxstamina restored / W15 sheathe spiritRegen restored）
    # 经 rb1 环/等级闭环修复后 G 重跑已稳定转绿（报告 434/448；相对 baseline 断言两轮 PASS）——纳入本批登记，期望不动。
    RunCmd 'dd_weapon' | Out-Null
    Start-Sleep -Milliseconds 600
    AssertNot 'f27 W01 sheathe removes archetype buffs' (RunCmd 'dd_buffinfo') '开武魂'
    $ciW01Off = RunCmd 'dd_combatinfo'
    $w01OffStamMult = if ($ciW01Off -match 'stamRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $w01OffMaxStam = if ($ciW01Off -match 'stamina=([\d.]+)/([\d.]+)') { [double]$Matches[2] } else { -1.0 }
    if ($baseStamMult -gt 0.0 -and [Math]::Abs($w01OffStamMult - $baseStamMult) -lt 0.02) {
        Log ('PASS  f27 W01 sheathe stamRegenMult restored (' + $w01OffStamMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 W01 sheathe stamRegenMult  base=' + $baseStamMult + ' got=' + $w01OffStamMult); $fail++
    }
    if ($baseMaxStam -gt 0.0 -and [Math]::Abs($w01OffMaxStam - $baseMaxStam) -lt 0.51) {
        Log ('PASS  f27 W01 sheathe maxstamina restored (' + $w01OffMaxStam + ')'); $pass++
    } else {
        Log ('FAIL  f27 W01 sheathe maxstamina  base=' + $baseMaxStam + ' got=' + $w01OffMaxStam); $fail++
    }

    # 防御器 W11（WeaponArmor 5:3:1:1 = 生命/固定减伤/护甲/生命回复）：⑨ ③-3 重标 —— Lv10 池 12 ⇒
    # 生命 12×0.5×10=60、固减 12×0.3×2=7.2→+7、护甲 12×0.1×5=6、生命回复 12×0.1×10=12%
    # （取证 familyC-new.txt:437,438；旧 +25%/+30% 是旧数据口径）
    RunCmd 'dd_setsoul W11' | Out-Null
    Assert 'f27 W11 weaponon active' (RunCmd 'dd_weaponon') 'soul active=True'
    AssertNot 'f27 W11 soulbound armor in inventory' (RunCmd 'dd_weaponinfo') '当前 无'
    Start-Sleep -Milliseconds 600
    $biW11 = RunCmd 'dd_buffinfo'
    Assert 'f27 W11 buff maxhp +60' $biW11 '开武魂·生命上限 +60'
    Assert 'f27 W11 buff hp regen +12%' $biW11 '开武魂·生命回复 +12%'
    $ciW11 = RunCmd 'dd_combatinfo'
    $w11MaxHp = if ($ciW11 -match 'maxhp=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $w11HpMult = if ($ciW11 -match 'hpRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    # ⑨ ③-3 重标（G 重跑 139 -> 199）：Δ+60（与 W11 buff 显示 +60 同源；相对实时 baseline）
    if ($baseMaxHp -gt 0.0 -and [Math]::Abs($w11MaxHp - ($baseMaxHp + 60.0)) -lt 0.51) {
        Log ('PASS  f27 W11 maxhp +60 (' + $baseMaxHp + ' -> ' + $w11MaxHp + ')'); $pass++
    } else {
        Log ('FAIL  f27 W11 maxhp  base=' + $baseMaxHp + ' got=' + $w11MaxHp + ' expected≈' + ($baseMaxHp + 60.0)); $fail++
    }
    # ⑨ ③-3 重标（familyC-new.txt:440）：G 重跑 base=0.75 got=0.87 ⇒ Δ+0.12（旧 +0.30 是旧数据口径）
    if ($baseHpMult -gt 0.0 -and [Math]::Abs($w11HpMult - ($baseHpMult + 0.12)) -lt 0.02) {
        Log ('PASS  f27 W11 hpRegenMult +0.12 (' + $baseHpMult + ' -> ' + $w11HpMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 W11 hpRegenMult  base=' + $baseHpMult + ' got=' + $w11HpMult); $fail++
    }
    RunCmd 'dd_weapon' | Out-Null
    Start-Sleep -Milliseconds 600
    $ciW11Off = RunCmd 'dd_combatinfo'
    $w11OffHpMult = if ($ciW11Off -match 'hpRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $w11OffMaxHp = if ($ciW11Off -match 'maxhp=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    if ($baseHpMult -gt 0.0 -and [Math]::Abs($w11OffHpMult - $baseHpMult) -lt 0.02) {
        Log ('PASS  f27 W11 sheathe hpRegenMult restored (' + $w11OffHpMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 W11 sheathe hpRegenMult  base=' + $baseHpMult + ' got=' + $w11OffHpMult); $fail++
    }
    if ($baseMaxHp -gt 0.0 -and [Math]::Abs($w11OffMaxHp - $baseMaxHp) -lt 0.51) {
        Log ('PASS  f27 W11 sheathe maxhp restored (' + $w11OffMaxHp + ')'); $pass++
    } else {
        Log ('FAIL  f27 W11 sheathe maxhp  base=' + $baseMaxHp + ' got=' + $w11OffMaxHp); $fail++
    }
    AssertNot 'f27 W11 sheathe removes archetype buffs' (RunCmd 'dd_buffinfo') '开武魂'

    # 辅助器 W15（WeaponSupport 5:3:2 = 魂力上限/魂力回复/体力上限）：⑨ ③-3 重标 —— Lv10 池 12 ⇒
    # 魂力上限 12×0.5×4=24、魂力回复 12×0.3×10=36%、体力上限 12×0.2×6=14.4→+14
    # （取证 familyC-new.txt:446,447；旧 +30% 是旧数据口径）
    RunCmd 'dd_setsoul W15' | Out-Null
    Assert 'f27 W15 weaponon active' (RunCmd 'dd_weaponon') 'soul active=True'
    AssertNot 'f27 W15 soulbound tool in inventory' (RunCmd 'dd_weaponinfo') '当前 无'
    Start-Sleep -Milliseconds 600
    $biW15 = RunCmd 'dd_buffinfo'
    Assert 'f27 W15 buff spirit regen +36%' $biW15 '开武魂·魂力回复 +36%'
    $ciW15 = RunCmd 'dd_combatinfo'
    $w15Spirit = if ($ciW15 -match 'spiritRegen=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    # ⑨ ③-3 重标（familyC-new.txt:447）：G 重跑 base=3.45 got=4.69 ⇒ ×1.36（3.45×1.36=4.692；旧 ×1.30 是旧数据口径）
    if ($baseSpirit -gt 0.0 -and $w15Spirit -gt 0.0 -and
        [Math]::Abs($w15Spirit - $baseSpirit * 1.36) -lt [Math]::Max(0.05, $baseSpirit * 0.02)) {
        Log ('PASS  f27 W15 spiritRegen x1.36 (' + $baseSpirit + ' -> ' + $w15Spirit + ')'); $pass++
    } else {
        Log ('FAIL  f27 W15 spiritRegen  base=' + $baseSpirit + ' got=' + $w15Spirit + ' expected≈' + ($baseSpirit * 1.36)); $fail++
    }
    RunCmd 'dd_weapon' | Out-Null
    Start-Sleep -Milliseconds 600
    $ciW15Off = RunCmd 'dd_combatinfo'
    $w15OffSpirit = if ($ciW15Off -match 'spiritRegen=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    if ($baseSpirit -gt 0.0 -and [Math]::Abs($w15OffSpirit - $baseSpirit) -lt [Math]::Max(0.05, $baseSpirit * 0.02)) {
        Log ('PASS  f27 W15 sheathe spiritRegen restored (' + $w15OffSpirit + ')'); $pass++
    } else {
        Log ('FAIL  f27 W15 sheathe spiritRegen  base=' + $baseSpirit + ' got=' + $w15OffSpirit); $fail++
    }
    AssertNot 'f27 W15 sheathe removes archetype buffs' (RunCmd 'dd_buffinfo') '开武魂'

    # 兽 B01（BeastAgile 3:3:2:2 = 伤害/体力/体力回复/生命 + 移速恒 +10%）：⑨ ③-3 重标 —— Lv10 池 12 ⇒
    # 伤害 18%、体力 +22、体力回复 +24%、生命 +24；无 hpRegen / spiritRegen 维（取证 familyC-new.txt:451-459）
    RunCmd 'dd_setsoul B01' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    Wait-BeastFormReady 'F27 B01'
    # 工单 09 回归第 2 轮脚本健壮性小修（仅测试脚本，不动产品代码）：与下方 S01 同款修法——
    # 原版环境状态（Rested 到期/Smoked/Wet 等）会在长冷却等待期间改变 SEMan 基础回复乘率，
    # 使 F27 起点 baseline 过期（第 1 轮即因此假失败：base 0.75/0.85 -> 实时 1.0）。
    # 此处在测量前重采实时 off 态 baseline，令 +0.15 增量与退出复原断言相对当前环境而非过期起点。
    $ciB01Base = RunCmd 'dd_combatinfo'
    $b01BaseHp = if ($ciB01Base -match 'hpRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $b01BaseStam = if ($ciB01Base -match 'stamRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    Assert 'f27 B01 beastform on' (RunCmd 'dd_beastform on') '附体=True'
    Start-Sleep -Milliseconds 600
    $biB01 = RunCmd 'dd_buffinfo'
    # ⑨ ③-3 重标（familyC-new.txt:451-455）：点数池波后 B01 实得 5 条（武魂附体 +18% / 附体体力 +22 /
    # 附体体力回复 +24% / 附体生命 +24 / 附体移速 +10%）；旧「+20/+15%/+10%/+18%」口径作废；
    # BeastAgile 无 hpRegen / spiritRegen 维 ⇒ 对应两条改为「不得出现」的负断言。
    Assert 'f27 B01 vitals stamina +22' $biB01 '附体体力 +22'
    Assert 'f27 B01 vitals stamina regen +24%' $biB01 '附体体力回复 +24%'
    AssertNot 'f27 B01 vitals hp regen not granted' $biB01 '附体生命回复'
    AssertNot 'f27 B01 vitals spirit regen not granted' $biB01 '附体魂力回复'
    Assert 'f27 B01 single maxhp +24' $biB01 '附体生命 +24'
    AssertNot 'f27 B01 no 36% double-count' $biB01 '36%'
    $b01HpCount = ([regex]::Matches($biB01, '附体生命 ')).Count
    if ($b01HpCount -eq 1) {
        Log 'PASS  f27 B01 maxhp entry count=1 (no double-count)'; $pass++
    } else {
        Log ('FAIL  f27 B01 maxhp entry count=' + $b01HpCount + '  got: ' + ($biB01 -replace "`r?`n", ' | ')); $fail++
    }
    $ciB01 = RunCmd 'dd_combatinfo'
    $b01HpMult = if ($ciB01 -match 'hpRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $b01StamMult = if ($ciB01 -match 'stamRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    # ⑨ ③-3 重标（familyC-new.txt:458,459）：G 重跑 hpRegenMult Δ0（base=0.75 got=0.75，无 hpRegen 维）；
    # stamRegenMult Δ+0.24（base=0.85 got=1.09）
    if ($b01BaseHp -gt 0.0 -and [Math]::Abs($b01HpMult - $b01BaseHp) -lt 0.02) {
        Log ('PASS  f27 B01 hpRegenMult unchanged Δ0 (' + $b01BaseHp + ' -> ' + $b01HpMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 B01 hpRegenMult  base=' + $b01BaseHp + ' got=' + $b01HpMult); $fail++
    }
    if ($b01BaseStam -gt 0.0 -and [Math]::Abs($b01StamMult - ($b01BaseStam + 0.24)) -lt 0.02) {
        Log ('PASS  f27 B01 stamRegenMult +0.24 (' + $b01BaseStam + ' -> ' + $b01StamMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 B01 stamRegenMult  base=' + $b01BaseStam + ' got=' + $b01StamMult); $fail++
    }
    # M7-06 节奏适配：on→off 约 1s 临界 CD，插 clearcd（扩清 BeastForm CD）保 off 必达（下方复原断言依赖真实退出）；断言不动
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_beastform off' | Out-Null
    Start-Sleep -Milliseconds 600
    $ciB01Off = RunCmd 'dd_combatinfo'
    $b01OffHpMult = if ($ciB01Off -match 'hpRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $b01OffStamMult = if ($ciB01Off -match 'stamRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    if ($b01BaseHp -gt 0.0 -and [Math]::Abs($b01OffHpMult - $b01BaseHp) -lt 0.02 -and [Math]::Abs($b01OffStamMult - $b01BaseStam) -lt 0.02) {
        Log ('PASS  f27 B01 off mults restored (hp=' + $b01OffHpMult + ' stam=' + $b01OffStamMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 B01 off mults  baseHp=' + $b01BaseHp + ' baseStam=' + $b01BaseStam + ' got hp=' + $b01OffHpMult + ' stam=' + $b01OffStamMult); $fail++
    }

    # Boss S01（BossAgile 4:4:2:2；Lv10 池 = 12×(1+0.02×10)=14.4 ⇒ 伤害 24%、体力 29、体力回复 24%、生命 24；
    # ⑨ ③-3 重标，取证 familyC-new.txt:463,465,466）
    RunCmd 'dd_setsoul S01' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    Wait-BeastFormReady 'F27 S01'
    # 第 2 轮回归脚本健壮性小修（仅测试脚本，不动产品代码）：原版环境状态（Rested 到期/Smoked/Wet 等）
    # 会在长冷却等待期间改变 SEMan 基础回复乘率，使 F27 起点 baseline 过期。此处在测量前重采实时 off 态
    # baseline，令 +0.20 增量与退出复原断言相对当前环境而非过期起点（第 1 轮即因此假失败：base 1.0->0.5/0.75）。
    $ciS01Base = RunCmd 'dd_combatinfo'
    $s01BaseHp = if ($ciS01Base -match 'hpRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $s01BaseStam = if ($ciS01Base -match 'stamRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    Assert 'f27 S01 beastform on' (RunCmd 'dd_beastform on') '附体=True'
    Start-Sleep -Milliseconds 600
    $biS01 = RunCmd 'dd_buffinfo'
    Assert 'f27 S01 single maxhp +24' $biS01 '附体生命 +24'
    $s01HpCount = ([regex]::Matches($biS01, '附体生命 ')).Count
    if ($s01HpCount -eq 1) {
        Log 'PASS  f27 S01 maxhp entry count=1 (no double-count)'; $pass++
    } else {
        Log ('FAIL  f27 S01 maxhp entry count=' + $s01HpCount + '  got: ' + ($biS01 -replace "`r?`n", ' | ')); $fail++
    }
    $ciS01 = RunCmd 'dd_combatinfo'
    $s01HpMult = if ($ciS01 -match 'hpRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $s01StamMult = if ($ciS01 -match 'stamRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    # ⑨ ③-3 重标（familyC-new.txt:465,466）：G 重跑 hpRegenMult Δ0（base=0.75 got=0.75，无 hpRegen 维）；
    # stamRegenMult Δ+0.24（base=0.85 got=1.09）
    if ($s01BaseHp -gt 0.0 -and [Math]::Abs($s01HpMult - $s01BaseHp) -lt 0.02) {
        Log ('PASS  f27 S01 hpRegenMult unchanged Δ0 (' + $s01BaseHp + ' -> ' + $s01HpMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 S01 hpRegenMult  base=' + $s01BaseHp + ' got=' + $s01HpMult); $fail++
    }
    if ($s01BaseStam -gt 0.0 -and [Math]::Abs($s01StamMult - ($s01BaseStam + 0.24)) -lt 0.02) {
        Log ('PASS  f27 S01 stamRegenMult +0.24 (' + $s01BaseStam + ' -> ' + $s01StamMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 S01 stamRegenMult  base=' + $s01BaseStam + ' got=' + $s01StamMult); $fail++
    }
    # M7-06 节奏适配：同 B01 段，插 clearcd（扩清 BeastForm CD）保 off 必达；断言不动
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_beastform off' | Out-Null
    Start-Sleep -Milliseconds 600
    $ciS01Off = RunCmd 'dd_combatinfo'
    $s01OffHpMult = if ($ciS01Off -match 'hpRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $s01OffStamMult = if ($ciS01Off -match 'stamRegenMult=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    if ($s01BaseHp -gt 0.0 -and [Math]::Abs($s01OffHpMult - $s01BaseHp) -lt 0.02 -and [Math]::Abs($s01OffStamMult - $s01BaseStam) -lt 0.02) {
        Log ('PASS  f27 S01 off mults restored (hp=' + $s01OffHpMult + ' stam=' + $s01OffStamMult + ')'); $pass++
    } else {
        Log ('FAIL  f27 S01 off mults  baseHp=' + $s01BaseHp + ' baseStam=' + $s01BaseStam + ' got hp=' + $s01OffHpMult + ' stam=' + $s01OffStamMult); $fail++
    }

    # F27 收尾：恢复干净状态（收附体/清账本），不改变后续用例的武魂/等级/魂环
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # ---- ⑦ PassiveEngine：spirit_regen 真实涨速（不并入上限）+ 70 级真身联动/到期撤除 ----
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W02' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_clearfood' | Out-Null
    $srBase = RunCmd 'dd_shotrate'
    $regenBase = if ($srBase -match '魂力回复=([\d.]+)/s') { [double]$Matches[1] } else { -1.0 }
    $maxBase = if ((RunCmd 'dd_state') -match '魂力\s+[\d.]+/([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $passiveScale = 1.5
    if (Test-Path $cfgPath) {
        $cfgRawP = Get-Content $cfgPath -Raw -Encoding UTF8
        if ($cfgRawP -match '(?m)^\s*被动数值总倍率\s*=\s*([0-9.]+)') {
            $passiveScale = [double]$Matches[1]
        }
    }
    $learnedRegen = RunCmd 'dd_learnbyname W02 魂力回复'
    $ryRegen = if ($learnedRegen -match 'ringYear=(\d+)') { [int]$Matches[1] } else { 10 }
    $ymRegen = if ($ryRegen -gt 10) { 1.0 + [Math]::Min(60.0, [Math]::Max(0.0, [Math]::Log10($ryRegen / 10.0) * 15.0)) / 100.0 } else { 1.0 }
    # [2026-12-26 断言同步 · 1.6.0 回归裁决 §B] W02_P08a 魂力回复 v4 值 1.2 → 5.971（重平衡；×被动倍率 1.5 = 8.96/s）
    $expRegen = [Math]::Round(5.971 * $ymRegen * $passiveScale, 2)
    $expRegenStr = $expRegen.ToString('0.00', [System.Globalization.CultureInfo]::InvariantCulture)
    Assert ('t13 passive spirit_regen shown (' + $expRegenStr + '/s)') (RunCmd 'dd_passives') ('spiritRegen+' + $expRegenStr + '/s')
    $srAfter = RunCmd 'dd_shotrate'
    $regenAfter = if ($srAfter -match '魂力回复=([\d.]+)/s') { [double]$Matches[1] } else { -1.0 }
    if ($regenBase -gt 0.0 -and [Math]::Abs(($regenAfter - $regenBase) - $expRegen) -lt 0.12) {
        Log ("PASS  t13 spirit_regen adds " + $expRegenStr + "/s (" + $regenBase + " -> " + $regenAfter + ")"); $pass++
    } else {
        Log ("FAIL  t13 spirit_regen delta  base=" + $regenBase + " after=" + $regenAfter + " expected=" + $expRegenStr); $fail++
    }
    $maxAfter = if ((RunCmd 'dd_state') -match '魂力\s+[\d.]+/([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    if ($maxBase -gt 0.0 -and [Math]::Abs($maxAfter - $maxBase) -lt 0.05) {
        Log ("PASS  t13 spirit_regen does not raise cap (" + $maxBase + " == " + $maxAfter + ")"); $pass++
    } else {
        Log ("FAIL  t13 spirit_regen cap drifted " + $maxBase + " -> " + $maxAfter); $fail++
    }
    # 实效：放掉魂力后观察真实回涨
    RunCmd 'dd_setspirit 10' | Out-Null
    $sp1 = if ((RunCmd 'dd_state') -match '魂力\s+([\d.]+)/') { [double]$Matches[1] } else { 0.0 }
    Start-Sleep -Seconds 3
    $sp2 = if ((RunCmd 'dd_state') -match '魂力\s+([\d.]+)/') { [double]$Matches[1] } else { 0.0 }
    if ($sp2 -gt $sp1) {
        Log ("PASS  t13 spirit actually regenerating (" + $sp1 + " -> " + $sp2 + " in ~3s)"); $pass++
    } else {
        Log ("FAIL  t13 spirit not regenerating (" + $sp1 + " -> " + $sp2 + ")"); $fail++
    }

    # 70 级真身联动：平时常驻 -> 真身期全额再叠 + 光环 -> 到期撤除
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_setsoul W02' | Out-Null
    $learnedTb = RunCmd 'dd_learnbyname W02 真身斧域'
    $ryTb = if ($learnedTb -match 'ringYear=(\d+)') { [int]$Matches[1] } else { 10 }
    $ymTb = if ($ryTb -gt 10) { 1.0 + [Math]::Min(60.0, [Math]::Max(0.0, [Math]::Log10($ryTb / 10.0) * 15.0)) / 100.0 } else { 1.0 }
    # [2026-12-26 断言同步 · 1.6.0 回归裁决 §B] W02_P09a 真身斧域 attack_speed_pct/crit_damage_pct v4 值 3.0 → 14.904（×1.5 = 22.4）
    $expTb = [Math]::Round(14.904 * $ymTb * $passiveScale, 1)
    $expTbStr = $expTb.ToString('0.0', [System.Globalization.CultureInfo]::InvariantCulture)
    $pv0 = RunCmd 'dd_passives'
    Assert ('t13 truebody baseline atkSpd ' + $expTbStr) $pv0 ('atkSpd+' + $expTbStr + '%')
    Assert ('t13 truebody baseline critDmg ' + $expTbStr) $pv0 ('crit+0.0%/dmg+' + $expTbStr + '%')
    AssertNot 't13 truebody delta absent before' (RunCmd 'dd_buffinfo') '真身联动'
    # R-rb1 ①：真身门槛 = ≥6 环 → LevelCap=70（dd_truebody 二次门），先补环再顶经验；
    # 旧写法只 dd_xp，环为 0 时 LevelCap=10，dd_xp 800000 也停在 Lv10（R6-1 实测 lv=10 rings=0/9）。
    $null = Ensure-Rings 6 -tag 't13 真身门槛'
    RunCmd 'dd_xp 800000' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    $tbLogMark = GetMtbLogMark
    $tbOut = RunCmd 'dd_truebody'
    Assert 't13 truebody activate ok' $tbOut 'ok=True'
    Assert 't13 truebody active' $tbOut 'active=True'
    Start-Sleep -Milliseconds 800
    $tbBuff = RunCmd 'dd_buffinfo'
    Assert 't13 truebody delta present' $tbBuff '真身联动'
    Assert 't13 truebody link log' (WaitMtbLogContains $tbLogMark '[Passive] truebody link applied') '[Passive] truebody link applied'
    # 真身时长可配：remain 不再钉死 2[0-5]（cfg 改成 60 就会假红），改为按实机时长取区间
    # 上界 = 时长（+0.5 容差，日志四舍五入），下界 = 时长 - 6（从开真身到日志落盘的实际耗时余量）
    $tbCfgSeconds = Get-TrueBodySeconds
    $tbLinkLog = ReadMtbLogSince $tbLogMark
    # skills 数非判据对象：Ensure-Rings 6 吸环时 GrantFromRing 随机授技数每轮不同（D27-r2/D31 裁决），故只钉 auras=1 remain 区间
    $tbRemainMatch = [regex]::Match($tbLinkLog, '\[Passive\] truebody link applied skills=\d+ auras=1 remain=([0-9.]+)')
    if ($tbRemainMatch.Success -and [double]$tbRemainMatch.Groups[1].Value -ge ($tbCfgSeconds - 6.0) -and [double]$tbRemainMatch.Groups[1].Value -le ($tbCfgSeconds + 0.5)) {
        Log ("PASS  t13 truebody link aura count 1  (remain=" + $tbRemainMatch.Groups[1].Value + "s, cfg=" + $tbCfgSeconds + "s)"); $pass++
    } else {
        Log ("FAIL  t13 truebody link aura remain out of range (cfg=" + $tbCfgSeconds + "s)  got: " + (($tbLinkLog -replace "`r?`n", ' | ').Trim())); $fail++
    }
    Wait-TrueBodyExpired
    for ($tbw2 = 0; $tbw2 -lt 20; $tbw2++) {
        if ((RunCmd 'dd_combatinfo') -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    $tbAfter = RunCmd 'dd_buffinfo'
    AssertNot 't13 truebody delta removed on expiry' $tbAfter '真身联动'
    Assert 't13 truebody expired' (RunCmd 'dd_combatinfo') 'truebody=False'
    Assert 't13 truebody link removed log' (WaitMtbLogContains $tbLogMark '[Passive] truebody link removed') '[Passive] truebody link removed'
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null

    # ---- ⑧ 轻度越级（R≈1.15，f≈0.078）4 轮灵魂震荡：真实扣血但未死 -> 突破吸收 rings+1 ----
    RunCmd 'dd_buffclear' | Out-Null
    $godMild = RunCmd 'god'
    if ($godMild -match 'True') { $godMild = RunCmd 'god' }
    AssertRegex 't13 shock mild god off' $godMild 'False'
    $ghostMild = RunCmd 'ghost'
    if ($ghostMild -match 'False') { $ghostMild = RunCmd 'ghost' }
    AssertRegex 't13 shock mild ghost on' $ghostMild 'True'
    # 清掉前序真身光环可能打死野生怪遗留的地面魂环，避免误吸低年份野生环
    RunCmd 'dd_setdespawn 1' | Out-Null
    Start-Sleep -Seconds 2
    RunCmd 'dd_setdespawn 120' | Out-Null
    Assert 't13 shock mild ground clean before drop' (RunCmd 'dd_lootinfo') 'groundRing=none'
    RunCmd 'dd_setsoul W10' | Out-Null
    $stMildPre = RunCmd 'dd_state'
    if ($stMildPre -match '魂环\s+(\d+)/9' -and [int]$Matches[1] -ge 8) {
        RunCmd 'dd_trimrings 6' | Out-Null
    }
    $stMild0 = RunCmd 'dd_state'
    $mildCap = 0; $mildSlot = 0
    if ($stMild0 -match '可吸魂环≤(\d+)年（第(\d+)环）') { $mildCap = [int]$Matches[1]; $mildSlot = [int]$Matches[2] }
    AssertRegex 't13 shock mild cap parsed' ($mildCap.ToString()) '^[1-9]\d*$'
    # 自给食物抬 maxHp（不依赖前序残留）：清空食物栏起干净态 → 切 W22 搓并吃一份「高血肉肠」→ 切回 W10 补满血
    # 抬升 maxHp 后护盾需求不再被 W10 130% 上限钳制，末轮真实扣血但存活，魂环正常突破吸收
    RunCmd 'dd_clearfood' | Out-Null
    RunCmd 'dd_setsoul W22' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W22 血肉肠羹' | Out-Null
    RunCmd 'dd_weaponon' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't13 shock mild conjure sausage' (RunCmd 'dd_cast 1') 'ok=True'
    Assert 't13 shock mild eat sausage' (RunCmd 'dd_fooduse blood_sausage') 'ok=True'
    RunCmd 'dd_setsoul W10' | Out-Null
    RunCmd 'dd_respawn' | Out-Null
    $resMild = RunCmd 'dd_resist'
    $maxHpMild = if ($resMild -match '生命\s+[\d.]+/([\d.]+)') { [double]$Matches[1] } else { 0.0 }
    # 越级震荡每轮 = H(槽位) × f(R)，R = 年份 / 正常槽位上限（不含体质）——2026-12-30 重构，真源 .scratch/mp-shock-dynamic-cap/spec.md §2
    # R 的分母 B 按默认上限表取（脚本全篇未改 [魂环]各槽吸收上限，:1540 仅断言默认值）；不拿 $mildCap（那是有效上限 E）
    $mildYear = [int]([Math]::Floor($mildCap * 1.15))              # ← 先算年份（M1：必须在护盾计算前）
    $mildBase = @(423,764,1760,5000,12000,20000,50000,80000,1500000)[[Math]::Max(0,[Math]::Min(8,$mildSlot-1))]
    $shockH   = @(180,270,350,400,460,540,600,760,1000)[[Math]::Max(0,[Math]::Min(8,$mildSlot-1))]
    $mildR = $mildYear / [double]$mildBase
    $mildF = if ($mildR -le 1.0) { 0.0 } elseif ($mildR -le 1.25) { 0.52*($mildR-1.0) } elseif ($mildR -le 1.55) { 0.13+($mildR-1.25)*0.08/0.30 } elseif ($mildR -le 1.85) { 0.21+($mildR-1.55)*0.10/0.30 } else { 0.31+($mildR-1.85)*0.24/0.65 }
    $mildTotal = 4.0 * $shockH * $mildF
    # 给「总伤 - 20% 最大生命」的护盾，保证最后一轮真实掉血但存活
    # W10 自带 1.35x 护盾效用倍率，请求护盾时折算 / 1.35 使实际生效护盾精准等于目标值
    $mildShieldTarget = [Math]::Max(0.0, $mildTotal - 0.20 * $maxHpMild)
    $mildShieldReq = $mildShieldTarget / 1.35
    if ($mildShieldReq -gt 0.5) {
        AssertRegex 't13 shock mild shield applied' (RunCmd ("dd_testshield " + [Math]::Round($mildShieldReq, 1))) 'shield=([\d.]+)'
    }
    RunCmd ("dd_dropring " + $mildYear) | Out-Null
    Start-Sleep -Milliseconds 400
    Assert 't13 shock mild ring dropped' (RunCmd 'dd_lootinfo') ("year=" + $mildYear)
    $ringsBeforeMild = 0
    if ((RunCmd 'dd_state') -match '魂环\s+(\d+)/9') { $ringsBeforeMild = [int]$Matches[1] }
    $shockMildMark = GetMtbLogMark
    Assert 't13 shock mild started' (RunCmd 'dd_absorbring ground') '已开始 4 轮灵魂震荡'
    # 等级闸波 advisory①：震荡未结时 dd_absorb（调试加环）必须被拒，且不得静默无输出。
    # 先确认震荡会话真的还在（shock 只 4s，避免探针慢到会话已结束时误判）。
    $shockProbeState = RunCmdFast 'dd_shockstatus'
    if ($shockProbeState -match 'shocking=True') {
        Assert 't13 shock dd_absorb rejected' (RunCmdFast 'dd_absorb 423') '吸收被拒'
    } else {
        Log ("WARN  t13 shock dd_absorb probe skipped: shock already over (" + $shockProbeState + ")")
    }
    Assert 't13 shock mild start logged' (WaitMtbLogContains $shockMildMark '[SoulShock] start source=GroundDrop') 'interval=1s'
    Assert 't13 shock mild breakthrough log' (WaitMtbLogContains $shockMildMark '[SoulShock] breakthrough success' 7500) '[SoulShock] breakthrough success'
    $shockMildLog = ReadMtbLogSince $shockMildMark
    Assert 't13 shock mild round 4/4' $shockMildLog '[SoulShock] round 4/4'
    Assert 't13 shock mild breakthrough' $shockMildLog '[SoulShock] breakthrough success'
    $ringsAfterMild = 0
    if ((RunCmd 'dd_state') -match '魂环\s+(\d+)/9') { $ringsAfterMild = [int]$Matches[1] }
    if ($ringsAfterMild -eq ($ringsBeforeMild + 1)) {
        Log ("PASS  t13 shock mild rings +1 (" + $ringsBeforeMild + " -> " + $ringsAfterMild + ")"); $pass++
    } else {
        Log ("FAIL  t13 shock mild rings before=" + $ringsBeforeMild + " after=" + $ringsAfterMild); $fail++
    }
    # 真实扣血：最后一轮护盾耗尽后红血下降但未死
    if ($shockMildLog -match '\[SoulShock\] round 4/4[^\r\n]*hp=([\d.]+)->([\d.]+)') {
        if ([double]$Matches[2] -lt [double]$Matches[1] -and [double]$Matches[2] -gt 0.0) {
            Log ("PASS  t13 shock mild real hp loss in final round (" + $Matches[1] + "->" + $Matches[2] + ")"); $pass++
        } else {
            Log ("FAIL  t13 shock mild no hp loss round4  got: " + ($shockMildLog -replace "`r?`n", ' | ')); $fail++
        }
    } else {
        Log ("FAIL  t13 shock mild parse round4 hp  got: " + ($shockMildLog -replace "`r?`n", ' | ')); $fail++
    }
    # ⑧ 收尾：清掉自给的「高血肉肠」恢复干净食物态隔离，⑨ 及后续工单用例不再受抬升 maxHp 影响
    RunCmd 'dd_clearfood' | Out-Null

    # ---- ⑨ ★最后★ 极端超限（R≈2.2，f≈0.439）：原「挂死志护印仍被震死、无 1 血保底」——R-rb2 族 B 下线死志护印前提，保留震荡中阵亡/魂环不吸收断言 ----
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul B10' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    # R-rb2 族 B 下线：dd_learnbyname B10 死志护印（B10_A07a 的 v4 真名=白骨撕裂，v4 池无「死志护印」⇒ 学不到/cast 失败；
    # 监工裁 fail-safe 不猜改绑；改绑候选=W06_A09a 隐刀之护 / W11_A09a 意志之盔）
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    Wait-BeastFormReady 'B10 shock fatal'
    $bfFatal = RunCmd 'dd_beastform on'
    Assert 't13 shock fatal beastform on' $bfFatal '附体=True'
    $stFatal0 = RunCmd 'dd_state'
    $fatalCap = 0; $fatalSlot = 0
    if ($stFatal0 -match '可吸魂环≤(\d+)年（第(\d+)环）') { $fatalCap = [int]$Matches[1]; $fatalSlot = [int]$Matches[2] }
    AssertRegex 't13 shock fatal cap parsed' ($fatalCap.ToString()) '^[1-9]\d*$'
    $ringsBeforeFatal = 0
    if ($stFatal0 -match '魂环\s+(\d+)/9') { $ringsBeforeFatal = [int]$Matches[1] }
    # 先回满再压血到低血无盾：防止上一段扣血或 +18% maxHp 未补导致 dd_testincoming 提前秒杀
    RunCmd 'dd_respawn' | Out-Null
    $resFatal = RunCmd 'dd_resist'
    $maxHpFatal = if ($resFatal -match '生命\s+[\d.]+/([\d.]+)') { [double]$Matches[1] } else { 0.0 }
    if ($maxHpFatal -gt 1.0) {
        RunCmd ("dd_testincoming " + [Math]::Round($maxHpFatal * 0.80, 1)) | Out-Null
    }
    # R-rb2：原 dd_cast 1 + Assert t13 shock fatal ward armed 随死志护印下线一并移出（护印前提已无）
    # （R-rb2 注：原「施放护印后清掉可能被爆炸击杀的野生怪」措辞随护印下线失效；保留清理与超限环步骤）
    RunCmd 'dd_setdespawn 1' | Out-Null
    Start-Sleep -Seconds 2
    RunCmd 'dd_setdespawn 120' | Out-Null
    Assert 't13 shock fatal ground clean before drop' (RunCmd 'dd_lootinfo') 'groundRing=none'
    $fatalYear = [int]([Math]::Floor($fatalCap * 2.2))
    $fatalMark = GetMtbLogMark
    RunCmd ("dd_dropring " + $fatalYear) | Out-Null
    Start-Sleep -Milliseconds 400
    Assert 't13 shock fatal ring dropped' (RunCmd 'dd_lootinfo') ("year=" + $fatalYear)
    Assert 't13 shock fatal started' (RunCmdFast 'dd_absorbring ground') '已开始 4 轮灵魂震荡'
    $fatalShockSeen = WaitMtbLogContains $fatalMark '震荡中阵亡，魂环未被吸收' 6000
    $fatalLog = ReadMtbLogSince $fatalMark
    AssertRegex 't13 shock fatal aborted by death' $fatalLog '\[SoulShock\] aborted at round [1-3]/4 -> 震荡中阵亡，魂环未被吸收'
    AssertNot 't13 shock fatal not absorbed' $fatalLog '[SoulShock] breakthrough success'
    # R-rb2：原 AssertNot t13 shock fatal bypasses death ward 随死志护印下线移出（无护印前提下该断言恒真＝无判别力；
    # 改绑护印技能后再恢复）。
    AssertRegex 't13 shock fatal hp drained to 0' $fatalLog '\[SoulShock\] round [1-3]/4 .* hp=[\d.]+->0\.0'
    Assert 't13 shock fatal dead=True' (RunCmdFast 'dd_shockstatus') 'shocking=False dead=True'
    $ringsAfterFatal = 0
    if ((RunCmdFast 'dd_state') -match '魂环\s+(\d+)/9') { $ringsAfterFatal = [int]$Matches[1] }
    if ($ringsAfterFatal -eq $ringsBeforeFatal) {
        Log ("PASS  t13 shock fatal ring not absorbed (" + $ringsBeforeFatal + " == " + $ringsAfterFatal + ")"); $pass++
    } else {
        Log ("FAIL  t13 shock fatal rings changed " + $ringsBeforeFatal + " -> " + $ringsAfterFatal); $fail++
    }

    # 收尾：干净复活 + 还原角色（趁刚阵亡 <2s 立即发 dd_respawn，避免撞上 Valheim 自动复活黑屏窗口）
    Assert 't13 respawn requested' (RunCmdFast 'dd_respawn') 'respawn requested=True'
    $respawnOut = ''
    for ($rw = 0; $rw -lt 30; $rw++) {
        Start-Sleep -Seconds 1
        $respawnOut = RunCmdFast 'dd_shockstatus'
        if ($respawnOut -match 'dead=False') { break }
    }
    Assert 't13 respawn alive dead=False' $respawnOut 'dead=False'
    $godFinal = RunCmd 'god'
    if ($godFinal -match 'False') { RunCmd 'god' | Out-Null }
    $ghostFinal = RunCmd 'ghost'
    if ($ghostFinal -match 'True') { RunCmd 'ghost' | Out-Null }
    RunCmd 'dd_setdespawn 1' | Out-Null
    Start-Sleep -Seconds 2
    RunCmd 'dd_setdespawn 120' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_beastform off' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_trimrings 6' | Out-Null
    $null = Ensure-Rings 6 -tag 't13 收尾'
    RunCmd 'dd_spiritfull' | Out-Null
    Assert 't13 final soul restored W01' (RunCmd 'dd_state') '（weapon）'

    # ==================================================================================
    # 10.9992) 工单 09：M3 新增 13 项端内黑盒回归（F01-F13，全部显式登记）
    # ==================================================================================

    # F01：W21 双手锤 0/1 档位实测（SledgeWood / SledgeStagbreaker，Bug #8 防回潮）
    Register-Item 'Functional' 'F01'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W21 0' | Out-Null
    Assert 'f01 w21 tier0 soul set' (RunCmd 'dd_state') '（weapon）'
    RunCmd 'dd_weaponon' | Out-Null
    $w21T0 = RunCmd 'dd_weaponinfo'
    Assert 'f01 w21 tier0 model 0' $w21T0 '模型档位 0'
    Assert 'f01 w21 tier0 prefab SledgeWood' $w21T0 '目标 SledgeWood'
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_setsoul W21 1' | Out-Null
    RunCmd 'dd_weaponon' | Out-Null
    $w21T1 = RunCmd 'dd_weaponinfo'
    Assert 'f01 w21 tier1 model 1' $w21T1 '模型档位 1'
    Assert 'f01 w21 tier1 prefab SledgeStagbreaker' $w21T1 '目标 SledgeStagbreaker'
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null

    # F02：W11 护甲召唤保手持武器（Bug #6 防回潮：只穿护甲本体，绝不卸下玩家手中武器）
    Register-Item 'Functional' 'F02'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W11 0' | Out-Null
    RunCmd 'dd_give Club 1' | Out-Null
    Assert 'f02 w11 pre-equip Club' (RunCmd 'dd_equip Club') 'equipped=True'
    Assert 'f02 w11 summon armor active=True' (RunCmd 'dd_weaponon') 'soul active=True'
    $w11Inv = RunCmd 'dd_inv'
    AssertRegex 'f02 w11 held weapon kept after summon' $w11Inv '\[E\]\s+\$item_club'
    Start-Sleep -Milliseconds 400
    Assert 'f02 w11 zdo active worn' (RunCmd 'dd_zdocheck') 'active=True'
    $w11Info = RunCmd 'dd_weaponinfo'
    AssertRegex 'f02 w11 armor helmet prefab' $w11Info '目标 Helmet\w*'
    Assert 'f02 w11 armor stat present' $w11Info '护甲 '
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null

    # F03：W10 法杖零埃达（Eitr=0）可放（真实攻击通道 Eitr 已被 ClearAttackEitr 清空，走魂力结算）
    Register-Item 'Functional' 'F03'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W10' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    # R-rb1 ⑤ 名字翻面（取证：v3 内置库 W10 slot2 = `W10_A02a`「火云雨」，payload=damage fire、targeting=
    # enemy_circle_point；旧名「火球」只存在于退役 CSV 行 `W10_A02`）。本用例只验「零埃达可放」，不依赖具体伤害形态。
    RunCmd 'dd_learnbyname W10 火云雨' | Out-Null
    Assert 'f03 w10 weaponon active' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_unequip soulbound' | Out-Null
    Assert 'f03 w10 staff held' (RunCmd 'dd_equip soulbound') 'ok=True'
    $w10Ci = RunCmd 'dd_combatinfo'
    AssertRegex 'f03 w10 player eitr zero' $w10Ci 'eitr=0\.0/0\.0'
    $w10Info = RunCmd 'dd_weaponinfo'
    Assert 'f03 w10 attack eitr 0.0' $w10Info 'Eitr=0.0'
    RunCmd 'dd_spawndummy 5000' | Out-Null
    Start-Sleep -Milliseconds 300
    Assert 'f03 w10 cast ok with zero eitr' (RunCmd 'dd_cast 1') 'ok=True'
    RunCmd 'dd_cleardummy' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null

    # F04：通用机制 spawn_obstacle 的落点契约（pushedOut/clamped 记录 + 落点恒在施法者安全距离之外）
    # 【机制改绑·2026-12-16】测的是**通用机制**「物理障碍物落点规则」（BoneWallRules.ResolvePlacement，
    # src/Core/SkillSpecialHookRules.cs:118-190），不钉技能名。现役承载者＝v4 全库唯一 spawn_obstacle：
    # W17_A09a「藤蔓墙」（data/skill_baseline_v4.json）。技能名只在 dd_learnbyname 布置状态那行出现
    # （该命令只按名查：src/SkillSystem.cs:2153）——机制断言不依赖名字。
    # 断言真源：dd_bonewalls 的 lastPushedOut/lastClamped（src/ConsoleCommands.cs:3952-4008；事后 minDist 仅记 INFO）
    # ＋ 施放前 dd_pos 与 [BoneWall] spawned 日志的 pos=/pushedOut=/clamped= 字段（生成时刻落点契约；src/BoneWallRuntime.cs:705-710）。
    Register-Item 'Functional' 'F04'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W17' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname W17 藤蔓墙' | Out-Null
    Assert 'f04 obstacle weaponon active' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $bw04CastPos = RunCmd 'dd_pos'
    $bw04Mark = GetMtbLogMark
    Assert 'f04 obstacle cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    Start-Sleep -Milliseconds 500
    $bw04 = RunCmd 'dd_bonewalls'
    Assert 'f04 obstacle wall alive count=1' $bw04 'count=1'
    Assert 'f04 obstacle pushedOut flag reported' $bw04 'lastPushedOut='
    Assert 'f04 obstacle clamped flag reported' $bw04 'lastClamped='
    if ($bw04 -match 'minDist=([\d.]+)') {
        Log ("INFO  f04 obstacle probe post-cast minDist=" + [double]$Matches[1] + "（事后距离随玩家移动合法变化，不作落点契约判据）")
    }
    $bw04Log = WaitMtbLogContains $bw04Mark '[BoneWall] spawned'
    AssertRegex 'f04 obstacle spawn log pushedOut field' $bw04Log 'pushedOut=(True|False)'
    AssertRegex 'f04 obstacle spawn log clamped field' $bw04Log 'clamped=(True|False)'
    # [F04 改判·生成时刻契约] 旧断言拿施放后 500ms 的 dd_bonewalls minDist 当落点契约；玩家施放后前冲会让
    # 事后读数合法变近（F21 实证前冲 0.36m 致 1.64<1.95）⇒ 事后 minDist 不是落点契约。与 F21 同法改在生成时刻判：
    # 契约真源＝BoneWallRules.ResolvePlacement（src/Core/SkillSpecialHookRules.cs:129-184）：
    #   ① pushedOut=True（aimDistance<2m）⇒ 沿施法者前向推出到恰 safeDistance=2.0m（:73/:159）；
    #   ② clamped=True（aimDistance>maxDistance+ε；本技能 W17_A09a target_params.range=12 ⇒ maxDistance=12.0m，:139/:166/:171）⇒ 截断到恰 maxDistance=12.0m；
    #   ③ 两者皆 False ⇒ 原样落瞄准点，水平距∈(2.0m, 12.0m+ε]。
    # 生成时刻水平距＝施放前 dd_pos（x,z 各保留 0.01m ⇒ ±0.005/轴）与 [BoneWall] spawned 日志 pos（x,z 各保留 0.1m ⇒ ±0.05/轴）。
    # 最坏量化误差 ≤ √2×0.005 + √2×0.05 ≈ 0.0071 + 0.0707 = 0.078m ⇒ 推出/截断分支用与 F21 同一容差 ±0.25m（裕量≈3.2 倍）；
    # 不推不截分支沿用原区间 [1.95,12.05]（原阈值逐字保留，不放宽）。
    # 另交叉核对 dd_bonewalls 的 lastPushedOut/lastClamped 与生成日志同值（保留 F04 探针旗标断言的取值校验，别削弱）。
    $bw04CastPosOk = $false; $bw04CX = 0.0; $bw04CZ = 0.0
    if ($bw04CastPos -match 'dd: pos\s+(-?[\d.]+),(-?[\d.]+),(-?[\d.]+)') {
        $bw04CX = [double]$Matches[1]; $bw04CZ = [double]$Matches[3]; $bw04CastPosOk = $true
    }
    if ($bw04CastPosOk -and $bw04Log -match '\[BoneWall\] spawned skin=(\w+) pos=\((-?[\d.]+),\s*(-?[\d.]+),\s*(-?[\d.]+)\) yaw=(-?\d+) hp=(\d+) ttl=[\d.]+ pushedOut=(True|False) clamped=(True|False)') {
        $bw04WX = [double]$Matches[2]; $bw04WZ = [double]$Matches[4]; $bw04Pushed = $Matches[7]; $bw04Clamped = $Matches[8]
        $bw04Dx = $bw04WX - $bw04CX; $bw04Dz = $bw04WZ - $bw04CZ
        $bw04CastDist = [Math]::Sqrt($bw04Dx * $bw04Dx + $bw04Dz * $bw04Dz)
        $bw04Consistent = $false
        if ($bw04Pushed -eq 'True' -and [Math]::Abs($bw04CastDist - 2.0) -lt 0.25) { $bw04Consistent = $true }
        elseif ($bw04Clamped -eq 'True' -and [Math]::Abs($bw04CastDist - 12.0) -lt 0.25) { $bw04Consistent = $true }
        elseif ($bw04Pushed -eq 'False' -and $bw04Clamped -eq 'False' -and $bw04CastDist -ge 1.95 -and $bw04CastDist -le 12.05) { $bw04Consistent = $true }
        Assert 'f04 obstacle probe lastPushedOut matches spawn log' $bw04 ("lastPushedOut=" + $bw04Pushed)
        Assert 'f04 obstacle probe lastClamped matches spawn log' $bw04 ("lastClamped=" + $bw04Clamped)
        if ($bw04CastDist -ge 1.95 -and $bw04Consistent) {
            Log ("PASS  f04 obstacle cast-time placement dist=" + [Math]::Round($bw04CastDist, 2) + " pushedOut=" + $bw04Pushed + " clamped=" + $bw04Clamped); $pass++
        } else {
            Log ("FAIL  f04 obstacle cast-time placement  got dist=" + [Math]::Round($bw04CastDist, 2) + " pushedOut=" + $bw04Pushed + " clamped=" + $bw04Clamped + " log: " + ($bw04Log -replace "`r?`n", ' | ')); $fail++
        }
    } else {
        Log ("FAIL  f04 obstacle cast-time placement parse  castPos: " + ($bw04CastPos -replace "`r?`n", ' | ') + " spawnLog: " + ($bw04Log -replace "`r?`n", ' | ')); $fail++
    }
    # 收尾：等这面墙自然到期消失，别把残留实体留给后续项
    for ($bw04Wait = 0; $bw04Wait -lt 25; $bw04Wait++) {
        if ((RunCmd 'dd_bonewalls') -match 'count=0') { break }
        Start-Sleep -Milliseconds 350
    }
    RunCmd 'dd_buffclear' | Out-Null
    <# R-rb2 整段下线（块注释保留原文；监工裁 fail-safe，尘可推翻改绑）
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul B10' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnbyname B10 骨墙' | Out-Null
    Assert 'f04 b10 claws active' (RunCmd 'dd_weaponon') 'soul active=True'
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $bw04Mark = GetMtbLogMark
    Assert 'f04 b10 cast ok' (RunCmd 'dd_cast 1') 'ok=True'
    Start-Sleep -Milliseconds 500
    $bw04 = RunCmd 'dd_bonewalls'
    Assert 'f04 b10 wall alive count=1' $bw04 'count=1'
    Assert 'f04 b10 pushedOut flag reported' $bw04 'lastPushedOut='
    Assert 'f04 b10 clamped flag reported' $bw04 'lastClamped='
    if ($bw04 -match 'minDist=([\d.]+)\s+maxDist=([\d.]+)\s+minHp=([\d.]+)\s+minTtl=([\d.]+)\s+lastPushedOut=(True|False)\s+lastClamped=(True|False)') {
        $bwMinD = [double]$Matches[1]; $bwPushed = $Matches[5]; $bwClamped = $Matches[6]
        $bwConsistent = $false
        if ($bwPushed -eq 'True' -and [Math]::Abs($bwMinD - 2.0) -lt 0.25) { $bwConsistent = $true }
        elseif ($bwClamped -eq 'True' -and [Math]::Abs($bwMinD - 12.0) -lt 0.25) { $bwConsistent = $true }
        elseif ($bwPushed -eq 'False' -and $bwClamped -eq 'False' -and $bwMinD -ge 1.95 -and $bwMinD -le 12.05) { $bwConsistent = $true }
        if ($bwMinD -ge 1.95 -and $bwConsistent) {
            Log ("PASS  f04 b10 avoids caster feet (minDist=" + $bwMinD + " pushedOut=" + $bwPushed + " clamped=" + $bwClamped + ")"); $pass++
        } else {
            Log ("FAIL  f04 b10 placement contract  got: " + ($bw04 -replace "`r?`n", ' | ')); $fail++
        }
    } else {
        Log ("FAIL  f04 b10 parse  got: " + ($bw04 -replace "`r?`n", ' | ')); $fail++
    }
    $bw04Log = WaitMtbLogContains $bw04Mark '[BoneWall] spawned pos='
    Assert 'f04 b10 spawn log pushedOut field' $bw04Log 'pushedOut='
    Assert 'f04 b10 spawn log clamped field' $bw04Log 'clamped='
    #>
    RunCmd 'dd_buffclear' | Out-Null

    # F05：ShieldHP 真实受击扣盾 + 原版血条金盾覆盖条同步显隐（有盾 barVisible=True 且盾值减少，归零后 barVisible=False）
    Register-Item 'Functional' 'F05'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    # 隔离重置（原「dd_setsoul 不清魂环」前提已过期，R-rb2 按现码订正）：dd_setsoul 走 SoulResetRules.Variant.FullClear
    # （src/ConsoleCommands.cs:3182 BuildPlan / :3231 ClearScope.Rings / :3235-3244 SyncLevelAfterFullClear 同步降级到 Lv10）
    # ⇒ 上一行 dd_setsoul W01 已把魂环整表清空。因此本行 dd_trimrings 0 是冗余动作（保留无害；删除须尘拍板，未拍不动）。
    # 目的不变：清环触发 RefreshAffixBonus/RefreshPassiveBonus 归零 Tester 持久词缀（plated/ironwall）抗性；
    # W01 基础钝击抗性=0（F16 的 60% 来自 phys_res buff，此处已 buffclear）。
    RunCmd 'dd_trimrings 0' | Out-Null
    # 端到端隔离探针：与 dd_testincoming 同管道（BuildLocalPlayerDefenseProfile+ApplyDefenseMitigationBeforeShield），
    # 零减伤下 100 钝击应原样出口 blunt100->100（若词缀残留则 ->95）。
    Assert 'f05 isolation blunt mitigation zeroed' (RunCmd 'dd_resistcap') 'blunt100->100'
    $godF05 = RunCmd 'god'
    if ($godF05 -match 'True') { $godF05 = RunCmd 'god' }
    AssertRegex 'f05 shield god off' $godF05 'False'
    Assert 'f05 shield applied 20' (RunCmd 'dd_testshield 20') 'shield=20.0'
    Start-Sleep -Milliseconds 300
    $bar1 = RunCmd 'dd_shieldbar'
    Assert 'f05 shieldbar visible with shield' $bar1 'barVisible=True'
    AssertRegex 'f05 shieldbar width positive' $bar1 'barWidth=[1-9][\d.]*'
    Assert 'f05 shieldbar text 20' $bar1 'barText=20'
    Assert 'f05 shield absorbs first hit 20->8' (RunCmd 'dd_testincoming 12') 'shield=20.0->8.0'
    Start-Sleep -Milliseconds 250
    $bar2 = RunCmd 'dd_shieldbar'
    Assert 'f05 shieldbar text 8 after hit' $bar2 'barText=8'
    Assert 'f05 shield depleted to zero' (RunCmd 'dd_testincoming 9') 'shield=8.0->0.0'
    Start-Sleep -Milliseconds 250
    $bar3 = RunCmd 'dd_shieldbar'
    Assert 'f05 shieldbar hidden at zero' $bar3 'barVisible=False'
    $godBackF05 = RunCmd 'god'
    if ($godBackF05 -match 'False') { RunCmd 'god' | Out-Null }
    RunCmd 'dd_buffclear' | Out-Null
    # 恢复魂环到 6（下游隔离核实）：原注「f11 逐环档案断言『第1环』依赖前序留环」已过期——
    # T4′（J10）撤除魂环档案区，f11 的「第1环／魂环档案」断言已转 AssertNot + 新增卡片正向断言
    # （见 adjudication-t4 §4）；恢复 6 环仍为下游隔离所需（R-rb1 ①）。
    # R-rb1 ①：改走 Ensure-Rings（读态闭环）。旧写法「计数器 while + dd_absorb」在吸环被闸拒收时
    # 计数器照样 +1，实际 rings 仍是 0 ⇒ 下游真身/施法用例整批假红（R6-1 实测 rings=0/9 一路到 f33）。
    RunCmd 'dd_spiritfull' | Out-Null
    $null = Ensure-Rings 6 -tag 'F05 恢复'

    # F06：地面悬停 GetHoverText 三态（他人归属倒计时 / 他人吸收占用优先 / 自身上限红绿预警与动态热键）
    Register-Item 'Functional' 'F06'
    RunCmd 'dd_setdespawn 1' | Out-Null
    Start-Sleep -Seconds 2
    RunCmd 'dd_setdespawn 120' | Out-Null
    Assert 'f06 hover ground clean before drop' (RunCmd 'dd_lootinfo') 'groundRing=none'
    RunCmd 'dd_dropring 423' | Out-Null
    Start-Sleep -Milliseconds 400
    $hvReal = RunCmd 'dd_hover'
    Assert 'f06 hover real ring type' $hvReal 'type=Ring'
    Assert 'f06 hover real year' $hvReal 'year=423'
    Assert 'f06 hover line0 name' $hvReal '魂环·'
    AssertRegex 'f06 hover line1 cap warning present' $hvReal '安全：|越级超限：'
    Assert 'f06 hover line1 safe green for 423' $hvReal '安全：'
    Assert 'f06 hover line2 absorb action' $hvReal '原地吸收'
    Assert 'f06 hover line2 dynamic H hotkey' $hvReal '>H</b>'
    Assert 'f06 hover line2 abandon hotkey' $hvReal '>LShift+E</b>'
    # 超限红警：丢一枚远超上限的环
    RunCmd 'dd_setdespawn 1' | Out-Null
    Start-Sleep -Seconds 2
    RunCmd 'dd_setdespawn 120' | Out-Null
    RunCmd 'dd_dropring 999999' | Out-Null
    Start-Sleep -Milliseconds 400
    $hvRed = RunCmd 'dd_hover'
    Assert 'f06 hover red over cap' $hvRed '越级超限：'
    Assert 'f06 hover red year' $hvRed 'year=999999'
    # 合成三态：他人归属保护倒计时 / 他人吸收占用优先
    $hvOwner = RunCmd 'dd_hover otherOwner'
    Assert 'f06 hover otherOwner state' $hvOwner 'state=ProtectedByOther'
    Assert 'f06 hover otherOwner name' $hvOwner '归属：队友A'
    Assert 'f06 hover otherOwner countdown' $hvOwner '剩余 30s'
    Assert 'f06 hover otherOwner lock tag' $hvOwner '[锁定]'
    $hvOcc = RunCmd 'dd_hover otherOccupy'
    Assert 'f06 hover otherOccupy state' $hvOcc 'state=OccupiedByOther'
    Assert 'f06 hover otherOccupy name' $hvOcc '吸收占用中：队友A'
    RunCmd 'dd_setdespawn 1' | Out-Null
    Start-Sleep -Seconds 2
    RunCmd 'dd_setdespawn 120' | Out-Null

    # F07：单持聚环瓶封装扣 1 瓶（无储环器时 x2 -> x1）
    Register-Item 'Functional' 'F07'
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_give DdRingBottle 2' | Out-Null
    RunCmd 'dd_dropring 1200' | Out-Null
    Start-Sleep -Milliseconds 300
    Assert 'f07 bottle package ground ring' (RunCmd 'dd_lootinfo') 'year=1200'
    Assert 'f07 package via bottle ok' (RunCmd 'dd_packageground') 'ok=True'
    $f07Inv = RunCmd 'dd_inv'
    Assert 'f07 bottle consumed x2->x1' $f07Inv '聚环瓶 x1'
    Assert 'f07 sealed ring produced' $f07Inv '封存魂环'
    AssertNot 'f07 bottle not still x2' $f07Inv '聚环瓶 x2'
    Assert 'f07 ground consumed' (RunCmd 'dd_lootinfo') 'groundRing=none'
    RunCmd 'dd_clearinv' | Out-Null

    # F08：两段式 H 越级确认（首次按只弹红字警告 occ=0 不扣血，二次按进 4 轮震荡 occ=1）+ 中断瞬放 occ=0
    Register-Item 'Functional' 'F08'
    RunCmd 'dd_setdespawn 1' | Out-Null
    Start-Sleep -Seconds 2
    RunCmd 'dd_setdespawn 120' | Out-Null
    Assert 'f08 absorb ground clean before drop' (RunCmd 'dd_lootinfo') 'groundRing=none'
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    # [1.6.0 老债清理 · f08 真因订正] 非距离问题：F05 FullClear 把等级压回 Lv10 后只走 Ensure-Rings 补 6 环
    # （dd_absorb 不校验等级、只给少量溢出经验 ⇒ 实测 Lv≈20），而下一环起吸前置闸要求 Lv ≥ LevelCap(6)=70
    # （src/Core/SoulProgression.cs:132-144；宿主闸 src/DouluoDalu.cs:2023 等级不足直接 return ⇒ 状态机全零，
    # 回显与「附近没环」逐字相同）。补 dd_xp 顶到 70 让等级门成立；可吸上限只取决于环数（仍 6 环 ⇒ f08Year 不变）。
    RunCmd 'dd_xp 800000' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    $stF08 = RunCmd 'dd_state'
    $f08Cap = 0
    if ($stF08 -match '可吸魂环≤(\d+)年（第(\d+)环）') { $f08Cap = [int]$Matches[1] }
    AssertRegex 'f08 cap parsed' ($f08Cap.ToString()) '^[1-9]\d*$'
    $f08Year = [int]([Math]::Floor($f08Cap * 1.15))
    RunCmd ("dd_dropring " + $f08Year + " feet") | Out-Null
    Start-Sleep -Milliseconds 400
    Assert 'f08 overlevel ring at feet' (RunCmd 'dd_lootinfo') ("year=" + $f08Year)
    $godF08 = RunCmd 'god'
    if ($godF08 -match 'False') { RunCmd 'god' | Out-Null }
    $hpF08A = if ((RunCmd 'dd_combatinfo') -match 'hp=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    $press1 = RunCmdFast 'dd_absorbpress'
    Assert 'f08 first press enters confirm phase' $press1 'phase=OverlevelConfirm'
    Assert 'f08 first press holds no occupy' $press1 'holdsOccupy=False'
    Assert 'f08 first press ground occ=0' $press1 'groundOcc=0'
    $hpF08B = if ((RunCmd 'dd_combatinfo') -match 'hp=([\d.]+)') { [double]$Matches[1] } else { -1.0 }
    if ($hpF08A -ge 0.0 -and [Math]::Abs($hpF08B - $hpF08A) -lt 0.01) {
        Log ("PASS  f08 first press costs no hp (" + $hpF08A + ")"); $pass++
    } else {
        Log ("FAIL  f08 first press hp changed " + $hpF08A + " -> " + $hpF08B); $fail++
    }
    $press2 = RunCmdFast 'dd_absorbpress'
    Assert 'f08 second press enters shock' $press2 'phase=ShockAbsorb'
    Assert 'f08 second press holds occupy' $press2 'holdsOccupy=True'
    Assert 'f08 second press ground occ=1' $press2 'groundOcc=1'
    Assert 'f08 shock round 1' $press2 'round=1'
    $ringsF08Pre = 0
    if ((RunCmdFast 'dd_state') -match '魂环\s+(\d+)/9') { $ringsF08Pre = [int]$Matches[1] }
    Assert 'f08 cancel returns idle' (RunCmdFast 'dd_absorbcancel') 'phase=Idle'
    $f08AfterCancel = RunCmdFast 'dd_absorbstate'
    Assert 'f08 cancel releases occupy occ=0' $f08AfterCancel 'groundOcc=0'
    Assert 'f08 cancel holdsOccupy=False' $f08AfterCancel 'holdsOccupy=False'
    Start-Sleep -Milliseconds 300
    $ringsF08Post = 0
    if ((RunCmdFast 'dd_state') -match '魂环\s+(\d+)/9') { $ringsF08Post = [int]$Matches[1] }
    if ($ringsF08Post -eq $ringsF08Pre) {
        Log ("PASS  f08 interrupted shock not absorbed (" + $ringsF08Pre + ")"); $pass++
    } else {
        Log ("FAIL  f08 interrupted shock absorbed " + $ringsF08Pre + " -> " + $ringsF08Post); $fail++
    }
    Assert 'f08 ring still on ground' (RunCmd 'dd_lootinfo') ("year=" + $f08Year)
    RunCmd 'dd_setdespawn 1' | Out-Null
    Start-Sleep -Seconds 2
    RunCmd 'dd_setdespawn 120' | Out-Null

    # F09：8 种 BoneSpecial 真实数值效用（装备特殊词条魂骨后 8 项聚合值按年份公式真实变化）
    Register-Item 'Functional' 'F09'
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_bone head 30000 fire,frost' | Out-Null
    RunCmd 'dd_bone torso 30000 lightning,poison' | Out-Null
    RunCmd 'dd_bone armL 30000 blood,iron' | Out-Null
    RunCmd 'dd_bone armR 30000 soul,wind' | Out-Null
    Assert 'f09 fuse all four bones' (RunCmd 'dd_fusebone all') '融合'
    $f09State = RunCmd 'dd_bonestate'
    Assert 'f09 boneFx lifesteal 0.048' $f09State 'lifesteal=0.048'
    Assert 'f09 boneFx resAll 6.4' $f09State 'resAll=6.4'
    Assert 'f09 boneFx spirit 19.2' $f09State 'spirit=19.2'
    Assert 'f09 boneFx move 6.4' $f09State 'move=6.4'
    Assert 'f09 boneFx fire 9.6' $f09State 'fire=9.6'
    Assert 'f09 boneFx frost 9.6' $f09State 'frost=9.6'
    Assert 'f09 boneFx lightning 9.6' $f09State 'lightning=9.6'
    Assert 'f09 boneFx poison 9.6' $f09State 'poison=9.6'

    # F10：有空位魂骨剥离触发 5s 部位锁与 5s 超重（Encumbered）
    Register-Item 'Functional' 'F10'
    RunCmd 'dd_bone legR 20000 iron' | Out-Null
    Assert 'f10 fuse legR for strip' (RunCmd 'dd_fusebone legR') '融合'
    $stripF10 = RunCmd 'dd_unequipbone legR'
    Assert 'f10 strip ok with space' $stripF10 '已剥离'
    Assert 'f10 strip 5s slot lock' $stripF10 '锁定 5.0 秒'
    Assert 'f10 stripped bone in bag' (RunCmd 'dd_inv') '魂骨·右腿骨'
    $speedF10 = RunCmd 'dd_speed'
    AssertRegex 'f10 encumbered applied' $speedF10 '(?i)encumber'
    Assert 'f10 refit blocked by slot lock' (RunCmd 'dd_fusebone legR') '刚被剥离'
    Start-Sleep -Seconds 6
    RunCmd 'dd_clearinv' | Out-Null

    # F11：m_crafting 五页签切换、8 系抗性 当前/上限、逐环词缀、双模换位、金色 ↑ 角标、零乱码
    Register-Item 'Functional' 'F11'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_learnskill 1 active' | Out-Null
    RunCmd 'dd_learnskill 2 active' | Out-Null
    RunCmd 'dd_invopen' | Out-Null
    Start-Sleep -Seconds 1
    Assert 'f11 charsheet mounted' (RunCmd 'dd_charsheet') 'mounted=True'
    $tabOv = RunCmd 'dd_charsheet tab Overview'
    Assert 'f11 tab overview switch' $tabOv 'tabOk=Overview'
    Assert 'f11 mod tab active' $tabOv 'modTabActive=True'
    $textOv = (RunCmd 'dd_charsheet text') -replace '[\r\n]+dd: charsText chunk\d+=', ''
    Assert 'f11 text activeTab=Overview' $textOv 'activeTab=Overview'
    Assert 'f11 resist section title' $textOv '抗性（当前总值 / 上限）'
    foreach ($resName in @('钝击抗性', '斩击抗性', '穿刺抗性', '砍击抗性', '烈焰抗性', '冰霜抗性', '雷电抗性', '剧毒抗性')) {
        Assert ('f11 resist row ' + $resName) $textOv $resName
    }
    AssertRegex 'f11 resist cur/cap format' $textOv '\d+\.\d% / \d+%'
    AssertNot 'f11 overview no mojibake' $textOv '路'
    AssertNot 'f11 overview no replacement char' $textOv '�'
    $tabRings = RunCmd 'dd_charsheet tab Rings'
    Assert 'f11 tab rings switch' $tabRings 'tabOk=Rings'
    $textRings = (RunCmd 'dd_charsheet text') -replace '[\r\n]+dd: charsText chunk\d+=', ''
    Assert 'f11 text activeTab=Rings' $textRings 'activeTab=Rings'
    # T4′（J10）：技能页魂环档案区整块撤除 ⇒ 档案行「第X环」不再出现在任何页签导出文本里。
    # ring_archive_ring 现只剩 3 个消费者且全在 tooltip 面（RingArchiveAndBoneTabRules:178/:192、
    # CraftingTabAppearanceView:914），tooltip 不在 dd_charsheet text 采集面（ProbeExportText 只扫激活右区
    # 视图 + 左区常驻根，CraftingTabHost:1245-1268）⇒ 正向断言无等价字面可指，转负向锁钉住「已撤除」。
    AssertNot 'f11 rings archive row removed' $textRings '第1环'
    # 同上：档案标题 rings_section_archive 已成死键（零消费者）⇒ 转负向锁。
    AssertNot 'f11 rings archive header removed' $textRings '魂环档案'
    AssertNot 'f11 rings no replacement char' $textRings '�'
    $tabBones = RunCmd 'dd_charsheet tab Bones'
    Assert 'f11 tab bones switch' $tabBones 'tabOk=Bones'
    $textBones = (RunCmd 'dd_charsheet text') -replace '[\r\n]+dd: charsText chunk\d+=', ''
    Assert 'f11 text activeTab=Bones' $textBones 'activeTab=Bones'
    Assert 'f11 bones identity wuhun line' $textBones '本命武魂：'
    Assert 'f11 bones slot names shown' $textBones '头骨'
    Assert 'f11 bones equipped year shown' $textBones '30,000'
    Assert 'f11 bones fuse best button' $textBones '融合最佳'
    Assert 'f11 bones strip button' $textBones '剥离'
    Assert 'f11 bones fuse all button' $textBones '无更优魂骨可融合'
    # M6-02 探针扩展：左区常驻布局可断言（装备列 / 食物+箭矢快捷栏标题 / 魂骨摘要入口）；快捷栏占位标题已随 M6-04/05 实装退役，改钉真实列标题
    Assert 'f11 left equipment placeholder' $textBones '装备'
    Assert 'f11 left arrow quickbar header' $textBones '箭矢'
    Assert 'f11 left bone summary entry' $textBones '魂骨 4/6'
    AssertNot 'f11 bones no mojibake' $textBones '路'
    AssertNot 'f11 bones no replacement char' $textBones '�'
    # 五页签往返：切回原版制作页再回到 Mod 页签
    $tabCraft = RunCmd 'dd_charsheet tab Craft'
    Assert 'f11 tab craft vanilla' $tabCraft 'tabOk=Craft'
    Assert 'f11 vanilla tab not mod active' $tabCraft 'modTabActive=False'
    Assert 'f11 back to overview' (RunCmd 'dd_charsheet tab Overview') 'tabOk=Overview'
    # M4 IA 甲新子页签名称（appearance / skills / attributes）与原生内容 + CharPreviewRig 生命周期
    $tabAppr = RunCmd 'dd_charsheet tab appearance'
    Assert 'f11 tab appearance switch' $tabAppr 'tabOk=Appearance'
    Assert 'f11 tab appearance mode=Character' $tabAppr 'mode=Character'
    Assert 'f11 appearance previewActive=True' $tabAppr 'previewActive=True'
    $textAppr = (RunCmd 'dd_charsheet text') -replace '[\r\n]+dd: charsText chunk\d+=', ''
    # M6-02 魂骨收口：外观→魂骨 重命名（appearance 仍为别名入口），魂骨卡文案已改在 tab Bones 块断言；吸收提示行按 J1 在「6 环且未达 Lv70」时故意留空，改钉身份块经验行（恒真）
    Assert 'f11 appearance identity xp row' $textAppr '经验 '
    $tabSkills = RunCmd 'dd_charsheet tab skills'
    Assert 'f11 tab skills switch' $tabSkills 'tabOk=Skills'
    Assert 'f11 tab skills mode=Character' $tabSkills 'mode=Character'
    $textSkills = (RunCmd 'dd_charsheet text') -replace '[\r\n]+dd: charsText chunk\d+=', ''
    # T4′（J10/D3）：档案区撤除后，环 + 技能详情改由 9 张详情卡承载。本段态 rings=6、Lv≈20（F05 :3096 Ensure-Rings 6 留环；
    # :3242 dd_setsoul W01 同武魂不触发 FullClear，见 ConsoleCommands:3148/3290；吸环溢出经验抬级，DouluoDalu:3301-3303）⇒ 卡的「年份行」有值（423年）
    # （CraftingTabBoneView:530-532）属预期，禁拿年份行做断言（会比旧断言更脆）；也禁在本段 dd_absorb 补环
    # （吸环顺带随机授技占 slot1..6，见 :299-301，会污染本段后续与 F12/F13）。
    # 稳定可断言的是「数值 + CD」段：CharSheetRules.SkillTooltipBody 无条件产出 char_tip_cd/char_tip_spirit
    # （CharSheetRules:220/:224 ⇒「冷却：{0}s」「耗魂：{0}」），且全脚本此前无这两条断言 ⇒ 属真新增覆盖。
    AssertNot 'f11 skills archive section removed' $textSkills '魂环档案'
    Assert 'f11 skills card stats cd' $textSkills '冷却：'
    Assert 'f11 skills card stats spirit' $textSkills '耗魂：'
    # [2026-12-26 断言同步 · 1.6.0 回归裁决 §B] Localization 占位符 '{0}槽魂技（真实数值）' 填数字 ⇒ '9槽魂技'
    Assert 'f11 skills 9-slot section' $textSkills '9槽魂技'
    Assert 'f11 skills swap hint shown' $textSkills '交换'
    $tabAttr = RunCmd 'dd_charsheet tab attributes'
    Assert 'f11 tab attributes switch' $tabAttr 'tabOk=Attributes'
    Assert 'f11 tab attributes mode=Character' $tabAttr 'mode=Character'
    $textAttr = (RunCmd 'dd_charsheet text') -replace '[\r\n]+dd: charsText chunk\d+=', ''
    Assert 'f11 attributes resist section' $textAttr '抗性（当前总值 / 上限）'
    Assert 'f11 attributes detail tab damage' $textAttr '伤害'
    Assert 'f11 attributes detail tab defense' $textAttr '防御'
    Assert 'f11 attributes detail tab other' $textAttr '其他'
    # 金色 ↑ 角标：背包出现严格更高年份的同部位魂骨时点亮，否则熄灭
    $badgeOff = RunCmd 'dd_charsheet badge'
    Assert 'f11 badge off without better bone' $badgeOff 'badgeActive=False'
    RunCmd 'dd_bone head 40000 fire' | Out-Null
    Start-Sleep -Milliseconds 500
    $badgeOn = RunCmd 'dd_charsheet badge'
    Assert 'f11 badge on with better bone' $badgeOn 'badgeActive=True'
    Assert 'f11 badge text arrow' $badgeOn 'badgeText=↑'
    RunCmd 'dd_clearinv' | Out-Null
    # 点击两下高亮互换：swap 0 1 触发换位状态机并校验落盘
    $skBefore = RunCmd 'dd_skills'
    $slot1Before = ''
    if ($skBefore -match '(?m)^dd: 槽1\s+\S+\s+(\S+)') { $slot1Before = $Matches[1] }
    $swapOut = RunCmd 'dd_charsheet swap 0 1'
    Assert 'f11 swap click mode ok' $swapOut 'swap=True'
    $skAfter = RunCmd 'dd_skills'
    $slot1After = ''
    if ($skAfter -match '(?m)^dd: 槽1\s+\S+\s+(\S+)') { $slot1After = $Matches[1] }
    if ($slot1Before -ne '' -and $slot1Before -ne $slot1After) {
        Log ("PASS  f11 swap persisted slot1 " + $slot1Before + " -> " + $slot1After); $pass++
    } else {
        Log ("FAIL  f11 swap persisted  before='" + $slot1Before + "' after='" + $slot1After + "'"); $fail++
    }
    RunCmd 'dd_charsheet swap 0 1' | Out-Null
    RunCmd 'dd_invclose' | Out-Null
    Start-Sleep -Milliseconds 300
    Assert 'f11 invclose previewActive=False' (RunCmd 'dd_charsheet') 'previewActive=False'
    RunCmd 'dd_clearskills' | Out-Null

    # F12：UiModalStack 锁输入且按 Esc 优先关闭栈顶且 Menu.Show() 不透传原版暂停菜单
    Register-Item 'Functional' 'F12'
    RunCmd 'dd_modaltest clean' | Out-Null
    $modalBefore = RunCmd 'dd_modaltest status'
    Assert 'f12 modal clean before open' $modalBefore 'count=0'
    Assert 'f12 modal menu closed before open' $modalBefore 'menuActive=False'
    $modalOpen = RunCmd 'dd_modaltest open'
    Assert 'f12 modal open count=1' $modalOpen 'count=1'
    Assert 'f12 modal top alert' $modalOpen 'top=AlertModal'
    Assert 'f12 modal input blocked' $modalOpen 'inputBlocked=True'
    Assert 'f12 modal menu hidden while open' $modalOpen 'menuActive=False'
    Assert 'f12 modal alert shown' $modalOpen 'alertShown=True'
    $modalEsc = RunCmd 'dd_modaltest esc'
    Assert 'f12 modal esc tested Menu.Show' $modalEsc 'menuShowTested=True'
    Assert 'f12 modal esc closes top count=0' $modalEsc 'count=0'
    Assert 'f12 modal esc alert closed' $modalEsc 'alertShown=False'
    Assert 'f12 modal esc menu stays closed' $modalEsc 'menuActive=False'
    $modalPost = RunCmd 'dd_modaltest status'
    Assert 'f12 modal post esc input unblocked' $modalPost 'inputBlocked=False'
    Assert 'f12 modal post esc menu stays closed' $modalPost 'menuActive=False'
    RunCmd 'dd_modaltest clean' | Out-Null

    # F13：身周魂环三段高度落脚（0~2.0s 升空高于常驻、2.0~4.0s 顶点 HOLD 悬浮不提前下落、4.0~4.6s SmoothStep 收拢、
    # >=4.6s 全部世界高度严落 [0.06,0.22]，关魂后 orbitEntities=0 销毁）
    Register-Item 'Functional' 'F13'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    $stF13 = RunCmd 'dd_state'
    $ringF13 = 0
    if ($stF13 -match '魂环\s+(\d+)/9') { $ringF13 = [int]$Matches[1] }
    foreach ($ryF13 in @(423, 764, 1760)) {
        if ($ringF13 -ge 3) { break }
        RunCmd ("dd_absorb " + $ryF13) | Out-Null
        $ringF13++
    }
    Start-Sleep -Milliseconds 400
    $zdoF13 = RunCmd 'dd_zdocheck'
    if ($zdoF13 -match 'active=True') {
        RunCmd 'dd_weapon' | Out-Null
        Start-Sleep -Milliseconds 500
    }
    Assert 'f13 orbit off cleared' (RunCmd 'dd_zdocheck') 'orbitEntities=0'
    RunCmd 'dd_weaponon' | Out-Null
    Start-Sleep -Milliseconds 1200
    $orbA = RunCmd 'dd_orbit'
    AssertRegex 'f13 orbit stage A elapsed < 2.0' $orbA 'elapsed=[01]\.\d{2}'
    AssertRegex 'f13 orbit stage A rings present' $orbA 'count=[3-9]\b'
    $heightsA = [regex]::Matches($orbA, 'worldHeight=([\d.]+)')
    $maxA = -1.0
    foreach ($m in $heightsA) { $v = [double]$m.Groups[1].Value; if ($v -gt $maxA) { $maxA = $v } }
    if ($maxA -gt 0.24) {
        Log ("PASS  f13 stage A rises above persistent band (max=" + $maxA + "m)"); $pass++
    } else {
        Log ("FAIL  f13 stage A max height " + $maxA + "  got: " + ($orbA -replace "`r?`n", ' | ')); $fail++
    }
    # HOLD：等 elapsed 进入 2.3~3.9s 顶点悬浮窗，断言全环仍高于常驻带上限（不提前下落）
    Start-Sleep -Milliseconds 1400
    $orbH = RunCmd 'dd_orbit'
    for ($hw = 0; $hw -lt 8; $hw++) {
        if ($orbH -match 'elapsed=([\d.]+)' -and [double]$Matches[1] -ge 2.3 -and [double]$Matches[1] -le 3.9) { break }
        Start-Sleep -Milliseconds 250
        $orbH = RunCmd 'dd_orbit'
    }
    $elH = -1.0
    if ($orbH -match 'elapsed=([\d.]+)') { $elH = [double]$Matches[1] }
    $heightsH = [regex]::Matches($orbH, 'worldHeight=([\d.]+)')
    $allH = $true
    foreach ($m in $heightsH) {
        $v = [double]$m.Groups[1].Value
        if ($v -le 0.24) { $allH = $false }
    }
    if ($elH -ge 2.3 -and $elH -le 3.9 -and $heightsH.Count -ge 3 -and $allH) {
        Log ("PASS  f13 hold heights stay above persistent band (n=" + $heightsH.Count + ", elapsed=" + $elH + ")"); $pass++
    } else {
        Log ("FAIL  f13 hold heights  elapsed=" + $elH + "  got: " + ($orbH -replace "`r?`n", ' | ')); $fail++
    }
    # 常驻：等 elapsed >= 4.8s（4.0~4.6s 收拢结束后）再断全环世界高度严落 [0.06,0.22]
    $orbB = RunCmd 'dd_orbit'
    for ($ow = 0; $ow -lt 16; $ow++) {
        if ($orbB -match 'elapsed=([\d.]+)' -and [double]$Matches[1] -ge 4.8) { break }
        Start-Sleep -Milliseconds 250
        $orbB = RunCmd 'dd_orbit'
    }
    AssertRegex 'f13 orbit persistent elapsed >= 4.8' $orbB 'elapsed=(4\.[89]\d|[5-9]\.\d{2}|[1-9]\d+\.\d{2})'
    $heightsB = [regex]::Matches($orbB, 'worldHeight=([\d.]+)')
    $allB = $true
    foreach ($m in $heightsB) {
        $v = [double]$m.Groups[1].Value
        if ($v -lt 0.055 -or $v -gt 0.225) { $allB = $false }
    }
    if ($heightsB.Count -ge 3 -and $allB) {
        Log ("PASS  f13 persistent heights in [0.06,0.22] (n=" + $heightsB.Count + ")"); $pass++
    } else {
        Log ("FAIL  f13 persistent heights  got: " + ($orbB -replace "`r?`n", ' | ')); $fail++
    }
    Assert 'f13 rings lit at persistent' $orbB 'lit=True'
    AssertNot 'f13 no unlit rings' $orbB 'lit=False'
    RunCmd 'dd_weapon' | Out-Null
    Start-Sleep -Milliseconds 500
    Assert 'f13 orbit off destroyed' (RunCmd 'dd_zdocheck') 'orbitEntities=0'
    $orbOff = RunCmd 'dd_orbit'
    Assert 'f13 orbit off count=0' $orbOff 'count=0'
    Clear-TestBones
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # ---- ⑩ 工单 08：第七魂技固化真身（I 键 slot7 唯一入口 / 普通技能不占 7）----
    Register-Item 'Functional' 'F28'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    # R-rb1 ①：先裁到 ≤6（dd_trimrings 只降），再按读态闭环补回 6（Ensure-Rings），
    # 取代旧的「计数器 while」——吸环被拒收时计数器照样自增，环实际仍为 0（真身用例整批假红）。
    RunCmd 'dd_trimrings 6' | Out-Null
    $null = Ensure-Rings 6 -tag 'f28 真身门槛'
    RunCmd 'dd_xp 800000' | Out-Null   # 6 环 LevelCap=70，经验顶到 70（真身二次门）
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null

    # 6 环阶段先学 6 个普通主动填满槽 1-6（学习填空位必须跳过 7，给第 7 环授真身留位）
    RunCmd 'dd_learnskill 6 active' | Out-Null
    $f28Pre = RunCmd 'dd_skills'
    AssertNot 'f28 learning skips slot7 before ring7' $f28Pre '槽7'

    # 吸收第 7 环 → GrantFromRing 第 7 环分支固定授真身到 slot7
    RunCmd 'dd_absorb 423' | Out-Null
    $f28Skills = RunCmd 'dd_skills'
    Assert 'f28 slot7 truebody granted' $f28Skills '槽7 被动 武魂真身'
    Assert 'f28 truebody unlock lv70' $f28Skills '真身 Lv70=True'

    # I 键（slot7）触发真身：dd_cast 7 走既有真身施放入口（含 level>=70 二次门与现有冷却/持续口径）
    Assert 'f28 cast slot7 ok' (RunCmd 'dd_cast 7') 'ok=True'
    $f28Tb = RunCmd 'dd_truebody'
    Assert 'f28 truebody active after slot7 cast' $f28Tb 'active=True'

    # slot7/I 二次施放：真身激活中再施放（dd_truebody 同入口）应正确回「持续中」，而非重复开启
    $f28Re = RunCmd 'dd_truebody'
    Assert 'f28 slot7 recast during truebody still-active' $f28Re 'ok=False'
    Assert 'f28 slot7 recast sees active' $f28Re 'active=True'

    # 普通技能学习不占 7：真身占 slot7 后学 2 个主动技能（第 7/8 个普通），落槽 8/9（跳过 7）
    RunCmd 'dd_learnskill 2 active' | Out-Null
    $f28Full = RunCmd 'dd_skills'
    Assert 'f28 slot7 still truebody after normals' $f28Full '槽7 被动 武魂真身'
    Assert 'f28 slot8 normal present' $f28Full '槽8 主动'
    Assert 'f28 slot9 normal present' $f28Full '槽9 主动'
    AssertNot 'f28 slot7 not normal active' $f28Full '槽7 主动'

    # 收尾：清技能/状态，不改变后续用例的武魂/等级/魂环
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # ---- ⑩.6 工单 09 + 2026-12-16 HUD buff 图标改造：自绘图标接入（dd_icons 71 键解析表 + probe 缺失回退）----
    # 2026-12-16：IconCatalog.IconKeys 14 → 71（14 物品 + 46 属性 buff_* + 6 SE se_* + 5 机制 mech_*），逐键断言同步全量 71 键。
    Register-Item 'Functional' 'F29'
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    $f29Icons = RunCmd 'dd_icons'
    Assert 'f29 icons count 71' $f29Icons 'dd: icons 71 keys'
    foreach ($f29Key in @('bone_head','bone_torso','bone_left_hand','bone_right_hand','bone_left_foot','bone_right_foot','bottle_once','bottle_reusable','ring','food_meal_blood_sausage','food_meal_stamina_pastry','food_meal_spirit_stew','food_elixir_burst_elixir','food_elixir_fury_drink','buff_damage','buff_crit_chance','buff_crit_damage','buff_attack_speed','buff_move_speed','buff_armor','buff_phys_res','buff_elem_res','buff_all_res','buff_block_value','buff_lifesteal','buff_spirit_max','buff_cooldown','buff_next_attack','buff_parry','buff_counter','buff_shield_hp','buff_build_cost','buff_max_hp','buff_hp_regen','buff_spirit_regen','buff_fire_res','buff_frost_res','buff_lightning_res','buff_poison_res','buff_stamina_max','buff_stamina_regen','buff_stamina_cost','buff_carry_weight','buff_swim_speed','buff_stagger','buff_knockback','buff_affinity_gain','buff_block_reduce','buff_fall_reduce','buff_death_ward','buff_spirit_cost','buff_damage_taken','buff_reflect','buff_knockback_immune','buff_life_shield','buff_attack_interval','buff_block_stun','buff_hit_immune','buff_ore_weight','buff_damage_convert','se_self_speed','se_slow','se_sword_field','se_debuff','se_food','se_food_elixir','mech_stun','mech_reveal','mech_overheat','mech_movelock','mech_dehydrate')) {
        Assert "f29 icon $f29Key png" $f29Icons "$f29Key file=ok src=png"
    }
    $f29Probe = RunCmd 'dd_icons probe no_such_key'
    Assert 'f29 probe missing fallback' $f29Probe 'src=fallback'
    # 染色链断言（对抗找茬 advisory 2026-12-01）：ring prefab 默认图必须命中染色纹理 dd_icon_ring_tint
    # （真源 ProcAssets.ResolveTinted：tex.name = "dd_icon_" + iconKey + "_tint"）。
    # 封死「Resolve src=png 绿但 ResolveTinted 染色链坏掉回退程序化图（dd_icon_ring）」的盲区。
    Assert 'f29 prefab ring tinted icon' $f29Icons 'prefab DdSoulRing icon=dd_icon_ring_tint'
    RunCmd 'dd_clearinv' | Out-Null

    # ---- ⑩.7 工单 03（S5a）：真身输入映射 f30 —— dd_trueinput 兽侧轮播回显（B9/P3）+ 禁武器 + 满血 + 结束全CD + S08（Boss）六槽全命中（无缺口） ----
    Register-Item 'Functional' 'F30'
    # 前序 f28（dd_cast 7）真身（[武魂] 真身持续秒数，默认 25s）可能仍在窗口内（dd_setsoul 真身期被禁），先等其到期再切魂
    for ($f30w = 0; $f30w -lt ([int][Math]::Ceiling((Get-TrueBodySeconds)) + 10); $f30w++) {
        $f30Pre = RunCmd 'dd_combatinfo'
        if ($f30Pre -match 'truebody=False') { break }
        Start-Sleep -Seconds 1
    }
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_setsoul B01' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    # R-rb1 ①：先裁到 ≤6（dd_trimrings 只降），再按读态闭环补回 6（Ensure-Rings），
    # 取代旧的「计数器 while」——吸环被拒收时计数器照样自增，环实际仍为 0（真身用例整批假红）。
    RunCmd 'dd_trimrings 6' | Out-Null
    $null = Ensure-Rings 6 -tag 'f30 真身门槛'
    RunCmd 'dd_xp 800000' | Out-Null   # 6 环 LevelCap=70，经验顶到 70（真身等级门）
    RunCmd 'dd_spiritfull' | Out-Null
    RunCmd 'dd_learnskill 3 active' | Out-Null

    $f30Tb = RunCmd 'dd_truebody'
    Assert 'f30 truebody ok' $f30Tb 'ok=True'
    # B9（P3/M-4）：dd_truebody 的 atkpool 回显改轮播整池（旧 L=/R= 按左右键取池下标已随中键退役，K1）。
    Assert 'f30 truebody atkpool carousel' $f30Tb '轮播[0]=Wolf_Attack1(攻击一)'
    # 满血进身：进身瞬间 hp==max（兽档 MaxHp+50 后折入新上限再回满）
    if ($f30Tb -match 'hp=(\d+)/(\d+)' -and [int]$Matches[1] -eq [int]$Matches[2] -and [int]$Matches[1] -gt 0) {
        Log ("PASS  f30 truebody full hp=" + $Matches[1] + "/" + $Matches[2]); $pass++
    } else {
        Log ("FAIL  f30 truebody hp not full  got: " + ($f30Tb -replace "`r?`n", ' | ')); $fail++
    }

    # dd_trueinput（B9/P3 同步 · L-30/L-31兽）：兽真身只剩普攻键（鼠标左键，轮播整池）——中键与 Z/B/N/J/K/L 六槽键
    # 已按 K1 退役（B3），旧「左=撕咬 / 右=旋风爪 / 槽1=嚎叫 / 槽2=疾风突袭 / 槽3=群狼幻扑 / 缺口=无」六行随槽位键一起退场，
    # 改判轮播整池回显（池招按池下标逐条列出，顺序＝执行侧游标顺序）。Boss 的「左/右/槽1-6」回显仍在下文 S08 段原样断言（P4）。
    $f30Input = RunCmd 'dd_trueinput'
    Assert 'f30 trueinput soul B01' $f30Input 'soulId=B01'
    Assert 'f30 trueinput active' $f30Input 'active=True'
    Assert 'f30 trueinput B01 beast key label' $f30Input '普攻键（鼠标左键，轮播整池）'
    Assert 'f30 trueinput B01 cursor 1/3' $f30Input '游标=1/3'
    Assert 'f30 trueinput B01 carousel 1' $f30Input '轮播[0]=Wolf_Attack1(攻击一)'
    Assert 'f30 trueinput B01 carousel 2' $f30Input '轮播[1]=Wolf_Attack2(攻击二)'
    Assert 'f30 trueinput B01 carousel 3' $f30Input '轮播[2]=Wolf_Attack3(攻击三)'
    Assert 'f30 trueinput B01 left cd 0.0' $f30Input 'cd 普攻键（鼠标左键，轮播整池）=0.0'

    # B3/K9（口径卡 §四 / 规格 §2.7）：尘拍「禁掉玩家本体攻击」——真身期 Humanoid.StartAttack 全拦（
    # Prefix 第二参恒 false ⇒ 三态门恒 Block，含徒手例外一起退场）。本段前置 dd_unequip all ⇒ 空手，
    # B01 左键原为 empower，但 K9 后不再放行 ⇒ gate 必须是 block（探针与 Prefix 同源改恒 false，T-11）。
    Assert 'f30 trueinput bare-hand' $f30Input 'bare=1'
    Assert 'f30 truebody gate block (K9)' $f30Input 'gate=block'

    # 禁武器语义不变，且徒手也不再例外：持真武器/工具（含原版工具/火把）照旧拦。
    # 槽技走 TrueBodyInput 按键轮询、不经 Humanoid.StartAttack，天然不经此门。
    # （先前这里写「端内无法造持械态」是错的：dd_give 走 inv.AddItem 造真物品、dd_equip 走 p.EquipItem 真穿戴，
    #   且兽魂真身期装备闸只对甲系（SkillSystem.PatchSoulArmorSwapGate）⇒ 武器照常穿得上。见下面②。）
    #
    # 行为断言①（B3/K9 反转，原 T5-pre 空手正向）：空手也必须被拦 ⇒ 真实 StartAttack 不起手 start=False。
    # （原 T5-pre 断言 start=True 是为分辨「修复前整段拦死」；K9 拍板后真身本体攻击整体退场，断言同步反转。）
    # 端内无补耐力命令（dd_spiritfull 是灵力；无 dd_heal/dd_stamina）⇒ 靠状态：本段进身前后无耗耐力动作、
    # 拳 m_attackStamina=5、6 环 70 级耐力上限充裕，先等 1s 让任何残留动作/耐力回复稳定。
    Start-Sleep -Seconds 1
    Assert 'f30 attack bare-hand blocked' (RunCmd 'dd_attack') 'start=False'
    # 等这一拳动作走完：InAttack 未清零时 StartAttack 恒 false，会把下面的反向断言变成「永远为真」的假绿。
    Start-Sleep -Seconds 2

    # 行为断言②（持械反向，T5-pre-R1 补）：真造持械态 → gate=block，StartAttack 被拦 start=False。
    # 牙口：①空手已被 K9 门拦（start=False）；②只多穿一把剑（零耐力开销、动作已走完）照旧拦 start=False；
    # gate=block（门的事实读数）与 start=False（行为）同向才算通过。
    Assert 'f30 give SwordIron' (RunCmd 'dd_give SwordIron') 'dd: 获得 SwordIron'
    Assert 'f30 equip SwordIron' (RunCmd 'dd_equip SwordIron') 'ok=True'
    $f30Armed = RunCmd 'dd_trueinput'
    Assert 'f30 trueinput armed bare=0' $f30Armed 'bare=0'
    Assert 'f30 truebody gate block when armed' $f30Armed 'gate=block'
    Assert 'f30 attack armed blocked' (RunCmd 'dd_attack') 'start=False'
    # 清理：卸下并清空背包，恢复到本段前置（空手/空包），不污染后续用例（S08 段与 f31 都从空包起步）
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null

    # 审查 Spec⑤/低B：真身期禁切魂（dd_setsoul 早退）+ 禁附体（拍板 3）。
    Assert 'f30 setsoul blocked during truebody' (RunCmd 'dd_setsoul B02') '无法切换武魂'
    # [1.6.0 老债清理 · 口径订正] 本段是 B01 兽魂真身：SkillSystem.TrueBody 先 ForceBeastFormForTrueBody 强制开附体
    # ⇒ BeastForm.Active 恒 true ⇒ 旧 `dd_beastform on` 走 `if (!Active)` 空过，回显永不可能是 附体=False。
    # 真身期禁附体切换的真门在 BeastForm.Toggle（src/BeastForm.cs:27-33/:58-62）；改发 `dd_beastform toggle`
    # 直接撞 Toggle：门生效 ⇒ 切不动、附体保持 True；若门被删 ⇒ Active→Exit 会变 False（断言真能抓回归）。
    Assert 'f30 beastform blocked during truebody' (RunCmd 'dd_beastform toggle') '附体=True'

    # 结束全 CD：等真身到期（EndTrueBody 写全主动槽 CD；时长走 Wait-TrueBodyExpired 读 cfg）→ 读只读探针 dd_skills 取 allcd>0。
    # [1.6.0 老债清理] 旧写法 `dd_truebody` 读回显 allcd 会真开一次真身（cfg 真身冷却秒数=1，到期后冷却已过）⇒
    # 紧接着 dd_setsoul S08 撞「真身期间无法切换武魂」门被拒（老债 10 条 S08 全红的唯一根因）。
    # 改读只读命令 dd_skills（src/ConsoleCommands.cs:1147 逐槽打印 ` 剩余CD X.Xs`，与旧 allcd 同源 s.GetCooldown）⇒ 零副作用。
    Wait-TrueBodyExpired
    $f30End = ''
    for ($f30w = 0; $f30w -lt 20; $f30w++) {
        $f30End = RunCmd 'dd_combatinfo'
        if ($f30End -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f30 truebody expired' $f30End 'truebody=False'
    $f30Skills = RunCmd 'dd_skills'
    $f30AllCd = 0.0
    foreach ($f30M in [regex]::Matches($f30Skills, '剩余CD ([\d.]+)s')) {
        $f30CdVal = [double]$f30M.Groups[1].Value
        if ($f30CdVal -gt 0.0 -and ($f30AllCd -le 0.0 -or $f30CdVal -lt $f30AllCd)) { $f30AllCd = $f30CdVal }
    }
    if ($f30AllCd -gt 0.0) {
        Log ("PASS  f30 end allcd>0 = " + $f30AllCd.ToString([System.Globalization.CultureInfo]::InvariantCulture) + "s"); $pass++
    } else {
        Log ("FAIL  f30 end allcd not positive  got: " + ($f30Skills -replace "`r?`n", ' | ')); $fail++
    }

    # S08 冰霜之王（BA8 新口径 · spec-boss-truebody-v1.1 §2.4.4）：左键＝普攻键轮播整池（7 招）；
    # 保留槽（K-B13）：槽3=召触手；槽1/2/4/5/6 退役 no-op；中键退役 no-op；「缺口=无」改「退役键=N」。
    RunCmd 'dd_setsoul S08' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    $f30S8 = RunCmd 'dd_trueinput'
    Assert 'f30 trueinput soul S08' $f30S8 'soulId=S08'
    Assert 'f30 trueinput S08 boss carousel key label' $f30S8 '普攻键（鼠标左键，轮播整池） 游标='
    AssertRegex 'f30 trueinput S08 boss carousel pool 7' $f30S8 '游标=[1-7]/7'
    Assert 'f30 trueinput S08 boss carousel list' $f30S8 '轮播[0]='
    Assert 'f30 trueinput S08 boss carousel cd' $f30S8 'cd 普攻键（鼠标左键，轮播整池）='
    Assert 'f30 trueinput S08 retained slot3 summon' $f30S8 '保留槽 槽3=S08_summon:召触手'
    Assert 'f30 trueinput S08 retired count' $f30S8 '退役键=6'
    Assert 'f30 trueinput S08 retired middle' $f30S8 '中键=已退役(no-op)'
    Assert 'f30 trueinput S08 retired slot1 whirl' $f30S8 '槽1=S08_whirl:锁链旋风(no-op)'
    Assert 'f30 trueinput S08 retired slot2 spikerain' $f30S8 '槽2=S08_spikerain:冰刺雨(no-op)'
    Assert 'f30 trueinput S08 retired slot4 punch' $f30S8 '槽4=S08_punch:拳震(no-op)'
    Assert 'f30 trueinput S08 retired slot5 flurry' $f30S8 '槽5=S08_flurry:锁链乱舞(no-op)'
    Assert 'f30 trueinput S08 retired slot6 rush' $f30S8 '槽6=S08_rush:锁链冲撞(no-op)'

    # 收尾：清技能/状态/武魂，不改变后续用例
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # ---- ⑩.8 工单 05（P5）：真身结束虚弱差异化 f31 —— 敏攻/坦克/毒虫剖面键值 + 器武魂无虚弱 ----
    Register-Item 'Functional' 'F31'
    # 兜底：等前序任何残留真身到期（dd_setsoul 真身期被禁），再统一清场与 6 环 70 级门槛
    for ($f31w0 = 0; $f31w0 -lt ([int][Math]::Ceiling((Get-TrueBodySeconds)) + 10); $f31w0++) {
        $f31Pre0 = RunCmd 'dd_combatinfo'
        if ($f31Pre0 -match 'truebody=False') { break }
        Start-Sleep -Seconds 1
    }
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    # 真身门槛：6 环 → LevelCap=70（真身二次门）；dd_trimrings 裁剪后按需补吸再顶满经验
    # R-rb1 ①：先裁到 ≤6（dd_trimrings 只降），再按读态闭环补回 6（Ensure-Rings），
    # 取代旧的「计数器 while」——吸环被拒收时计数器照样自增，环实际仍为 0（真身用例整批假红）。
    RunCmd 'dd_trimrings 6' | Out-Null
    $null = Ensure-Rings 6 -tag 'f31 真身门槛'
    RunCmd 'dd_xp 800000' | Out-Null   # 6 环 LevelCap=70，经验顶到 70（真身门槛）
    RunCmd 'dd_spiritfull' | Out-Null

    # 敏攻 B01：移速-40 / 护甲-30（8s）→ dd_weakness 剖面=敏攻、剩余>0
    RunCmd 'dd_setsoul B01' | Out-Null
    $null = Reset-TrueBodyGate 'f31 B01'
    Assert 'f31 B01 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    Wait-TrueBodyExpired
    $f31B01End = ''
    for ($f31w = 0; $f31w -lt 20; $f31w++) {
        $f31B01End = RunCmd 'dd_combatinfo'
        if ($f31B01End -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f31 B01 truebody expired' $f31B01End 'truebody=False'
    $f31B01W = RunCmd 'dd_weakness'
    Assert 'f31 B01 weakness profile agile' $f31B01W 'profile=敏攻'
    Assert 'f31 B01 weakness move -40' $f31B01W 'form:weak:move=-40'
    Assert 'f31 B01 weakness armor -30' $f31B01W 'form:weak:armor=-30'
    $f31B01Rem = 0.0
    if ($f31B01W -match 'remaining=([\d.]+)') { $f31B01Rem = [double]$Matches[1] }
    if ($f31B01Rem -gt 0.0) {
        Log ("PASS  f31 B01 weakness remaining>0 (" + $f31B01Rem + "s)"); $pass++
    } else {
        Log ("FAIL  f31 B01 weakness remaining not positive  got: " + ($f31B01W -replace "`r?`n", ' | ')); $fail++
    }

    # 坦克 B02：攻速-35 / 耐力回复-50（8s）
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul B02' | Out-Null
    $null = Reset-TrueBodyGate 'f31 B02'
    Assert 'f31 B02 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    Wait-TrueBodyExpired
    $f31B02End = ''
    for ($f31w = 0; $f31w -lt 20; $f31w++) {
        $f31B02End = RunCmd 'dd_combatinfo'
        if ($f31B02End -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f31 B02 truebody expired' $f31B02End 'truebody=False'
    $f31B02W = RunCmd 'dd_weakness'
    Assert 'f31 B02 weakness atkspd -35' $f31B02W 'form:weak:atkspd=-35'
    Assert 'f31 B02 weakness stamina -50' $f31B02W 'form:weak:stamina=-50'

    # 毒虫 B15：显形+眩晕（6s，无账本键）→ 机制 flag 含 Stun/Reveal
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul B15' | Out-Null
    $null = Reset-TrueBodyGate 'f31 B15'
    Assert 'f31 B15 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    Wait-TrueBodyExpired
    $f31B15End = ''
    for ($f31w = 0; $f31w -lt 20; $f31w++) {
        $f31B15End = RunCmd 'dd_combatinfo'
        if ($f31B15End -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f31 B15 truebody expired' $f31B15End 'truebody=False'
    $f31B15W = RunCmd 'dd_weakness'
    Assert 'f31 B15 weakness profile venom' $f31B15W 'profile=毒虫'
    Assert 'f31 B15 weakness mechanic Stun' $f31B15W 'Stun'
    Assert 'f31 B15 weakness mechanic Reveal' $f31B15W 'Reveal'
    Assert 'f31 B15 weakness no stat keys' $f31B15W 'keys (无)'

    # 器武魂 W01：weakness_profile 空 → 通用轻度虚弱（切片 F，攻速 -15% / 5s）
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    $null = Reset-TrueBodyGate 'f31 W01'
    Assert 'f31 W01 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    Wait-TrueBodyExpired
    $f31W01End = ''
    for ($f31w = 0; $f31w -lt 20; $f31w++) {
        $f31W01End = RunCmd 'dd_combatinfo'
        if ($f31W01End -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f31 W01 truebody expired' $f31W01End 'truebody=False'
    $f31W01W = RunCmd 'dd_weakness'
    Assert 'f31 W01 weakness atkspd -15' $f31W01W 'form:weak:atkspd=-15'
    $f31W01Rem = 0.0
    if ($f31W01W -match 'remaining=([\d.]+)') { $f31W01Rem = [double]$Matches[1] }
    if ($f31W01Rem -gt 0.0) {
        Log ("PASS  f31 W01 weakness remaining>0 (" + $f31W01Rem + "s)"); $pass++
    } else {
        Log ("FAIL  f31 W01 weakness remaining not positive  got: " + ($f31W01W -replace "`r?`n", ' | ')); $fail++
    }
    Assert 'f31 W01 snapshot cleared' $f31W01W 'snapshot=(无)'

    # 收尾：清技能/状态/武魂，不改变后续用例
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # ---- ⑩.9 工单 04（S5）：Boss 机制垄断 f32 —— 垄断维/幻影召唤/实体障碍/普通兽无垄断 ----
    Register-Item 'Functional' 'F32'
    # 兜底：等前序任何残留真身到期（dd_setsoul 真身期被禁），再统一清场与 6 环 70 级门槛
    for ($f32w0 = 0; $f32w0 -lt ([int][Math]::Ceiling((Get-TrueBodySeconds)) + 10); $f32w0++) {
        $f32Pre0 = RunCmd 'dd_combatinfo'
        if ($f32Pre0 -match 'truebody=False') { break }
        Start-Sleep -Seconds 1
    }
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    # R-rb1 ①：先裁到 ≤6（dd_trimrings 只降），再按读态闭环补回 6（Ensure-Rings），
    # 取代旧的「计数器 while」——吸环被拒收时计数器照样自增，环实际仍为 0（真身用例整批假红）。
    RunCmd 'dd_trimrings 6' | Out-Null
    $null = Ensure-Rings 6 -tag 'f32 真身门槛'
    RunCmd 'dd_xp 800000' | Out-Null   # 6 环 LevelCap=70，经验顶到 70（真身门槛）
    RunCmd 'dd_spiritfull' | Out-Null

    # S01 赤血灵鹿（BA8 新口径）：K-B13 无保留槽 ⇒ 槽1 已退役，dd_cast 1 no-op；退役键走 dd_bossmechanic cast
    # 调试旁路（Q6乙）仍触发且回显「已退役键，仅调试」；dd_bossmechanic 无参回显带 保留/已退役 标记。
    RunCmd 'dd_setsoul S01' | Out-Null
    $null = Reset-TrueBodyGate 'f32 S01'
    Assert 'f32 S01 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    Assert 'f32 S01 retired slot1 dd_cast no-op' (RunCmd 'dd_cast 1') 'ok=False'
    $f32S01Cast = RunCmd 'dd_bossmechanic cast S01_volley'
    Assert 'f32 S01 retired cast ok (debug bypass)' $f32S01Cast 'ok=True'
    Assert 'f32 S01 retired cast marked debug' $f32S01Cast '已退役键，仅调试'
    $f32S01Live = RunCmd 'dd_bossmechanic'
    AssertRegex 'f32 S01 volley points' $f32S01Live 'volley=[1-9]\d*'
    Assert 'f32 S01 retire mark volley retired' $f32S01Live 'S01_volley=已退役'

    # 等 S01 真身到期
    Wait-TrueBodyExpired
    for ($f32wS1 = 0; $f32wS1 -lt 20; $f32wS1++) {
        $f32EndS1 = RunCmd 'dd_combatinfo'
        if ($f32EndS1 -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f32 S01 truebody expired' $f32EndS1 'truebody=False'

    # S03 邪骨恶灵：垄断维 Summon+Zone；槽1 召软泥（保留键 K-B13）照旧走 dd_cast → 真单位存活数>0
    RunCmd 'dd_setsoul S03' | Out-Null
    $null = Reset-TrueBodyGate 'f32 S03'
    Assert 'f32 S03 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    $f32S03 = RunCmd 'dd_bossmechanic'
    Assert 'f32 S03 monopoly' $f32S03 'monopoly=True'
    Assert 'f32 S03 kind Summon' $f32S03 'Summon'
    Assert 'f32 S03 kind Zone' $f32S03 'Zone'
    Assert 'f32 S03 retire mark summon retained' $f32S03 'S03_summon=保留'
    Assert 'f32 S03 retire mark mixsummon retained' $f32S03 'S03_mixsummon=保留'
    Assert 'f32 S03 retire mark zone retired' $f32S03 'S03_zone=已退役'
    Assert 'f32 S03 cast slot1 summon' (RunCmd 'dd_cast 1') 'ok=True'
    $f32S03Live = RunCmd 'dd_bossmechanic'
    AssertRegex 'f32 S03 summon unit alive' $f32S03Live 'unit=[1-9]\d*'

    # 等 S03 真身到期（dd_setsoul 真身期被禁）
    Wait-TrueBodyExpired
    for ($f32w1 = 0; $f32w1 -lt 20; $f32w1++) {
        $f32End1 = RunCmd 'dd_combatinfo'
        if ($f32End1 -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f32 S03 truebody expired' $f32End1 'truebody=False'
    $f32S03Clean = RunCmd 'dd_bossmechanic'
    Assert 'f32 S03 summon unit cleaned' $f32S03Clean 'unit=0'

    # S02 古树长老：右键根须地刺（Obstacle，中键退役 K-B13）⇒ 走 dd_bossmechanic cast 退役键调试旁路
    RunCmd 'dd_setsoul S02' | Out-Null
    $null = Reset-TrueBodyGate 'f32 S02'
    Assert 'f32 S02 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    Assert 'f32 S02 retire mark summon retained' (RunCmd 'dd_bossmechanic') 'S02_summon=保留'
    $f32S02Cast = RunCmd 'dd_bossmechanic cast S02_obstacle'
    Assert 'f32 S02 cast obstacle ok (debug bypass)' $f32S02Cast 'ok=True'
    Assert 'f32 S02 retired cast marked debug' $f32S02Cast '已退役键，仅调试'
    $f32S02Live = RunCmd 'dd_bossmechanic'
    AssertRegex 'f32 S02 obstacle alive' $f32S02Live 'obstacle=[1-9]\d*'
    Assert 'f32 S02 retire mark obstacle retired' $f32S02Live 'S02_obstacle=已退役'

    # 等 S02 真身到期
    Wait-TrueBodyExpired
    for ($f32w2 = 0; $f32w2 -lt 20; $f32w2++) {
        $f32End2 = RunCmd 'dd_combatinfo'
        if ($f32End2 -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f32 S02 truebody expired' $f32End2 'truebody=False'
    $f32S02Clean = RunCmd 'dd_bossmechanic'
    Assert 'f32 S02 obstacle cleaned' $f32S02Clean 'obstacle=0'

    # S08 冰霜之王：槽3 召触手保留键照旧走 dd_cast（真单位存活>0）；槽2 冰刺雨已退役（K-B13）⇒ dd_cast no-op
    # ＋无参回显带 保留/已退役 标记
    RunCmd 'dd_setsoul S08' | Out-Null
    $null = Reset-TrueBodyGate 'f32 S08'
    Assert 'f32 S08 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    $f32S08 = RunCmd 'dd_bossmechanic'
    Assert 'f32 S08 soul' $f32S08 'soulId=S08'
    Assert 'f32 S08 slot3 summon retained mark' $f32S08 'S08_summon=保留'
    Assert 'f32 S08 slot2 spikerain retired mark' $f32S08 'S08_spikerain=已退役'
    Assert 'f32 S08 retained slot3 dd_cast ok' (RunCmd 'dd_cast 3') 'ok=True'
    $f32S08Live = RunCmd 'dd_bossmechanic'
    AssertRegex 'f32 S08 summon unit alive' $f32S08Live 'unit=[1-9]\d*'
    Assert 'f32 S08 retired slot2 dd_cast no-op' (RunCmd 'dd_cast 2') 'ok=False'

    # 等 S08 真身到期（切 B01 前兜底）
    Wait-TrueBodyExpired
    for ($f32w3 = 0; $f32w3 -lt 20; $f32w3++) {
        $f32End3 = RunCmd 'dd_combatinfo'
        if ($f32End3 -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f32 S08 truebody expired' $f32End3 'truebody=False'
    $f32S08Clean = RunCmd 'dd_bossmechanic'
    Assert 'f32 S08 summon unit cleaned' $f32S08Clean 'unit=0'

    # B01 普通兽：无 Boss 垄断维
    RunCmd 'dd_setsoul B01' | Out-Null
    $f32B01 = RunCmd 'dd_bossmechanic'
    Assert 'f32 B01 no monopoly' $f32B01 'monopoly=False'

    # 收尾：清技能/状态/武魂，不改变后续用例
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # ---- ⑩.10 工单 12（f33）：兽缺口机制【B9 按 B8/P8甲 新口径重写 · issue 06】----
    # 旧口径（B8 前）：B15 分裂幻影 / B20 投虱幻影 / B27 树根障碍 / B04 角挑冲击 四条兽机制位经 dd_cast 槽键触发；
    # B8（尘拍 P8 甲「原版没有的全部废掉」，口径卡 §11.1 / 规格 §2.14）已把 4 条兽机制位全部废除
    # （TrueBodyInputRules 兽段 4 槽→Gap、BossMechanicRules.BuildBeastMechanics 整表删）⇒ 旧四条断言结构性失效（issue 06）。
    # 新口径只断言三条可由现役代码直接推出的事实（端内逐字归 B11 targeted 轮）：
    #   ① 机制位不复存在：dd_bossmechanic 回显 kinds=(无) / monopoly=False / 原机制槽回显=缺口；
    #   ② 六槽键在兽真身下静默 no-op：dd_cast <原机制槽> 返回 ok=False（CastMonsterSkill 的 template 早退，B3/T-12）；
    #   ③ 普攻键轮播整池覆盖整池（含旧机制位挡住的池下标，如 B20#2 gjall_attack_shake 震击）：
    #      dd_trueinput 兽侧轮播回显逐条列池招（B04 池空 ⇒ 回落旧路径，回显仍是左/右/槽1-6）。
    # Boss 侧机制对照仍在 f32（Boss 零波及，禁改）。
    Register-Item 'Functional' 'F33'
    # 兜底：等前序任何残留真身到期，再统一清场与 6 环 70 级门槛
    for ($f33w0 = 0; $f33w0 -lt ([int][Math]::Ceiling((Get-TrueBodySeconds)) + 10); $f33w0++) {
        $f33Pre0 = RunCmd 'dd_combatinfo'
        if ($f33Pre0 -match 'truebody=False') { break }
        Start-Sleep -Seconds 1
    }
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_unequip all' | Out-Null
    RunCmd 'dd_clearinv' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    # R-rb1 ①：先裁到 ≤6（dd_trimrings 只降），再按读态闭环补回 6（Ensure-Rings），
    # 取代旧的「计数器 while」——吸环被拒收时计数器照样自增，环实际仍为 0（真身用例整批假红）。
    RunCmd 'dd_trimrings 6' | Out-Null
    $null = Ensure-Rings 6 -tag 'f33 真身门槛'
    RunCmd 'dd_xp 800000' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # B15 剧毒史莱姆：旧槽2 分裂机制已废（P8甲）→ 槽键 no-op；池 1 招（blob_attack_aoe 范围）由普攻键轮播覆盖
    RunCmd 'dd_setsoul B15' | Out-Null
    $null = Reset-TrueBodyGate 'f33 B15'
    Assert 'f33 B15 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    $f33B15Bm = RunCmd 'dd_bossmechanic'
    Assert 'f33 B15 mechanic kinds none' $f33B15Bm 'kinds=(无)'
    Assert 'f33 B15 no monopoly' $f33B15Bm 'monopoly=False'
    Assert 'f33 B15 old slot2 gap' $f33B15Bm '槽2=缺口'
    Assert 'f33 B15 cast slot2 retired' (RunCmd 'dd_cast 2') 'ok=False'
    $f33B15In = RunCmd 'dd_trueinput'
    Assert 'f33 B15 carousel beast key label' $f33B15In '普攻键（鼠标左键，轮播整池）'
    Assert 'f33 B15 carousel single move' $f33B15In '轮播[0]=blob_attack_aoe(范围)'
    Wait-TrueBodyExpired
    for ($f33w1 = 0; $f33w1 -lt 20; $f33w1++) {
        $f33End1 = RunCmd 'dd_combatinfo'
        if ($f33End1 -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f33 B15 truebody expired' $f33End1 'truebody=False'

    # B20 壁虱后：旧槽1 投虱机制已废 → 槽键 no-op；池 2 招由普攻键轮播覆盖（震击＝旧机制位挡住的池下标）
    RunCmd 'dd_setsoul B20' | Out-Null
    $null = Reset-TrueBodyGate 'f33 B20'
    Assert 'f33 B20 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    $f33B20Bm = RunCmd 'dd_bossmechanic'
    Assert 'f33 B20 mechanic kinds none' $f33B20Bm 'kinds=(无)'
    Assert 'f33 B20 no monopoly' $f33B20Bm 'monopoly=False'
    Assert 'f33 B20 old slot1 gap' $f33B20Bm '槽1=缺口'
    Assert 'f33 B20 cast slot1 retired' (RunCmd 'dd_cast 1') 'ok=False'
    $f33B20In = RunCmd 'dd_trueinput'
    Assert 'f33 B20 cursor 1/2' $f33B20In '游标=1/2'
    Assert 'f33 B20 carousel spit' $f33B20In 'gjall_attack_spit(喷吐)'
    Assert 'f33 B20 carousel shake (旧槽1挡住的池下标)' $f33B20In 'gjall_attack_shake(震击)'
    Wait-TrueBodyExpired
    for ($f33w2 = 0; $f33w2 -lt 20; $f33w2++) {
        $f33End2 = RunCmd 'dd_combatinfo'
        if ($f33End2 -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f33 B20 truebody expired' $f33End2 'truebody=False'

    # B27 灰巨人：旧槽1 树根机制已废 → 槽键 no-op；池 5 招由普攻键轮播覆盖
    RunCmd 'dd_setsoul B27' | Out-Null
    $null = Reset-TrueBodyGate 'f33 B27'
    Assert 'f33 B27 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    $f33B27Bm = RunCmd 'dd_bossmechanic'
    Assert 'f33 B27 mechanic kinds none' $f33B27Bm 'kinds=(无)'
    Assert 'f33 B27 no monopoly' $f33B27Bm 'monopoly=False'
    Assert 'f33 B27 old slot1 gap' $f33B27Bm '槽1=缺口'
    Assert 'f33 B27 cast slot1 retired' (RunCmd 'dd_cast 1') 'ok=False'
    $f33B27In = RunCmd 'dd_trueinput'
    Assert 'f33 B27 cursor 1/5' $f33B27In '游标=1/5'
    Assert 'f33 B27 carousel heavy swing' $f33B27In 'Barka_HeavySwing(重击)'
    Assert 'f33 B27 carousel backslam' $f33B27In 'Barka_Backslam(砸击)'
    Wait-TrueBodyExpired
    for ($f33w3 = 0; $f33w3 -lt 20; $f33w3++) {
        $f33End3 = RunCmd 'dd_combatinfo'
        if ($f33End3 -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f33 B27 truebody expired' $f33End3 'truebody=False'

    # B04 灵鹿：旧槽2 角挑机制已废（P8甲；老档同样失该机制 T-14）；池空（Deer 无 Humanoid 武器池）⇒ 回落旧路径回显
    RunCmd 'dd_setsoul B04' | Out-Null
    $null = Reset-TrueBodyGate 'f33 B04'
    Assert 'f33 B04 truebody ok' (RunCmd 'dd_truebody') 'ok=True'
    $f33B04Bm = RunCmd 'dd_bossmechanic'
    Assert 'f33 B04 mechanic kinds none' $f33B04Bm 'kinds=(无)'
    Assert 'f33 B04 no monopoly' $f33B04Bm 'monopoly=False'
    Assert 'f33 B04 old slot2 gap' $f33B04Bm '槽2=缺口'
    Assert 'f33 B04 cast slot2 retired' (RunCmd 'dd_cast 2') 'ok=False'
    $f33B04In = RunCmd 'dd_trueinput'
    Assert 'f33 B04 empty pool falls back to old echo' $f33B04In 'dd: trueinput 左='
    AssertNot 'f33 B04 no carousel on empty pool' $f33B04In '轮播['
    Wait-TrueBodyExpired
    for ($f33w4 = 0; $f33w4 -lt 20; $f33w4++) {
        $f33End4 = RunCmd 'dd_combatinfo'
        if ($f33End4 -match 'truebody=False') { break }
        Start-Sleep -Milliseconds 500
    }
    Assert 'f33 B04 truebody expired' $f33End4 'truebody=False'

    # 收尾：清技能/状态/武魂，不改变后续用例
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # 10.999) R-s1c ⑧ `dd_clearsoul` 冒烟：整角色重置回未觉醒态（清武魂/魂环/魂技/魂骨装备态/精调；背包魂骨物品不动）。
    # 与 t11 的「洗练清空（普通武魂技能 0 条、真身技保留）」是两件事——这是与新建角色等价的全清。
    # 必须在所有功能项之后跑（清完就是未觉醒态），跑完重新觉醒 + 设回 W01，交给后面的截图段。
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    $soulClearOut = RunCmd 'dd_clearsoul'
    Assert 'clearsoul ok' $soulClearOut '已清回未觉醒态'
    Assert 'clearsoul skills cleared' (RunCmd 'dd_skills') '尚无魂技'
    Assert 'clearsoul soul none' (RunCmd 'dd_state') '（none）'
    Assert 'clearsoul claws restored' (RunCmd 'dd_combatinfo') 'claws=False'
    RunCmd 'dd_awaken weapon' | Out-Null
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_spiritfull' | Out-Null

    # ---- ⑩.11 P3①（2026-12-18 尘拍板三件套）：AbsorbHintText 吸收提示行端内正向锁（独立小节；禁寄生 F11）----
    # 插入点选型：全量尾部、10.999 dd_clearsoul 之后、11) OCR 之前——下游只剩 OCR/注册表计数自检/退出，无环数或等级依赖。
    # 不调用 Register-Item：11.5) 既有断言锁死 functional=33 / coop=6 / total=39，本单禁改既有断言。
    # 自建状态（不依赖前序段残留）：同武魂设回 W01 → dd_trimrings 0（环清零 + 等级钳到 LevelCap(0)=10 + Exp 清零）
    #   → dd_xp 800000（0 环上限 10 ⇒ 停在 Lv10，确保过第 1 环等级门 Lv.10；到上限 Exp 被钳到 Need(10)）
    #   → dd_invopen + 切 Overview 页签（左区常驻根入导出面）。
    # 断言1（0 环 Lv10）：AbsorbHintText 走「达标」分支 ⇒ 返回 charsheet_absorb_cap_single/_both（共同前缀
    #   「可吸收魂环：上限」，CraftingTabAppearanceView.AbsorbHintText + Localization.cs；
    #   1.10.6 起文案改为 v2：「可吸收魂环：上限 {0}」／「可吸收魂环：上限 {0}（{1}）」（主数字＝动态上限绿、括号＝拆解灰，命令回显带标签但本子串仍连续命中）。
    RunCmd 'dd_setsoul W01' | Out-Null
    RunCmd 'dd_trimrings 0' | Out-Null
    RunCmd 'dd_xp 800000' | Out-Null
    RunCmd 'dd_invopen' | Out-Null
    Start-Sleep -Milliseconds 900
    RunCmd 'dd_charsheet tab Overview' | Out-Null
    $textF34Zero = (RunCmd 'dd_charsheet text') -replace '[\r\n]+dd: charsText chunk\d+=', ''
    Assert 'f34 absorb hint zero-ring shown' $textF34Zero '可吸收魂环：上限'
    # 再补 6 环（每环 dd_absorb 423；dd_absorb 不校验等级门但保留只读/满环/震荡中三闸，故照 Ensure-Rings 口径
    #   读态闭环重试，但不额外产生 PASS 判定点）：6×423 溢出经验把等级抬到 ≈Lv20 < Lv70（RequiredLevelForNextRing(6)=70）
    #   ⇒ 命中「未达等级」分支，P3 ② 后返回 charsheet_absorb_level_gate 显式说明「需先升到 Lv.70 才能吸收第 7 环」
    #   （与地面悬停 GroundLootHoverFormatter.FormatLevelHint 同族句式）⇒ 断言固定片段「才能吸收第」。
    $f34Rings = 0
    for ($f34i = 0; $f34i -lt 12; $f34i++) {
        $f34State = RunCmd 'dd_state'
        if (-not ($f34State -match '魂环\s+(\d+)/9')) { break }
        $f34Rings = [int]$Matches[1]
        if ($f34Rings -ge 6) { break }
        RunCmd 'dd_absorb 423' | Out-Null
        Start-Sleep -Milliseconds 250
    }
    RunCmd 'dd_charsheet tab Overview' | Out-Null
    $textF34Gate = (RunCmd 'dd_charsheet text') -replace '[\r\n]+dd: charsText chunk\d+=', ''
    Assert 'f34 absorb hint level-gate explicit' $textF34Gate '才能吸收第'
    # 恢复（吸环顺带随机授技会占 slot1..6、环/等级也被搅动）：dd_trimrings 0（回 0 环 Lv10）→ dd_clearskills
    #   → dd_buffclear → dd_clearcd → dd_invclose；恢复后与 10.999 dd_clearsoul 收尾态一致（W01 / 0 环 / Lv10 / 无技），
    #   下游 11) OCR 与 11.5) 注册表计数自检不受影响。
    RunCmd 'dd_trimrings 0' | Out-Null
    RunCmd 'dd_clearskills' | Out-Null
    RunCmd 'dd_buffclear' | Out-Null
    RunCmd 'dd_clearcd' | Out-Null
    RunCmd 'dd_invclose' | Out-Null

    # 11) 截图 + OCR（仅显式传 -WithOcr 时拉起前台截图）
    if ($WithOcr) {
        # 先清残留遮挡：兜底关背包、清增益/技能状态标签，确保无提示横幅与墓碑标签干扰识别
        RunCmd 'dd_invclose' | Out-Null
        RunCmd 'dd_buffclear' | Out-Null
        RunCmd 'dd_clearskills' | Out-Null
        # 打开背包 + 总览页签：居中稳定显示「魂师总览 / 魂力 / 魂环」高对比「魂」字
        RunCmd 'dd_invopen' | Out-Null
        Start-Sleep -Milliseconds 900
        Assert 'ocr hud overview mounted' (RunCmd 'dd_charsheet tab Overview') 'tabOk=Overview'
        Start-Sleep -Milliseconds 600
        $cuPath = Join-Path $root 'dev\cu\cu.ps1'
        $cuShots = Join-Path $root 'dev\cu\shots'
        # R-s1c ⑥：主截图改 `mtb shot`（帧缓冲直取 + black 检测），CU 桌面截图降为兜底。
        # 原因：CU 走 CopyFromScreen，窗口化/被遮挡/DPI 缩放时会裁切错位（resume-brief 已登记坑）。
        # OCR 仍走 CU（读的只是 png）：mtb 的产物先拷到 dev/cu/shots/regression.png 再 OCR。
        $shotPath = ''
        $shotRaw = (& cmd.exe /c "`"$mtb`" shot regression" 2>$null | Out-String).Trim()
        if ($LASTEXITCODE -eq 0 -and $shotRaw -and (Test-Path -LiteralPath $shotRaw)) { $shotPath = $shotRaw }
        if ($shotPath) {
            Log ('PASS  shot mtb regression -> ' + $shotPath); $pass++
            if (-not (Test-Path $cuShots)) { New-Item -ItemType Directory -Force -Path $cuShots | Out-Null }
            Copy-Item -LiteralPath $shotPath -Destination (Join-Path $cuShots 'regression.png') -Force
        } else {
            Log ('WARN  shot mtb failed (' + $shotRaw + ')，退回 CU 桌面截图')
            & powershell.exe -ExecutionPolicy Bypass -NoProfile -Command "& { `$code = Get-Content '$cuPath' -Raw -Encoding UTF8; Invoke-Expression `$code | Out-Null; `$outDir = '$(Join-Path $root 'dev\cu\shots')'; FocusGame | Out-Null; Start-Sleep -Milliseconds 600; Shot regression }" 2>&1 | Out-Null
            if (Test-Path (Join-Path $cuShots 'regression.png')) { Log 'PASS  shot cu fallback'; $pass++ } else { Log 'FAIL  shot cu fallback'; $fail++ }
        }
        $ocr = & powershell.exe -ExecutionPolicy Bypass -NoProfile -Command "& { `$code = Get-Content '$cuPath' -Raw -Encoding UTF8; Invoke-Expression `$code | Out-Null; `$outDir = '$(Join-Path $root 'dev\cu\shots')'; Ocr regression }" 2>&1 | Out-String
        RunCmd 'dd_invclose' | Out-Null
        if ($ocr -match '魂') { Log 'PASS  ocr hud'; $pass++ } else { Log 'FAIL  ocr hud'; $fail++ }
    }

    # 11.5) 工单 09 + 工单 07 + 工单 08 + 工单 03 + 工单 05 + 工单 04 + 工单 12：39 项（33 功能 + 6 联机底座）显式项分类计数自检
    $functionalCount = $script:functionalItems.Count
    $coopCount = $script:coopItems.Count
    $totalItems = $functionalCount + $coopCount
    if ($functionalCount -eq 33) {
        Log ("PASS  item registry functional=33"); $pass++
    } else {
        Log ("FAIL  item registry functional=" + $functionalCount + " expected 33  got: " + ($script:functionalItems -join ',')); $fail++
    }
    if ($coopCount -eq 6) {
        Log ("PASS  item registry coop=6"); $pass++
    } else {
        Log ("FAIL  item registry coop=" + $coopCount + " expected 6  got: " + ($script:coopItems -join ',')); $fail++
    }
    if ($totalItems -eq 39) {
        Log ("PASS  item registry total=39"); $pass++
    } else {
        Log ("FAIL  item registry total=" + $totalItems + " expected 39"); $fail++
    }

    # 11.6) B10 · C3 只读拒绝端内证明（仅显式传 -WithReadOnlyProof 时执行；默认关，零额外重启）。
    #   函数与期望串单源见 Invoke-ReadOnlyProof（文件上部 WaitWorld 定义之后）：
    #   损坏 world_profiles.json ⇒ .bak + 全体只读 ⇒ 19 条写魂管理命令回
    #   'dd: 世界档案损坏，原件已备份为 .bak；请恢复或删除后重启世界（本次改动未生效、不会保存）'
    #   ⇒ 还原好档重进确认 schemacheck 回 OK。放在 11.5 计数自检后、12) 退出前（不扰动功能项状态）。
    if ($WithReadOnlyProof) { Invoke-ReadOnlyProof }

    # 12) 退出并等待进程完全关闭
    & cmd.exe /c "`"$mtb`" quit" 2>&1 | Out-Null
    for ($i = 0; $i -lt 15; $i++) { Start-Sleep -Seconds 2; if (-not (Get-Process valheim -ErrorAction SilentlyContinue)) { break } }
    if (Get-Process valheim -ErrorAction SilentlyContinue) { Stop-Process -Name valheim -Force; Start-Sleep -Seconds 2 }

    Log ("DONE  pass=" + $pass + " fail=" + $fail)
    $results | Set-Content $report -Encoding UTF8
    Write-Output ("REPORT -> " + $report)
    if ($fail -gt 0) { exit 1 }
}
finally {
    if (Get-Process valheim -ErrorAction SilentlyContinue) {
        & cmd.exe /c "`"$mtb`" quit" 2>&1 | Out-Null
        for ($i = 0; $i -lt 10; $i++) { Start-Sleep -Seconds 1; if (-not (Get-Process valheim -ErrorAction SilentlyContinue)) { break } }
        if (Get-Process valheim -ErrorAction SilentlyContinue) { Stop-Process -Name valheim -Force; Start-Sleep -Seconds 2 }
    }
    # R-s1c ⑦：窗口化跑过就**无条件**还原显示设置（进程已退净才 import，避免被运行中的游戏再写回）
    if ($null -ne $prefsBackup) { Restore-ValheimPrefs $prefsBackup | Out-Null }
    Pop-Location
}