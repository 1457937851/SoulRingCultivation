#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""dev/gen_skill_docs.py —— 由四表 CSV 生成两份技能文档（单文件、模板内嵌、可 --check）。

真源：data/{wuhun,active_skill_defs,passive_skill_defs,skill_presentation}.csv（`|` 分隔，UTF-8）。
产物：docs/魂技一览.md（四表速查）、docs/技能定制表.md（人读工作表）。

设计要点
--------
1. **模板内嵌**：本文件即两份文档的完整模板源（含 §零 / §三 / §八 / §九 的 PRESERVE 原文），
   不依赖旧文档存在。改文档措辞 = 改本文件的模板常量，再重跑。
2. **Fail-Fast**：渲染前先校验四表不变量（行数 / skill_id 主键 / 枚举词表 / effects 键 / anim_spec 动作名），
   任一不满足即非零退出并给出人话原因，绝不静默降级。
3. **白名单单一真源**：枚举词表一律用正则从 `src/Core/SkillV2Enums.cs` 的 `*Names` / `EffectKeys` /
   `ConditionKeys` 数组解析，本文件**不抄第二套**；动作名白名单取 `dev/baselines/anim_triggers_baseline.json`。
4. **确定性**：输出无时间戳、无 git HEAD、无随机序；版本锚点 = 四表行数 + 四表 SHA-256 指纹
   （算法逐位复刻 `src/Core/HandshakeValidator.ComputeCoreCsvFingerprint`，与联机握手同口径）。
5. **--check**：只渲染到内存，与磁盘两份 md **逐字节**比对，一致 exit 0 / 不一致 exit 1（打印漂移行号）。

用法
----
    python dev/gen_skill_docs.py            # 生成（写盘）
    python dev/gen_skill_docs.py --check    # 只读校验（Gate f）
    python dev/gen_skill_docs.py --check --root D:/path/to/repo
"""

from __future__ import annotations

import csv
import difflib
import hashlib
import io
import json
import os
import re
import sys

# ---------------------------------------------------------------------------------------------
# 常量
# ---------------------------------------------------------------------------------------------

OVERVIEW_DOC = "魂技一览.md"
CUSTOM_DOC = "技能定制表.md"

# 渲染用换行：仓库已经把两份 md 钉成 `text eol=lf`（.gitattributes），生成器输出 LF 与之对齐，
# 无论本机 core.autocrlf 怎么设，checkout 出来都是 LF ⇒ Gate f 的逐字节比对跨机器也成立。
NEWLINE = "\n"

# anim_spec 语法关键字（`src/Core/SkillActionParser.Parse` 逐字对应）；其余 token 必须是基线 Trigger。
ANIM_SYNTAX_KEYWORDS = ("dash", "back", "block", "blocking", "delay", "hold", "seg", "spin")
# 解析器认的「明确不播动作」写法
ANIM_EXPLICIT_NONE = ("无动作", "不播放动作", "none", "-", "无")

# 词表语义（人读列；数值/次数一律由 CSV 现算，不留第二套数据）
TARGETING_DOC = {
    "self": ("只作用于自身（含自身增益 / 护盾 / 治疗 / 食物）", "`target_params` 一般为空"),
    "enemy_front_single": ("正前方单体", "`range`"),
    "enemy_cone": ("前方扇形", "`angle` + `range`"),
    "enemy_circle_self": ("以自身为中心的圆形区域", "`radius`"),
    "enemy_circle_point": ("以指定点（`range` 内）为中心的圆形区域", "`radius` + `range`"),
    "enemy_line": ("直线穿透", "`length` + `width`"),
    "allies_radius": ("半径内友军（含自身，看 buff 语义）", "`radius`"),
    "world_terrain": ("地形 / 建筑 / 作物（采矿、修复、催熟、铺地）", "`radius`（部分带 `range`）"),
    "none": ("已定义、四表未使用", "—"),
}

DELIVERY_DOC = {
    "instant": ("立即结算（最常见）", "—"),
    "projectile": ("飞行物", "`speed` + `pattern`"),
    "chain_jump": ("连锁跳", "`count`"),
    "dash_move": ("位移型", "`distance`"),
    "persistent_zone": ("持续领域", "`duration` + `tick_interval`"),
    "channel_hold": ("引导持续", "`duration` + `lock_move`"),
    "reactive_window": ("反应窗口（格挡 / 受击触发）", "`window` + `charges`"),
    "empower": ("已定义、四表未使用（赋能态：施放不发射，窗口内每次合格攻击携带效果块）", "—"),
    "none": ("已定义、四表未使用", "—"),
}

PAYLOAD_DOC = {
    "damage": "伤害结算（`scale` / `ratio` / `type` / `composition`）",
    "dot": "持续伤害（`duration` / `interval` / `ratio`）",
    "heal_resource": "回资源（生命 / 耐力 / 魂力；`resource` / `amount`）",
    "apply_buff": "给己方挂限时增益（`stat` / `value` / `duration`，可双属性 `stat2` / `value2`）",
    "apply_debuff": "给敌方挂减益或控制（眩晕 / 减速 / 击退 / 嘲讽）",
    "cleanse": "净化负面状态（`count`）",
    "break_terrain": "改地形 / 采矿（`radius` / `mult` / `mask`）",
    "set_cooldown_or_flag": "置冷却或置标记（`flag` / `cooldown`）",
    "ally_damage_share": "伤害分担（友军受到的伤害按比例转给施法者）",
    "summon": "召唤本地剪影幻影（`count` / `duration` / `scale` / `formation` / `radius`；零 ZDO）",
    "teleport_targets": "把选中目标挪位（`destination_mode` / `radius` / `count`；schema 已登记，权威执行归传送链路）",
    "launch_projectile": "发射投射物（`direction` / `speed` / `distance` / `min_distance` / `radius` / `count` / `pierce` / `pattern` / `prefab`；赋能命中时从刀锋用出剑气，命中只判一次）",
    "damage_redirect": "伤害重定向（`redirect_mode` / `ratio` / `radius` / `count` / `self_take_pct`；受伤时把伤害分给周围的怪或转给己方建筑，每只各吃全额）",
    "foot_platform": "脚下平台（空中漫步 / 水上行走；`platform_mode` / `platform_thickness` / `descend_speed`；纯本地组件，零 ZDO）",
    "air_jump": "空中多段跳（开关期间在空中可再蹬一脚，扣魂力 + 照扣原版体力；`air_jump_count` / `air_jump_spirit` / `air_jump_up_speed`）",
}

SPECIAL_DOC = {
    # 模块组装化批 B5b：战斗 4 值（ally_damage_share / special_traversal / death_ward_seal /
    # orbit_weapon_volley）已随 SkillV2Enums 硬退役 ⇒ 从本语义字典摘除；它们的能力现在分别由
    # ally_damage_share **载荷**、delivery=dash_move + mode=、apply_buff stat=death_ward、
    # channel_hold × projectile（guide_orbit）承载。
    "valheim_world_hook": "原版世界交互钩子（建筑修复 / 采矿 / 催熟 / 耕种 / 拆除返还）",
    "spawn_obstacle": "生成限时实体障碍",
    "conjure_food": "召唤食物 / 特饮成品（进背包随时取食，冷却按配方独立）",
    "foot_platform": "脚下平台的执行口（纯本地 GameObject，零 ZNetView / ZDO / RPC；开关存续即存在）",
    "air_jump": "多段跳的执行口（`Character.Jump` 前缀接管：空中补竖直速度，次数与魂力记账）",
    "craft_workshop": "制作工坊的执行口（逐旗标登记制作能力：免工作台 / 瞬间完成 / 升级上限 / 匠神附体；能力状态挂开关态，关/魂尽/死亡/换魂/退世界/定义卸载六条自动失效）",
}

MODE_DOC = {
    "permanent": "常驻：无需触发器，`trigger` 必须为 `none`",
    "conditional": "条件：依赖状态条件（半血 / 背击 / 脱战）",
    "event": "事件：由战斗事件驱动（命中 / 受击 / 击杀 / 格挡 / 翻滚）",
    "aura": "光环：对半径内队友常驻生效",
    "true_body_link": "真身联动：平时小额常驻 + 武魂真身期间同批全额翻倍并脉冲领域",
}

TRIGGER_DOC = {
    "none": "无触发（常驻 / 事件 / 光环由 `mode` 决定）",
    "hp_below": "自身血量低于阈值时（`condition` 的 `hp_pct`）",
    "backstab": "背击命中时",
    "on_hit": "命中时",
    "on_hit_taken": "受击时",
    "on_kill": "击杀时（与击杀奖励同一结算点）",
    "on_block": "成功格挡时",
    "on_dodge": "翻滚起始帧",
    "out_of_combat": "脱战状态下",
    "ally_aura": "光环：12 米内队友常驻（半径恒缺省；`condition` 半径键已随 legacy 退役）",
    "true_body_active": "武魂真身激活期间（以 12 米为界持续展开领域；`condition` 半径/时长键已随 legacy 退役）",
}

SCOPE_DOC = {
    "blunt": "钝击流派", "slash": "斩击流派", "pierce": "穿刺流派",
    "fire": "烈焰元素", "frost": "冰霜元素", "lightning": "雷电元素", "poison": "剧毒元素",
    "undead": "亡灵", "two_handed": "双手武器", "ranged": "远程", "shield": "盾",
    "dash": "位移", "heal": "治疗", "all": "通用", "aoe": "范围", "control": "控制",
    "projectile": "投射物", "channel": "引导",
}

# 旧文档 §一 的 16 个 effect_id → 现字段对照（说明性过渡，不是真源；四表里这些词 0 命中）
LEGACY_EFFECT_MAP = [
    ("aoe", "`enemy_circle_self` + `instant` + `damage`"),
    ("damage", "`enemy_front_single` + `instant` + `damage`"),
    ("control", "任意 `targeting` + `apply_debuff`（眩晕 / 减速 / 击退）"),
    ("line", "`enemy_line` + `projectile`"),
    ("chain", "`chain_jump`"),
    ("dash", "`dash_move` + `special_traversal`"),
    ("burst", "`instant` + `multi_hit`（或同技两块 `damage`）"),
    ("nova", "`enemy_circle_self` + `instant` / `persistent_zone`"),
    ("heal", "`heal_resource`（`resource=hp`）"),
    ("cleanse", "`cleanse`"),
    ("shield", "`apply_buff`（护盾账本）"),
    ("taunt", "`apply_debuff` + 嘲讽 RPC（`DdTauntEnemy`）"),
    ("support", "`apply_buff`（限时增益）"),
    ("mobility", "`dash_move` 或 `apply_buff`（移速）"),
    ("summon", "`summon`（本地剪影）或 `spawn_obstacle`"),
    ("projectile", "`delivery=projectile`"),
]

# 定制表 §二「名实校验」列的人工复核值：按 skill_id 搬运保留（只有已人工复核过的 4 个武魂有值）
CHECK_NOTES = {
    "W15_P01": "名符（原「矿脉破甲」已改名）",
    "W15_P02": "名符",
    "W15_P03": "名符（引擎已补 `pickaxe → blunt` 标签映射，现真实生效）",
    "W15_P04": "名符（原「矿脉感知强化」已改名）",
    "W15_P05": "名符",
    "W15_P06": "名符",
    "W15_P07": "名符",
    "W15_P08": "名符（流派门随 P03 一并修复）",
    "W15_P09": "名符",
    "W16_P01": "名符（旧口径「建造 -20% 材料」不存在，已废）",
    "W16_P02": "名符（原「拆解回收」名不副实，已改名）",
    "W16_P03": "名符（W16 伤害 `type=blunt`，真命中）",
    "W16_P04": "名符（原「采集效率」已改名）",
    "W16_P05": "名符",
    "W16_P06": "名符",
    "W16_P07": "名符",
    "W16_P08": "名符",
    "W16_P09": "名符",
    "W17_P01": "名符",
    "W17_P02": "名符",
    "W17_P03": "名符（原「采集效率」已改名）",
    "W17_P04": "名符",
    "W17_P05": "名符",
    "W17_P06": "名符",
    "W17_P07": "名符",
    "W17_P08": "名符",
    "W17_P09": "名符",
    "W22_P01": "名符",
    "W22_P02": "名符",
    "W22_P03": "名符",
    "W22_P04": "名符",
    "W22_P05": "名符",
    "W22_P06": "名符",
    "W22_P07": "名符（团队光环真实同步到队友）",
    "W22_P08": "名符",
    "W22_P09": "名符",
}

# 逐武魂人工注记（规则而非数据，CSV 里看不出来），键 = wuhun_id；pre = 表前，post = 表后
SECTION_NOTES = {
    ("W15", "active"): {
        "pre": ["**M5-09 S6 重写**：与 `data/active_skill_defs.csv` + `data/skill_presentation.csv` 逐行对齐"
                "（旧五表口径已废）。「系别 / CD / 魂力 / 目标 / 效果」均取自真源。"],
        "post": ["注：A03「地刺」系别标「控制」但负载只有伤害原语（无控制），属**系标签名不副**，低优先待议；"
                 "A09「岩肤」与 A04「石肤」同效（CD/魂力略低），命名审计后两者并存。"],
    },
    ("W16", "active"): {
        "pre": [],
        "post": ["注（M5-09 实现口径）：A03 的 50% / 20 秒、A06 / A09 的 50% 全部**由状态账本 `build_cost_scale_pct` 驱动**"
                 "（取 HUD 条目最大值），队友端收到 `DdApplyAllyBuff` 后**同样真实享受折扣**（原实现只认本地 W16，已修）。"
                 "A02 的描述半径 15 米是运行时真值；A07 返还按**实耗**（`dd_spent_res`）结算，不是按配方全额。"],
    },
    ("W17", "active"): {
        "pre": [],
        "post": ["注：A07「沃土」原描述「种植收获 +30%」无对应常数，现描述按真源改正（催熟加速 + 生长光环）；"
                 "A08 由「荆棘」更名「藤甲」，因为实现里**零反伤**。"],
    },
    ("W22", "active"): {
        "pre": ["**M5-09 S5 扩池**：W22 主动候选池由 9 条扩到 **10 条**（第 10 条 `W22_A10`「生命链接」，复制 W17_A09 口径）。"
                "玩家仍只持 **9 个技能位**（`MaxSkills=9`），第 10 条只是池子更深，不新增键位、不动槽位 UI。"],
        "post": ["注：A02 / A03 是 `SoulFoodTrack.Meal`（**占食物栏**），A04 / A05 是 `Elixir`（不占食物栏），"
                 "与原版蜜酒双向互斥；「顺手把汤分给人」的团队向是 A06–A10。"],
    },
    ("W15", "passive"): {
        "pre": ["**M5-09 S6 重写**：与 `data/passive_skill_defs.csv` 逐行对齐。「模式 / 触发 / 流派标签 / 效果」均取自真源。"],
        "post": [],
    },
}

# ---------------------------------------------------------------------------------------------
# PRESERVE 原文（逐字节保留；只允许本文件里这一份，禁止再从旧文档读）
# ---------------------------------------------------------------------------------------------

ZERO_SECTION = r"""## 零、技能命名总原则（硬约束）

`name_base` 与 `display_desc` 只允许描述**已经实现**的效果，不得承诺实现里不存在的机制。本原则约束后续所有新增/修改技能（M5-09 起）。

| 红线 | 反例（本单已修） | 现行正确写法 |
|---|---|---|
| 不加盾不叫「护盾」 | W15_A09 / W16_A08 原「护盾」实为物理抗性 +18（无护盾条） | 「岩肤」 |
| 无反伤不叫「荆棘」 | W17_A08 原「荆棘」实为零反伤的物理抗性 buff | 「藤甲」 |
| 不免费不叫「免费建造」 | W16_A03 原「免费建造」实为 20 秒木石材料减半 | 「省材建造」 |
| 无高亮不叫「感知 / 视野」 | W15_A06 原「矿脉感知」实为负重上限 +50（后调 +150） | 「负重如山」 |
| 无加速不叫「加速」 | W15_A05 原「挖掘加速」实为耐力回复 +15；W17_A03 原「采集加速」同理 | 「耐力回涌」/「体力回涌」 |
| 名字覆盖不到效果就降级表述 | W16_P02 原「拆解回收」实为负重 +30 | 「铁肩负重」 |

- 数值必须与 CSV 真源逐字一致（百分比 / 半径 / 持续秒数），**不得拿配置默认值当描述依据**（`[武魂武器] 天工锤省材系数` / `天工锤省材秒数` 只是兜底，真源是 payload 与账本）。
- 描述里写「团队 / 友军 / 光环」时，必须是**真跨端生效**的（RPC 广播或远端本地重建），单人自治效果一律写「自身」。
- 改名必须**同时**改 `data/skill_presentation.csv` 的 `effect_text`，否则音效/文案表仍在喊旧名。
- 任何改名 / 改值 / 加行都会变更四表 SHA-256 指纹 → 联机朋友**必须整体换包**，并在 `dist/DouluoDalu/CHANGELOG.md` 记一条。
- `Data/skill_baseline_v4.json`（内置技能库，随包只读定义库）**与四表同权进联机指纹**：改它一个字节同样要整包换。**四表 SHA 相同 ≠ 玩法一致**：还差内置库字节一致（指纹第二输入）+ 同一版本 DLL（器武魂 170 行运行时退役等口径随 DLL 走）。"""

ACTION_SECTION = r"""## 三、可用动作清单（Animator Trigger）

原版 Player 共 150 个 Animator 参数，可直接用的动作：

| 分类 | 可用动作 |
|---|---|
| 剑/大剑 | swing_longsword0 swing_longsword1 swing_longsword2 sword_secondary greatsword0 greatsword1 greatsword2 greatsword_secondary |
| 斧/双手斧 | swing_axe swing_axe0 swing_axe1 swing_axe2 axe_secondary battleaxe_attack0 battleaxe_attack1 battleaxe_attack2 battleaxe_secondary dualaxes0 dualaxes1 dualaxes2 dualaxes3 dualaxes_secondary |
| 锤/战锤 | swing_hammer swing_sledge mace_secondary |
| 长枪/战戟 | spear_poke spear_throw atgeir_attack0 atgeir_attack1 atgeir_attack2 atgeir_secondary |
| 匕首/双匕 | knife_stab knife_stab0 knife_stab1 knife_stab2 knife_secondary dual_knives dual_knives0 dual_knives1 dual_knives2 dual_knives_secondary |
| 拳 | unarmed_attack0 unarmed_attack1 unarmed_kick |
| 弓/弩 | bow_fire bow_aim(hold) crossbow_fire reload_crossbow(hold) reload_crossbow_done |
| 法杖 | staff_fireball0 staff_fireball1 staff_rapidfire staff_shield staff_summon staff_charging(hold) staff_charge_attack staff_thrust staff_thunder staff_frostorb staff_lightningshot staff_trollsummon recharge_lightningstaff(hold) |
| 工具 | swing_pickaxe swing_hoe scything shovel0 shovel1 shovel2 shovel_secondary fishingrod_throw place_feast |
| 通用 | dodge gpower jump stagger knockdown attack_abort eat interact block(hold bool: blocking) |
| 情绪/姿态 | emote_roar emote_challenge emote_cheer emote_flex emote_point emote_wave emote_bow emote_kneel emote_sit(hold) emote_cower emote_cry emote_despair emote_laugh emote_shrug emote_headbang emote_dance emote_thumbsup emote_comehere emote_nonono emote_blowkiss emote_toast emote_rest emote_relax emote_vibe emote_loveyou emote_drink |
| 死亡 | death0 death1 death2 |

> 注：`blocking` 是 Bool（持续按住的格挡姿态），其它 emote_* 基本是 Trigger。`staff_charging`/`bow_aim`/`reload_crossbow` 是 Bool。
>
> 注：`reload_crossbow_done`（弩装填完成）已按端内 `dd_animplay reload_crossbow_done -> trigger` 定性为真实 Trigger，此前属文档漏抄。门禁（`dev/check.ps1` Gate c 动作名白名单）以端内 `dd_animdump` 导出的运行时 Animator 参数基线为准，本清单由 `check-table-whitelist` 与基线互审，请勿仅凭手抄增删。"""

TRUEBODY_SECTION = r"""## 八、真身怪物动作（非玩家基线，不入门禁）

本节记录**武魂真身（I，怪物形态）**可用的原版怪物 Animator Trigger，以及 S08 的端内 probe 结论（端内 probe，2026-11 采集；本文件由四表生成，probe 结论属人工留档、不随四表变化）。它与 §三「可用动作清单」是**两套不同口径**，请勿混填：

| 维度 | §三 玩家基线 | 本节 真身怪物动作 |
|---|---|---|
| 适用对象 | 玩家本体（原版 Player Animator，150 参数） | 真身克隆体（原版怪物 Animator，逐兽不同） |
| 动作名落点 | CSV `anim_spec` 列 + §三白名单 | **只留 Core 运行时表 `src/Core/TrueBodyInputRules.cs`**（`ActionName` 字段 / 注释），**不进 CSV `anim_spec`，不进 §三** |
| 门禁校验 | `dev/check.ps1` Gate c/e 文档互审：§三每个纯 Trigger 名必须命中 `dev/baselines/anim_triggers_baseline.json` | **不在门禁扫描范围**（GateTool 只解析「## 三 … ## 四」区间内表格的 `\| 分类 \| 可用动作 \|` 第三列） |
| 播放方式 | 玩家 Animator `SetTrigger` | 克隆体驱动 `DdTrueFormAnimDriver.TryTestTrigger(name)`（先校验该参数是否 Trigger，命中才 `SetTrigger`，否则报 `not-a-trigger-on-clone`） |
| 采集方式 | `dd_animdump`（玩家 150 参数基线） | 端内 `dd_trueanim dump` / `dd_trueanim trigger <name>` / `dd_trueanim mb` |

**输入映射载体**：真身输入映射对四表（wuhun / active / passive / presentation）**零增行**（行数以本文件头部的版本锚点为准，不在此重复写死）。**Boss 真身**（S01~S08）沿用旧路径：左键 / 重击位（物理键＝鼠标中键；旧称「右键」）/ 槽 1–6 怪物技一律复用既有 `active_skill_defs.csv` 行（含该行自身的 cd），由 `SkillPrimitiveRunner.Execute` 统一执行。**兽武魂真身（2026-12-18 重做；口径卡 K1/P3/P4/P8/K11）**：只剩**普攻键（鼠标左键，轮播整池）＋Y 飞行（6 只翼兽）**；招式走 `BeastAttackRuntime.TryExecute` 的怪物原生招路径（动作 / 判定 / 命中帧 / 元素比例取自怪物资产，伤害总量按玩家属性），**不再复用 `active_skill_defs.csv` 行**；鼠标中键与槽键 1–6 在兽真身下作废，4 条兽机制位（B15 分裂 / B20 投虱 / B27 树根 / B04 角挑）废止，B04 灵鹿进随机池黑名单。**两处改值例外**（都只改既有行、不新增行）：① 本窗 M9 Boss 追平波 P0-1 把 `S06_A08` 俯冲的 delivery 由 `instant` 改为 `dash_move`（distance=6，补回原版蜂后的冲锋位移）；② 他窗 S07 重定位波片 2 把 `S07_A03`「青焰腾跃」整行替换为「陨石天降」（`dash_move` distance 7→60 + `destination_mode=to_marked_point`）。改现有行会变四表 SHA-256 指纹，联机朋友需整体换包（§零）。缺口位（召唤 / 分裂 / 挑飞等无 CSV 载体）在 Core 表里以 `SkillId = null` 表达，归 M5-04 / 后续运行时定义。

**Boss 武魂真身（2026-12-19 重做；K-B1/K-B13/K-B14/K-B15）**：8 只 Boss（S01–S08）与兽武魂真身同一路重做——**鼠标左键＝普攻键（鼠标左键，轮播整池）**：按顺序轮播这只 Boss 自己的原版招（全 8 只共 34 条：S01 3／S02 2／S03 2／S04 5／S05 3／S06 5／S07 7／S08 7；从 47 条原版招剔 13 条：无伤嘲讽／召敌对怪／动作载体／重复动作），动作 / 判定 / 命中帧 / 元素分量取自怪物资产，伤害总量按玩家属性；**Y 飞行只保留 6 只翼兽**（含 S04 冰霜龙母，不改）。**保留 8 个槽键独特招（K-B13）**：S02 槽1Z 召根／S03 槽1Z 召软泥＋槽2B 混召／S06 槽2B 召虫＋槽3N 闪烁／S07 槽1Z 陨石雨＋槽3N 陨石天降（CD 300s）／S08 槽3N 召触手；**其余槽键与鼠标中键全部退役 no-op**。**召唤平衡（K-B14/K-B15）**：5 个召唤键每次施放召满上限（召根 15／召软泥 3／混召 4／召虫 5／召触手 9）、Boss 真单位 TTL 30s、CD 60s、同一角色全局一批（新召唤立刻销毁该角色上一批跨键召唤物；工坊 bind=false 不受影响）。Boss 左键/退役口径不再复用 `active_skill_defs.csv` 行（保留机制位是手写机制代码；CSV 行仍是常态魂技真源、一字不改）。叫法：Boss 左键「普攻键（鼠标左键，轮播整池）」、保留槽仍叫「槽N」、中键退役不再叫「重击键」；HUD 走第三形态（单行轮播＋六槽环只显示保留槽）。玩家版说明见 `docs/玩家手册.md` §3.6.3。

### S08 冰霜之王（FrozenKing_p3 克隆体）probe 结论（m16 立项重取）

> **对象已更换（m16，2026-12-04 尘裁决）**：S08 从 `JotunWarrior`（纯物理剑斧战士）换成 **`FrozenKing_p3`**（真正的冰霜 Boss 三阶段完全体）。下面全部是**新对象**的端内实测（`E:/tools/dd-backlog/frozenking-forensics.md` §gap-1/2/5/6/7，2026-12-03 探针采集），旧的 JotunWarrior 14 个 Trigger 结论随对象更换整体退役。

端内实测方式：一次性探针 `dd_frozenprobe` + `dd_trueanim dump` / `dd_trueanim trigger <name>`，克隆链路 `[TrueForm] S08 -> FrozenKing_p3 h=11.00 desired=1.00x1.00x1.00 localScale=0.77`（玩家根 scale 1.30 补偿后 1.00）。

- **克隆链路全通**：静态包围盒 17.921 × **11.004** × 13.15，h=11.00 ≥ 3.0m ⇒ 走原大规则 k=1，**零尺寸特判**；P3 override 控制器（`FrozenKing_p3_OverrideController`，base=`FrozenKing_animator`）**不替换任何攻击 clip**（29 clips 逐个同名），所以事件数与 base 一致。
- **克隆体真实 Trigger 共 18 个**：`jump`、`wakeup`、`stagger`、`attack_taunt`、`attack_chain_whirl`、`attack_jump`、`attack_punch_aoe`、`attack_chain_slamL`、`attack_chain_slamR`、`attack_chain_slamL_double`、`attack_chain_slamR_double`、`attack_chain_sweepL`、`attack_chain_sweepR`、`attack_spike_rain`、`attack_rush`、`attack_chain_flurry`、`attack_double_sweep`、`spawn`（攻击白名单 14 个 = 18 − jump/wakeup/stagger/attack_taunt）。
- **八招映射全部有实测载体**：左键 `attack_chain_slamL_double` / 右键 `attack_double_sweep` / 槽1 `attack_chain_whirl` / 槽2 `attack_spike_rain` / 槽3 **`spawn`** / 槽4 `attack_punch_aoe` / 槽5 `attack_chain_flurry` / 槽6 `attack_rush`。**注意触手召唤的真实 anim 是 `spawn`**（`attack_tendrilspawn` 不存在，实测确认）。
  - 注（2026-12-18 B10 追加）：此处的「左键 / 右键 / 槽 1~6」是 **Boss 真身**槽位旧叫法，槽位语义保留；其中「右键」物理键实为**鼠标中键**（`ZInput "SecondaryAttack"`）。兽武魂真身同日重做后只剩普攻键（鼠标左键，轮播整池）＋Y 飞行，与本条无关。
- **无编号名问题**：FrozenKing 全武器 `randAnim = 0`（不同于 S02 `stomp0/stomp1`、S03 `punch0/punch1`、S06 `attack_slash1..4` 那类坑）。
- **多跳按 clip Hit 事件**（`CharacterAnimEvent.Hit()` 与 `OnAttackTrigger()` 同义）：旋风 2 跳（1.226/2.449s）、拳震 3 跳（1.239/2.145/3.080s）、乱舞 4 跳（2.457/2.550/2.637/2.731s，0.274s 内连打）、双横扫 2 跳（0.887/2.033s）、砸击 1 跳（1.429s）。武器上的 `bursts = 4` 是 **Area 路径死字段**（`Attack.cs:784/800` 只在 Projectile 路径消费）——mod 侧按时刻表调度 N 次载荷，**不读 bursts**。
- **冰刺雨是「斜射」不是「自由落体」**：`spawn_frozenking_spikerain` 的 `m_projectileVelocity = 15`（`VelocityMax = 0` 固定）、prefab `gravity = 15`、`groundOffset = 15`、`spawnRadius = 30`；而 `SpawnAbility.SetupProjectile` 传 **`hitData = null`**（`SpawnAbility.cs:311-321`）⇒ 直放载体**无法注入 mod 计划伤害**，故走路线 B（mod 自管撒布，逐发 `Instantiate` + `Setup` 注入）。
- **召唤链**：`tendrilspawn` 武器 → `spawn_tendril` → **Tendril×9**（HP80 / faction=Boss / 无 CharacterDrop / CTD 9~12s / `randomWeapon=[tendril_attack]`，aiRange40 的**远程闪电投掷手**，弹体复用 `JotunWitch_projectile_lightningbolt`）⇒ 走范式 B 真单位，不直放载体（SpawnAbility 不友方化）。
- **克隆体天然无害**：P3 根上的 `MovementDamage` / `RunHitDamager` 只在 Visual 子树之外，克隆只取 Visual ⇒ 不进克隆；`AnimationEffect` 在克隆根上保留但引用双 null（m15 结论），演出全部由 mod 直放，**不依赖 AnimationEffect**。
- **克隆体无飞行参数**（`flyParam=0 / flyTrig=0`）：真身飞行演出若需要，得另立裁决（本波不做）。
- **克隆体已剥离 AI 与音效**：`dd_trueanim mb` 显示克隆体挂载的 MonoBehavior 仅为 `LevelEffects`、`DdTrueFormAnimDriver`、`AnimationEffect`；**无 `MonsterAI`**，audioSources = 0。

#### S08 probe 结论补记（2026-12-19 Boss 真身重做）

- **口径**：上面「S08 冰霜之王（FrozenKing_p3 克隆体）probe 结论」与「真身施法动作映射」两节是 m16/m15 时点「左键 / 右键 / 槽 1~6 绑 mod 真身技」的历史记录，原文保留；2026-12-19 起 S08 真身＝左键轮播原版招池 7 条 ＋ 槽 3 N 召触手保留 ＋ 其余槽键与鼠标中键退役 no-op（规格 `.scratch/mp-boss-truebody/spec-boss-truebody-v1.1.md` §2／v1.2 §S1~S3）。
- **S08 左键轮播池 7 条**：FrozenKing_p3 武器池原 8 条剔 1 条（`#6` 原版召触手，判据 ④a 刷敌对怪）；**6 条多段招全在 S08**——`attack_punch_aoe` 拳震 3 段（1.239／2.145／3.080s）／`attack_chain_flurry` 锁链乱舞 4 段（2.457／2.551／2.637／2.731s）／`attack_double_sweep` 双横扫 2 段（0.887／2.033s）／`attack_chain_whirl` 锁链旋风 2 段（1.226／2.449s）／`attack_chain_slamL_double`、`attack_chain_slamR_double` 各 2 段。后两条是原版串联状态机（56% 处 exit-time 转移）：第二段命中约 2.763s，整招演出锁约 4.628s（`MonsterAttackChainRules` 烘焙值）。
- **元素**：S08 冰霜之王三招（链砸 L／R、锁链旋风）带火 50 / 冰 50 分量（BA7 案例锁订正；元素招全库 14 条）。
- **保留槽与退役**：槽 3 N 召触手（Tendril×9 友方、TTL 30s、CD 60s、同角色一批）；槽 1 锁链旋风／槽 2 冰刺雨／槽 4 拳震／槽 5 锁链乱舞／槽 6 锁链冲撞全部退役 no-op（冰刺雨改由左键轮播内原版招出，载体伤害接管到玩家属性；锁链冲撞原版 ChainRush 在三阶段（p3）武器池里没有 ⇒ 不再出现）。

### 真身施法动作映射（m15，8 Boss 实证）

真身期玩家本体模型被隐藏，观感全由克隆体承担；而克隆体的攻击动作原先只有一条通路——驱动在「源玩家进入 attack 状态」的上升沿**随机轮换**打一个候选 trigger，于是出现「吐息放成爪击」「毒刺完全不动」两种脱节。m15 起加一张**技能→动作**映射表把这层对应关系钉住（真源 `src/Core/TrueFormCastAnimRules.cs`，宿主零 trigger 字面量）：

| Boss | 技能键（既有绑定） | 动作 | trigger 候选（按序试，命中即打） |
|---|---|---|---|
| S01 赤血灵鹿 | `S01_A01` / `S01_A04` / `S01_A09` / `S01_volley` | 雷角冲撞 / 雷鹿奔袭 / 雷域 / 雷电齐射 | `attack2` / `attack1` / `attack_stomp` / **（无 ⇒ 回落轮换）** |
| S02 古树长老 | `S02_summon` / `S02_volley` / `S02_A07` / `S02_obstacle` / `S02_A06` | 召根 / 根刺投射 / 森林领域 / 根须地刺 / 缠绕 | `spawn` / `shoot` / `scream` / `stomp0,stomp1` / **（无）** |
| S03 邪骨恶灵 | `S03_aoe` / `S03_summon` / `S03_mixsummon` / `S03_A03` | 毒雾 / 召软泥 / 骷髅混合召 / 骨刺 | `aoe` / `spawn` / `spawn` / `punch0,punch1` |
| S04 冰霜龙母 | `S04_A06` / `S04_A04` / `S04_volley` / `S04_A08` / `S04_obstacle` / `S04_roar` | 翼击 / 冰龙吐息 / 冰晶弹幕 / 霜翼俯冲 / 冰锥 / 龙吼 | `attack_claw_left,attack_claw_right` / `attack_breath` / `attack_iceball` / `attack_bite` / **（无）** / **刻意排除**（由 `BossRoarRuntime` 打 `attack_taunt`） |
| S05 亚格鲁斯 | `S05_nova` / `S05_volley` / `S05_obstacle` / `S05_A02` / `S05_A07` | 火焰新星 / 火焰光束 / 陨石新星 / 火焰重击 / 灼烧 | `nova` / `beam` / `cast1` / `nova` / `taunt`（显式） |
| S06 蜂后 | `S06_teleport` / `S06_A08` / `S06_summon` / `S06_volley` / `S06_pierce` / `S06_A02` / `S06_A06` | 闪烁 / 俯冲 / 召虫 / 酸液弹幕 / 穿刺地面 / 毒刺 / 麻痹 | `attack_teleport` / `attack_rush` / `attack_call` / `attack_spit` / `attack_pierce` / `attack_spit` / `attack_slash1,attack_slash2,attack_slash3,attack_slash4` |
| S07 青焰龙王 | `S07_A01` / `S07_A09` / `S07_A04` / `S07_obstacle` / `S07_meteor` | 青焰吐息 / 龙尾扫 / 青焰斩 / 陨石雨 / 陨石天降 | `attack_flamebreath` / `attack_Spin` / `attack_ClawL,attack_ClawR,attack_bite` / `taunt`（显式） / **（无）** |
| S08 冰霜之王 | `S08_A02` / `S08_sweep` / `S08_whirl` / `S08_spikerain` / `S08_summon` / `S08_punch` / `S08_flurry` / `S08_rush` | 锁链砸击 / 双横扫 / 锁链旋风 / 冰刺雨 / 召触手 / 拳震 / 锁链乱舞 / 锁链冲撞 | `attack_chain_slamL_double` / `attack_double_sweep` / `attack_chain_whirl` / `attack_spike_rain` / `spawn` / `attack_punch_aoe` / `attack_chain_flurry` / `attack_rush` |

**口径（改前先读）**

- **不恢复 `CharacterAnimEvent`**：
  克隆体上的该组件仍被 `PrepareClone` 剥离（NRE 根因），mod 侧只是在克隆体 Animator 上 `SetTrigger`；技能伤害仍由 `SkillPrimitiveRunner.Execute` 同步结算，与动画长短无关（原版靠动画事件结算那条链**不复刻**）。
- **有则播、无则回落轮换**：
  候选按序试，参数不存在就试下一个，全不命中什么都不做（驱动继续走原有随机轮换）；表中「（无）」是**已评估、原版确实没有对应动作**，不是漏配。
- **锁窗时长 = 运行时动画长度**：
  打完 trigger 的下一帧读克隆体 `Animator.GetCurrentAnimatorStateInfo(0).length`（过渡期取 next 状态）写锁截止（该 length 已含状态自带倍率，禁止再除）；读不到/识别失败/判废回落分档固定值（左键 0.45s / 重击位 0.75s / 机制 0.9s；兽真身模板招回落取单源 1.0s）。**2026-12-18 B4（K5/P10 甲）起上限 8.0s 并加三道防护**：测量帧 `Animator.speed ≤ 0.05` ⇒ 整次测量判废走回落；实测读数 > 8.0s ⇒ 判坏值走回落（不再钳到上限）；轮换抑制窗与上限解耦为独立常量 1.5s。六安全阀（死亡 / 受击硬直 / 传送 / 过场 / 退真身 / 真身到期）任一命中 ⇒ 立刻解锁并清输入缓冲。
- **锁窗内锁什么**：
  移动 + 跳 + 跑 + 翻滚清零（`Player.SetControls` Prefix 第三锁源，排在陨石演出之后、slow 减速门之前）；视角转向与 UI 键不锁。**Boss 真身**：左 / 重击位（物理键=鼠标中键）重入靠 `TrueBodyInput.Tick` 自闸，**槽 1–6 不受自闸**（可继续按，节奏由各自 CD 约束；施法动作锁对槽技同样生效——槽技同样会起锁窗）。**兽武魂真身（2026-12-18 重做；B3/B4）**：只剩普攻键（鼠标左键，轮播整池），演出期只锁移动 / 动作通道，左键重入被闸住并走「排队深度 1」（锁窗 / 冷却期按左键最多缓冲下一招 1 次，演出结束且冷却允许时自动放出；安全阀强制解锁时清缓冲）；鼠标中键与槽键 1–6 在兽真身下静默无效。飞行同样让权（`TrueBodyFlight.InputBlockedByUi`），但**保留跳跃通道**（否则悬停会断）。
- **轮换抑制窗跟本次锁窗**：
  显式施法 trigger 打出后，驱动在本次锁窗内不再打轮换 trigger（防双打）；窗长 = `min(RotationSuppressSeconds, 本次锁窗秒数)`，短动画施法不会把后续动作压成 1.5s 死区。
- **两个端内手感观察项（已知，不是缺陷）**：
  ① 非交互类 trigger（如 `taunt`、陨石类长动作）的动画若读得超过 8 秒上限，该读数按坏值判废并走回落值（不再「钳到上限仍按上限锁」）；② 锁窗长度取 `state.length`（已含状态自带倍率），但会被 `Animator.speed` 除（速度 ≤ 0.05 按判废走回落），且不含 crossfade 偏移，与肉眼可见时长可能差约 0.1–0.3s。
- **两轴分工**（`S05_A07` / `S07_obstacle` 的 `taunt`）：
  音效轴（`BossRoarRules.RoarSfxFor`）只出声，动画轴（本表）只出手，同一次施法各管一半，不构成双打；`S04_roar` 的动画已由咆哮轴独占，故**不入本表**。
- **本节仍不进任何门禁**：
  trigger 名与锁窗秒数只活在 Core 常量里（不进 CSV `anim_spec`、不进 §三 玩家基线白名单）；名单由端内 `dd_trueanim` 实测采集（`boss-trueanim-trigger-inventory.md` §一 = S01/S02/S03/S05/S06/S07；S04 = `m7-08-verify.txt:83`；S08 = 本节 probe 结论 + `frozenking-forensics.md` §gap-2），测试用同一份实测名单做交叉锁。"""

BOSS_SECTION = r"""## 九、Boss 机制垄断（非玩家基线，不入门禁）

本节记录 **8 只 Boss（S01–S08）在真身期独有的「机制垄断维」**，即普通兽拿不到的战场级能力（M5 工单 04 落地）。它与 §三「可用动作清单」、§八「真身怪物动作」是**第三套口径**：

| 维度 | §三 玩家基线 | §八 真身怪物动作 | 本节 Boss 机制垄断 |
|---|---|---|---|
| 适用对象 | 玩家本体（原版 Player Animator） | 真身克隆体的怪物 Animator Trigger 名 | 8 只 Boss 的机制类型与参数 |
| 落点 | CSV `anim_spec` 列 + §三白名单 | 只留 Core 运行时表（ActionName / 注释） | **只留 Core 真源表 `src/Core/BossMechanicRules.cs`**，不进 CSV、不进 §三、不进 `anim_spec` |
| 门禁校验 | Gate c/e 文档互审（§三 ∩ 运行时 trigger 基线） | 不在门禁扫描范围 | **不在门禁扫描范围**（GateTool 只解析「## 三 … ## 四」区间内 `\| 分类 \| 可用动作 \|` 第三列） |
| 强度口径 | 技能公式 | 兽包数值 | **Boss 数值 = 兽包，零改动**（唯一真源 `src/Core/TrueBodyRules.cs`）；本节只写机制、不写数值 |

### 8 Boss 垄断维表

| Boss | 垄断维 | MechanicKey | 参数（Core 表真源） |
|---|---|---|---|
| S01 赤血灵鹿 | Volley 雷电齐射（战场级多落点）+ 屏震 | `S01_volley` | 落点 ×5（自上而下落雷演出：预告 0.6s→雷击，借 S01_A09 作落点伤害计划）、环状散布、屏震 0.5（轻） |
| S02 古树长老 | Obstacle 根须地刺（改地形）+ Summon 召根（真单位）+ Volley 根刺投射（槽3） | `S02_obstacle` / `S02_summon` / `S02_volley` | 根柱 ×3、单根 1.6m、散布 2.5m、TTL 7s、站入伤害/减速 tick（系数 0.2/减速 50%/间隔 1.0s/半径 2.8m）；召根真单位上限 5（TentaRoot 友方化，一次施放 5 只环形小簇、半径 2.5m，生成点播原版 sfx_gdking_spawn）；根刺投射 25 连发原版根刺弹幕（直线+散布） |
| S03 邪骨恶灵 | Summon 召软泥（真单位）+ Summon 骷髅混合召（真单位）+ Zone 毒域 + Volley 毒云（原版载体直放） | `S03_summon` / `S03_mixsummon` / `S03_zone` / `S03_aoe` | 召软泥上限 3（Blob 友方化）；骷髅混合召每次 2 只（Skeleton/Blob 逐只独立随机，同源上限 4，原版一次 4 只）；毒域独立持续伤害 tick；毒云 = 原版 `bonemass_aoe` 载体直放（半径 9 / ttl 15 / 每 1s 一跳，伤害按 8 倍计划总量等值拆 15 跳，m_skill=None 与 S05 统一、无技能税，CD 28s 沿用 `S03_A02` 行；毒是伤害类型不是 SE） |
| S04 冰霜龙母 | Flight 拍翼续航 + Volley 冰晶弹幕 + Obstacle 冰锥 + 咆哮（原版 dragon_taunt） | `S04_flight` / `S04_volley` / `S04_obstacle` / `S04_roar` | 空中扇形散射 ×7（DdVolleyFan，张角 50，非地面圈；弹道命中孵化原版 `IceBlocker` 冰障——persistent 出生前已翻 false、TTL 8s、同施法者上限 8）；冰柱 ×4、单根 1.4m、散布 3.0m、TTL 7s；咆哮挂 Shake 载体且 ShakeStrength=0（不震屏）：只播原版 `sfx_dragon_scream` + 动画（原版无视觉 prefab） |
| S05 亚格鲁斯 | Nova 火焰新星（原版 aoe_nova 载体直放）+ Volley 火焰光束（原版载体直放）+ Obstacle 陨石新星（天降单波） | `S05_nova` / `S05_volley` / `S05_obstacle` | 原版 aoe_nova 火场（半径 10m / 每秒 1 跳 / ttl 10s，落点在身前 4.51m、抬高 0.36m；借 S05_A06 火灵熔爆作计划，按 5.2 倍计划 damage 块摊分 10 跳（= 旧槽1 damage+dot 合计口径，dot 块未复刻、由该倍率补偿）；可闪避不可格挡、零推力，演出 fx_goblinking_nova 蓝点光保真）；原版 projectile_beam 连射 ×20（间隔 0.1s / 初速 40m/s / prefab 自带 3s ttl，命中即毁；借 S05_A04 熔岩作伤害总量计划，按 3 倍计划总量等值拆成 20 发（保旧 3 落点重叠 DPS），命中补挂减速 50%/3s）；单波 5 颗天降陨石（DdMeteorStrike，落地瞬时砸伤、无落地残留岩柱）、散布 3.5、下落 0.8s、屏震 1.0（重） |
| S06 蜂后 | Summon 召虫群（真单位）+ Zone 酸域 + Volley 酸液弹幕（原版载体直放）+ Teleport 闪烁位移 + PierceArea 穿刺地面 | `S06_summon` / `S06_zone` / `S06_volley` / `S06_teleport` / `S06_pierce` | 真单位上限 5（Seeker 友方化）；酸域独立持续伤害 tick；酸液弹幕原版 `SeekerQueen_projectile_spit` 20 连发（间隔 0.1s / 初速 25m/s / prefab 自带 4s ttl 与 aoe1.5 溅射、命中残留 1s；借 S06_A03 作伤害计划，1 倍总量等值拆 20 发；**实例剥 `m_spawnOnHit`** 防敌对 SeekerBrood 孵化）；闪烁 = 复用 `dash_move` + `destination_mode=to_aim_point`（单次上限 20m，两端原版血雾演出）；穿刺地面 = 自身前方 146.62° / 4.5m 宽扇范围伤害（原版 `SeekerQueen_PierceAOE`）+ `fx_QueenPierceGround` 直放（自带双段屏震） |
| S07 青焰龙王 | Obstacle 陨石雨（天降多波；召灰烬并入演出，不单列） | `S07_obstacle` | 3 波 × 4 颗天降陨石（DdMeteorStrike，落地瞬时砸伤、无落地残留岩柱）、散布 4.5、波间隔 1.2s、屏震 1.0（重）；每波落地召 2 只真灰烬（Charred_Melee_Fader + Charred_Archer_Fader 友方化） |
| S08 冰霜之王 | PierceArea 自身范围 ×5（双横扫 / 旋风 / 拳震 / 乱舞 / 冲撞）+ Volley 冰刺雨（路线 B 自管撒布）+ Summon 召触手（真单位） | `S08_sweep` / `S08_whirl` / `S08_punch` / `S08_flurry` / `S08_rush` / `S08_spikerain` / `S08_summon` | 五条自身范围档（跳数 = clip Hit 事件数）：双横扫锥 90°/10m 2 跳、旋风球 r8.5（圆心 +2m）2 跳、拳震球 r8.5 3 跳、乱舞锥 80°/5m 4 跳、冲撞锥 70°/10m 1 跳；每跳吃 1 份借用计划（= 原版每个 Hit 事件一次整份武器伤害）；冰刺雨 = 施法者上方 15m、r30 散布 20 发 `projectile_spikes_frozenking`，每发 **15 m/s 朝目标初速** + prefab 自带 gravity15，伤害 = 计划总量 ×1 ÷20；召触手 = Tendril×9（r15 环形、友方化、TTL 6~8s、零掉落、CTD 接管） |

**口径（落地约定，改前先读本节）**

- **召唤分两档（M9 Boss 追平 P0 片 4 收口）**：
  - **真 AI 单位**（`S02_summon` 召根 / `S08_summon` 召触手 / `S03_summon` 召软泥 / `S03_mixsummon` 骷髅混合召 / `S06_summon` 召虫 / `S07_obstacle` 陨石雨每波灰烬）：原版生物 prefab 实例化（TentaRoot / Tendril / Blob / Seeker / Charred_Melee_Fader + Charred_Archer_Fader / Skeleton，白名单唯一真源 `BossMechanicRules.SummonUnitPrefabWhitelist` = 工坊怪池 `SkillSummonUnitCatalog`（5 只）∪ `BossOnlySummonUnitPrefabs`（TentaRoot / Tendril，Boss 独占不进玩家可选面））；**骷髅混合召按原版 `bonemass_spawn` 口径逐只独立随机**（Skeleton/Blob，每次 2 只、同源上限 4）——**不直放原版投掷/召怪载体**（`SpawnAbility` 不友方化，直放会召出敌对单位），只沿用「召什么」的语义；行为口径 = **自主参战**：友方化走原版驯服链路（`MonsterAI.MakeTame` → 既有 RPC `RPC_SetTamed` + 既有 ZDO 键 `s_tamed`，**零新 RPC、零新持久 ZDO 键**；新增 1 条内存级到期键 `dd_summon_unit_expire_net`，写在非持久 ZDO 上、不落盘、不触发换包边界）——不攻击玩家与友方、自主索敌（主动打玩家的敌人）、怪物会还手；**ZDO.Persistent=false**（不污染存档）+ TTL（沿用幻影 6–8s 口径）+ 真身窗口结束 / 施法者死亡 / 退出世界即清场；**强度 = 原版 prefab 原生属性**（生成后打「年份墓碑」封死年份缩放，不掉环不掉骨）；**死亡零掉落**（尘裁决 2026-12-03：生成即关闭 CharacterDrop 掉落 + 清空掉落表，覆盖 OnDeath 与尸体消散两条链，不拦截 OnDeath）；上限沿用幻影口径（S02 / S08 走成组闸特例：S02 每次 15 只 / 半径 15m、生成点播原版 sfx_gdking_spawn（尘裁决 B1 = 原版口径）、S08 每次 9 只 / 半径 15m（= 原版 `spawn_tendril` 的 r15 circleSpawn，成组闸 1~30、同源上限 = 每次施放数）；S03=3、混合召同源上限 4 / S06=5，S07 每波 2 只、全场 5）。两条 prefab 构成契约（m14 S02 起显式）：**① 零掉落双链容忍组件缺失**——原版 TentaRoot / Tendril 本来就没有 `CharacterDrop`（天然零掉落），生成时「有则关、无则跳过」，不报错也不补组件；**② 寿命单一所有权**——原版 TentaRoot 自带 `CharacterTimedDestruction`（`triggerOnAwake=1`，18~20s 后 `ApplyDamage(99999)` 自毁），生成即 `CancelInvoke` + 摘除该组件，寿命只由本系统的 TTL / 真身窗口 / 清扫器管。
  - **幻影**（原兽侧 `B15_split` 分裂 / `B20_tick` 投虱已按 P8 甲（B8 兽真身重做）废止，Boss 侧幻影 infra 保留；`S02_summon` 召根已于 m14 改真单位）：可自行消散的演出实体（透明发光剪影 + 程序化网格），**零 `MonsterAI`、零 ZDO、零碰撞体**（不挡路、不会被怪打、不能指挥），只有**独立伤害 tick**（间隔 1.0s / 半径 3.5m / 系数 ×0.35 克制）；寿命 6–8s（默认 7s），同屏上限 3–5（超限先销毁最老的那一批，绝不叠加）；施法者死亡 / 退出世界即清场，不污染存档。
- **「改地形」分两类（P0 片 2 收口）**：
  - **限时实体障碍**（S02 根须 / S04 冰锥；S08 冰柱已随 m16 真身槽重排退役，原兽侧 B27 树根已随 B8（P8 甲）废止）：三套程序化视觉（冰柱 / 根须 / 灰岩）由 **`BoneWallRuntime` 的联网实体范式泛化**而来（Jotunn `PrefabManager` 注册 + `ZNetView` + `Destructible` + `ZDO.Persistent=false` + TTL 6–8s 到期由 Owner 端安全销毁）。**严禁碰高度图 / 永久地形**：只放限时实体，到期自然消失，不破坏玩家长期地图。
  - **天降陨石**（S05 陨石新星 / S07 陨石雨）：P0 片 2 起改走 `DdMeteorStrike` 天降多波驱动（落点预告 → 程序化岩块下落 → 落地瞬时砸伤借 CSV 计划结算），`SpawnResidual=false` **不再生成落地岩柱**，「改地形」语义随片 2 消失；旧岩柱布局行（`BuildObstacleLayouts` 的 `S05_obstacle`/`S07_obstacle`）已废弃不消费，留作校准参考。
- **屏震 = `GameCamera.instance.AddShake` 收口**：强度钳 0–1（0 = 无，0.5 轻，1.0 重），**只有落点类 / 陨石类机制带屏震**，齐射与障碍的屏震克制使用，避免长期眩晕感。
- **Boss 数值 = 兽包零改动**：本节所有机制都不改面板与伤害公式（唯一真源仍是 `TrueBodyRules`），垄断体现在「有没有这个机制」而不是「数值更高」；§P4 软性审查要求不碾压普通兽。
- **机制名只活在 Core 表**：`BossMechanicRules.cs` 是唯一真源（`MechanicKind` + `MechanicSpec` + 几何 / TTL / 上限纯函数钳制）。**不进 `wuhun/active/passive/presentation` 四表、不进 CSV 枚举、不进 §三动作清单、不进 `anim_spec`**——加枚举值会同时打爆 schema 白名单与四表指纹，加 CSV 行会撞上 `active_skill_defs.csv` 的行数不变量（现 505 行 = 55 武魂 × 9 + W22 × 10，见本文件头部版本锚点）。
- **参数全部有钳制，不要绕过**：落点数 1–7、障碍 TTL 6–8s、召唤 TTL 6–8s、召唤上限 3–5（**成组召唤走独立闸**：数量 1–30 / 散布 0–20m，S02 15 只 / S08 9 只）、障碍数量 1–8、单根尺寸 0.5–3.0m、散布半径 1–6m、屏震 0–1；未知 `MechanicKey` 回落中性灰岩 ×3。改参请改 Core 表并跑 `dev/check.ps1`（含 `BossMechanicRulesTests` 单测）。

**与相邻工单的关系**

- **S08 已换对象（m16 立项，2026-12-04）**：真身对象 `JotunWarrior` → **`FrozenKing_p3`**，满配八招原版对齐（旧「冰吐息 volley / 冰柱 obstacle / 寒域 A05」三个 **CSV 原创**真身槽绑定整体退役；`active_skill_defs.csv` 的 `S08_A01..A09` **一字不改**，仍是常态魂技真源）。八招的 trigger / 跳数 / 初速 / 召唤数全部端内实测（§八 probe 结论），参数单源 `src/Core/FrozenKingSkillRules.cs`。
- **原普通兽的召唤 / 分裂 / 挑飞缺口（M5-12）已随兽真身重做 B8（P8 甲）全部废止**：B15 分裂、B20 投虱、B27 树根、B04 角挑四条兽机制位已从 `TrueBodyInputRules` 改回 `Gap()` 并从 `BossMechanicRules` 整表删除（兽真身改走左键轮播怪物原生招池）；本节只负责 S01–S08 的 Boss 机制垄断。
- **远端（联机）可见性（M7-05 已落地，Boss 机制侧尚未实接）**：魂技演出的远端通道已经就位——`CoopSyncManager.EnsureWorldRpcs` 共注册 **34 个 RPC**，其中 `DdSkillCastVisual`（`ZDOID, int, int`：施放者 + 环序 + 槽位）与 `DdSkillCastVisualEx`（`ZPackage` 版本化载荷，旧端不认识则静默丢弃）就是魂技演出专用广播，远端按本地真源重建、**零新 ZDO 键**。**但 Boss 机制这一侧仍未接上**：`BossMechanicRuntime` 的广播入口 `BroadcastSkillCastVisual`（`src/BossMechanicRuntime.cs:985`）目前是空壳（只有注释与 M7-05 接入标记；2026-12-16 现读复核仍为空壳），调用点在 `:303`，函数体不发送任何 RPC。因此本节机制的齐射 / 地刺 / 屏震 / 幻影**当前仍只在施法者本地可见**，朋友的客户端看不到；**唯一例外 = 真单位召唤（S03 召软泥 / S03 骷髅混合召 / S06 召虫 / S07 陨石灰烬）**——它们是 ZDO 联网实体，经原版 ZDO 路由**双端可见**（P0 片 4 落地，零新 RPC）。**在 `BossMechanicRuntime` 侧实接之前，本节机制的其余联机侧属于已知未覆盖项，不要当成 bug 单独修。**
- **端内联机收尾（P0 片 4，2026-12-03 尘裁决 3 收口）**：真单位生命周期驱动（`DdBossSummonUnit`）是生成端 AddComponent 到实例、未挂 prefab——远端客户端实例上不存在该组件；双端兜底 = **全域清扫器 `DdBossSummonSweeper`**（常驻组件挂所有客户端，周期 2s，判据全来自 ZDO 到期键 `dd_summon_unit_expire_net` + 本端 IsOwner，命中即 `ZNetView.Destroy` 原版路由）。**Owner 断线残留已根治**：换主后新 Owner 的清扫器自动接管销毁（原「断线残留观察项」撤）；施法者死亡 / 真身窗口收尾在 Owner 在线时由本地驱动毫秒级响应，断线场景由清扫器按到期兜底（≤TTL）。"""

# ---------------------------------------------------------------------------------------------
# 基础设施
# ---------------------------------------------------------------------------------------------


class DocGenError(Exception):
    """Fail-Fast：四表不变量或词表校验失败。"""


def fail(msg):
    raise DocGenError(msg)


def repo_root():
    return os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), os.pardir))


def read_text(path):
    if not os.path.isfile(path):
        fail("缺少文件：" + path)
    with io.open(path, "r", encoding="utf-8-sig", newline="") as f:
        return f.read()


def write_text(path, text):
    """按 LF 落盘（与 .gitattributes 的 `text eol=lf` 对齐）。"""
    data = text.replace("\r\n", "\n").replace("\n", NEWLINE)
    with io.open(path, "wb") as f:
        f.write(data.encode("utf-8"))


def load_table(root, name, required):
    path = os.path.join(root, "data", name)
    text = read_text(path)
    rows = list(csv.DictReader(io.StringIO(text, newline=""), delimiter="|"))
    if not rows:
        fail("表为空：" + name)
    header = set(rows[0].keys())
    missing = [c for c in required if c not in header]
    if missing:
        fail("表 %s 缺列：%s（实有 %s）" % (name, ",".join(missing), ",".join(sorted(header))))
    return rows


def strip_csharp_comments(text):
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    out = []
    for line in text.split("\n"):
        idx = line.find("//")
        if idx >= 0:
            line = line[:idx]
        out.append(line)
    return "\n".join(out)


def parse_wire_list(src, const_name, where, const_src=None):
    m = re.search(r"\b" + re.escape(const_name) + r"\s*=\s*new\s*(?:string)?\s*\[\s*\]\s*\{(?P<body>[^{}]*)\}", src)
    if not m:
        fail("无法从 %s 解析 %s 数组（白名单必须单一真源，禁第二套手抄）" % (where, const_name))
    body = m.group("body")
    values = []
    for raw in body.split(","):
        tok = raw.strip()
        if not tok:
            continue
        lit = re.match(r'^"([^"]*)"$', tok)
        if lit:
            values.append(lit.group(1))
            continue
        # 允许引用常量（如 AuraPulseRules.IncludeSelfKey）：从源码里解析它的字面量值
        tail = tok.split(".")[-1]
        pattern = r"\b" + re.escape(tail) + r"\s*=\s*\"([^\"]+)\""
        cm = re.search(pattern, src)
        if not cm and const_src:
            cm = re.search(pattern, const_src)
        if not cm:
            fail("无法解析 %s 里的非字面量项 %r（找不到 %s 的字符串常量定义）" % (const_name, tok, tail))
        values.append(cm.group(1))
    if not values:
        fail("%s 解析结果为空（%s）" % (const_name, where))
    dup = [v for v in set(values) if values.count(v) > 1]
    if dup:
        fail("%s 有重复项：%s" % (const_name, ",".join(sorted(dup))))
    return values


def load_whitelists(root):
    path = os.path.join(root, "src", "Core", "SkillV2Enums.cs")
    src = strip_csharp_comments(read_text(path))
    # 非字面量项（跨文件常量）在 Core 全量源码里再找一次；找不到仍由 parse_wire_list 报错。
    core_dir = os.path.join(root, "src", "Core")
    chunks = []
    for name in sorted(os.listdir(core_dir)):
        if name.endswith(".cs"):
            chunks.append(strip_csharp_comments(read_text(os.path.join(core_dir, name))))
    const_src = "\n".join(chunks)
    passive_path = os.path.join(root, "src", "Core", "PassiveEngine.cs")
    scope_src = strip_csharp_comments(read_text(passive_path))
    return {
        "targeting": parse_wire_list(src, "TargetingNames", path, const_src),
        "delivery": parse_wire_list(src, "DeliveryNames", path, const_src),
        "payload": parse_wire_list(src, "PayloadKindNames", path, const_src),
        "handler": parse_wire_list(src, "SpecialHandlerNames", path, const_src),
        # 退役批 R4b：CSV 22 行退役 special_handler 已真改清空、墓碑容忍表 RetiredSpecialHandlerNames 摘空（4→0）
        # ⇒ 文档生成器不再有「退役白名单」这一档（原来那档只服务 B/C 过渡期的旧 CSV 字节）。
        "mode": parse_wire_list(src, "PassiveModeNames", path, const_src),
        "trigger": parse_wire_list(src, "PassiveTriggerNames", path, const_src),
        "effect": parse_wire_list(src, "EffectKeys", path, const_src),
        "condition": parse_wire_list(src, "ConditionKeys", path, const_src),
        # scope_tag 真源 = PassiveScopeTags.AllTags（PassiveEngine.cs，元素为常量标识符 → 需 const_src 解字面量）
        "scope": parse_wire_list(scope_src, "AllTags", passive_path, const_src),
    }


def validate_semantic_dicts(whitelist):
    """Fail-Fast：人读语义字典的键集必须与枚举值域完全相等（缺键 / 多键都红）。

    防的是「enum 新增值 → 文档静默渲染『本文件未登记语义』而不报错」这种降级。
    """
    pairs = (
        ("TARGETING_DOC", "targeting", TARGETING_DOC),
        ("DELIVERY_DOC", "delivery", DELIVERY_DOC),
        ("PAYLOAD_DOC", "payload", PAYLOAD_DOC),
        ("SPECIAL_DOC", "handler", SPECIAL_DOC),
        ("MODE_DOC", "mode", MODE_DOC),
        ("TRIGGER_DOC", "trigger", TRIGGER_DOC),
        ("SCOPE_DOC", "scope", SCOPE_DOC),
    )
    for dict_name, wl_key, table in pairs:
        enum_values = set(whitelist[wl_key])
        missing = sorted(enum_values - set(table.keys()))
        extra = sorted(set(table.keys()) - enum_values)
        if missing:
            fail("语义字典 %s 缺少枚举值（新增枚举未补语义就会静默降级）：%s" % (dict_name, ",".join(missing)))
        if extra:
            fail("语义字典 %s 含枚举里不存在的键（枚举已删或拼错）：%s" % (dict_name, ",".join(extra)))


def load_anim_baseline(root):
    path = os.path.join(root, "dev", "baselines", "anim_triggers_baseline.json")
    try:
        data = json.loads(read_text(path))
        params = data["Parameters"]
        triggers = set()
        for p in params:
            if str(p.get("Type", "")) == "Trigger":
                triggers.add(p["Name"])
        if not triggers:
            fail("anim_triggers_baseline.json 里没有任何 Trigger 参数：" + path)
        return triggers
    except DocGenError:
        raise
    except Exception as e:  # 只有「基线文件坏了」会走到这里
        fail("无法读取动作基线 %s：%s" % (path, e))


def core_table_files(root):
    path = os.path.join(root, "src", "Core", "CoreTableCatalog.cs")
    src = strip_csharp_comments(read_text(path))
    m = re.search(r"CoreTableFiles\s*=\s*\{(?P<body>[^}]*)\}", src)
    if not m:
        fail("无法从 %s 解析 CoreTableFiles（四表清单必须单一真源）" % path)
    names = re.findall(r'"([^"]+)"', m.group("body"))
    if len(names) != 4:
        fail("CoreTableCatalog.CoreTableFiles 解析结果不是 4 张表（实际 %d）" % len(names))
    return names


def csv_fingerprint(root):
    """逐位复刻 src/Core/HandshakeValidator.ComputeCoreCsvFingerprint（联机进房握手同口径）。"""
    entries = []
    for name in core_table_files(root):
        raw = read_text(os.path.join(root, "data", name))
        entries.append((name.strip().lower(), raw.replace("\r\n", "\n")))
    entries.sort(key=lambda kv: kv[0])
    sb = "".join(k + "\n" + v + "\n---\n" for k, v in entries)
    return hashlib.sha256(sb.encode("utf-8")).hexdigest()


def v4_only_active_base_ids(root, owned_ids):
    """从随包内置库 v4 实测派生「v4 有主动定义但主被动 CSV 无行」的基 ID 闭集（与 Core/GateTool 同口径）。

    口径：type==active 的 skill_id 去掉末尾连续小写字母变体后缀；已出现在 owned_ids（active+passive CSV）的不计。
    """
    v4_path = os.path.join(root, "data", "skill_baseline_v4.json")
    try:
        with io.open(v4_path, "r", encoding="utf-8-sig") as f:
            data = json.load(f)
    except Exception as exc:
        fail("无法读取随包内置库 %s：%s" % (v4_path, exc))
    extra = set()
    for s in data.get("skills", []):
        if s.get("type") != "active":
            continue
        base = re.sub(r"[a-z]+$", "", s.get("skill_id", "") or "")
        if base and base not in owned_ids:
            extra.add(base)
    return extra


# ---------------------------------------------------------------------------------------------
# 加载 + 校验
# ---------------------------------------------------------------------------------------------

ACTIVE_COLS = ["skill_id", "wuhun_id", "slot", "school", "name_base", "display_desc", "template_ref",
               "cd", "spirit_cost", "spirit_drain_per_sec", "dmg_scale", "targeting", "target_params",
               "delivery", "delivery_params", "payloads", "special_handler"]
PASSIVE_COLS = ["skill_id", "wuhun_id", "slot", "name_base", "display_desc", "mode", "trigger",
                "condition", "scope_tag", "effects", "special_handler"]
PRES_COLS = ["skill_id", "anim_spec", "effect_text", "sound_key", "volume", "pitch", "vfx_preset",
             "vfx_color", "vfx_scale"]
WUHUN_COLS = ["wuhun_id", "wuhun_category", "wuhun_name"]


class Ctx(object):
    def __init__(self, root):
        self.root = root
        self.wuhun = load_table(root, "wuhun.csv", WUHUN_COLS)
        self.active = load_table(root, "active_skill_defs.csv", ACTIVE_COLS)
        self.passive = load_table(root, "passive_skill_defs.csv", PASSIVE_COLS)
        self.pres = load_table(root, "skill_presentation.csv", PRES_COLS)
        self.whitelist = load_whitelists(root)
        validate_semantic_dicts(self.whitelist)
        self.anim_triggers = load_anim_baseline(root)
        self.fingerprint = csv_fingerprint(root)
        self.order = [r["wuhun_id"].strip() for r in self.wuhun]
        self.wuhun_by = {r["wuhun_id"].strip(): r for r in self.wuhun}
        self.pres_by = {}
        self.active_by = {}
        self.passive_by = {}
        self._validate()

    # -- 校验 -------------------------------------------------------------------------------
    def _validate(self):
        if len(self.wuhun) != 56:
            fail("wuhun.csv 应为 56 行，实际 %d" % len(self.wuhun))
        if len(set(self.order)) != len(self.order):
            fail("wuhun.csv 有重复 wuhun_id")

        self._check_skill_table("active_skill_defs.csv", self.active, self.active_by, "A")
        self._check_skill_table("passive_skill_defs.csv", self.passive, self.passive_by, "P")

        if len(self.active) != 505:
            fail("active_skill_defs.csv 应为 505 行，实际 %d" % len(self.active))
        if len(self.passive) != 504:
            fail("passive_skill_defs.csv 应为 504 行，实际 %d" % len(self.passive))
        if len(self.pres) != 1028:
            fail("skill_presentation.csv 应为 1028 行，实际 %d" % len(self.pres))

        # 每武魂主动 9 行，W22 扩池 10 行
        for wid in self.order:
            n = len(self.active_by.get(wid, {}))
            want = 10 if wid == "W22" else 9
            if n != want:
                fail("%s 主动行数应为 %d，实际 %d" % (wid, want, n))
            if len(self.passive_by.get(wid, {})) != 9:
                fail("%s 被动行数应为 9，实际 %d" % (wid, len(self.passive_by.get(wid, {}))))

        # presentation：每个 skill_id 恰一行，且双向覆盖「active + passive ∪ v4-only 主动基 ID 闭集」
        # （2026-12-24 器武魂音效批：13 条 W 槽 10~12/槽 10 + 6 条 SHARED_* 共 19 个基 ID 只在 v4 内置库有定义，
        #  active_skill_defs.csv 无行；闭集从 data/skill_baseline_v4.json 实测派生，禁手写名单）
        for r in self.pres:
            sid = r["skill_id"].strip()
            if not sid:
                fail("skill_presentation.csv 有空 skill_id")
            if sid in self.pres_by:
                fail("skill_presentation.csv 里 %s 出现多次（每技能必须恰 1 行）" % sid)
            self.pres_by[sid] = r
        expect = set()
        for d in (self.active_by, self.passive_by):
            for wid, slots in d.items():
                for slot, row in slots.items():
                    expect.add(row["skill_id"].strip())
        extra_ids = v4_only_active_base_ids(self.root, expect)
        if len(extra_ids) != 19:
            fail("v4-only 主动基 ID 闭集应为 19 条，实际 %d：%s" % (len(extra_ids), ",".join(sorted(extra_ids)[:10])))
        expect_all = expect | extra_ids
        missing = sorted(expect_all - set(self.pres_by))
        extra = sorted(set(self.pres_by) - expect_all)
        if missing:
            fail("skill_presentation.csv 缺技能行：" + ",".join(missing[:10]))
        if extra:
            fail("skill_presentation.csv 有多余 skill_id（四表无此技能）：" + ",".join(extra[:10]))

        self._validate_active_columns()
        self._validate_passive_columns()
        self._validate_anim_spec()
        self._validate_table_cells()

        # 人工复核值必须仍能落到真实 skill_id（防人工表先于 CSV 漂移）
        passive_ids = set()
        for slots in self.passive_by.values():
            for row in slots.values():
                passive_ids.add(row["skill_id"].strip())
        stray = sorted(sid for sid in CHECK_NOTES if sid not in passive_ids)
        if stray:
            fail("CHECK_NOTES 里有四表不存在的被动 skill_id：" + ",".join(stray))

    def _check_skill_table(self, name, rows, target, tag):
        for r in rows:
            wid = r["wuhun_id"].strip()
            sid = r["skill_id"].strip()
            if wid not in self.wuhun_by:
                fail("%s 行 %s 的 wuhun_id=%r 不在 wuhun.csv" % (name, sid, wid))
            try:
                slot = int(r["slot"])
            except ValueError:
                fail("%s 行 %s 的 slot 非整数：%r" % (name, sid, r["slot"]))
            if slot < 1:
                fail("%s 行 %s 的 slot 非法：%d" % (name, sid, slot))
            want_id = "%s_%s%02d" % (wid, tag, slot)
            if sid != want_id:
                fail("%s 行 skill_id 与 wuhun/slot 不一致：%r 应为 %r" % (name, sid, want_id))
            slots = target.setdefault(wid, {})
            if slot in slots:
                fail("%s 里 %s 槽 %d 重复" % (name, wid, slot))
            slots[slot] = r

    def _validate_active_columns(self):
        wl = self.whitelist
        for r in self.active:
            sid = r["skill_id"].strip()
            if r["targeting"].strip() not in wl["targeting"]:
                fail("%s targeting=%r 不在白名单" % (sid, r["targeting"]))
            if r["delivery"].strip() not in wl["delivery"]:
                fail("%s delivery=%r 不在白名单" % (sid, r["delivery"]))
            for kind in payload_kinds(r):
                if kind not in wl["payload"]:
                    fail("%s payloads 里的 kind=%r 不在白名单" % (sid, kind))
            handler = r["special_handler"].strip()
            # 退役批 R4b：墓碑容忍已在数据面真改清空（CSV 22 行）+ 代码面摘空（容忍表 4→0）
            # ⇒ 这里只剩一道白名单：退役值/拼错/陌名词全红。
            if handler and handler not in wl["handler"]:
                fail("%s special_handler=%r 不在白名单" % (sid, handler))
            if not r["name_base"].strip():
                fail("%s name_base 为空" % sid)

    def _validate_passive_columns(self):
        wl = self.whitelist
        for r in self.passive:
            sid = r["skill_id"].strip()
            if r["mode"].strip() not in wl["mode"]:
                fail("%s mode=%r 不在白名单" % (sid, r["mode"]))
            if r["trigger"].strip() not in wl["trigger"]:
                fail("%s trigger=%r 不在白名单" % (sid, r["trigger"]))
            if r["special_handler"].strip():
                fail("%s 被动带了 special_handler=%r（504 行应全空）" % (sid, r["special_handler"]))
            for key in param_keys(r["condition"], ";"):
                if key not in wl["condition"]:
                    fail("%s condition 键 %r 不在白名单" % (sid, key))
            for key in effect_keys(r["effects"]):
                if key not in wl["effect"]:
                    fail("%s effects 键 %r 不在白名单" % (sid, key))
            if not r["name_base"].strip():
                fail("%s name_base 为空" % sid)

    def _validate_table_cells(self):
        """Fail-Fast：进表格的值不得含 `|` 或换行。

        渲染层的 `cell()` 会静默把 `|` 换成全角 `／`——那就会让文档与真源悄悄不一致。
        与其静默改数据，不如当场报错（真出现就说明 CSV 口径变了，需人工决策是否改渲染规则）。
        特别针对本次新增的 `display_desc` 列：它是散文，最容易出现手写的 `|`。
        """
        cols = (("active_skill_defs.csv", self.active,
                 ("skill_id", "name_base", "school", "cd", "spirit_cost", "spirit_drain_per_sec",
                  "dmg_scale", "targeting", "target_params", "delivery", "delivery_params",
                  "payloads", "special_handler", "display_desc")),
                ("passive_skill_defs.csv", self.passive,
                 ("skill_id", "name_base", "mode", "trigger", "condition", "scope_tag", "effects", "display_desc")),
                ("skill_presentation.csv", self.pres, ("skill_id", "anim_spec")))
        for name, rows, fields in cols:
            for r in rows:
                for f in fields:
                    v = r.get(f, "") or ""
                    if "|" in v or "\n" in v or "\r" in v:
                        fail("%s 行 %s 的 %s 列含表格破坏字符（`|` 或换行）：%r；"
                             "要么清洗 CSV，要么改渲染规则，禁静默转义" % (name, r.get("skill_id", "?"), f, v[:60]))

    def _validate_anim_spec(self):
        for r in self.pres:
            sid = r["skill_id"].strip()
            spec = r["anim_spec"].strip()
            if not spec:
                continue
            if spec.strip("_").strip() in ANIM_EXPLICIT_NONE:
                continue
            for token in anim_tokens(spec):
                head = token.split(":")[0].strip().lower()
                if head in ANIM_SYNTAX_KEYWORDS:
                    continue
                if token not in self.anim_triggers:
                    fail("%s anim_spec 里的动作 %r 既不是语法关键字也不在 "
                         "dev/baselines/anim_triggers_baseline.json 的 Trigger 列表（整串 %r）" % (sid, token, spec))


# ---------------------------------------------------------------------------------------------
# 字段解析小工具
# ---------------------------------------------------------------------------------------------


def split_semicolon(raw):
    return [p for p in (x.strip() for x in (raw or "").split(";")) if p]


def param_keys(raw, sep):
    out = []
    for part in (raw or "").split(sep):
        part = part.strip()
        if not part:
            continue
        out.append(part.split("=")[0].strip())
    return out


def effect_keys(raw):
    return param_keys(raw, ";")


def payload_kinds(row):
    out = []
    for block in split_semicolon(row["payloads"]):
        kind = block.split(":")[0].strip()
        if kind:
            out.append(kind)
    return out


def anim_tokens(spec):
    norm = (spec or "").replace("，", ";").replace(",", ";").replace("、", ";")
    norm = norm.replace("和", ";").replace("与", ";")
    out = []
    for chunk in re.split(r"[;；]", norm):
        for piece in chunk.split("+"):
            piece = piece.strip()
            if piece:
                out.append(piece)
    return out


def cell(text):
    """表格单元格：竖线会打断 markdown 表格，统一替换成全角。"""
    return (text or "").replace("|", "／").strip()


def md_table(headers, rows):
    lines = ["| " + " | ".join(headers) + " |", "|" + "|".join(["---"] * len(headers)) + "|"]
    for row in rows:
        lines.append("| " + " | ".join(cell(c) for c in row) + " |")
    return "\n".join(lines)


def counter_lines(values):
    """按次数降序 + 名称升序，返回 [(值, 次数)]，确定性排序。"""
    counts = {}
    for v in values:
        counts[v] = counts.get(v, 0) + 1
    return sorted(((v, n) for v, n in counts.items()), key=lambda kv: (-kv[1], kv[0]))


def target_cell(row):
    targeting = row["targeting"].strip()
    params = row["target_params"].strip()
    if targeting == "self" and not params:
        return "自身"
    out = "`%s`" % targeting
    if params:
        out += " " + params
    return out


def delivery_cell(row):
    delivery = row["delivery"].strip()
    params = row["delivery_params"].strip()
    out = "`%s`" % delivery
    if params:
        out += " " + params
    return out


def cost_cell(row):
    cost = row["spirit_cost"].strip()
    try:
        drain = float(row["spirit_drain_per_sec"].strip() or "0")
    except ValueError:
        fail("%s spirit_drain_per_sec 非数值：%r" % (row["skill_id"], row["spirit_drain_per_sec"]))
    if drain > 0:
        return "%s（引导 -%s/秒）" % (cost, trim_num(row["spirit_drain_per_sec"]))
    return cost


def trim_num(raw):
    raw = (raw or "").strip()
    try:
        val = float(raw)
    except ValueError:
        return raw
    if abs(val - int(val)) < 1e-9:
        return str(int(val))
    return ("%g" % val)


def dmg_cell(row):
    raw = row["dmg_scale"].strip()
    if not raw:
        return "—"
    try:
        if float(raw) == 0.0:
            return "—"
    except ValueError:
        return raw
    return raw


def trigger_cell(row):
    trigger = row["trigger"].strip()
    cond = row["condition"].strip()
    if trigger == "none":
        return "—"
    out = "`%s`" % trigger
    if cond:
        out += "（%s）" % cond
    return out


def handler_cell(row):
    handler = row["special_handler"].strip()
    return ("`%s`" % handler) if handler else "—"


def scope_cell(row):
    tag = row["scope_tag"].strip()
    return ("`%s`" % tag) if tag else "—"


def anim_cell(row, pres_by):
    spec = (pres_by.get(row["skill_id"].strip(), {}) or {}).get("anim_spec", "").strip()
    return ("`%s`" % spec) if spec else "—"


# ---------------------------------------------------------------------------------------------
# 渲染：魂技一览
# ---------------------------------------------------------------------------------------------


def anchor_block(ctx):
    return "\n".join([
        "> 版本锚点（自动生成，禁手改）：生成本文件的数据 = 四表 `data/wuhun.csv` / `active_skill_defs.csv` / "
        "`passive_skill_defs.csv` / `skill_presentation.csv`。",
        ">",
        "> 生成自四表：56 / 505 / 504 / 1028 行 · SHA-256 `%s`" % ctx.fingerprint,
        ">",
        "> 指纹口径 = `src/Core/HandshakeValidator.ComputeCoreCsvFingerprint`（四表按 `CoreTableCatalog.CoreTableFiles` "
        "顺序拼接内容后取 SHA-256）；不含 git 版本 / 时间戳，保证 `--check` 确定性。",
        ">",
        "> **联机进房握手自波 0 起改用 `ComputeCoreDataFingerprint`**（同一套拼接/归一算法，输入集 = 四表 **+** `Data/` 下的"
        "内置技能库 JSON）——所以本文件头这个 SHA-256 只是**四表锚点**：**四表相同不等于玩法一致**，还需内置库字节一致，"
        "且两端 DLL 同版本（器武魂 170 行运行时退役等口径随 DLL 走）。",
    ])


def render_overview(ctx):
    out = []
    add = out.append
    add("# 魂技一览（四表速查）")
    add("")
    add(anchor_block(ctx))
    add("")
    add("> 本文件由 `dev/gen_skill_docs.py` 从四表**整体生成**，请勿手改（`dev/check.ps1` Gate f 会逐字节校验）。"
        "要改数值 / 名字 / 动作，改 `data/*.csv` 后重跑生成器；人读工作表请看 `docs/技能定制表.md`。")
    add("")
    add("> **W09 拳已退役**：该武魂已从 `data/wuhun.csv` 移除（现 56 个武魂），其 9 主动 + 9 被动不再存在于四表，"
        "本文件不再保留该节；历史内容见 git 历史。")
    add("")

    add("## 一、主动魂技：目标 / 投送 / 负载 词汇表")
    add("")
    add("旧口径的「原生方式 / effect_id」已随 M2 四表退役。现行主动技能的效果由四列正交描述"
        "（词表真源 = `src/Core/SkillV2Enums.cs`）：`targeting`（选谁）+ `delivery`（怎么送到）+ "
        "`payloads`（送到后做什么）+ `special_handler`（扩展钩子）。下表次数按 `data/active_skill_defs.csv` 现算。")
    add("")
    add("### 1. `targeting` 选目标（白名单 %d 值，本表用到 %d 个）" % (len(ctx.whitelist["targeting"]), len({r["targeting"].strip() for r in ctx.active})))
    add("")
    t_rows = counter_lines([r["targeting"].strip() for r in ctx.active])
    add(md_table(["值", "次数", "语义", "典型 `target_params`"], [
        ["`%s`" % v, str(n)] + list(TARGETING_DOC.get(v, ("（本文件未登记语义，见源码注释）", "—")))
        for v, n in t_rows]))
    add("")
    # 白名单项数动态取自 SkillV2Enums（禁写死：melee-qi 新增 swing_launch 后曾写死的 10 会静默滞后）
    add("### 2. `delivery` 投送形态（白名单 %d 值，本表用到 %d 个）" % (len(ctx.whitelist["delivery"]), len({r["delivery"].strip() for r in ctx.active})))
    add("")
    d_rows = counter_lines([r["delivery"].strip() for r in ctx.active])
    add(md_table(["值", "次数", "语义", "典型 `delivery_params`"], [
        ["`%s`" % v, str(n)] + list(DELIVERY_DOC.get(v, ("（本文件未登记语义，见源码注释）", "—")))
        for v, n in d_rows]))
    add("")

    all_kinds = []
    combos = []
    for r in ctx.active:
        kinds = payload_kinds(r)
        all_kinds.extend(kinds)
        combos.append("+".join(kinds))
    add("### 3. `payloads` 负载（一行可多块，`;` 分隔，块内 `kind:param=value,...`）")
    add("")
    p_rows = counter_lines(all_kinds)
    add(md_table(["kind", "出现次数", "语义"], [
        ["`%s`" % v, str(n), PAYLOAD_DOC.get(v, "（本文件未登记语义，见源码注释）")] for v, n in p_rows]))
    add("")
    add("**组合形态（按出现次数降序，前 10 种）**")
    add("")
    c_rows = counter_lines(combos)[:10]
    add(md_table(["组合", "行数"], [["`%s`" % v, str(n)] for v, n in c_rows]))
    add("")

    raw_handlers = [r["special_handler"].strip() for r in ctx.active]
    used = {h for h in raw_handlers if h}
    # 钩子项数动态取自 SkillV2Enums（禁写死：C 波 S6 把真实钩子从 7 扩到 9，写死的 7 会静默滞后）
    add("### 4. `special_handler` 扩展钩子（白名单 %d 值；本表用到 %d 个值）"
        % (len(ctx.whitelist["handler"]), len(used)))
    add("")
    h_rows = counter_lines([h for h in raw_handlers if h])
    empty = sum(1 for h in raw_handlers if not h)
    add(md_table(["值", "次数", "语义"], [
        ["`%s`" % v, str(n),
         SPECIAL_DOC.get(v) or "（本文件未登记语义，见源码注释）"] for v, n in h_rows]))
    add("")
    add("> 其余 %d 行的 `special_handler` 为空 = 该技能没有扩展钩子，效果全部由 `payloads` 决定。" % empty)
    add("")

    add("### 5. 其它列的词域")
    add("")
    school_rows = counter_lines([r["school"].strip() for r in ctx.active])
    add("- `school`（系别，%d 值）：%s" % (len(school_rows), "、".join(
        "%s %d 行" % (v, n) for v, n in school_rows)))
    tpl_vals = {r["template_ref"].strip() for r in ctx.active}
    bad_tpl = sorted(v for v in tpl_vals if not v.startswith("tpl_"))
    if bad_tpl:
        fail("template_ref 出现非 tpl_* 值：" + ",".join(bad_tpl))
    add("- `template_ref`：505 行全部是 `tpl_*`（出厂模板池引用，%d 种）" % len(tpl_vals))
    add("- `target_params` 键域：" + param_domain(ctx.active, "target_params"))
    add("- `delivery_params` 键域：" + param_domain(ctx.active, "delivery_params"))
    add("- `condition` 键域 / `effects` 键域见 §二；`payloads` 块内参数白名单见 `src/Core/SkillV2Enums.cs`"
        "（`PayloadParamKeys`），本文件不重复登记语义。")
    add("")

    add("### 6. 旧 `effect_id` → 现字段对照（过渡用，非真源）")
    add("")
    add("旧文档的 16 个 `effect_id` 词**作为 `effect_id` 已无落点**（四表根本没有这一列）；"
        "其中 `damage` / `projectile` / `cleanse` 三个只是与新字段取值**同名**（分别是 `payloads` 的 kind、"
        "`delivery` 的值、`payloads` 的 kind），语义与旧词表无关。`SkillCatalog` 现在只把 `EffectId` 当**展示标签**"
        "（`damage` / `support` / `passive` 三值）派生，运行时不靠它选分支。下表只为帮老读者把旧词翻译成现行四列：")
    add("")
    add(md_table(["旧 `effect_id`", "现等价写法（`targeting` + `delivery` + `payloads`）"],
                 [["`%s`" % old, new] for old, new in LEGACY_EFFECT_MAP]))
    add("")
    add("> 其中 11 个词（`aoe/nova/burst/control/shield/heal/cleanse/line/projectile/dash/mobility`，同一 16 词集的子集）"
        "在 `src/PassiveRuntime.cs:1449-1455` 还留着一串 `else if` 死分支（`eid` 实际只可能取 `damage/support/passive`，"
        "永不命中），已登记为技术债，本文件不再把旧词当真源。")
    add("")

    add("## 二、被动魂技：真值（`mode` / `trigger` / `condition` / `scope_tag` / `effects`）")
    add("")
    add("一条被动 = `data/passive_skill_defs.csv` 的一行，主键 `skill_id`（如 `W01_P01`）。四表里**没有** "
        "effect_id 概念，也**没有**「词缀决定被动加成类型」这回事（0.61 旧机制已废）；数值逐个技能写在 "
        "`effects` 列里，不是全表统一的固定值。")
    add("")

    add("### 1. 五列语义（次数按 `passive_skill_defs.csv` 现算）")
    add("")
    add("**`mode` 被动作用模式（白名单 %d 值，全用上）**" % len(ctx.whitelist["mode"]))
    add("")
    m_rows = counter_lines([r["mode"].strip() for r in ctx.passive])
    add(md_table(["值", "次数", "语义"], [
        ["`%s`" % v, str(n), MODE_DOC.get(v, "（本文件未登记语义，见源码注释）")] for v, n in m_rows]))
    add("")
    g_rows = counter_lines([r["trigger"].strip() for r in ctx.passive])
    g_unused = [v for v in ctx.whitelist["trigger"] if v not in {u for u, _ in g_rows}]
    add("**`trigger` 事件 / 条件触发器（已用 %d/%d）**" % (len(g_rows), len(ctx.whitelist["trigger"])))
    add("")
    add(md_table(["值", "次数", "语义"], [
        ["`%s`" % v, str(n), TRIGGER_DOC.get(v, "（本文件未登记语义，见源码注释）")] for v, n in g_rows]
        + [["`%s`" % v, "0", TRIGGER_DOC.get(v, "（本文件未登记语义，见源码注释）") + "（白名单内，四表未使用）"] for v in g_unused]))
    add("")
    add("**`scope_tag` 流派标签（空 = 不限流派）**")
    add("")
    tags = [r["scope_tag"].strip() for r in ctx.passive]
    s_rows = counter_lines([t for t in tags if t])
    add(md_table(["值", "次数", "语义"], [
        ["`%s`" % v, str(n), SCOPE_DOC.get(v, "（本文件未登记语义，见源码注释）")] for v, n in s_rows]))
    add("")
    add("> 空 `scope_tag` 共 %d 行（该被动对所有流派生效）；词表真源 = `src/Core/PassiveEngine.cs` 的 scope 标签集合。" % sum(1 for t in tags if not t))
    add("")
    conds = [r["condition"].strip() for r in ctx.passive if r["condition"].strip()]
    hp_rows = sum(1 for c in conds if "hp_pct" in c)
    rad_rows = sum(1 for c in conds if "radius" in c)
    if hp_rows != len(conds) or rad_rows != 0:
        fail("condition 列出现了本文件未登记的新形态（a2 legacy 退役后只允许 hp_pct）：%s"
             % ",".join(sorted(set(conds)))[:200])
    add("**`condition`（非空 %d 行，只出现一种形态）**" % len(conds))
    add("")
    add(md_table(["形态", "键组合", "行数", "说明"], [
        ["血量阈值", "`hp_pct=P`", str(hp_rows), "`trigger=hp_below` 的触发线（血量百分比）"],
    ]))
    add("")
    add("> 键白名单 = `SkillV2Enums.ConditionKeys`；实测只出现「血量阈值（`hp_pct`）」一类。"
        "`radius` / `duration` 已随 legacy 退役批 a2 从被动数据面退役（光环与真身领域恒缺省 12 米持续展开，见 `PassiveDefParamRules.ZeroConsumedConditionKeys`）。"
        "被动不使用 `special_handler`（504 行全空），所以本表没有该列。")
    add("")

    add("### 2. 最终值公式（四因子，逐项给 cfg 键与出厂值）")
    add("")
    add("```")
    add("最终值 = 基础值 × 年限倍率 × 同维度重复衰减 × 词缀数量衰减 × 总倍率")
    add("```")
    add("")
    add(md_table(["因子", "公式", "cfg 键（出厂值）"], [
        ["基础值", "CSV `effects` 列的原始数值（逐技能写死，按后缀定单位）", "—（真源就是 CSV）"],
        ["年限倍率", "1 + clamp( log10(魂环年份 / 10) × 15% , 0, 60% )"
                     "→ 十年 ×1.00 / 百年 ×1.15 / 千年 ×1.30 / 万年 ×1.45 / 十万年 ×1.60 封顶",
         "`[魂技] 年限倍率步长` = 15（%）<br>`[魂技] 年限倍率上限` = 60（%）"],
        ["同维度重复衰减", "同一加成维度（同一 `PassiveSlot`）第 k 次出现 × 0.7^(k−1)：首次 ×1.00、第 2 次 ×0.70、第 3 次 ×0.49……",
         "`[魂技] 多类型被动衰减` = 0.7"],
        ["词缀数量衰减", "0.7^(该魂环的词缀数 − 1)（1 词缀 ×1.00 / 2 词缀 ×0.70 / 3 词缀 ×0.49）", "`[魂技] 词缀被动衰减` = 0.7"],
        ["总倍率", "对所有被动词条统一缩放", "`[魂技] 被动数值总倍率` = 1.5"],
    ]))
    add("")
    add("**「同维度重复衰减」的精确口径（与实现逐行对齐，勿按字面「多类型」理解）**：")
    add("")
    add("- 计数单位是**加成维度（slot）**，不是「一条被动里有几种加成」。`PassiveEngine.Compute`（`:723`）在条目循环**之外**"
        "只分配一次 `rank[]`（`src/Core/PassiveEngine.cs:728`），且循环内只吃**常驻类**条目（`IsPermanentLike` 过滤，`:735`，"
        "即 `permanent` / `true_body_link`）；`Accumulate` 每吃一个 `effects` 键就取 `typeFactor = 0.7^rank[slot]` "
        "再 `rank[slot]++`（`:1130-1131`）——所以这个计数只在**该武魂的常驻类（permanent / true_body_link）条目之间共享**。")
    add("- **其它通道各自独立计数**：`conditional` / `event` / `aura` 条目走 `Aggregate`（`:1015`），它自己 new 一份 `rank[]`"
        "（`:1018`）；`scope_tag` 流派修饰走 `EvaluateScopeModifier`（`:761`），同样自备 `rank[]`（`:769`）。三个通道互不累计。")
    add("- 推论一：同一条被动给 3 个**不同**维度 → 三个 rank 都是 0 → 全部 ×1.00。旧文档「一个被动带 N 种加成，"
        "每种再乘 0.7^(N−1)」是错的。")
    add("- 推论二：**在同一通道内**，同一维度被**多条**被动重复给 → 第 2 条才 ×0.70、第 3 条 ×0.49；跨通道不累计。")
    add("- 推论三：`attack_pct` 与 `damage_pct` 落在**同一个槽**（攻击乘区），两者同时出现时按同一维度累计。")
    add("- 推论四：带 `scope_tag` 的条目里，`damage_pct` / `stagger_pct` / `knockback_pct` 这三个「流派修饰槽」**不进常驻汇总"
        "**——`Accumulate` 在 `rank[index]++` **之前**就 `continue` 掉（`:1124`），只由 `EvaluateScopeModifier` 在实战伤害路径上加权"
        "（入口 `src/CombatDamageApplier.cs:68-69`）；因此这类条目不会占用常驻通道的 rank。")
    add("")
    add("**算例**：")
    add("")
    add("- `W01_P01` = `damage_pct=6`（`scope_tag=slash`，仅斩击流派生效，走 `EvaluateScopeModifier` 通道）：千年魂环 ×1.30、"
        "该维度首次 ×1.00、单词缀 ×1.00、总倍率 ×1.5 → `6 × 1.30 × 1.00 × 1.00 × 1.5 = 11.7`，即实际给 +11.7% 伤害。")
    add("- 反例（验算本口径）`W01_P02` = `crit_chance_pct=6;crit_damage_pct=10`（无 `scope_tag`，走常驻汇总）：两个不同维度、"
        "各自首次 → 实机就是暴击率 +6 / 暴击伤害 +10；若按旧公式会错算成 4.2 / 7.0。")
    add("")
    add("> 历史：本节早前按旧口径写作「一个被动带 N 种加成，每种再乘 0.7^(N-1)」，那是照抄 cfg 帮助文本的结果；"
        "**代码侧 cfg 文案已于清债单修正为与实现一致**（`[魂技] 多类型被动衰减` 的描述串已改为「同一加成维度第 k 次"
        "出现乘 K^(k-1)…计数只在常驻类被动之间共享」，`src/DouluoDalu.cs`），现文与实现、cfg 三者同口径。")
    add("")

    add("### 3. 成长口径（纠正旧文档的「固定不成长」）")
    add("")
    add("- 被动**随魂环年份成长**：每 10 倍年份 +15%，十万年 +60% 封顶（见上表「年限倍率」）。"
        "所以「魂环获得后就固定不成长」是错的——它不随**人物等级**涨，但随**魂环年份**涨。")
    add("- 公式里**没有人物等级项**：`PassiveEngine` 只用 `PassiveContext.PlayerLevel` 做回归护栏，不参与乘算。")
    add("- 只有主动魂技的伤害吃玩家面板（等级 / 魂环数 / 契合度）；被动只给上表这些固定维度。")
    add("")

    add("### 4. 词缀现在还在，但只做三件事")
    add("")
    add("1. **数量衰减**：词缀越多，该魂环提供的被动越弱（`0.7^(词缀数-1)`，见上表）。")
    add("2. **元素前缀与改名**：元素词缀（烈焰 / 冰霜 / 雷电 / 剧毒）让技能带对应元素、名字变成「烈焰·剑气斩」；"
        "没有元素词缀时用第一个词缀做前缀。")
    add("3. **怪物本体属性**：词缀决定怪物自身生命倍率 / 抗性，以及 HUD 上显示的前缀与年份缩放。")
    add("")
    add("**明确一句**：词缀**不再决定被动加成的类型**。旧文档里「锋利 / 狂怒 / 沉重 → 伤害%」「铁鳞 → 斩击抗性」"
        "那套词缀映射是旧世代机制（靠 `PassiveNative` 猜词，该文件已随工单 12 整份退场），被动给什么只看 CSV `effects`。")
    add("")

    add("### 5. `effects` 键附录（%d 键，出现次数 + 按后缀推单位）" % len(ctx.whitelist["effect"]))
    add("")
    eff_all = []
    for r in ctx.passive:
        eff_all.extend(effect_keys(r["effects"]))
    e_rows = counter_lines(eff_all)
    add(md_table(["键", "出现次数", "单位（按命名后缀推断）"], [
        ["`%s`" % v, str(n), unit_of(v)] for v, n in e_rows]))
    add("")
    unused = [k for k in ctx.whitelist["effect"] if k not in dict(e_rows)]
    if unused:
        add("> 白名单里但四表未使用的键：%s。" % "、".join("`%s`" % k for k in unused))
        add("")
    add("> 单位只按命名后缀推断（`_pct` = 百分比、`_flat` = 定值、无后缀 = 原值直读），不在这里发明语义；"
        "每个键的确切含义与生效口径见 `src/Core/PassiveEngine.cs` 与 `docs/参数契约.md`。")
    add("")

    add("## 三、各武魂魂技表")
    add("")
    add("> 主动表 10 列（`skill_id` 是主键）；被动表 7 列。行序 = `data/wuhun.csv` 行序，表内按槽位升序。"
        "本文件只写数据、不写描述（`display_desc` / `anim_spec` 见 `docs/技能定制表.md`，交叉靠 `skill_id`）。")
    add("")
    for wid in ctx.order:
        w = ctx.wuhun_by[wid]
        add("### %s（%s · %s）" % (w["wuhun_name"].strip(), wid, w["wuhun_category"].strip()))
        add("")
        acts = [ctx.active_by[wid][s] for s in sorted(ctx.active_by[wid])]
        add("**主动（%d）**" % len(acts))
        add("")
        add(md_table(["槽", "skill_id", "技能", "系别", "目标 / 范围", "投送", "负载", "CD", "魂力", "伤害系数"], [
            [r["slot"].strip(), "`%s`" % r["skill_id"].strip(), r["name_base"].strip(), r["school"].strip(),
             target_cell(r), delivery_cell(r), r["payloads"].strip(), r["cd"].strip(), cost_cell(r), dmg_cell(r)]
            for r in acts]))
        add("")
        passives = [ctx.passive_by[wid][s] for s in sorted(ctx.passive_by[wid])]
        add("**被动（%d）**" % len(passives))
        add("")
        add(md_table(["槽", "skill_id", "被动名", "模式", "触发 / 条件", "流派标签", "效果"], [
            [r["slot"].strip(), "`%s`" % r["skill_id"].strip(), r["name_base"].strip(), "`%s`" % r["mode"].strip(),
             trigger_cell(r), scope_cell(r), r["effects"].strip()]
            for r in passives]))
        add("")
    return "\n".join(out).rstrip("\n") + "\n"


def unit_of(key):
    if key.endswith("_pct"):
        return "百分比（%）"
    if key.endswith("_flat"):
        return "定值"
    return "原值直读（无后缀）"


def param_domain(rows, col):
    parts = []
    for r in rows:
        parts.extend(param_keys(r[col], ";"))
    rows2 = counter_lines(parts)
    return "、".join("`%s` %d" % (v, n) for v, n in rows2)


# ---------------------------------------------------------------------------------------------
# 渲染：技能定制表
# ---------------------------------------------------------------------------------------------


def render_custom(ctx):
    out = []
    add = out.append
    add("# 魂环修炼 Mod 技能定制表（动作 + 实际效果）")
    add("")
    add(anchor_block(ctx))
    add("")
    add("> **定位**：本表是四表的自动生成产物（禁手改）。改技能动作 / 效果只有两条路——改 `data/*.csv`"
        "（改四表 = 换包边界，改完须重跑 `python dev/gen_skill_docs.py` 让 Gate f 转绿），"
        "或用游戏内魂技工坊 / 治理面板写世界注册表（房主侧零换包）。**手改本表无效**（Gate f 逐字节锁），"
        "详细步骤见下方「填写方法」。")
    add("")
    add("> 用途：① 对照查看每个技能的**动作**与**实际效果**；② 要调整时按下面「填写方法」的两条链路之一去改真源，"
        "改完必须跑 `dev/check.ps1`。")
    add(">")
    add("> 本文件由 `dev/gen_skill_docs.py` 从四表**整体生成**（含 §一 / §二 全部表格），请勿手改；"
        "`dev/check.ps1` Gate f 会逐字节校验。**人工维护的内容集中在两处**：① 生成器里的 `CHECK_NOTES`（§二「名实校验」36 格）"
        "与 `SECTION_NOTES`（逐武魂注记）；② §零 / §三 / §八 / §九 四节正文（同样内嵌在生成器里）。")
    add("")
    add("> **W09 拳已退役**：该武魂已从 `data/wuhun.csv` 移除（现 56 个武魂），其 9 主动 + 9 被动不再存在于四表，"
        "本文件不再保留该节；历史内容见 git 历史。")
    add("")
    add("> 命名硬约束见下方「零、技能命名总原则」。")
    add("")

    add("## 填写方法")
    add("")
    add("本文件是**只读工作表**：先在这里看清「这个技能长什么样、放什么动作、效果是什么」，要改就走下面两条真链路。"
        "两条链路都会影响分发给朋友的包，改完必须跑 `dev/check.ps1`。")
    add("")
    add("### 链路 ①：改四表 CSV（= 换包边界）")
    add("")
    add("- **落点**：`data/active_skill_defs.csv`（主动：`targeting` / `delivery` / `payloads` / `cd` / `spirit_cost` / "
        "`dmg_scale` / `display_desc`…）、`data/passive_skill_defs.csv`（被动：`mode` / `trigger` / `condition` / "
        "`scope_tag` / `effects`）、`data/skill_presentation.csv`（`anim_spec` 动作 + `effect_text` 演出文案）、"
        "`data/wuhun.csv`（武魂本体）。")
    add("- **动作写在 `skill_presentation.anim_spec` 列**，语法：`动作[+动作];dash:米;back:米;block:秒;delay:秒;"
        "hold[:0~1];seg:起,止`（解析器 = `src/Core/SkillActionParser.cs`）。动作名必须出现在 §三「可用动作清单」里，"
        "否则 Gate c/e 报红。")
    add("- **改了就要整体换包**：任何一格变动都会改变四表 SHA-256 指纹（算法 = "
        "`src/Core/HandshakeValidator.ComputeCoreCsvFingerprint`，四表按 `CoreTableCatalog.CoreTableFiles` 顺序拼接），"
        "两端指纹不一致 → 进房握手直接拒入并提示换包。")
    add("- **内置技能库同权**：`Data/skill_baseline_v4.json`（随包只读的定义库；波 0 起随包）"
        "已并入联机指纹的第一层输入（`ComputeCoreDataFingerprint` = 四表 + 该 JSON，同一套算法；进房提示文案会点名"
        "「内置技能库」）⇒ 改它一个字节与改一格 CSV 等价，同样**整包换**。")
    add("- **口径提醒（波 0 起）**：**四表 SHA 相同 ≠ 玩法一致**。要两人真的一样玩，还需 ① 内置库字节一致（上面那条）"
        "+ ② 两端 DLL 同版本（器武魂 170 行运行时退役等运行时口径随 DLL 走）。任一项不同 ⇒ 换包，"
        "不要只拷 `data/*.csv` 或只拷 JSON。")
    add("- **门槛**：`dev/check.ps1`（Gate c 四表强类型校验 / Gate c/e 动作名单源互审 / Gate f 本文档与四表一致）。"
        "改完先重跑生成器 `python dev/gen_skill_docs.py`，否则 Gate f 红。")
    add("")
    add("### 链路 ②：游戏内魂技工坊 / 治理面板写世界注册表（不换包）")
    add("")
    add("- **真源是服务器的世界注册表**，不是这四张 CSV。唯一写入口 = `src/SkillRegistryWriteService.cs`："
        "**服务器独占写**（单人房主同样是服务器；客机写会被拒：「只有房主可以写入服务器定义库」），"
        "写入前过治理闸（结构 → lint → limits → budget 只记），通过后内存 upsert + 落盘 + 重建清单。")
    add("- **零新 RPC**：客户端不写表，只按「清单聚合哈希不一致 → 拉取式分块载荷」自动同步（周期重拉 ≤60 秒），"
        "所以你改完，别人会自己拿到新定义。")
    add("- **限速**：写入吃 `SkillGovernanceConfig.Limits()` 的每分钟写入数，超了直接拒（提示「写入太频繁，请稍后再试」）。")
    add("- **三层权威**：L1 = 本服务（服务器独占写、客户端只读拉取）；L2 = 载入时净化兜底（房主手改注册表文件）；"
        "L3 = 改过的客户端整体兜底。")
    add("")
    add("### 两条链路怎么选")
    add("")
    add(md_table(["你要改的", "走哪条", "要不要重发 zip"], [
        ["内置 56 武魂的技能名字 / 数值 / 动作 / 描述", "① 改 `data/*.csv`", "**要**（四表指纹会变）"],
        ["只想在这个世界里加自定义魂技 / 调这个世界的内置技", "② 游戏内魂技工坊 / 治理面板", "不要（只影响这个世界）"],
    ]))
    add("")

    add(ZERO_SECTION)
    add("")
    add("---")
    add("")

    add("## 一、主动技能（按武魂）")
    add("")
    add("> 9 列：`槽 | 技能 | 系别 | CD | 魂力 | 目标 / 范围 | 实际效果（display_desc 真源） | "
        "表现动作（anim_spec） | 特殊处理`。目标 / 投送列的取值域见 `docs/魂技一览.md` §一；"
        "W22 是唯一 10 条候选池（`MaxSkills=9`）。")
    add("")
    for wid in ctx.order:
        w = ctx.wuhun_by[wid]
        notes = SECTION_NOTES.get((wid, "active"), {})
        add("### %s %s（%s）" % (wid, w["wuhun_name"].strip(), w["wuhun_category"].strip()))
        add("")
        for line in notes.get("pre", []):
            add("> " + line)
            add("")
        acts = [ctx.active_by[wid][s] for s in sorted(ctx.active_by[wid])]
        add(md_table(["槽", "技能", "系别", "CD", "魂力", "目标 / 范围", "实际效果（`display_desc` 真源）",
                      "表现动作（`anim_spec`）", "特殊处理"], [
            [r["slot"].strip(), r["name_base"].strip(), r["school"].strip(), r["cd"].strip(), cost_cell(r),
             target_cell(r) + zone_suffix(r), r["display_desc"].strip(), anim_cell(r, ctx.pres_by), handler_cell(r)]
            for r in acts]))
        add("")
        for line in notes.get("post", []):
            add("> " + line)
            add("")

    add("## 二、被动技能（按武魂）")
    add("")
    add("> 8 列：`槽 | 被动名 | 模式 | 触发 | 流派标签 | 效果（effects 真源） | 实际效果（display_desc 真源） | 名实校验`。"
        "「效果」列是 `data/passive_skill_defs.csv` 的 `effects` **原串**（不翻译、不简化，避免造第二套语义），"
        "键含义与单位见 `docs/魂技一览.md` §二 第 5 小节；「实际效果」列是该表 `display_desc` **原样散文**"
        "（就是游戏内技能面板展示的同一段文案，带风味前缀与括号限定，与左侧机器可读的 `effects` 列互为对照）；"
        "「名实校验」列是人工复核留档（`—` = 尚未逐条复核）。")
    add("")
    for wid in ctx.order:
        w = ctx.wuhun_by[wid]
        notes = SECTION_NOTES.get((wid, "passive"), {})
        add("### %s %s" % (wid, w["wuhun_name"].strip()))
        add("")
        for line in notes.get("pre", []):
            add("> " + line)
            add("")
        passives = [ctx.passive_by[wid][s] for s in sorted(ctx.passive_by[wid])]
        add(md_table(["槽", "被动名", "模式", "触发", "流派标签", "效果（`effects` 真源）",
                      "实际效果（`display_desc` 真源）", "名实校验"], [
            [r["slot"].strip(), r["name_base"].strip(), "`%s`" % r["mode"].strip(), trigger_cell(r), scope_cell(r),
             r["effects"].strip(), r["display_desc"].strip(), CHECK_NOTES.get(r["skill_id"].strip(), "—")]
            for r in passives]))
        add("")
        for line in notes.get("post", []):
            add("> " + line)
            add("")

    add(ACTION_SECTION)
    add("")
    add("## 四、实现说明")
    add("")
    add("- **动作落点 = CSV `anim_spec` 列**（不是代码里的按技能覆盖表）：运行时 `SkillChoreography` 直接按该列演奏，"
        "§一 / §二 的「表现动作」列就是这列原样；改动作 = 改 `data/skill_presentation.csv`。")
    add("- **效果落点 = `SkillPrimitivePlan` / `payloads` 派发**（不是 `CastSkill` 的分支参数）：`CastSkill` 现在只做"
        "「解析 → 取 plan → 冷却 / 充能门 → 派发」，实际效果由 `payloads` 列的原语块执行。")
    add("- 动作是**表现层**，伤害结算仍是现有公式（可加 `delay` 和动作前摇对齐）")
    add("- 元素 / 状态只对「主动伤害类」有意义；被动只给属性。现在 56 个武魂共 505 个主动技能（55 × 9 + W22 × 10）。")
    add("")

    add(TRUEBODY_SECTION)
    add("")
    add(BOSS_SECTION)
    add("")
    return "\n".join(out).rstrip("\n") + "\n"


def zone_suffix(row):
    """定制表 §一 的目标列追加「投送」信息（非 instant 才有，便于人读；与一览的独立列等价）。"""
    delivery = row["delivery"].strip()
    if delivery == "instant":
        return ""
    return "；" + delivery_cell(row)


# ---------------------------------------------------------------------------------------------
# 入口
# ---------------------------------------------------------------------------------------------


def build(root):
    ctx = Ctx(root)
    docs = {
        OVERVIEW_DOC: render_overview(ctx),
        CUSTOM_DOC: render_custom(ctx),
    }
    return ctx, docs


def as_bytes(text):
    return text.replace("\r\n", "\n").replace("\n", NEWLINE).encode("utf-8")


def diff_lines(expected, actual, limit=20):
    exp = expected.decode("utf-8").split("\n")
    act = actual.decode("utf-8").split("\n")
    hits = []
    sm = difflib.SequenceMatcher(None, act, exp, autojunk=False)
    for tag, i1, i2, _j1, _j2 in sm.get_opcodes():
        if tag == "equal":
            continue
        for n in range(i1, min(i2, i1 + 3)):
            hits.append(n + 1)
        if not (i2 > i1):
            hits.append(i1 + 1)
        if len(hits) >= limit:
            break
    uniq = []
    for n in sorted(set(hits)):
        if n not in uniq:
            uniq.append(n)
    return uniq[:limit], len(exp) - 1, len(act) - 1


def main(argv):
    # Windows 控制台默认 GBK：把不可编码字符降级为 '?'，避免「报告本身把门禁崩掉」。
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(errors="replace")
        except (AttributeError, ValueError):
            pass
    root = repo_root()
    check = False
    i = 0
    while i < len(argv):
        arg = argv[i]
        if arg == "--check":
            check = True
        elif arg == "--root":
            i += 1
            if i >= len(argv):
                sys.stderr.write("--root 需要一个路径\n")
                return 2
            root = argv[i]
        elif arg in ("-h", "--help"):
            sys.stdout.write(__doc__ or "")
            return 0
        else:
            sys.stderr.write("未知参数：%s（可用：--check / --root <repo>）\n" % arg)
            return 2
        i += 1

    try:
        ctx, docs = build(root)
    except DocGenError as e:
        sys.stderr.write("FAIL 四表不变量校验未通过：%s\n" % e)
        return 1

    if not check:
        for name, text in docs.items():
            path = os.path.join(root, "docs", name)
            old = None
            if os.path.isfile(path):
                with io.open(path, "rb") as f:
                    old = f.read()
            new = as_bytes(text)
            if old == new:
                sys.stdout.write("skip（零 diff）：docs/%s\n" % name)
                continue
            write_text(path, text)
            sys.stdout.write("write：docs/%s\n" % name)
        sys.stdout.write("OK 指纹=%s（四表 56/505/504/1028）\n" % ctx.fingerprint)
        return 0

    bad = 0
    for name, text in docs.items():
        path = os.path.join(root, "docs", name)
        if not os.path.isfile(path):
            sys.stderr.write("FAIL docs/%s 不存在（先跑：python dev/gen_skill_docs.py）\n" % name)
            bad += 1
            continue
        with io.open(path, "rb") as f:
            actual = f.read()
        expected = as_bytes(text)
        if actual == expected:
            sys.stdout.write("OK docs/%s（逐字节一致，%d 行）\n" % (name, expected.count(b"\n")))
            continue
        # 换行符差异不算不同步（仓库 autocrlf 会把 blob 存成 LF、检出成 CRLF，跨机器不一定一致）。
        # 先按 LF 归一再比一次：一致则放过并提示，内容一旦有差异仍然红。
        if actual.replace(b"\r\n", b"\n") == expected.replace(b"\r\n", b"\n"):
            sys.stdout.write("OK docs/%s（仅换行符不同，已按 LF 归一后一致；建议跑一次生成器对齐 eol）\n" % name)
            continue
        bad += 1
        lines_hit, exp_n, act_n = diff_lines(expected, actual)
        sys.stderr.write("FAIL docs/%s 与四表不一致（生成 %d 行 / 磁盘 %d 行），漂移行号（磁盘侧）：%s\n"
                         % (name, exp_n, act_n, ",".join(str(n) for n in lines_hit)))
        sys.stderr.write("     修法：python dev/gen_skill_docs.py（重新生成）。"
                         "若手工改过该文件，请改生成器模板或 data/*.csv。\n")
    if bad:
        sys.stderr.write("FAIL 文档与四表不同步（%d 个文件）。\n" % bad)
        return 1
    sys.stdout.write("OK 文档与四表 逐字节一致（指纹 %s）\n" % ctx.fingerprint)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
