using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 真身普攻伤害口径（攻击模板 P3）· **唯一真源**（零 Unity / 零 BepInEx，可离线单测）
    //
    // 为什么需要本文件：P2 让 22 只兽用怪物 prefab 的招「打出来」，但**伤害仍是怪物的**——
    // 原版三处结算全部读 `m_weapon.GetDamage()`（`Attack.cs:961` 投射物 / `:1131` 范围 / `:1406` 近战），
    // 而它 = `m_shared.m_damages`（`ItemDrop.cs:698-709`）⇒ 70 级玩家一记巨魔重拳打出的就是巨魔那件
    // 隐形武器的原版数值，与等级 / 环数 / 熟练度**完全无关**。
    //
    // 口径（尘 2026-12-07 拍板）：**与爪击同一套公式**（`SkillSystem.ApplyClawShared`）再叠真身增伤：
    //   ① 爪伤 = (12 + Level×0.8 + Rings×4) × ClawDamageMultiplier(soulId)   ← 逐字同源
    //            × WeaponQualityDamageMultiplier(WeaponQualityForLevel(Level)) ← 2026-12-20 尘拍板：兽爪同吃器武魂品质随等级（每 10 级 ×1.1，Lv30 封顶 ×1.3）
    //            × (1 + MasteryPct×0.5)                                       ← 逐字同源
    //   ② × (1 + DamagePct/100)                                             ← 与 TrueBodyRules.MonsterSkillDamageMultiplier 同一函数
    // 为什么不把这三行留在宿主：宿主内联表达式只能靠源码文本锁守，而文本锁挡不住 `×1.6f` 这类同义改写；
    // 抽到 Core 后真值表可以**直接断言数值**（tests/TrueBodyAttackDamageRulesTests.cs）。
    //
    // 边界口径（「不产生负伤害 / 不把 NaN 乘进伤害」——伤害为负在原版会被当成回血，比 0 更危险）：
    //   · level < 0 / ringsAbsorbed < 0 ⇒ 按 0 计；
    //   · masteryPct 为 NaN ⇒ 0、负值 ⇒ 0、>1 ⇒ 1（单位 = `SoulState.MasteryPct` 的 **0~1 比例**，见 `ClawDamage` 的「单位铁律」）；
    //   · trueBodyDamagePct 为 NaN/±Inf ⇒ 0；≤ 0 ⇒ 乘区恒 1（沿用 MonsterSkillDamageMultiplier 既有语义）；
    //   · 结果非有限或为负 ⇒ 0。
    // ============================================================================================

    /// <summary>
    /// 真身普攻（攻击模板 P3）的伤害公式与伤害类型归属，**全部纯函数、零状态**。
    /// <para>消费点唯一：<c>BeastAttackRuntime.ApplyOurDamage</c>（宿主；把结果写进**已克隆**武器的
    /// <c>m_shared.m_damages</c>，绝不改 prefab 共享件）。</para>
    /// </summary>
    public static class TrueBodyAttackDamageRules
    {
        // ---------- 爪伤公式的三个常数（与 SkillSystem.ApplyClawShared 逐字同源，禁在此另调） ----------
        public const float BaseDamage = 12f;
        public const float DamagePerLevel = 0.8f;
        public const float DamagePerRing = 4f;

        /// <summary>熟练度折算成伤害的系数：熟练度比例 1.0（= 100% 熟练度）⇒ ×1.5（与爪击同口径，沿用 0.5 的既有语义）。</summary>
        public const float MasteryDamageFactor = 0.5f;

        /// <summary>
        /// 纯爪伤（= `ApplyClawShared` 算出的那一份数值，未乘任何真身增伤）。
        /// <para>**逐字复刻**：<c>(12 + level*0.8 + rings*4) * ClawDamageMultiplier(soulId) * WeaponQualityDamageMultiplier(WeaponQualityForLevel(level)) * (1 + masteryPct*0.5)</c>。
        /// 品质随等级（2026-12-20 尘拍板「兽爪也套上每 10 级 ×1.1」）：复用 <see cref="SoulWeaponRules.WeaponQualityForLevel"/> / <see cref="SoulWeaponRules.WeaponQualityDamageMultiplier"/> 单源
        /// —— Lv1~9 ×1.0、Lv10~19 ×1.1、Lv20~29 ×1.2、Lv30+ ×1.3（封顶）；兽（0.95）与 Boss（1.15）爪倍率都适用。</para>
        /// <para><b>单位铁律</b>：<paramref name="masteryPct"/> 与 <c>SoulState.MasteryPct</c> **同一个单位**——
        /// 0~1 的**比例**（0.5 = 50% 熟练度），**不是** 0~100 的百分点。该属性本身已 <c>Clamp01</c>
        ///（`src/DouluoDalu.cs:2539-2542`）；本函数再钳一次 [0,1]，目的是让「把百分比当比例传进来」这种
        /// 笔误最多只能造 1.5 倍而不是 26 倍伤害（不钳的话 50 ⇒ 1+50×0.5 = ×26 ⇒ 静默爆伤）。</para>
        /// <para>其余入参越界按 0 计（见文件头边界口径）；返回值恒 ≥ 0 且有限。</para>
        /// </summary>
        public static float ClawDamage(int level, int ringsAbsorbed, float masteryPct, string soulId)
        {
            if (level < 0) level = 0;
            if (ringsAbsorbed < 0) ringsAbsorbed = 0;
            if (float.IsNaN(masteryPct) || float.IsInfinity(masteryPct)) masteryPct = 0f;
            if (masteryPct < 0f) masteryPct = 0f;
            if (masteryPct > 1f) masteryPct = 1f;

            float qualityMult = SoulWeaponRules.WeaponQualityDamageMultiplier(
                SoulWeaponRules.WeaponQualityForLevel(level));
            float dmg = (BaseDamage + level * DamagePerLevel + ringsAbsorbed * DamagePerRing)
                * BeastFormRules.ClawDamageMultiplier(soulId)
                * qualityMult;
            dmg *= 1f + masteryPct * MasteryDamageFactor;
            return Sanitize(dmg);
        }

        /// <summary>
        /// 真身普攻伤害（唯一公式）：纯爪伤 × 真身增伤乘区。
        /// <para><paramref name="trueBodyDamagePct"/> 由宿主从账本读（<c>StatusLedger.GetStat(StatusStat.DamagePct)</c>），
        /// 真身期含 <c>form:truebody:dmg</c> 的 +60%；未开真身 / 增伤为 0 ⇒ 乘区恒 1 ⇒ 结果 ==
        /// <see cref="ClawDamage"/>（与爪击逐位相同，这是「统一普攻口径」的可断言形态）。</para>
        /// </summary>
        public static float TrueBodyAttackDamage(int level, int ringsAbsorbed, float masteryPct, string soulId,
            float trueBodyDamagePct)
        {
            float claw = ClawDamage(level, ringsAbsorbed, masteryPct, soulId);
            if (float.IsNaN(trueBodyDamagePct) || float.IsInfinity(trueBodyDamagePct)) trueBodyDamagePct = 0f;
            float mult = TrueBodyRules.MonsterSkillDamageMultiplier(trueBodyDamagePct);
            return Sanitize(claw * mult);
        }

        /// <summary>
        /// 伤害类型归属：**保留怪物武器的原主类型**（钝/斩/刺/元素是 prefab 数据，只换数值不换类型）；
        /// 武器伤害全 0（读不出主类型 ⇒ <see cref="SoulWeaponRules.None"/>）时回落该魂自己的爪击类型。
        /// <para>为什么不用 <c>Attack.m_attackType</c> 推断：那是「怎么打」（近战/投射物/范围）的枚举，
        /// 与「打成什么伤害」是两个正交维度——投射物招可以是钝击也可以是火，按它推断必然把元素招写成物理。</para>
        /// </summary>
        public static string ResolveDamageType(string weaponMainDamageType, string soulId)
        {
            if (SoulWeaponRules.IsKnownDamageType(weaponMainDamageType)) return weaponMainDamageType;
            return BeastFormRules.ClawDamageType(soulId);
        }

        private static float Sanitize(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            return value < 0f ? 0f : value;
        }
    }
}
