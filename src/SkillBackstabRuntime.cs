using System;

namespace DouluoDalu
{
    // P2 波 · 片 3 · P2-4 宿主侧：把「强制背刺旗标」接到既有背刺判定（零新调用点、零新同步）。
    //
    // 旗标表单源 = SkillPrimitiveRunner.SetFlag / PeekFlag / TryConsumeFlag（数据面 set_cooldown_or_flag 写同一张表）。
    // 读法：PassiveRuntime.EvaluateAndApplyBackstab 的 HasBackstabFlag ← IsForced（该函数的唯一调用点在 CombatPatches，
    //       平砍与魂技都走同一条 Character.Damage Prefix ⇒ 一处接线覆盖两路）。
    // 核销：CombatPatches 本地玩家分支「出伤即清」（一击一次；即便旗标 TTL 未到也不会连续两发强制）。
    public static class SkillBackstabRuntime
    {
        // 只读查询：旗标存在且未过期 ⇒ 本发强制视为背刺（不删条目）。
        public static bool IsForced(SoulState soul)
        {
            return SkillPrimitiveRunner.PeekFlag(soul, SkillBackstabRules.FlagForceBackstab);
        }

        // 出伤核销：一次性消费（读后即 remove，TTL 只管「最迟多久作废」）。
        public static bool ConsumeOnHit(SoulState soul)
        {
            float value;
            return SkillPrimitiveRunner.TryConsumeFlag(soul, SkillBackstabRules.FlagForceBackstab, out value);
        }
    }
}
