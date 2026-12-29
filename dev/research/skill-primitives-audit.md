# 56 武魂 × 1,008 魂技数据表与执行代码普查报告（原语组合体系前置调研）

> **调研范围**：`E:\steam\steamapps\common\Valheim\DouluoDaluMod` 全量 5 张数据表（`data/*.csv`）与现行魂技执行管线源码（`src/SkillSystem.cs`、`src/SkillCustom.cs`、`src/SkillProjectiles.cs`、`src/SkillArchetype.cs`、`src/SkillCategoryFx.cs`、`src/SkillCustomActions.cs`、`src/SkillChoreography.cs`、`src/SkillCounter.cs`、`src/SkillChannelRoot.cs`、`src/SkillDamageSuppress.cs`、`src/SkillSounds.cs`、`src/DdBuffs.cs`、`src/SoulBuffs.cs`、`src/PassiveNative.cs`、`src/MonsterYear.cs`、`src/DouluoDalu.cs`、`dev/gen_skills.py`）。  
> **数据口径**：本文全部统计数字均通过只读 PowerShell 脚本对真实 CSV 与源码逐行运行得出，零估算；关键论断均附具体 CSV 行号或 `src/<文件>:<行号>` 依据。

---

## 执行摘要（TL;DR）

1. **数据表层面**：56 武魂 × 18 魂技 = 1,008 条数据行结构完整，但存在**五类高影响结构缺陷**：
   - **主被动同名主键碰撞（3 处）**：`B15|死亡分裂`、`B16|攀爬`、`B20|死亡分裂` 在 `skills.csv` 同时作为主动与被动存在，而 `skill_actions.csv` 主键未含 `type`，导致被折叠为 1,005 行。
   - **音效表孤儿键（2 处）**：`skill_sounds.csv:15`（`W01|嗜血`）与 `:17`（`W01|铁壁`）在 `W01(剑)` 技能池中根本不存在（对应 `W02|铁壁` 反而漏配）；且文件换行符混用（CRLF=4, LF=22）。
   - **66 条主动技能列错位**：100% 精确重合——66 条 `school` 为空的主动技能（兽武魂 39 + Boss 27），其 `effect_text` 全是 2 字流派名（`控制/防御/辅助/敏攻/治疗`），根因在 `dev/gen_skills.py:175-179` 仅按 `/` 切分且只扫 `desc`。
   - **数值字段高度僵化且含误解析**：504 主动中 `spirit_cost` 全部为 `20.0`、`cd` 有 503 条为 `15.0`（仅 `W01|万剑归宗` 为 `30.0`）、`dmg_scale` 有 491 条留空；仅有的 13 条 `dmg_scale` 中竟有 **5 条**是 `dev/gen_skills.py:21` 单字匹配「重/中」的误命中（如 `B07|负重` 因「团队负重」含「重」获 `dmg_scale=3.0`）；`control_time` 中 `W13/B04|束缚挣脱` 因「解定身」含「定身」误标 `3.0s`。
   - **11 对兽武魂 100% 模板克隆**：`B18~B28`（11 个后期兽武魂）与 `B01~B15` 中的 11 个武魂在全部 9 主动 + 9 被动上完全逐字一致（占全量 198/1,008 = 19.6%），全库实际独立武魂模板为 **45 套**。
2. **主动执行管线层面**：
   - 现行分发顺序为 `TryChannel`（2 个引导）→ `SkillCustom.TryCast`（18 个手写）→ `SkillArchetype.Cast`（覆盖剩余全部 484 条）→ `SkillSystem.cs:838-950`（**因 `SkillArchetype.Cast` 未限 `weapon` 且 `Other=0`，已 100% 沦为死代码**）。
   - 20 个手写技能中 **15 个本质是参数不同的通用原语组合**，仅 **5 个**含特殊机制（且发现严重实装 Bug：`W01|剑气斩` 因 `ProjectileHitActive` 从未置 `true` 在 0.9s 内会自锁月牙弹道伤害；`W01|破甲刺` 实际无破甲/易伤；`W01|万剑归宗` 实为直线散射而非追踪；`W02|旋风斧` 传 `"slash"` 落入无类型伤害）。
   - `SkillArchetype.cs` 的 18 大类（`skill_archetypes.csv` 零手工覆盖、`Other=0`）存在严重关键词误判与空壳化：`Guard` 把 49/56 个非格挡护盾/攻击/领域技能强转弹反；`Ranged` 因单字「雷」把锤/冲锋/雷域变光球且 `ApplyStatusByKeywords(player, null, all)` 传 `null` 空跑；`Summon`（22 条）100% 为无 AI 装饰虚影；`SelfBuff` 有 26/41 条落入 `+20% 伤害` 兜底；`AoeDebuff` 把友方增益领域（丰收/大地/森林领域）错当敌人减益圈。
3. **被动执行管线层面**：
   - `PassiveNative.cs` 的 100 条命名规则（0 条死规则）命中 **280/504（55.6%）**，25 条 `BaseOf` 兜底命中 **224/504（44.4%）**，`BaseOf("misc")` 与 `default` 均为 0。
   - 但因底层仅有 13 个常驻属性槽，**142/504（28.2%）** 存在 `LabelKey != Target`（界面显示与实际生效属性不符）；按语义保真度实测：**仅 103 条（20.4%）语义准确，217 条（43.1%）为近似折算，高达 184 条（36.5%）与中文描述南辕北辙**（如魂力回复→魂力上限、移速→伤害+生命、闪避→生命、脱战回血→战斗吸血、夜视/寻矿/巧手→魂力上限）。
4. **原语组合可行性结论**：
   - 只需构建 **6 维正交原语积木**（8 种 Targeting + 8 种 Delivery + 9 种 Payload + 统一 Buff/Debuff 状态层 + 表现层 + 6 个低耦合 `special_handler` 扩展钩子）：
     - **纯通用核心原语**即可完整覆盖 **441/504（87.5%）** 主动魂技；
     - 补齐通用实体生成原语（召唤物 AI + 触发陷阱）后覆盖 **466/504（92.5%）**；
     - 仅剩 **38/504（7.5%）** 涉及 Valheim 建筑农耕交互、生命链接分摊、特殊地形移动、亡语自爆、实体骨墙与万剑归宗武器克隆齐射，通过 6 个独立 `special_handler` 承接。

---

## 一、5 张数据表现状与一致性体检

### 1.1 五表基础规格精确统计

| 文件名 | 大小(字节) | 编码 | 换行符 | 总行数 | 注释行(`#`) | 表头行 | 有效数据行 | 分隔符 | 列数 | 列头定义 |
|---|---:|---|---|---:|---:|---:|---:|---|---:|---|
| `data/wuhun.csv` | 2,195 | UTF-8 (无 BOM) | CRLF (57) | 57 | 0 | 1 | **56** | `,` | 7 | `wuhun_id,wuhun_category,wuhun_name,alias,two_handed,base_panel_mult,growth_mult` |
| `data/skills.csv` | 82,320 | UTF-8 (无 BOM) | CRLF (1009) | 1,009 | 0 | 1 | **1,008** | `,` | 18 | `wuhun_id,wuhun_category,wuhun_name,type,slot,school,name_base,effect_text,dmg_scale,cd,spirit_cost,control_time,effect_id,affix_inherit,name_prefix_priority,grow_lv1,grow_lv99,two_handed` |
| `data/skill_actions.csv` | 22,460 | UTF-8 (无 BOM) | CRLF (1011) | 1,011 | 5 | 1 (行6) | **1,005** | `\|` | 4 | `wuhunId\|skillName\|actionSpec\|effectText` |
| `data/skill_archetypes.csv` | 13,743 | UTF-8 (无 BOM) | CRLF (507) | 507 | 2 | 1 (行3) | **504** | `\|` | 4 | `wuhunId\|skillName\|archetypeIndex\|archetypeName` |
| `data/skill_sounds.csv` | 1,382 | UTF-8 (无 BOM) | **混合 (CRLF=4, LF=22)** | 26 | 13 | 1 (行10) | **12** | `\|` | 5 | `wuhunId\|skillName\|sound\|volume\|pitch` |

补充结构事实：
- `data/wuhun.csv`：56 个武魂分布为 `weapon=20`（编号 `W01~W13`, `W15~W21`，**跳号缺少 `W14`**）、`beast=28`（`B01~B28`）、`boss=8`（`S01~S08`）。`two_handed=1` 仅 3 个（`W19` 双手剑、`W20` 双手斧、`W21` 双手锤），对应 `base_panel_mult=1.35`、`growth_mult=1.20`；其余 53 个均为 `0 / 1.00 / 1.00`。`alias` 列有 34 行留空。
- `data/skills.csv`：严格满足 `56 × (9 主动 + 9 被动) = 1,008` 行；全部 1,009 行按 `,` 切分均为 18 列，无列错乱；与 `wuhun.csv` 的 `wuhun_id / wuhun_name / wuhun_category / two_handed` 交叉比对 **0 不一致**；`affix_inherit` 严格为主动 `1`（504）、被动 `0`（504）。

### 1.2 跨表对账与主键冲突

1. **`skills.csv` 内部主被动同名碰撞（3 处）→ `skill_actions.csv` 缺失 3 行**：
   - `skills.csv` 按 `(wuhun_id, type, name_base)` 唯一（0 重复），但按 `(wuhun_id, name_base)` 存在 **3 组重复**：
     - `B15(剧毒史莱姆)|死亡分裂`：`skills.csv:622`（`active, slot9, summon, 死亡分裂强化`）与 `skills.csv:624`（`passive, slot2, misc, 死亡分裂`）
     - `B16(深渊蛛)|攀爬`：`skills.csv:634`（`active, slot3, mobility, 攀爬`）与 `skills.csv:641`（`passive, slot1, misc, 攀爬`）
     - `B20(壁虱后)|死亡分裂`：`skills.csv:856`（`active, slot9, summon, 死亡分裂强化`）与 `skills.csv:858`（`passive, slot2, misc, 死亡分裂`）
   - `skill_actions.csv`（以及 `SkillCustomActions.cs:96`）采用 `wuhunId|skillName` 作为唯一键，导致 1,008 条魂技被去重为 **1,005 行**（与 `skills.csv` 去重后唯一键数 1,005 精确一致，0 孤儿行）。
   - 全局跨武魂重名统计：504 主动中有 **119 个**技能名跨武魂复用（高频：`战吼`×12、`震地`×9、`护盾`×8、`嘲讽`×7、`恐惧`×6、`生命链接/净化/铁壁/咆哮/山崩`×5）；504 被动中有 **81 个**技能名跨武魂复用（高频：`魂力回复`×50、`全抗成长`×48、`契合专精`×41、`生命成长`×21）。
2. **`skill_archetypes.csv` vs `skills.csv` 主动行**：
   - **504 对 504 精确匹配**，0 重复、0 缺失、0 多余；且与 `SkillArchetype.Classify()` 自动分类结果 **0 差异**（当前尚未有手工覆盖条目）。
3. **`skill_sounds.csv` 跨表对账发现 2 条孤儿键 + 1 处漏配**：
   - `data/skill_sounds.csv:15`：`W01|嗜血|sfx_sword_hit|1|1` — **`W01(剑)` 不存在名为「嗜血」的技能**（「嗜血」属于 `W02(斧)`，见行 16，及 `W20(双手斧)`）。
   - `data/skill_sounds.csv:17`：`W01|铁壁|sfx_metal_shield_blocked|1|1` — **`W01(剑)` 不存在名为「铁壁」的技能**；而真正手写定制了「铁壁」的 `W02(斧)`（`SkillCustom.cs:614`）反而未在表中配置，只能走代码 fallback `sfx_metal_shield_blocked`。
   - 行 25~26 使用了子事件后缀语法：`W01|万剑归宗#spawn`、`W01|万剑归宗#fire`（对应 `SkillProjectiles.cs:316, 358` 硬编码调用）。
4. **`skill_actions.csv` 覆盖现状与语义漂移**：
   - 1,005 行中仅 **20 行**填写了非空 `actionSpec` 与 `effectText`（`W01` 9 条、`W02` 9 条、`W03` 2 条，见行 7~19 与行 344~350）。
   - 这 20 行的 `effectText` 均与 `skills.csv` 发生显著漂移，例如：`skill_actions.csv:14` `W02|战吼` 写「直接踉跄周围10范围内所有敌对生物 造成钝击伤害 且播放震地特效 冷却8秒」，而 `skills.csv:25` 写「挑衅减伤 / cd=15.0」；`actionSpec` 写法亦不统一（同为不播动作，存在 `无动作`、`不播放动作`、`none` 三种写法，且 `W01|格挡反击` 写中文连接词 `blocking和swing_longsword2`）。
5. **11 对兽武魂（22 个武魂）完整模板克隆**：
   - 经脚本比对全量 9 主动 + 9 被动签名，以下 **11 对**武魂的全部 18 条魂技逐字完全一致（计 198 条克隆行，占全库 19.6%）：
     - `B01(疾风狼) == B18(芬里)`、`B02(大地熊) == B25(恶骨)`、`B03(獠牙野猪) == B19(灰烬刚鬣)`
     - `B06(深海蛇) == B23(骨骺蛟龙)`、`B08(山岳巨魔) == B24(厄妖)`、`B09(灰矮人) == B22(矮人)`
     - `B10(白骨) == B28(灰烬僵尸)`、`B11(岩石巨人) == B27(灰巨人)`、`B12(血蚊) == B21(壁虱幼虫)`
     - `B13(夜蝠) == B26(灰烬之鹫)`、`B15(剧毒史莱姆) == B20(壁虱后)`

### 1.3 `skills.csv` 空值分布与异常数值体检

| 列名 | 主动空值数 (/504) | 被动空值数 (/504) | 体检结论与根因 |
|---|---:|---:|---|
| `school` | **66** | 504 | **异常**：66 条 `school` 为空的主动技能，与 `effect_text` 仅为 2 字流派名（`控制`23/`防御`19/`辅助`16/`敏攻`5/`治疗`3）的 66 行 **100% 精确重合**；根因在 `dev/gen_skills.py:175-177` 仅当 `effect` 含 `/` 时拆分流派，无 `/` 时流派词落入 `effect_text`，进而导致 `dev/gen_skills.py:179` 无法命中关键词而被误标 `effect_id=damage`（如 `B04|团队加速`、`S02|召唤树精`、`B07|团队负重`）。 |
| `dmg_scale` | **491** | 504 | **严重稀疏+误解析**：仅 13 条主动非空（`1.8`×6、`3.0`×7），其中 **5 条是单字误命中**（`dev/gen_skills.py:21` `DMG_KEYWORDS=[("重",3.0),("中",1.8),("轻",1.0)]`）：`skills.csv:472` `B07|负重(团队负重)` 误得 `3.0`；`W06|毒刃(中毒)`、`W07|治疗箭(命中友方回血)`、`W01|生命之剑(吸血斩命中回血)`、`W03/W21|回魂重击(命中回魂)` 均因含「中」字误得 `1.8`。 |
| `cd` | 0 | 504 | **无分化**：`cd<=0` 为 0 条；**503 条全为 `15.0`**，仅 1 条（`skills.csv:3` `W01|万剑归宗`）为 `30.0`。 |
| `spirit_cost` | 0 | 504 | **完全无分化**：`spirit_cost<0` 或 `==0` 为 0 条；**504 条全部硬编码为 `20.0`**。 |
| `control_time` | 0 | 504 | 425 条为 `0.0`，79 条 `>0`（`0.5`×15、`1.0`×2、`2.0`×14、`3.0`×18、`4.0`×17、`6.0`×13）。存在**反向误标**：`skills.csv:223` `W13|束缚挣脱(解定身)` 与 `skills.csv:423` `B04|束缚挣脱(解定身)` 因含「定身」误得 `control_time=3.0`（`dev/gen_skills.py:23`）；6 条纯 DOT 技能（中毒/燃烧/腐蚀）亦被写入 `control_time=4.0`。 |
| `name_prefix_priority` | **504** | **504** | **100% 死列**（全表 1,008 行全空）。 |
| `grow_lv1` / `grow_lv99` | 504 | **459** | 仅 45 条兽/Boss 被动有值，且前缀格式不统一（`+10 -> 40`、`0 -> 8`、`+5 -> 30`，左列偶带 `+`，右列全不带 `+`）；运行时 `PassiveNative.cs` 完全未使用此两列。 |

---

## 二、504 条主动魂技深度聚类

### 2.1 按 `effect_id`、`school` 与 `skill_archetypes.csv`（18 大类）精确分布

#### (1) 按 `skills.csv` 的 `effect_id` 分布（10 类，N=504）

| `effect_id` | 条数 | 占比 | 代表样例 |
|---|---:|---:|---|
| `damage` | 204 | 40.5% | `W01|破甲刺(刺击降甲)`、`W02|开山斧(重斩)`（含大量因 `school` 错位落入兜底的非伤害技） |
| `control` | 70 | 13.9% | `W01|剑阵束缚(剑阵减速定身)`、`W02|断筋(减速破腿)`、`W03|雷霆重击(雷钝击眩晕)` |
| `support` | 57 | 11.3% | `W01|剑心通明(增攻速暴击)`、`W03|回魂重击(命中回魂)`、`W16|天工造物` |
| `shield` | 38 | 7.5% | `W01|格挡反击`、`W01|剑意护体`、`W02|铁壁`、`W18|坚不可摧` |
| `mobility` | 35 | 6.9% | `W01|剑影步`、`W02|狂暴冲锋`、`W06|影袭`、`B05|飞天` |
| `aoe` | 34 | 6.7% | `W01|剑气斩`、`W01|万剑归宗`、`W02|旋风斧`、`W02|斧刃风暴` |
| `heal` | 31 | 6.2% | `W01|生命之剑`、`W02|嗜血`、`W07|治疗箭`、`W10|治疗` |
| `taunt` | 19 | 3.8% | `W02|战吼`、`W03|嘲讽`、`W18|战吼`、`B03|怒吼` |
| `summon` | 9 | 1.8% | `W10|召唤元素`、`B01|狼群召唤`、`B15/B20|分裂`、`B15/B20|死亡分裂` |
| `cleanse` | 7 | 1.4% | `W11/W12|净化`、`W13/B04|束缚挣脱`、`B04|净化之光` |

#### (2) 按 `skills.csv` 的 `school` 分布（N=504）

| `school` | 条数 | 占比 | 说明 |
|---|---:|---:|---|
| `强攻` | 104 | 20.6% | 单体爆发/范围重击主轴 |
| `辅助` | 94 | 18.7% | 增益、光环、召唤、生活交互等 |
| `防御` | 78 | 15.5% | 护盾、减伤、格挡、嘲讽 |
| `控制` | 72 | 14.3% | 眩晕、定身、减速、击退、恐惧 |
| `（空）` | **66** | 13.1% | 全部来自兽武魂(39)+Boss(27) 的 `/` 缺失错位行 |
| `敏攻` | 54 | 10.7% | 位移、突进、连击、背刺、闪避 |
| `治疗` | 34 | 6.7% | 治疗、吸血、生命链接、净化 |
| `被动触发型主动` | **2** | 0.4% | 仅 `skills.csv:622` `B15|死亡分裂` 与 `skills.csv:856` `B20|死亡分裂` |

#### (3) 按 `skill_archetypes.csv`（`DdArchetype` 18 大类）分布（N=504）

| 索引 | 大类枚举 (`DdArchetype`) | 中文名 | 总条数 | 占比 | 器武魂 | 兽武魂 | Boss |
|---:|---|---|---:|---:|---:|---:|---:|
| 0 | `Mobility` | 位移 | 36 | 7.1% | 11 | 23 | 2 |
| 1 | `Guard` | 格挡 | 56 | 11.1% | 21 | 27 | 8 |
| 2 | `Counter` | 格挡反击 | 4 | 0.8% | 4 | 0 | 0 |
| 3 | `Melee` | 近战攻击 | **140** | **27.8%** | 35 | 81 | 24 |
| 4 | `Ranged` | 远程攻击 | 20 | 4.0% | 15 | 2 | 3 |
| 5 | `SelfBuff` | 自我增强 | 41 | 8.1% | 21 | 20 | 0 |
| 6 | `Heal` | 治疗 | 17 | 3.4% | 6 | 9 | 2 |
| 7 | `Lifesteal` | 吸血 | 13 | 2.6% | 6 | 6 | 1 |
| 8 | `AoeDamage` | 范围伤害 | 40 | 7.9% | 19 | 15 | 6 |
| 9 | `AoeBuff` | 范围增益 | 5 | 1.0% | 2 | 3 | 0 |
| 10 | `AoeDebuff` | 范围减益 | 16 | 3.2% | 3 | 8 | 5 |
| 11 | `Control` | 控制 | 53 | 10.5% | 16 | 29 | 8 |
| 12 | `Taunt` | 嘲讽聚怪 | 27 | 5.4% | 10 | 14 | 3 |
| 13 | `Summon` | 召唤 | 22 | 4.4% | 2 | 12 | 8 |
| 14 | `Cleanse` | 净化解控 | 8 | 1.6% | 3 | 3 | 2 |
| 15 | `TerrainBreak` | 地形破坏 | 5 | 1.0% | 5 | 0 | 0 |
| 16 | `Transform` | 真身变身 | 1 | 0.2% | 1 | 0 | 0 |
| 17 | `Other` | 其他 | **0** | **0.0%** | 0 | 0 | 0 |

### 2.2 核心机制关键词聚类（24 组，零遗漏覆盖全部 504 条主动技能）

> 注：因 66 条技能的 `effect_text` 退化为 2 字流派名、且大量技能把机制写在技能名中（如 `W02|旋风斧`、`S04|召唤冰龙`），下表同时给出**仅匹配 `effect_text`** 与 **匹配 `name_base + effect_text`** 两组脚本实测值（复合技能可命中多个机制，全部 504 条中 `未命中任何聚类 = 0`）。

| 编号 | 核心机制类别 | 仅 `effect_text` | `名 + Text` | 覆盖占比 | 代表技能样例 |
|---|---|---:|---:|---:|---|
| M01 | 位移 / 冲锋 / 后跳 / 翻滚 / 特殊移动（飞天/穿墙/攀爬/钻地） | 33 | **37** | 7.3% | `W01|剑影步`、`W02|狂暴冲锋`、`W07|后跳`、`B05|飞天`、`B14|穿墙`、`B16|洞穴` |
| M02 | 单体近战打击（斩/刺/劈/砸/重击/咬/爪/踢） | 67 | **89** | 17.7% | `W01|破甲刺`、`W02|开山斧`、`W04|破军`、`W06|背刺`、`W09|铁山靠` |
| M03 | 扇形 / 锥形 / 横扫 / 吐息 | 8 | **10** | 2.0% | `W01|剑气斩`、`W05|横扫`、`W18|盾牌猛击`、`B05/S04|龙息`、`S07|青焰吐息` |
| M04 | 圆域 / 环身 / 震地 / 地面 AOE / 范围域 | 50 | **81** | 16.1% | `W01|万剑归宗`、`W01|剑阵束缚`、`W02|旋风斧`、`W03|震地锤`、`B08|山崩` |
| M05 | 直线投射 / 远程弹道 / 箭矢 / 投掷 | 22 | **32** | 6.3% | `W07|穿透箭`、`W08|重弩射击`、`W10|火球/冰锥`、`B08/B11|投石`、`B10|骨矛` |
| M06 | 追踪 / 多段 / 连击 / 弹射 / 散射 | 14 | **18** | 3.6% | `W01|万剑归宗`、`W04|龙牙连刺`、`W06|千刃`、`W07|箭雨`、`W08|连弩`、`W10|雷击(雷链)` |
| M07 | 持续引导 / 长按蓄力 / 持续领域 | 17 | **30** | 6.0% | `W01|剑阵束缚`、`W02/W20|斧刃风暴`、`W05|戟刃风暴`、`W10|元素领域`、`B05|烈焰领域` |
| M08 | 格挡 / 弹反 / 反击 / 反伤 | 13 | **15** | 3.0% | `W01|格挡反击`、`W02|铁壁`、`W04|回马枪`、`W18|盾反/反击风暴`、`W12|荆棘反伤` |
| M09 | 治疗 / 自回 / 友方治疗 / 生命链接 / 援护 | 19 | **26** | 5.2% | `W07|治疗箭`、`W10|治疗`、`W12|生命链接`、`W18|援护`、`B08|再生`、`S02|自然治愈` |
| M10 | 吸血 / 生命偷取 | 14 | **14** | 2.8% | `W01|生命之剑`、`W02/W20|嗜血`、`W05/W19|吸血斩`、`B12|吸血`、`B15|吞噬` |
| M11 | 护盾 / 减伤 / 护甲 / 免伤 / 免控 / 霸体 | 65 | **73** | 14.5% | `W01|剑意护体`、`W03|护体锤意`、`W09|金钟罩`、`W18|坚不可摧`、`B05|火盾`、`S02|树皮护盾` |
| M12 | 净化 / 解控 / 驱散 | 7 | **8** | 1.6% | `W11/W12/B14/S01/S02|净化`、`W13/B04|束缚挣脱`、`B04|净化之光` |
| M13 | 自我 Buff（攻速/暴击/增伤/移速/闪避/隐身/狂暴/标记/回资源） | 62 | **76** | 15.1% | `W01|剑心通明`、`W03|回魂重击`、`W06|烟雾`、`W07|鹰眼`、`W13|耐力恢复`、`B13|超声波` |
| M14 | 范围光环 / 团队增益（友方 Buff/回复/采集/负重） | 23 | **31** | 6.2% | `W11|战意光环/鼓舞`、`W18|盾墙领域`、`B04|自然祝福/团队加速`、`B07|团队负重`、`B09|团队采集` |
| M15 | 减速 / 定身 / 缠绕 / 束缚 / 冰冻硬控 | 28 | **32** | 6.3% | `W01|剑阵束缚`、`W02|断筋`、`W07|束缚箭`、`W08|钉地`、`W17|藤蔓缠绕`、`B06|蛇缠` |
| M16 | 眩晕 / 麻痹 / 震慑 / 挑飞 / 恐惧 / 致盲 | 21 | **31** | 6.2% | `W03|雷霆重击/眩晕锤`、`W11|铁头功`、`B05|龙威`、`B10/B13/B14/S03|恐惧`、`S06|麻痹` |
| M17 | 击退 / 牵引 / 聚怪 / 推开 | 20 | **22** | 4.4% | `W03|范围冲击`、`W04|挑飞`、`W05|破阵`、`W13|踢击`、`B03|獠牙挑` |
| M18 | 易伤 / 破甲 / 降甲 / 破盾 / 降攻 / 腐蚀 | 15 | **15** | 3.0% | `W01|破甲刺`、`W03/W21|破盾`、`W04|破军`、`W05|缴械`、`B15/B20|腐蚀` |
| M19 | 嘲讽 / 挑衅 / 仇恨 / 吼叫 | 19 | **28** | 5.6% | `W02/W05/W12/W18|战吼`、`W03/W12/B02/B11|嘲讽`、`W11|坚毅凝视` |
| M20 | 元素 / DOT 持续伤害 | 20 | **43** | 8.5% | 细分见下：冰(23)、火(18)、毒(15)、雷/麻痹(12)、灵魂/亡灵(6)、酸液/腐蚀(4)、**流血/撕裂(0)** |
| M21 | 地形破坏 / 采集 / 农耕 / 建造维修（Valheim 生活系） | 17 | **38** | 7.5% | `W02|开山斧/裂地斩`、`W15|矿脉震击/矿物精华`、`W16|天工造物/修复/拆除返还`、`W17|作物成熟/丰收领域/沃土` |
| M22 | 召唤 / 分裂 / 陷阱 / 实体障碍物 | 19 | **33** | 6.5% | `W10|召唤元素`、`W16|召唤工坊`、`W07/B09/B16/B22|陷阱`、`B10/B28|骨墙`、`B01/B06/S01~S07|召唤*` |
| M23 | 真身 / 变身（主动） | 0 | **1** | 0.2% | 仅 `skills.csv:226` `W13|真身迅捷(短时大加速)`（其余 56 个「真身」位于被动第 7/8/9 槽） |
| M24 | 死亡触发 / 亡语 / 自爆 | 4 | **6** | 1.2% | `B10/B28|亡语(死亡爆炸)`、`B10/B28|骨爆(AOE)`、`B15/B20|死亡分裂(死亡分裂强化)` |

> **关键发现**：在全部 504 条主动魂技中，**「流血 / 撕裂」机制实际为 0 条**；元素伤害高度集中于 Valheim 原生支持的 **冰(23) / 火(18) / 毒(15) / 雷(12) / 灵魂(6)** 五系。

---

## 三、现行 20 个手写定制主动技能 + 18 大类代码解剖

### 3.1 主动技能实际执行路由（发现整段死代码）

依据 `src/SkillSystem.cs:824-950`：
1. `SkillSystem.cs:827`：`TryChannel()` → 仅命中 `SkillProjectiles.IsChannelSkill()`（**仅 2 个技能：`万剑归宗`、`斧刃风暴`**，见 `SkillProjectiles.cs:89-94`）。
2. `SkillSystem.cs:834`：`SkillCustom.TryCast()` → 命中 **18 个手写技能**（`W01` 8 个、`W02` 8 个、`W03` 2 个，见 `SkillCustom.cs:410-625`）。
3. `SkillSystem.cs:836`：`SkillArchetype.Cast()` → 注释写「器武魂主动技能」，**但代码未判断 `soul.SoulCategory == "weapon"`**！且 `data/skill_archetypes.csv` 覆盖了全部 504 条主动且 **0 条归属 `DdArchetype.Other`**，导致剩余 **484 条（器+兽+Boss）全部在 836 行提前 `return true`**。
4. `SkillSystem.cs:838-950`：原本的 `SoulBuffs.Apply`、`W15` 碎岩镐专属 `BreakRocks`、`DamageLine`、`DashStrike`、`DamageChain`、`DdAreaPulse`、`SoulSkillFx.SpawnShapeVfx` **当前对全部 504 条技能 100% 不可达（死代码）**。

### 3.2 20 个手写定制主动技能逐一解剖

| # | 技能 (`wuhunId\|name`) | 源码位置 | 真实执行逻辑（读码核实） | 归类判断 | 发现的缺陷 / 与描述偏差 |
|---:|---|---|---|---|---|
| 1 | `W01\|剑气斩` | `SkillCustom.cs:506-516`<br>`SkillProjectiles.cs:31-86,416-460`<br>`SkillDamageSuppress.cs:11-26` | 设 `SuppressVanillaDamageUntil = now+0.9f`，生成程序化月牙网格飞行物（`speed=20+8*(mul-1)`, `r=1.6+0.4*(mul-1)`），自旋直飞 1.4s，命中首目标后以 `r=2.6m` 造成 `1.3x` 范围伤。 | **通用投射物原语 + 月牙 Mesh 表现预设** | **严重 Bug**：`SkillDamageSuppress.cs:15` 靠 `SkillCustom.ProjectileHitActive` 放行弹道伤害，但全仓库**从未将 `ProjectileHitActive` 设为 `true`**，导致 0.9s 内（约 18m 射程内）剑气命中敌人会被自身拦截为 0 伤害！ |
| 2 | `W01\|万剑归宗` | `SkillProjectiles.cs:89-124,155-370,463-504` | 长按无动作可移动引导（`noAnim=true`），每 0.5s 扣魂力并**克隆玩家手持武器真实 Mesh**（上限 12 把）环绕周身；松手后全部向鼠标 `AimPoint` 附加 ±6° 散射直线齐射（`speed=24`, 命中 `r=2.2m` 造 `1.1x` 伤），带 `#spawn`/`#fire` 两段音效。 | **真正独特状态机（`orbit_weapon_volley`）** | 实测**并非追踪飞剑**（`DdSwordProjectile.cs:484` 纯直线匀速飞行）；`IsChannelSkill` 仅按技能名判断、`SkillSounds.Play` 硬编码 `"W01"`。 |
| 3 | `W01\|破甲刺` | `SkillCustom.cs:516-522` | 播 `spear_poke`(表覆盖 `sword_secondary`) + 前方 1.5m 处 `r=3.5m` 圆形伤害 `1.4x` + `TryStagger`。 | **纯参数化通用原语**（前方圆域+踉跄） | **功能缺失**：`skills.csv:4` 写「刺击降甲」，但代码**未调用 `DdEnemyDebuffs.ApplyVulnerability`**，完全无破甲/易伤效果。 |
| 4 | `W01\|剑影步` | `SkillCustom.cs:417-428` | 不播动作播 `sfx_sword_hit`；挂 `ApplySelfStats(spd)` + `DdBuffs.Apply("move")` + `BuffNextUntil/BuffNextPct=60*mul`。 | **纯参数化通用原语**（自我移速+下次增伤 Buff） | **无位移**（与 `skills.csv:5`「短位移」不符）；且第 422 与 423 行**重复调用 `ApplySelfStats`**（`DdBuffs.Apply("move")` 内部已在 `DdBuffs.cs:115` 调了一次）。 |
| 5 | `W01\|格挡反击` | `SkillCustom.cs:429-437`<br>`SkillCounter.cs:8-37` | 播 `blocking` + `swing_longsword2`；设 `BuffCounterUntil=now+5*mul`, `BuffCounterDmg=2x`；`PatchCounterAttack` 在 `Character.Damage` Postfix 检测 `player.IsBlocking()` 时播二段动作并对攻击者 `r=4m` 造 `2x` 伤+踉跄。 | **反应窗口状态机（可收敛为通用 `reactive_window` 原语）** | 与 `SkillArchetype.Counter`（`BuffParryUntil`/`MonsterYear.cs:438`）形成**双轨重复实现**；且 `SkillCounter.cs` 走 Postfix，并未免伤或强制弹反。 |
| 6 | `W01\|剑意护体` | `SkillCustom.cs:523-532` | 无动作播音效，写旧版字段 `BuffPhysResPct=5*mul`、`BuffElemResPct=5*mul`（持续 `10*mul` 秒）。 | **纯参数化通用原语**（双抗自我 Buff） | 未走 `DdBuffs.Apply("phys_res"/"elem_res")`，仍用第一批临时字段。 |
| 7 | `W01\|剑阵束缚` | `SkillCustom.cs:543-556,628-704` | 在释放点生成固定 `DdSwordField`（`r=10*mul`），每秒扣 `SpiritRegenPerSecond+5` 魂力（耗尽或满 30s 关闭），每 0.5s 对圈内敌人施加**按距离线性衰减的减速**（中心 `60*mul%` → 边缘 `15%`）。 | **持续领域原语（带持续耗魂+距离梯度参数）** | `DdSwordField.ApplySlowTo`（681-698 行）直接造 `SE_Stats`，**未调用 `DdEnemyDebuffs.ApplySlow`（含 `DdAttackSlow`）**，因此只减移速不减攻速，与 `skill_actions.csv:10` 要求不符。 |
| 8 | `W01\|剑心通明` | `SkillCustom.cs:437-451` | 无动作播音效，调用 `DdBuffs.Apply("atk_speed")` + `DdBuffs.Apply("crit")`。 | **纯参数化通用原语**（攻速+暴击自我 Buff） | 唯一完整走新 `DdBuffs` 的自增益示例；第 437 行存在 `}` 与 `if` 粘连排版瑕疵。 |
| 9 | `W01\|生命之剑` | `SkillCustom.cs:533-542` | 不播动作播 `sfx_sword_hit`，写旧字段 `BuffLifestealPct=min(1,0.30*mul)`，持续 `10*mul` 秒。 | **纯参数化通用原语**（吸血 Buff） | 与 `W02\|嗜血` **100% 逐字复制粘贴**；未调用 `PlayAction` 且无斩击伤害。 |
| 10 | `W02\|开山斧` | `SkillCustom.cs:557-564` | 前方 2m `r=4.5m` 钝击 `2.2x` + `DamageTerrain(r=6m, 5000)`。 | **纯参数化通用原语**（前方圆域+地形破坏） | `DamageTerrain`（157-218 行）每次施法做 **4 次全场景 `FindObjectsByType` 扫描**，大地图存在掉帧隐患。 |
| 11 | `W02\|旋风斧` | `SkillCustom.cs:565-571` | 自身中心 `r=5.8m` 伤害 `1.2x`，传 `element="slash"`。 | **纯参数化通用原语**（自身圆域） | **Bug**：`ApplyDamageType`（81-91 行）未处理 `"slash"`，静默退化为无类型 `m_damage`。 |
| 12 | `W02\|裂地斩` | `SkillCustom.cs:452-461` | 前方 2.5m `r=5m` 钝击 `1.8x`+踉跄 + `DamageTerrain(r=6m, 5000)` + 爆炸/冲击波 VFX。 | **纯参数化通用原语**（与开山斧/震地锤同模板） | 与 `开山斧`/`震地锤` 仅半径、倍率、踉跄与 VFX 参数不同。 |
| 13 | `W02\|狂暴冲锋` | `SkillCustom.cs:462-485` | 向鼠标方向瞬移 `10m`（若 `aim` 6m 内有敌则 `12m`），落地后对 `r=4m` 造成 `1.5x` 钝击+踉跄 + `DamageTerrain(r=4m, 5000)`。 | **位移原语（`dash_or_leap` + 终点圆域+破地形）** | **实装偏差**：直接 `player.transform.position = dest` 瞬移，**无路径树/石碰撞停下逻辑**，且加距为 +2m（非 Excel 的 +5m）。 |
| 14 | `W02\|断筋` | `SkillCustom.cs:572-593` | 自身 `r=4.5m` 斩击 `1.0x` + 私造 `ApplySlow(c, 95%, 5s)` 近似定身。 | **纯参数化通用原语**（自身圆域+强减速） | 绕开 `DdEnemyDebuffs.ApplySlow` 另写一遍遍历，未减攻速。 |
| 15 | `W02\|战吼` | `SkillCustom.cs:594-603` | 自身 `r=10m` 钝击 `1.5x`+必踉跄 + 爆炸/波纹 VFX + 硬编码 `SetCooldown(..., 8f)`。 | **纯参数化通用原语**（大圆域+踉跄+VFX） | 硬编码覆盖 `skills.csv` 的 15s CD；且完全无 `skills.csv:25` 写的「挑衅/减伤」。 |
| 16 | `W02\|嗜血` | `SkillCustom.cs:604-613` | 同 #9 `W01\|生命之剑` 完全一致。 | **纯参数化通用原语**（吸血 Buff） | 代码完全重复，未走 `DdBuffs`。 |
| 17 | `W02\|铁壁` | `SkillCustom.cs:614-624` | 播 `block:0.8` + 音效，**同时**写旧字段 `BuffBlockUntil/BuffBlockValue=500*mul` 与 `DdBuffs.Apply("block")`。 | **纯参数化通用原语**（格挡值 Buff） | **双账本重复**：`DdBuffs.Describe`（190-213 行）同时渲染 `CustomBuffs` 与 `AppendLegacy(Block)`，HUD 会显示两条「格挡值」。 |
| 18 | `W02\|斧刃风暴` | `SkillProjectiles.cs:89-124,200-281,373-413`<br>`SkillChannelRoot.cs:7-44` | 长按**锁移动引导**（`rooting=true` 拦截 `Player.TakeInput` 与 `Character.SetMoveDir`），最长 15s，每 0.5s 扣 `max(3, spirit*0.15)` 魂力并释放 `r=5.5m` 脉冲，**按目标数反比缩放倍率**（`Lerp(2.2, 1.0, (count-1)/4)`）。 | **引导原语（`channel_hold` 含锁移动+反比缩放参数）** | 可直接泛化给 `W05\|戟刃风暴`、`W20\|斧刃风暴`、`W19\|剑刃风暴` 等同类持续旋风技能。 |
| 19 | `W03\|震地锤` | `SkillCustom.cs:486-495` | 前方 2m `r=6m` 钝击 `2.0x`+踉跄 + `DamageTerrain(r=7m, 5000)` + 爆炸/波纹 VFX。 | **纯参数化通用原语**（与裂地斩/开山斧同模板） | 仅半径/倍率参数不同于 `裂地斩`。 |
| 20 | `W03\|雷霆重击` | `SkillCustom.cs:496-506` | 前方 2m `r=4.5m` `PowerStrike(1.6x blunt, pushForce=40, staggerMul=4)` + `DdTempoScale(0.55f, 1.2s)` 放慢动作。 | **纯参数化通用原语**（高击退圆域+动作变速） | 名字/描述为「雷钝击眩晕」，但实际为**纯钝击 0 雷伤**；且 `DdTempoScale` 修改 `anim.speed` 会被 `DdBuffs.Tick`（`DdBuffs.cs:142`）每帧覆写冲突。 |

**小结**：20 个手写技能中，**15 个**（#3,#4,#6,#8,#9,#10,#11,#12,#14,#15,#16,#17,#19,#20 及 #1 除月牙网格外）纯属参数不同的通用原语组合；**4 个**（#5 格挡反击窗口、#7 持续耗魂梯度领域、#13 冲锋破地形、#18 锁移动反比缩放引导）应抽象为可复用的核心 Delivery 原语；**仅 1 个**（#2 `W01|万剑归宗` 武器 Mesh 克隆环绕齐射）需要独立专属演出扩展钩子。

### 3.3 `SkillArchetype.cs`（18 大类）与 `SkillCategoryFx.cs` 缺陷盘点

对全部 18 个 `DdArchetype` 逐一核验（附 `SkillArchetype.cs` 行号与 504 条实测数据）：

| 大类 (条数) | 现行实现 (`SkillArchetype.cs` / `SkillCategoryFx.cs`) | 缺陷类型与实测误判证据 |
|---|---|---|
| `[1] Guard` (56) | 行 202-206：只设 `BuffParryUntil = now+10s`（下一次格挡必弹反），**零护盾/零减伤/零护甲**。 | **严重误判**：脚本实测 **49/56（87.5%）** 不含「格挡/铁壁/架势/弹反」，因 `Classify` 匹配单字「盾/坚毅」把 `W18\|盾牌猛击(锥形钝击击退)`、`W18\|盾墙领域(10m队友护甲全抗)`、`W18\|盾冲`、`W11\|坚毅凝视(嘲讽)`、`W08\|护盾弩`、`B05\|火盾` 等全强转成「下次格挡弹反」。 |
| `[3] Melee` (140) | 行 214-224：取前方 5.5m 最近 1 敌，`r=0.8m` 造 `1x` 伤 + 关键词状态。 | **粗糙垃圾桶**：因 `effectId=="damage"` 默认归 `Melee`，吞入大量非近战技能——远程投石/投冰(`B08/B11/B17/S08`)、龙息/吐息/毒液喷(`B05/S04/S07/B15`)、冰域(`B17/S04/S08`)、隐身烟雾(`W06/B09/B13`)、骨墙(`B10/B28`)、召唤蚊群(`B12/B21`)、拆除返还/矮人工程(`W16/B09`)、团队加速/负重/采集(`B04/B07/B09/B13`)、生命链接/荆棘反伤(`W12/W17/S02`)。 |
| `[4] Ranged` (20) | 行 226-234：射出 `0.16m` 单球光弹 `DdCategoryBolt`（`SkillCategoryFx.cs:66-107`）。 | **单字误判 + 空跑 Bug**：`Classify:138` 匹配单字 `"雷"`，导致 `W21\|雷霆巨击`（双手锤）、`S01\|雷角冲撞`、`S01\|雷霆践踏`、`S01\|雷域` 全部射远程光球；且行 231 调用 `ApplyStatusByKeywords(player, null, all)` **传参 `target=null` 直接空返回**，`W10\|冰锥` 不减速、`W08\|破甲弩` 不破甲；连弩/箭雨/穿透箭/雷链也全都退化为单发爆炸球。 |
| `[5] SelfBuff` (41) | 行 236-240 & 497-507：`ApplyBuffByKeywords` 仅识别 5 组关键词，未命中一律兜底给 `dmg(+20%)`。 | **重度兜底**：实测 **26/41（63.4%）** 落入 `FALLBACK: dmg`，导致天工锤 `天工造物/修复/免费建造/建造加速`、丰饶耙 `作物成熟/种子/沃土/采集加速`、`B07\|负重`、`B13\|超声波(感知)` 全部变成「伤害 +20%」；且忽略团队目标（`W13\|团队加速`、`B01\|嚎叫` 仅加自己）。 |
| `[6] Heal` (17) | 行 242-265：`if (hot)` 检查 `"持续/每秒/回复生命/回血"` **优先于** `else if ("队友/友方/周围/全体")`。 | **分支顺序 Bug**：`skills.csv:117` `W07\|治疗箭(命中友方回血)` 因含「回血」误入 `HOT(自回10s)` 而不给友方回血；17 条中仅 `W18\|援护` 1 条走友方分支；`护主/守巢` 退化为纯自回 25%。 |
| `[9] AoeBuff` (5) | 行 288-294：固定只给**施法者自己**加 `armor + elem_res`。 | **伪范围 + 忽略描述**：不遍历 `Player.GetAllPlayers()` 队友，且把 `W11\|战意光环(团队增伤)`、`W11\|鼓舞(团队魂力)`、`B04\|自然祝福(团队回复)`、`B06\|深海祝福(游泳回魂)` 全部变成自己加护甲抗性。 |
| `[10] AoeDebuff` (16) | 行 296-302：`DdCategoryField` 固定对 8m 敌人挂 `50% 减速 + 15% 易伤`（无伤害）。 | **正反混淆**：`Classify:133` 匹配 `"领域"`，将 **4 条友方增益/生产领域**错归减益圈：`W17\|丰收领域`、`B11/B27\|大地领域(团队护甲)`、`S02\|森林领域(团队回复)`；且 `火域/毒雾/蜂群领域` 全无 DOT 伤害。 |
| `[12] Taunt` (27) | 行 314-333：仅 `W11/W12/W13` 护甲武魂 10m 群体踉跄；其余 24 条选 10m 内 1 怪踉跄+减速。 | **无真实仇恨机制**：未操作 `MonsterAI` 仇恨/目标；且把 `B08/S01/B24\|战吼(团队增伤)`、`B02\|咆哮(团队减伤)` 错变单体减速。 |
| `[13] Summon` (22) | 行 335-343：生成 6 秒静态虚影 `CreateBeastSilhouette` 后销毁。 | **100% 空壳**：无任何 AI、攻击、碰撞、死亡分裂或临时工作台（`W16\|召唤工坊`）功能。 |
| `[14] Cleanse` (8) | 行 345-363：仅移除自定义 `SE_DdSlow`（护甲武魂额外清 `SE_DdSwordField`）。 | **不完整**：完全不清 Valheim 原版 `Poison/Burning/Frost/Wet/Smoked` 等 Debuff；非护甲武魂连 `SE_DdSwordField` 也漏清。 |
| `[15] TerrainBreak` (5) | 行 365-370：固定 `DamageTerrain(r=9m, 5000)`，不对敌人造伤。 | **关键词误判**：因 `Classify:135` 匹配单字 `"矿"`，`W15\|矿脉感知(30m高亮)`、`W15\|矿物精华(额外矿物)` 变成炸树炸矿；`W15\|碎岩击(钝击破甲)` 对敌人 0 伤害。 |
| `[16] Transform` (1) | 行 409-413：`DmgBuffPct = 0.3f` 持续 15s。 | **名不副实**：唯一命中者 `W13\|真身迅捷(短时大加速)` 未加移速且无变身，只加 30% 伤害。 |
| `[0] Mobility` (36) | 行 372-408：`DdMobilityDash` 沿鼠标前冲 5~8m + 移速 Buff，**无冲锋伤害/碰撞/后跳方向**。 | `W05\|突进(位移斩)`、`B03\|冲锋(冲锋伤害)`、`B04\|鹿角冲撞` 全无伤害；`B05/S04/S07\|飞天`、`B14\|穿墙`、`B16\|攀爬/洞穴` 退化为地面直线滑行；且 `SkillCategoryFx.cs:174` **`DdMobilityDash` 错写在 `namespace DouluoDalu` 之外**，并在 `Update()` 中**每帧反射 `Character.m_body`**（行 206-218）。 |
| `[17] Other` (0) | 行 176：返回 `false`。 | **0 条命中**，导致 `SkillSystem.cs:838-950` 整段旧管线成死代码。另 `SkillArchetype.cs:136` 为行 132 的重复死规则。 |

---

## 四、504 条被动魂技与 `PassiveNative.cs` 命中率实测

### 4.1 规则命中率与目标属性槽分布（100% 复刻 `src/PassiveNative.cs` 实测）

`src/PassiveNative.cs` 包含 **100 条**命名覆盖规则（`s_Rules`，行 50-166）与 **25 个** `BaseOf(effect_id)` 基础条目（行 194-252，另加 `default`），底层写入 `DouluoDalu.cs:929-975` 的 **13 个常驻属性槽**。对全量 504 条被动逐条运行精确结果如下：

- **规则命中来源**：
  - 命中 `s_Rules` 命名覆盖规则：**280 / 504（55.6%）**；全部 100 条命名规则 **0 条死规则**（均至少命中 1 条）。
  - 落入 `BaseOf(effect_id)` 兜底：**224 / 504（44.4%）**（其中 `BaseOf("misc") = 0`，`BaseOf(default) = 0`）。
  - 按 `effect_id` 细拆兜底情况：`resistance` 48/69、`true_body` 46/56、`mastery` 42/42、`health` 21/31、`stagger` 16/19、`speed` 14/19、`armor` 12/14、`attack_speed` 10/13、`armor_pen` 6/6、`crit` 4/4、`damage` 3/14、`lifesteal` 2/2 走 `BaseOf`；`misc`(135/135)、`spirit`(56/56)、`defense`(16/16)、`gather`(8/8) 全部命中 `s_Rules`。
- **13 个目标属性槽实际命中分布**（单条被动可命中 1~3 个槽位）：

| 目标槽位 (`Target`) | 命中被动条数 | 占 504 比例 | 总词条数 | 备注 |
|---|---:|---:|---:|---|
| `dmg` | **260** | **51.6%** | 264 | 含 4 条 `crit` 写入两条 `dmg`；吞纳攻速/暴击/穿甲/移速/削韧/契合/真身 |
| `hp` | **185** | **36.7%** | 185 | 吞纳闪避/移速/游速/耐力/负重/格挡/反伤/攀爬/穿墙/滑翔 |
| `spirit` | **149** | **29.6%** | 149 | 实际是 `SpiritMax` **上限点数**，吞纳 50 条魂力回复、全部采集/感知/建造/耐力/负重 |
| `res_all` | 84 | 16.7% | 84 | `MonsterYear.cs:509` 生效 |
| `res_blunt` | 30 | 6.0% | 30 | 护甲成长(12)+钝击爪/专精等 |
| `res_pierce` | 27 | 5.4% | 27 | 护甲成长(12)+刺击抗性/爪专精等 |
| `res_slash` | 24 | 4.8% | 24 | 护甲成长(12)+斩击抗性/爪专精/龙鳞等 |
| `res_poison` | 19 | 3.8% | 19 | 毒抗/毒伤/毒素爪/虫群/腐化等 |
| `lifesteal` | 18 | 3.6% | 18 | 除 2 条真吸血外，16 条来自生命回复/脱战回血/狂怒攻速/剑意回魂的错配 |
| `res_fire` | 11 | 2.2% | 11 | 火抗/火爪/熔岩/龙息/青焰/元素抗性 |
| `res_frost` | 9 | 1.8% | 9 | 冰抗/冰爪/元素抗性 |
| `res_lightning` | 3 | 0.6% | 3 | 雷抗/雷亲/元素抗性 |
| `res_chop` | 1 | 0.2% | 1 | 仅 `W02\|砍伐专精` 误入砍伐防御抗性 |

- **UI 欺骗性替代（`LabelKey != Target`）**：高达 **142 / 504（28.2%）** 的被动在角色面板上显示一个属性名、底层实际修改另一个槽位：`stat_true_body => dmg`（46）、`stat_mastery => dmg`（42）、`stat_dodge => hp`（32）、`stat_move => dmg`（15）、`stat_armor_pen => dmg`（11）、`stat_atk_speed => dmg`（10）、`stat_crit => dmg`（5）。

### 4.2 语义保真度实测与 15 个典型错配案例

对全量 504 条被动（178 种唯一 `(effect_id, name_base)` 组合；注意 481/504 条的 `effect_text == name_base`）逐条核对中文含义与实际修改槽位：

| 语义保真分级 | 精确条数 | 占比 | 判定标准 |
|---|---:|---:|---|
| **A. 语义准确匹配 (`Exact`)** | **103** | **20.4%** | 目标槽位直接对应描述（如 `生命成长→hp`、`全抗成长→res_all`、`火/冰/雷/毒/斩/刺/钝抗→res_*`、`剑术/双手精通→dmg`、`吸血→lifesteal`、`魂力上限→spirit`） |
| **B. 近似/局部折算 (`Partial`)** | **217** | **43.1%** | 同向弱近似或特化退化为泛化（如攻速/暴击/穿甲→`dmg`、护甲→三系物抗、各系爪专精/元素伤害→`dmg+res`、契合专精→`dmg+spirit`、56 条真身→双常驻属性） |
| **C. 严重南辕北辙 (`Mismatch`)** | **184** | **36.5%** | 实际生效属性与中文描述完全无关甚至背道而驰 |

**15 个典型南辕北辙错配案例（附精确行号与源码规则）**：

| # | `skills.csv` 行号 | 武魂 / 被动名 | CSV 描述 (`effect_text`) | `PassiveNative.cs` 命中规则 | 实际生效槽位 | 错配本质 |
|---:|---:|---|---|---|---|---|
| 1 | `:36` (等50处) | `W02(斧) \| 魂力回复` | 魂力回复 | Rule#35 (`spirit:魂力回复`, 行87) | `spirit +11` | 把**回蓝速度(regen)**做成**最大魂力上限**，完全不加回复速率 |
| 2 | `:15` | `W01(剑) \| 剑意回魂` | 命中回魂力 | Rule#34 (`spirit:剑意回魂`, 行86) | `spirit +9.5, lifesteal +0.7%` | 把**命中回魂**做成**魂力上限 + 攻击吸血** |
| 3 | `:69` (等14处) | `W04(长枪) \| 移速成长` | 移速成长 | `BaseOf("speed")` (行225) | `dmg +1.6%, hp +1.9%` | 界面标移速/闪避，实际加**伤害+血量**，一点移速不加 |
| 4 | `:68` (等17处) | `W04(长枪) \| 闪避成长` | 闪避成长 | Rule#52 (`misc:闪避`, 行107) | `hp +3.0%` | 界面标闪避，实际只加**最大生命** |
| 5 | `:462` (等3处) | `B06(深海蛇) \| 游泳+10%→+40%` | 游泳+10%→+40% | Rule#62 (`misc:游泳`, 行117) | `hp +2.3%` | 游泳速度变成**最大生命** |
| 6 | `:160` (等9处) | `W09(拳) \| 生命回复成长` | 生命回复成长 | Rule#20 (`health:生命回复`, 行71) | `hp +2.5%, lifesteal +0.8%` | 自然回血变成**战斗吸血** |
| 7 | `:408` (等4处) | `B03(獠牙野猪) \| 脱战回血0→1%/s` | 脱战回血0→1%/s | Rule#66 (`misc:脱战回血`, 行121) | `hp +1.5%, lifesteal +0.8%` | **最讽刺错配**：「脱战回血」给了攻击吸血，脱战期间 0 回复 |
| 8 | `:249` (等7处) | `W15(碎岩镐) \| 耐力节省` | 耐力节省 | Rule#60 (`misc:耐力`, 行115) | `hp +1.5%, spirit +2.7` | 毫不影响 Valheim 耐力消耗，改为加血和魂力上限 |
| 9 | `:479` (等2处) | `B07(铁背牦牛) \| 负重+15%→+50%` | 负重+15%→+50% | Rule#61 (`misc:负重`, 行116) | `hp +1.8%, spirit +2.0` | 不加 `m_maxCarryWeight`，改为加血和魂力上限 |
| 10 | `:245` / `:591` | `W15 \| 寻矿` / `B13 \| 夜视` | 30m矿石高亮 / 夜视 | Rule#68/67 (`misc:寻矿/夜视`, 行123-124) | `spirit +4.0` | 感知视觉能力全部退化为 +4 点魂力上限 |
| 11 | `:263` | `W16(天工锤) \| 巧手` | 建造-20%材料 | Rule#70 (`misc:巧手`, 行126) | `spirit +4.0` | 省材/拆除返还/双倍产出/采集效率(18条)全变魂力上限 |
| 12 | `:606` | `B14(怨灵) \| 短暂穿墙` | 短暂穿墙 | Rule#65 (`misc:穿墙`, 行120) | `hp +1.0%, dmg +1.0%` | 穿墙/滑翔/攀爬(3条)全变微弱血攻 |
| 13 | `:32` (等2处) | `W02(斧) \| 狂怒攻速` | 半血攻速 | Rule#26 (`attack_speed:狂怒`, 行78) | `dmg +2.4%, lifesteal +0.9%` | 低血量条件攻速变成**常驻伤害+吸血** |
| 14 | `:624` (等2处) | `B15(剧毒史莱姆) \| 死亡分裂` | 死亡分裂 | Rule#100 (`misc:死亡分裂`, 行165) | `dmg +1.4%, hp +1.1%` | 死亡事件召唤变成常驻血攻 |
| 15 | `:304` / `:213` / `:30` | `W18 \| 团队护甲光环` / `W12 \| 反伤成长` / `W02 \| 砍伐专精` | 团队护甲 / 反伤 / 砍伐效率穿透 | Rule#13 / #18 / #11 (行63,68,60) | `hp+res_all` / `dmg+hp` / `dmg+res_chop` | 团队光环队友无收益；反伤不反伤；砍伐效率被做成**砍伐防御抗性 `res_chop`** |

### 4.3 504 条被动真正需要表达的结构化分类

| 结构类别 | 条数 | 占比 | 子类细分与结构化表达需求 |
|---|---:|---:|---|
| **1. 常驻数值属性** | **335** | **66.5%** | ① 已有 13 槽直接覆盖：**136 条**（生命/通用伤害/护甲/全抗/单系抗性/吸血/魂力上限）；<br>② 缺失数值槽：**199 条**，需补齐 **14 个常驻属性槽**：`spirit_regen`（50+4 魂力回复/省耗）、`mastery_mult`（42）、`dodge_pct`（17）、`move_speed_pct`（17）、`stagger_or_knockback_pct`（16）、`attack_speed_pct`（11）、`hp_regen`（9）、`block_value_or_dr`（8）、`stamina_cost_or_max`（7）、`armor_pen_pct`（6）、`crit_chance_pct`（4）、`swim_speed_pct`（3）、`carry_weight_pct`（2）、`cc_duration_pct / cdr_pct`（3）。 |
| **2. 技能/流派特化修饰** | **70** | **13.9%** | `modifier_scope` 修饰器（如 `tag=blunt/slash/pierce/poison/frost/fire/lightning/ranged/aoe/summon` 或指定 `skill_name` 伤害/范围/减速倍率提升，如钝击爪专精、毒伤成长、龙息强化、范围强化）。 |
| **3. 真身形态联动** | **56** | **11.1%** | 每武魂各 1 条（多位于被动第 7/8/9 槽）：需区分「常驻基础真身加成」与「开启武魂真身/兽附体期间触发的域效果」（如 `W01\|真身剑域` 真身附范围剑伤）。 |
| **4. 条件触发 / 反应型被动** | **22** | **4.4%** | 只需 **7 种事件触发器 (`trigger`)**：① 攻击条件增伤（7：背击/冲锋/对亡灵/群猎）；② 脱战回血（4：`out_of_combat`）；③ 受击/格挡反应（3：反伤/反击强化）；④ 死亡事件（2：死亡分裂）；⑤ 范围友方常驻光环（2：`aura_allies`）；⑥ 低血量阈值（2：`hp_below:0.5` 狂怒攻速）；⑦ 命中事件（2：`on_hit` 剑意回魂/攻击减速）。 |
| **5. 世界交互 / 生活能力被动** | **21** | **4.2%** | ① 采集/砍伐/挖矿/农耕/建造产出与省材（14：`gather_yield` / `build_cost_mul` / `refund_rate`）；② 感知视觉辅助（4：寻矿高亮/夜视）；③ 特殊地形移动（3：滑翔/穿墙/攀爬）。 |

---

## 五、最小可组合原语集合（候选草案）与统一数据表 Schema 建议

### 5.1 覆盖 504 主动 + 504 被动的最小原语积木（6 维正交体系）

设计原则：**把「选谁（Targeting）」「怎么送达（Delivery）」「造成什么效果（Payload）」「挂什么状态（Buff/Debuff）」「长什么样（Presentation）」彻底解耦**，终结「按技能名猜 18 大类」和「每个技能复制粘贴一份 `if (wid == ...)`」。

#### 维度 1：Targeting（选目标，8 个原语）
1. `self`（自身）
2. `allies_radius`（自身/落点半径内友方玩家，含自身可选）
3. `enemy_front_single`（前方锥内最近/准星锁定单体）
4. `enemy_cone`（前方扇形/锥形：`radius`, `angle_deg`）
5. `enemy_circle_self`（以施法者为圆心的圆域：`radius`）
6. `enemy_circle_point`（前方偏移或鼠标 `AimPoint` 圆域：`offset/range`, `radius`）
7. `enemy_line`（直线矩形穿透：`length`, `width`）
8. `world_terrain`（半径内树/矿/石/可破坏物，**必须改用 `Physics.OverlapSphere` 替代 4 次全场景 `FindObjectsByType`**）

#### 维度 2：Delivery（投送与执行形态，8 个原语）
1. `instant`（瞬发单次结算）
2. `multi_hit`（定时多段：`hits`, `interval`；覆盖连刺/千刃/连击/连弩）
3. `projectile`（弹道投射物：`speed`, `radius`, `pierce_count`, `splash_radius`, `count`, `spread_deg`, `mesh_preset`；统一覆盖月牙剑气/箭矢/火球/冰锥/投石/治疗箭）
4. `chain_jump`（连锁弹射：`max_jumps`, `jump_radius`, `falloff`；覆盖雷击/雷链）
5. `dash_move`（插值位移：`distance`, `dir_mode=aim|forward|back|to_target`, `stop_on_obstacle`, `hit_along_path`, `hit_on_arrive`；统一覆盖冲锋/后跳/翻滚/影袭/突进斩）
6. `persistent_zone`（持续领域：`duration`, `tick_interval`, `follow_caster`, `drain_spirit_per_sec`, `dist_gradient`；统一覆盖剑阵束缚/元素领域/毒雾/火海/冰域/盾墙领域/森林领域）
7. `channel_hold`（长按引导：`max_duration`, `tick_interval`, `drain_per_tick`, `root_movement`, `fewer_targets_scale`；统一覆盖斧刃风暴/戟刃风暴/剑刃风暴）
8. `reactive_window`（状态窗口：`window_sec`, `trigger=on_block|on_parry|on_hit_taken`, `consume_on_trigger`, `force_parry`, `negate_damage`；彻底合并 `SkillCounter.cs` 与 `SkillArchetype.DoParry` 双轨实现）

#### 维度 3：Payload（效果负载，9 个原语，支持单技能组合 1~3 个 Payload）
1. `damage`（`scale`, `damage_type=blunt|slash|pierce|fire|frost|lightning|poison|spirit|weapon`, `push_force`, `stagger_mul`, `force_stagger`, `bonus_vs_tag`）
2. `dot`（`dot_type=poison|burning|frost|lightning|acid`, `dps_scale`, `duration`）
3. `heal_resource`（`kind=hp_flat|hp_pct|hot_pct|spirit_flat|stamina_flat`, `value`, `duration`）
4. `apply_buff`（引用统一状态引擎的 `stat_id`, `value`, `duration`, `spirit_scale`, `consume_on_next_attack`）
5. `apply_debuff`（`kind=slow|root|stun|fear|vuln|weaken|taunt|mark`, `value`, `duration`；其中 `slow` 统一走 `SE_Stats + DdAttackSlow`，`taunt` 真正写 `MonsterAI.SetAlerted` + 牵引仇恨）
6. `cleanse`（`scope=self|allies`, `clear_custom`, `clear_vanilla_debuffs`）
7. `break_terrain`（`radius`, `chop_pickaxe_dmg`, `tool_tier`）
8. `spawn_entity`（通用实体生成：`kind=minion_ai|ground_trap`, `prefab_or_profile`, `count`, `ttl`）
9. `set_cooldown_or_flag`（条件减 CD / 隐身减仇恨 / 标记消耗）

#### 维度 4：Unified Buff / Debuff & Passive Stat Engine（统一状态与被动引擎）
- 废除第一批 `SoulState.Buff*Until` 与旧 `SoulBuffs.cs`，统一收编进新版 `DdStatEngine`（同时承载**主动限时 Buff** 与 **504 条被动常驻/条件修饰**）：
  - 在现有 13 槽基础上补齐 14 个常驻数值槽（见 4.3 节）+ 7 个轻量事件钩子（`on_hit`、`on_hit_taken`、`on_block`、`on_attack_check`、`hp_threshold`、`out_of_combat`、`ally_aura`）。
  - 彻底修复「`LabelKey != Target` 假标签」问题，使 504 条被动中 **95%+** 能真实兑现描述效果（仅留 21 条生活/感知/特殊地形移动走 `world_utility` 钩子）。

#### 维度 5：Presentation（表现层解耦）
- 独立配置：`anim_spec`（`trigger1`, `trigger2`, `delay`, `hold/seg`, `tempo_scale`, `suppress_vanilla_dmg`, `explicit_none`）+ `sfx_spec`（`cast/spawn/hit/end`，支持 `prefab/file/random/none`）+ `vfx_spec`（`cast_vfx`, `proj_mesh`, `impact_vfx`, `zone_ring`, `color`）。
- 顺带彻底修复 `W01|剑气斩` 弹道自拦截 Bug：由 `SkillExecutionContext` 在造成原语伤害时统一置 `ProjectileHitActive = true`（`try/finally` 包裹），再也不靠每个技能手工维护全局布尔量。

#### 维度 6：Special Hooks（招牌/特异扩展钩子，仅 6 个）

### 5.2 实测覆盖率验证（脚本对全量 504 主动逐条验算）

| 覆盖层级 | 精确技能数 | 占 504 主动占比 | 说明与包含技能 |
|---|---:|---:|---|
| **纯通用核心原语（不含召唤/陷阱/扩展钩子）** | **441** | **87.5%** | 完整覆盖全部近战/远程/扇形/圆域/穿透/连击/引导旋风/持续领域/格挡弹反/治疗/吸血/护盾/净化/增益/减益/嘲讽/地形破坏（含 20 个手写定制中的 19 个！） |
| **+ 通用实体原语（`spawn_entity`：召唤物 AI 21 条 + 陷阱 4 条）** | **+25（累计 466）** | **92.5%** | `W10\|召唤元素`、`B01\|狼群召唤`、`S01~S07\|召唤*`、`W07/B09/B16/B22\|陷阱` 等 |
| **剩余需 `special_handler` 扩展钩子（共 6 个钩子）** | **38** | **7.5%** | ① `valheim_world_hook`（16 条：天工锤修/免材/拆返/工坊、丰饶耙催熟/种子/沃土、碎岩镐矿脉高亮/矿物精华、夜蝠/鹫超声波）<br>② `ally_damage_share`（9 条：生命链接×5 + 援护/护主/守巢×4）<br>③ `special_traversal`（6 条：飞天×3、穿墙×1、攀爬×1、钻地×1）<br>④ `on_death_trigger`（4 条：亡语×2、死亡分裂×2）<br>⑤ `spawn_obstacle`（2 条：骨墙×2）<br>⑥ `orbit_weapon_volley`（1 条：`W01\|万剑归宗` 克隆手持武器环绕齐射，后续亦可复用于 `W19\|剑域` 等招牌技） |

> **结论**：用 **~25 个基础原语**（8 Targeting + 8 Delivery + 9 Payload）即可数据驱动覆盖 **92.5%（466/504）** 主动魂技；加上仅 **6 个** `special_handler` 即可达到 **100%（504/504）** 覆盖，且对 11 对克隆兽武魂（`B18~B28`）可通过 `template_ref` 引用零冗余维护。

### 5.3 统一数据表 Schema 建议（保持 `netstandard2.1` 零外部依赖与联机兼容）

建议**保留 `data/wuhun.csv` 作为武魂目录**，保留现有 `docs/技能定制表.xlsx` → `dev/sync_skill_actions.ps1` 的作者工作流，将原本割裂且错位的 4 张技能表演进为 **3 张职责正交、主键一致、`|` 分隔（UTF-8 无 BOM + 统一 LF）** 的数据表：

#### 1. `data/active_skill_defs.csv`（主动魂技原语组合表，504 行）
- **复合唯一主键**：`wuhun_id|name_base`（或显式引入 `skill_id`，如 `W01_A01`、`B15_A09` / `B15_P02`，**根除 `B15/B16/B20` 主被动碰撞**）
- **核心列**：
  - 基础元数据：`skill_id | wuhun_id | slot | school | name_base | display_desc | template_ref`
  - 资源冷却：`cd | spirit_cost | spirit_drain_per_sec | year_scale_enabled | spirit_scale_enabled`
  - 原语组合：`targeting | target_params | delivery | delivery_params | payloads | special_handler`
    - 例（`W02|裂地斩`）：`enemy_circle_point | offset=2.5,r=5 | instant | | damage:blunt:1.8:stagger=1;break_terrain:r=6,dmg=5000 |`
    - 例（`W02|斧刃风暴`）：`enemy_circle_self | r=5.5 | channel_hold | max=15,tick=0.5,root=1,fewer_scale=2.2 | damage:weapon:0.55 |`
    - 例（`W01|万剑归宗`）：`enemy_circle_point | r=2.2 | channel_hold | max=20,tick=0.5,root=0,max_count=12 | damage:weapon:1.1 | orbit_weapon_volley`
    - 例（`W01|破甲刺`）：`enemy_circle_point | offset=1.5,r=3.5 | instant | | damage:pierce:1.4:stagger=1;debuff:vuln:20:6 |`（补回缺失的降甲易伤）
    - 例（`W07|治疗箭`）：`allies_radius | r=2.5 | projectile | speed=28,hit_ally=1 | heal:hp_pct:22 |`

#### 2. `data/passive_skill_defs.csv`（被动魂技结构化表，504 行）
- **复合唯一主键**：`skill_id`（如 `W01_P01` ~ `B28_P09`）
- **核心列**：
  - `skill_id | wuhun_id | slot | name_base | display_desc | mode | trigger | condition | scope_tag | effects | grow_lv1 | grow_lv99 | special_handler`
  - `mode` 取值：`permanent`（335+70 条）/ `conditional`（22 条）/ `true_body`（56 条）/ `world_utility`（21 条）。
  - 例（`W02|狂怒攻速`）：`W02_P04 | W02 | 4 | 狂怒攻速 | 半血攻速 | conditional | always | hp_below:0.5 | | attack_speed_pct:15 | | |`
  - 例（`B03|脱战回血0→1%/s`）：`B03_P05 | B03 | 5 | 脱战回血0→1%/s | 脱战回血0→1%/s | conditional | tick_1s | out_of_combat | | hp_regen_pct:1.0 | 0 | 1 |`
  - 例（`W02|魂力回复`）：`W02_P09 | W02 | 9 | 魂力回复 | 魂力回复 | permanent | | | | spirit_regen_pct:12 | | |`

#### 3. `data/skill_presentation.csv`（动作 + 音效 + 特效表现表，由 Excel 同步 + 热重载）
- 合并现有 `skill_actions.csv` 与 `skill_sounds.csv`，统一主键为 `skill_id`（向后兼容 `wuhunId|skillName` 查表），包含：`skill_id | anim_spec | tempo_scale | suppress_vanilla_dmg | sfx_cast | sfx_spawn | sfx_hit | vfx_cast | vfx_proj | vfx_impact | vfx_zone`。
- 运行时启动校验器（`SelfVerify` 集成）：启动或执行 `reload` 时自动检测孤儿键（杜绝 `W01|嗜血`/`W01|铁壁` 静默失效）、空 `school`、非法原语名与 `cd<=0`，并直接打印告警。

---

## 六、前置数据修复与迁移优先级清单（供后续架构/实施阶段拍板）

1. **P0（立即可修的数据与运行时 Bug）**：
   - 修复 `SkillProjectiles.cs` 中 `DdCrescentProjectile.HitSnapshot` 未置 `SkillCustom.ProjectileHitActive = true` 导致的 `W01|剑气斩` 近距伤害被吞 Bug；
   - 修复 `data/skill_sounds.csv` 行 15/17 孤儿键（`W01|嗜血`、`W01|铁壁`）并补齐 `W02|铁壁`，统一换行符；
   - 修复 `SkillCategoryFx.cs:174` `DdMobilityDash` 命名空间错位与 `m_body` 每帧反射缓存；
   - 修复 `SkillCustom.cs:81-91` `ApplyDamageType` 遗漏 `"slash"` / `"pierce"` 与 `W01|破甲刺` 漏挂易伤。
2. **P1（数据清洗）**：
   - 修正 `skills.csv` 66 条 `/` 缺失错位行的 `school` 与 `effect_text`、清理 5 条误解析 `dmg_scale` 与 2 条误标 `control_time`，为 1,008 条魂技赋予唯一 `skill_id` 消除 3 处主被动键碰撞。
3. **P2（原语引擎落地与灰度迁移）**：
   - 按「统一状态引擎 (`DdStatEngine`) → 核心执行引擎 (`SkillPrimitiveRunner` 25 原语) → 6 个 `special_handler` → 逐步退役 `SkillArchetype` / `SoulBuffs` / `SkillCustom` 重复逻辑」四步迁移；期间新旧表可按 `skill_id` 逐武魂灰度切换，联机侧全程零新增第三方依赖。
