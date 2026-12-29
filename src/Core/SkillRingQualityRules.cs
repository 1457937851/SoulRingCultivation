using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 机制补齐波 · 批 1 · M1（年份 = 质量）Core 纯规则层。
    // 纯核心层，零 Unity / BepInEx 引用，xUnit 可直测（tests 只引用 Core，不引用宿主工程）。
    //
    // 口径（规格 R4 §1.3 / §0.1 / §1.6）：
    //   ① 倍率**只有一份公式**：数值/召唤/范围三条全部转调 ArchetypeRules.RingYearMultiplier
    //      （魂环年份倍率单源；伤害侧 CombatDamageApplier 经 SkillSystem.SkillYearMultiplier 走的也是它）。
    //      本文件不含任何对数/指数/夹取实现，也不得出现第二个「年份 → 倍率」公式（源码锁兜底）。
    //   ② 单旋钮：step/cap 一律由入参传入（宿主传 cfg：CfgSkillYearStepPct / CfgSkillYearMaxPct）。
    //      范围曲线是**半步派生**（step 减半、cap 减半），本文件不写死任何半步常量——
    //      改 cfg 一处，数值与范围同步动。不做的替代方案：再开一个「范围步长」cfg 键，会让作者与
    //      玩家同时面对两个旋钮、两处漂移，故不采用。
    //   ③ 作者覆盖判定单源（审察 B2）：某字段是否「作者已用 year_scale 声明过」一律走
    //      SkillYearScalingRules.EvaluateCurve(c, year) != 1f（与 ScaleForYear 的 IsNeutral 同口径）。
    //      本文件不自写「rate 非零」判据：rate=0 但 cap<1 是有效的收缩声明，必须算「已声明」。
    //   ④ 正交面：本层只缩**效果块数值面**（Value / Value2 / Amount / Radius + apply_buff 时长）；
    //      CD / 魂力消耗 / 召唤数量与存活时长 / 层数 / 投送几何 / 伤害 Scale 与 Ratio 一律不动
    //      （几何归 year_scale 四曲线，伤害归伤害年份单源——两处都已各有实现，本层不复制其判据）。
    //   ⑤ 缺省零变化：plan == null / 总开关 false / 倍率中性 ⇒ 返回**原引用**（零分配、逐位等价旧行为）。
    //      基线 505 行（2 参 TryCompile，extras = null）编译层零漂移；施放期数值变化只经宿主插点（M1-b）。
    // ============================================================================================

    /// <summary>
    /// 一次「年份 = 质量」裁决（不可变）：数值/范围两条倍数 + 求值所用年份。
    /// <para>
    /// 携带 <see cref="Year"/> 的原因：作者 <c>year_scale</c> 覆盖判定按「该字段曲线在**这一年**的求值」
    /// 决定（B2 —— 求值器对 rate&gt;0 的曲线在低年份返回 1，此时作者曲线尚未生效，字段仍应吃全局质量），
    /// 因此重建计划时必须有年份在手；把年份随裁决一起传，避免 <c>RescaledForQuality</c> 再多一个入参。
    /// </para>
    /// <para><see cref="IsNeutral"/> 为真时消费方必须**原引用返回**（不重建计划）。</para>
    /// </summary>
    public readonly struct SkillRingQuality
    {
        /// <summary>求值年份（魂环年份；仅用于逐字段判断作者曲线是否已在该年生效）。</summary>
        public readonly float Year;
        /// <summary>数值倍率：效果块 <c>Value/Value2/Amount</c> 与 <c>apply_buff</c> 时长（与伤害年份同曲线同一步长）。</summary>
        public readonly float Value;
        /// <summary>范围倍率：效果块 <c>Radius</c>（半步/半封顶派生，规格 T4）。</summary>
        public readonly float Range;

        public SkillRingQuality(float year, float value, float range)
        {
            Year = year;
            Value = value;
            Range = range;
        }

        /// <summary>两条倍率全中性（×1）⇒ 无需重建计划（原引用 = 旧行为逐位等价）。</summary>
        public bool IsNeutral
        {
            get { return Value == 1f && Range == 1f; }
        }
    }

    /// <summary>M1 年份质量层的纯规则集：倍率求值 + 作者覆盖判定 + 最终 plan 入口。</summary>
    public static class SkillRingQualityRules
    {
        /// <summary>
        /// 数值曲线（效果块 Value / Value2 / Amount 与 apply_buff 时长共用）。
        /// 只转调魂环年份倍率单源：<paramref name="stepPct"/> 每 10 倍年份一档，<paramref name="capPct"/> 封顶。
        /// </summary>
        public static float ValueMultiplier(float year, float stepPct, float capPct)
        {
            return ArchetypeRules.RingYearMultiplier(year, stepPct, capPct);
        }

        /// <summary>
        /// 范围曲线（效果块 Radius）：同一条曲线、**半步/半封顶**派生（规格 R2 拍板「单旋钮」）。
        /// 半步由入参就地派生（<paramref name="stepPct"/> / 2、<paramref name="capPct"/> / 2），
        /// 病态入参（NaN / 负值）的回落规则完全交给单源，本文件不复制第二份夹取逻辑。
        /// </summary>
        public static float RangeMultiplier(float year, float stepPct, float capPct)
        {
            return ArchetypeRules.RingYearMultiplier(year, stepPct / 2f, capPct / 2f);
        }

        /// <summary>
        /// 召唤质量倍率（真单位召唤体的最大生命与出伤，规格 T8）：与数值曲线同源同参
        /// （十万年环 ×1.60 封顶），不另开一套召唤专属曲线。
        /// </summary>
        public static float SummonMultiplier(float year, float stepPct, float capPct)
        {
            return ArchetypeRules.RingYearMultiplier(year, stepPct, capPct);
        }

        /// <summary>由年份 + cfg 旋钮求一次完整裁决（数值 / 范围 + 年份）。</summary>
        public static SkillRingQuality Evaluate(float year, float stepPct, float capPct)
        {
            return new SkillRingQuality(
                year,
                ValueMultiplier(year, stepPct, capPct),
                RangeMultiplier(year, stepPct, capPct));
        }

        /// <summary>
        /// 作者是否在 <paramref name="curve"/> 上就 <paramref name="year"/> 这一年份「自行声明」了缩放。
        /// <para>
        /// legacy 退役批·R2：G40 <c>year_scale</c> 机制删除 ⇒ 作者年份曲线已不存在（基线曲线本就全空），
        /// 本判据恒 false（质量缩放不再让位作者曲线，行为与删除前基线逐位一致）。
        /// 函数形状保留：<see cref="SkillPrimitivePlan.RescaledForQuality"/> 的两个 branch 仍读它，删形如改义。
        /// </para>
        /// </summary>
        public static bool AuthorDeclares(SkillDefCurveV3 curve, float year)
        {
            return false;
        }

        /// <summary>
        /// 该效果块的 <c>Value/Value2</c> 是否属于质量缩放白名单（规格 §1.3 表）：
        /// 伤害类（<see cref="SkillPayloadKind.Damage"/> / <see cref="SkillPayloadKind.Dot"/>）的
        /// <c>Scale/Ratio</c> 是世界伤害倍率，**已由伤害年份单源计年**，此处再乘一次 = 双重计年；
        /// <c>apply_debuff:stat=dot</c> 的 <c>Value</c> 是**伤害系数**（B1 审察），同属双重计年 ⇒ 排除。
        /// 其余（apply_buff 全 stat / shield_hp / apply_debuff 幅度 / heal 等）吃质量。
        /// </summary>
        public static bool ScalesValue(SkillPayloadKind kind, SkillDebuffKind debuffKind, bool hasDebuffKind)
        {
            if (kind == SkillPayloadKind.Damage) return false;
            if (kind == SkillPayloadKind.Dot) return false;
            if (kind == SkillPayloadKind.ApplyDebuff && hasDebuffKind && debuffKind == SkillDebuffKind.Dot) return false;
            return true;
        }

        /// <summary>
        /// 施放期最终计划的质量重建入口（宿主插点：M1-b 在施放主路径 / 空放 fallback /
        /// 预瞄缓存 / empower 命中钩子四处调用）。
        /// <paramref name="enabled"/> 为 false ⇒ 原引用返回（cfg 总开关关 = 逐位旧行为）；
        /// 倍率中性（环年 ≤ 10 / 未关联魂环）⇒ 原引用返回。共享注册表计划零写：只重建新实例。
        /// </summary>
        public static SkillPrimitivePlan ApplyForYear(
            SkillPrimitivePlan plan, float year, float stepPct, float capPct, bool enabled)
        {
            if (plan == null) return null;
            if (!enabled) return plan;
            SkillRingQuality q = Evaluate(year, stepPct, capPct);
            if (q.IsNeutral) return plan;
            return plan.RescaledForQuality(q);
        }
    }
}
