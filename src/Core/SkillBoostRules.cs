using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 加成项（6 选 1）规则单源 —— 积分片 b · I2 甲 / C6 / C5 / R2 乙 / M4。
    //
    // 尘拍板（spec-forge-ui-integral-2026-12-10 §15 一 / §16 R2 乙）：
    //   · 根层 common 两个 wire 键：`boost_kind`（6 选 1 选择器）+ `boost_points`（分配量输入框，单位 = 积分点；
    //     控件实为 ForgeControlKind.Number 数值输入框（可无 Min/Max），**不是滑条**）；
    //   · `boost_total` 是**派生行**（面板「自动」显示实际生效量），**禁入 wire / 禁序列化**（C6）；
    //   · 积分倍率 = 1 + 分配量 × 费率（design §4.3）：伤害 +5%/分、范围 +3%/分、增益强度 +5%/分、
    //     DOT 持续 +5%/分、层数每 3 分 +1 层、召唤存续 +5%/分；
    //   · **R2 乙 防白嫖**：超限额外积分只能分配给加成项（boost_points ≤ 超限额外积分，见
    //     <see cref="SkillForgeIntegralRules.OverQuotaOverflow"/>）；结构参数（半径/层数/时长等）只能用正常积分买；
    //     加成项本身在运行期再按「实际环年份 / 设计年份」系数**牵制兑现**（<see cref="RestraintFactor"/>）——
    //     填了超限年份但没真吸超限环 ⇒ 加成打折，白嫖不到。
    //   · **条件序列化**（C6）：两键缺省（kind = None / points = 0）**不写键** ⇒ 内置 1082 条逐字节不变、
    //     哈希逐条不变（该纪律见 SkillDefV3Json 注释）。
    //   · **验收登记（积分-b 收口 / A4）**：加成项**面板配置 UI 归积分-c** —— SkillForgePanel 的参数区分派 switch
    //     没有 LayerCommon 分支（无 meta 渲染器入口），ForgeFieldMetaTable 虽已登记 boost_kind/boost_points 的 meta，
    //     面板侧零 "boost" 引用（运行期已接线、UI 未闭合；I13 逐字段显示留后续自洽）。本期零功能改动。
    //
    // 纯核心层，零 Unity / BepInEx 引用。费率常量单源在 <see cref="SkillIntegralRates"/>（禁在此复制数字）。
    // ============================================================================================

    /// <summary>加成项 6 选 1（wire 字符串见 <see cref="SkillBoostRules.ToWire"/>）。</summary>
    public enum SkillBoostKind
    {
        /// <summary>未选（缺省 = 不写键、零加成、零耗分）。</summary>
        None = 0,

        /// <summary>伤害：每 1 分 +5%。</summary>
        Damage = 1,

        /// <summary>范围：每 1 分 +3%（**允许超治理闸**——数值配置批 a2 起半径只钳 wire/plan 的**基础值**，
        /// 加成项在钳后值上再乘（E3 顺序：10m ×1.3 = 13m 保留），因此 boost 放大仍然逃过超闸封顶）。</summary>
        Radius = 2,

        /// <summary>增益强度（apply_buff 数值面）：每 1 分 +5%。</summary>
        BuffStrength = 3,

        /// <summary>DOT 持续时间：每 1 分 +5%。</summary>
        DotDuration = 4,

        /// <summary>层数：每 3 分 +1 层。</summary>
        Stacks = 5,

        /// <summary>召唤物存续时间：每 1 分 +5%。</summary>
        SummonDuration = 6,
    }

    /// <summary>
    /// 加成项规则单源：wire 词表 / 中文标签 / 倍率 / 层数 / 设计年份 / 牵制兑现。
    /// </summary>
    public static class SkillBoostRules
    {
        /// <summary>全部 6 种（声明序 = 面板下拉序 = 文档序）。</summary>
        public static readonly IReadOnlyList<SkillBoostKind> All = new[]
        {
            SkillBoostKind.Damage,
            SkillBoostKind.Radius,
            SkillBoostKind.BuffStrength,
            SkillBoostKind.DotDuration,
            SkillBoostKind.Stacks,
            SkillBoostKind.SummonDuration,
        };

        /// <summary>wire 词表（含哨兵 `none`，序数稳定；<see cref="SkillBoostKind.None"/> 不写键故不在 <see cref="All"/> 里）。</summary>
        public static readonly IReadOnlyList<string> WireNames = new[]
        {
            "none", "damage", "radius", "buff_strength", "dot_duration", "stacks", "summon_duration",
        };

        public static string ToWire(SkillBoostKind kind)
        {
            switch (kind)
            {
                case SkillBoostKind.Damage: return "damage";
                case SkillBoostKind.Radius: return "radius";
                case SkillBoostKind.BuffStrength: return "buff_strength";
                case SkillBoostKind.DotDuration: return "dot_duration";
                case SkillBoostKind.Stacks: return "stacks";
                case SkillBoostKind.SummonDuration: return "summon_duration";
                default: return "none";
            }
        }

        /// <summary>wire → 枚举（词表外 = false，由调用方判红；不静默降级成 None）。</summary>
        public static bool TryParse(string wire, out SkillBoostKind kind)
        {
            kind = SkillBoostKind.None;
            if (string.IsNullOrEmpty(wire)) return false;
            switch (wire)
            {
                case "none": kind = SkillBoostKind.None; return true;
                case "damage": kind = SkillBoostKind.Damage; return true;
                case "radius": kind = SkillBoostKind.Radius; return true;
                case "buff_strength": kind = SkillBoostKind.BuffStrength; return true;
                case "dot_duration": kind = SkillBoostKind.DotDuration; return true;
                case "stacks": kind = SkillBoostKind.Stacks; return true;
                case "summon_duration": kind = SkillBoostKind.SummonDuration; return true;
                default: return false;
            }
        }

        /// <summary>中文标签（面板 / 文档 / 诊断人话单源）。</summary>
        public static string Label(SkillBoostKind kind)
        {
            switch (kind)
            {
                case SkillBoostKind.Damage: return "伤害";
                case SkillBoostKind.Radius: return "范围";
                case SkillBoostKind.BuffStrength: return "增益强度";
                case SkillBoostKind.DotDuration: return "DOT 持续时间";
                case SkillBoostKind.Stacks: return "层数";
                case SkillBoostKind.SummonDuration: return "召唤存续";
                default: return "不选";
            }
        }

        /// <summary>每 1 分给的百分点（层数型返回 0——它走 <see cref="StacksPerPoint"/> 的「每 3 分 +1 层」口径）。</summary>
        public static float PercentPerPoint(SkillBoostKind kind)
        {
            switch (kind)
            {
                case SkillBoostKind.Damage: return SkillIntegralRates.BoostDamagePctPerPoint;
                case SkillBoostKind.Radius: return SkillIntegralRates.BoostRadiusPctPerPoint;
                case SkillBoostKind.BuffStrength: return SkillIntegralRates.BoostBuffStrengthPctPerPoint;
                case SkillBoostKind.DotDuration: return SkillIntegralRates.BoostDotDurationPctPerPoint;
                case SkillBoostKind.SummonDuration: return SkillIntegralRates.BoostSummonDurationPctPerPoint;
                default: return 0f;
            }
        }

        /// <summary>
        /// 分配量 → 倍率（1 = 中性）。层数型恒 1（它的兑现是 <see cref="StackBonus"/> 的整数层）。
        /// <para>NaN/±Inf/负分配量 ⇒ 1（安全侧）；kind = None ⇒ 1。</para>
        /// </summary>
        public static float Multiplier(SkillBoostKind kind, float points)
        {
            if (kind == SkillBoostKind.None || kind == SkillBoostKind.Stacks) return 1f;
            if (float.IsNaN(points) || float.IsInfinity(points) || points <= 0f) return 1f;
            return 1f + (PercentPerPoint(kind) / 100f) * points;
        }

        /// <summary>层数加成（每 3 分 +1 层，向下取整；缺省 0）。</summary>
        public static int StackBonus(float points)
        {
            if (float.IsNaN(points) || float.IsInfinity(points) || points <= 0f) return 0;
            return (int)Math.Floor(points / SkillIntegralRates.BoostStacksPointsPerLayer);
        }

        /// <summary>
        /// 设计年份（R8）：<paramref name="overAbsorbYear"/> ≤ 0 ⇒ **槽原始上限**（满正常年份、无超限）。
        /// <para>取值为 cfg 实机上限（<see cref="SkillForgeIntegralRules.SlotCap"/>），非编译期出厂值。</para>
        /// </summary>
        public static int DesignYear(int overAbsorbYear, int slot)
        {
            if (overAbsorbYear > 0) return overAbsorbYear;
            return SkillForgeIntegralRules.SlotCap(slot);
        }

        /// <summary>
        /// 牵制系数（R2 乙 / §15 二「牵制」）：实际环年份系数 ÷ 设计年份系数，上限 1（再多吸也不放大）。
        /// <para>实际年份 ≤ 0（未装备/未吸环）⇒ 0（加成不兑现）；设计年份 ≤ 0 ⇒ 1（未声明按设计年 = 实际年）。</para>
        /// </summary>
        public static float RestraintFactor(int actualYear, int designYear)
        {
            if (actualYear <= 0) return 0f;
            if (designYear <= 0) return 1f;
            float design = ArchetypeRules.RingYearCoefficient(designYear);
            if (!(design > 0f)) return 1f;
            float actual = ArchetypeRules.RingYearCoefficient(actualYear);
            float factor = actual / design;
            if (!float.IsFinite(factor) || factor <= 0f) return 0f;
            return factor > 1f ? 1f : factor;
        }

        /// <summary>
        /// 运行期生效倍率（C5）：<c>1 + (Multiplier-1) × 牵制系数</c>（层数型恒 1，走 <see cref="EffectiveStackBonus"/>）。
        /// </summary>
        public static float EffectiveMultiplier(SkillBoostKind kind, float points, int actualYear, int designYear)
        {
            float baseMult = Multiplier(kind, points);
            if (baseMult <= 1f) return 1f;
            return 1f + (baseMult - 1f) * RestraintFactor(actualYear, designYear);
        }

        /// <summary>运行期生效层数加成（按牵制系数折，向下取整）。</summary>
        public static int EffectiveStackBonus(float points, int actualYear, int designYear)
        {
            int bonus = StackBonus(points);
            if (bonus <= 0) return 0;
            float factor = RestraintFactor(actualYear, designYear);
            return (int)Math.Floor(bonus * factor);
        }

        /// <summary>
        /// 该定义的加成项是否**生效**（kind ≠ None 且分配量 &gt; 0）。面板「第三行」与运行期消费点共用此判据，
        /// 防「选了下拉但分配 0」造出静默死字段（C5 禁死字段）。
        /// </summary>
        public static bool IsActive(SkillDefV3 def)
        {
            if (def == null) return false;
            if (def.BoostKind == SkillBoostKind.None) return false;
            return float.IsFinite(def.BoostPoints) && def.BoostPoints > 0f;
        }

        /// <summary>该定义的加成项倍率（未生效 ⇒ 1）。</summary>
        public static float MultiplierOf(SkillDefV3 def)
        {
            if (!IsActive(def)) return 1f;
            return Multiplier(def.BoostKind, def.BoostPoints);
        }

        /// <summary>
        /// C5 运行期兑现入口（唯一调用点 = <see cref="SkillYearScalingRules.ScaleForYear"/>）：
        /// 按「实际环年份 / 设计年份」牵制系数把加成叠到**造好的运行计划**上。
        /// <para>幂等：计划已带 <see cref="SkillPrimitivePlan.BoostApplied"/> ⇒ 原实例返回（防空放 fallback 二次放大）。</para>
        /// <para>中性（无 Extras / 未选 kind / 分配量 ≤ 0 / 脏值）⇒ 原实例返回（基线 1082 条零行为变化）。</para>
        /// </summary>
        public static SkillPrimitivePlan ApplyToPlan(SkillPrimitivePlan plan, float actualYear)
        {
            if (plan == null || plan.Extras == null || plan.BoostApplied) return plan;
            SkillBoostKind kind = plan.Extras.BoostKind;
            float points = plan.Extras.BoostPoints;
            if (kind == SkillBoostKind.None) return plan;
            if (!(points > 0f) || float.IsNaN(points) || float.IsInfinity(points)) return plan;

            int designYear = DesignYear(plan.Extras.OverAbsorbYear, plan.Slot);
            int actual = 0;
            if (actualYear > 0f && !float.IsNaN(actualYear) && !float.IsInfinity(actualYear))
            {
                actual = (int)Math.Round(actualYear, MidpointRounding.AwayFromZero);
            }
            float mult = EffectiveMultiplier(kind, points, actual, designYear);
            int stacks = kind == SkillBoostKind.Stacks ? EffectiveStackBonus(points, actual, designYear) : 0;
            return plan.Boosted(kind, mult, stacks);
        }

        /// <summary>
        /// 面板「加成量」一句话（派生行 boost_total 的文案单源）：
        /// 「伤害 ×1.15（15 分）」/「层数 +2 层（6 分）」/「未启用」。
        /// </summary>
        public static string Describe(SkillDefV3 def)
        {
            if (!IsActive(def)) return "未启用";
            string points = def.BoostPoints.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            if (def.BoostKind == SkillBoostKind.Stacks)
            {
                int stacks = StackBonus(def.BoostPoints);
                return Label(def.BoostKind) + " +" + stacks.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " 层（" + points + " 分）";
            }
            float mult = Multiplier(def.BoostKind, def.BoostPoints);
            return Label(def.BoostKind) + " ×" + mult.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                + "（" + points + " 分）";
        }
    }
}
