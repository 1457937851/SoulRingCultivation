using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 需求 truebody-v1 §A3「卡住 2s 且持续按住方向键 ⇒ 自动脱困」的离线单测：
    /// 阈值/累计/窗口/防抖的唯一真源 = <see cref="TrueBodyStuckEscapeRules"/>（零 Unity 依赖），
    /// 宿主 src/TrueBodyCollider.cs 只采集「方向输入 / 水平速度 / 是否可逃生」并执行缩小-恢复。
    /// </summary>
    public sealed class TrueBodyStuckEscapeRulesTests
    {
        private const float Dt = 0.25f;   // 必须 <= TrueBodyStuckEscapeRules.MaxFrameDeltaSeconds（跳帧帧不累计）

        private static StuckEscapeState Run(
            int steps, ref float now, float dt = Dt, bool canEscape = true, bool hasInput = true, float speed = 0f,
            StuckEscapeState? seed = null)
        {
            StuckEscapeState state = seed.HasValue ? seed.Value : StuckEscapeState.Fresh;
            for (int i = 0; i < steps; i++)
            {
                now += dt;
                StuckEscapeState next;
                TrueBodyStuckEscapeRules.Step(state, now, dt, canEscape, hasInput, speed, out next);
                state = next;
            }
            return state;
        }

        /// <summary>跑 steps 帧并统计 BeginEscape 次数（只看末态会被「触发→窗口结束」的抖动假绿）。</summary>
        private static int CountBeginEscapes(int steps, ref float now, StuckEscapeState seed, out StuckEscapeState final)
        {
            StuckEscapeState state = seed;
            int begins = 0;
            for (int i = 0; i < steps; i++)
            {
                now += Dt;
                StuckEscapeState next;
                if (TrueBodyStuckEscapeRules.Step(state, now, Dt, true, true, 0f, out next) == StuckEscapeAction.BeginEscape) begins++;
                state = next;
            }
            final = state;
            return begins;
        }

        [Fact]
        public void Step_TriggerAfterThresholdSecondsOfInputWithoutMovement()
        {
            float now = 0f;
            StuckEscapeState state = StuckEscapeState.Fresh;

            // 2.0s 阈值：前 7 个 0.25s 不触发（累计 1.75s），第 8 个刚好到 2.0s ⇒ BeginEscape
            for (int i = 1; i <= 7; i++)
            {
                now += Dt;
                StuckEscapeState next;
                StuckEscapeAction action = TrueBodyStuckEscapeRules.Step(state, now, Dt, true, true, 0f, out next);
                Assert.Equal(StuckEscapeAction.None, action);
                state = next;
            }
            float triggerAt = now + Dt;
            StuckEscapeState after;
            StuckEscapeAction trigger = TrueBodyStuckEscapeRules.Step(state, triggerAt, Dt, true, true, 0f, out after);

            Assert.Equal(StuckEscapeAction.BeginEscape, trigger);
            Assert.True(after.Escaping);
            Assert.Equal(triggerAt + TrueBodyStuckEscapeRules.EscapeHoldSeconds, after.EscapeUntil, 3);
            Assert.Equal(0f, after.StuckSeconds);   // 触发后累计清零，防「刚结束立刻二次触发」
        }

        [Fact]
        public void Step_MovingPlayerNeverTriggers()
        {
            float now = 0f;
            StuckEscapeState state = Run(60, ref now, speed: 1.0f);
            Assert.False(state.Escaping);
            Assert.Equal(0f, state.StuckSeconds);
        }

        [Fact]
        public void Step_SpeedAtThresholdCountsAsMoving()
        {
            // 边界：正好 0.3m/s 视为「在动」（>= 判据），不累计
            float now = 0f;
            StuckEscapeState state = Run(10, ref now, speed: TrueBodyStuckEscapeRules.MinMoveSpeed);
            Assert.False(state.Escaping);
            Assert.Equal(0f, state.StuckSeconds);
        }

        [Fact]
        public void Step_ReleasingInputResetsAccumulation()
        {
            float now = 0f;
            StuckEscapeState state = Run(6, ref now);                    // 累计 1.5s
            Assert.Equal(1.5f, state.StuckSeconds, 3);

            now += Dt;
            StuckEscapeState next;
            TrueBodyStuckEscapeRules.Step(state, now, Dt, true, false, 0f, out next);   // 松手
            Assert.Equal(0f, next.StuckSeconds);

            StuckEscapeState after = Run(6, ref now, seed: next);        // 再按 1.5s
            Assert.False(after.Escaping);
        }

        [Fact]
        public void Step_WindowEndAsksHostToProbeBeforeRestoring()
        {
            float now = 2f;
            StuckEscapeState escaping = new StuckEscapeState
            {
                Escaping = true,
                EscapeUntil = now + TrueBodyStuckEscapeRules.EscapeHoldSeconds,
                StuckSeconds = 0f,
                CooldownUntil = 0f
            };

            StuckEscapeState still;
            Assert.Equal(StuckEscapeAction.None,
                TrueBodyStuckEscapeRules.Step(escaping, now + 0.1f, Dt, true, true, 0f, out still));
            Assert.True(still.Escaping);

            // 窗口到期：不许直接回弹（需求 §A3：回弹前必须重叠检测）⇒ 先回 TryRestore，状态仍保持「缩着」
            float endAt = now + TrueBodyStuckEscapeRules.EscapeHoldSeconds;
            StuckEscapeState pending;
            Assert.Equal(StuckEscapeAction.TryRestore,
                TrueBodyStuckEscapeRules.Step(escaping, endAt, Dt, true, true, 0f, out pending));
            Assert.True(pending.Escaping, "探针还没说话，状态必须仍是「缩着」（否则宿主会直接把胶囊写回）");
            Assert.Equal(endAt, pending.EscapeUntil, 3);

            // 探针说没重叠 ⇒ ConfirmRestore 才真正收尾（清逃生态 + 进防抖冷却）
            StuckEscapeState ended;
            Assert.Equal(StuckEscapeAction.EndEscape,
                TrueBodyStuckEscapeRules.ConfirmRestore(pending, endAt, out ended));
            Assert.False(ended.Escaping);
            Assert.Equal(0f, ended.EscapeUntil);
            Assert.Equal(endAt + TrueBodyStuckEscapeRules.EscapeCooldownSeconds, ended.CooldownUntil, 3);
            Assert.Equal(0, ended.BlockedAttempts);
        }

        [Fact]
        public void Step_DebouncesForCooldownAfterEscapeEnds()
        {
            // 断言口径：必须数「这 15 步里有没有出现 BeginEscape」，不能只看末态——
            // 只看末态时，变异「取消防抖冷却」会形成「2s 又触发 → 0.8s 窗口结束 → 末态 Escaping=false」而假绿。
            // 脱困后仍在原地按方向键（还在卡）：冷却期内绝不重复触发，冷却一过才允许再次累计
            float endAt = 10f;
            float now = endAt;
            StuckEscapeState state = new StuckEscapeState
            {
                Escaping = true,
                EscapeUntil = endAt,
                CooldownUntil = 0f
            };

            StuckEscapeState pending;
            Assert.Equal(StuckEscapeAction.TryRestore,
                TrueBodyStuckEscapeRules.Step(state, endAt, Dt, true, true, 0f, out pending));
            StuckEscapeState ended;
            Assert.Equal(StuckEscapeAction.EndEscape,
                TrueBodyStuckEscapeRules.ConfirmRestore(pending, endAt, out ended));

            // 冷却期 4s 内：连跑 15 步（3.75s）都不许再触发
            StuckEscapeState during;
            int beginsInCooldown = CountBeginEscapes(15, ref now, ended, out during);
            Assert.Equal(0, beginsInCooldown);
            Assert.False(during.Escaping);

            // 冷却结束后再累计满 2s（8 × 0.25s）⇒ 允许再次触发（脱困兜底不是一次性的）
            float cooldownEnd = ended.CooldownUntil;
            now = cooldownEnd;
            StuckEscapeState again;
            int beginsAfterCooldown = CountBeginEscapes(8, ref now, during, out again);
            Assert.Equal(1, beginsAfterCooldown);
            Assert.True(again.Escaping, "冷却结束后应允许再次触发（否则第二次卡住就没人救）");
        }

        [Fact]
        public void Step_LeavingTrueBodyResetsState()
        {
            float now = 5f;
            StuckEscapeState state = new StuckEscapeState { StuckSeconds = 1.8f, CooldownUntil = 0f };

            StuckEscapeState next;
            Assert.Equal(StuckEscapeAction.None,
                TrueBodyStuckEscapeRules.Step(state, now, Dt, false, true, 0f, out next));
            Assert.Equal(0f, next.StuckSeconds);
            Assert.False(next.Escaping);
        }

        [Fact]
        public void Step_LeavingTrueBodyWhileEscaping_AsksHostToRestoreCollider()
        {
            // 逃生窗口内真身结束/上飞行：必须显式回 EndEscape，宿主才会把胶囊写回本体尺寸
            StuckEscapeState state = new StuckEscapeState { Escaping = true, EscapeUntil = 100f };
            StuckEscapeState next;
            Assert.Equal(StuckEscapeAction.EndEscape,
                TrueBodyStuckEscapeRules.Step(state, 5f, Dt, false, true, 0f, out next));
            Assert.False(next.Escaping);
        }

        [Fact]
        public void Step_HugeFrameDeltaNeitherAccumulatesNorResets()
        {
            // 卡帧/读条跳帧（dt > 0.25s）：不累计（防一次 5s 跳帧就触发），也不清零（别浪费已攒的 1.9s）
            StuckEscapeState state = new StuckEscapeState { StuckSeconds = 1.9f };
            StuckEscapeState next;
            Assert.Equal(StuckEscapeAction.None,
                TrueBodyStuckEscapeRules.Step(state, 10f, 5f, true, true, 0f, out next));
            Assert.Equal(1.9f, next.StuckSeconds, 3);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(0f)]
        [InlineData(-1f)]
        public void Step_DirtyDeltaTimeKeepsStateUntouched(float dt)
        {
            StuckEscapeState state = new StuckEscapeState { StuckSeconds = 1.2f };
            StuckEscapeState next;
            Assert.Equal(StuckEscapeAction.None,
                TrueBodyStuckEscapeRules.Step(state, 10f, dt, true, true, 0f, out next));
            Assert.Equal(1.2f, next.StuckSeconds, 3);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        public void Step_DirtySpeedNeverTriggers(float speed)
        {
            // 速度不可信 ⇒ 绝不凭脏数据缩胶囊
            StuckEscapeState state = new StuckEscapeState { StuckSeconds = 1.9f };
            StuckEscapeState next;
            Assert.Equal(StuckEscapeAction.None,
                TrueBodyStuckEscapeRules.Step(state, 10f, Dt, true, true, speed, out next));
            Assert.False(next.Escaping);
            Assert.Equal(1.9f, next.StuckSeconds, 3);
        }

        // ============================================================================================
        // 回弹被重叠检测拒绝（R1-3：不得无条件写回）
        // ============================================================================================

        [Fact]
        public void ExtendAfterBlocked_ExtendsWindowAndKeepsShrinking()
        {
            float now = 10f;
            var state = new StuckEscapeState { Escaping = true, EscapeUntil = now, BlockedAttempts = 0 };
            StuckEscapeState next;
            int attempts;

            Assert.Equal(StuckEscapeAction.None, TrueBodyStuckEscapeRules.ExtendAfterBlocked(state, now, out next, out attempts));
            Assert.Equal(1, attempts);
            Assert.True(next.Escaping);
            Assert.Equal(now + TrueBodyStuckEscapeRules.EscapeHoldSeconds, next.EscapeUntil, 3);
            Assert.True(TrueBodyStuckEscapeRules.IsEscapingAt(next, now + 0.1f), "延长窗口内必须继续写缩小的胶囊");
        }

        [Fact]
        public void ExtendAfterBlocked_GivesUpAfterMaxAttempts()
        {
            float now = 10f;
            var state = new StuckEscapeState { Escaping = true, EscapeUntil = now, BlockedAttempts = 0 };
            StuckEscapeState next = state;
            int attempts = 0;
            StuckEscapeAction action = StuckEscapeAction.None;

            for (int i = 0; i < TrueBodyStuckEscapeRules.MaxRestoreAttempts; i++)
            {
                now += TrueBodyStuckEscapeRules.EscapeHoldSeconds;
                action = TrueBodyStuckEscapeRules.ExtendAfterBlocked(next, now, out next, out attempts);
            }

            Assert.Equal(StuckEscapeAction.GiveUpShrunk, action);
            Assert.Equal(TrueBodyStuckEscapeRules.MaxRestoreAttempts, attempts);
            Assert.True(next.Escaping);
            Assert.True(float.IsPositiveInfinity(next.EscapeUntil), "放弃回弹 ⇒ 窗口到 +∞（保持缩小）");
            Assert.True(TrueBodyStuckEscapeRules.IsEscapingAt(next, 1e6f), "放弃后必须一直缩着，直到真身结束");

            // 放弃后再怎么按方向键也不再触发/回弹
            StuckEscapeState after;
            Assert.Equal(StuckEscapeAction.None, TrueBodyStuckEscapeRules.Step(next, now + 3f, Dt, true, true, 0f, out after));
            Assert.True(after.Escaping);
        }

        [Fact]
        public void GiveUpShrunk_EndsWhenTrueBodyEnds()
        {
            // 兜底出口：真身结束 ⇒ canEscape=false ⇒ EndEscape，由 EndTrueBody/Restore 无条件写回原值
            var state = new StuckEscapeState { Escaping = true, EscapeUntil = float.PositiveInfinity, BlockedAttempts = 3 };
            StuckEscapeState next;
            Assert.Equal(StuckEscapeAction.EndEscape,
                TrueBodyStuckEscapeRules.Step(state, 99f, Dt, false, true, 0f, out next));
            Assert.False(next.Escaping);
            Assert.Equal(0, next.BlockedAttempts);
        }

        [Fact]
        public void ConfirmRestoreAndExtend_AreSafeOutsideEscape()
        {
            StuckEscapeState next;
            Assert.Equal(StuckEscapeAction.None, TrueBodyStuckEscapeRules.ConfirmRestore(StuckEscapeState.Fresh, 5f, out next));
            Assert.False(next.Escaping);

            int attempts;
            Assert.Equal(StuckEscapeAction.None, TrueBodyStuckEscapeRules.ExtendAfterBlocked(StuckEscapeState.Fresh, 5f, out next, out attempts));
            Assert.Equal(0, attempts);
        }

        [Fact]
        public void BeginEscape_ResetsBlockedAttempts()
        {
            // 新一轮逃生必须从 0 计数，否则上一轮的失败次数会把这轮直接推到「放弃」
            var state = new StuckEscapeState
            {
                Escaping = false,
                StuckSeconds = TrueBodyStuckEscapeRules.StuckThresholdSeconds,
                CooldownUntil = 0f,
                BlockedAttempts = 2
            };
            StuckEscapeState next;
            Assert.Equal(StuckEscapeAction.BeginEscape,
                TrueBodyStuckEscapeRules.Step(state, 20f, Dt, true, true, 0f, out next));
            Assert.Equal(0, next.BlockedAttempts);
        }

        [Fact]
        public void IsEscapingAt_MatchesWindowSemantics()
        {
            var state = new StuckEscapeState { Escaping = true, EscapeUntil = 10f };
            Assert.True(TrueBodyStuckEscapeRules.IsEscapingAt(state, 9.9f));
            Assert.False(TrueBodyStuckEscapeRules.IsEscapingAt(state, 10f));
            Assert.False(TrueBodyStuckEscapeRules.IsEscapingAt(StuckEscapeState.Fresh, 1f));
            Assert.False(TrueBodyStuckEscapeRules.IsEscapingAt(state, float.NaN));
        }

        [Fact]
        public void PlayerMessage_IsChineseAndNonEmpty()
        {
            Assert.False(string.IsNullOrWhiteSpace(TrueBodyStuckEscapeRules.PlayerMessage));
            Assert.Contains("碰撞体", TrueBodyStuckEscapeRules.PlayerMessage);
        }

        [Fact]
        public void GiveUpMessage_IsChineseAndDistinctFromBeginMessage()
        {
            // R2-4：放弃回弹时要告诉玩家「会一直缩着」，不能与「已帮你脱困」共用一句话
            Assert.False(string.IsNullOrWhiteSpace(TrueBodyStuckEscapeRules.GiveUpMessage));
            Assert.Contains("缩小", TrueBodyStuckEscapeRules.GiveUpMessage);
            Assert.NotEqual(TrueBodyStuckEscapeRules.PlayerMessage, TrueBodyStuckEscapeRules.GiveUpMessage);
        }

        [Fact]
        public void Thresholds_MatchProductContract()
        {
            // 需求 §A3 明写「建议 2 秒」；窗口/防抖是手感常量，改动必须同步改本断言与需求
            Assert.Equal(2f, TrueBodyStuckEscapeRules.StuckThresholdSeconds);
            Assert.True(TrueBodyStuckEscapeRules.EscapeHoldSeconds > 0f);
            Assert.True(TrueBodyStuckEscapeRules.EscapeCooldownSeconds >= TrueBodyStuckEscapeRules.EscapeHoldSeconds);
        }
    }
}
