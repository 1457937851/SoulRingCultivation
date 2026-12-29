using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 需求 truebody-v1 §A3 · R2-3「真身结束回弹受阻 ⇒ 延迟写回 + 超时兜底」的离线单测：
    /// 判定与计时的唯一真源 = <see cref="TrueBodyRestorePendingRules"/>（零 Unity 依赖），
    /// 宿主 src/TrueBodyCollider.cs 只负责「探针 + 读写 + 日志」，接线由 TrueBodyT2WiringLockTests 锁。
    ///
    /// 为什么必须有这一层：真身结束时若玩家正卡在矮洞里（逃生缩小态，世界高 ≈1.02m），一步写回 1.85m
    /// 会让 PhysX 去穿透把玩家弹飞/挤进地形；但「永远缩着」又会把命中距离与 AI 瞄准长期做小 ⇒
    /// 所以既要延迟，又必须有硬超时。
    /// </summary>
    public sealed class TrueBodyRestorePendingRulesTests
    {
        [Fact]
        public void MaxWait_IsFiveSeconds()
        {
            // 产品契约：5 秒兜底（改了必须同步改需求与端内清单）
            Assert.Equal(5f, TrueBodyRestorePendingRules.MaxWaitSeconds);
        }

        [Fact]
        public void Begin_MarksPendingWithDeadline()
        {
            RestorePendingState st = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, 100f);
            Assert.True(st.Pending);
            Assert.Equal(105f, st.Deadline, 3);
            Assert.Equal(0, st.Attempts);
        }

        [Fact]
        public void Begin_Twice_DoesNotExtendDeadline()
        {
            // 连续受阻（每帧都会 Begin 一次）绝不能把 5s 上限无限顺延
            RestorePendingState first = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, 100f);
            RestorePendingState second = TrueBodyRestorePendingRules.Begin(first, 104f);
            Assert.Equal(first.Deadline, second.Deadline, 3);
            Assert.Equal(0, second.Attempts);
        }

        [Fact]
        public void Begin_DirtyTime_CannotHangForever()
        {
            // 时间脏数据 ⇒ 截止时刻落 0（时间恢复有限后的第一次 Step 立刻强制写回），绝不设 +∞
            RestorePendingState st = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, float.NaN);
            Assert.True(st.Pending);
            Assert.False(float.IsPositiveInfinity(st.Deadline));
            Assert.Equal(0f, st.Deadline);
        }

        [Fact]
        public void Step_NotPending_ReturnsNone()
        {
            RestorePendingState next;
            Assert.Equal(RestorePendingAction.None,
                TrueBodyRestorePendingRules.Step(RestorePendingState.Fresh, 10f, false, out next));
            Assert.False(next.Pending);
        }

        [Fact]
        public void Step_Blocked_WaitsAndCountsAttempts()
        {
            RestorePendingState st = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, 100f);
            RestorePendingState next;
            Assert.Equal(RestorePendingAction.WaitRetry,
                TrueBodyRestorePendingRules.Step(st, 101f, true, out next));
            Assert.True(next.Pending);
            Assert.Equal(1, next.Attempts);
            Assert.Equal(st.Deadline, next.Deadline, 3);
        }

        [Fact]
        public void Step_Unblocked_RestoresImmediately()
        {
            RestorePendingState st = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, 100f);
            RestorePendingState next;
            Assert.Equal(RestorePendingAction.Restore,
                TrueBodyRestorePendingRules.Step(st, 100.5f, false, out next));
            Assert.False(next.Pending, "放行后必须清掉待还原标记（否则每帧都会再写一次）");
        }

        [Fact]
        public void Step_TimeoutWhileBlocked_ForcesRestore()
        {
            // 超时兜底：宁可被推一下，不能永远缩着
            RestorePendingState st = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, 100f);
            RestorePendingState next;
            Assert.Equal(RestorePendingAction.ForceRestore,
                TrueBodyRestorePendingRules.Step(st, 105f, true, out next));
            Assert.False(next.Pending);

            Assert.True(TrueBodyRestorePendingRules.Step(st, 120f, true, out next) == RestorePendingAction.ForceRestore,
                "超过截止时刻很久也应该仍然是 ForceRestore（不会退化成等待）");
        }

        [Fact]
        public void Step_UnblockedAfterDeadline_StillRestoresWithoutForce()
        {
            // 放行优先：已经不重叠就走正常放行（不必打「强制写回」的 WARNING）
            RestorePendingState st = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, 100f);
            RestorePendingState next;
            Assert.Equal(RestorePendingAction.Restore,
                TrueBodyRestorePendingRules.Step(st, 106f, false, out next));
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void Step_DirtyTime_KeepsStateUntouched(float dirty)
        {
            // 时间脏数据：既不清标记、也不强行写回（绝不在错误时刻制造去穿透推力）
            RestorePendingState st = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, 100f);
            RestorePendingState next;
            Assert.Equal(RestorePendingAction.None,
                TrueBodyRestorePendingRules.Step(st, dirty, true, out next));
            Assert.True(next.Pending);
            Assert.Equal(st.Deadline, next.Deadline, 3);
        }

        [Fact]
        public void Cancel_ClearsState()
        {
            RestorePendingState st = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, 100f);
            RestorePendingState cleared = TrueBodyRestorePendingRules.Cancel();
            Assert.False(cleared.Pending);
            Assert.Equal(0f, cleared.Deadline);
            Assert.False(TrueBodyRestorePendingRules.IsPendingAt(cleared));
            Assert.True(TrueBodyRestorePendingRules.IsPendingAt(st));
        }

        [Fact]
        public void RemainingSeconds_Bounds()
        {
            RestorePendingState st = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, 100f);
            Assert.Equal(5f, TrueBodyRestorePendingRules.RemainingSeconds(st, 100f), 3);
            Assert.Equal(1f, TrueBodyRestorePendingRules.RemainingSeconds(st, 104f), 3);
            Assert.Equal(0f, TrueBodyRestorePendingRules.RemainingSeconds(st, 106f), 3);
            Assert.Equal(0f, TrueBodyRestorePendingRules.RemainingSeconds(RestorePendingState.Fresh, 100f), 3);
            Assert.Equal(0f, TrueBodyRestorePendingRules.RemainingSeconds(st, float.NaN), 3);
        }

        [Fact]
        public void PendingSequence_TypicalHoleScenario()
        {
            // 端内真实序列：洞内真身结束（t=0 受阻）→ 每帧重试（0.02s 步长 × 100 帧 = 2s）→ 玩家走出洞后放行
            RestorePendingState st = TrueBodyRestorePendingRules.Begin(RestorePendingState.Fresh, 0f);
            float now = 0f;
            int waits = 0;
            RestorePendingState next;

            for (int i = 0; i < 100; i++)
            {
                now += 0.02f;
                RestorePendingAction action = TrueBodyRestorePendingRules.Step(st, now, true, out next);
                st = next;
                if (action == RestorePendingAction.WaitRetry) waits++;
            }

            Assert.True(st.Pending, "2s 内一直受阻 ⇒ 仍应处于待还原态（未超时）");
            Assert.Equal(100, waits);
            Assert.Equal(100, st.Attempts);

            // 走出洞口 ⇒ 下一帧放行
            now += 0.02f;
            Assert.Equal(RestorePendingAction.Restore,
                TrueBodyRestorePendingRules.Step(st, now, false, out next));
            Assert.False(next.Pending);
        }
    }
}
