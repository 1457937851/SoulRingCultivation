using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 积分制门面（C2 / R4）：唯一计价源已切到 <see cref="SkillForgeIntegralRules"/>。
    //
    // 尘拍板 I1 乙（2026-12-10）：G28「复杂度净分（伤害 + 面积 − 成本折减）」**整体退役**，
    // 本文件不再持有任何费率/钳制/公式，只做三件事：
    //   ① 把 <see cref="SkillForgeIntegralRules"/> 的估值结果映射到既有消费点认识的形状
    //      （<see cref="SkillDefBudgetEstimate"/> 六字段，R4 门面字段映射契约）；
    //   ② 保留 lint / 治理 / 模板种子正在使用的三个公开入口（Score / Estimate / DamageComponentWithPayloads
    //      / ModifierCostTotal / FinisherCost）——15+ 消费点因此自动切到积分口径，零逐点改造；
    //   ③ 保留 <see cref="DefaultThreshold"/> 这一**身份标记**（H3：阈值概念退役，警告线恒 0；
    //      cfg「治理-性能预算/预算阈值」键保留、标弃用、1.0 前不 bump 不删）。
    //
    // 门面字段映射（R4 钉死）：
    //   Total        = 剩余积分（**可负**，旧的「下限钳 0」已退役）
    //   OverThreshold = Total < 0
    //   Threshold    = 0（退役）
    //   Damage       = 积分·效果块耗分分量
    //   Area         = 积分·目标几何 + 投送层参数耗分分量
    //   Cost         = 积分·耗分合计
    //   Credits/Quota/OverQuota = 新增只读透传（面板第三行 / b 批 boost 分配用）
    //
    // 为什么 Damage/Area 这两个旧名字还留着：SkillEmptyCastRules / SkillSegmentPlanRules / 面板预算行
    // 都在读它们；R4 允许「积分分量映射或退役字段改消费点」，映射面最小、审计面最好。
    // ============================================================================================

    /// <summary>积分估值门面形状（六字段契约 + 三个积分透传字段）。</summary>
    public sealed class SkillDefBudgetEstimate
    {
        /// <summary>积分·效果块耗分分量（旧名 Damage）。</summary>
        public float Damage;
        /// <summary>积分·目标几何 + 投送层参数耗分分量（旧名 Area）。</summary>
        public float Area;
        /// <summary>积分·耗分合计。</summary>
        public float Cost;
        /// <summary>剩余积分 = 额度 + 产分 − 耗分（可负）。</summary>
        public float Total;
        /// <summary>警告线恒 0（阈值概念退役，字段保留给旧消费点读）。</summary>
        public float Threshold;
        /// <summary>代价产分。</summary>
        public float Credits;
        /// <summary>额度合计（基础 + 正常年份 + 超限额外）。</summary>
        public float Quota;
        /// <summary>超限额外积分（R2 乙：只能买加成项）。</summary>
        public float OverQuota;
        /// <summary>
        /// 加成项耗分（= boost_points；I2 甲/C6）——**只能由超限额外积分支付**（R2 乙）。
        /// <para>积分-d 单 2（§7.2）：引擎侧 `SkillIntegralEstimate.BoostCost` 早已算好，此前门面 Map 不转发；
        /// 本批补转发（零行为变化，消费面 = 诊断产物与后续面板分账 UI）。</para>
        /// </summary>
        public float BoostCost;
        /// <summary>结构耗分 = 总耗分 − 加成项耗分（半径/层数/时长等结构参数：只能用正常积分买）。</summary>
        public float StructuralCost;
        /// <summary>结构参数**挪用超限分**量（&gt;0 = 白嫖渠道；诊断黄字用）。</summary>
        public float StructuralShortfall;
        /// <summary>加成项**超额**量（boost_points 超出超限额外积分的部分；&gt;0 = 超限分不够买）。</summary>
        public float BoostOverflow;

        /// <summary>剩余积分不足（&lt; 0；2026-12-23 积分硬上限：保存/投稿/导入拦截，施放不拦）。</summary>
        public bool OverThreshold { get { return Total < 0f; } }

        /// <summary>积分·效果块耗分分量（与 <see cref="Damage"/> 同一字段的积分新名，只读别名）。</summary>
        public float EffectCost { get { return Damage; } }

        /// <summary>积分·目标几何 + 投送层参数耗分分量（与 <see cref="Area"/> 同一字段，只读别名）。</summary>
        public float GeometryCost { get { return Area; } }
    }

    /// <summary>
    /// G28 预算入口的**积分制门面**（薄壳，唯一计价源 = <see cref="SkillForgeIntegralRules"/>）。
    /// 本文件禁再写任何费率/钳制/公式（M3 单源表在引擎文件里）。
    /// </summary>
    public static class SkillForgeBudget
    {
        /// <summary>
        /// 旧「预算阈值」身份标记（H3：已退役）。警告线恒 0：剩余积分 &lt; 0 即红（lint budget_over，
        /// 2026-12-23 积分硬上限：保存/投稿/导入拦截，施放不拦），
        /// 不再有可调阈值。cfg 键「治理-性能预算/预算阈值」保留不删（1.0 前不 bump），只是不再参与判据。
        /// </summary>
        public const float DefaultThreshold = 0f;

        /// <summary>lint 接线用：返回剩余积分（null = 定义空）。</summary>
        public static float? Score(SkillDefV3 def)
        {
            return SkillForgeIntegralRules.Score(def);
        }

        /// <summary>完整积分估值（门面映射版本）。</summary>
        public static SkillDefBudgetEstimate Estimate(SkillDefV3 def)
        {
            SkillIntegralEstimate integral = SkillForgeIntegralRules.Estimate(def);
            return Map(integral);
        }

        /// <summary>
        /// 把某段已合并的载荷组当作 def 的载荷，只回它算出的**效果块耗分**
        /// ——供「取最坏」类调用方逐段取最坏（原段计划入口 `SkillSegmentPlanRules.WorstSegmentDamage` 随 R2 机制删）
        /// （R4：取最坏 = 耗分取最坏；同一条积分链，零第二份公式）。
        /// 递归终止：本重载不再折入段最坏/空放行（引擎的 CostComponentWithPayloads 是递归终点）。
        /// 中性：def 空 ⇒ 0f。
        /// </summary>
        public static float DamageComponentWithPayloads(SkillDefV3 def, IReadOnlyList<SkillDefPayloadV3> payloads)
        {
            return SkillForgeIntegralRules.CostComponentWithPayloads(def, payloads);
        }

        /// <summary>积分人话口径（H3 文案：剩余积分 + 三分量拆解）。</summary>
        public static string Describe(SkillDefBudgetEstimate e)
        {
            if (e == null) return "";
            var integral = new SkillIntegralEstimate
            {
                Total = e.Total,
                Quota = e.Quota,
                Credits = e.Credits,
                Cost = e.Cost,
            };
            return SkillForgeIntegralRules.Describe(integral);
        }

        private static SkillDefBudgetEstimate Map(SkillIntegralEstimate integral)
        {
            if (integral == null) return new SkillDefBudgetEstimate();
            return new SkillDefBudgetEstimate
            {
                Damage = integral.EffectCost,
                Area = integral.GeometryCost,
                Cost = integral.Cost,
                Total = integral.Total,
                Threshold = integral.Threshold,
                Credits = integral.Credits,
                Quota = integral.Quota,
                OverQuota = integral.OverQuota,
                // 积分-d 单 2（§7.2）：引擎四字段转发（此前只有测试直读引擎，门面静默丢字段）。
                BoostCost = integral.BoostCost,
                StructuralCost = integral.StructuralCost,
                StructuralShortfall = integral.StructuralShortfall,
                BoostOverflow = integral.BoostOverflow,
            };
        }


        /// <summary>
        /// G21 处决窗口代价合计（finisher_window.cost）——**诊断口径保留**（lint「有处决倍率却没付代价」黄字复用）。
        /// null / 未启用 / ≤0 / 非有限 = 0。NaN/±Inf 直接按 0 计（手改 JSON 写 NaN 会把诊断面污染成 NaN）。
        /// </summary>
        public static float FinisherCost(SkillDefFinisherWindowV3 window)
        {
            if (window == null || !window.Enabled) return 0f;
            if (float.IsNaN(window.Cost) || float.IsInfinity(window.Cost)) return 0f;
            if (window.Cost <= 0f) return 0f;
            return window.Cost;
        }
    }
}
