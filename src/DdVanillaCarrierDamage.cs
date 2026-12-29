using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// m17「泛化债收敛」· 伤害注入链**插件侧薄胶水**（约 60 行）：把六份载体宿主（光束 / 根刺 / 酸液 /
    /// 冰刺雨 / 毒云 / 新星）里各自抄的一份「借用计划算伤害」链换成**一次调用**。
    /// <para>
    /// 分工（为什么必须分两层）：
    /// ① <see cref="VanillaCarrierDoseRules"/>（Core，纯逻辑）负责**算术**：遍历 → 累加 → 摊分（位级保序）→
    ///    按块等比还原 → 失败文案。xUnit 可直接测。
    /// ② 本文件负责**只有插件侧能做的事**：合成 <see cref="LearnedSkill"/>（与
    ///    <c>SkillPrimitiveRunner.Execute</c> 内部「无 skill 时按计划合成」同构）、算 payload 系数
    ///    （<see cref="SkillPayloadScaleRules.ComputePayloadCoeff"/>，交付倍率恒 1）、调
    ///    <see cref="CombatDamageApplier.ComputeSkillDamage"/>（Unity 侧，Core 不能引用）、把还原后的伤害块逐个
    ///    <see cref="CombatDamageApplier.WriteDamage"/> 累加进同一份 <see cref="HitData"/>。
    /// </para>
    /// <para>
    /// <b>本方法不含任何载体差异</b>：发数/跳数、回落份数、平衡倍率、摊分次序（<c>multiplyBeforeDivide</c>）
    /// 全由宿主按档内的单一真源传进来；告警走宿主自己的 <c>WarnOnce</c>（各载体有各自的日志前缀与去重集合，
    /// 传方法组即可，本文件不持有任何静态状态）。
    /// </para>
    /// <para>
    /// <b>刻意的「不做」</b>（与六份旧实现逐一相同，禁顺手补）：<c>SkillHitScope</c> / <c>m_point</c> /
    /// <c>m_dir</c> / <c>ApplyElementalStatuses</c> / base 属性源 / reaction 反应乘区 / payload 级
    /// stagger·knockback —— 机制位只借计划自己的 scale×ratio，元素 SE 与削韧推怪用 prefab 自带值。
    /// </para>
    /// </summary>
    internal static class DdVanillaCarrierDamage
    {
        /// <summary>
        /// 一次算完某载体的「单发 / 单跳」伤害并写进 <paramref name="damage"/>。
        /// <para>
        /// 参数全部来自宿主档内单一真源：<paramref name="doses"/> = 发数/跳数形参、<paramref name="fallbackDoses"/> =
        /// 档内表值（传 0 不退化成除零）、<paramref name="multiplier"/> = 平衡倍率（保旧 DPS/总量的尘裁决值）、
        /// <paramref name="multiplyBeforeDivide"/> = 浮点次序（五份 false，新星 true）。
        /// </para>
        /// <para>
        /// 失败一律「诚实告警 + 返回 false」（不生成 0 伤害的假投射物）：告警键/文案由 Core 单源给出，本方法只把
        /// 它交给 <paramref name="warn"/>（宿主 <c>WarnOnce</c> 方法组）。
        /// </para>
        /// </summary>
        internal static bool TryBuildDose(
            SoulState soul,
            SkillPrimitivePlan plan,
            int doses,
            int fallbackDoses,
            float multiplier,
            bool multiplyBeforeDivide,
            VanillaCarrierDoseNaming naming,
            Action<string, string> warn,
            out HitData.DamageTypes damage,
            out float planTotal,
            out float perDose)
        {
            damage = default(HitData.DamageTypes);
            planTotal = 0f;
            perDose = 0f;

            var skill = new LearnedSkill
            {
                WuhunId = plan.WuhunId,
                SkillId = plan.SkillId,
                Name = plan.NameBase,
                Type = "active",
                Slot = plan.Slot > 0 ? plan.Slot : 1,
                Order = plan.Slot > 0 ? plan.Slot : 1
            };

            List<SkillDamageResult> parts;
            string failureKey;
            string failureMessage;
            bool ok = VanillaCarrierDoseRules.TryBuildScaledParts(
                plan.Payloads,
                (p, i) => ComputePart(soul, skill, plan, p, i),
                plan.SkillId,
                doses,
                fallbackDoses,
                multiplier,
                multiplyBeforeDivide,
                naming,
                out parts,
                out planTotal,
                out perDose,
                out failureKey,
                out failureMessage);

            if (!ok)
            {
                if (warn != null && failureKey != null) warn(failureKey, failureMessage);
                return false;
            }

            // 每块累加进同一份 HitData（WriteDamage 对同类型是累加）：类型组成与旧实现逐位一致。
            var scratch = new HitData();
            for (int i = 0; i < parts.Count; i++)
            {
                CombatDamageApplier.WriteDamage(scratch, parts[i]);
            }
            damage = scratch.m_damage;
            return true;
        }

        /// <summary>
        /// 单个效果块的伤害（旧六份链里 for 循环体内那一坨，逐行搬家）。
        /// <para>
        /// 跳过语义与旧实现**完全等价**：非 <c>damage</c> 块 ⇒ `default`（TotalDamage = 0 ⇒ 内核跳过）；
        /// payload 系数 ≤0 ⇒ `default`（旧实现是「不算也不加」，同样不进累加）。
        /// 交付倍率恒 1 的口径不变：只吃计划自己的 scale×ratio（机制位不置 <c>IsMonsterSkillCastActive</c>）。
        /// </para>
        /// </summary>
        private static SkillDamageResult ComputePart(
            SoulState soul,
            LearnedSkill skill,
            SkillPrimitivePlan plan,
            PayloadPlan p,
            int index)
        {
            if (p == null || p.Kind != SkillPayloadKind.Damage) return default(SkillDamageResult);

            string primaryType = p.HasDamageType ? SkillDamageTypeVocabulary.ToWire(p.DamageType) : SkillDamageCalculator.UnspecifiedType;
            float coeff = SkillPayloadScaleRules.ComputePayloadCoeff(p.Scale, p.Ratio, 1f, 1f);
            if (coeff <= 0f) return default(SkillDamageResult);

            // R3a2：`secondary_type` / `secondary_ratio` 键机制已删 ⇒ 载体伤害不再有副类型分量。
            return CombatDamageApplier.ComputeSkillDamage(
                soul, skill, plan, coeff, primaryType, index);
        }
    }
}
