using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // C 波 · S7 · C7（多段跳）宿主运行时。
    //
    // 设计口径（c-wave-spec §7.3，A7 已拍板）：
    //   - 每次空中跳 = 扣 `air_jump_spirit` 魂力 **+ 走原版体力**（ForceJump → OnJump 扣 m_jumpStaminaUsage）。
    //     双重扣费是设计口径不是 bug：体力是原版跳跃成本，魂力是「空中再蹬一脚」的额外成本。
    //   - 次数（air_jump_count）由施放回满、落地重置（G3：由每帧 ticker 判，不是按跳时惰性判）、
    //     开关关闭/到期/魂尽 ⇒ 清零（G4，toggle ticker 关掉开关后本表见 IsActive 假即清）。
    //   - 裁决算术单源 = Core `AirJumpRules.ResolveAirJump`（max(currentVy, upSpeed)，绝不叠加 ⇒ 防连跳无限升高）。
    //   - 零 ZDO / 零 RPC：跳跃是本地物理，位置由 owner 正常同步。
    // ============================================================================================

    /// <summary>多段跳的宿主（静态门面：登记、每帧重置、清场）+ Character.Jump Prefix。</summary>
    public static class AirJumpRuntime
    {
        /// <summary>单个玩家的多段跳态（纯内存，不落存档；退世界/重生由 ClearAll 确定性清场）。</summary>
        private sealed class JumpState
        {
            public Player Player;
            public string SkillId = "";
            public AirJumpSpec Spec = new AirJumpSpec();
            /// <summary>剩余空中跳次数（落地回满 = Spec.Count）。</summary>
            public int ChargesLeft;
            /// <summary>上一次空中跳成功的时刻（按压边沿门的间隔基准）。</summary>
            public float LastAirJumpAt = float.NegativeInfinity;
            /// <summary>最近一次拒绝浮字的时刻（0.5s 节流，防按住时刷屏）。</summary>
            public float LastDenyAt = float.NegativeInfinity;
        }

        private static readonly Dictionary<int, JumpState> s_states = new Dictionary<int, JumpState>();

        /// <summary>ForceJump → OnJump 链的防御闸（若未来 OnJump 回跳 Jump，避免原地递归；本代无该链，纯防御）。</summary>
        private static bool s_applying;

        /// <summary>刚体反射（照 TraversalRuntime.cs:19 同款：静态懒加载一次，命中后零开销）。</summary>
        private static readonly FieldInfo BodyField = typeof(Character).GetField(
            "m_body", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>在册玩家数（审计/测试）。</summary>
        public static int ActiveCount { get { return s_states.Count; } }

        /// <summary>
        /// `special_handler=air_jump` 的消费口。施放 = 登记/刷新 profile 并把次数回满（重放即回满）。
        /// 载荷参数只从载荷块读（<see cref="AirJumpPayload"/> 单源）。
        /// </summary>
        public static bool Handle(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return false;
            Player caster = ctx.Caster;

            // 试放抑制态不写状态（与所有写本体状态的运行时同一条纪律：27g / 规格 §0.3-5）。
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(caster))) return true;

            AirJumpSpec spec = AirJumpPayload.ResolveFromPlan(ctx.Plan);
            int id = caster.GetInstanceID();
            JumpState st;
            if (!s_states.TryGetValue(id, out st))
            {
                st = new JumpState();
                s_states[id] = st;
            }
            st.Player = caster;
            st.SkillId = ctx.Plan.SkillId;
            st.Spec = spec;
            st.ChargesLeft = spec.Count;
            // 片 4c-3（A9）：v3 开关技迁移行（`toggle_origin=1`）⇒ 域活性账本 Enter。
            // 次数门的 IsActive（Tick 与 Jump Prefix 两处）经双源门面读到它；条目到期/魂尽/换魂
            // 被小 ticker 退掉 ⇒ 次数清零（G4）。
            SkillSystem.FeedHookZoneActivity(ctx);
            return true;
        }

        /// <summary>
        /// 每帧 ticker（挂 <c>DouluoDalu.cs</c> 且**晚于** <c>TickToggles</c>，m24 顺序锁）：
        /// ① 开关活跃且「落地」（含水面/附着/船/骑乘，<see cref="AirJumpRules.ShouldResetCharges"/>）⇒ 次数回满；
        /// ② 开关不活跃 ⇒ 次数清零（G4）。
        /// </summary>
        public static void Tick(Player player, SoulState soul)
        {
            if (player == null) { ClearAll(); return; }
            int id = player.GetInstanceID();
            JumpState st;
            if (!s_states.TryGetValue(id, out st)) return;
            if (st == null || st.Player != player) { s_states.Remove(id); return; }

            if (SkillToggleRuntime.IsActive(id, st.SkillId))
            {
                if (AirJumpRules.ShouldResetCharges(
                        player.IsOnGround(), player.IsSwimming(), player.IsAttached(), player.IsAttachedToShip()))
                {
                    st.ChargesLeft = st.Spec.Count;
                }
            }
            else
            {
                st.ChargesLeft = 0;
            }
        }

        /// <summary>退世界清场（挂 <see cref="SkillSpecialHooks.ResetOnExitWorld"/>）。</summary>
        public static void ClearAll()
        {
            s_states.Clear();
        }

        /// <summary>拒绝浮字（0.5s 节流；一次按压的「次数用完」只提示一次）。</summary>
        private static void TryDenyHint(JumpState st, AirJumpDenyReason reason, float now)
        {
            if (now - st.LastDenyAt < 0.5f) return;
            st.LastDenyAt = now;
            string text = AirJumpRules.DenyReasonText(reason);
            if (!string.IsNullOrEmpty(text)) DouluoPlugin.ShowMsg(text);
        }

        // ---------------- Harmony：Character.Jump(bool) Prefix（本波唯一新增 Harmony 目标） ----------------

        [HarmonyPatch(typeof(Character), "Jump", typeof(bool))]
        private static class JumpPatch
        {
            /// <summary>
            /// 门序是命门（规格 §7.3-4）：
            /// ① 防御闸 / 非本地玩家 ⇒ 放行；② 在地面 ⇒ 放行（正常跳）；
            /// ③ 无激活 air_jump ⇒ 放行；④ 超重/翻滚/踉跄/死亡 ⇒ 放行（交原版挡）；
            /// ⑤ 按压边沿门不满足（非本帧按下 / 连按间隔不足）⇒ 放行（原版空中跳无分支，等价无事）；
            /// ⑥ 决策拒绝 ⇒ 浮字 + 跳过原版；⑦ 允许 ⇒ 扣魂 + ForceJump + 次数 −1 + 跳过原版。
            /// </summary>
            private static void Prefix(Character __instance, bool force, ref bool __runOriginal)
            {
                if (!__runOriginal) return;
                if (s_applying) return;                                   // ① 防御闸
                if (__instance != Player.m_localPlayer) return;           // ① 只服务本地玩家
                Player player = __instance as Player;
                if (player == null) return;

                if (player.IsOnGround()) return;                          // ② 正常跳

                int id = player.GetInstanceID();
                JumpState st;
                if (!s_states.TryGetValue(id, out st) || st == null || st.Player != player) return;   // ③ 无 profile
                if (!SkillToggleRuntime.IsActive(id, st.SkillId)) return;                             // ③ 开关没开

                if (player.IsEncumbered() || player.InDodge() || player.IsStaggering() || player.IsDead()) return;  // ④

                if (!AirJumpRules.IsPressAllowed(ZInput.GetButtonDown("Jump"), Time.time, st.LastAirJumpAt)) return; // ⑤

                SoulState soul = SoulState.Local ?? SoulState.Ensure(player);
                if (soul == null) return;

                // 扣魂走统一计价口（SpendSpirit 读账本折扣并核销 spirit_cost_pct 次数，先例 DdPersistentZone drain）。
                float cost = SkillSystem.SpendSpirit(soul, st.Spec.SpiritCost);

                float vy = 0f;
                Rigidbody rb = BodyField != null ? BodyField.GetValue(__instance) as Rigidbody : null;
                if (rb != null) vy = rb.linearVelocity.y;

                AirJumpDecision decision = AirJumpRules.ResolveAirJump(
                    soul.Spirit, cost, st.ChargesLeft, st.Spec.UpSpeed, vy);

                if (!decision.Allowed)                                    // ⑥ 拒绝：不消耗资源
                {
                    __runOriginal = false;
                    TryDenyHint(st, decision.Reason, Time.time);
                    return;
                }

                // ⑦ 允许：先扣魂（决策已判足），再 ForceJump（原版路径：写刚体 + ResetGroundContact + OnJump 扣体力）。
                __runOriginal = false;
                soul.Spirit -= decision.SpendSpirit;
                soul.Save();
                st.ChargesLeft--;
                st.LastAirJumpAt = Time.time;

                s_applying = true;
                try
                {
                    player.ForceJump(new Vector3(0f, decision.NewVerticalVel, 0f), true);
                }
                finally
                {
                    s_applying = false;
                }
            }
        }
    }
}
