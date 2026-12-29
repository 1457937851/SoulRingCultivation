using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 联机表现 C · Boss 真身视觉补充批：模板招「近战/范围」命中火花远端同步（零新 RPC，复用 DdSkillFxEvent）。
    /// <para>
    /// 机制：原版 <c>Attack.StartWithoutAnimation</c> 同步走 <c>DoMeleeAttack</c> / <c>DoAreaAttack</c>，
    /// 在本机对每个命中目标调 <c>Character.Damage</c>。这里在 <c>BeastAttackRuntime.Fire</c> 的结算窗口前后
    /// 开/关一个静态标记（<see cref="Begin"/> / <see cref="End"/>，只对近战/范围 AttackType 生效），
    /// 由 <c>CombatPatches.PatchCombatTemplateHitFx</c> 的 Postfix 回调 <see cref="OnCharacterDamaged"/>：
    /// 读这一击事实（attacker == 模板招施法者、victim 非自己、命中点）后发一包
    /// <c>EventFx fxKind 2 (FxHitSparks)</c>，重复/过多（每段最多 3 包、0.5m 去重）静默丢弃。
    /// </para>
    /// <para>
    /// 纪律：纯表现 —— 只读 HitData/位置并发包，不改任何伤害数值、不碰其它补丁；单机 / 无 peer 由
    /// <c>RemoteCastFxRuntime.CanSend</c> 挡掉；零 catch（Gate b 红线）。
    /// </para>
    /// </summary>
    internal static class TemplateAttackHitFx
    {
        private static bool s_active;
        private static Player s_caster;
        private static int s_frame;
        private static int s_sent;
        private static Vector3 s_lastPos;

        /// <summary>模板招结算窗口开始（仅近战/范围生效；非此类立即保持关闭）。</summary>
        public static void Begin(Player caster, int attackType)
        {
            s_active = false;
            s_caster = null;
            s_sent = 0;
            if (caster == null) return;
            if (!TemplateAttackHitFxRules.IsEligibleAttackType(attackType)) return;
            s_active = true;
            s_caster = caster;
            s_frame = Time.frameCount;
            s_sent = 0;
            s_lastPos = Vector3.zero;
        }

        /// <summary>模板招结算窗口结束。</summary>
        public static void End()
        {
            s_active = false;
            s_caster = null;
            s_sent = 0;
        }

        /// <summary>Character.Damage Postfix 回调：只读这一击事实，合格则发一包命中火花。</summary>
        public static void OnCharacterDamaged(Character victim, HitData hit)
        {
            if (!s_active || victim == null || hit == null) return;
            // 结算窗口只活在同一帧（StartWithoutAnimation 同步结算）：异常跳过 End 也不会跨帧残留
            if (Time.frameCount != s_frame) return;
            Player caster = s_caster;
            if (caster == null) return;
            Character attacker = hit.GetAttacker();
            if (attacker == null || attacker != caster) return;
            if (victim == caster) return;
            // 嵌套技能载荷伤害（SkillHitScope 内）不再重复发火花
            if (SkillHitScope.IsActive) return;
            if (!TemplateAttackHitFxRules.CanSendMore(s_sent)) return;
            Vector3 pos = hit.m_point;
            if (pos.sqrMagnitude < 1e-6f)
                pos = victim.transform.position + Vector3.up * TemplateAttackHitFxRules.FallbackHitYOffsetMeters;
            if (s_sent > 0 && TemplateAttackHitFxRules.IsDuplicate(
                    new DdVec3(s_lastPos.x, s_lastPos.y, s_lastPos.z),
                    new DdVec3(pos.x, pos.y, pos.z))) return;
            s_sent++;
            s_lastPos = pos;
            RemoteCastFxRuntime.SendPointFx(caster, "", TemplateAttackHitFxRules.SparkFxKind, pos);
        }
    }
}
