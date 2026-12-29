# 战斗状态账本、双端伤害结算管道与显式 Harmony 补丁契约

Status: accepted

我们决定废除 `SoulBuffs.cs` 与 `SoulState` 上的散装临时字段，将其与 `DdBuffs.cs`、原版 `SE_Stats` 同步合并为单一深模块（`src/Core` 纯逻辑状态账本 `StatusLedger` + 游戏端 `StatusRuntimeAdapter`）；同时按 Valheim P2P 真实执行端将分散在多个文件中的伤害、防御、输入与护甲补丁收口为显式声明优先级的统一管道，并确立“异源可叠加且设全局上限、真实冷却缩减、合成动画变速、以及元素变异保留 100% 主体伤害外加 +20% 添头与原版异常”的战斗契约。

## Context & Constraints

- **v0.81.1 多头并行与执行端错位实测隐患**：
  - 3 套 Buff 并行导致 `SoulState.DmgBuffUntil` 同时被兽附体、武魂真身与增幅技踩踏覆写（导致兽武魂中途掉爪）；`DdBuffs.Tick` 每 0.15 秒直接覆盖 `Animator.speed` 打断慢动作变速；`ArmorPct`、`CooldownPct`、`BuffAtkSpeedPct` 沦为无读取的假属性，而 `W02 铁壁` 在 HUD 上重复显示两条。
  - 4 个 `Character.Damage` 补丁零 `HarmonyPriority` 声明，导致 `W01 剑气斩` 因 `ProjectileHitActive` 恒为 `false` 吞掉 18 米内全部自身投射物伤害；防御抗性、护盾与 `SkillCounter` 误挂在攻击端执行的 `Character.Damage` 上，在 P2P 联机时直接把房主防御串号套给远程队友（详见 ADR-0002）。
  - `Player.GetBodyArmor` 存在两处无序 Postfix（`BeastForm` 加法 vs `SoulBuffs` 乘法）；`Player.TakeInput` 存在两处无统一控制面的补丁；`SkillCustom.BaseDamage` 与 `SkillSystem.CastSkill` 维护着两套口径不一致的魂技公式，且前者在 `catch` 中静默返回 `100f` 掩盖异常。
  - 元素变异魂技此前直接将 100% 伤害转为纯火/纯毒伤害，面对灰烬之地或抗性/免疫原版生态怪时反而不如无元素魂技。

## Considered Options

1. **在现有 4 个 `Character.Damage` 补丁上仅补充 `HarmonyPriority` 注解**：无法解决防御逻辑在攻击端错位执行引起的 P2P 串号问题，且散装字段、假属性与双套公式依然分散在多个调用点。
2. **同类 Buff 全部“只取最高值不叠加”**：实现最简单，但玩家兼修多个主动辅助/增益技能时后放的低值 Buff 会被覆盖导致收益归零，且难以支撑魂骨+被动+技能的多维构建。
3. **元素变异魂技继续采用“100% 转属性 × 1.2”或纯 1.0 倍不加添头**：前者在特定元素免疫群系被严重克制；后者削弱了追猎元素词缀高阶魂兽的收益驱动。

## Consequences

- **统一状态账本与独立形态边界**：
  - `BeastForm`（兽武魂附体）与 `TrueBody`（武魂真身）维持各自独立的形态状态与生命周期，仅向 `StatusLedger` 贡献对应属性增益，彻底禁止任何技能直接写形态超时变量。
  - **异源叠加 + 全局封顶**：同一 `SourceKey` 刷新/按规则叠层，不同来源的同属性加成允许累加并受单一全局上限约束（如攻速上限 `CfgBuffAtkSpeedCapPct`、真实冷却缩减 `CooldownPct` 封顶 50%、单系抗性总和受 `CfgResCap` 默认 60% 统一封顶并移除源码硬编码的 80%/50% 魔法上限）。
  - `Animator.speed` 禁止任何 Tick 直接覆盖，统一由速度合成器按 `攻速倍率 × 临时动作变速倍率` 乘算写入；原版 `SE_Stats` 移速由唯一同步适配器维持，消除互刷。
- **P2P 双端四点统一管道契约**：
  - **`Character.Damage`（攻击者端）**：统一收口为单优先级链——`Priority.First` 门禁借助显式作用域 `SkillHitScope` 区分“Mod 技能主动伤害”与“应抑制的平砍”（被抑制的平砍不得消耗“下次攻击增伤”或触发吸血/契合度）；`Priority.Normal` 算怪物年份/词缀与本地玩家增伤/暴击/易伤；`Postfix` 在伤害未归零时触发全 55 武魂命中契合度与吸血。
  - **`Character.RPC_Damage`（受害者 ZDO Owner 端）**：严检 `Player.m_localPlayer && IsOwner()`，按固定顺序执行「格挡必弹反消费与反击（合并 `SkillCounter` 与 `DoParry`）→ 8 系分类抗性 → 全抗 → 铁壁格挡值减伤 → 消耗真实吸收护盾值（`ShieldHP`，先扣黄盾再扣红血，并实时驱动血条覆盖层 UI；增补自 11 号决策单）」。
  - **`Character.ApplyDamage`（怪物 ZDO Owner 端）**：作为唯一死亡结算与组队经验/掉落触发入口。
  - **`Player.GetBodyArmor` & `Player.TakeInput`**：各自合并为单补丁，护甲顺序固定为 **`(原版护甲 + 兽附体固定护甲) × (1 + 状态护甲%)`**；输入锁按「UI 弹窗栈 > 引导施法硬直」顺序仲裁。
- **唯一魂技伤害公式与元素添头**：全线删除两套旧公式与 `catch { return 100f; }`，收口到 `src/Core` 纯计算器 `SkillDamageCalculator`；元素变异魂技固定保留 **100% 主体伤害**，额外附带 **`+20%`（房主可配）对应元素伤害作为添头**并施加原版异常状态（燃烧/冰霜/中毒）。

> **按 [ADR-0007](./0007-balance-archetypes-progression-and-food-soul.md) 修订（工单 02 落地）**：本条原先隐含的 `0.81.x` 口径 `基础伤 = (20 + 35 × dmg_scale) × 年份倍率(1.00~1.40)` 与「每 10 倍 +10%/上限 +100%」的 `×1.40` 阶梓已作废，现行契约为：
> ① 成长锚点 `SkillPower(lv, rings) = 18 + 1.8×lv + 6×rings`，`dmg_scale` 不再叠加任何固定基数；
> ② 年份倍率改为每 10 倍 `+15%`、封顶 `+60%`（十年 `×1.00`、百年 `×1.15`、千年 `×1.30`、万年 `×1.45`、十万年及以上 `×1.60`），主被动同源；
> ③ 公式新增「流派定位系数」一环（`ArchetypeRules.SkillDamageMultiplier`），数值口径与专属上限见 `docs/魂技伤害公式.md`；
> ④ `SkillDamageInput` 的 `DmgBase` / `DmgScaleFactor` 字段已**彻底删除**（连同 `[Skills] DmgBase` / `[Skills] DmgScaleFactor` 配置键一起退场，孤儿键由 `PruneOrphanedConfigEntries` 启动时自动清理）；`SkillPower` 为唯一成长锚点。

> **14 号决策单增补（详见 [ADR-0007](./0007-balance-archetypes-progression-and-food-soul.md)）**：① 全库武魂扩展至 **56 个**（新增食物系器武魂 `W22 灵肴鼎`）；② `SkillDamageCalculator` 正式接入随等级/魂环数成长的 `SkillPower` 与四大流派定位系数；③ 防御向护甲/盾武魂的单系抗性总上限允许在 `CfgResCap`（默认 60%）基础上再突破 `+10%`（达 70%），并按流派区分 `ShieldHP` 累计上限（常规 `80%` / 防御 `110%` / 法杖 `130%` 最大生命）。
