using System;

namespace DouluoDalu
{
    /// <summary>
    /// 怪物年份词缀的「战斗行为」纯规则层（keen / leech / poison / frost / flame / thunder / swift）。
    /// 零 Unity、零 catch：宿主的怪物命中分支（CombatPatches.PatchCombatAttackScale）与攻速合成
    /// （DdBuffs.StatusRuntimeAdapter）只喂 <c>DdMonsterInfo.AffixCsv</c> 实时值，决策全部落在这里，供 xUnit 直测。
    /// 数值口径真源：.scratch/mp-affix-impl/spec.md（2026-12-23 尘拍板，硬编码出厂值，不进 cfg）。
    /// </summary>
    public static class MonsterAffixCombatRules
    {
        // 词缀 id（词缀表驱动，均为 20 条词缀里的唯一 id，无子串歧义；热路径可用无分配 Contains）
        public const string KeenId = "keen";
        public const string LeechId = "leech";
        public const string SwiftId = "swift";
        public const string ThunderId = "thunder";

        // keen 敏锐：怪物暴击（15% 概率 × 1.5）
        public const float KeenCritChancePct = 15f;
        public const float KeenCritMult = 1.5f;

        // leech 吸血：命中回血 = 伤害 × 15%，单次上限 = 怪物最大生命 × 10%
        public const float LeechPct = 15f;
        public const float LeechMaxHpCapPct = 10f;

        // swift 迅捷：怪物攻速 ×1.2（移速 ×1.2 已由 Affix.SpeedMultiplier 承担）
        public const float SwiftAtkMult = 1.2f;

        // thunder 雷电：感电 = 踉跄倍率 ×1.5（+50%）＋ 雷电伤害加成 20%（既有三元素为 15%）
        public const float ShockStaggerBonusPct = 50f;
        public const float ShockStaggerMult = 1f + ShockStaggerBonusPct / 100f;
        public const float ShockLightningPct = 20f;

        /// <summary>keen 暴击倍率：含 keen 且 roll01 ∈ [0, 15%) 返回 1.5，否则 1。roll01 由宿主注入（UnityEngine.Random.value）。</summary>
        public static float CritMultiplier(string csv, float roll01)
        {
            if (!Has(csv, KeenId)) return 1f;
            if (!(roll01 >= 0f && roll01 < KeenCritChancePct / 100f)) return 1f;
            return KeenCritMult;
        }

        /// <summary>leech 吸血回血量：含 leech 时刻制 min(伤害×15%, 最大生命×10%)；非 leech / 非法输入返回 0。</summary>
        public static float LifestealHeal(string csv, float damage, float maxHealth)
        {
            if (!Has(csv, LeechId)) return 0f;
            // 用取反写法同时挡掉 NaN / 负数 / 0
            if (!(damage > 0f) || !(maxHealth > 0f)) return 0f;
            float heal = damage * (LeechPct / 100f);
            float cap = maxHealth * (LeechMaxHpCapPct / 100f);
            return Math.Min(heal, cap);
        }

        /// <summary>thunder 感电踉跄倍率：含 thunder 返回 1.5，否则 1。调用方须带 m_staggerMultiplier &gt; 0 门。</summary>
        public static float ShockStaggerMultiplier(string csv)
        {
            return Has(csv, ThunderId) ? ShockStaggerMult : 1f;
        }

        /// <summary>thunder 雷电伤害加成百分比：含 thunder 返回 20，否则 0（非 thunder 不加雷电伤害）。</summary>
        public static float ShockLightningBonusPct(string csv)
        {
            return Has(csv, ThunderId) ? ShockLightningPct : 0f;
        }

        /// <summary>swift 怪物攻速倍率：含 swift 返回 1.2，否则 1。宿主热路径改用无分配 Contains("swift")，本函数供离线锁值。</summary>
        public static float AttackSpeedMultiplier(string csv)
        {
            return Has(csv, SwiftId) ? SwiftAtkMult : 1f;
        }

        private static bool Has(string csv, string id)
        {
            return !string.IsNullOrEmpty(csv) && csv.IndexOf(id, StringComparison.Ordinal) >= 0;
        }
    }
}
