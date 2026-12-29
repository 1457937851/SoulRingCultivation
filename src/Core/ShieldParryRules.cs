using System;

namespace DouluoDalu
{
    /// <summary>
    /// B10 盾牌弹反固定反击的规则单源（纯函数，离线可测）。
    ///
    /// <para>触发口径（尘 2026-12-17 拍板 C + 三细节）：</para>
    /// <para>① 原版定时弹反 OR mod 的 <c>StatusStat.Parry</c> 弹反窗口，任一成立；</para>
    /// <para>② 必须真的有体力（对齐原版 <c>flag3</c> 的体力门，没体力不触发）；</para>
    /// <para>③ 挡格件必须是盾牌（原版 <c>GetCurrentBlocker</c> 无左手段会回落武器，本单把它排除）。</para>
    ///
    /// <para>原版定时弹反判据照抄反编译 <c>Humanoid.BlockAttack</c>（assembly_valheim）：
    /// <c>currentBlocker.m_shared.m_timedBlockBonus &gt; 1f &amp;&amp; m_blockTimer != -1f &amp;&amp; m_blockTimer &lt; 0.25f</c>。
    /// <c>m_blockTimer</c> 是私有字段、<c>0.25f</c> 是私有常量，宿主侧只能反射读；读不到时 fail-closed（视为不是弹反）。</para>
    /// </summary>
    public static class ShieldParryRules
    {
        /// <summary>原版私有常量 <c>m_perfectBlockInterval</c>：举盾后多少秒内被打算定时弹反。</summary>
        public const float TimedBlockParryWindowSeconds = 0.25f;

        /// <summary>原版不格挡时 <c>m_blockTimer</c> 的哨兵值（<c>Humanoid.UpdateBlock</c> 置 -1f）。</summary>
        public const float BlockTimerInactive = -1f;

        /// <summary>原版 <c>m_timedBlockBonus &gt; 1f</c> 门：值为 1 的塔盾等不能弹反。</summary>
        public const float TimedBlockBonusThreshold = 1f;

        /// <summary><c>ItemDrop.ItemData.ItemType.Shield</c> 的枚举值（原版枚举，本单独立局部判据，不碰 EquipDisciplineRules 的表）。</summary>
        public const int ShieldItemType = 5;

        /// <summary>同一次受击两个入口（原版定时弹反 / mod 弹反窗口）去重窗（秒），沿用 PatchBowSpirit 0.12s 先例。</summary>
        public const float TriggerDedupeSeconds = 0.12f;

        /// <summary>「盾反：N 伤害」中央弹字节流窗（秒）：只节流弹字，不节流反击伤害。</summary>
        public const float CounterMessageThrottleSeconds = 1.0f;

        /// <summary>固定反击伤害公式常量：<c>15 + 等级×0.8 + 魂环×4</c>（尘未要求改数值）。</summary>
        public const float CounterDamageBase = 15f;
        public const float CounterDamagePerLevel = 0.8f;
        public const float CounterDamagePerRing = 4f;

        /// <summary>
        /// 原版定时弹反判据。反射字段读不到（<paramref name="blockTimerFieldAvailable"/> = false）⇒ fail-closed 返回 false；
        /// 没体力 ⇒ false（细节①）。等价于原版 <c>flag &amp;&amp; HaveStamina()</c>。
        /// </summary>
        public static bool EvaluateTimedBlockParry(bool blockTimerFieldAvailable, float blockTimer, float timedBlockBonus, bool hasStamina)
        {
            if (!blockTimerFieldAvailable) return false;
            if (!hasStamina) return false;
            if (!(timedBlockBonus > TimedBlockBonusThreshold)) return false;
            if (blockTimer == BlockTimerInactive) return false;
            return blockTimer < TimedBlockParryWindowSeconds;
        }

        /// <summary>挡格件是否为盾牌（细节②）。</summary>
        public static bool IsShieldBlocker(int itemType)
        {
            return itemType == ShieldItemType;
        }

        /// <summary>
        /// 综合触发判据：必须是盾牌 + 有体力 +（原版定时弹反 OR mod 弹反窗口）。
        /// </summary>
        public static bool ShouldTriggerCounter(bool timedBlockParry, bool modParryWindow, bool isShieldBlocker, bool hasStamina)
        {
            if (!isShieldBlocker || !hasStamina) return false;
            return timedBlockParry || modParryWindow;
        }

        /// <summary>固定反击伤害：<c>15 + 等级×0.8 + 魂环数×4</c>（与原实现逐位一致）。</summary>
        public static float CounterDamage(int level, int ringsAbsorbed)
        {
            return CounterDamageBase + level * CounterDamagePerLevel + ringsAbsorbed * CounterDamagePerRing;
        }

        /// <summary>
        /// 同一次受击是否应被去重（两个入口同时成立时只触发一次）：
        /// 同一 <c>HitData</c> 实例必定去重；或距上次触发在去重窗以内也去重（沿用既有 0.12s 先例）。
        /// 从未触发（lastTriggerTime = <c>float.NegativeInfinity</c>）⇒ 不重复。
        /// </summary>
        public static bool ShouldDedupeTrigger(bool sameHitInstance, float lastTriggerTime, float now, float windowSeconds)
        {
            if (sameHitInstance) return true;
            if (float.IsNegativeInfinity(lastTriggerTime)) return false;
            if (now < lastTriggerTime) return false;
            return now - lastTriggerTime < windowSeconds;
        }

        /// <summary>
        /// 「盾反：N 伤害」弹字是否放行（节流窗）：从未弹过或距上次弹字 ≥ 节流窗 ⇒ 放行。
        /// 仅节流弹字，反击伤害不随此节流。
        /// </summary>
        public static bool ShouldShowCounterMessage(float lastMessageTime, float now, float windowSeconds)
        {
            if (float.IsNegativeInfinity(lastMessageTime)) return true;
            if (now < lastMessageTime) return true;
            return now - lastMessageTime >= windowSeconds;
        }
    }
}
