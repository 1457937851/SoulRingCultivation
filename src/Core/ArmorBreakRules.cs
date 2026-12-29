using System;

namespace DouluoDalu
{
    /// <summary>
    /// 破甲（`armor_break`）纯规则单源（机制补齐波 M2 / P0-4）：幅度钳制、线性降甲、「有甲路径」判定、
    /// 与既有易伤「取强不叠」、以及转易伤乘区。**零 Unity 依赖**：宿主侧只准转调本类，禁另写第二份。
    ///
    /// 背景（反编译证据见规格附录 A，锚点 `Character.RPC_Damage`）：
    ///   ① 原版护甲减免只发生在受击 owner 端 `hit.ApplyArmor(ac)`，真正的公式在 `HitData.DamageTypes.ApplyArmor`；
    ///   ② 怪物没有 per-unit 护甲，`ac` 唯一来源是 `Game.m_worldLevel * m_worldLevelEnemyBaseAC`，
    ///      而 `Game.m_worldLevel` 静态默认 0 ⇒ **默认世界根本不调 ApplyArmor**（<see cref="UsesArmorPath"/> 为假）；
    ///   ③ 因此有甲世界靠「削 ac」（宿主只改入参，原版公式一字不动），无甲世界靠「转易伤」
    ///      （消费点在攻击方伤害前缀）。两条路径由 <see cref="UsesArmorPath"/> 单源判定，互斥、不双算。
    /// </summary>
    public static class ArmorBreakRules
    {
        /// <summary>破甲幅度下限（含）：0 = 无效果（lint 红 `armor_break_pct_invalid`）。</summary>
        public const float MinPct = 0f;

        /// <summary>
        /// 破甲幅度上限（含）：90%。封顶理由 = 不能把 ac 削到 0 以下——原版 `DamageTypes.ApplyArmor(ac)`
        /// 在 `ac &lt;= 0` 时整个短路不减免，削到 0 等于「破甲反而让原版不削」，90% 是可解释的最强档。
        /// </summary>
        public const float MaxPct = 90f;

        /// <summary>乘区封顶 +200%（与易伤旧公式 `1 + min(2, pct/100)` 数值逐字相同，本波单源收编）。</summary>
        public const float MaxComponentBonus = 2f;

        /// <summary>
        /// 描述层与 lint 黄码共用的一句人话（禁两处各写一份文案）：无甲目标（默认世界）破甲转为易伤，且只作用于物理四类。
        /// </summary>
        public const string ConvertsToVulnNote = "无甲目标转为易伤，仅物理四类";

        /// <summary>幅度钳制到 [0, 90]；NaN/±Inf ⇒ 0（脏值不放大、也不降甲，方向保守）。</summary>
        public static float ClampPct(float pct)
        {
            if (float.IsNaN(pct) || float.IsInfinity(pct)) return MinPct;
            if (pct <= MinPct) return MinPct;
            if (pct >= MaxPct) return MaxPct;
            return pct;
        }

        /// <summary>
        /// 线性降甲：`ac * (1 - pct/100)`（pct 先经 <see cref="ClampPct"/>）。
        /// `ac &lt;= 0`（含 NaN/±Inf）原样返回——无甲目标归无甲路径处理，本函数不做「负 ac 反向加甲」。
        /// </summary>
        public static float ReduceArmor(float ac, float pct)
        {
            if (float.IsNaN(ac) || float.IsInfinity(ac) || ac <= 0f) return ac;
            float p = ClampPct(pct);
            if (p <= 0f) return ac;
            return ac * (1f - p / 100f);
        }

        /// <summary>
        /// 「有甲路径」判定：与反编译 vanilla 分支**同一条件**（`else if (Game.m_worldLevel &gt; 0)`），
        /// 不是重写公式。真 ⇒ 削 ac（受击 owner 端）；假 ⇒ 转易伤（攻击方伤害前缀）。两路径互斥。
        /// </summary>
        public static bool UsesArmorPath(int worldLevel)
        {
            return worldLevel > 0;
        }

        /// <summary>
        /// 转易伤与既有易伤的合并口径：**取强不叠**（本波唯一裁决点，禁 1.4×1.3 连乘）。
        /// 负值/NaN 一律按 0 处理（不放大）。
        /// </summary>
        public static float EffectiveVulnPct(float vulnPct, float armorBreakPct)
        {
            float v = NonNegative(vulnPct);
            float b = NonNegative(armorBreakPct);
            return Math.Max(0f, Math.Max(v, b));
        }

        /// <summary>
        /// 百分比 → 伤害乘区：`1 + Min(2, Max(0,pct)/100)`（+200% 封顶）。
        /// 与旧口径 `1 + min(2, vuln/100)` 逐位等价（pct &gt; 0 时同一表达式；pct ≤ 0 时恒 1）。
        /// </summary>
        public static float ComponentMultiplier(float pct)
        {
            float p = NonNegative(pct);
            return 1f + Math.Min(MaxComponentBonus, p / 100f);
        }

        /// <summary>减益合并（幅度取强 + 到期取晚）转调既有单源，禁第二份合并规则。</summary>
        public static float MergePct(
            float existingPct,
            float existingUntil,
            float incomingPct,
            float incomingSeconds,
            float now,
            out float nextUntil)
        {
            return CombatPipeline.MergeDebuffPctAndExpiry(
                existingPct, existingUntil, incomingPct, incomingSeconds, now, out nextUntil);
        }

        /// <summary>脏值消毒：NaN/±Inf/负值 ⇒ 0（只用于「不放大」方向的入参）。</summary>
        private static float NonNegative(float pct)
        {
            if (float.IsNaN(pct) || float.IsInfinity(pct)) return 0f;
            return pct > 0f ? pct : 0f;
        }
    }
}
