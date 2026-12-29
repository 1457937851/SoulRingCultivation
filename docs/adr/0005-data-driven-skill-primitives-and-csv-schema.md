# 数据驱动魂技原语组合体系、正交 CSV 真源与 `RingYear` 被动定档

Status: accepted

我们决定彻底废除 `SkillArchetype`（18 大类单字猜词）、`PassiveNative`（中文关键字猜词）以及 `docs/技能定制表.xlsx` → `dev/sync_skill_actions.ps1` / `dev/gen_skills.py` 同步生成链路；改为将全部 55 个武魂 × 990 条魂技（495 主动 + 495 被动，移除 `W09` 后）收口为以稳定唯一 `SkillId` 为主键的四张正交 `|` 分隔 CSV 真源，由约 25 个核心可组合战斗原语 + 6 个低耦合扩展钩子驱动全部主动技能，并确立被动技能数值按「基础值 × 吸收时魂环年份（`RingYear`）倍率 × 多属性/多词缀衰减」定档的统一规则。

## Context & Constraints

- **v0.81.1 现状缺陷（见 `dev/research/skill-primitives-audit.md`）**：
  - `SkillArchetype.Cast` 未限武魂类别便截走全部 484 条非手写技，使旧管线沦为死代码；单字关键字分类导致 87.5% 的 `Guard` 技变成纯弹反、`Ranged` 传 `null` 空跑、`Summon` 22 技全部为无 AI 发光站桩假人、`AoeBuff` 只加自身、`AoeDebuff` 吞入友方增益圈；
  - `PassiveNative.cs` 受限于 13 个目标属性槽，语义准确命中率仅 **20.4%**（36.5% 南辕北辙，如 50 条“魂力回复”加的是魂力上限，28.2% UI 显示名与底层生效属性槽不一致）；
  - 五张数据表格式撕裂（`,` 与 `|` 混用），`skill_actions.csv` 以 `wuhunId|skillName` 为键导致 `B15|死亡分裂` 等 3 处主被动重名撞车丢行；`skills.csv` 存在 66 行 `school` 错位、504 行 `spirit_cost` 全部为 `20.0`、503 行 `cd` 全部为 `15.0`、100% 空列 `name_prefix_priority` 与仅 45 行填值且运行时零引用的 `grow_lv1/grow_lv99`；`B18~B28` 与 `B01~B15` 存在 11 对 100% 逐字克隆；`skill_sounds.csv` 含 2 条 `W01` 孤儿键；
  - **ADR-0004** 已锁定 `dd_skills` 采用引用式存盘（仅存身份、吸收时的 `RingYear` 与词缀出处，不存数值快照），要求数据表必须提供稳定不变的 `SkillId` 主键。
- **工程与联机约束**：产物必须保持 `netstandard2.1` 零第三方运行库依赖；数据表全部由锻炉直接按设计决策维护并由 `dev/check.ps1` 构建期自动校验（不再需要玩家维护 Excel 中转）。

## Considered Options

1. **保留 4~5 个召唤技能的真 Valheim 友方怪物 AI 实体**：在 Valheim 地牢、峭壁与 P2P 跨区域环境下，原版怪物 AI 极易卡死寻路、遮挡队友视野且需额外维护 Owner 归属与防刷掉落；对比 05 号已裁决“砍掉站桩假人召唤”，全量重编为瞬发/持续战斗原语（零 AI 实体）可彻底消除联机同步与地形隐患。
2. **保留 `docs/技能定制表.xlsx` + `sync_skill_actions.ps1` 链路或继续用逗号 `,` CSV**：中文描述与复合原语参数高频使用逗号与分号，逗号 CSV 极易列错位且 Excel 同步脚本长期与运行时表产生语义漂移；统一为纯文本 `|` 分隔 CSV 并以 `SkillId` 为主键对 Git diff 与确定性门禁最友好。
3. **被动数值改为随人物等级 `lv1→lv99` 线性成长，或维持纯固定值**：若随人物等级成长，10 年白环开出的被动满级后与十万年红环完全无异，削弱了高环位猎取高年份魂环与容器囤环的动机，且须给 495 条被动配两档数值；若维持固定值，则浪费了 `dd_skills` 已保存的 `RingYear` 且与主动技能年份倍率割裂。

## Consequences

- **四张正交 `|` 分隔 CSV（UTF-8 无 BOM + 统一 `LF`）替代旧五表与 Excel 链路**：
  - `data/wuhun.csv`（55 武魂目录，永久移除 `W09`）；
  - `data/active_skill_defs.csv`（495 主动，以稳定 `SkillId` 如 `W01_A01` 为主键，涵盖 3~4 档分化的 `cd`/`spirit_cost`/`dmg_scale`、`targeting`、`delivery`、`payloads` 与 `special_handler`）；
  - `data/passive_skill_defs.csv`（495 被动，以 `W01_P01` 为主键，删去 `grow_lv1`/`grow_lv99`，涵盖 `mode`、`trigger`、`condition`、`scope_tag`、`effects`）；
  - `data/skill_presentation.csv`（合并动作、音效与程序化特效规格，统一以 `SkillId` 为主键，彻底消除主被动同名撞车与孤儿键）。
  - `docs/技能定制表.xlsx`、`dev/sync_skill_actions.ps1` 与 `dev/gen_skills.py` 正式退场（停用不再参与构建或数据同步）。
- **主动魂技执行与特异机制边界**：
  - 全线废除 `SkillArchetype` 与手写 `if/else` 散装分支，统一由 `SkillPrimitiveRunner` 按 `Targeting × Delivery × Payload` 组合执行，全部伤害经 `SkillHitScope` 与 `SkillDamageCalculator` 结算（ADR-0003）；
  - 20 个旧手写技（含修复 `W01 剑气斩` 自吞、`W01 破甲刺` 漏易伤、`W02 旋风斧` 无类型、`W01 剑阵束缚` 漏减攻速、`W02 铁壁` 双显示）无损并轨：`W01 万剑归宗` 保留向准星直线齐射并走专属演出钩子，`W01 剑影步` 补齐前冲位移，`W02 狂暴冲锋` 改为真物理碰撞前冲；
  - 原 22 个召唤/分裂全部重编为纯战斗/辅助原语（零独立 AI 实体）；`W16 天工锤` 禁用绕开金属与制作台门槛的“零材白嫖建造”，改为大幅省普通木石或建造/修护 0 耐力与工程护盾；`B10/B28` 骨墙保留为鼠标指向限距生成的临时可摧毁物理障碍（存在 6~8 秒、避开玩家重叠位置防卡死）；无法兑现的飞行/穿地形/攀爬/钻地与亡语改名并收实为物理安全动作或「死志护印」。
- **被动魂技 `RingYear` 定档与真实能力对齐**：
  - 全部被动在 `PassiveEngine`（`src/Core/`）中按 **`Base × 年份倍率(RingYear) × 多属性衰减 × 多词缀衰减`** 计算真实数值，补齐回蓝/回血/攻速/移速/暴击/冷却缩减/格挡/削韧/耐力/负重/游速/契合度等实效槽位，同步清理 5 类玄学假标签；
  - 各武魂第 7~9 槽「真身」被动统一落地为**真身联动**：平时提供小额常驻加成，开启 70 级武魂真身期间激活专属真身光环或脉冲效果；
  - `B18~B28` 的 11 对克隆兽魂在 v1.0 先保留底层原语骨架复用，但必须赋予贴合各自生物生态的技能名、描述与元素风味微调（后续更新再逐步完全独立化）。

> **14 号决策单增补（详见 [ADR-0007](./0007-balance-archetypes-progression-and-food-soul.md)）**：全库在 55 武魂基础上新增食物系器武魂 **`W22 灵肴鼎`**，正式扩充为 **56 武魂 × 1,008 魂技**（504 主动 + 504 被动），并在 `special_handler` 增补 `conjure_food` 钩子以驱动双轨「魂肴」生成与单格堆叠上限 1 的联机防刷校验；`RingYear` 年份倍率每 10 倍调整为 `+15%`（最高 `×1.60`）。

> **按 ADR-0007 修订的 `dmg_scale` 语义（工单 02 落地）**：早期 `09` 号文档的年份阶梯 `十年 ×1.0 / 百年 ×1.1 / 千年 ×1.2 / 万年 ×1.3 / 十万年 ×1.4` 与「每 10 倍 `+10%`」默认值已作废，主被动统一改为每 10 倍 `+15%`、封顶 `+60%`；同时主动魂技不再以 `20 + 35 × dmg_scale` 起算，而是以 `SkillPower(lv, rings) = 18 + 1.8×lv + 6×rings` 为成长锚点，`dmg_scale` 退化为技能表内的相对强度列（另乘流派定位系数）。CSV 列结构不变，仅校验/运行时口径变更，故无需 schema 版本迁移。

> **工单 12 已完成的退场状态更新**：`SkillArchetype` / `PassiveNative` / `SkillCustom` / `SkillCategoryFx` 及旧五表（`skills.csv` / `skill_actions.csv` / `skill_archetypes.csv` / `skill_sounds.csv` / `技能表_v1.md`）与 7 个旧脚本（`gen_skills.py` / `gen_skill_spec.ps1` / `gen_skill_spec_xlsx.ps1` / `parse_custom_xlsx.ps1` / `gen_skilldoc.ps1` / `embedded_wuhun.txt` / `sync_skill_actions.ps1`）已全部从仓库移除；`docs/技能定制表.xlsx` 归档至 `docs/archive/`；`dev/check.ps1` 的 `[Gate c]` 收口为 `check-data-v2`（四表 + 16-bit PCM `.wav` 零孤儿零漏检）唯一数据门禁，进房握手/发包白名单/启动自检严格锁定四表。
