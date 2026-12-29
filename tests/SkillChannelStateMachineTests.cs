using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 引导状态机：0.4 秒防误触窗口 / 过窗提前结算 / 右键·Esc·翻滚取消 / 到期·魂力耗尽结算 /
    // 周期命中 / LockMove 开关。输入全部由参数喂进来，不碰 Unity 输入系统。
    public sealed class SkillChannelStateMachineTests
    {
        private static SkillChannelStateMachine Started(
            float maxDuration = 20f,
            bool lockMove = true,
            float spiritDrainPerSec = 0f,
            float tickInterval = 0.5f,
            float now = 0f)
        {
            var machine = new SkillChannelStateMachine();
            machine.Begin("W01_A09", maxDuration, lockMove, spiritDrainPerSec, tickInterval, now);
            return machine;
        }

        private static SkillChannelTick Tick(
            SkillChannelStateMachine machine,
            float now,
            float dt,
            float spirit = 100f,
            bool rightClick = false,
            bool escape = false,
            bool modal = false,
            bool dodge = false)
        {
            return machine.Tick(now, dt, spirit, rightClick, escape, modal, dodge);
        }

        // ---------------- 启动 ----------------

        [Fact]
        public void Begin_StartsChannellingAndHonoursLockMove()
        {
            SkillChannelStateMachine locked = Started(lockMove: true);
            Assert.Equal(SkillChannelState.Channeling, locked.State);
            Assert.True(locked.IsMovementLocked);
            Assert.Equal("W01_A09", locked.SkillId);
            Assert.Equal(20f, locked.MaxDuration);

            // 万剑归宗那一档：不锁移动
            SkillChannelStateMachine free = Started(lockMove: false);
            Assert.Equal(SkillChannelState.Channeling, free.State);
            Assert.False(free.IsMovementLocked);
        }

        [Fact]
        public void Begin_RejectsNonsenseParameters()
        {
            var machine = new SkillChannelStateMachine();
            Assert.Throws<ArgumentOutOfRangeException>(() => machine.Begin("x", 0f, false, 0f, 0f, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => machine.Begin("x", 10f, false, -1f, 0f, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => machine.Begin("x", 10f, false, 0f, -0.5f, 0f));
            Assert.Equal(SkillChannelState.Idle, machine.State);
        }

        [Fact]
        public void GuardSeconds_MatchesTheSharedInputRules()
        {
            Assert.Equal(ChannelInputRules.GuardSeconds, SkillChannelStateMachine.GuardSeconds);
            Assert.Equal(0.4f, SkillChannelStateMachine.GuardSeconds);
        }

        // ---------------- 0.4 秒防误触 vs 过窗提前结算 ----------------

        [Fact]
        public void SecondPress_AtZeroPointThreeNine_IsIgnoredAndChannelKeepsGoing()
        {
            SkillChannelStateMachine machine = Started(now: 0f);
            Assert.Equal(SkillChannelAction.IgnoreGuard, machine.HandlePress(0.39f));
            Assert.Equal(SkillChannelState.Channeling, machine.State);
            Assert.True(machine.IsMovementLocked);
        }

        [Fact]
        public void SecondPress_AtZeroPointFour_SettlesEarlyAndReleasesMovement()
        {
            SkillChannelStateMachine machine = Started(now: 0f);
            Assert.Equal(SkillChannelAction.SettleEarly, machine.HandlePress(0.4f));
            Assert.Equal(SkillChannelState.Finished, machine.State);
            Assert.False(machine.IsMovementLocked);
        }

        [Fact]
        public void PressWhileIdle_ReportsBeginWithoutStartingTheChannel()
        {
            var machine = new SkillChannelStateMachine();
            Assert.Equal(SkillChannelAction.Begin, machine.HandlePress(5f));
            Assert.Equal(SkillChannelState.Idle, machine.State);
        }

        // ---------------- 右键 / Esc / 翻滚取消 ----------------

        [Fact]
        public void RightClick_CancelsImmediately()
        {
            SkillChannelStateMachine machine = Started();
            SkillChannelTick tick = Tick(machine, 0.5f, 0.1f, rightClick: true);
            Assert.Equal(SkillChannelAction.Cancel, tick.Action);
            Assert.Equal(SkillChannelCancelReason.RightClick, tick.CancelReason);
            Assert.True(tick.Settled);
            Assert.False(tick.IsMovementLocked);
            Assert.Equal(SkillChannelState.Finished, machine.State);
        }

        [Fact]
        public void Escape_CancelsOnlyWhenNoModalIsOpen()
        {
            SkillChannelStateMachine blocked = Started();
            SkillChannelTick blockedTick = Tick(blocked, 0.5f, 0.1f, escape: true, modal: true);
            Assert.Equal(SkillChannelAction.None, blockedTick.Action);
            Assert.Equal(SkillChannelCancelReason.None, blockedTick.CancelReason);
            Assert.Equal(SkillChannelState.Channeling, blocked.State);

            SkillChannelStateMachine free = Started();
            SkillChannelTick freeTick = Tick(free, 0.5f, 0.1f, escape: true);
            Assert.Equal(SkillChannelAction.Cancel, freeTick.Action);
            Assert.Equal(SkillChannelCancelReason.Escape, freeTick.CancelReason);
        }

        [Fact]
        public void Dodge_CancelsTheChannel()
        {
            SkillChannelStateMachine machine = Started();
            SkillChannelTick tick = Tick(machine, 0.5f, 0.1f, dodge: true);
            Assert.Equal(SkillChannelAction.Cancel, tick.Action);
            Assert.Equal(SkillChannelCancelReason.Dodge, tick.CancelReason);
        }

        [Fact]
        public void CancelPriority_RightClickWinsOverEscapeAndDodge()
        {
            SkillChannelStateMachine machine = Started();
            SkillChannelTick tick = Tick(machine, 0.5f, 0.1f, rightClick: true, escape: true, dodge: true);
            Assert.Equal(SkillChannelCancelReason.RightClick, tick.CancelReason);
        }

        [Fact]
        public void Cancel_BeatsExpiryAndSpiritDrainInTheSameTick()
        {
            SkillChannelStateMachine machine = Started(maxDuration: 2f, spiritDrainPerSec: 10f);
            SkillChannelTick tick = Tick(machine, 2f, 0.1f, spirit: 0f, rightClick: true);
            Assert.Equal(SkillChannelAction.Cancel, tick.Action);
        }

        // ---------------- 到期 / 魂力耗尽 ----------------

        [Fact]
        public void ChannelExpires_AtMaxDuration()
        {
            SkillChannelStateMachine machine = Started(maxDuration: 2f);
            SkillChannelTick before = Tick(machine, 1.99f, 0.01f);
            Assert.Equal(SkillChannelAction.None, before.Action);
            Assert.Equal(SkillChannelState.Channeling, machine.State);

            SkillChannelTick atEnd = Tick(machine, 2f, 0.01f);
            Assert.Equal(SkillChannelAction.ExpireSettle, atEnd.Action);
            Assert.True(atEnd.Settled);
            Assert.False(atEnd.IsMovementLocked);
            Assert.Equal(SkillChannelState.Finished, machine.State);
        }

        [Fact]
        public void Expiry_WinsOverOutOfSpiritInTheSameTick()
        {
            SkillChannelStateMachine machine = Started(maxDuration: 3f, spiritDrainPerSec: 10f);
            SkillChannelTick tick = Tick(machine, 3f, 0.1f, spirit: 0f);
            Assert.Equal(SkillChannelAction.ExpireSettle, tick.Action);
        }

        [Fact]
        public void OutOfSpirit_SettlesTheChannel()
        {
            SkillChannelStateMachine machine = Started(maxDuration: 20f, spiritDrainPerSec: 10f);
            SkillChannelTick tick = Tick(machine, 1f, 0.1f, spirit: 0f);
            Assert.Equal(SkillChannelAction.OutOfSpiritSettle, tick.Action);
            Assert.True(tick.Settled);
            Assert.Equal(SkillChannelState.Finished, machine.State);
        }

        [Fact]
        public void NoSpiritDrain_NeverSettlesForSpirit()
        {
            SkillChannelStateMachine machine = Started(maxDuration: 20f, spiritDrainPerSec: 0f);
            SkillChannelTick tick = Tick(machine, 1f, 0.1f, spirit: 0f);
            Assert.Equal(SkillChannelAction.None, tick.Action);
            Assert.Equal(SkillChannelState.Channeling, machine.State);
        }

        // ---------------- 周期命中 ----------------

        [Fact]
        public void HitTick_FiresOnTheConfiguredCadence()
        {
            SkillChannelStateMachine machine = Started(tickInterval: 0.5f);

            Assert.Equal(SkillChannelAction.None, Tick(machine, 0.1f, 0.3f).Action);
            SkillChannelTick first = Tick(machine, 0.4f, 0.3f);   // 累计 0.6s ≥ 0.5s
            Assert.Equal(SkillChannelAction.HitTick, first.Action);
            Assert.True(first.EmittedHit);
            Assert.Equal(1, first.TickIndex);

            Assert.Equal(SkillChannelAction.None, Tick(machine, 0.5f, 0.1f).Action);
            SkillChannelTick second = Tick(machine, 0.9f, 0.5f);
            Assert.Equal(SkillChannelAction.HitTick, second.Action);
            Assert.Equal(2, second.TickIndex);
            Assert.Equal(2, machine.HitCount);
        }

        [Fact]
        public void HitTick_IsSuppressedOnTheSettlingTick()
        {
            SkillChannelStateMachine machine = Started(maxDuration: 1f, tickInterval: 0.5f);
            SkillChannelTick tick = Tick(machine, 1f, 1f);
            Assert.Equal(SkillChannelAction.ExpireSettle, tick.Action);
            Assert.False(tick.EmittedHit);
            Assert.Equal(0, machine.HitCount);
        }

        [Fact]
        public void NoTickInterval_MeansNoPeriodicHits()
        {
            SkillChannelStateMachine machine = Started(tickInterval: 0f);
            for (int i = 1; i <= 5; i++)
            {
                Assert.Equal(SkillChannelAction.None, Tick(machine, i * 0.5f, 0.5f).Action);
            }
            Assert.Equal(0, machine.HitCount);
        }

        // ---------------- 松手（点按开关 vs 长按） ----------------

        [Fact]
        public void ReleaseInsideGuardWindow_KeepsChannelAlive()
        {
            SkillChannelStateMachine machine = Started(now: 0f);
            Assert.False(machine.HandleRelease(0.39f, comboHeld: false));
            Assert.Equal(SkillChannelState.Channeling, machine.State);
        }

        [Fact]
        public void ReleaseAfterWindow_SettlesOnceComboIsBroken()
        {
            SkillChannelStateMachine machine = Started(now: 0f);
            // 过窗仍按住 ⇒ 确认长按，但这一刻不结算
            Assert.False(machine.HandleRelease(0.5f, comboHeld: true));
            Assert.True(machine.ConfirmedHold);
            Assert.Equal(SkillChannelState.Channeling, machine.State);

            // 组合键一破（例如先松 Shift）⇒ 立刻结算，不会卡到超时
            Assert.True(machine.HandleRelease(0.6f, comboHeld: false));
            Assert.Equal(SkillChannelState.Finished, machine.State);
            Assert.False(machine.IsMovementLocked);
        }

        [Fact]
        public void ReleaseWhenNotChanneling_IsIgnored()
        {
            var machine = new SkillChannelStateMachine();
            Assert.False(machine.HandleRelease(1f, comboHeld: false));
        }

        // ---------------- 空闲 / 复位 ----------------

        [Fact]
        public void TickWhenIdle_ReportsNoneAndNoSettlement()
        {
            var machine = new SkillChannelStateMachine();
            SkillChannelTick tick = Tick(machine, 1f, 0.1f, rightClick: true);
            Assert.Equal(SkillChannelAction.None, tick.Action);
            Assert.Equal(SkillChannelState.Idle, tick.State);
            Assert.False(tick.Settled);
            Assert.False(tick.IsMovementLocked);
        }

        [Fact]
        public void Reset_ReturnsToIdleAndClearsCounters()
        {
            SkillChannelStateMachine machine = Started(tickInterval: 0.2f);
            Tick(machine, 0.3f, 0.3f);
            Assert.Equal(1, machine.HitCount);

            machine.Reset();
            Assert.Equal(SkillChannelState.Idle, machine.State);
            Assert.Equal(0, machine.HitCount);
            Assert.False(machine.IsMovementLocked);
            Assert.False(machine.ConfirmedHold);
        }

        [Fact]
        public void BeginAgain_RestartsTimingAndResetsCounters()
        {
            SkillChannelStateMachine machine = Started(tickInterval: 0.2f, now: 0f);
            Tick(machine, 0.3f, 0.3f);
            Assert.Equal(1, machine.HitCount);

            machine.Begin("W02_A09", 15f, true, 8f, 0.5f, 10f);
            Assert.Equal(0, machine.HitCount);
            Assert.Equal(10f, machine.StartedAt);
            Assert.Equal(0f, machine.Elapsed(10f));
            Assert.Equal(15f, machine.MaxDuration);
            Assert.Equal(8f, machine.SpiritDrainPerSec);
        }
    }
}
