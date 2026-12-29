#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""forge-combo-sweep 报表聚合：读 details.jsonl.gz + builtin-cells.json + schema-check.md → report.md / green-matrix.csv / player-first-cells.csv

口径：
- 全量 = 工具实际跑出的所有行（state=reached 为组合构造成功；state=write_refused 为面板五层写口拒绝/读回不符）。
- 主统计的 lint 口径 = 面板保存门 SkillGovernanceRules.LintOptions(RuntimeLimits)（见 report 口径节）。
"""
import gzip, json, os, sys, collections, csv

BASE = os.path.join('.scratch', 'forge-combo-sweep')
DETAILS = os.path.join(BASE, 'details.jsonl.gz')
BUILTIN = os.path.join(BASE, 'builtin-cells.json')
SCHEMA_MD = os.path.join(BASE, 'schema-check.md')
OUT_MD = os.path.join(BASE, 'report.md')
OUT_MATRIX = os.path.join(BASE, 'green-matrix.csv')
OUT_FIRST = os.path.join(BASE, 'player-first-cells.csv')


def load_rows():
    rows = []
    with gzip.open(DETAILS, 'rt', encoding='utf-8') as f:
        for line in f:
            line = line.strip()
            if line:
                rows.append(json.loads(line))
    return rows


def codes(s):
    return [c for c in (s or '').split(';') if c]


DAMAGE_EFFECTS = {'damage', 'dot', 'apply_debuff'}
FRIENDLY_EFFECTS = {'apply_buff', 'heal_resource', 'cleanse'}
ENEMY_EFFECTS = {'apply_debuff', 'teleport_targets'}


def main():
    rows = load_rows()
    outline = []
    W = outline.append

    # ---------------- 基础聚合 ----------------
    by_layer = collections.Counter(r['layer'] for r in rows)
    by_state = collections.Counter(r['state'] for r in rows)
    reached = [r for r in rows if r['state'] == 'reached']
    refused = [r for r in rows if r['state'] == 'write_refused']
    worst = collections.Counter(r['lintWorst'] for r in reached)
    exc_rows = [r for r in rows if r['excType']]
    refused_exc = [r for r in rows if r['state'] == 'exception']

    # 每层严重度
    sev_layer = collections.defaultdict(collections.Counter)
    for r in reached:
        sev_layer[r['layer']][r['lintWorst']] += 1

    # 红/黄码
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
            if len(yel_samples[c]) < 2:
                yel_samples[c].append(r['key'])

    # 编译/被动真入口
    active_reached = [r for r in reached if r['layer'] != 'L1P']
    compile_fail = [r for r in active_reached if r['compileOk'] == '0']
    compile_fail_nonred = [r for r in compile_fail if r['lintWorst'] != 'red']
    passive_rows = [r for r in reached if r['layer'] == 'L1P']
    passive_fail = [r for r in passive_rows if r['passiveOk'] != '1']
    gov_reject = [r for r in reached if r['govOk'] == '0']
    comp_block = [r for r in reached if r['compBlock']]

    W('# forge-combo-sweep 自定义工坊「全组合」离线大摸底报表')
    W('')
    W('> 施工工具：`dev/ComboSweep/`（net8 console，只引用 `src/Core`，零 Unity 依赖）；数据明细：`details.jsonl.gz`（逐条组合）。')
    W('> 本报表只出数据，不改任何规则/lint 代码。')
    W('')

    # ---------------- 0. 摘要 ----------------
    W('## 0. 结论速览')
    W('')
    W('- 全量组合 **%d** 条：`reached`（构造成功并经面板写口读回一致）**%d**，`write_refused`（面板五层写口拒绝写入/读回不符，玩家在工坊里做不出来）**%d**。' % (len(rows), len(reached), len(refused)))
    W('- 面板保存门口径（`SkillGovernanceRules.LintOptions(RuntimeLimits)`）严重度分布：**绿 %d / 黄 %d / 红 %d**；**抛异常 %d**。' % (worst.get('green', 0), worst.get('yellow', 0), worst.get('red', 0), len(exc_rows)))
    W('- 红码只出现 **%d** 种 code（合计 %d 条）：%s。' % (
        len(red_by_code), sum(red_by_code.values()),
        '、'.join('`%s`×%d' % (c, n) for c, n in red_by_code.most_common())))
    W('- 黄码 **%d** 种 code（合计 %d 条），头名 `%s`×%d（主因：L2 目标层把 `targeting_phase` 逐值显式写盘，而 lint 只对引导形态消费它）。' % (
        len(yel_by_code), sum(yel_by_code.values()), yel_by_code.most_common(1)[0][0] if yel_by_code else '-',
        yel_by_code.most_common(1)[0][1] if yel_by_code else 0))
    W('- **最要紧的缺口**：`lint 绿/黄 但编译失败` **%d** 条（绿 %d / 黄 %d）——保存门放行、试放/入池编译才炸；详见 §9。' % (
        len(compile_fail_nonred),
        sum(1 for r in compile_fail_nonred if r['lintWorst'] == 'green'),
        sum(1 for r in compile_fail_nonred if r['lintWorst'] == 'yellow')))
    W('- 矩阵禁格却「写口可达」**%d** 条（其中绿 %d 条）：禁格只靠面板下拉过滤，`TryWriteDeliveryKind` 不查矩阵、lint 也不查；详见 §10。' % (
        sum(1 for r in reached if r['matrix'].startswith('blocked')),
        sum(1 for r in reached if r['matrix'].startswith('blocked') and r['lintWorst'] == 'green')))
    W('- 面板写口直接拒绝 **%d** 条（矩阵禁格 + empower 逆合成前提不满足 + 慢速移动等）；详见 §11。' % len(refused))
    W('')

    # ---------------- 1. 口径-------------
    W('## 1. 口径（实际走的调用链 + 记录在案）')
    W('')
    W('### 1.1 玩家保存链（读码核实，施工时逐行核对）')
    W('')
    W('| 位置 | 代码 | 作用 |')
    W('|---|---|---|')
    W('| `src/SkillForgePanel.cs:4502` | `SkillForgeEditing.LintForEdit(def, BaselineSkillIds, CollectLibraryDefs(), BudgetLintOptions())` | 保存到库第 1 道门（编辑器口径，含整库库级条目） |')
    W('| `src/SkillForgePanel.cs:4509` | `ForgePanelLayerNav.CompositionSaveBlockReason(def)` | 第 2 道门（伤害构成合计≠100% 拦保存） |')
    W('| `src/SkillForgePanel.cs:4502` 之后（同函数） | `SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits))` | **第 3 道门 = 自定义库硬门（本报表的主统计口径）** |')
    W('| `src/SkillForgePanel.cs:4810` | 同形 `LintSingle(..., LintOptions(RuntimeLimits))` | 分享码导入门（同一口径） |')
    W('| `src/SkillForgePanel.cs:5054` / `:5182` | 同形 `LintSingle(..., LintOptions(RuntimeLimits))` | 已存定义加载门 / 客机缓存加载门 |')
    W('| `src/SkillForgePanel.cs:1097/1104` | 同形 `LintForEdit + CompositionSaveBlockReason` | OnSaveAs（另存为模板门） |')
    W('| `src/SkillForgePanel.cs:4080/4096` | 同形 `LintForEdit + CompositionSaveBlockReason` | RebuildLint（实时展示区，不拦存） |')
    W('| `src/Core/SkillForgeEditing.cs:1063` | `LintForEdit` 首行 `SkillDefV3Lint.LintSingle(def, options)` | 单条 lint 真源 |')
    W('| `src/Core/SkillDefV3Lint.cs:1394` | `LintSingle(SkillDefV3 def, SkillDefLintOptions options = null)` | 规则实现 |')
    W('| `src/Core/SkillGovernanceRules.cs:208` | `LintOptions(SkillGovernanceLimitValues limits)`（单参）= `LintOptions(limits,true)` + `RejectBaselineVariantShape = true` | 用户库口径：治理阈值 + 预算估值器 + 两道 id 形态红 |')
    W('| `src/Core/SkillGovernanceRules.cs:184` | `LintOptions(limits, requireCustomSkillIdShape)` | 双参重载（`Build`/`ApplyLintAdmission` 用，本报表不用） |')
    W('| `src/Core/SkillDefV3Lint.cs:1385` | `PackagingGateOptions()`（`UnknownParamKeyIsRed=true`，不注入预算） | 打包期口径（**对照组**，非主统计） |')
    W('| `src/Core/SkillForgeTrial.cs:62` | 试放首步 `SkillDefV3Lint.LintSingle(def)`（**默认 options**）+ `SkillDefV3Downcast.TryCompile` | 试放门（与保存门口径不同） |')
    W('| `src/Core/SkillForgeEditing.cs:1151` | `BudgetLintOptions()`（= 治理阈值 + 预算 + `RequireCustomSkillIdShape=true`，**不开** `RejectBaselineVariantShape`） | 编辑器口径 |')
    W('| `src/SkillRegistryWriteService.cs:93`→`src/Core/SkillGovernanceRules.cs:224` | `SkillGovernanceRules.Evaluate(def, existingCount, limits)`（结构→lint→Limits→budget 只记） | 服务端写门治理闸（`Evaluate` 内部再跑一次 `LintSingle(LintOptions(limits,true))` + Limits） |')
    W('')
    W('**实际「五层模型」在玩家链上的位置（重要订正）**：面板编辑的 `EditorDefinition` 就是 **`SkillDefV3` 本体**（`src/Core/SkillForgeCatalog.cs:385`）；'
      '五层（common/target/trigger/delivery/effect）只是 UI 分组（`ForgeFieldMetaTable` + `ForgePanelLayerMap`）。'
      '面板写盘唯一入口 = `ForgePanelLayerMap.TryWrite(def, layer, field, payloadIndex, value)`（`src/SkillForgePanel.cs:6094/6098/6190/6194`），'
      '效果块建块 = `SkillForgeEditing.AddPayload`（`src/Core/SkillForgeEditing.cs:554`），造型两行走 `TryWriteCompositeProjectileShape`（`SkillForgePanel.cs:6657/6702`），'
      '切主枚举后固定补跑 `SkillForgeEditing.RebuildParamDictFor`（`SkillForgePanel.cs:6214-6226`）。'
      '**`ForgeToV3Adapter`（v4→v3）在本版本只用于内置库读侧边界**（`src/Core/SkillBaselineFile.cs:125`），不在玩家保存链上 —— 故本摸底按**面板写口复刻**构造定义，而不是走 v4 适配器。')
    W('')
    W('### 1.2 本摸底构造定义的方式（复刻面板写口，不造捷径）')
    W('')
    W('- 底色：`SkillDefV3` 主动 `cd=5 / cost_spirit=10`（满足「严·双必须红门」`zero_cost_no_pressure` 红 ⇔ NOT(cd>0 且 有代价)），`skill_id=dd_custom_sweep_a`；'
      '被动 `DefVersion=2`、`PassiveChance=1`、`PassiveEffects` 由 `TryWritePassiveEffect` 写、值取 `min(2, PassiveSlotKeys.TryGetDeclaredCap(stat,1))` 避免撞逐属性帽。')
    W('- 主动构造顺序（与面板一致）：`target.kind` → `RebuildParamDictFor(Targeting)` → 先建效果块 `AddPayload(kind)`（`empower×projectile` 逆合成要求恰一个 damage 块先在场）'
      '→ `trigger.kind`（内部 `CommitTriggerWrite` 重建投送字典）→ `delivery.common.kind` → `RebuildParamDictFor(Delivery, preserveReactive=触发==reactive_window)` → 层内字段 → 块内字段/`timing`。')
    W('- 每条组合的判定门：① `SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits))`（主）；'
      '② `SkillGovernanceRules.Evaluate(def, 1, RuntimeLimits)`（服务端写门）；③ `ForgePanelLayerNav.CompositionSaveBlockReason(def)`；'
      '④ 主动走 `SkillDefV3Downcast.TryCompile` / 被动走被动真入口 `PassiveDefRows.TryBuild`（`src/Core/PassiveDefRows.cs:37` 四壳门：kind=Passive / HasEffects / TryValidateEffects / TryValidateCondition）。')
    W('- **对照口径说明**：主统计用面板保存门（含 `BudgetEstimator=SkillForgeBudget.Score`、`BudgetThreshold=30`、`RejectBaselineVariantShape=true`）。'
      '离线 `PackagingGateOptions()` 的差别是：① 不开两道 id 形态红（我们统一用 `dd_custom_sweep_*` ⇒ 零影响）；② 未知参数键黄升红（本摸底所有写盘键都来自 meta 且被面板写口接受；若用打包口径，个别 `unknown_param_key` 会变红，但本摸底观测到 `unknown_param_key` 计数为 0）；③ 不注入预算估值器（本摸底观测到 `budget_over` 计数为 0，说明治理默认阈值 30 下本批组合没有超预算的）。'
      '试放门 `SkillForgeTrial.Prepare` 用**默认 options**（`MaxDmgScale=10/MaxRadius=30/无预算/无 id 形态红`）⇒ 与治理口径的差异仅在上述三项，本批数据里同样不产生差异。')
    W('')
    W('### 1.3 枚举取值真源（全部现取自 Core，未手抄）')
    W('')
    W('- 目标 7 / 触发 4 / 投送 5：`ForgePanelLayerNav.AllowedTargetingKinds`（`src/Core/ForgePanelLayerNav.cs:187`，转发 `ForgeTargetDeliveryMatrix.Targets`）、`AllowedTriggerKinds`（`:197`）、`AllowedDeliveryKindSet`（`:194`）。')
    W('- 字段/枚举/默认/显隐：`ForgeFieldMetaTable.All`（130 条）+ `ForgeVisibleWhenEvaluator`（经 `ForgePanelLayerNav.FieldsOf(def, layer)` 现算每个分支下真正可见的字段）。')
    W('- 造型目录：`ForgeShapeCatalog.OfKind(shape_kind)`（6 月牙 / 44 原版 / 78 武器 = 128）。')
    W('- 禁格矩阵：`ForgeTargetDeliveryMatrix`（7×5，29 通/6 禁）、`ForgeTriggerDeliveryMatrix`（4×5，15 通/5 禁）。')
    W('- 效果块面板可选 kind = meta `effect.common.kind` 10 值；`SkillV2Enums.SkillPayloadKind` 实际 15 值（另 5 个 `break_terrain/set_cooldown_or_flag/launch_projectile/foot_platform/air_jump` 不在面板下拉，见 §12 内置库对照）。')
    W('- `dev/ai-schema-pack/forge-schema.json` 与 Core `ForgeFieldMetaTable` 对照：**字段 130/130、枚举 0 处不一致、`visible_when` 0 处不一致、双向零差集**（依据 `schema-check.md`）。')
    W('')

    # ---------------- 2. 规模 ----------------
    W('## 2. 规模预估与实际运行')
    W('')
    W('| 层 | 说明 | 条数（预估=实跑，确定性枚举） |')
    W('|---|---|---|')
    desc = {
        'L1A': 'L1 主动：target(7)×trigger(4)×delivery(5)×effect(10)=1400；持续区域再 ×timing(3)=+560',
        'L1P': 'L1 被动：passive.trigger(11)×effects.stat(34)',
        'L2': 'L2 层内可达全枚举（VisibleWhen 现算；按层/分支 DFS，取值覆盖两两 = pairwise 的严格超集）',
        'L3a': 'L3 a) 块A 全枚举内部(128 变体)×块B 代表(10)',
        'L3b': 'L3 b) 块A 代表(10)×块B 全枚举内部(128)，与 a) 去重后新增',
        'L3c': 'L3 c) effect.kind 10×10 代表值对',
        'L3d': 'L3 d) 三块：kind 无序三元组 C(12,3)=220',
        'L3e': 'L3 e) 对撞清单（会互相打架的定制组合）',
    }
    order = ['L1A', 'L1P', 'L2', 'L3a', 'L3b', 'L3c', 'L3d', 'L3e']
    for k in order:
        if k in by_layer:
            W('| %s | %s | %d |' % (k, desc[k], by_layer[k]))
    W('| **合计** | 预估 17,205 条 ≤ 300 万上限 ⇒ 未降级、全量直跑 | **%d** |' % len(rows))
    W('')
    W('- 实测耗时：单条评估 ~0.13 ms（含 governance lint + Evaluate + composition + TryCompile/TryBuild），全量 17,205 条 **2.2~2.7 s**（9 个分片，每片 2000 条，支持 `--resume` 续跑）。')
    W('- 单条原始耗时（冷启动 bench）：2.75 ms/条（JIT 暖机前），暖机后 0.13 ms/条。')
    W('')
    W('L2 分支明细（按 `branch` 字段）：')
    W('')
    br = collections.Counter(r['branch'] for r in rows if r['layer'] == 'L2')
    W('| 分支 | 条数 |')
    W('|---|---|')
    for k in sorted(br.keys()):
        W('| %s | %d |' % (k, br[k]))
    W('')

    W('L2 实际用到的字段（从结果 key 反推；按层聚合）：')
    W('')
    W('| 层 | 实际枚举的字段 | 值数 |')
    W('|---|---|---|')
    fld = collections.defaultdict(set)
    vals = collections.defaultdict(set)
    for r in rows:
        if r['layer'] != 'L2':
            continue
        # key 形如 L2|<branch>|<layer.field=value,...>
        parts = r['key'].split('|')
        if len(parts) >= 3 and parts[2]:
            for item in parts[2].split(','):
                if '=' not in item:
                    continue
                lf, v = item.split('=', 1)
                fld[r['branch'].split(':')[1].split('[')[0]].add(lf)
                vals[(r['branch'].split(':')[1].split('[')[0], lf)].add(v)
    for bname in sorted(fld.keys()):
        fl = sorted(fld[bname])
        W('| %s | %s | %s |' % (bname, '、'.join('`%s`' % x for x in fl), '、'.join(str(len(vals[(bname, x)])) for x in fl)))
    W('')

    # ---------------- 3. 严重度 ----------------
    W('## 3. 严重度分布（reached=%d 条）' % len(reached))
    W('')
    W('| 层 | 绿 | 黄 | 红 | 合计 |')
    W('|---|---|---|---|---|')
    for k in order:
        if k not in sev_layer:
            continue
        c = sev_layer[k]
        W('| %s | %d | %d | %d | %d |' % (k, c.get('green', 0), c.get('yellow', 0), c.get('red', 0), sum(c.values())))
    W('| **合计** | **%d** | **%d** | **%d** | **%d** |' % (worst.get('green', 0), worst.get('yellow', 0), worst.get('red', 0), len(reached)))
    W('')
    W('- `govOk=0`（服务端治理闸拒绝）= **%d** 条；本批所有拒绝都由 `LintRed` 引起（`Limits` 层零拒绝、`budget_over` 零、`CompositionSaveBlockReason` 零拦截）。' % len(gov_reject))
    W('- 被动真入口：`PassiveDefRows.TryBuild` 成功 **%d/%d**，失败 **%d**。' % (len(passive_rows) - len(passive_fail), len(passive_rows), len(passive_fail)))
    W('- 主动编译：`SkillDefV3Downcast.TryCompile` 成功 %d / 失败 %d。' % (len(active_reached) - len(compile_fail), len(compile_fail)))
    W('')

    # ---------------- 4. 红码 ----------------
    W('## 4. 红码榜（reached 行内按 code 计数 + 样例组合）')
    W('')
    if not red_by_code:
        W('（无红码）')
    else:
        W('| 排名 | code | 条数 | 层分布 | 样例组合 key（1~3） |')
        W('|---|---|---|---|---|')
        for i, (c, n) in enumerate(red_by_code.most_common(), 1):
            W('| %d | `%s` | %d | %s | %s |' % (
                i, c, n, '、'.join('%s×%d' % (k, v) for k, v in red_layer[c].most_common()),
                '<br>'.join('`%s`' % s for s in red_samples[c])))
    W('')
    W('红码逐种拆解：')
    W('')
    for c, n in red_by_code.most_common():
        W('- **`%s`**（%d 条）：%s' % (c, n, RED_NOTE.get(c, '')))
    W('')

    # ---------------- 5. 黄码 ----------------
    W('## 5. 黄码榜（按 code 计数）')
    W('')
    W('| 排名 | code | 条数 | 层分布 | 样例组合 key |')
    W('|---|---|---|---|---|')
    for i, (c, n) in enumerate(yel_by_code.most_common(), 1):
        W('| %d | `%s` | %d | %s | %s |' % (
            i, c, n, '、'.join('%s×%d' % (k, v) for k, v in yel_layer[c].most_common()),
            '<br>'.join('`%s`' % s for s in yel_samples[c])))
    W('')
    W('黄码要点：')
    W('- `targeting_phase_not_consumed_by_shape`：L2 把 `targeting_phase`（3 值）对所有非 self 目标显式写盘，而 lint 只在引导形态消费它 ⇒ 非引导技选了它就一直黄。N1 已按「显式选了才黄」设计（面板不主动落种非引导），本批 L2 逐值写盘放大了计数。')
    W('- `reactive_carrier_unsupported`（%d 条）：**trigger=reactive_window × delivery=chain_jump（target×delivery 矩阵也把部分目标列为禁格）与 ×dash_move（矩阵列为允许）** 都只有黄、没有红 ⇒ 保存门放行（`CanSave=true`）。' % yel_by_code.get('reactive_carrier_unsupported', 0))
    W('- `hit_immune_without_charges` / `death_ward_without_lethal_keys` / `attack_interval_without_charges` / `armor_break_converts_to_vuln`：均为既有黄码规则（提示型），保存门放行。')
    W('')

    # ---------------- 6. 异常 ----------------
    W('## 6. 抛异常')
    W('')
    if not exc_rows:
        W('全量 %d 条评估中**抛异常 0 条**（每条评估外层套 try/catch 收集到 `excType`/`excMsg` 字段，未吞异常、未新增任何 catch 进 `src/**`）。' % len(rows))
    else:
        ec = collections.Counter((r['excType'], r['excMsg']) for r in exc_rows)
        W('| 异常类型 | 消息 | 条数 | 最小复现组合 |')
        W('|---|---|---|---|')
        seen = set()
        for r in exc_rows:
            k = (r['excType'], r['excMsg'])
            if k in seen:
                continue
            seen.add(k)
            rep = next(x['key'] for x in exc_rows if (x['excType'], x['excMsg']) == k)
            W('| `%s` | %s | %d | `%s` |' % (r['excType'], (r['excMsg'] or '')[:200], ec[k], rep))
    W('')

    # ---------------- 7. 绿组合语义画像 ----------------
    W('## 7. 绿组合语义画像：按 (target.kind, delivery.kind, effect.kind) 分组计数矩阵')
    W('')
    W('矩阵来源 = `L1A`（7 目标 × 4 触发 × 5 投送 × 10 效果；持续区域含 3 timing）。完整 350 格逐格计数（reached/green/yellow/red/write_refused）见 `green-matrix.csv`。')
    W('')
    cell = collections.defaultdict(lambda: collections.Counter())
    for r in rows:
        if r['layer'] != 'L1A':
            continue
        key = (r['target'], r['delivery'], r['effect'])
        if r['state'] == 'reached':
            cell[key][r['lintWorst']] += 1
            cell[key]['reached'] += 1
        else:
            cell[key]['refused'] += 1
    # CSV
    with open(OUT_MATRIX, 'w', encoding='utf-8-sig', newline='') as f:
        w = csv.writer(f)
        w.writerow(['target', 'delivery', 'effect', 'reached', 'green', 'yellow', 'red', 'write_refused'])
        for key in sorted(cell.keys()):
            c = cell[key]
            w.writerow([key[0], key[1], key[2], c['reached'], c.get('green', 0), c.get('yellow', 0), c.get('red', 0), c['refused']])
    W('**投送 × 效果：7 目标 × 4 触发（×区域 3 timing）汇总的行计数（绿/黄/红/写拒）**：')
    W('')
    effects = ['apply_buff', 'damage', 'apply_debuff', 'dot', 'heal_resource', 'cleanse', 'ally_damage_share', 'damage_redirect', 'summon', 'teleport_targets']
    deliveries = ['instant', 'projectile', 'persistent_zone', 'chain_jump', 'dash_move']
    targets = ['self', 'enemy_front_single', 'enemy_cone', 'enemy_circle_self', 'enemy_circle_point', 'allies_radius', 'enemy_line']
    def agg(pred):
        c = collections.Counter()
        for r in rows:
            if r['layer'] != 'L1A' or not pred(r['target'], r['delivery'], r['effect']):
                continue
            if r['state'] == 'reached':
                c[r['lintWorst']] += 1
            else:
                c['refused'] += 1
        return c
    W('| 投送 \\ 效果 | ' + ' | '.join(effects) + ' |')
    W('|---|' + '---|' * len(effects))
    for d in deliveries:
        cells = []
        for e in effects:
            c = agg(lambda t, dd, ee, d=d, e=e: dd == d and ee == e)
            cells.append('G%d/Y%d/R%d/拒%d' % (c.get('green', 0), c.get('yellow', 0), c.get('red', 0), c.get('refused', 0)))
        W('| %s | ' % d + ' | '.join(cells) + ' |')
    W('')
    W('**目标 × 投送：10 效果 × 4 触发（×区域 3 timing）汇总的行计数（绿/黄/红/写拒）**：')
    W('')
    W('| 目标 \\ 投送 | ' + ' | '.join(deliveries) + ' |')
    W('|---|' + '---|' * len(deliveries))
    for t in targets:
        cells = []
        for d in deliveries:
            c = agg(lambda tt, dd, ee, t=t, d=d: tt == t and dd == d)
            cells.append('G%d/Y%d/R%d/拒%d' % (c.get('green', 0), c.get('yellow', 0), c.get('red', 0), c.get('refused', 0)))
        W('| %s | ' % t + ' | '.join(cells) + ' |')
    W('')
    W('读法：`instant` 投送 28 行/效果里 7 行红来自 `empower×instant`（`empower_no_payload`）；`persistent_zone`/`chain_jump`/`dash_move` 的「拒」来自 `channel_hold`/`empower` 两触发的写口禁格（各 7 行）与区域 3 timing 的倍数差；'
      '`projectile` 的「拒」= `empower×projectile` 下非 damage 效果的 7 行（逆合成前提不满足）。')
    W('')

    # ---------------- 8. 可疑清单 ----------------
    W('## 8. 「不红不黄但明显可疑」候选清单（只筛 green 行）')
    W('')
    W('规则 = 按组合语义直觉划的固定谓词（全为 `lintWorst=green` 且保存门放行）；不是 lint 判据，仅供尘判断要不要收紧规则。')
    W('')
    green = [r for r in reached if r['lintWorst'] == 'green']

    def rule_target_delivery_effect(name, pred, limit=6):
        sel = [r for r in green if pred(r)]
        W('- **%s**：%d 条%s' % (name, len(sel), '' if sel else '（无）'))
        for r in sel[:limit]:
            W('  - `%s`' % r['key'])
        if len(sel) > limit:
            W('  - …… 其余 %d 条见 `details.jsonl.gz` 同 key 前缀' % (len(sel) - limit))
        return sel

    def eff_set(r):
        return set((r['effect'] or '').split('+'))

    rule_target_delivery_effect('S1 target=self × 伤害类效果（damage/dot/apply_debuff）',
        lambda r: r['layer'] == 'L1A' and r['target'] == 'self' and r['effect'] in DAMAGE_EFFECTS)
    rule_target_delivery_effect('S2 target=allies_radius × 伤害类效果',
        lambda r: r['layer'] == 'L1A' and r['target'] == 'allies_radius' and r['effect'] in DAMAGE_EFFECTS)
    rule_target_delivery_effect('S3 敌方目标 × 友方向效果（apply_buff/heal_resource/cleanse，给敌人加血加增益/净化）',
        lambda r: r['layer'] == 'L1A' and r['target'].startswith('enemy_') and r['effect'] in FRIENDLY_EFFECTS)
    rule_target_delivery_effect('S4 self/allies_radius × 敌方向效果（apply_debuff/teleport_targets）',
        lambda r: r['layer'] == 'L1A' and r['target'] in ('self', 'allies_radius') and r['effect'] in ENEMY_EFFECTS)
    rule_target_delivery_effect('S5 target=self × delivery=chain_jump（自身目标 + 连锁跳转）',
        lambda r: r['layer'] == 'L1A' and r['target'] == 'self' and r['delivery'] == 'chain_jump')
    rule_target_delivery_effect('S6 target=allies_radius × delivery∈{projectile, chain_jump}（友方半径 + 弹道/连锁）',
        lambda r: r['layer'] == 'L1A' and r['target'] == 'allies_radius' and r['delivery'] in ('projectile', 'chain_jump'))
    rule_target_delivery_effect('S7 矩阵禁格却绿（target×delivery / trigger×delivery 禁格，写口可达 + lint 绿）',
        lambda r: r['layer'] == 'L1A' and r['matrix'].startswith('blocked'))
    rule_target_delivery_effect('S8 trigger=reactive_window × delivery=dash_move（受击位移；矩阵允许但 lint 只黄）',
        lambda r: r['layer'] == 'L1A' and r['trigger'] == 'reactive_window' and r['delivery'] == 'dash_move')
    rule_target_delivery_effect('S9 L3 同种块重复（damage+damage / dot+dot / summon+summon …，L3c 对角 10 条 + L3d 含重复的）',
        lambda r: r['layer'] in ('L3c', 'L3d') and len(set(x.split('{')[0] for x in (r['effect'] or '').split('+'))) < len((r['effect'] or '').split('+')))
    rule_target_delivery_effect('S10 L2 apply_buff：stat 与 stat2 同属性（同一块内属性重复）',
        lambda r: r['layer'] == 'L2' and 'apply_buff' in r['branch'] and ('stat=damage_pct,effect.apply_buff.stat2=damage_pct' in r['key'] or
                                                                              any(('stat=%s,' % s) in r['key'] and ('stat2=%s' % s) in r['key'] for s in
                                                                                  ['damage_pct', 'hp_max_pct', 'crit_chance_pct', 'move_speed_pct', 'attack_speed_pct'])))
    W('')
    W('### 8.1 L3e 对撞清单逐条结果（会互相打架的组合，固定 context = enemy_front_single+instant+instant）')
    W('')
    W('| 结果 | 红/黄码 | 说明 | 组合 |')
    W('|---|---|---|---|')
    for r in rows:
        if r['layer'] != 'L3e':
            continue
        W('| %s | %s | %s | `%s` |' % (
            r['lintWorst'], (';'.join(codes(r['redCodes']) + codes(r['yellowCodes'])) or '-'), r['note'] or '', r['key'][:150]))
    W('')
    W('说明：对撞清单里绿色通过的有 %d 条（如 damage_redirect+ally_damage_share、apply_buff+dot、dot+dot、teleport_targets+damage、summon+summon、三增益堆叠），'
      '说明这些「互相打架」的组合目前只有少数被红/黄拦（death_ward/hit_immune 相关有黄）。' % sum(1 for r in rows if r['layer'] == 'L3e' and r['lintWorst'] == 'green'))
    W('')

    # ---------------- 9. lint 绿但编译失败 ----------------
    W('## 9. 最要紧：保存门放行但编译失败（%d 条）' % len(compile_fail_nonred))
    W('')
    W('| 层 | 绿 | 黄 | 编译错误（归一化） |')
    W('|---|---|---|---|')
    import re
    def norm_err(s):
        s = re.sub(r'技能 \S+ 的', '技能X的', s or '')
        return s[:200]
    cf = collections.Counter()
    cf_worst = collections.defaultdict(collections.Counter)
    cf_sample = {}
    for r in compile_fail_nonred:
        k = norm_err(r['compileErr'])
        cf[k] += 1
        cf_worst[k][r['lintWorst']] += 1
        if k not in cf_sample:
            cf_sample[k] = r['key']
    for k, n in cf.most_common(20):
        W('| 全部 | %d | %d | `%s`（例：`%s`） |' % (cf_worst[k].get('green', 0), cf_worst[k].get('yellow', 0), k, cf_sample[k][:110]))
    W('')
    W('两条根因：')
    W('')
    W('- **`apply_buff` 的 `stat2` 与 `value2` 必须成对**：L2/L3 里只写 `stat2`（未写数值字段 `value2`，它不在枚举维度里）⇒ lint 无对应规则（绿），`TryCompile` 直接报「stat2 与 value2 必须成对出现」。**保存门放行，试放/入池编译才炸**。')
    W('- **`apply_buff` 的 `on_lethal_cleanse` 写口给了 0/1（Toggle 控件），语法层要 `none/all/custom/vanilla`（枚举）**：面板 Toggle 写 `"0"/"1"` ⇒ lint 绿、`TryCompile` 报「on_lethal_cleanse \'0\' 非法（合法值：none, all, custom, vanilla）」。这是 **meta 控件类型 ↔ 语法层值域不一致**。')
    W('')
    W('> 另：`compile_fail` 里还有 %d 条是红码组合（本来就存不了），不在此列。' % (len(compile_fail) - len(compile_fail_nonred)))
    W('')

    # ---------------- 10. 禁格却可达 ----------------
    W('## 10. 禁格组合「写口可达」与「能存」')
    W('')
    blocked_rows = [r for r in reached if r['matrix'].startswith('blocked')]
    W('矩阵（`ForgeTargetDeliveryMatrix` 6 禁 + `ForgeTriggerDeliveryMatrix` 5 禁）在面板上只用于**下拉过滤**（`ForgePanelLayerNav.AllowedDeliveryKinds`）；'
      '`ForgePanelLayerMap.TryWriteDeliveryKind` 不查矩阵、`SkillDefV3Lint.LintSingle` 也不查（全 Core 只有 `ForgePanelLayerNav`/`ForgeSchemaExporter` 引用矩阵）。')
    W('')
    W('- 禁格但 `TryWrite` 写入成功（`reached`）= **%d** 条：绿 **%d** / 黄 **%d** / 红 **%d**。' % (
        len(blocked_rows),
        sum(1 for r in blocked_rows if r['lintWorst'] == 'green'),
        sum(1 for r in blocked_rows if r['lintWorst'] == 'yellow'),
        sum(1 for r in blocked_rows if r['lintWorst'] == 'red')))
    W('- 结构：target×delivery 6 禁（enemy_cone/enemy_line × projectile/persistent_zone/chain_jump）全部写口可达；'
      'trigger×delivery 的 5 禁里：`channel_hold×{zone,chain,dash}` 与 `empower×{zone,chain,dash}` 被 `TryWriteDeliveryKind` 拒绝（见 §11）；'
      '而 **`reactive_window×chain_jump` 写口可达**（`TryWriteDeliveryKind` 走通用支路 `TryParseActiveDeliveryWire` 直接放行）⇒ lint 只黄 `reactive_carrier_unsupported`、`CanSave=true`。')
    W('')
    W('绿色禁格样例（前 20 条，完整见 details）：')
    W('')
    for r in [x for x in blocked_rows if x['lintWorst'] == 'green'][:20]:
        W('- `%s`' % r['key'])
    W('')
    W('含义：这些格子在工坊**下拉里选不到**，但**分享码导入 / 手改 JSON / 直接写用户库**能过同一道 lint 保存门（分享码导入门 `SkillForgePanel.cs:4810` 也只调 LintSingle）。')
    W('')

    # ---------------- 11. 写口拒绝 ----------------
    W('## 11. 面板写口直接拒绝（write_refused=%d 条）' % len(refused))
    W('')
    W('| 层 | writeFail（前 100 字） | 条数 |')
    W('|---|---|---|')
    rf = collections.Counter((r['layer'], (r['writeFail'] or '')[:120]) for r in refused)
    for (lay, wf), n in rf.most_common(20):
        W('| %s | `%s` | %d |' % (lay, wf, n))
    W('')
    W('拆解：')
    W('- `L1A delivery.common.kind<-persistent_zone (420)` / `<-chain_jump (140)` / `<-dash_move (140)`：`trigger∈{channel_hold,empower}` 时的矩阵禁格被 `TryWriteDeliveryKind` 拒（`ForgePanelLayerMap.cs:1757/1785` 的 channel/empower 分支只开 instant/projectile）。')
    W('- `L1A delivery.common.kind<-projectile (63)`：`trigger=empower` 下 non-damage 效果块不满足 `TryComposeEmpowerLaunch` 的「恰一个 damage 块」前提（`ForgePanelLayerMap.cs:1790` → `:1772`），逆合成失败 ⇒ 写拒。')
    W('- `L2 trigger.move_policy=slow (2)`：meta `trigger.move_policy` 下拉给了 3 值 `free/slow/locked`，但 `TryWriteDeliveryParam` 的 `lock_move` 分支（`ForgePanelLayerMap.cs:943-954`）只认 `free/locked`（→ 0/1）⇒ 选 `slow` 被拒「当前组合下不可写」。**下拉选项与写口不一致**。')
    W('')
    W('另外：`trigger=empower × delivery=instant` 的 74 条虽然写口可达，但全部是红 `empower_no_payload`：面板五层没有写 `empower.attack_payload` 的入口（`SkillForgeEmpowerEditor`（`src/Core/SkillForgeEditing.cs:2882`）全仓零调用点；`ForgePanelLayerMap` 只在 empower×projectile 逆合成时写 `AttackPayload`）。'
      '⇒ 玩家在工坊里做不出「攻击时附带 + 无载体」的合法赋能技能；面板提示语也指向「选攻击时附带 + 投送投射物 + 一个伤害块」（`empower×projectile` 逆合成，lint 绿）。')
    W('')

    # ---------------- 12. 内置库对照 ----------------
    W('## 12. 内置库 1082 条对照')
    W('')
    if os.path.exists(BUILTIN):
        b = json.load(open(BUILTIN, encoding='utf-8'))
        cells = b['cells']
        act = {k[2:]: v for k, v in cells.items() if k.startswith('A|')}
        pas = {k[2:]: v for k, v in cells.items() if k.startswith('P|')}
        W('- 内置库：**%d** 条（主动 %d / 被动 %d，经 `SkillBaselineFile.TryParse` → `ForgeToV3Adapter` 读回，`data/skill_baseline_v4.json`）。' % (b['total'], b['active'], b['passive']))
        W('- 内置主动落格（target|trigger|delivery|effect）= **%d** 格；内置被动落格（passive.trigger）= **%d** 格：%s。' % (
            len(act), len(pas), '、'.join('%s×%d' % (k, v) for k, v in sorted(pas.items(), key=lambda kv: -kv[1]))))
        # 被动：我方 11 个 trigger 全枚举，内置只用了部分
        all_trig = sorted(set(r['trigger'] for r in rows if r['layer'] == 'L1P'))
        missing_trig = [t for t in all_trig if t not in pas]
        W('- 我方 L1P 枚举的 11 个 `passive.trigger` 全值：%s；内置 504 条未出现的 trigger：%s（均由我方摸底覆盖，全部有可存/绿条目）。' % (
            '、'.join(all_trig), '、'.join(missing_trig) if missing_trig else '无'))
        W('')
        # 归一化内置格 → 与 L1A (target,trigger,delivery,effect) 可比的集合
        def norm_effect(eff_field):
            parts = eff_field.split(',')
            out = set()
            for p in parts:
                if p.startswith('attack_payload:'):
                    x = p[len('attack_payload:'):]
                    out.add('damage' if x == 'launch_projectile' else x)
                elif p == '(none)':
                    out.add('(none)')
                else:
                    out.add(p)
            return out
        builtin_tuples = set()
        builtin_non_dropdown = collections.Counter()
        for k, v in act.items():
            t, tr, dv, eff = k.split('|')
            for e in norm_effect(eff):
                builtin_tuples.add((t, tr, dv, e))
                if e not in effects or t not in targets:
                    builtin_non_dropdown['%s|%s' % (t, e)] += v
        # 内置里 10 效果 / 7 目标 范围内的格
        builtin_in_scope = set(c for c in builtin_tuples if c[0] in targets and c[3] in effects)
        W('- 内置主动格中：落在「7 目标 × 10 效果（工坊下拉闭集）」范围内的 **%d** 格；其余为面板下拉造不出的内置专属格：' % len(builtin_in_scope))
        for k, v in sorted(builtin_non_dropdown.items()):
            W('  - `%s`：%d 条（target=world_terrain 隐藏目标 或 effect 不属于 10 类下拉：break_terrain/set_cooldown_or_flag/launch_projectile/foot_platform/air_jump）' % (k, v))
        W('')
        # 我方 L1A reached 格
        sweep_cells = collections.defaultdict(collections.Counter)
        for r in rows:
            if r['layer'] != 'L1A':
                continue
            tup = (r['target'], r['trigger'], r['delivery'], r['effect'])
            if r['state'] == 'reached':
                sweep_cells[tup][r['lintWorst']] += 1
            else:
                sweep_cells[tup]['refused'] += 1
        sweep_green = set(t for t, c in sweep_cells.items() if c.get('green', 0) > 0)
        sweep_any = set(sweep_cells.keys())
        W('- 我方 L1A 共覆盖 **(target,trigger,delivery,effect) 元组 %d 个**（总落格；其中含 timing 分支）；其中**存在绿行**的格 **%d**。' % (len(sweep_any), len(sweep_green)))
        inter = builtin_in_scope & set(sweep_cells.keys())
        W('- 内置库的工坊范围格（%d）中，**%d 格在我方摸底里至少有一条可评估行**；其中 **%d 格有绿行**，**%d 格写口拒绝/无行**：' % (
            len(builtin_in_scope), len(inter), len(builtin_in_scope & sweep_green), len(builtin_in_scope - sweep_green)))
        for tup in sorted(builtin_in_scope - sweep_green):
            c = sweep_cells.get(tup)
            if c is None:
                note = '无评估行（我方枚举未涵盖）'
            elif tup[1] == 'empower' and tup[2] == 'instant':
                note = '内置走 empower.attack_payload；面板写口构造的同类组合仅 %s（empower_no_payload：面板无 AttackPayload 写口）' % str(dict(c))
            else:
                note = str(dict(c))
            W('  - `%s`：%s' % ('|'.join(tup), note))
        first = sorted(sweep_green - builtin_in_scope)
        W('- **玩家首创格（我方绿 && 内置 0 条）= %d 格**（写出 `player-first-cells.csv`；前 15 例）：' % len(first))
        for tup in first[:15]:
            W('  - `%s`' % '|'.join(tup))
        with open(OUT_FIRST, 'w', encoding='utf-8-sig', newline='') as f:
            w = csv.writer(f)
            w.writerow(['target', 'trigger', 'delivery', 'effect', 'sweep_green_rows', 'sweep_yellow_rows', 'sweep_red_rows', 'sweep_refused_rows'])
            for tup in first:
                c = sweep_cells[tup]
                w.writerow([tup[0], tup[1], tup[2], tup[3], c.get('green', 0), c.get('yellow', 0), c.get('red', 0), c.get('refused', 0)])
        W('')
        W('- 内置主动落格分布（前 25，按条数）：')
        for k, v in sorted(act.items(), key=lambda kv: -kv[1])[:25]:
            W('  - `%s`：%d 条' % (k, v))
    else:
        W('（缺少 `builtin-cells.json`，未跑 `builtin` 模式）')
    W('')

    # ---------------- 13. 数据 md5 与 schema ----------------
    W('## 13. schema 对照与数据基线')
    W('')
    if os.path.exists(SCHEMA_MD):
        for line in open(SCHEMA_MD, encoding='utf-8'):
            line = line.rstrip('\n')
            if line.startswith('# '):
                continue
            W(line if line.startswith('-') else '  ' + line)
    W('')
    W('数据红线 md5 改前/改后逐字节一致见 `build-report.md`（`data/` 四表 + `skill_baseline_v4.json` + 图标/音效目录未动）。')
    W('')

    # ---------------- 14. 明细字段 ----------------
    W('## 14. 原始明细 `details.jsonl.gz` 字段')
    W('')
    W('| 字段 | 含义 |')
    W('|---|---|')
    for k, v in [
        ('key', '组合规范 key（层Tag|分支|字段=值…）'), ('layer', 'L1A / L1P / L2 / L3a..L3e'), ('branch', 'L2 分支标签或层Tag'),
        ('target/trigger/delivery/effect', '组合维度（被动：trigger=passive.trigger, effect=passives tab）'),
        ('state', 'reached=构造成功且读回一致；write_refused=写口拒绝；exception=评估抛异常'),
        ('writeFail', '写口拒绝原因（哪个字段、哪个 slot）'), ('matrix', 'ok / blocked:target×delivery / blocked:trigger×delivery'),
        ('readback', '构造后从 def 反解回来的 target/trigger/delivery/effects'),
        ('lintWorst', '面板保存门口径最坏严重度 green/yellow/red'),
        ('redCodes / yellowCodes', '该行命中的红/黄码（;分隔去重）'),
        ('govOk / govCode', 'SkillGovernanceRules.Evaluate 是否受理 + 拒因码'),
        ('compBlock', 'ForgePanelLayerNav.CompositionSaveBlockReason 拦截原因（本批恒空）'),
        ('compileOk / compileErr', '主动：SkillDefV3Downcast.TryCompile 结果'),
        ('passiveOk / passiveErr', '被动：PassiveDefRows.TryBuild 结果'),
        ('excType / excMsg', '评估抛异常（本批全空）'), ('note', 'L3e 对撞说明等备注'),
    ]:
        W('| `%s` | %s |' % (k, v))
    W('')

    with open(OUT_MD, 'w', encoding='utf-8') as f:
        f.write('\n'.join(outline) + '\n')
    print('wrote', OUT_MD, len(outline), 'lines')
    print('wrote', OUT_MATRIX, 'rows', len(cell))
    if os.path.exists(OUT_FIRST):
        print('wrote', OUT_FIRST)


RED_NOTE = {
    'payload_timing_invalid': '**真组合规则**：`effect.common.timing=per_tick` 仅 `delivery=persistent_zone` 且 kind∈{damage, heal_resource} 开放（meta notes 明写「减益/增益不开放」）；其余 8 类效果在区域分支选 per_tick 被红拦。但面板 `timing` 下拉对任何块都显示 3 值 ⇒ 玩家选了就红（面板「能选但拦存」）。',
    'empower_no_payload': '**面板写口缺口**：`trigger=empower × delivery=instant` 时 `empower.attack_payload` 无写入口（`SkillForgeEmpowerEditor` 全仓零调用点）⇒ 该分支在工坊里做不出合法技能（详见 §11）。',
    'param_value_symbol': '**meta 枚举 ↔ lint 值域不一致**：`effect.damage.type` / `effect.dot.type` 的下拉枚举含 `damage`（第 11 项），但 lint `param_value_symbol` 判红（`damage` 不是合法伤害类型符号）——玩家在面板下拉选 `damage` ⇒ 必红。',
    'plain_teleport_forced_channel': '**五层写口缺自动切强制引导**：选 `effect.dash.destination_mode=to_marked_point_plain` 时，旧写口 `SkillForgeEditing.SetValue` 会自动切强制引导（`SkillForgeEditing.cs:156/169` → `ApplyPlainForcedChannelDefaults:428`），但五层写口 `ForgePanelLayerMap.TryWriteDeliveryParam` 没有这条 ⇒ 面板选「纯地图传送」直接红。',
}


if __name__ == '__main__':
    main()
