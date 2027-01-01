using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 积分计价引擎（积分片 a1：骨架 + 费率单源表 + 产分/耗分/放大器）
    //
    // 尘拍板 I1 乙（2026-12-10）：G28 复杂度净分**退役**，积分制是唯一计价货币。
    //   剩余积分 = 额度（基础分 + 正常年份积分 + 超限额外积分）+ 代价产分 − 耗分（可负）。
    //   额度模型（2026-12-22 尘拍板「年份 = 额度，绝对提升」）：
    //     额度 = BasicScore(8) + 6.5 × T(年)；T(年) = MonsterScalingRules.HpMult(年) × DmgMult(年)
    //     （现成单源，禁另写公式；默认曲线 0.35 / 0.15）；
    //     超限（设计年份 > 槽上限）额外积分 = 超限基数(20) × 档位权重（四档 13/21/31/55÷55，历史四档定价阶梯；
    //     2026-12-30 起与震荡伤害 f(R) 脱钩 —— 震荡改成 H(槽位)×f(R) 连续分段，本阶梯保持不变，见 spec §8 O-1）
    //     ⇒ 4.73 / 7.64 / 11.27 / 20（R = 设计年份 ÷ 槽上限；R ≤ 1 ⇒ 0），只能买额外强化项（R2 乙）。
    //     （2026-12-22 第 5 批尘拍板「方案 A」：超限额外分从 T 差量小增量改回旧四档阶梯，方案/额度其余不变。）
    //
    // 费率单源表 M3：本文件的 SkillIntegralRates 是**唯一**费率真源——
    //   ① 引擎计价只读这里的常量；② 工坊 meta ScoreRule 文本由这里的常量生成
    //   （ForgeFieldMetaTable 调 SkillIntegralRates.Text(layer, field)），因此文案与计价永不脱节。
    //   拍板费率（design §2/§11.3/§12.4/§13.5/§14.3/§15.4/§16.4/§17.6/§20.2/§20.3/§21.2/§21.3/§28.1）
    //   锁字面（例：scale 2.0 ⇒ −4 分）；占位费率（额度基数 / 目标几何）只锁结构、方向、
    //   免费档边界与单源引用（输出 == f(表常量)），不锁字面量级。
    //   （2026-12-26 尘拍板：原 5 条 Unpriced 中 4 条已转正为词表正式费率，走 BuffStatCost 标准分支；
    //    仅弃用键 block_stun 继续走 UnpricedStatCost 显式免费 0。）
    //
    // 红线：零数据改动（读侧纯计算）、零联机影响、无 Unity/BepInEx 引用、零空/哑 catch。
    // ============================================================================================

    /// <summary>
    /// 一次积分估值的完整结果（纯数据）。<see cref="Total"/> = 额度 + 产分 − 耗分，**可负**
    /// （负 = 余额不足。【2026-12-23 尘拍板 · 积分硬上限】保存 / 投稿 / 分享码导入三处拦截；施放仍不拦）。
    /// </summary>
    public sealed class SkillIntegralEstimate
    {
        /// <summary>基础分（2026-12-22 起 = 8；成长线改走年份 T 系数，见 <see cref="SkillIntegralRates.BasicScore"/>）。</summary>
        public float BaseQuota;
        /// <summary>正常年份积分 = 年份额度系数 × T(设计年份或槽上限)；T = HpMult × DmgMult。</summary>
        public float YearQuota;
        /// <summary>超限额外积分 = 超限基数 × 档位权重（R = 设计年份 ÷ 槽上限，R ≤ 1 ⇒ 0；R2 乙：专款专用，只能买加成项）。</summary>
        public float OverQuota;
        /// <summary>额度合计 = 基础 + 正常年份 + 超限额外。</summary>
        public float Quota;
        /// <summary>代价产分（引导/冷却/血耗等 × 风险放大器）。</summary>
        public float Credits;
        /// <summary>耗分合计（效果块 + 目标几何 + 触发层 + 根层）。</summary>
        public float Cost;
        /// <summary>耗分·效果块分量（含投送 ×0.8 强度系数与折入）。</summary>
        public float EffectCost;
        /// <summary>耗分·目标几何 + 投送层参数分量。</summary>
        public float GeometryCost;
        /// <summary>耗分·触发层分量。</summary>
        public float TriggerCost;
        /// <summary>耗分·根层分量（charges 移出免费，C7）。</summary>
        public float RootCost;
        /// <summary>加成项耗分（= boost_points；I2 甲/C6）：**只能由超限额外积分支付**（R2 乙）。</summary>
        public float BoostCost;
        /// <summary>结构耗分 = 总耗分 − 加成项耗分（半径/层数/时长等结构参数：只能用正常积分买）。</summary>
        public float StructuralCost;
        /// <summary>设计年份（R8：over_absorb_year ≤ 0 ⇒ 槽原始上限）。</summary>
        public int DesignYear;
        /// <summary>
        /// 加成项**超额**量（R2 乙）：boost_points 超出「超限额外积分 + 剩余正常积分」的部分。&gt;0 = 超限分不够买这么多加成。
        /// <para>验收登记（积分-b 收口 / A2）：<see cref="BoostCost"/> / <see cref="StructuralCost"/> /
        /// <see cref="BoostOverflow"/> / <see cref="StructuralShortfall"/> 四个分账字段本期**只有测试读**——
        /// 「结构参数不吃超限分」的约束经 <see cref="Total"/> &lt; 0（<see cref="OverThreshold"/>）间接红档强制执行
        /// （负分 ⇒ lint 红 budget_over ⇒ 保存/投稿/导入拦截；2026-12-23 积分硬上限）
        /// （约束已生效）⇒ 分账量直接显示（面板分账 UI / lint 直接消费）归积分-c/积分-d 收口，本期禁静默死字段。</para>
        /// </summary>
        public float BoostOverflow;
        /// <summary>
        /// 结构参数**挪用超限分**量（R2 乙）：结构耗分超出「基础分 + 正常年份积分 + 代价产分」的部分。
        /// &gt;0 = 白嫖渠道（超限分被买成半径/层数等不可牵制参数），审查侧应黄字提示。
        /// </summary>
        public float StructuralShortfall;
        /// <summary>剩余积分 = 额度 + 产分 − 耗分（可负）。</summary>
        public float Total;
        /// <summary>警告线恒 0（阈值概念已退役，字段保留给旧消费点读）。</summary>
        public float Threshold;
        /// <summary>剩余积分不足（&lt; 0）。</summary>
        public bool OverThreshold { get { return Total < 0f; } }
    }

    /// <summary>费率单源表的一项（层 + 字段 → 工坊 ScoreRule 文案）。</summary>
    public sealed class SkillIntegralRate
    {
        public SkillIntegralRate(string layer, string field, string text)
        {
            Layer = layer ?? "";
            Field = field ?? "";
            Text = text ?? "";
        }

        public string Layer { get; }
        public string Field { get; }
        public string Text { get; }

        /// <summary>复合键（层.字段）——唯一键，禁重复。</summary>
        public string Key { get { return Layer + "." + Field; } }
    }

    /// <summary>
    /// 费率单源表（M3）：引擎计价常量 + 工坊 meta ScoreRule 文案生成。
    /// <para>拍板费率锁字面；占位费率（<see cref="Provisional"/> 标记项）锁结构/方向/免费档边界。</para>
    /// </summary>
    public static class SkillIntegralRates
    {
        // ---------------- 根层（root） ----------------
        /// <summary>冷却：每 15 秒 +1 分（产分）。</summary>
        public const float CdSecondsPerPoint = 15f;
        /// <summary>一次性血耗：每 10 点 +1 分（产分）。</summary>
        public const float HpCostPerPoint = 10f;
        /// <summary>一次性魂力消耗：每 20 点 +1 分（产分；计价缺口批 P1=(c) 拍板，线性无免费档）。</summary>
        public const float SpiritCostPerPoint = 20f;
        /// <summary>一次性体力消耗：每 15 点 +1 分（产分；对齐引导相对价 hp:stamina:spirit = 10:15:25）。</summary>
        public const float StaminaCostPerPoint = 15f;
        /// <summary>充能层数：每多 1 层 −3 分（C7 移出免费；免费档 1 层）。</summary>
        public const float ChargesPerExtraLayerCost = 3f;

        // ---------------- 触发层（trigger） ----------------
        /// <summary>引导时长：每 3 秒 +1 分（产分）。</summary>
        public const float ChannelSecondsPerPoint = 3f;
        /// <summary>引导扣魂：每 5 点/秒 +1 分（产分）。</summary>
        public const float DrainSpiritPerPoint = 5f;
        /// <summary>引导扣血：每 2 点/秒 +1 分（产分，Q3）。</summary>
        public const float DrainHpPerPoint = 2f;
        /// <summary>引导扣体力：每 3 点/秒 +1 分（产分，Q3）。</summary>
        public const float DrainStaminaPerPoint = 3f;
        /// <summary>区域扣魂：每 2%/秒 +1 分（产分，Q1 百分比制）。</summary>
        public const float ZoneSpiritPctPerPoint = 2f;
        /// <summary>区域扣血：每 0.5%/秒 +1 分。</summary>
        public const float ZoneHpPctPerPoint = 0.5f;
        /// <summary>区域扣体力：每 1%/秒 +1 分。</summary>
        public const float ZoneStaminaPctPerPoint = 1f;
        /// <summary>放大器·不能移动（move_policy=locked）：×1.5（乘引导产分，C1）。</summary>
        public const float AmplifierLocked = 1.5f;
        /// <summary>放大器·撑满（release_mode=on_complete）：×1.5。</summary>
        public const float AmplifierHoldFull = 1.5f;
        /// <summary>放大器·慢速（move_policy=slow）：×1.2。</summary>
        public const float AmplifierSlow = 1.2f;

        // 触发层平价费率
        public const float WindowTimeFreeSeconds = 5f;
        public const float WindowTimeStepSeconds = 5f;
        public const float WindowTimeCostPerStep = 1f;
        public const float HitRadiusStepMeters = 2f;
        public const float HitRadiusCostPerStep = 1f;
        public const float BounceRadiusStepMeters = 5f;
        public const float BounceRadiusCostPerStep = 1f;
        public const float TerrainMultFreeValue = 1f;
        public const float TerrainMultStepValue = 0.5f;
        public const float TerrainMultCostPerStep = 1f;
        public const float ReactiveWindowStepSeconds = 5f;
        public const float ReactiveWindowCostPerStep = 1f;
        public const float ReactiveChargesCostPerUse = 1f;

        // ---------------- 投送层（delivery） ----------------
        /// <summary>投射物强度系数：乘效果块耗分（§31.3 投送强度系数，与参数费并存）。</summary>
        public const float ProjectileStrengthFactor = 0.8f;
        public const float ProjectileSpeedFree = 20f;
        public const float ProjectileSpeedStep = 10f;
        public const float ProjectileSpeedCostPerStep = 1f;
        public const float ProjectileHitRadiusFree = 2f;
        public const float ProjectileHitRadiusStep = 2f;
        public const float ProjectileHitRadiusCostPerStep = 1f;
        public const float ProjectileCountCostPerShot = 2f;
        public const float ProjectileFallCost = 1f;
        public const float ProjectileSplashStep = 3f;
        public const float ProjectileSplashCostPerStep = 1f;
        public const float ProjectilePierceCost = 2f;
        public const float ZoneRadiusFree = 10f;
        public const float ZoneRadiusStep = 5f;
        public const float ZoneRadiusCostPerStep = 1f;
        public const float ZoneDurationFreeSeconds = 8f;
        public const float ZoneDurationStepSeconds = 5f;
        public const float ZoneDurationCostPerStep = 1f;
        public const float ZoneTickFreeSeconds = 1f;
        public const float ZoneTickStepSeconds = 0.5f;
        public const float ZoneTickCostPerStep = 1f;
        /// <summary>区域 duration=0（不限）按 60 秒折算（M12 / handover:253 口径）。</summary>
        public const float ZoneUnlimitedDurationSeconds = 60f;

        /// <summary>
        /// fix 批 5 · D-16：区域扣租三行费率的**诚实注记**（开关技持续时间不计加成）。
        /// <para>单源常量：三行费率文案各自末尾 <c>+ ZoneToggleDurationNote</c>，禁在三处各写一遍字面
        /// （xUnit 锁 CountOf == 4 = 1 定义 + 3 引用）。</para>
        /// </summary>
        public const string ZoneToggleDurationNote = "；开关技：持续时间不计加成（按 1 秒计）";
        public const float ChainCountFreeJumps = 3f;
        public const float ChainCountStepJumps = 2f;
        public const float ChainCountCostPerStep = 1f;
        public const float ChainRadiusFree = 8f;
        public const float ChainRadiusStep = 4f;
        public const float ChainRadiusCostPerStep = 1f;

        // ---------------- 目标层几何（H5，数值 provisional） ----------------
        public const float TargetRadiusFree = 10f;
        public const float TargetRadiusStep = 5f;
        public const float TargetRadiusCostPerStep = 1f;
        public const float TargetLengthFree = 10f;
        public const float TargetLengthStep = 5f;
        public const float TargetLengthCostPerStep = 1f;
        public const float TargetWidthFree = 2.6f;
        public const float TargetWidthStep = 2f;
        public const float TargetWidthCostPerStep = 1f;
        public const float TargetAngleFree = 45f;
        public const float TargetAngleStep = 45f;
        public const float TargetAngleCostPerStep = 1f;
        /// <summary>
        /// C 平衡批 C4-c（2026-12-14 尘拍 O-5 = R-1）：`range` 免费档 8 米、步进 5 米、1 分/步。
        /// <para>取代旧口径「range 免费（射程是限制不是收益）」——射程实际是收益（少走位、多覆盖），
        /// 与 <c>target.radius</c>/<c>target.length</c>（免费 10 米、每 5 米 −1）同风格同量级。</para>
        /// </summary>
        public const float TargetRangeFree = 8f;
        public const float TargetRangeStep = 5f;
        public const float TargetRangeCostPerStep = 1f;
        /// <summary>
        /// C4 不限距折算（O-5 = U-1）：运行期 <c>range</c> 缺键或显式 ≤0 ⇒ 不过滤距离 = 不限距，
        /// 按滑杆顶 60 米折算收费（= 10.4 分）。
        /// <para>为何是 60：<c>ForgeFieldMetaTable</c> 的 <c>target.range</c> max=60（滑杆顶）——把「无上限」
        /// 折算成作者能拉到的最大值，不引入第二套「不限距单价」。</para>
        /// </summary>
        public const float TargetRangeUnlimitedMeters = 60f;

        // ---------------- 效果块（effect） ----------------
        // ---- 伤害当量池（2026-12-22 尘拍板第 2 批：所有伤害通道折成当量 D 合计一次计费）----
        // D = 一次施放对同一目标的总伤害 ÷「标准一击」(= SkillPower × 年份系数 × 1.0)。
        // 瞬发 damage=scale（含根 dmg_scale）、dot=每跳倍率×跳数×DotEquivalentDiscount、
        // 赋能=攻击载荷 D×触发次数×(1+弹射)、launch_projectile=scale×shots。
        // 整技能各通道 D 合计后**只过一次**免费档：前 DamageFreeEquivalent 免费，之后每 1.0 当量 −DamageCostPerEquivalent。
        /// <summary>伤害当量免费档：整技能各伤害通道合计后，前 1.0 当量免费（与瞬发/持续/赋能共用一次）。</summary>
        public const float DamageFreeEquivalent = 1f;
        /// <summary>伤害当量单价：超过免费档后每 1.0 当量 −4 分（瞬发 scale 2 ⇒ (2−1)×4 = 4）。</summary>
        public const float DamageCostPerEquivalent = 4f;
        /// <summary>DoT 当量折扣：DoT 每跳倍率 × 跳数 × 0.9 折成伤害当量。</summary>
        public const float DotEquivalentDiscount = 0.9f;
        /// <summary>削韧：每 1.0 倍 −1 分。</summary>
        public const float StaggerCostPerUnit = 1f;
        /// <summary>击退：每 2 米 −1 分。</summary>
        public const float KnockbackStepMeters = 2f;
        public const float KnockbackCostPerStep = 1f;
        /// <summary>处决线 hp_threshold：每 5% −1 分（**按治理帽封顶计价**：帽由 <see cref="SkillFinisherGovernanceRules"/> 单体 0.3 / 群体 0.1 差异化单源）。</summary>
        public const float HpThresholdStep = 0.05f;
        public const float HpThresholdCostPerStep = 1f;
        /// <summary>DoT duration 缺省（=0 视为 60 秒，M12）。</summary>
        public const float DotUnlimitedDurationSeconds = 60f;
        /// <summary>DoT 缺省跳间隔（秒，与运行期同源）。</summary>
        public const float DotDefaultTickIntervalSeconds = 1f;
        /// <summary>apply_buff 百分比：value×duration÷分母；duration 缺省按 1 秒地板（provisional）。</summary>
        public const float BuffDurationFloorSeconds = 1f;
        // apply_buff 固定值：value ÷ 分母（2026-12-22 第 3 批：去掉旧「× FlatValueDenominatorFactor=5」折算因子，
        // 固定值类按百分比类同一分母口径直接收费 ⇒ 固定值全部贵 5 倍）。
        /// <summary>apply_buff 层数：每多 1 层 −3 分（首层免费）。</summary>
        public const float BuffStackCostPerExtraLayer = 3f;
        /// <summary>apply_buff attack_charges：每 2 次 −1 分。</summary>
        public const float AttackChargesStep = 2f;
        public const float AttackChargesCostPerStep = 1f;
        /// <summary>一次性防御/免疫（hit_immune/death_ward）：每次 −3 分。</summary>
        public const float OneShotDefenseCostPerUse = 3f;
        /// <summary>
        /// duration-based 弹反窗口（`apply_buff:stat=parry` 写了 duration 且**没写** `attack_charges`）：
        /// 每秒 −2.5 分（8 秒 = 20 分，尘拍 2026-12-10「费率 2.5」）。
        /// <para>为何单独一条费率：这类行的运行期语义是「窗口内每次格挡都弹反、不限次数」，
        /// 与一次性 3 分/次（`OneShotDefenseCostPerUse`）不是一个量级；计价时**整体替换**后者，禁叠加。</para>
        /// </summary>
        public const float ParryWindowCostPerSecond = 2.5f;
        /// <summary>on_lethal 回血：每 10% −1 分。</summary>
        public const float OnLethalHealStepPct = 10f;
        public const float OnLethalHealCostPerStep = 1f;
        /// <summary>on_lethal 清负面：all 封顶 −3。</summary>
        public const float OnLethalCleanseAllCap = 3f;
        public const float OnLethalCleansePartial = 1f;
        /// <summary>apply_debuff 减速：value×duration÷40。</summary>
        public const float DebuffSlowDenominator = 40f;
        /// <summary>apply_debuff 易伤/破甲：value×duration÷20。</summary>
        public const float DebuffVulnDenominator = 20f;
        /// <summary>
        /// apply_debuff:stat=dot（M12，**非伤害块**）的总倍率单价：总倍率(scale×跳数) × 本值 线性计价。
        /// <para>与 <see cref="DamageCostPerEquivalent"/> 同值（4）是历史巧合、**不是同源**：这是「非伤害块原样计费、不动」的
        /// 承诺口径，**不参与伤害当量池的免费档/九折/折扣**，也不享受前 1.0 当量免费。将来调当量单价（DamageCostPerEquivalent）
        /// 不得连带改本值（改本值需单独拍板）。</para>
        /// </summary>
        public const float DebuffDotCostPerTotalMultiplier = 4f;
        /// <summary>控制型每秒：root −2 / stun −4 / taunt −1（DR 不打折）。</summary>
        public const float RootCostPerSecond = 2f;
        public const float StunCostPerSecond = 4f;
        public const float TauntCostPerSecond = 1f;
        /// <summary>heal_resource：点数每 X −1 分。</summary>
        public const float HealHpPerPoint = 30f;
        public const float HealSpiritPerPoint = 5f;
        public const float HealStaminaPerPoint = 20f;
        /// <summary>heal_resource 比例：每 X% −1 分。</summary>
        public const float HealHpPctPerPoint = 10f;
        public const float HealSpiritPctPerPoint = 20f;
        public const float HealStaminaPctPerPoint = 20f;
        /// <summary>heal 双 0 兜底 = hp 20% 等价（M5）。</summary>
        public const float HealFallbackCost = 2f;
        /// <summary>cleanse：每清 1 个 −1；封顶 all −3 / 其它 −2。</summary>
        public const float CleanseCostPerEffect = 1f;
        public const float CleanseAllCap = 3f;
        public const float CleanseScopedCap = 2f;
        /// <summary>dash：免费档 12 米，每多 4 米 −1（2026-12-22 尘拍板：官方位移距离全翻倍，工坊免费档同步 6→12）。</summary>
        public const float DashFreeMeters = 12f;
        public const float DashStepMeters = 4f;
        public const float DashCostPerStep = 1f;
        /// <summary>dash instant：−2；plain 固定 −20。</summary>
        public const float DashInstantCost = 2f;
        public const float DashPlainCost = 20f;
        /// <summary>近距传送 −2。</summary>
        public const float DashShortTeleportCost = 2f;
        /// <summary>dash form 轻量形态（charge / swap / ally_guard）：各 −1。</summary>
        public const float DashFormMinorCost = 1f;
        /// <summary>ally_damage_share：ratio 每 10% −0.5 / radius 每 5 米 −1 / duration 每 10 秒 −1。</summary>
        public const float AllyRatioStepPct = 10f;
        public const float AllyRatioCostPerStep = 0.5f;
        public const float AllyRadiusStepMeters = 5f;
        public const float AllyRadiusCostPerStep = 1f;
        public const float AllyDurationStepSeconds = 10f;
        public const float AllyDurationCostPerStep = 1f;
        /// <summary>damage_redirect：ratio 每 20% −1 / count 每个 −0.5 / radius 每 10 米 −1。</summary>
        public const float RedirectRatioStepPct = 20f;
        public const float RedirectRatioCostPerStep = 1f;
        public const float RedirectCountCostPerTarget = 0.5f;
        public const float RedirectRadiusStepMeters = 10f;
        public const float RedirectRadiusCostPerStep = 1f;
        /// <summary>summon：unit −5 / count 每多 1 −2 / duration 每多 2 秒 −1。</summary>
        public const float SummonUnitCost = 5f;
        public const float SummonCountCostPerExtra = 2f;
        public const float SummonDurationStepSeconds = 2f;
        public const float SummonDurationCostPerStep = 1f;
        /// <summary>teleport_targets：近点 −1 / 地图点 −10 / radius 每 5 米 −1 / count 每个 −1。</summary>
        public const float TeleportNearCost = 1f;
        public const float TeleportMarkedCost = 10f;
        public const float TeleportRadiusStepMeters = 5f;
        public const float TeleportRadiusCostPerStep = 1f;
        public const float TeleportCountCostPerTarget = 1f;

        // ---------------- Unpriced（显式免费）：仅弃用键 block_stun ----------------
        // 原 4 条 provisional Unpriced（hit_slow_pct ÷40 / attack_pct ÷20 / knockback_immune 一次性 3 /
        // damage_taken_flat ÷200）已转正（2026-12-26 尘拍板）：词表给正式 ForgeStatPricing + 分母，
        // 引擎走 BuffStatCost 的 Percent / OneShot / Flat 标准分支，不再另立专属常量与专属公式（避免两处同数字）。
        // block_stun（盾反眩晕旧键）弃用：显式免费 0（W18 迁移 stun 载荷后由 apply_debuff 计价）。

        // ---------------- 额度模型（provisional，§15 七） ----------------
        // ---------------- 加成项 6 选 1（I2 甲 / design §4.3 拍板费率） ----------------
        /// <summary>加成项·伤害：每 1 分 +5%（倍率 = 1 + 0.05×分）。</summary>
        public const float BoostDamagePctPerPoint = 5f;
        /// <summary>加成项·范围：每 1 分 +3%（**允许超治理闸**：运行期无 radius 钳写侧治理，boost 放大天然超闸）。</summary>
        public const float BoostRadiusPctPerPoint = 3f;
        /// <summary>加成项·增益强度：每 1 分 +5%。</summary>
        public const float BoostBuffStrengthPctPerPoint = 5f;
        /// <summary>加成项·DOT 持续时长：每 1 分 +5%。</summary>
        public const float BoostDotDurationPctPerPoint = 5f;
        /// <summary>加成项·层数：每 3 分 +1 层。</summary>
        public const float BoostStacksPointsPerLayer = 3f;
        /// <summary>加成项·召唤存续：每 1 分 +5%。</summary>
        public const float BoostSummonDurationPctPerPoint = 5f;

        /// <summary>基础分：8（2026-12-22 尘拍板年份额度改造：把权重让给年份，基础分 20→8）。</summary>
        public const float BasicScore = 8f;
        /// <summary>年度额度系数（= T 的系数）：额度 = 8 + 本值 × T(年)，T = HpMult(年)×DmgMult(年)（MonsterScalingRules 单源）。2026-12-22 起 6.5（原 3.4 = 环系数 × 3.4 口径已废）。</summary>
        public const float NormalYearQuotaBase = 6.5f;
        /// <summary>超限额外基数（2026-12-22 第 5 批「方案 A」恢复生效）：超限额外积分 = 本值 × 档位权重（≤ 1）。</summary>
        public const float OverQuotaBase = 20f;

        /// <summary>
        /// 档位权重（%÷55 连续口径）：按震荡致死风险递增
        /// （历史四档 13%/21%/31%/55% ÷ 55；2026-12-30 起与 SoulShockRules 的 f(R) 脱钩，本阶梯冻结）。R ≤ 1 ⇒ 0（无超限，锁结构）。
        /// <para>数值配置批 a1（spec §20 E10）：<paramref name="weightScale"/> 为**档位权重缩放键**（cfg 第四键）；
        /// 1 = 现役口径。四档百分比**不另立新数**：历史四档定价阶梯（13 / 21 / 31 / 55），
        /// 2026-12-30 起**不再与震荡伤害同源**（震荡改 H(槽位)×f(R) 连续分段，本阶梯冻结不变，见 spec §8 O-1）；
        /// xUnit 改为锁定「本阶梯 × 55% == 13/21/31/55」常量守恒防漂移。R ≤ 1 ⇒ 0 在任何 scale 下成立（单调保结构）。</para>
        /// </summary>
        public static float OverQuotaWeight(float overRatio, float weightScale)
        {
            if (!float.IsFinite(overRatio) || overRatio <= 1f) return 0f;
            float pct;
            if (overRatio <= 1.25f) pct = 13f;
            else if (overRatio <= 1.55f) pct = 21f;
            else if (overRatio <= 1.85f) pct = 31f;
            else pct = 55f;
            float scale = float.IsFinite(weightScale) && weightScale >= 0f ? weightScale : 1f;
            return pct / 55f * scale;
        }

        /// <summary>档位权重（现役口径 float 语义；scale = 1 的重载，保留给既有调用/测试）。</summary>
        public static float OverQuotaWeight(float overRatio)
        {
            return OverQuotaWeight(overRatio, 1f);
        }

        private static readonly SkillIntegralRate[] s_all = BuildAll();
        private static readonly Dictionary<string, SkillIntegralRate> s_index = BuildIndex();

        /// <summary>全部可计价字段的费率文案（声明序；key = 层.字段，唯一）。</summary>
        public static IReadOnlyList<SkillIntegralRate> All { get { return s_all; } }

        /// <summary>按「层.字段」取费率文案；未登记 ⇒ null（= 该字段免费或不计价）。</summary>
        public static string Text(string layer, string field)
        {
            SkillIntegralRate rate;
            return s_index.TryGetValue((layer ?? "") + "." + (field ?? ""), out rate) ? rate.Text : null;
        }

        private static Dictionary<string, SkillIntegralRate> BuildIndex()
        {
            var map = new Dictionary<string, SkillIntegralRate>(StringComparer.Ordinal);
            for (int i = 0; i < s_all.Length; i++) map[s_all[i].Key] = s_all[i];
            return map;
        }

        private static string N(float v)
        {
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }

        // 层名常量（与 ForgeFieldMetaTable 同步；此处只用来拼表键，禁在本文件另立层闭集）。
        private const string LCommon = "common";
        private const string LTrigger = "trigger";
        private const string LProjectile = "delivery.projectile";
        private const string LZone = "delivery.zone";
        private const string LChain = "delivery.chain";
        private const string LTarget = "target";
        private const string LBuff = "effect.apply_buff";
        private const string LDamage = "effect.damage";
        private const string LDebuff = "effect.apply_debuff";
        private const string LDot = "effect.dot";
        private const string LHeal = "effect.heal_resource";
        private const string LCleanse = "effect.cleanse";
        private const string LDash = "effect.dash";
        private const string LAlly = "effect.ally_damage_share";
        private const string LRedirect = "effect.damage_redirect";
        private const string LSummon = "effect.summon";
        private const string LTeleport = "effect.teleport_targets";

        private static SkillIntegralRate[] BuildAll()
        {
            var list = new List<SkillIntegralRate>(71);

            // ---- 根层 ----
            list.Add(R(LCommon, "cd", "每 " + N(CdSecondsPerPoint) + " 秒 +1 分"));
            list.Add(R(LCommon, "cost_hp", "每 " + N(HpCostPerPoint) + " 点 +1 分"));
            list.Add(R(LCommon, "cost_spirit", "每 " + N(SpiritCostPerPoint) + " 点 +1 分"));
            list.Add(R(LCommon, "cost_stamina", "每 " + N(StaminaCostPerPoint) + " 点 +1 分"));
            list.Add(R(LCommon, "charges",
                "免费档 1 层，每多 1 层 −" + N(ChargesPerExtraLayerCost) + " 分（Q4 拍板；电池式 §23）"));
            // 加成项 6 选 1（I2 甲 / design §4.3 拍板费率）：分配量 = 耗分，只能由超限额外积分支付（R2 乙）
            list.Add(R(LCommon, "boost_kind",
                "6 选 1：伤害 +" + N(BoostDamagePctPerPoint) + "%/分 · 范围 +" + N(BoostRadiusPctPerPoint)
                + "%/分 · 增益强度 +" + N(BoostBuffStrengthPctPerPoint) + "%/分 · DOT 持续 +" + N(BoostDotDurationPctPerPoint)
                + "%/分 · 层数 每 " + N(BoostStacksPointsPerLayer) + " 分 +1 层 · 召唤存续 +" + N(BoostSummonDurationPctPerPoint) + "%/分"));
            list.Add(R(LCommon, "boost_points",
                "每 1 分 = 1 点投入积分数（**只能由超限额外积分支付**，R2 乙专款专用；运行期按实际环年份/超限年份系数牵制兑现）"));
            list.Add(R(LCommon, "boost_total", "自动（派生行：按实际投入积分数算出的强化生效量；**不入定义 JSON**）"));
            // 设计年份（积分片 c·A3/M6）：额度模型入口——不是耗分项，而是「正常年份积分 + 超限额外积分」的开关。
            list.Add(R(LCommon, "over_absorb_year",
                "超限年份（0 = 没填 = 按这一档上限，满正常年份无超限）：正常年份积分 = 正常年份基数(" + N(NormalYearQuotaBase)
                + ")×T(年)，T(年)=怪物生命倍率×伤害倍率（MonsterScalingRules 同源，默认曲线 0.35/0.15）；"
                + "超限额外积分 = 超限基数(" + N(OverQuotaBase) + ")×档位权重（四档 13/21/31/55÷55，R = 超限年份 ÷ 该档上限，不含体质二段，R≤1 ⇒ 0）；"
                + "超限额外积分只能用来买额外强化项（R2 乙）"));

            // ---- 触发层 ----
            list.Add(R(LTrigger, "duration", "每 " + N(ChannelSecondsPerPoint) + " 秒 +1 分"));
            list.Add(R(LTrigger, "drain_per_sec",
                "扣魂每 " + N(DrainSpiritPerPoint) + " 点/秒 +1；扣血每 " + N(DrainHpPerPoint)
                + " 点/秒 +1；扣体力每 " + N(DrainStaminaPerPoint) + " 点/秒 +1（Q3 拍板；引导维持固定点/秒，Q1）"));
            list.Add(R(LTrigger, "move_policy",
                "放大器（乘引导产分）：锁定 ×" + N(AmplifierLocked) + " / 慢速 ×" + N(AmplifierSlow)));
            list.Add(R(LTrigger, "release_mode", "放大器（乘引导产分）：撑满 ×" + N(AmplifierHoldFull)));
            list.Add(R(LTrigger, "window_time",
                "免费档 " + N(WindowTimeFreeSeconds) + " 秒，每多 " + N(WindowTimeStepSeconds) + " 秒 −"
                + N(WindowTimeCostPerStep)));
            list.Add(R(LTrigger, "window_count", "折入攻击载荷耗分（×触发次数），不另收平价分"));
            list.Add(R(LTrigger, "hit_radius", "每 " + N(HitRadiusStepMeters) + " 米 −" + N(HitRadiusCostPerStep)));
            list.Add(R(LTrigger, "bounce_count", "折入攻击载荷耗分（×（1+弹射数）），不另收平价分"));
            list.Add(R(LTrigger, "bounce_radius", "每 " + N(BounceRadiusStepMeters) + " 米 −" + N(BounceRadiusCostPerStep)));
            list.Add(R(LTrigger, "terrain_mult",
                "免费档 " + N(TerrainMultFreeValue) + " 倍，每多 " + N(TerrainMultStepValue) + " 倍 −"
                + N(TerrainMultCostPerStep)));
            list.Add(R(LTrigger, "window", "每 " + N(ReactiveWindowStepSeconds) + " 秒 −" + N(ReactiveWindowCostPerStep)));
            list.Add(R(LTrigger, "charges", "每 " + N(ReactiveChargesCostPerUse) + " 次 −" + N(ReactiveChargesCostPerUse)));

            // ---- 投送层 ----
            list.Add(R(LProjectile, "speed",
                "免费档 " + N(ProjectileSpeedFree) + "，每多 " + N(ProjectileSpeedStep) + " −"
                + N(ProjectileSpeedCostPerStep)));
            list.Add(R(LProjectile, "hit_radius",
                "免费档 " + N(ProjectileHitRadiusFree) + " 米，每多 " + N(ProjectileHitRadiusStep) + " 米 −"
                + N(ProjectileHitRadiusCostPerStep)));
            list.Add(R(LProjectile, "count",
                "每多 1 发 −" + N(ProjectileCountCostPerShot) + "；散开角自动 (count−1)×12° 上限 180°"));
            list.Add(R(LProjectile, "fall", "开 −" + N(ProjectileFallCost)));
            list.Add(R(LProjectile, "splash_radius",
                "每多 " + N(ProjectileSplashStep) + " 米 −" + N(ProjectileSplashCostPerStep) + "；与 pierce 互斥（红码）"));
            list.Add(R(LProjectile, "pierce", "开 −" + N(ProjectilePierceCost) + "；与 splash_radius 互斥"));
            list.Add(R(LZone, "radius",
                "免费档 " + N(ZoneRadiusFree) + " 米，每多 " + N(ZoneRadiusStep) + " 米 −" + N(ZoneRadiusCostPerStep)));
            list.Add(R(LZone, "duration",
                "免费档 " + N(ZoneDurationFreeSeconds) + " 秒，每多 " + N(ZoneDurationStepSeconds) + " 秒 −"
                + N(ZoneDurationCostPerStep)));
            list.Add(R(LZone, "tick_interval",
                "免费档 " + N(ZoneTickFreeSeconds) + " 秒，每快 " + N(ZoneTickStepSeconds) + " 秒 −"
                + N(ZoneTickCostPerStep)));
            // fix 批 5 · D-16：三行末尾统一追加诚实注记（单源常量；面板 score 列自动带上，meta 表不动）。
            list.Add(R(LZone, "drain_spirit_pct",
                "每 " + N(ZoneSpiritPctPerPoint) + "%/秒 +1 分（Q1 拍板）；三者独立勾选，0=不扣" + ZoneToggleDurationNote));
            list.Add(R(LZone, "drain_hp_pct", "每 " + N(ZoneHpPctPerPoint) + "%/秒 +1 分（Q1 拍板）" + ZoneToggleDurationNote));
            list.Add(R(LZone, "drain_stamina_pct", "每 " + N(ZoneStaminaPctPerPoint) + "%/秒 +1 分（Q1 拍板）" + ZoneToggleDurationNote));
            list.Add(R(LChain, "count",
                "免费档 " + N(ChainCountFreeJumps) + " 跳，每多 " + N(ChainCountStepJumps) + " 跳 −"
                + N(ChainCountCostPerStep)));
            list.Add(R(LChain, "radius",
                "免费档 " + N(ChainRadiusFree) + " 米，每多 " + N(ChainRadiusStep) + " 米 −" + N(ChainRadiusCostPerStep)));

            // ---- 目标层几何（H5 provisional）----
            list.Add(R(LTarget, "radius",
                "免费档 " + N(TargetRadiusFree) + " 米，每多 " + N(TargetRadiusStep) + " 米 −"
                + N(TargetRadiusCostPerStep) + "（积分引擎目标几何费率，provisional）"));
            list.Add(R(LTarget, "length",
                "免费档 " + N(TargetLengthFree) + " 米，每多 " + N(TargetLengthStep) + " 米 −"
                + N(TargetLengthCostPerStep) + "（provisional）"));
            list.Add(R(LTarget, "width",
                "免费档 " + N(TargetWidthFree) + " 米，每多 " + N(TargetWidthStep) + " 米 −"
                + N(TargetWidthCostPerStep) + "（provisional）"));
            list.Add(R(LTarget, "angle",
                "免费档 " + N(TargetAngleFree) + " 度，每多 " + N(TargetAngleStep) + " 度 −"
                + N(TargetAngleCostPerStep) + "（provisional）；缺写张角的前向单体按生效 180 度计 −"
                + N(TargetAngleCostPerStep * ((AimFeedbackRules.FrontSingleDefaultAngleDeg - TargetAngleFree) / TargetAngleStep))));
            // C 平衡批 C4-c/C4-h：range 由「免费」改为阶梯费率行；文案生成式（面板 score 列与 forge-schema 同源）。
            list.Add(R(LTarget, "range",
                "免费档 " + N(TargetRangeFree) + " 米，每多 " + N(TargetRangeStep) + " 米 −"
                + N(TargetRangeCostPerStep) + "（provisional）；缺写或写 0 = 不限距，按 "
                + N(TargetRangeUnlimitedMeters) + " 米折算 −"
                + N(TargetRangeCostPerStep * ((TargetRangeUnlimitedMeters - TargetRangeFree) / TargetRangeStep))));

            // ---- 效果块 ----
            list.Add(R(LDamage, "scale",
                "伤害当量池：瞬发/DoT/赋能/投射物折成当量合计一次计费，免费档 " + N(DamageFreeEquivalent)
                + " 当量，之后每 1.0 当量 −" + N(DamageCostPerEquivalent) + " 分"));
            list.Add(R(LDamage, "stagger", "每 " + N(StaggerCostPerUnit) + ".0 倍 −" + N(StaggerCostPerUnit)));
            list.Add(R(LDamage, "knockback",
                "每 " + N(KnockbackStepMeters) + " 米（= 每 0.2 倍率）−" + N(KnockbackCostPerStep)));
            list.Add(R(LDamage, "hp_threshold",
                "每 " + N(HpThresholdStep * 100f) + "% −" + N(HpThresholdCostPerStep)
                + "（治理帽：单体 " + N(SkillFinisherGovernanceRules.SingleHpThresholdCap * 100f) + "% / 群体 "
                + N(SkillFinisherGovernanceRules.GroupHpThresholdCap * 100f) + "%，群体分类单源 = SkillFinisherGovernanceRules）"));
            list.Add(R(LDot, "scale",
                "每跳倍率×跳数×" + N(DotEquivalentDiscount) + " 折成伤害当量（并入整技能当量池：免费档 "
                + N(DamageFreeEquivalent) + "，之后每 1.0 当量 −" + N(DamageCostPerEquivalent) + " 分）；不设总倍率上限"));
            list.Add(R(LBuff, "value",
                "百分比类 value×duration÷分母；固定值 value÷分母；一次性 value×每次分（分母表 cfg 单源）"));
            list.Add(R(LBuff, "max_stacks",
                "免费档 1 层，每多 1 层 −" + N(BuffStackCostPerExtraLayer) + " 分（层数 §4.3）"));
            list.Add(R(LBuff, SkillParamRules.AttackChargesKey,
                "每 " + N(AttackChargesStep) + " 次 −" + N(AttackChargesCostPerStep) + " 分（Q5 拍板）"));
            // 积分-d 单 1a：duration-based 弹反窗口的独立费率行。
            // **字段名必须是独立键 `parry_window`**：不能用 `duration` 撞 meta 同源锁
            //（`ForgeFieldMetaTable` 的 apply_buff.duration 是手写 score「参与 value 公式」，
            //  一旦费率行占用该键，`SkillForgeIntegralRulesTests.Rates_MetaScoreRuleIsGeneratedFromTheSameTable` 必红）。
            list.Add(R(LBuff, "parry_window",
                "每秒 −" + N(ParryWindowCostPerSecond) + " 分（duration × " + N(ParryWindowCostPerSecond)
                + "；写 attack_charges 时改按一次性 " + N(OneShotDefenseCostPerUse) + " 分/次，不双计）"));
            list.Add(R(LBuff, "on_lethal_heal",
                "随 heal hp% 口径每 " + N(OnLethalHealStepPct) + "% −" + N(OnLethalHealCostPerStep) + "（Q5 拍板）"));
            list.Add(R(LBuff, DeathWardSaveRules.OnLethalCleanseKey,
                "随 cleanse all 封顶 −" + N(OnLethalCleanseAllCap) + "（Q5 拍板）"));
            list.Add(R(LDebuff, "value",
                "slow: value×duration÷" + N(DebuffSlowDenominator) + "；vuln/armor_break: ÷"
                + N(DebuffVulnDenominator) + "；控制型按秒（见 duration）"));
            list.Add(R(LDebuff, "duration",
                "控制型按秒：root −" + N(RootCostPerSecond) + "/秒、stun −" + N(StunCostPerSecond)
                + "/秒、taunt −" + N(TauntCostPerSecond) + "/秒；DR 不打折（全额计价）"));
            list.Add(R(LHeal, "amount",
                "hp 每 " + N(HealHpPerPoint) + " 点 −1 / spirit 每 " + N(HealSpiritPerPoint)
                + " 点 −1 / stamina 每 " + N(HealStaminaPerPoint) + " 点 −1"));
            list.Add(R(LHeal, "ratio",
                "hp 每 " + N(HealHpPctPerPoint) + "% −1 / spirit 每 " + N(HealSpiritPctPerPoint)
                + "% −1 / stamina 每 " + N(HealStaminaPctPerPoint) + "% −1；与 amount 叠加；双 0 兜底 hp 20%"));
            list.Add(R(LCleanse, "count",
                "每清 1 个 −" + N(CleanseCostPerEffect) + "；封顶 all −" + N(CleanseAllCap)
                + " / 其它 −" + N(CleanseScopedCap)));
            list.Add(R(LDash, "distance",
                "免费档 " + N(DashFreeMeters) + " 米，每多 " + N(DashStepMeters) + " 米 −" + N(DashCostPerStep)));
            list.Add(R(LDash, "mode", "step 免费；instant −" + N(DashInstantCost)));
            list.Add(R(LDash, "form",
                "charge −" + N(DashFormMinorCost) + " / shadow_dash −" + N(DashShortTeleportCost)
                + " / swap −" + N(DashFormMinorCost) + " / ally_guard −" + N(DashFormMinorCost)
                + "（其余形态免费）"));
            // 2026-12-22 第 5 批：destination_mode 文案单列费率行（此前错放在 form 行里且只算三类近距）。
            list.Add(R(LDash, "destination_mode",
                "五类近距传送 −" + N(DashShortTeleportCost)
                + "（to_aim_point / to_origin / to_caster / to_throw_mark / behind_target）；plain 固定 −"
                + N(DashPlainCost) + " + 强制引导 10 秒不能移动（自动切触发层，Notes）；none 免费"));
            list.Add(R(LAlly, "ratio", "每 " + N(AllyRatioStepPct) + "% −" + N(AllyRatioCostPerStep)));
            list.Add(R(LAlly, "radius", "每 " + N(AllyRadiusStepMeters) + " 米 −" + N(AllyRadiusCostPerStep)));
            list.Add(R(LAlly, "duration", "每 " + N(AllyDurationStepSeconds) + " 秒 −" + N(AllyDurationCostPerStep)));
            list.Add(R(LRedirect, "ratio", "每 " + N(RedirectRatioStepPct) + "% −" + N(RedirectRatioCostPerStep)));
            list.Add(R(LRedirect, "count", "每个 −" + N(RedirectCountCostPerTarget)));
            list.Add(R(LRedirect, "radius", "每 " + N(RedirectRadiusStepMeters) + " 米 −" + N(RedirectRadiusCostPerStep)));
            list.Add(R(LSummon, "unit", "任意真单位 −" + N(SummonUnitCost) + "（统一价）；空串红码 summon_unit_required"));
            list.Add(R(LSummon, "count", "每多 1 个 −" + N(SummonCountCostPerExtra)));
            list.Add(R(LSummon, "duration", "每多 " + N(SummonDurationStepSeconds) + " 秒 −" + N(SummonDurationCostPerStep)));
            list.Add(R(LTeleport, "destination_mode",
                "近点（to_caster/aim_point/origin）−" + N(TeleportNearCost) + "；地图点 −" + N(TeleportMarkedCost)));
            list.Add(R(LTeleport, "radius", "每 " + N(TeleportRadiusStepMeters) + " 米 −" + N(TeleportRadiusCostPerStep)));
            list.Add(R(LTeleport, "count", "每个 −" + N(TeleportCountCostPerTarget)));

            return list.ToArray();
        }

        private static SkillIntegralRate R(string layer, string field, string text)
        {
            return new SkillIntegralRate(layer, field, text);
        }
    }

    /// <summary>
    /// 积分计价引擎（纯函数、确定性；零 Unity / BepInEx / Harmony 引用）。
    /// <para>唯一计价源：<see cref="SkillForgeBudget"/> 是它的薄壳门面（C2/R4）。</para>
    /// </summary>
    public static class SkillForgeIntegralRules
    {
        /// <summary>
        /// 环上限来源（槽位 → 终点上限米/年）。宿主注入 cfg 实机值（摸底歧义 6）；null = Core 出厂缺省
        /// <see cref="SoulProgression.CapForSlot"/>。Core 进不了测试进程，故这里是**注入点**不是读取点。
        /// </summary>
        public static Func<int, int> SlotCapResolver;

        /// <summary>
        /// 属性分母来源（wire → 分母）。宿主注入 cfg（M2 房主锁）；null = Core 缺省
        /// <see cref="ForgeStatVocabulary"/>。返回 ≤0 / 非有限一律回落 Core 缺省（Sanitize 单源在此）。
        /// </summary>
        public static Func<string, float?> StatDenominatorResolver;

        /// <summary>槽位原始上限（cfg 优先，回落 Core 出厂）。</summary>
        public static int SlotCap(int slot)
        {
            Func<int, int> resolver = SlotCapResolver;
            if (resolver != null)
            {
                int cap = resolver(slot);
                if (cap > 0) return cap;
            }
            return SoulProgression.CapForSlot(slot);
        }

        /// <summary>
        /// 属性分母（Percent/Flat/OneShot 用）；Sanitize：注入值 ≤0 / NaN / ±Inf ⇒ 回落 Core 缺省。
        /// 未知 wire ⇒ 0（不计价）。
        /// </summary>
        public static float Denominator(string wire)
        {
            var entry = FindStat(wire);
            float coreDefault = entry != null && entry.Denominator.HasValue ? entry.Denominator.Value : 0f;
            Func<string, float?> resolver = StatDenominatorResolver;
            if (resolver != null && entry != null)
            {
                float? injected = resolver(wire);
                if (injected.HasValue && float.IsFinite(injected.Value) && injected.Value > 0f) return injected.Value;
            }
            return coreDefault;
        }

        private static ForgeStatEntry FindStat(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return null;
            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Wire, wire, StringComparison.Ordinal)) return all[i];
            }
            return null;
        }

        // ============================================================================================
        // 额度（provisional 结构：基础 + 正常年份 + 超限额外，R2 乙超限分专款专用）
        // ============================================================================================

        /// <summary>
        /// 额度数值来源（cfg 四键：基础分 / 正常年份基数 / 超限基数 / 档位权重缩放；数值配置批 a1 · spec §20 E10）。
        /// <para>2026-12-22 第 5 批「方案 A」：四键全部生效（超限基数 × 档位权重 = 超限额外积分旧四档阶梯）。</para>
        /// <para>宿主注入（读 cfg）；null = Core 缺省 <see cref="SkillIntegralQuotaValues.Defaults"/>。
        /// 返回实例的脏值由 <see cref="SkillIntegralQuotaValues"/> 的 Effective* 读值单源收敛，本层不重复判。</para>
        /// </summary>
        public static Func<SkillIntegralQuotaValues> QuotaResolver;

        /// <summary>当前生效的额度数值（未注入 ⇒ Core 缺省）；脏字段的收敛在 Effective* 读值面。</summary>
        public static SkillIntegralQuotaValues QuotaValues()
        {
            Func<SkillIntegralQuotaValues> resolver = QuotaResolver;
            SkillIntegralQuotaValues injected = resolver != null ? resolver() : null;
            return injected != null ? injected : SkillIntegralQuotaValues.Defaults;
        }

        /// <summary>
        /// 年份额度强度 T(年) = 怪物生命倍率 × 伤害倍率（<see cref="MonsterScalingRules.HpMult"/> × <see cref="MonsterScalingRules.DmgMult"/>，
        /// 两条曲线的默认参 0.35 / 0.15 就是单源；**禁另写 log 公式**）。年 ≤ 10 时两倍率均为 1 ⇒ T = 1。
        /// <para>正常年份积分 = 年度系数 × T(年)；超限额外积分 = 超限基数 × 档位权重（见 <see cref="QuotaBreakdown"/>）。</para>
        /// </summary>
        public static float YearQuotaFactor(int year)
        {
            return MonsterScalingRules.HpMult(year) * MonsterScalingRules.DmgMult(year);
        }

        /// <summary>
        /// 额度拆分：base（基础分）/ year（正常年份）/ over（超限额外）。
        /// <para>2026-12-22 年份额度改造（尘拍板「年份 = 额度，绝对提升」）：
        /// design = designYear &gt; 0 ? designYear : cap；
        /// design ≤ cap ⇒ yearQuota = 年度系数 × T(design)，overQuota = 0；
        /// design &gt; cap ⇒ yearQuota = 年度系数 × T(cap)，overQuota = 超限基数 × 档位权重(design/cap, weightScale)。</para>
        /// <para>2026-12-22 第 5 批（方案 A）：超限额外积分改回旧四档阶梯（<see cref="SkillIntegralRates.OverQuotaWeight"/>：
        /// R = design/cap，≤1.25 ⇒ 13/55·20≈4.73；≤1.55 ⇒ 21/55·20≈7.64；≤1.85 ⇒ 31/55·20≈11.27；更大 ⇒ 20）。</para>
        /// <para><b>超限额外积分独立计入</b>，按**原始槽上限**（不含体质二段）判定是否超限；
        /// 且 R2 乙：它**只能分配给加成项 boost_points**，不能买结构参数（半径/层数/时长占正常积分）。</para>
        /// <para><paramref name="designYear"/> ≤ 0 ⇒ 设计年份 = 槽原始上限（R8 缺省语义：满正常年份无超限，
        /// 内置 1082 全缺省）。</para>
        /// <para>数值配置批 a1（spec §20 E10）：四个数值全读 <see cref="QuotaValues"/>（cfg 注入）；
        /// 未注入时 == 常量 8 / 6.5 / 20 / 权重×1。</para>
        /// </summary>
        public static void QuotaBreakdown(int slot, int designYear, out float baseScore, out float yearQuota, out float overQuota)
        {
            QuotaBreakdown(slot, designYear, QuotaValues(), out baseScore, out yearQuota, out overQuota);
        }

        /// <summary>
        /// 额度拆分（**显式额度实例**重载）：同一公式，但不读 <see cref="QuotaResolver"/>——
        /// 供面板/诊断「算一下如果换成这套预设会怎样」与 xUnit 直测（不碰进程级静态注入点）。
        /// </summary>
        public static void QuotaBreakdown(int slot, int designYear, SkillIntegralQuotaValues quota,
                                          out float baseScore, out float yearQuota, out float overQuota)
        {
            int cap = SlotCap(slot);
            int design = designYear > 0 ? designYear : cap;
            SkillIntegralQuotaValues q = quota != null ? quota : SkillIntegralQuotaValues.Defaults;
            float coeff = q.EffectiveNormalYearQuotaBase;
            baseScore = q.EffectiveBasicScore;
            float tCap = YearQuotaFactor(cap);
            yearQuota = design <= cap ? coeff * YearQuotaFactor(design) : coeff * tCap;
            // 2026-12-22 第 5 批（方案 A）：超限额外分回到「超限基数 × 四档阶梯权重」
            // （R = design/cap；R ≤ 1 时 OverQuotaWeight 恒 0 ⇒ design ≤ cap 天然 overQuota = 0）。
            float ratio = cap > 0 ? (float)design / cap : 1f;
            overQuota = q.EffectiveOverQuotaBase * SkillIntegralRates.OverQuotaWeight(ratio, q.EffectiveOverQuotaWeightScale);
        }

        /// <summary>额度合计（= 基础 + 正常年份 + 超限额外）。</summary>
        public static float Quota(int slot, int designYear)
        {
            float b, y, o;
            QuotaBreakdown(slot, designYear, out b, out y, out o);
            return b + y + o;
        }

        /// <summary>
        /// R2 乙约束：超限额外积分只能分配给加成项（boost_points ≤ OverQuota）。
        /// 返回超出部分（0 = 合规）；b 批接线时由 boost 分配器调用。
        /// </summary>
        public static float OverQuotaOverflow(float boostPoints, float overQuota)
        {
            if (!float.IsFinite(boostPoints) || boostPoints <= 0f) return 0f;
            float cap = float.IsFinite(overQuota) && overQuota > 0f ? overQuota : 0f;
            return boostPoints > cap ? boostPoints - cap : 0f;
        }

        // ============================================================================================
        // 主估值
        // ============================================================================================

        /// <summary>lint 接线用：返回剩余积分（null = 定义空）。</summary>
        public static float? Score(SkillDefV3 def)
        {
            if (def == null) return null;
            return Estimate(def, null).Total;
        }

        /// <summary>完整积分估值。</summary>
        public static SkillIntegralEstimate Estimate(SkillDefV3 def)
        {
            return Estimate(def, null);
        }

        /// <summary>
        /// 载荷组的**纯耗分**（不含额度/产分/折入；递归终点）。供
        /// 原段计划 `SkillSegmentPlanRules.WorstSegmentDamage` / 空放 `SkillEmptyCastRules.FallbackDamageComponent`（两机制均随 R2 删）
        /// / toggle off 取最坏（R4：取最坏 = 耗分取最坏）。中性：def 空或表空 ⇒ 0。
        /// </summary>
        public static float CostComponentWithPayloads(SkillDefV3 def, IReadOnlyList<SkillDefPayloadV3> payloads)
        {
            if (def == null) return 0f;
            return PayloadCostSum(def, payloads) * DeliveryStrengthFactor(def);
        }

        /// <summary>投送强度系数（§31.3）：投射物 ×0.8，其余 ×1.0。</summary>
        public static float DeliveryStrengthFactor(SkillDefV3 def)
        {
            if (def == null) return 1f;
            return def.Delivery == SkillDelivery.Projectile ? SkillIntegralRates.ProjectileStrengthFactor : 1f;
        }

        private static SkillIntegralEstimate Estimate(SkillDefV3 def, IReadOnlyList<SkillDefPayloadV3> payloadsOverride)
        {
            var e = new SkillIntegralEstimate();
            if (def == null) return e;

            // ---- 额度 ----
            float baseScore, yearQuota, overQuota;
            // R8：over_absorb_year > 0 ⇒ 按设计年份算额度；缺省 ⇒ 设计年份 = 槽原始上限（满正常年份无超限）
            // 被动平衡批 3a（审察漏洞 3）：**被动一律按 over_absorb_year=0 算额度** —— 引擎级封死「设计年份」
            // 这条 +20 超限通路（VisibleWhen 只管 meta 渲染器，专家档旧字典编辑器 / JSON 导入都不吃 when）。
            int overAbsorbYear = def.Kind == SkillDefKind.Passive ? 0 : def.OverAbsorbYear;
            QuotaBreakdown(def.Slot, overAbsorbYear, out baseScore, out yearQuota, out overQuota);
            e.BaseQuota = baseScore;
            e.YearQuota = yearQuota;
            e.OverQuota = overQuota;
            e.Quota = baseScore + yearQuota + overQuota;
            e.DesignYear = SkillBoostRules.DesignYear(overAbsorbYear, def.Slot);

            // ---- 产分（代价）----
            // 被动平衡批 3a（审察漏洞 2）：**被动恒 0 产分** —— common 层对被动恒可见（cd / cost_hp / cost_spirit / cost_stamina 都无 when），
            // 而被动运行期根本不施放、不会付这些代价 ⇒ 不封死就是白拿 CreditsOf 产分。
            e.Credits = def.Kind == SkillDefKind.Passive ? 0f : CreditsOf(def);

            // ---- 耗分 ----
            if (def.Kind == SkillDefKind.Passive)
            {
                // 被动只有「属性行耗分」一个分量（PassiveCost）：被动没有施放计划，
                // 几何/投送参数/触发参数/根层代价在运行期全部不存在 ⇒ 一并 0（Cost = PassiveCost 单分量）。
                // payloadsOverride 支（段/空放/关闭载荷最坏探针）对被动无意义（被动无 payloads）⇒ 也按 0。
                e.EffectCost = payloadsOverride == null ? PassiveEffectRates.Cost(def) : 0f;
                e.GeometryCost = 0f;
                e.TriggerCost = 0f;
                e.RootCost = 0f;
            }
            else if (payloadsOverride == null)
            {
                e.EffectCost = EffectivePayloadCost(def);
                // 目标几何 + 投送参数 + **载荷块内 radius**（H5）；开关技的关闭载荷半径取最坏不相加。
                float mainRadiusCost = PayloadRadiusCost(def.Payloads);
                if (def.Toggle != null && def.Toggle.Enabled && def.Toggle.OffPayloads != null && def.Toggle.OffPayloads.Count > 0)
                {
                    float offRadiusCost = PayloadRadiusCost(def.Toggle.OffPayloads);
                    if (offRadiusCost > mainRadiusCost) mainRadiusCost = offRadiusCost;
                }
                e.GeometryCost = GeometryCost(def) + DeliveryParamCost(def) + mainRadiusCost;
                e.TriggerCost = TriggerParamCost(def);
                e.RootCost = RootLayerCost(def);
            }
            else
            {
                // 段/空放/关闭载荷的「最坏」探针：只算该载荷组的效果耗分（其它层不重复计）。
                e.EffectCost = PayloadCostSum(def, payloadsOverride) * DeliveryStrengthFactor(def);
                e.GeometryCost = PayloadRadiusCost(payloadsOverride);
            }
            e.Cost = e.EffectCost + e.GeometryCost + e.TriggerCost + e.RootCost;

            // ---- 加成项（I2 甲/C6）：分配量本身就是耗分，且**只能由超限额外积分支付**（R2 乙 专款专用）----
            // 被动平衡批 3a（审察漏洞 3 第二半）：被动不接受加成项分配（BoostCost 恒 0）——
            // SkillBoostRules.IsActive 不查 Kind，JSON 导入 / 旧字典编辑器可写 boost_points。
            e.BoostCost = def.Kind == SkillDefKind.Passive ? 0f : (SkillBoostRules.IsActive(def) ? def.BoostPoints : 0f);
            e.Cost += e.BoostCost;
            e.StructuralCost = e.Cost - e.BoostCost;
            // 正常积分余额（基础 + 正常年份 + 代价产分）先买结构参数，剩余才是普通积分余额（诊断面）
            float normalOnly = baseScore + yearQuota + e.Credits;
            e.StructuralShortfall = e.StructuralCost > normalOnly ? e.StructuralCost - normalOnly : 0f;
            // R2 乙 专款专用（严口径，与 a 批 OverQuotaOverflow 契约同义：boost_points ≤ 超限额外积分）：
            // 加成项**只能**由超限额外积分支付，普通积分不回流去贴 boost —— 否则「填低设计年份 + 小 boost」
            // 就能绕开「先超限才有多余分」的代价前提，牵制模型前提消失。
            float availableForBoost = overQuota;
            e.BoostOverflow = OverQuotaOverflow(e.BoostCost, availableForBoost);

            // ---- 剩余积分（可负；不 clamp，退役 Math.Max(0) 契约）----
            e.Total = e.Quota + e.Credits - e.Cost;
            e.Threshold = 0f;
            return e;
        }

        // ============================================================================================
        // 产分：引导 / 冷却 / 一次性魂、体、血耗 / 区域扣费 + 风险放大器（C1：乘引导产分，zone 不乘）
        // ============================================================================================

        /// <summary>代价产分合计（已乘风险放大器与载体强度）。</summary>
        public static float CreditsOf(SkillDefV3 def)
        {
            if (def == null) return 0f;
            float credits = 0f;

            // 冷却：每 15 秒 +1
            credits += SanitizeNonNegative(def.Cd) / SkillIntegralRates.CdSecondsPerPoint;
            // 一次性血耗：每 10 点 +1
            credits += SanitizeNonNegative(def.CostHp) / SkillIntegralRates.HpCostPerPoint;
            // 一次性魂力消耗：每 20 点 +1（计价缺口批 P1=(c)：线性无免费档，与 cd/cost_hp 同形）
            credits += SanitizeNonNegative(def.CostSpirit) / SkillIntegralRates.SpiritCostPerPoint;
            // 一次性体力消耗：每 15 点 +1（同上；内置 0/578 命中，仅自定义技生效）
            credits += SanitizeNonNegative(def.CostStamina) / SkillIntegralRates.StaminaCostPerPoint;

            // 引导段（产分 × 放大器 × 载体强度）：时长单源走 ChannelSecondsOf（v4 出料住 delivery_params.duration）
            float channelSeconds = ChannelSecondsOf(def);
            if (channelSeconds > 0f)
            {
                float drainRate = SanitizeNonNegative(def.SpiritDrainPerSec);
                float baseCredits = channelSeconds / SkillIntegralRates.ChannelSecondsPerPoint
                    + DrainRateCredits(SkillResourceKind.Spirit, drainRate) * channelSeconds;
                // 模块组装化批 B5a（规格 §4.3 字面「引导产分 × 载体强度」）：
                // 引导×投射物这两个**不同分量**各乘一次同一个强度常数，不是同一分量双乘：
                //   · 耗分侧 §31.3：`DeliveryStrengthFactor` 乘效果块（载荷＝投射物送出去 ⇒ 单价 ×0.8）；
                //   · 产分侧本行：引导段产分 × 载体强度（同一把 0.8）——引导的时长/扣魂补偿按「投射物载体
                //     比瞬时载体弱」打折结算，否则引导×投射物会白拿一份引导风险的满额产分。
                // 口径只对**引导载体**生效：legacy `delivery=channel_hold`（无载体）的 Delivery 不是 Projectile
                // ⇒ 因子恒 1.0，旧库/旧锁逐位不变；区域/连锁一样不乘。常数单源 = SkillIntegralRates.ProjectileStrengthFactor。
                credits += baseCredits * ChannelAmplifier(def) * DeliveryStrengthFactor(def);
            }

            // 开关技开启期持续消耗（G45 折入）：秒速扣资源 ⇒ 产分（扣什么按 DrainResource）。
            // 上限时长缺省（MaxDuration=0 = 不限）按 1 秒地板——与旧口径同量级，避免「不限」被算成无穷产分。
            if (def.Toggle != null && def.Toggle.Enabled)
            {
                float toggleSeconds = SanitizeNonNegative(def.Toggle.MaxDuration);
                // 1 秒地板：min_on 守卫（默认 0.4s 才可关、1.0s 才退 CD）⇒ 任何 enabled toggle 至少真的存在 1 秒。
                if (toggleSeconds < 1f) toggleSeconds = 1f;
                credits += DrainRateCredits(def.Toggle.DrainResource, def.Toggle.DrainPerSec) * toggleSeconds;
            }

            // 区域扣费（百分比制；不乘放大器——zone 无 move_policy）
            if (def.Delivery == SkillDelivery.PersistentZone)
            {
                // fix 批 5 · D-16（尘拍 ×1）：开关型的持续时间**不提供任何加成**，计秒数恒 1（见 ZoneCreditSeconds）。
                float seconds = ZoneCreditSeconds(def);
                credits += (ZoneRateCredits(Get(def.DeliveryParams, "drain_spirit_pct"), SkillIntegralRates.ZoneSpiritPctPerPoint)
                    + ZoneRateCredits(Get(def.DeliveryParams, "drain_hp_pct"), SkillIntegralRates.ZoneHpPctPerPoint)
                    + ZoneRateCredits(Get(def.DeliveryParams, "drain_stamina_pct"), SkillIntegralRates.ZoneStaminaPctPerPoint))
                    * seconds;
            }

            return credits;
        }

        /// <summary>
        /// 引导时长（秒）单源：**v4 出料先读 `delivery_params.duration`，旧库回落根 `channel.duration`**。
        /// <para>
        /// v4 的时长住 `trigger.duration`，适配器（`ForgeToV3Adapter` 的 channel_hold 支）把它落成
        /// `delivery_params.duration`，**不建根 `channel` 块**（v4 库根 channel 键 0 行）⇒ 旧写法
        /// `def.Channel.Duration` 在适配器出料里恒 0，引导段产分被算成 0（工坊积分显示 bug，批 B1 修正）。
        /// 读法与引导 desc 同口径（`SkillForgeDescription` 的 ChannelHold 支已按本规则读，本片补齐积分侧）。
        /// </para>
        /// <para>
        /// 只在 <see cref="SkillDelivery.ChannelHold"/> 上读 `delivery_params.duration`：`persistent_zone` 的
        /// `duration` 是区域存在时长（与 <see cref="ZoneDurationSeconds"/> 同一把键），不分形态就看它，
        /// 会给区域技凭空产一份引导分。旧库归档与旧锁构造的根 `channel.duration` 继续走回退，行为逐位不变。
        /// </para>
        /// </summary>
        private static float ChannelSecondsOf(SkillDefV3 def)
        {
            // 模块组装化批 B2：引导 = 触发层 ⇒ 判据走 SkillChannelCarrierRules（legacy `delivery=channel_hold`
            // 与「载体 + channel_hold=1 修饰键」两形都算引导）。否则引导×投射物的引导段产分会恒 0。
            if (SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams))
            {
                float seconds = SanitizeNonNegative(ParseNumber(Get(def.DeliveryParams, "duration")));
                if (seconds > 0f) return seconds;
            }
            return SanitizeNonNegative(def.Channel != null ? def.Channel.Duration : 0f);
        }

        /// <summary>
        /// 模块组装化批 B2：引导×投射物的**总波数**（含终段）—— `floor(duration / tick) + 1`。
        /// <para>为何要终段 +1：引导结束（OnRelease）还会补一发终段脉冲（`DdPrimitiveChannel.OnRelease`
        /// 同口径调 `ExecutePulseWith`）⇒ 实际齐射次数比重数多一。tick 缺省单源 =
        /// <see cref="SkillChannelCarrierRules.ChannelTickDefaultSeconds"/>（与运行期 InitFromPlan 同一个常量）。
        /// </para>
        /// <para>只对**引导载体**有意义：普通投射物/区域/连锁都不走本函数（调用点在 DeliveryParamCost 的
        /// projectile 分支里且带引导门）⇒ 现有投射物技能的分逐位不变。</para>
        /// </summary>
        public static float ChannelVolleyCount(SkillDefV3 def)
        {
            if (def == null) return 1f;
            float duration = ChannelSecondsOf(def);
            if (duration <= 0f) return 1f;
            float tick = SanitizeNonNegative(ParseNumber(Get(def.DeliveryParams, "interval")));
            if (tick <= 0f) tick = SkillChannelCarrierRules.ChannelTickDefaultSeconds;
            float volleys = (float)Math.Floor(duration / tick) + 1f;
            return volleys > 0f ? volleys : 1f;
        }

        /// <summary>
        /// 引导移动策略单源：**`delivery_params.lock_move` 优先**（v4 出料；0 = 自由 / 1 = 锁死），
        /// 根 `channel.move_policy` 回退（旧库仍合法；`slow` 只有根键能表达）。
        /// </summary>
        /// <remarks>
        /// 适配器只对 free 落 `lock_move=0`（locked 是 v3 缺省、不落键）⇒「键不在」= 锁死。
        /// 键值解析失败按锁死处理（宁可给设计者算贵，不白送风险折扣）。
        /// </remarks>
        private static string ChannelMovePolicyOf(SkillDefV3 def)
        {
            string lockMove = Get(def.DeliveryParams, "lock_move");
            if (!string.IsNullOrEmpty(lockMove))
            {
                float flag;
                if (SkillParamSyntax.TryParseNumber(lockMove, out flag)) return flag > 0f ? "locked" : "free";
            }
            if (def.Channel != null && !string.IsNullOrEmpty(def.Channel.MovePolicy)) return def.Channel.MovePolicy;
            return "locked";
        }

        /// <summary>引导风险放大器（C1/M8）：撑满 ×1.5 · 不能移动 ×1.5 · 慢速 ×1.2，相乘叠加。</summary>
        public static float ChannelAmplifier(SkillDefV3 def)
        {
            if (def == null) return 1f;
            float amp = 1f;
            string policy = ChannelMovePolicyOf(def);
            if (string.Equals(policy, "locked", StringComparison.Ordinal)) amp *= SkillIntegralRates.AmplifierLocked;
            else if (string.Equals(policy, "slow", StringComparison.Ordinal)) amp *= SkillIntegralRates.AmplifierSlow;
            // 释放时机只有根 channel.release_mode 一把键（适配器不落 delivery_params）⇒ 保留根读。
            string releaseMode = def.Channel != null ? def.Channel.ReleaseMode : null;
            if (string.Equals(releaseMode, "on_complete", StringComparison.Ordinal)) amp *= SkillIntegralRates.AmplifierHoldFull;
            return amp;
        }

        /// <summary>某种资源的引导持续消耗「每秒产分」（扣魂 5 点/秒 +1 / 扣血 2 / 扣体力 3）。</summary>
        public static float DrainRateCredits(SkillResourceKind resource, float drainPerSecond)
        {
            float per = SanitizeNonNegative(drainPerSecond);
            switch (resource)
            {
                case SkillResourceKind.Hp: return per / SkillIntegralRates.DrainHpPerPoint;
                case SkillResourceKind.Stamina: return per / SkillIntegralRates.DrainStaminaPerPoint;
                default: return per / SkillIntegralRates.DrainSpiritPerPoint;
            }
        }

        private static float ZoneRateCredits(string raw, float pctPerPoint)
        {
            float pct = SanitizeNonNegative(ParseNumber(raw));
            return pct / pctPerPoint;
        }

        private static float ZoneDurationSeconds(SkillDefV3 def)
        {
            float seconds = SanitizeNonNegative(ParseNumber(Get(def.DeliveryParams, "duration")));
            return seconds > 0f ? seconds : SkillIntegralRates.ZoneUnlimitedDurationSeconds;
        }

        /// <summary>
        /// fix 批 5 · D-16（尘拍 ×1）：区域扣租的**计秒数**。
        /// <para>开关型（<see cref="SkillParamRules.IsToggleZoneOn"/>）⇒ <b>恒 1 秒</b>：玩家能随时开关，
        /// 按秒给产分等于让「开了又关」规避持续时间风险，比不可开关的领域更划算（尘原话）；
        /// 非开关型 ⇒ 照旧 <see cref="ZoneDurationSeconds"/>（含缺省 0 ⇒ 60 秒无限档）。</para>
        /// <para>判据单源：**只**走 <see cref="SkillParamRules.IsToggleZoneOn"/>，禁在本文件另写
        /// <c>def.Toggle.Enabled || toggle_origin</c> 的第二份判据体（审察 B-8）。耗分侧
        /// （<see cref="DeliveryParamCost"/> 的 duration 档）**逐字不改** ⇒ 开关型变成「产分×1 但耗分照旧」。</para>
        /// </summary>
        private static float ZoneCreditSeconds(SkillDefV3 def)
        {
            if (SkillParamRules.IsToggleZoneOn(def)) return 1f;
            return ZoneDurationSeconds(def);
        }

        // ============================================================================================
        // 耗分：效果块（11 块全参数）
        // ============================================================================================

        /// <summary>
        /// 伤害当量 → 耗分（单源）：整技能各伤害通道 D 合计后只过一次免费档——
        /// 前 <see cref="SkillIntegralRates.DamageFreeEquivalent"/> 当量免费，之后每 1.0 当量 −
        /// <see cref="SkillIntegralRates.DamageCostPerEquivalent"/> 分。
        /// </summary>
        public static float DamageEquivalentCost(float equivalent)
        {
            float over = equivalent - SkillIntegralRates.DamageFreeEquivalent;
            if (!float.IsFinite(over) || over <= 0f) return 0f;
            float cost = over * SkillIntegralRates.DamageCostPerEquivalent;
            return float.IsFinite(cost) && cost > 0f ? cost : 0f;
        }

        /// <summary>
        /// 把一个载荷组的各通道折成「伤害当量 D」与「固定项耗分」：
        /// · 伤害当量：damage = scale（含根 dmg_scale）；dot = 每跳倍率×跳数×0.9；launch_projectile = scale×shots；
        /// · 固定项：非伤害块（走 <see cref="PayloadCost"/> 原口径不动）+ 伤害块附加项（削韧/击退）。
        /// <para>本函数是主载荷 / CostComponentWithPayloads / toggle-off 取最坏 / payloadsOverride / empower 折入的共同口径。</para>
        /// </summary>
        private static void EvaluatePayloads(
            SkillDefV3 def,
            IReadOnlyList<SkillDefPayloadV3> payloads,
            out float equivalent,
            out float fixedCost)
        {
            equivalent = 0f;
            fixedCost = 0f;
            if (payloads == null) return;
            for (int i = 0; i < payloads.Count; i++)
            {
                var p = payloads[i];
                if (p == null || p.Params == null) continue;
                if (p.Kind == SkillPayloadKind.Damage)
                {
                    equivalent += DamageEffectiveScale(def, p.Params);
                    fixedCost += DamageExtraCost(p.Params);
                    continue;
                }
                if (p.Kind == SkillPayloadKind.Dot)
                {
                    equivalent += DotBlockEquivalent(def, p.Params);
                    continue;
                }
                if (p.Kind == SkillPayloadKind.LaunchProjectile)
                {
                    equivalent += LaunchProjectileEquivalent(def, p.Params);
                    continue;
                }
                float block = PayloadCost(def, p);
                if (float.IsFinite(block) && block > 0f) fixedCost += block;
            }
        }

        private static float EffectivePayloadCost(SkillDefV3 def)
        {
            float equivalent, fixedCost;
            EvaluatePayloads(def, def.Payloads, out equivalent, out fixedCost);

            // 积分-d 单 1b（§5 残留②）：处决窗口必须**随单发进折入乘区**，不能只在末尾加一次。
            // 语义：窗口是「每一次合格攻击」的放大/斩杀开关 ⇒ 多触发技的每一次触发都吃到窗口的收益。
            // 单发力竭技能（无 empower）乘区因子 1。
            int windowMult = 1;

            // 触发层折入：empower 攻击载荷的伤害当量 × (1+弹射) × 触发次数（H6 防双计）。
            // 新口径：先乘进当量再**整技能只过一次免费档**（旧版每次触发各自吃一次免费档 ⇒ ≤1.0 载荷白送）。
            if (def.Delivery == SkillDelivery.Empower && def.Empower != null && def.Empower.AttackPayload != null)
            {
                int triggers = SkillEmpowerRules.BudgetTriggerCount(def.Empower);
                int bounceCount = SkillBounceRules.SanitizeCount(def.Empower.BounceCount);
                float bounceRadius = SkillBounceRules.SanitizeRadius(def.Empower.BounceRadius);
                int bounceTargets = SkillBounceRules.IsBounceActive(bounceCount, bounceRadius) ? bounceCount : 0;
                if (triggers > 0)
                {
                    float attackEq, attackFixed;
                    EvaluatePayloads(def, new[] { def.Empower.AttackPayload }, out attackEq, out attackFixed);
                    int fold = (1 + bounceTargets) * triggers;
                    equivalent += attackEq * fold;
                    fixedCost += attackFixed * fold;
                    windowMult = fold;
                }
            }

            // 开关技关闭载荷：取最坏（不相加）——先各自按自身当量池算载荷分量，取大者，
            // 再由同一处决窗口/投送强度系数统一结算（off 组不另吃第二份窗口）。
            if (def.Toggle != null && def.Toggle.Enabled && def.Toggle.OffPayloads != null && def.Toggle.OffPayloads.Count > 0)
            {
                float offEq, offFixed;
                EvaluatePayloads(def, def.Toggle.OffPayloads, out offEq, out offFixed);
                float mainCost = DamageEquivalentCost(equivalent) + fixedCost;
                float offCost = DamageEquivalentCost(offEq) + offFixed;
                if (offCost > mainCost)
                {
                    equivalent = offEq;
                    fixedCost = offFixed;
                }
            }

            // 处决窗口（标准分批 spec §22 H2）：技能级一次性计入，与 damage 块个数无关。
            // 峰值倍率折成**伤害当量增量**并入同一当量池（共享一次免费档）；阈值费属固定项。
            // 折入语义（windowMult）：empower 时随每一次触发（× (1+弹射) × 触发次数）同乘，单发技能因子 1。
            float windowEq, windowFixed;
            FinisherWindowParts(def, out windowEq, out windowFixed);
            equivalent += windowEq * windowMult;
            fixedCost += windowFixed * windowMult;

            float cost = DamageEquivalentCost(equivalent) + fixedCost;
            return cost * DeliveryStrengthFactor(def);
        }

        private static float PayloadCostSum(SkillDefV3 def, IReadOnlyList<SkillDefPayloadV3> payloads)
        {
            float equivalent, fixedCost;
            EvaluatePayloads(def, payloads, out equivalent, out fixedCost);
            return DamageEquivalentCost(equivalent) + fixedCost;
        }

        /// <summary>
        /// 单块耗分（11 块全参数）。
        /// <para>被动平衡批 3b（H8 退役，仿 G28 只记账不拒）：H8 时代把被动称作「免费容器」的注释已不成立 ——
        /// 自批 3a 起被动走 <see cref="PassiveEffectRates.Cost"/>（属性行计耗分），本方法只服务**主动**的载荷块；
        /// 被动无 payloads ⇒ 在本方法里自然 0，不是免费政策而是「无块可计」。
        /// 历史 H8 裁决（被动不受技能位数量以外的限制）因此降级为「被动按属性行计费、仍然免几何/触发/施放代价」。</para>
        /// </summary>
        public static float PayloadCost(SkillDefV3 def, SkillDefPayloadV3 p)
        {
            if (p == null || p.Params == null) return 0f;
            Dictionary<string, string> map = p.Params;
            switch (p.Kind)
            {
                case SkillPayloadKind.Damage:
                    return DamageBlockCost(def, map);
                case SkillPayloadKind.Dot:
                    return DotBlockCost(def, map); // 单块口径：单块当量套一次 DamageEquivalentCost（与 damage 块同尺）
                case SkillPayloadKind.ApplyBuff:
                    return BuffBlockCost(map);
                case SkillPayloadKind.ApplyDebuff:
                    return DebuffBlockCost(map);
                case SkillPayloadKind.HealResource:
                    return HealBlockCost(map);
                case SkillPayloadKind.Cleanse:
                    return CleanseBlockCost(map);
                case SkillPayloadKind.LaunchProjectile:
                    return LaunchProjectileCost(def, map);
                case SkillPayloadKind.DamageRedirect:
                    return RedirectBlockCost(map);
                case SkillPayloadKind.Summon:
                    return SummonBlockCost(map);
                case SkillPayloadKind.TeleportTargets:
                    return TeleportTargetsCost(map);
                case SkillPayloadKind.AllyDamageShare:
                    return AllyShareBlockCost(map);
                case SkillPayloadKind.AirJump:
                    return 0f; // 机动 QoL：多段跳魂耗是代价不是收益（H9 显式免费登记）
                case SkillPayloadKind.FootPlatform:
                    return 0f; // 机动 QoL：显式免费（H9）
                case SkillPayloadKind.SetCooldownOrFlag:
                    if (CraftAutomationRules.TryParseFlag(Get(map, "flag"), out _)) return 0f; // craft 族：独特技 20 口径豁免
                    return 0f;
                default:
                    return 0f; // BreakTerrain 等：块内无收益参数
            }
        }

        // ---- damage ----
        /// <summary>
        /// 单个 damage 块耗分（**只算块自身强度**：倍率 + 削韧 + 击退）。
        /// <para>处决窗口（execute 倍率 + 处决线）**不在这里计**：标准分批 spec §22 H2 把窗口耗分提到
        /// 技能级一次性计入 <see cref="FinisherWindowParts"/>，防「自定义多 damage 块 + 窗口」双计。
        /// 适配器出料侧 execute 块 scale 已钉 "1"、execute/hp_threshold 两键已剥（ForgeToV3Adapter），
        /// 所以块内不再有处决语义可读 —— 第二份判据已无从产生。</para>
        /// </summary>
        private static float DamageBlockCost(SkillDefV3 def, Dictionary<string, string> map)
        {
            // R1：根 dmg_scale≠1 按块内 scale 同费率计（legacy 单源；新设计根=1 隐藏故无双收）。
            float effective = DamageEffectiveScale(def, map);
            float cost = DamageEquivalentCost(effective);
            cost += DamageExtraCost(map);
            return cost;
        }

        /// <summary>
        /// 单个 damage 块的有效倍率（块内 scale × 根倍率）。
        /// <para>D24（推荐 A）：缺键 / 0 / 负值与运行期 <see cref="SkillPayloadScaleRules.ComputePayloadCoeff"/> 同口径
        /// 回退 <b>1.0</b>（<c>ExecuteDamage</c> 的 fallbackScale=1f；运行期 <c>payloadScale &gt; 0 ? payloadScale : fallback</c>）——
        /// 旧版缺键按 0 计 ⇒ 0 分白嫖满倍率伤害。</para>
        /// </summary>
        private static float DamageEffectiveScale(SkillDefV3 def, Dictionary<string, string> map)
        {
            float raw = ParseNumber(Get(map, "scale"));
            float scale = float.IsFinite(raw) && raw > 0f ? raw : 1f;
            return scale * RootDamageScale(def);
        }

        /// <summary>damage 块的附加项耗分（削韧 + 击退；逐块合计，与免费档聚合无关）。</summary>
        private static float DamageExtraCost(Dictionary<string, string> map)
        {
            float cost = SanitizeNonNegative(ParseNumber(Get(map, "stagger"))) * SkillIntegralRates.StaggerCostPerUnit;
            cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "knockback"))), 0f,
                SkillIntegralRates.KnockbackStepMeters, SkillIntegralRates.KnockbackCostPerStep);
            return cost;
        }

        /// <summary>
        /// 处决窗口的两部分耗分（标准分批 spec §22 H2「技能级一次性」）：<see cref="SkillDefV3.FinisherWindow"/> 的
        /// <c>Enabled + Execute</c> 为真时**整技能只计一次**，与 damage 块个数无关。
        /// <para><b>为什么技能级</b>：适配器把 execute 语义收成技能级窗口（payload 侧 execute/hp_threshold 已剥、
        /// scale 钉 1）；若挂在块内，自定义「3 个 damage 块 + 1 窗口」会被计 3 次，而「窗口 + 无 damage 块」
        /// （W05_A02a 原形：marker 块不出伤）会被漏计。技能级单锚两头都堵。</para>
        /// <para><b>禁第二份公式</b>：峰值倍率经 <see cref="FinisherPeakFactor"/>（= <c>SkillFinisherRules.MaxPossibleFactor</c>
        /// 单源，[1,3] 钳）折成**伤害当量增量** <c>base×(peak−1)</c>，并入整技能伤害当量池（与各通道共享一次免费档，
        /// 不再单开一份差量阶梯）；处决线经 <see cref="SkillFinisherGovernanceRules.PricedThreshold"/>
        /// （治理帽封顶，群体 0.1 / 单体 0.3 单源）+ <see cref="SkillIntegralRates.HpThresholdStep"/> 同费率（固定项）。
        /// 即死算术单源 <see cref="SkillFinisherRules"/> 一字不动（本函数只读窗口参数，不重写血量公式）。</para>
        /// </summary>
        private static void FinisherWindowParts(SkillDefV3 def, out float equivalentDelta, out float fixedCost)
        {
            equivalentDelta = 0f;
            fixedCost = 0f;
            if (def == null || def.FinisherWindow == null) return;
            var w = def.FinisherWindow;
            if (!w.Enabled || !w.Execute) return;
            float baseScale = MaxDamageBlockScale(def);
            float peak = FinisherPeakFactor(def);
            equivalentDelta = SanitizeNonNegative(baseScale * (peak - 1f));
            fixedCost = TieredCost(SkillFinisherGovernanceRules.PricedThreshold(def, SanitizeNonNegative(w.HpThreshold), SkillGovernanceRules.RuntimeLimits), 0f,
                SkillIntegralRates.HpThresholdStep, SkillIntegralRates.HpThresholdCostPerStep);
        }

        /// <summary>
        /// 本技能**块内**伤害倍率的代表值（处决倍率折入的基准）：取各伤害载荷块
        /// <c>scale × 根倍率</c> 的最大值。
        ///
        /// <para>扫面（积分-d 单 1b §5 残留①/R7）：<see cref="SkillPayloadKind.Damage"/> **与**
        /// <see cref="SkillPayloadKind.LaunchProjectile"/>（纯 launch + 处决窗口的技也要有峰值基准，
        /// 旧版只扫 Damage ⇒ 低估到根倍率），并**额外含** <see cref="SkillDefEmpowerV3.AttackPayload"/>
        /// 里的同两类块（自定义 empower+launch+execute 的窗口折入否则仍漏；内置零影响已实扫）。</para>
        ///
        /// <para>无任何可用块（或全部 ≤0）⇒ 回落 <see cref="RootDamageScale"/>（根 ≤0 时为 1，与块内计费同口径）。</para>
        /// </summary>
        private static float MaxDamageBlockScale(SkillDefV3 def)
        {
            float best = 0f;
            if (def != null && def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    best = MaxOfBlockScale(def, def.Payloads[i], best);
                }
            }
            if (def != null && def.Empower != null && def.Empower.AttackPayload != null)
            {
                best = MaxOfBlockScale(def, def.Empower.AttackPayload, best);
            }
            if (best > 0f) return best;
            return RootDamageScale(def);
        }

        /// <summary>单块对峰值基准的贡献（只认 damage / launch_projectile；其它 kind 不参与）。</summary>
        private static float MaxOfBlockScale(SkillDefV3 def, SkillDefPayloadV3 p, float best)
        {
            if (p == null || p.Params == null) return best;
            if (p.Kind != SkillPayloadKind.Damage && p.Kind != SkillPayloadKind.LaunchProjectile) return best;
            float block = SanitizeNonNegative(ParseNumber(Get(p.Params, "scale"))) * RootDamageScale(def);
            return block > best ? block : best;
        }

        private static float RootDamageScale(SkillDefV3 def)
        {
            if (def == null) return 1f;
            float scale = def.DmgScale;
            return float.IsFinite(scale) && scale > 0f ? scale : 1f;
        }

        private static float FinisherPeakFactor(SkillDefV3 def)
        {
            if (def == null || def.FinisherWindow == null) return 1f;
            var w = def.FinisherWindow;
            return SkillFinisherRules.MaxPossibleFactor(new SkillFinisherConfig(w.Enabled, w.Trigger, w.HpThreshold, w.Multiplier));
        }

        // ---- dot ----
        /// <summary>DoT 的伤害当量：每跳倍率（含根 dmg_scale）× 跳数 × 0.9（DOT 九折）。</summary>
        private static float DotBlockEquivalent(SkillDefV3 def, Dictionary<string, string> map)
        {
            // D24（推荐 A）：缺键 / 0 / 负值与运行期 ExecuteDot 同口径回退 DefaultDotTickScale(0.35)
            //（SkillPrimitiveRules.cs 单源；旧版缺键按 0 ⇒ 0 分白嫖 0.35×跳数 真伤害）。
            float raw = ParseNumber(Get(map, "scale"));
            float scale = (float.IsFinite(raw) && raw > 0f ? raw : SkillPayloadScaleRules.DefaultDotTickScale) * RootDamageScale(def);
            float total = scale * DotTicks(map);
            float eq = total * SkillIntegralRates.DotEquivalentDiscount;
            return float.IsFinite(eq) && eq > 0f ? eq : 0f;
        }

        /// <summary>单块 DoT 耗分（公开 <see cref="PayloadCost"/> 口径）：单块当量套一次 <see cref="DamageEquivalentCost"/>。</summary>
        private static float DotBlockCost(SkillDefV3 def, Dictionary<string, string> map)
        {
            return DamageEquivalentCost(DotBlockEquivalent(def, map));
        }

        /// <summary>
        /// apply_debuff:stat=dot（M12）——**非伤害块走原 PayloadCost 不动**：
        /// 按旧口径 总倍率(scale×跳数) × 4 线性计价（不享当量池免费档/九折，也不并入整技能当量池）。
        /// </summary>
        private static float DebuffDotCost(Dictionary<string, string> map)
        {
            float raw = ParseNumber(Get(map, "scale"));
            float scale = float.IsFinite(raw) && raw > 0f ? raw : SkillPayloadScaleRules.DefaultDotTickScale;
            float total = scale * DotTicks(map);
            // 语义独立常量（非伤害块不定价，不吃当量池免费档/九折）：与 DamageCostPerEquivalent 同值是巧合、非同一语义。
            return total * SkillIntegralRates.DebuffDotCostPerTotalMultiplier;
        }

        /// <summary>DoT 跳数：interval 缺省 1 秒；duration ≤0 ⇒ 60 秒折算（M12）。</summary>
        private static float DotTicks(Dictionary<string, string> map)
        {
            float interval = ParseNumber(Get(map, "interval"));
            if (!(interval > 0f) || !float.IsFinite(interval)) interval = SkillIntegralRates.DotDefaultTickIntervalSeconds;
            float duration = ParseNumber(Get(map, "duration"));
            if (!(duration > 0f)) duration = SkillIntegralRates.DotUnlimitedDurationSeconds;
            float ticks = duration / interval;
            return float.IsFinite(ticks) && ticks > 0f ? ticks : 0f;
        }

        // ---- apply_buff ----
        private static float BuffBlockCost(Dictionary<string, string> map)
        {
            string stat = Get(map, "stat");
            float rawValue = ParseNumber(Get(map, "value"));
            float duration = SanitizeNonNegative(ParseNumber(Get(map, "duration")));
            // 主属性 + 副属性 stat2/value2（2026-12-22 第 3 批：补齐「标了价却没收费」——
            // stat2 按与主属性同一套公式再算一遍，duration 共用；块级字段下面只收一次）。
            // 2026-12-22 审核 m1：副属性**不做缺值回落**（与运行期 ExecuteApplyBuff 的 val2 = p.Value2 同口径）——
            // 主属性 value 缺键/写 0 运行期回落 10（parry → 1）是真实强度；副属性运行期不回退（面板自动补的 value2="0"
            // 就是「没给副属性数值」，运行期 val2=0 等于没加）⇒ 计价也不得凭空按 10 收。
            float cost = BuffStatCost(map, stat, rawValue, duration, true);
            string stat2 = Get(map, "stat2");
            if (!string.IsNullOrEmpty(stat2))
            {
                float rawValue2 = ParseNumber(Get(map, "value2"));
                cost += BuffStatCost(map, stat2, rawValue2, duration, false);
            }

            // 层数：首层免费，每多 1 层 −3（§4.3）
            float stacks = ParseNumber(Get(map, "max_stacks"));
            if (float.IsFinite(stacks) && stacks > 1f)
            {
                cost += (stacks - 1f) * SkillIntegralRates.BuffStackCostPerExtraLayer;
            }
            // 次数：每 2 次 −1（Q5）
            cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, SkillParamRules.AttackChargesKey))), 0f,
                SkillIntegralRates.AttackChargesStep, SkillIntegralRates.AttackChargesCostPerStep);
            // on_lethal 回血：每 10% −1
            cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, DeathWardSaveRules.OnLethalHealPctKey))), 0f,
                SkillIntegralRates.OnLethalHealStepPct, SkillIntegralRates.OnLethalHealCostPerStep);
            // on_lethal 清负面：all 封顶 −3 / 其余 −1
            string cleanse = Get(map, DeathWardSaveRules.OnLethalCleanseKey);
            if (!string.IsNullOrEmpty(cleanse) && !string.Equals(cleanse, "none", StringComparison.Ordinal))
            {
                cost += string.Equals(cleanse, "all", StringComparison.Ordinal)
                    ? SkillIntegralRates.OnLethalCleanseAllCap
                    : SkillIntegralRates.OnLethalCleansePartial;
            }
            return cost;
        }

        /// <summary>
        /// 单条属性（主 stat 或副 stat2）的计价：百分比类 value×duration÷分母；固定值 value ÷ 分母；
        /// 一次性 value×每次分（parry 窗口特例：duration>0 且无 attack_charges 时整体替换为 duration×2.5）；
        /// Selector 恒 0；Unpriced 走 UnpricedStatCost（现仅弃用键 block_stun，显式免费 0）。副属性入参（map/stat/rawValue）与主属性同形，duration 共用。
        /// <para><paramref name="isMainStat"/> 区分主/副属性的**回退口径**：
        /// 主属性 value 缺键 / 写 0 ⇒ 回退 10（parry → 1），与运行期 <c>ExecuteApplyBuff</c> 的
        /// <c>val = p.Value != 0 ? p.Value : (Parry ? 1 : 10)</c> 同口径；
        /// 副属性运行期是 <c>val2 = p.Value2</c>（**不回退**）⇒ 计价也不回退：value2 缺键 / 写 0 ⇒ 按 0 计（百分比/固定值类得 0 分），
        /// 与「收了费却没生效」对齐。</para>
        /// </summary>
        private static float BuffStatCost(Dictionary<string, string> map, string stat, float rawValue, float duration, bool isMainStat)
        {
            var entry = FindStat(stat);
            // D24（推荐 A）：**主属性** value 缺键 / 写 0 ⇒ 与运行期 ExecuteApplyBuff 同口径回退 10（parry → 1）。
            // 负值维持原口径（SanitizeNonNegative→0；A2「负值按 |value| 计」未批，内置 5 块减耗 buff 不受影响）。
            // OneShot 分支（hit_immune/death_ward/parry）不吃此回退（内置 W18_A08a hit_immune 缺 value 仍按原 3 分）。
            // 副属性不回退（2026-12-22 审核 m1：运行期 val2 不回退）——缺键/0 维持 0，不得凭空按 10 收。
            float fallbackValue = string.Equals(stat, "parry", StringComparison.Ordinal) ? 1f : 10f;
            float value = (isMainStat && rawValue == 0f) ? fallbackValue : rawValue;
            float cost = 0f;

            if (entry != null)
            {
                switch (entry.Pricing)
                {
                    case ForgeStatPricing.Percent:
                        cost += SanitizeNonNegative(value) * BuffDuration(duration) / SafeDenominator(stat, entry);
                        break;
                    case ForgeStatPricing.Flat:
                        // 2026-12-22 第 3 批：固定值改 value ÷ 分母（去掉旧 ×5 折算因子，固定值类贵 5 倍）。
                        cost += SanitizeNonNegative(value) / SafeDenominator(stat, entry);
                        break;
                    case ForgeStatPricing.OneShot:
                        // 积分-d 单 1a（R3）：duration-based parry 的前置判定落在这里（map 在手）——
                        // `OneShotStatCost(stat,value)` 的签名拿不到 duration/charges，标入该层会把口径拆成两处。
                        // 判据：stat=parry && duration>0 && **无** attack_charges ⇒ 耗分 = duration × 2.5，
                        // **整体替换**一次性 3×次数（禁叠加；次数费由下方 TieredCost 独立计，两路互斥不双计）。
                        // R5（∞兜底）：duration 走 `SanitizeNonNegative(ParseNumber(...))`——
                        // 定义面 `SkillParamSyntax.TryParseNumber` 已拒 NaN/∞（实读 :883-889），
                        // 非有限/非正一律归 0 ⇒ 本支不进，落回原 OneShot 口径（与运行期默认时长同侧）；
                        // 这一“不可达”本身由测试锁住（`SkillIntegralDBatchLocksTests` 的非有限 duration 用例）。
                        if (string.Equals(stat, "parry", StringComparison.Ordinal)
                            && duration > 0f
                            && SanitizeNonNegative(ParseNumber(Get(map, SkillParamRules.AttackChargesKey))) <= 0f)
                        {
                            cost += duration * SkillIntegralRates.ParryWindowCostPerSecond;
                        }
                        else
                        {
                            // OneShot 用原始值：缺 value 时沿用既有 uses=1（3 分）口径，不把缺键放大成 10 次。
                            cost += OneShotStatCost(stat, rawValue);
                        }
                        break;
                    case ForgeStatPricing.Selector:
                        cost += 0f;
                        break;
                    default:
                        cost += UnpricedStatCost(stat, value);
                        break;
                }
            }
            else
            {
                cost += UnpricedStatCost(stat, value);
            }
            return cost;
        }

        private static float BuffDuration(float duration)
        {
            return duration > 0f ? duration : SkillIntegralRates.BuffDurationFloorSeconds;
        }

        private static float SafeDenominator(string stat, ForgeStatEntry entry)
        {
            float d = Denominator(stat);
            if (float.IsFinite(d) && d > 0f) return d;
            return entry != null && entry.Denominator.HasValue && entry.Denominator.Value > 0f
                ? entry.Denominator.Value
                : 1f;
        }

        /// <summary>一次性类（death_ward / hit_immune / parry）：每次 −3 分 × 次数（缺省 1）。</summary>
        private static float OneShotStatCost(string stat, float value)
        {
            // death_ward / hit_immune 走 attack_charges 层数（上面已按每 2 次 −1 计次数费）；
            // 这里按「每次 −3」计一次性防御等价。value 不参与（词表 OneShot 的 denominator 即每次分）。
            float perUse = SkillIntegralRates.OneShotDefenseCostPerUse;
            float uses = 1f;
            if (float.IsFinite(value) && value > 0f && value <= 20f) uses = value;
            return perUse * uses;
        }

        /// <summary>
        /// 未计价类显式免费 0：词表现存唯一 Unpriced = 弃用键 block_stun（W18 已迁 stun 载荷，由 apply_debuff 计价）；
        /// 未登记 stat 同样不计价。
        /// <para>4 条转正属性（hit_slow_pct / attack_pct / knockback_immune / damage_taken_flat）已走
        /// <see cref="BuffStatCost"/> 的 Percent / OneShot / Flat 标准分支，不再落入本方法。</para>
        /// </summary>
        private static float UnpricedStatCost(string stat, float value)
        {
            if (string.Equals(stat, SkillReactiveRules.BlockStunKey, StringComparison.Ordinal))
                return 0f; // block_stun（弃用键）：显式免费
            return 0f; // 未登记 stat：不计价
        }

        // ---- apply_debuff ----
        private static float DebuffBlockCost(Dictionary<string, string> map)
        {
            string stat = Get(map, "stat");
            float rawValue = ParseNumber(Get(map, "value"));
            // D27 item10 / D24 同族：slow / vuln / armor_break 的 value 缺键 / 写 0 / 负值 ⇒
            // 与运行期 ExecuteApplyDebuff 同口径回退（slow=40 / vuln=20 / armor_break=20），
            // 单源引用 SkillPayloadScaleRules.DefaultSlowPct / DefaultVulnPct（禁另造数字）。
            bool positiveValue = float.IsFinite(rawValue) && rawValue > 0f;
            float slowValue = positiveValue ? rawValue : SkillPayloadScaleRules.DefaultSlowPct;
            float vulnValue = positiveValue ? rawValue : SkillPayloadScaleRules.DefaultVulnPct;
            float duration = SanitizeNonNegative(ParseNumber(Get(map, "duration")));

            if (string.Equals(stat, "slow", StringComparison.Ordinal))
                return slowValue * DebuffDuration(duration) / SkillIntegralRates.DebuffSlowDenominator;
            if (string.Equals(stat, "vuln", StringComparison.Ordinal) || string.Equals(stat, "armor_break", StringComparison.Ordinal))
                return vulnValue * DebuffDuration(duration) / SkillIntegralRates.DebuffVulnDenominator;
            if (string.Equals(stat, "root", StringComparison.Ordinal))
                return RootDuration(duration) * SkillIntegralRates.RootCostPerSecond;
            if (string.Equals(stat, "stun", StringComparison.Ordinal))
                return RootDuration(duration) * SkillIntegralRates.StunCostPerSecond;
            if (string.Equals(stat, "taunt", StringComparison.Ordinal))
                return RootDuration(duration) * SkillIntegralRates.TauntCostPerSecond;
            if (string.Equals(stat, "dot", StringComparison.Ordinal))
                return DebuffDotCost(map); // M12：stat=dot 按 dot 原口径计价（非伤害块不动）
            return 0f;
        }

        private static float DebuffDuration(float duration)
        {
            return duration > 0f ? duration : SkillIntegralRates.BuffDurationFloorSeconds;
        }

        private static float RootDuration(float duration)
        {
            return duration > 0f ? duration : SkillIntegralRates.BuffDurationFloorSeconds;
        }

        // ---- heal_resource ----
        private static float HealBlockCost(Dictionary<string, string> map)
        {
            string resource = Get(map, "resource");
            bool hp = string.Equals(resource, "hp", StringComparison.Ordinal) || string.IsNullOrEmpty(resource);
            bool stamina = string.Equals(resource, "stamina", StringComparison.Ordinal);
            float amount = SanitizeNonNegative(ParseNumber(Get(map, "amount")));
            float ratio = SanitizeNonNegative(ParseNumber(Get(map, "ratio")));

            float cost = 0f;
            if (amount > 0f)
            {
                cost += amount / (hp ? SkillIntegralRates.HealHpPerPoint
                    : stamina ? SkillIntegralRates.HealStaminaPerPoint : SkillIntegralRates.HealSpiritPerPoint);
            }
            if (ratio > 0f)
            {
                cost += ratio / (hp ? SkillIntegralRates.HealHpPctPerPoint
                    : stamina ? SkillIntegralRates.HealStaminaPctPerPoint : SkillIntegralRates.HealSpiritPctPerPoint);
            }
            // 双 0 兜底（M5）：hp 20% 等价 = 2 分，防「什么都没写」白拿治疗块。
            if (cost <= 0f) cost = SkillIntegralRates.HealFallbackCost;
            return cost;
        }

        // ---- cleanse ----
        private static float CleanseBlockCost(Dictionary<string, string> map)
        {
            float count = SanitizeNonNegative(ParseNumber(Get(map, "count")));
            if (count <= 0f) count = 1f;
            // 2026-12-22 第 3 批：参数键是 `type`（cleanse:type=all，与运行期 SkillPrimitivePlan.CleanseScope 同源）；
            // 旧读 `scope` 永远命中不到 ⇒ 改成读 `type`。`type` 缺键 = 运行期缺省 All ⇒ 同按 all 封顶（防写不写 type 白嫖）。
            string type = Get(map, "type");
            float cap = string.IsNullOrEmpty(type) || string.Equals(type, "all", StringComparison.Ordinal)
                ? SkillIntegralRates.CleanseAllCap : SkillIntegralRates.CleanseScopedCap;
            float charged = count * SkillIntegralRates.CleanseCostPerEffect;
            return charged > cap ? cap : charged;
        }

        // ---- launch_projectile（melee-empower-qi）----
        /// <summary>launch_projectile 的伤害当量：scale（含根 dmg_scale）× shots（BudgetShotCount 单源）。</summary>
        private static float LaunchProjectileEquivalent(SkillDefV3 def, Dictionary<string, string> map)
        {
            float scale = SanitizeNonNegative(ParseNumber(Get(map, "scale"))) * RootDamageScale(def);
            int shots = SkillLaunchProjectileRules.BudgetShotCount(map);
            float eq = scale * (shots > 0 ? shots : 1);
            return float.IsFinite(eq) && eq > 0f ? eq : 0f;
        }

        /// <summary>单块 launch_projectile 耗分（公开 <see cref="PayloadCost"/> 口径）：单块当量套一次 <see cref="DamageEquivalentCost"/>。</summary>
        private static float LaunchProjectileCost(SkillDefV3 def, Dictionary<string, string> map)
        {
            return DamageEquivalentCost(LaunchProjectileEquivalent(def, map));
        }

        // ---- damage_redirect（建筑变体按 self_take 免疫等价）----
        private static float RedirectBlockCost(Dictionary<string, string> map)
        {
            float ratio = SanitizeNonNegative(ParseNumber(Get(map, "ratio")));
            if (!(ratio > 0f)) ratio = DamageRedirectRules.DefaultRatio;
            float cost = TieredCost(ratio * 100f, 0f, SkillIntegralRates.RedirectRatioStepPct,
                SkillIntegralRates.RedirectRatioCostPerStep);
            cost += SanitizeNonNegative(ParseNumber(Get(map, "count"))) * SkillIntegralRates.RedirectCountCostPerTarget;
            cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "radius"))), 0f,
                SkillIntegralRates.RedirectRadiusStepMeters, SkillIntegralRates.RedirectRadiusCostPerStep);
            return cost;
        }

        // ---- summon ----
        private static float SummonBlockCost(Dictionary<string, string> map)
        {
            string unit = Get(map, "unit");
            float cost = string.IsNullOrEmpty(unit) ? 0f : SkillIntegralRates.SummonUnitCost;
            float count = SanitizeNonNegative(ParseNumber(Get(map, "count")));
            if (count > 1f) cost += (count - 1f) * SkillIntegralRates.SummonCountCostPerExtra;
            float duration = SanitizeNonNegative(ParseNumber(Get(map, "duration")));
            if (duration > SkillIntegralRates.SummonDurationStepSeconds)
            {
                cost += ((duration - SkillIntegralRates.SummonDurationStepSeconds) / SkillIntegralRates.SummonDurationStepSeconds)
                    * SkillIntegralRates.SummonDurationCostPerStep;
            }
            return cost;
        }

        // ---- teleport_targets ----
        private static float TeleportTargetsCost(Dictionary<string, string> map)
        {
            string mode = Get(map, "destination_mode");
            float cost = string.Equals(mode, "marked_point", StringComparison.Ordinal)
                ? SkillIntegralRates.TeleportMarkedCost : SkillIntegralRates.TeleportNearCost;
            cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "radius"))), 0f,
                SkillIntegralRates.TeleportRadiusStepMeters, SkillIntegralRates.TeleportRadiusCostPerStep);
            float count = SanitizeNonNegative(ParseNumber(Get(map, "count")));
            if (count > 1f) cost += (count - 1f) * SkillIntegralRates.TeleportCountCostPerTarget;
            return cost;
        }

        // ---- ally_damage_share ----
        private static float AllyShareBlockCost(Dictionary<string, string> map)
        {
            float cost = TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "ratio"))) * 100f, 0f,
                SkillIntegralRates.AllyRatioStepPct, SkillIntegralRates.AllyRatioCostPerStep);
            cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "radius"))), 0f,
                SkillIntegralRates.AllyRadiusStepMeters, SkillIntegralRates.AllyRadiusCostPerStep);
            cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "duration"))), 0f,
                SkillIntegralRates.AllyDurationStepSeconds, SkillIntegralRates.AllyDurationCostPerStep);
            return cost;
        }

        // ============================================================================================
        // 耗分：目标层几何（H5）+ 投送层参数（H7）+ 触发层参数（H6）+ 根层（C7）
        // ============================================================================================

        private static float GeometryCost(SkillDefV3 def)
        {
            Dictionary<string, string> map = def.TargetParams;
            if (map == null) return 0f;
            return TargetGeometryCost(map, def.Targeting);
        }

        /// <summary>
        /// 目标层几何费率（H5）：radius / length / width / angle / range 各自免费档 + 步进（range 由 C 平衡批 C4-c 计入）。
        /// <para>**缺键按生效值计费**（C4-e/C4-f2，镜像两条同形谓词）：</para>
        /// <list type="number">
        /// <item>`angle` 缺键 + <c>enemy_front_single</c> ⇒ 运行期生效 180°（<see cref="AimFeedbackRules.FrontSingleDefaultAngleDeg"/>）⇒ 3 分；</item>
        /// <item>`range` 缺键 + <c>enemy_cone</c>/<c>enemy_circle_point</c> ⇒ 运行期不过滤/不钳距离 = 不限距 ⇒ 按
        /// <see cref="SkillIntegralRates.TargetRangeUnlimitedMeters"/> 收 10.4 分。</item>
        /// </list>
        /// <para>**显式 `range` ≤0** ⇒ 同样按不限距收 10.4（纯防御性：编译层 <c>CheckPositive</c> 会拒施放，
        /// 但定义可存）；与缺键分支靠 <c>ContainsKey</c> 互斥，不存在「删键比写 0 划算」的白嫖边界。</para>
        /// <para>生效值解析与运行期同源，禁第二份字面：angle 走 <see cref="AimFeedbackRules.FrontSingleDefaultAngleDeg"/>；
        /// range 缺键语义来自 <c>SkillPrimitivePlan</c> 的 <c>GetFloat("range", 0f)</c>，消费点 =
        /// <c>SkillTargetQuery</c>（cone/front_single 距离过滤）与 <c>SkillTargetProvider</c>（circle_point 选心钳制）。</para>
        /// </summary>
        /// <param name="targeting">技能瞄准形态；缺省 <see cref="SkillTargeting.None"/> = 不按生效值补计（旧行为）。</param>
        public static float TargetGeometryCost(Dictionary<string, string> map, SkillTargeting targeting = SkillTargeting.None)
        {
            if (map == null) return 0f;
            float cost = 0f;
            cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "radius"))), SkillIntegralRates.TargetRadiusFree,
                SkillIntegralRates.TargetRadiusStep, SkillIntegralRates.TargetRadiusCostPerStep);
            cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "length"))), SkillIntegralRates.TargetLengthFree,
                SkillIntegralRates.TargetLengthStep, SkillIntegralRates.TargetLengthCostPerStep);
            cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "width"))), SkillIntegralRates.TargetWidthFree,
                SkillIntegralRates.TargetWidthStep, SkillIntegralRates.TargetWidthCostPerStep);
            cost += TieredCost(EffectiveTargetAngleDeg(targeting, map), SkillIntegralRates.TargetAngleFree,
                SkillIntegralRates.TargetAngleStep, SkillIntegralRates.TargetAngleCostPerStep);
            cost += TargetRangeCost(targeting, map);
            return cost;
        }

        /// <summary>
        /// 目标层 `angle` 的**生效值**（与运行期同源）：缺键 + <c>enemy_front_single</c> ⇒ 180°（伞面），
        /// 其余情况 = 声明值（缺键 = 0 = 不产分）。
        /// <para>运行期真源：<c>SkillTargetQuery</c> 的 `halfAngle = plan.HasAngle ? plan.Angle * 0.5f : 90f`；
        /// 现成镜像 = <see cref="AimFeedbackRules.FrontSingleDefaultAngleDeg"/>（测试钉 2× 相等）⇒ 禁在本文件再写 180 字面。</para>
        /// </summary>
        public static float EffectiveTargetAngleDeg(SkillTargeting targeting, Dictionary<string, string> map)
        {
            bool declared = map != null && map.ContainsKey("angle");
            if (!declared && targeting == SkillTargeting.EnemyFrontSingle)
            {
                return AimFeedbackRules.FrontSingleDefaultAngleDeg;
            }
            return SanitizeNonNegative(ParseNumber(Get(map, "angle")));
        }

        /// <summary>
        /// 目标层 `range` 的分项计价（C4-c + C4-f1 显式 ≤0 + C4-f2 缺键两条防御分支）。
        /// <para>谓词互斥（`ContainsKey` 二分），故同一份定义只会命中一条：</para>
        /// <list type="number">
        /// <item>缺键 + (cone | circle_point) ⇒ 不限距价位（10.4）；</item>
        /// <item>有键且 ≤0 ⇒ 不限距价位（10.4，纯防御：编译层拒施放）；</item>
        /// <item>有键且 &gt;0 ⇒ 阶梯价（声明即计费，不因运行期不读而免单）。</item>
        /// </list>
        /// </summary>
        private static float TargetRangeCost(SkillTargeting targeting, Dictionary<string, string> map)
        {
            bool declared = map != null && map.ContainsKey("range");
            if (!declared)
            {
                bool consumesUnbounded = targeting == SkillTargeting.EnemyCone
                    || targeting == SkillTargeting.EnemyCirclePoint;
                if (!consumesUnbounded) return 0f;
                return TieredCost(SkillIntegralRates.TargetRangeUnlimitedMeters, SkillIntegralRates.TargetRangeFree,
                    SkillIntegralRates.TargetRangeStep, SkillIntegralRates.TargetRangeCostPerStep);
            }
            float value = SanitizeNonNegative(ParseNumber(Get(map, "range")));
            if (value <= 0f)
            {
                return TieredCost(SkillIntegralRates.TargetRangeUnlimitedMeters, SkillIntegralRates.TargetRangeFree,
                    SkillIntegralRates.TargetRangeStep, SkillIntegralRates.TargetRangeCostPerStep);
            }
            return TieredCost(value, SkillIntegralRates.TargetRangeFree,
                SkillIntegralRates.TargetRangeStep, SkillIntegralRates.TargetRangeCostPerStep);
        }

        private static float DeliveryParamCost(SkillDefV3 def)
        {
            Dictionary<string, string> map = def.DeliveryParams;
            if (map == null) return 0f;
            float cost = 0f;
            if (def.Delivery == SkillDelivery.Projectile)
            {
                cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "speed"))), SkillIntegralRates.ProjectileSpeedFree,
                    SkillIntegralRates.ProjectileSpeedStep, SkillIntegralRates.ProjectileSpeedCostPerStep);
                cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "hit_radius"))), SkillIntegralRates.ProjectileHitRadiusFree,
                    SkillIntegralRates.ProjectileHitRadiusStep, SkillIntegralRates.ProjectileHitRadiusCostPerStep);
                // 弹数耗分：模块组装化批 B2 —— 引导×投射物按**总弹数**（波数×单波弹数）计，
                // 普通投射物 volleys 恒 1 ⇒ (count×1−1) 与旧式 (count−1) 逐位相等（负控锁钉住）。
                // 模块组装化批 B5a：**count 缺键按运行期缺省 1 计**（ForgeModelDefaults.ProjectileCount）。
                // 为何必须：迁移器/适配器对「count=1」**稀疏省键**（= 缺省不落键），若这里把缺键当成 0，
                // 引导×投射物的总弹数耗分会静默清零——B5a 实测：万剑归宗 13 发被算成 0 发（白送 24 分）；
                // 非引导行 volleys 恒 1 ⇒ 缺省 1 与旧式 (count−1) 逐位相等，旧行零位移。
                string countRaw = Get(map, "count");
                float count = countRaw == null
                    ? (float)ForgeModelDefaults.ProjectileCount
                    : SanitizeNonNegative(ParseNumber(countRaw));
                float volleys = SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams)
                    ? ChannelVolleyCount(def) : 1f;
                float shots = count * volleys;
                if (shots > 1f) cost += (shots - 1f) * SkillIntegralRates.ProjectileCountCostPerShot;
                if (IsTruthy(Get(map, "fall"))) cost += SkillIntegralRates.ProjectileFallCost;
                cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "splash_radius"))), 0f,
                    SkillIntegralRates.ProjectileSplashStep, SkillIntegralRates.ProjectileSplashCostPerStep);
                if (IsTruthy(Get(map, "pierce"))) cost += SkillIntegralRates.ProjectilePierceCost;
            }
            else if (def.Delivery == SkillDelivery.PersistentZone)
            {
                cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "radius"))), SkillIntegralRates.ZoneRadiusFree,
                    SkillIntegralRates.ZoneRadiusStep, SkillIntegralRates.ZoneRadiusCostPerStep);
                cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "duration"))), SkillIntegralRates.ZoneDurationFreeSeconds,
                    SkillIntegralRates.ZoneDurationStepSeconds, SkillIntegralRates.ZoneDurationCostPerStep);
                float tick = SanitizeNonNegative(ParseNumber(Get(map, "tick_interval")));
                if (tick > 0f && tick < SkillIntegralRates.ZoneTickFreeSeconds)
                {
                    cost += ((SkillIntegralRates.ZoneTickFreeSeconds - tick) / SkillIntegralRates.ZoneTickStepSeconds)
                        * SkillIntegralRates.ZoneTickCostPerStep;
                }
            }
            else if (def.Delivery == SkillDelivery.ChainJump)
            {
                cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "count"))), SkillIntegralRates.ChainCountFreeJumps,
                    SkillIntegralRates.ChainCountStepJumps, SkillIntegralRates.ChainCountCostPerStep);
                cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "radius"))), SkillIntegralRates.ChainRadiusFree,
                    SkillIntegralRates.ChainRadiusStep, SkillIntegralRates.ChainRadiusCostPerStep);
            }
            else if (def.Delivery == SkillDelivery.DashMove)
            {
                // 2026-12-22 第 3 批：位移块（dash_move）整块此前不计费 —— 按 v3 delivery_params 真键逐项收费。
                // 键名核实（ForgeToV3Adapter.ReverseDash / ForgeSkillMigrator.ApplyDash 双向映射）：
                //   v4 effect.dash.distance → v3 distance；v4 mode=step/instant → v3 speed（有/无）；
                //   v4 form（特殊形态）→ v3 mode（SpecialTraversalMode 十值词表）；
                //   v4 destination_mode → v3 destination_mode；v4 distance_mode → v3 distance_mode（免费）。
                // distance：免费档 12 米，每多 4 米 −1（线性阶梯）。
                cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(map, "distance"))),
                    SkillIntegralRates.DashFreeMeters, SkillIntegralRates.DashStepMeters, SkillIntegralRates.DashCostPerStep);
                // mode：v3 的 step/instant 由 speed 有无推导——**直接调单源** ForgePanelLayerMap.DashModeWire(def)
                // （审核 m3：不在计价处再写一份 speed 判据，避免两份判定将来分叉）：
                //   speed>0 ⇒ step（免费）；缺键 / 非数字 / ≤0 ⇒ instant（−2）。
                if (string.Equals(ForgePanelLayerMap.DashModeWire(def), "instant", StringComparison.Ordinal))
                {
                    cost += SkillIntegralRates.DashInstantCost;
                }
                // form（v3 mode 特殊形态）：charge −1 / shadow_dash −2 / swap −1 / ally_guard −1。
                string form = Get(map, "mode");
                if (string.Equals(form, "shadow_dash", StringComparison.Ordinal))
                {
                    cost += SkillIntegralRates.DashShortTeleportCost;
                }
                else if (string.Equals(form, "charge", StringComparison.Ordinal)
                         || string.Equals(form, "swap", StringComparison.Ordinal)
                         || string.Equals(form, "ally_guard", StringComparison.Ordinal))
                {
                    cost += SkillIntegralRates.DashFormMinorCost;
                }
                // destination_mode（2026-12-22 第 5 批补收费）：五类近距传送落点
                // （to_aim_point / to_origin / to_caster / to_throw_mark / behind_target）各 −DashShortTeleportCost；
                // 纯地图传送 to_marked_point_plain −DashPlainCost（配强制引导 10 秒不能移动，触发层 charge 费另计）。
                // 词表解析单源 = SkillDisplacementRules.TryParseDestinationMode（与运行期同口径，禁再抄一份字符串名单）；
                // none（不传送）与数据层保留值 to_marked_point（陨石天降，不进工坊枚举）不另收。
                string destination = Get(map, "destination_mode");
                if (SkillDisplacementRules.TryParseDestinationMode(destination, out SkillDestinationMode destMode))
                {
                    switch (destMode)
                    {
                        case SkillDestinationMode.ToAimPoint:
                        case SkillDestinationMode.ToOrigin:
                        case SkillDestinationMode.ToCaster:
                        case SkillDestinationMode.ToThrowMark:
                        case SkillDestinationMode.BehindTarget:
                            cost += SkillIntegralRates.DashShortTeleportCost;
                            break;
                        case SkillDestinationMode.ToMarkedPointPlain:
                            cost += SkillIntegralRates.DashPlainCost;
                            break;
                    }
                }
            }
            return cost;
        }

        private static float PayloadRadiusCost(IReadOnlyList<SkillDefPayloadV3> payloads)
        {
            float cost = 0f;
            if (payloads == null) return cost;
            for (int i = 0; i < payloads.Count; i++)
            {
                var p = payloads[i];
                if (p == null || p.Params == null) continue;
                cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(p.Params, "radius"))), SkillIntegralRates.TargetRadiusFree,
                    SkillIntegralRates.TargetRadiusStep, SkillIntegralRates.TargetRadiusCostPerStep);
            }
            return cost;
        }

        /// <summary>
        /// 触发层参数费（H6）：window_time / hit_radius / bounce_radius / terrain_mult / reactive window / charges。
        /// <para>window_count 与 bounce_count **不另收平价分**（已折入攻击载荷耗分，防双计）。</para>
        /// </summary>
        public static float TriggerParamCost(SkillDefV3 def)
        {
            if (def == null) return 0f;
            float cost = 0f;
            if (def.Delivery == SkillDelivery.Empower && def.Empower != null)
            {
                var emp = def.Empower;
                cost += TieredCost(SanitizeNonNegative(emp.WindowTime), SkillIntegralRates.WindowTimeFreeSeconds,
                    SkillIntegralRates.WindowTimeStepSeconds, SkillIntegralRates.WindowTimeCostPerStep);
                cost += TieredCost(SanitizeNonNegative(emp.HitRadius), 0f,
                    SkillIntegralRates.HitRadiusStepMeters, SkillIntegralRates.HitRadiusCostPerStep);
                cost += TieredCost(SanitizeNonNegative(emp.BounceRadius), 0f,
                    SkillIntegralRates.BounceRadiusStepMeters, SkillIntegralRates.BounceRadiusCostPerStep);
                cost += TieredCost(SanitizeNonNegative(emp.TerrainMult), SkillIntegralRates.TerrainMultFreeValue,
                    SkillIntegralRates.TerrainMultStepValue, SkillIntegralRates.TerrainMultCostPerStep);
            }
            // 2026-12-22 第 3 批：受击触发窗口判据改按 delivery_params 的 reactive_window 修饰键
            //（SkillReactiveRules.IsReactiveRow 单源 = legacy delivery=reactive_window 或标志键 "1"，empower 排除）。
            // 旧判据 def.Delivery==ReactiveWindow 在「受击回触发层」重构后永不命中（内置 4 条载体全是 instant）。
            if (SkillReactiveRules.IsReactiveRow(def.Delivery, def.DeliveryParams))
            {
                cost += TieredCost(SanitizeNonNegative(ParseNumber(Get(def.DeliveryParams, "window"))), 0f,
                    SkillIntegralRates.ReactiveWindowStepSeconds, SkillIntegralRates.ReactiveWindowCostPerStep);
                float charges = SanitizeNonNegative(ParseNumber(Get(def.DeliveryParams, "charges")));
                if (charges > 1f) cost += (charges - 1f) * SkillIntegralRates.ReactiveChargesCostPerUse;
            }
            // 地形特攻（B1）：empower.terrain_mult（已在上方按倍率收）；无 empower 时无此参数。
            return cost;
        }

        /// <summary>根层（C7）：charges 每多 1 层 −3（免费档 1 层）。cd/cost_hp 是产分，不在这里。</summary>
        public static float RootLayerCost(SkillDefV3 def)
        {
            if (def == null) return 0f;
            int charges = def.Charges;
            if (charges <= 1) return 0f;
            return (charges - 1) * SkillIntegralRates.ChargesPerExtraLayerCost;
        }

        // ============================================================================================
        // 人话口径
        // ============================================================================================

        /// <summary>
        /// 积分文案（替换 G28「威力 − 成本 = 净分（≥0）· 阈值」）：
        /// 「剩余积分 Z（额度 Q + 产分 X − 耗分 Y）」；Z&lt;0 由 UI 拼红字「余额不足，保存将被拦截」
        /// （2026-12-23 尘拍板 · 积分硬上限：原「仅参考不影响施放」口径作废）。
        /// </summary>
        public static string Describe(SkillIntegralEstimate e)
        {
            if (e == null) return "";
            var sb = new StringBuilder(96);
            sb.Append("剩余积分 ").Append(Fmt0(e.Total));
            if (e.Total < 0f) sb.Append("（余额不足，保存将被拦截）");
            sb.Append("（额度 ").Append(Fmt0(e.Quota))
              .Append(" + 产分 ").Append(Fmt0(e.Credits))
              .Append(" − 耗分 ").Append(Fmt0(e.Cost)).Append("）");
            return sb.ToString();
        }

        private static string Fmt0(float v)
        {
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>阶梯费率：免费档内 0，超出按步进收费（value 非有限 ⇒ 0）。</summary>
        private static float TieredCost(float value, float free, float step, float perStep)
        {
            if (!float.IsFinite(value) || value <= free || !(step > 0f)) return 0f;
            float over = value - free;
            float cost = (over / step) * perStep;
            return float.IsFinite(cost) && cost > 0f ? cost : 0f;
        }

        private static float SanitizeNonNegative(float v)
        {
            return float.IsFinite(v) && v > 0f ? v : 0f;
        }

        private static float ParseNumber(string raw)
        {
            float v;
            return SkillParamSyntax.TryParseNumber(raw, out v) ? v : 0f;
        }

        private static string Get(Dictionary<string, string> map, string key)
        {
            string value;
            return map != null && key != null && map.TryGetValue(key, out value) ? value : null;
        }

        private static bool IsTruthy(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            return string.Equals(raw, "1", StringComparison.Ordinal)
                || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);
        }
    }
}
