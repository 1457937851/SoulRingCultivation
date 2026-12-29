using System.Reflection;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// B10 盾牌弹反的宿主侧共用实现：原版定时弹反（入口甲，<c>Humanoid.BlockAttack</c>）
    /// 与 mod 弹反窗口（入口乙，<c>StatusStat.Parry</c>，<c>CombatPatches.PatchCombatVictimDefense</c>）
    /// 都调用本类的同一个 <see cref="TryTriggerShieldCounter"/>，避免双发时重复伤害与重复弹字。
    ///
    /// <para><b>为什么证据必须在 Prefix 采样</b>：<c>m_blockTimer</c> 是 <c>Humanoid</c> 的私有字段
    /// （反编译 Humanoid.cs:119），原版 <c>BlockAttack</c> 执行后体力已被 <c>UseStamina</c> 扣掉，
    /// 因此入口甲在 Prefix 阶段读齐「挡格件是盾 / 有体力 / 定时弹反窗」，Postfix 只用采样结果。</para>
    ///
    /// <para><b>零新增 catch</b>：反射用 <c>Type.GetField</c> 返回 null 判定，不包 try/catch；
    /// 读不到字段 ⇒ fail-closed（视为不是定时弹反，不触发反击）且只记一次 warning。</para>
    /// </summary>
    public static class ShieldParryCounter
    {
        /// <summary>原版 <c>Humanoid.m_blockTimer</c> 私有实例字段（人类/玩家共用，声明的就是 Humanoid）。</summary>
        private static readonly FieldInfo s_blockTimerField =
            typeof(Humanoid).GetField("m_blockTimer", BindingFlags.NonPublic | BindingFlags.Instance);

        private static bool s_blockTimerFieldWarned;

        // 去重状态：同一 HitData 实例必定只触发一次；另用短去重窗兜底跨帧/重建实例。
        private static HitData s_lastTriggerHit;
        private static float s_lastTriggerTime = float.NegativeInfinity;

        // 弹字节流状态（只节流弹字，不节流反击伤害）。
        private static float s_lastMessageTime = float.NegativeInfinity;

        /// <summary>只记一次 reflection 失败告警（避免每次受击刷日志）。</summary>
        private static void WarnBlockTimerFieldMissingOnce()
        {
            if (s_blockTimerFieldWarned) return;
            s_blockTimerFieldWarned = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning(
                    "[ShieldParry] 原版 Humanoid.m_blockTimer 私有字段未找到，定时弹反判据 fail-closed（不触发盾反反击）");
            }
        }

        /// <summary>
        /// 入口甲（原版定时弹反）Prefix 采样：必须在 <c>Humanoid.BlockAttack</c> 执行前调用。
        /// 返回 true 仅当：本地玩家 + 左手挡格件是盾 + 有体力 + <c>m_timedBlockBonus &gt; 1</c>
        /// + <c>m_blockTimer != -1</c> 且 <c>&lt; 0.25</c>。反射读不到字段 ⇒ false（fail-closed）。
        /// </summary>
        internal static bool SampleTimedBlockParry(Humanoid defender, Character attacker)
        {
            if (defender == null || attacker == null) return false;
            if (defender != Player.m_localPlayer) return false;

            ItemDrop.ItemData left = PatchSoulAttackGate.GetLeftItem(defender);
            if (left == null || left.m_shared == null) return false;

            bool isShieldBlocker = ShieldParryRules.IsShieldBlocker((int)left.m_shared.m_itemType);
            bool hasStamina = defender.HaveStamina();
            float timedBlockBonus = left.m_shared.m_timedBlockBonus;

            bool timedBlockParry;
            if (s_blockTimerField == null)
            {
                WarnBlockTimerFieldMissingOnce();
                timedBlockParry = ShieldParryRules.EvaluateTimedBlockParry(false, 0f, timedBlockBonus, hasStamina);
            }
            else
            {
                object raw = s_blockTimerField.GetValue(defender);
                float blockTimer = raw is float ? (float)raw : ShieldParryRules.BlockTimerInactive;
                timedBlockParry = ShieldParryRules.EvaluateTimedBlockParry(true, blockTimer, timedBlockBonus, hasStamina);
            }
            return ShieldParryRules.ShouldTriggerCounter(timedBlockParry, false, isShieldBlocker, hasStamina);
        }

        /// <summary>
        /// 入口乙（mod 弹反窗口）采样：必须在原版 <c>BlockAttack</c> 执行前（RPC_Damage Prefix 阶段）调用，
        /// 保证读到的是击前体力。窗口本身由 <c>CombatPipeline</c> 判定（<c>parried</c>），这里只补细节①体力与细节②盾牌。
        /// </summary>
        internal static bool SampleModParryWindow(Humanoid defender)
        {
            if (defender == null) return false;
            if (defender != Player.m_localPlayer) return false;

            ItemDrop.ItemData left = PatchSoulAttackGate.GetLeftItem(defender);
            if (left == null || left.m_shared == null) return false;

            bool isShieldBlocker = ShieldParryRules.IsShieldBlocker((int)left.m_shared.m_itemType);
            bool hasStamina = defender.HaveStamina();
            return ShieldParryRules.ShouldTriggerCounter(false, true, isShieldBlocker, hasStamina);
        }

        /// <summary>
        /// 两个入口共用的唯一触发方法：
        /// 只对 W18 盾武魂生效；同一次受击去重；打固定反击伤害（<c>15 + 等级×0.8 + 魂环×4</c>，不随弹字节流）；
        /// 「盾反：N 伤害」弹字按 <see cref="ShieldParryRules.CounterMessageThrottleSeconds"/> 节流。
        /// <paramref name="parryEvidence"/> 为入口各自在击前采样好的「本次是弹反（含盾+体力门）」结果。
        /// </summary>
        internal static void TryTriggerShieldCounter(
            Humanoid defender,
            HitData hit,
            Character attacker,
            SoulState soul,
            bool parryEvidence)
        {
            if (!parryEvidence) return;
            if (defender == null || attacker == null || soul == null) return;
            if (defender != Player.m_localPlayer) return;
            if (soul.SoulCategory != "weapon" || soul.SoulId != "W18") return;

            float now = Time.time;
            bool sameHit = hit != null && ReferenceEquals(hit, s_lastTriggerHit);
            if (ShieldParryRules.ShouldDedupeTrigger(sameHit, s_lastTriggerTime, now, ShieldParryRules.TriggerDedupeSeconds)) return;
            s_lastTriggerHit = hit;
            s_lastTriggerTime = now;

            float counter = ShieldParryRules.CounterDamage(soul.Level, soul.RingsAbsorbed);
            var h = new HitData();
            h.m_damage.m_damage = counter;
            h.m_point = attacker.transform.position + Vector3.up * 1.0f;
            h.m_dir = (attacker.transform.position - defender.transform.position).normalized;
            h.m_hitType = HitData.HitType.PlayerHit;
            h.SetAttacker(Player.m_localPlayer);
            using (SkillHitScope.Enter())
            {
                attacker.Damage(h);
            }

            if (ShieldParryRules.ShouldShowCounterMessage(s_lastMessageTime, now, ShieldParryRules.CounterMessageThrottleSeconds))
            {
                s_lastMessageTime = now;
                DouluoPlugin.ShowMsg("盾反：" + counter.ToString("0") + " 伤害");
            }
        }
    }
}
