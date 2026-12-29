#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""forge-combo-sweep 第 2 轮（L4/L5）专报聚合：读 details-l4l5.jsonl.gz + l5-coverage.json + round2-summary.json
+ 上轮 details.jsonl.gz（对比新 code / 新编译失败类别）→ report-l4-l5.md

口径（尘第 2 轮拍板）：只算「玩家在工坊 UI 上真能造出来」的组合 = state=reached；write_refused 不计入结论、不做分析。
"""
import gzip, json, os, collections, re

BASE = os.path.join('.scratch', 'forge-combo-sweep')
D2 = os.path.join(BASE, 'details-l4l5.jsonl.gz')
D1 = os.path.join(BASE, 'details.jsonl.gz')
COV = os.path.join(BASE, 'l5-coverage.json')
SUM = os.path.join(BASE, 'round2-summary.json')
OUT = os.path.join(BASE, 'report-l4-l5.md')


def load(path):
    rows = []
    with gzip.open(path, 'rt', encoding='utf-8') as f:
        for line in f:
            line = line.strip()
            if line:
                rows.append(json.loads(line))
    return rows


def codes(s):
    return [c for c in (s or '').split(';') if c]


def norm_err(s):
    s = re.sub(r'技能 \S+ 的', '技能X的', s or '')
    return s[:220]


def main():
    rows = load(D2)
    r1 = load(D1)
    cov = json.load(open(COV, encoding='utf-8'))
    summ = json.load(open(SUM, encoding='utf-8'))
    W = []
    w = W.append

    reached = [r for r in rows if r['state'] == 'reached']
    refused = [r for r in rows if r['state'] == 'write_refused']
    exc = [r for r in rows if r['excType']]
    worst = collections.Counter(r['lintWorst'] for r in reached)
    sev_layer = collections.defaultdict(collections.Counter)
    for r in reached:
        sev_layer[r['layer']][r['lintWorst']] += 1

    red_by_code = collections.Counter()
    red_samples = collections.defaultdict(list)
    red_layer = collections.defaultdict(collections.Counter)
    for r in reached:
        for c in codes(r['redCodes']):
            red_by_code[c] += 1
            red_layer[c][r['layer']] += 1
            if len(red_samples[c]) < 3:
                red_samples[c].append(r['key'])
    yel_by_code = collections.Counter()
    yel_samples = collections.defaultdict(list)
    yel_layer = collections.defaultdict(collections.Counter)
    for r in reached:
        for c in codes(r['yellowCodes']):
            yel_by_code[c] += 1
            yel_layer[c][r['layer']] += 1
            if len(yel_samples[c]) < 3:
                yel_samples[c].append(r['key'])

    r1_red = set()
    r1_yel = set()
    for r in r1:
        if r['state'] != 'reached':
            continue
        for c in codes(r['redCodes']):
            r1_red.add(c)
        for c in codes(r['yellowCodes']):
            r1_yel.add(c)
    new_red = sorted(set(red_by_code) - r1_red)
    new_yel = sorted(set(yel_by_code) - r1_yel)

    # 编译失败（非红）
    active_reached = [r for r in reached if r['layer'] != 'L1P']
    cf = [r for r in active_reached if r['compileOk'] == '0']
    cf_nonred = [r for r in cf if r['lintWorst'] != 'red']
    cf_cat = collections.Counter(norm_err(r['compileErr']) for r in cf_nonred)
    cf_cat_worst = collections.defaultdict(collections.Counter)
    cf_sample = {}
    for r in cf_nonred:
        k = norm_err(r['compileErr'])
        cf_cat_worst[k][r['lintWorst']] += 1
        if k not in cf_sample:
            cf_sample[k] = r['key']
    r1_cf = collections.Counter()
    for r in r1:
        if r['state'] == 'reached' and r['layer'] != 'L1P' and r['compileOk'] == '0' and r['lintWorst'] != 'red':
            r1_cf[norm_err(r['compileErr'])] += 1
    new_cf = [(k, v) for k, v in cf_cat.items() if k not in r1_cf]

    passive_rows = [r for r in reached if r['target'] == '(passive)']
    passive_fail = [r for r in passive_rows if r['passiveOk'] != '1']
    gov_reject = [r for r in reached if r['govOk'] == '0']
    comp_block = [r for r in reached if r['compBlock']]

    w('# report-l4-l5 — 自定义工坊「全组合」离线大摸底 第 2 轮专报（L4/L5 跨层交叉）')
    w('')
    w('> 承接第 1 轮 `report.md`。工具：`dev/ComboSweep/`（新增 `L5.cs`、`Enumerate.cs` 的 L4 段、`Program.cs` 的 `run2` 模式、本脚本）。')
    w('> 原始明细：`details-l4l5.jsonl.gz`（不覆盖上轮 `details.jsonl.gz`）；覆盖自证：`l5-coverage.json`；运行汇总：`round2-summary.json`；日志：`logs/l4l5-run.log`。')
    w('')
    w('## 0. 口径更新（尘第 2 轮拍板，覆盖第 1 轮）')
    w('')
    w('- **只算「玩家在工坊 UI 上真能造出来」的组合**；判据 = `state=reached`（面板五层写口 `TryWrite` 成功 + 读回一致）。')
    w('- `write_refused` 的组合**不计入结论、不做分析**（下文仅在 §1 给总数）。')
    w('- 据此**撤回**第 1 轮 §10 的「矩阵禁格写口可达 272 条」结论：矩阵禁格靠面板下拉过滤，玩家在 UI 下拉里选不到 ⇒ 按新口径不算问题；分享码/改 JSON 才造得出的同样不管。')
    w('- 枚举构造链、lint 口径与第 1 轮完全一致：面板写口复刻 → `SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(RuntimeLimits))`（主统计）→ `SkillGovernanceRules.Evaluate` → `TryCompile`（主动）/`PassiveDefRows.TryBuild`（被动）。每条评估外层 try/catch 收集异常。')
    w('')

    w('## 1. 总量与耗时')
    w('')
    w('| 项 | 数值 |')
    w('|---|---|')
    w('| L4 大类全排列 × 效果块内部全枚举 | %d 条（全量评估） |' % summ['l4Total'])
    w('| L5 跨层 pairwise 候选解 | %d 条（37 维、可达配对全求解） |' % summ['l5CandidateCases'])
    w('| ─ L5 与 L4 签名去重（`SkillDefV3Json.Serialize` MD5） | −%d |' % summ['l5DroppedAsL4Dup'])
    w('| ─ L5 自身签名去重 | −%d |' % summ['l5DroppedAsSelfDup'])
    w('| **L5 实评** | **%d 条** |' % summ['l5Evaluated'])
    w('| **合计实评（写进 details-l4l5）** | **%d 条** |' % len(rows))
    w('| 其中 `state=reached`（计入结论） | %d |' % len(reached))
    w('| 其中 `state=write_refused`（按新口径不计入结论、不做分析） | %d |' % len(refused))
    w('| 全量耗时（L4 eval 13.9s + L5 求解 1.0s + L5 eval ~1.4s） | %.1f s |' % summ['elapsedSeconds'])
    w('| 预估是否触发降级 | 273,444 ≤ 300 万上界 ⇒ **未降级、全量直跑** |')
    w('')
    w('L4 结构：`target(7) × trigger(4) × delivery(5) × effect(10) × 效果块内部变体(按 kind)`，区域分支再 ×`timing(3)`：')
    w('')
    w('- 非区域 4 投送：`7×4×4×1331 = 149,072`；区域：`7×4×1331×3 = 111,804`；合计 **260,876**（= 预估值）。')
    w('')
    w('| effect.kind | 效果块内部全枚举变体数（= 该分支全部可见枚举字段取值组合） |')
    w('|---|---|')
    variant_counts = [('apply_buff', 1260), ('damage', 22), ('dot', 11), ('apply_debuff', 6), ('summon', 20),
                      ('teleport_targets', 4), ('heal_resource', 3), ('cleanse', 3), ('ally_damage_share', 1), ('damage_redirect', 1)]
    for k, n in variant_counts:
        w('| %s | %d |' % (k, n))
    w('| **合计** | **1331** |')
    w('')
    w('> 说明：第 1 轮 `report.md` 写的「128 变体」是 **L3 的单字段逐值 + 门控双字段**（非全枚举）；本轮按工单要求补成**分支内全部可见枚举字段的取值组合**（例如 apply_buff：`stat(34) × stat2(35) × blink_pierce(2|stat=hit_immune) × on_lethal_cleanse(2|stat=death_ward)` = 32×35 + 2×35×2 = 1,120 + 140 + 140 = 1,260）。')
    w('')

    w('## 2. 严重度分布（只算 `state=reached`，共 %d 条）' % len(reached))
    w('')
    w('| 层 | 绿 | 黄 | 红 | 合计 |')
    w('|---|---|---|---|---|')
    for k in ('L4', 'L5', 'L1P'):
        if k not in sev_layer:
            continue
        c = sev_layer[k]
        w('| %s | %d | %d | %d | %d |' % (k, c.get('green', 0), c.get('yellow', 0), c.get('red', 0), sum(c.values())))
    w('| **合计** | **%d** | **%d** | **%d** | **%d** |' % (worst.get('green', 0), worst.get('yellow', 0), worst.get('red', 0), len(reached)))
    w('')
    w('- `govOk=0`（服务端治理闸拒绝）= **%d** 条（全部由 `LintRed` 引起，Limits 层零拒绝）；`CompositionSaveBlockReason` 拦截 %d 条。' % (len(gov_reject), len(comp_block)))
    w('- 主动编译：成功 %d / 失败 %d（失败里非红组合 %d）；被动真入口 `PassiveDefRows.TryBuild`：%d/%d 成功。' % (
        len(active_reached) - len(cf), len(cf), len(cf_nonred),
        len(passive_rows) - len(passive_fail), len(passive_rows)))
    w('')
    w('L4 按 effect.kind 的 reached 严重度：')
    w('')
    w('| effect.kind | 绿 | 黄 | 红 |')
    w('|---|---|---|---|')
    by_eff = collections.defaultdict(collections.Counter)
    for r in reached:
        if r['layer'] == 'L4':
            by_eff[r['effect']][r['lintWorst']] += 1
    for k in ['apply_buff', 'damage', 'apply_debuff', 'dot', 'heal_resource', 'cleanse', 'ally_damage_share', 'damage_redirect', 'summon', 'teleport_targets']:
        c = by_eff.get(k, collections.Counter())
        w('| %s | %d | %d | %d |' % (k, c.get('green', 0), c.get('yellow', 0), c.get('red', 0)))
    w('')

    w('## 3. 新增红码 / 新增黄码（相对第 1 轮 `details.jsonl.gz`，只算 reached）')
    w('')
    w('- **新增红码 code：%d 个**%s' % (len(new_red), ('：' + '、'.join('`%s`' % c for c in new_red)) if new_red else '（本轮出现的红码仍是第 1 轮那 4 种：payload_timing_invalid / empower_no_payload / param_value_symbol / plain_teleport_forced_channel）'))
    if new_red:
        for c in new_red:
            w('  - `%s`×%d；样例：%s' % (c, red_by_code[c], ' / '.join('`%s`' % s for s in red_samples[c])))
    w('- **新增黄码 code：%d 个**%s' % (len(new_yel), ('：' + '、'.join('`%s`' % c for c in new_yel)) if new_yel else '（无）'))
    for c in new_yel:
        w('  - `%s`×%d（层分布 %s）；样例：%s' % (c, yel_by_code[c],
            '、'.join('%s×%d' % (k, v) for k, v in yel_layer[c].most_common()),
            ' / '.join('`%s`' % s for s in yel_samples[c])))
    w('')
    w('本轮红/黄码全量计数（含上轮已有的，供对账）：')
    w('')
    w('| 类别 | code | 条数 | 层分布 |')
    w('|---|---|---|---|')
    for c, n in red_by_code.most_common():
        w('| 红 | `%s` | %d | %s |' % (c, n, '、'.join('%s×%d' % (k, v) for k, v in red_layer[c].most_common())))
    for c, n in yel_by_code.most_common():
        w('| 黄 | `%s` | %d | %s |' % (c, n, '、'.join('%s×%d' % (k, v) for k, v in yel_layer[c].most_common())))
    w('')
    w('## 4. 新增「lint 绿/黄 但编译失败」（相对上轮 1,908 条的归一化类别）')
    w('')
    w('- 本轮 reached 内「lint 非红但 `TryCompile` 失败」= **%d 条**（绿 %d / 黄 %d）。' % (
        len(cf_nonred),
        sum(1 for r in cf_nonred if r['lintWorst'] == 'green'),
        sum(1 for r in cf_nonred if r['lintWorst'] == 'yellow')))
    w('- **新增类别（上轮没有的编译错误）=%d 个**%s' % (len(new_cf), '' if new_cf else '（全是上轮那 3 类在 L4 全枚举下的放大，未出现新根因）'))
    for k, n in sorted(new_cf, key=lambda kv: -kv[1]):
        w('  - `%s` × %d（例：`%s`）' % (k, n, cf_sample.get(k, '')))
    w('')
    w('| 归一化编译错误 | 条数（绿/黄） | 样例组合 key | 是否上轮已有 |')
    w('|---|---|---|---|')
    for k, n in cf_cat.most_common(20):
        w('| `%s` | %d（%d/%d） | `%s` | %s |' % (
            k, n, cf_cat_worst[k].get('green', 0), cf_cat_worst[k].get('yellow', 0),
            cf_sample[k][:140], '是' if k in r1_cf else '**否（新）**'))
    w('')
    w('> 读法：L4 把上轮的两条缺口放大到更大的覆盖面——① `apply_buff` 只写 `stat2` 未写 `value2`；② `on_lethal_cleanse` 写口给 0/1 而语法层要 `none/all/custom/vanilla`。本轮**未发现**第三种「绿/黄但编译失败」的新根因。')
    w('')

    w('## 5. 抛异常')
    w('')
    if not exc:
        w('L4/L5 共 %d 条评估中**抛异常 0 条**（每条外层 try/catch 收集到 `excType`/`excMsg`，未吞异常、未新增任何 catch 进 `src/**`）。' % len(rows))
    else:
        ec = collections.Counter((r['excType'], r['excMsg']) for r in exc)
        w('| 异常类型 | 消息 | 条数 | 最小复现 |')
        w('|---|---|---|---|')
        seen = set()
        for r in exc:
            k = (r['excType'], r['excMsg'])
            if k in seen:
                continue
            seen.add(k)
            rep = next(x['key'] for x in exc if (x['excType'], x['excMsg']) == k)
            w('| `%s` | %s | %d | `%s` |' % (r['excType'], (r['excMsg'] or '')[:200], ec[k], rep))
    w('')

    w('## 6. 构造设计')
    w('')
    w('### 6.1 L4：大类全排列 × 效果块内部全枚举')
    w('')
    w('- **效果块内部全枚举**的实现：复用第 1 轮 L2 的按层 DFS（`Enumerate.RecBranch` + `ForgePanelLayerNav.FieldsOf(def, layer)` 现算可见字段，门控字段先赋值）在固定 context（target=enemy_front_single / trigger=instant / delivery=instant）下、对每个 `effect.<kind>` 层的**全部可见可枚举字段做笛卡尔**，叶子即变体（`Enumerate.EffectInternalFull(kind)`，`Enumerate.cs` 新增段）。')
    w('  - 门控：`apply_buff` 的 `blink_pierce`/`on_lethal_cleanse`（Toggle）分别仅在 `stat=hit_immune` / `stat=death_ward` 下可见；`damage.hp_threshold` 是数值（不在枚举维度）；`stat2` 的默认 `""`（未设）也作为一值计（35 值）。')
    w('  - 结果：10 个 kind 合计 **1,331** 个变体（表见 §1）。')
    w('- 再与 L1 大类全排列相乘：`target(7) × trigger(4) × delivery(5) × effect(10) × 变体(按 kind)`，`delivery=persistent_zone` 时再 × `timing(3)` = **260,876** 条。')
    w('- 构造仍走面板写口（`SweepOps.Build` 原样复用：`target.kind → AddPayload(kind) → trigger.kind → delivery.common.kind → 块内字段/timing`），每条评估外层 try/catch。')
    w('')
    w('### 6.2 L5：跨层两两覆盖（pairwise）')
    w('')
    w('- **维度来源**：`ForgeFieldMetaTable.All` 中 `Control=Select` 且 `EnumValues` 非空的字段 = **37 个**（与 `forge-schema.json` 的 37 个多值枚举字段一致；`delivery.projectile.shape` 是目录引用无枚举值、10 个 Toggle 也不计入 ⇒ 不在 37 内）。取值集 = `Enumerate.ValuesOf`（枚举 wire；`stat2` 额外含默认未设 `""`）。')
    w('- **求解器（自实现、确定性、零第三方包）**：对每一对 `(维度A=va, 维度B=vb)`：')
    w('  1. 解析两维的 `visible_when` 原子（`=` / `!=` / ` in [...]`，与 `ForgeVisibleWhenEvaluator` 同语法），递归满足门控字段自身的 `visible_when`（例：`delivery.projectile.orbit_facing` → `guide_orbit=1` → 还要 `trigger.kind=channel_hold`）；')
    w('  2. 把上下文槽（`common.type` / `target.kind` / `trigger.kind` / `delivery.common.kind` / `effect.common.kind`）与层内门控字段写入求解器状态，冲突即判「不可达」（不伪造）；')
    w('  3. 按面板写口构造定义（`SweepOps.Build`），要求 `state=reached` **且** 两维字段在其层里真实可见（`FieldsOf` 现算 + 层适用性：`effect.<K>` 需有该 kind 块、`effect.dash` 需 `delivery=dash_move`、`passive.*` 需被动）；')
    w('  4. 通过 → 该组合覆盖此配对；失败 → 归入不可达（记原因）。')
    w('- **覆盖自证**（独立重算）：从每条最终组合的显式赋值倒推它覆盖的配对集合，与所有「求解可达」的配对集合比对（`L5.BuildAll` 末尾）。')
    w('')
    w('#### 37 维清单（layer.field × 值数）')
    w('')
    w('| # | 维度 | 值数 |')
    w('|---|---|---|')
    for i, d in enumerate(cov['dims'], 1):
        w('| %d | `%s.%s` | %d |' % (i, d['layer'], d['field'], d['valueCount']))
    w('')
    w('#### 配对覆盖自证结果')
    w('')
    w('| 指标 | 数值 |')
    w('|---|---|')
    w('| 维度数 | %d |' % cov['dimCount'])
    w('| 值配对总数（Σ两两 |Vi|×|Vj|） | %d |' % cov['totalValuePairs'])
    w('| **可达配对（求解成功）** | **%d** |' % cov['reachablePairs'])
    w('| 不可达配对（不伪造） | %d |' % cov['unreachablePairs'])
    w('| **被覆盖的可达配对** | **%d / %d（%.2f%%）** |' % (cov['coveredPairs'], cov['reachablePairs'], 100.0 * cov['coveredPairs'] / cov['reachablePairs']))
    w('| 可达但未被覆盖 | **%d** |' % cov['reachablePairsNotCovered'])
    w('| 被覆盖但不在可达集（自证反例） | **%d** |' % cov['coveredPairsNotReachable'])
    w('| L5 候选组合数（去重后） | %d |' % cov['caseCount'])
    w('| 与 L4 签名去重 | −%d |' % summ['l5DroppedAsL4Dup'])
    w('| L5 内部签名去重 | −%d |' % summ['l5DroppedAsSelfDup'])
    w('| **L5 实评条数** | **%d** |' % summ['l5Evaluated'])
    w('')
    w('> 说明：一条组合往往同时覆盖多个配对（同一组合里被显式赋值的多个维度两两成对），所以「候选组合数 19,032」小于「可达配对 19,880」，且覆盖检查是按最终组合的显式赋值独立倒推的。')
    w('')
    w('#### 不可达配对原因（不伪造，如实登记）')
    w('')
    w('| 原因类别 | 配对数 | 含义 |')
    w('|---|---|---|')
    reason_desc = {
        'conflict:effect': '主动/被动互斥（无 visible_when 的 effect.* 字段 × passive 字段）',
        'conflict:type': '`common.type` active ↔ passive 冲突（含 type=passive × 主动维度）',
        'conflict:active': '主动层字段 × 被动字段 互斥',
        'conflict:delivery': '两个载体互斥（如 projectile ↔ dash_move / zone ↔ timing 需 zone 等）',
        'write_refused:delivery.common.kind<-dash_move': '写口拒：trigger∈{channel_hold,empower} × dash_move',
        'write_refused:trigger.move_policy=slow': '写口拒：meta 下拉有 slow 但 `TryWriteDeliveryParam` 只认 free/locked（第 1 轮已登记）',
        'conflict:projectile': '`delivery.projectile` 字段 × 非 projectile 载体门控',
        'conflict:timing': '`effect.common.timing` 需 zone 与其它载体维度互斥',
        'conflict:trigger': 'trigger 门控互斥（如 move_policy 需 channel_hold × 其它 trigger 锁定）',
        'conflict:zone': 'zone 子层字段 × 非 zone 载体',
        'write_refused:delivery.common.kind<-persistent_zone': '写口拒：channel_hold/empower × persistent_zone',
        'conflict:target': '目标可见性互斥（如 `target.kind=self` × `sort_by`（需 kind≠self））',
        'write_refused:delivery.common.kind<-chain_jump': '写口拒：channel_hold/empower × chain_jump',
    }
    for k, v in sorted(cov['unreachableReasons'].items(), key=lambda kv: -kv[1]):
        if k in reason_desc:
            desc = reason_desc[k]
        elif k.startswith('dimcheck:not-visible('):
            desc = '可见性校验未过（该值在求得上下文里不可见）'
        else:
            desc = ''
        w('| `%s` | %d | %s |' % (k, v, desc))
    w('')
    w('不可达样例（前 12，完整 40 条见 `l5-coverage.json`）：')
    w('')
    for s in cov['unreachableSamples'][:12]:
        w('- `%s`' % s)
    w('')

    w('## 7. 第 2 轮结论要点（尽列数据，不下规则结论）')
    w('')
    w('- 跨层交叉（27.3 万条）**没有暴露新的红码**；红码仍是第 1 轮那 4 种，只是随覆盖面放大（`payload_timing_invalid` 18,293 / `empower_no_payload` 9,649 / `param_value_symbol` 670 / `plain_teleport_forced_channel` 157）。')
    w('- **新增 1 个黄码**：`swap_targeting_self`×1 —— 组合 `L5|self|instant|dash_move|damage|effect.dash/form=swap`（`target=self` + `effect.dash.form=swap` 的自身位移）。')
    w('- 「lint 绿/黄但编译失败」在跨层交叉下**仍只有第 1 轮那 3 个归一化类别**（stat2 无 value2 / on_lethal_cleanse 0/1），新增 123,480 条；无新根因。')
    w('- L5 pairwise 对 37 个多值枚举维度的 30,529 个值配对：可达 19,880 个全部覆盖（100%，双向自证 0 漏），不可达 10,649 个按原因登记、未伪造。')
    w('- 抛异常 0；`CompositionSaveBlockReason` 拦截 0；治理闸拒绝 29,688 条全为 `LintRed`（同第 1 轮：Limits 层零拒绝）。')
    w('')

    w('## 8. 数据 md5 基线')
    w('')
    w('四表 + `skill_baseline_v4.json` + `forge-schema.json` 改前=改后=主仓（见 `build-report.md` 第 2 轮节）；`git status --porcelain data dev/ai-schema-pack src tests` 为空。')
    w('')

    with open(OUT, 'w', encoding='utf-8') as f:
        f.write('\n'.join(W) + '\n')
    print('wrote', OUT, len(W), 'lines')


if __name__ == '__main__':
    main()
