using System;

namespace DouluoDalu
{
    /// <summary>
    /// F5（2026-12-17）非有限浮点（NaN / ±Infinity）护栏单源。
    /// <para>背景：原版 HUD 对 NaN 体力渲染为 -2147483648（「体力变负」观感），且 NaN 比较恒 false，
    /// 一旦进 <c>m_stamina</c> 就永久粘住并随存档持久化。本类只收敛非有限输入，**正常有限值逐位原样返回**。</para>
    /// <para>fail-closed：非有限值一律按调用方语义收敛（拒收 / 按 0 / 乘率按 1），绝不放行 NaN。</para>
    /// </summary>
    public static class FiniteGuardRules
    {
        /// <summary>回复乘率同族护栏的非有限回落值（中性乘率 1，不放大也不归零）。</summary>
        public const float DefaultRegenMultiplier = 1f;

        /// <summary>有限且非 NaN/Inf ⇒ true。</summary>
        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>非有限按 0；有限值逐位原样返回。</summary>
        public static float FiniteOrZero(float value)
        {
            return IsFinite(value) ? value : 0f;
        }

        /// <summary>非有限回落指定值；有限值逐位原样返回。</summary>
        public static float FiniteOr(float value, float fallback)
        {
            return IsFinite(value) ? value : fallback;
        }

        /// <summary>
        /// 回复乘率（体力/生命/魂力同族）护栏：任一输入非有限或候选结果非有限 ⇒ 1；
        /// 正常有限值且结果有限 ⇒ 候选结果逐位原样返回。
        /// </summary>
        public static float SanitizeRegenMultiplier(float baseMultiplier, float regenPct, float candidate)
        {
            if (!IsFinite(baseMultiplier) || !IsFinite(regenPct) || !IsFinite(candidate))
                return DefaultRegenMultiplier;
            return candidate;
        }
    }
}
