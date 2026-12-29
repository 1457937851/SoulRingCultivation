using System;

namespace DouluoDalu
{
    /// <summary>
    /// F5（2026-12-17）受损存档 NaN 复位兜底的纯规则：**只有 float.IsNaN 才复位，任何有限值（含 0/负/Inf）绝不碰**。
    /// <para>为什么只认 NaN：NaN 比较恒 false ⇒ 原版 <c>Mathf.Clamp(NaN, 0, max)</c> 原样返回 NaN、
    /// 死亡/重生也不重置 <c>m_stamina</c>，所以一旦写进存档就永久粘住；而 ±Infinity 的比较语义正常，
    /// 乱改会误伤正常流程（例如临时超范围值由原版自行收敛）。</para>
    /// <para>默认上限 25 = 原版裸装基线生命上限；体力上限 NaN 复位后下一帧原版 <c>UpdateFood</c>
    /// 会按食物值重算（空食物 = 50），无需这里猜食物加成。</para>
    /// </summary>
    public static class NanStatResetRules
    {
        public const float DefaultMaxHealth = 25f;
        public const float DefaultMaxStamina = 25f;

        public static bool NeedsReset(float value)
        {
            return float.IsNaN(value);
        }

        /// <summary>当前生命 NaN ⇒ 复位为有限正值上限（无有效上限则 25）；否则逐位原样返回。</summary>
        public static float ResetHealthIfNaN(float health, float maxHealth)
        {
            if (!float.IsNaN(health)) return health;
            return IsValidMax(maxHealth) ? maxHealth : DefaultMaxHealth;
        }

        /// <summary>生命上限 NaN ⇒ 25；否则逐位原样返回（包含 0/负/Inf，按原版自决，不在这里扩权）。</summary>
        public static float ResetMaxHealthIfNaN(float maxHealth)
        {
            return float.IsNaN(maxHealth) ? DefaultMaxHealth : maxHealth;
        }

        /// <summary>当前体力 NaN ⇒ 复位为有限正值上限（无有效上限则 25）；否则逐位原样返回。</summary>
        public static float ResetStaminaIfNaN(float stamina, float maxStamina)
        {
            if (!float.IsNaN(stamina)) return stamina;
            return IsValidMax(maxStamina) ? maxStamina : DefaultMaxStamina;
        }

        /// <summary>体力上限 NaN ⇒ 25；否则逐位原样返回。</summary>
        public static float ResetMaxStaminaIfNaN(float maxStamina)
        {
            return float.IsNaN(maxStamina) ? DefaultMaxStamina : maxStamina;
        }

        private static bool IsValidMax(float max)
        {
            return FiniteGuardRules.IsFinite(max) && max > 0f;
        }
    }
}
