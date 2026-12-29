using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-10 引导矩阵运行时口径 xUnit：移动门单源（lock_move × move_policy）、
    /// 慢移倍率消费、打断源→退费/仍释放全链路（纯层）、状态机松手/打断裁决。
    /// 只锁「矩阵如何决定运行时行为」，Unity 侧 Patch 行为靠端内验证兜底。
    /// </summary>
    public sealed class SkillChannelRuntimeTests
    {
        // ============================================================================================
        // 1. 移动门单源（ResolveMoveGate）：旧 lock_move 与新 move_policy 不打架
        // ============================================================================================

        [Theory]
        // 旧行为矩阵（extras 缺失）：只看 lock_move，1=锁死 0=自由 —— 基线两引导技口径
        [InlineData(true, true, true, SkillChannelMovePolicy.Locked)]    // lock_move=1 → locked
        [InlineData(false, true, false, SkillChannelMovePolicy.Free)]    // lock_move=0 → free（W01_A02 基线）
        [InlineData(true, false, true, SkillChannelMovePolicy.Locked)]   // matrix 缺失 → 仍按 lock_move
        public void MoveGate_LegacyMatrix_UsesLockMoveOnly(bool lockMoveParam, bool legacy, bool expectRoot, SkillChannelMovePolicy expected)
        {
            SkillChannelMatrix legacyMatrix = legacy ? SkillChannelMatrix.Legacy : null;
            SkillChannelMovePolicy policy = SkillChannelMatrixRules.ResolveMoveGate(lockMoveParam, legacyMatrix);
            Assert.Equal(expected, policy);
            Assert.Equal(expectRoot, SkillChannelMatrixRules.NeedsRootChannel(policy));
        }

        [Fact]
        public void MoveGate_ExplicitPolicy_WinsOverLockMove()
        {
            // 显式 slow：即使 lock_move=0（历史写的「自由」）也按减速档走
            SkillChannelMatrix slow = SkillChannelMatrix.FromV3(new SkillDefChannelV3 { MovePolicy = "slow", MoveSlowMult = 0.4f });
            Assert.Equal(SkillChannelMovePolicy.Slow, SkillChannelMatrixRules.ResolveMoveGate(false, slow));
            Assert.False(SkillChannelMatrixRules.NeedsRootChannel(SkillChannelMovePolicy.Slow));

            // 显式 free：即使 lock_move=1 也不封死
            SkillChannelMatrix free = SkillChannelMatrix.FromV3(new SkillDefChannelV3 { MovePolicy = "free" });
            Assert.Equal(SkillChannelMovePolicy.Free, SkillChannelMatrixRules.ResolveMoveGate(true, free));

            // 显式声明 locked 且带任一非缺省矩阵字段（Min>0）⇒ 矩阵说了算：锁死（即使 lock_move=0）
            SkillChannelMatrix locked = SkillChannelMatrix.FromV3(new SkillDefChannelV3 { MovePolicy = "locked", Min = 0.5f });
            Assert.Equal(SkillChannelMovePolicy.Locked, SkillChannelMatrixRules.ResolveMoveGate(false, locked));

            // A1 口径（夜间批·B1 `wjz no root`，2026-12-16）：只写缺省 locked（其余全缺省）= 未声明 ⇒ 矩阵回落
            // Legacy 单例 ⇒ 仍按 lock_move 裁决（lock_move=0 → Free 不 root；lock_move=1 → Locked）。
            SkillChannelMatrix onlyDefaultLocked = SkillChannelMatrix.FromV3(new SkillDefChannelV3 { MovePolicy = "locked" });
            Assert.True(ReferenceEquals(SkillChannelMatrix.Legacy, onlyDefaultLocked));
            Assert.Equal(SkillChannelMovePolicy.Free, SkillChannelMatrixRules.ResolveMoveGate(false, onlyDefaultLocked));
            Assert.Equal(SkillChannelMovePolicy.Locked, SkillChannelMatrixRules.ResolveMoveGate(true, onlyDefaultLocked));
        }

        [Fact]
        public void MoveMultiplier_PerPolicy()
        {
            Assert.Equal(0f, SkillChannelMatrixRules.MoveMultiplier(SkillChannelMovePolicy.Locked, 0.5f), 4);
            Assert.Equal(0.35f, SkillChannelMatrixRules.MoveMultiplier(SkillChannelMovePolicy.Slow, 0.35f), 4);
            Assert.Equal(1f, SkillChannelMatrixRules.MoveMultiplier(SkillChannelMovePolicy.Free, 0.35f), 4);
            // slow 但倍率未设（0）⇒ 缺省慢速档
            Assert.Equal(SkillChannelMatrixRules.DefaultSlowMultiplier,
                SkillChannelMatrixRules.MoveMultiplier(SkillChannelMovePolicy.Slow, 0f), 4);
            // 越界倍率被夹
            Assert.Equal(SkillChannelMatrixRules.MinSlowMultiplier,
                SkillChannelMatrixRules.MoveMultiplier(SkillChannelMovePolicy.Slow, 0.001f), 4);
        }

        // ============================================================================================
        // 2. 打断矩阵：退费基数 = 首扣 + 逐 tick drain；仍释放组合
        // ============================================================================================

        // ============================================================================================
        // 3. 状态机：松手/到期裁决与 RefreshHold 契约
        // ============================================================================================

        [Fact]
        public void RefreshHold_DoesNotFinishState_GuardWindowIgnored()
        {
            var sm = new SkillChannelStateMachine();
            sm.Begin("CUST_CHAN", 6f, false, 0f, 0.5f, 10f);

            // 窗口内松手：不结算（点按开关语义）
            Assert.False(sm.RefreshHold(10.1f, false));
            Assert.True(sm.IsChanneling);

            // 过窗后按住：确认长按，但不结算
            Assert.False(sm.RefreshHold(10.5f, true));
            Assert.True(sm.ConfirmedHold);
            Assert.True(sm.IsChanneling);

            // 过窗后松手：返回 true（应当结算），状态机状态不变（由宿主按矩阵裁决）
            Assert.True(sm.RefreshHold(10.9f, false));
            Assert.True(sm.IsChanneling);
        }

        [Fact]
        public void OnCompleteMode_KeepsChannelingAfterRelease()
        {
            SkillChannelMatrix m = SkillChannelMatrix.FromV3(new SkillDefChannelV3
            {
                Duration = 6f,
                ReleaseMode = "on_complete"
            });
            var sm = new SkillChannelStateMachine();
            sm.SetMatrix(m);
            sm.Begin("CUST_CHAN", 6f, false, 0f, 0.5f, 0f);

            SkillChannelSettle early = sm.SettleOnRelease(1f, true);
            Assert.False(early.EmitFinal);
            Assert.Equal(SkillChannelSettleReason.None, early.Reason);   // 继续引导
            Assert.False(early.Voided);

            SkillChannelSettle expired = sm.SettleOnRelease(6f, false);
            Assert.True(expired.EmitFinal);
            Assert.Equal(SkillChannelSettleReason.Expired, expired.Reason);
        }

        [Fact]
        public void OnReleaseMode_SettlesOnRelease_AndOnExpire()
        {
            SkillChannelMatrix m = SkillChannelMatrix.FromV3(new SkillDefChannelV3 { Duration = 6f });
            var sm = new SkillChannelStateMachine();
            sm.SetMatrix(m);
            sm.Begin("CUST_CHAN", 6f, false, 0f, 0.5f, 0f);

            Assert.True(sm.SettleOnRelease(3f, true).EmitFinal);
            Assert.True(sm.SettleOnRelease(6f, false).EmitFinal);
        }

        // ============================================================================================
        // 4. 引导期矩阵对 StartCooldown / 完成态的影响（纯字段契约）
        // ============================================================================================

        [Fact]
        public void LegacyMatrix_IsRecognizableForZeroOverheadPaths()
        {
            // 消费端靠 IsLegacy 直接跳过轮询/减速门 ⇒ 基线零开销零风险
            Assert.True(SkillChannelMatrix.Legacy.IsLegacy);
            Assert.True(SkillChannelMatrix.FromV3(new SkillDefChannelV3()).IsLegacy);
            // A1：语义全缺省的 channel 归一为 Legacy 单例（引用递回；ResolveMoveGate 引用判据才能成立）
            Assert.True(ReferenceEquals(SkillChannelMatrix.Legacy, SkillChannelMatrix.FromV3(new SkillDefChannelV3())));
            Assert.False(SkillChannelMatrix.FromV3(new SkillDefChannelV3 { Min = 0.5f }).IsLegacy);
            Assert.False(SkillChannelMatrix.FromV3(new SkillDefChannelV3 { MovePolicy = "slow" }).IsLegacy);
        }
    }
}
