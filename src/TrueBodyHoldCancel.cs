using System;
using UnityEngine;

namespace DouluoDalu
{
    // 真身期长按真身键（slot7，默认 I）= 提前解除真身（尘 2026-12-07 拍板）。
    //
    // 为什么只在这一处：真身键的「本帧刚按下」施放点有两处（瞄准分支 DouluoDalu.cs:1612 附近 /
    // 直发分支 DouluoDalu.cs:1622 附近），但「按住不放」是**每帧都要看**的连续量，塞进任一分支都会
    // 漏掉另一条，所以统一挂在主循环每帧 tick 区（紧贴 TrueBodyInput.Tick），两个施放分支零改动。
    //
    // 短按语义不变：未达阈值即松开 ⇒ 本类不动作；按键那一帧照旧走 Cast → TrueBody →「武魂真身持续中」。
    // 本类不拦 Cast、不写 Cooldowns、不动 TrueBodyReady。
    //
    // 提前解除只做一件事：调 SkillSystem.EndTrueBody（与到期 / 死亡 / 切魂同一个收尾入口）⇒
    // 冷却 TrueBodyReady 不动（开身时已写死 now + cd）、虚弱照常施加（EndTrueBody 内 TrueBodyWeakness.OnEnded）。
    public static class TrueBodyHoldCancel
    {
        /// <summary>阈值（秒）。唯一真源在 Core（<see cref="TrueBodyHoldCancelRules.HoldSeconds"/>）。</summary>
        public const float HoldToCancelSeconds = TrueBodyHoldCancelRules.HoldSeconds;

        // 本次「真身期内按住真身键」已累计秒数；松开 / 真身结束 / 触发后归零。
        private static float s_heldSeconds = 0f;

        /// <summary>清零计时（退世界 / 切魂兜底；真身结束本身由 active 变假自动归零，这里只是同口径双保险）。</summary>
        public static void Reset()
        {
            s_heldSeconds = 0f;
        }

        /// <summary>
        /// 每帧轮询（DouluoDalu.Update 调用，全仓唯一调用点）。
        /// <para><paramref name="inputBlocked"/> = 打字 / 模态弹窗打开（主循环的 suppressGameHotkeys）：
        /// 此时 <see cref="ShortcutInput.IsHeld"/> 自身返回 false，与其余热键同一道门（简报「isTyping 不累计」）。</para>
        /// </summary>
        public static void Tick(Player player, SoulState soul, bool inputBlocked)
        {
            if (player == null || soul == null) { s_heldSeconds = 0f; return; }
            // 真身态唯一口径（真源同 PassiveEngine / SkillTrueBodyVariantRules）：Time.time < TrueBodyUntil
            bool active = Time.time < soul.TrueBodyUntil;
            // IsHeld = 「现在仍完整按住」+ isTyping 门 + 修饰键全按住（绝不自己造按键读取）
            bool keyHeld = ShortcutInput.IsHeld(DouluoPlugin.SlotShortcut(SkillSlotRules.TrueBodySlot), inputBlocked);
            float next = TrueBodyHoldCancelRules.Accumulate(keyHeld, active, s_heldSeconds, Time.deltaTime);
            bool cancel = TrueBodyHoldCancelRules.ShouldCancel(active, keyHeld, next, HoldToCancelSeconds);
            // 触发即清零（防按住不放连发）。清零排在实际关身之前：即便 EndTrueBody 中途抛异常，
            // 也不会留下「已调用但计时仍在阈值上」的半触发态。
            s_heldSeconds = cancel ? 0f : next;
            if (!cancel) return;
            // 幂等守卫：EndTrueBody **不幂等**——内部对每个已学主动魂技裸写 soul.Cooldowns[order] = now + cd，
            // 第二次调用会把所有技能冷却重新顶满（虚弱那半边有快照一次性消费保护，CD 这半边没有）。
            // 所以出口前再核一次真身窗口：窗口已关（同帧被 TickTrueBody 到期收掉 / 其它路径刚关）就不重复调。
            if (Time.time >= soul.TrueBodyUntil) return;
            try
            {
                SkillSystem.EndTrueBody(soul, player);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueBody] hold-to-cancel EndTrueBody failed: " + e.Message);
                return;
            }
            DouluoPlugin.ShowMsg("真身已提前解除（进入冷却）");
        }
    }
}
