using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 03：纯核心吸收状态机（起吸 <= 2.5m / 超距 > 2.6m 防抖、两段式越级确认、4 轮震荡推进、全中断瞬间释锁）
    public sealed class SoulAbsorbStateMachineTests
    {
        private static SoulAbsorbStateMachine Fresh()
        {
            return new SoulAbsorbStateMachine();
        }

        // ---------- 距离常数与阈值语义 ----------

        [Fact]
        public void DistanceConstants_Start2_5_Cancel2_6()
        {
            Assert.Equal(2.5f, SoulAbsorbStateMachine.StartMaxDistanceMeters, 4);
            Assert.Equal(2.6f, SoulAbsorbStateMachine.CancelDistanceMeters, 4);
        }

        [Theory]
        [InlineData(0f, true)]
        [InlineData(2.4f, true)]
        [InlineData(2.5f, true)]
        [InlineData(2.51f, false)]
        [InlineData(2.6f, false)]
        [InlineData(2.61f, false)]
        [InlineData(5f, false)]
        public void StartDistance_Boundary_OnlyUpTo2_5CanStart(float distance, bool expectStart)
        {
            var sm = Fresh();
            var press = sm.EvaluatePress(10f, distance, 423, 1760f, true);
            Assert.Equal(expectStart, press.Action == SoulAbsorbAction.BeginNormal);
        }

        [Fact]
        public void StartDistance_NaN_Rejected()
        {
            var sm = Fresh();
            var press = sm.EvaluatePress(10f, float.NaN, 423, 1760f, true);
            Assert.Equal(SoulAbsorbAction.None, press.Action);
            Assert.Equal(SoulAbsorbPhase.Idle, sm.Phase);
        }

        [Fact]
        public void Press_YearZero_Ignored()
        {
            var sm = Fresh();
            var press = sm.EvaluatePress(10f, 1f, 0, 1760f, true);
            Assert.Equal(SoulAbsorbAction.None, press.Action);
        }

        // ---------- 常规吸收：一次按键立即入锁 + 3.0s 平滑读条 ----------

        [Fact]
        public void NormalPress_Ground_Begins3sBarAndFlagsOccupy()
        {
            var sm = Fresh();
            var press = sm.EvaluatePress(10f, 2.0f, 423, 1760f, true);
            Assert.Equal(SoulAbsorbAction.BeginNormal, press.Action);
            Assert.True(press.ShouldBeginOccupy);
            Assert.Equal(SoulAbsorbPhase.NormalAbsorb, sm.Phase);
            Assert.Equal(3.0f, sm.MaxDuration, 4);
            Assert.True(sm.HoldsOccupy);
        }

        [Fact]
        public void NormalPress_Inventory_NeverFlagsOccupy()
        {
            var sm = Fresh();
            var press = sm.EvaluatePress(10f, 0f, 423, 1760f, false);
            Assert.Equal(SoulAbsorbAction.BeginNormal, press.Action);
            Assert.False(press.ShouldBeginOccupy);
            Assert.False(sm.HoldsOccupy);
        }

        [Fact]
        public void NormalPress_CapZero_OverYear_TreatedAsNormal()
        {
            // SoulShockRules.RequiresShock：槽位上限 <= 0 时不判越级（与 M2 口径一致）
            var sm = Fresh();
            var press = sm.EvaluatePress(10f, 1f, 5000, 0f, true);
            Assert.Equal(SoulAbsorbAction.BeginNormal, press.Action);
        }

        [Fact]
        public void NormalBar_CompletesAtExactly3Seconds()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 1f, 423, 1760f, true);
            var t29 = sm.Tick(12.9f, 1f, false);
            Assert.Equal(SoulAbsorbAction.None, t29.Action);
            Assert.Equal(SoulAbsorbPhase.NormalAbsorb, t29.Phase);

            var t30 = sm.Tick(13.0f, 1f, false);
            Assert.Equal(SoulAbsorbAction.Completed, t30.Action);
            Assert.Equal(SoulAbsorbPhase.NormalAbsorb, t30.TransitionPhase);
            Assert.Equal(SoulAbsorbPhase.Idle, sm.Phase);
            Assert.False(t30.ShouldReleaseOccupy); // 完成后由宿主 AbsorbGroundDrop 结算占用
        }

        [Fact]
        public void NormalBar_IgnoresRepress()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 1f, 423, 1760f, true);
            var press = sm.EvaluatePress(10.5f, 1f, 423, 1760f, true);
            Assert.Equal(SoulAbsorbAction.None, press.Action);
            Assert.Equal(SoulAbsorbPhase.NormalAbsorb, sm.Phase);
        }

        // ---------- 防抖区间 (2.5, 2.6]：不可起吸、已读条不打断 ----------

        [Fact]
        public void DebounceZone_NoInterruptWhileBarRunning()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 2.5f, 423, 1760f, true);
            var t = sm.Tick(11f, 2.55f, false);
            Assert.Equal(SoulAbsorbAction.None, t.Action);
            Assert.Equal(SoulAbsorbPhase.NormalAbsorb, t.Phase);
        }

        [Fact]
        public void BeyondDebounceZone_InterruptsAndReleasesOccupy()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 2.5f, 423, 1760f, true);
            var t = sm.Tick(11f, 2.61f, false);
            Assert.Equal(SoulAbsorbAction.Interrupted, t.Action);
            Assert.True(t.ShouldReleaseOccupy);
            Assert.Equal(SoulAbsorbPhase.Idle, sm.Phase);
        }

        // ---------- 越级强吸：首次预警不占锁、窗口内再按才入锁 ----------

        [Fact]
        public void OverlevelFirstPress_WarnsWithoutOccupy()
        {
            var sm = Fresh();
            var press = sm.EvaluatePress(10f, 1f, 5000, 1760f, true);
            Assert.Equal(SoulAbsorbAction.WarnOverlevel, press.Action);
            Assert.False(press.ShouldBeginOccupy);
            Assert.Equal(SoulAbsorbPhase.OverlevelConfirm, sm.Phase);
            Assert.False(sm.HoldsOccupy);
            Assert.Equal(3.0f, sm.MaxDuration, 4);
        }

        [Fact]
        public void OverlevelSecondPress_WithinWindow_BeginsShockWithOccupy()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 1f, 5000, 1760f, true);
            var press = sm.EvaluatePress(12.9f, 1f, 5000, 1760f, true);
            Assert.Equal(SoulAbsorbAction.BeginShock, press.Action);
            Assert.True(press.ShouldBeginOccupy);
            Assert.Equal(SoulAbsorbPhase.ShockAbsorb, sm.Phase);
            Assert.True(sm.HoldsOccupy);
            Assert.Equal(4.0f, sm.MaxDuration, 4);
        }

        [Fact]
        public void OverlevelSecondPress_AtExact3sBoundary_StillConfirms()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 1f, 5000, 1760f, true);
            var press = sm.EvaluatePress(13.0f, 1f, 5000, 1760f, true);
            Assert.Equal(SoulAbsorbAction.BeginShock, press.Action);
        }

        [Fact]
        public void OverlevelSecondPress_Beyond3sWindow_ReWarnsFromScratch()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 1f, 5000, 1760f, true);
            var press = sm.EvaluatePress(13.01f, 1f, 5000, 1760f, true);
            Assert.Equal(SoulAbsorbAction.WarnOverlevel, press.Action);
            Assert.False(press.ShouldBeginOccupy);
            Assert.Equal(SoulAbsorbPhase.OverlevelConfirm, sm.Phase);
        }

        [Fact]
        public void OverlevelWindow_ExpiresOnTick_ThenNormalRingStartsNormally()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 1f, 5000, 1760f, true);

            // 恰好在 3.0s 边界：窗口仍有效（与「<= 3.0s 内再按才确认」同一口径）
            var tAt = sm.Tick(13.0f, 1f, false);
            Assert.Equal(SoulAbsorbAction.None, tAt.Action);
            Assert.Equal(SoulAbsorbPhase.OverlevelConfirm, sm.Phase);

            // 越过边界后：静默复位，无可释放
            var t = sm.Tick(13.01f, 1f, false);
            Assert.Equal(SoulAbsorbAction.None, t.Action);
            Assert.Equal(SoulAbsorbPhase.Idle, sm.Phase);
            Assert.False(t.ShouldReleaseOccupy);

            // 过期后按普通环直接走常规吸收，不再停留在确认态
            var press = sm.EvaluatePress(14f, 1f, 423, 1760f, true);
            Assert.Equal(SoulAbsorbAction.BeginNormal, press.Action);
        }

        [Fact]
        public void OverlevelSecondPress_DebounceZone_Ignored()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 1f, 5000, 1760f, true);
            var press = sm.EvaluatePress(11f, 2.55f, 5000, 1760f, true);
            Assert.Equal(SoulAbsorbAction.None, press.Action);
            Assert.Equal(SoulAbsorbPhase.OverlevelConfirm, sm.Phase);
        }

        [Fact]
        public void OverlevelWindow_InterruptedByDistance_NoRelease()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 1f, 5000, 1760f, true);
            var t = sm.Tick(11f, 2.7f, false);
            Assert.Equal(SoulAbsorbAction.Interrupted, t.Action);
            Assert.False(t.ShouldReleaseOccupy); // 尚未入锁，无可释放
            Assert.Equal(SoulAbsorbPhase.Idle, sm.Phase);
        }

        [Fact]
        public void OverlevelWindow_InterruptedByExternalInput_NoRelease()
        {
            var sm = Fresh();
            sm.EvaluatePress(10f, 1f, 5000, 1760f, true);
            var t = sm.Tick(11f, 1f, true);
            Assert.Equal(SoulAbsorbAction.Interrupted, t.Action);
            Assert.False(t.ShouldReleaseOccupy);
            Assert.Equal(SoulAbsorbPhase.Idle, sm.Phase);
        }

        // ---------- 4.0s / 4 轮灵魂震荡：轮次推进与完成 ----------

        private static SoulAbsorbStateMachine StartShock(float startTime, bool ground)
        {
            var sm = Fresh();
            sm.EvaluatePress(startTime, 1f, 5000, 1760f, ground);
            var press = sm.EvaluatePress(startTime, 1f, 5000, 1760f, ground);
            Assert.Equal(SoulAbsorbAction.BeginShock, press.Action);
            return sm;
        }

        [Fact]
        public void Shock_RoundsAdvance_1To4_ThenCompletes()
        {
            var sm = StartShock(10f, true);
            Assert.Equal(1, sm.CurrentRound(10.5f));
            Assert.Equal(2, sm.CurrentRound(11.0f));
            Assert.Equal(3, sm.CurrentRound(12.4f));
            Assert.Equal(4, sm.CurrentRound(13.9f));

            var t = sm.Tick(14.0f, 1f, false);
            Assert.Equal(SoulAbsorbAction.Completed, t.Action);
            Assert.Equal(SoulAbsorbPhase.ShockAbsorb, t.TransitionPhase);
            Assert.Equal(SoulAbsorbPhase.Idle, sm.Phase);
        }

        [Fact]
        public void Shock_TickExposesCurrentRoundPerSecond()
        {
            var sm = StartShock(10f, true);
            var t1 = sm.Tick(10.5f, 1f, false);
            Assert.Equal(1, t1.Round);
            var t2 = sm.Tick(11.0f, 1f, false);
            Assert.Equal(2, t2.Round);
            var t4 = sm.Tick(13.5f, 1f, false);
            Assert.Equal(4, t4.Round);
        }

        [Fact]
        public void Shock_DistanceInterrupt_ReleasesOccupy()
        {
            var sm = StartShock(10f, true);
            var t = sm.Tick(11f, 2.61f, false);
            Assert.Equal(SoulAbsorbAction.Interrupted, t.Action);
            Assert.True(t.ShouldReleaseOccupy);
            Assert.Equal(SoulAbsorbPhase.Idle, sm.Phase);
        }

        [Fact]
        public void Shock_DebounceDistance_DoesNotInterrupt()
        {
            var sm = StartShock(10f, true);
            var t = sm.Tick(11f, 2.6f, false);
            Assert.Equal(SoulAbsorbAction.None, t.Action);
            Assert.Equal(SoulAbsorbPhase.ShockAbsorb, t.Phase);
        }

        [Fact]
        public void Shock_ExternalInterrupt_ReleasesOccupy()
        {
            var sm = StartShock(10f, true);
            var t = sm.Tick(11f, 1f, true);
            Assert.Equal(SoulAbsorbAction.Interrupted, t.Action);
            Assert.True(t.ShouldReleaseOccupy);
            Assert.Equal(SoulAbsorbPhase.Idle, sm.Phase);
        }

        [Fact]
        public void Shock_InventoryInterrupt_NeverReleasesOccupy()
        {
            var sm = StartShock(10f, false);
            var t = sm.Tick(11f, 1f, true);
            Assert.Equal(SoulAbsorbAction.Interrupted, t.Action);
            Assert.False(t.ShouldReleaseOccupy);
        }

        [Fact]
        public void Shock_IgnoresRepress()
        {
            var sm = StartShock(10f, true);
            var press = sm.EvaluatePress(11f, 1f, 5000, 1760f, true);
            Assert.Equal(SoulAbsorbAction.None, press.Action);
            Assert.Equal(SoulAbsorbPhase.ShockAbsorb, sm.Phase);
        }

        [Fact]
        public void Reset_ReturnsToIdleAndDropsOccupyFlag()
        {
            var sm = StartShock(10f, true);
            sm.Reset();
            Assert.Equal(SoulAbsorbPhase.Idle, sm.Phase);
            Assert.False(sm.HoldsOccupy);
            Assert.Equal(0f, sm.MaxDuration, 4);
        }

        [Fact]
        public void Tick_Idle_ReturnsNoneWithoutStateChange()
        {
            var sm = Fresh();
            var t = sm.Tick(10f, 1f, true);
            Assert.Equal(SoulAbsorbAction.None, t.Action);
            Assert.Equal(SoulAbsorbPhase.Idle, t.Phase);
        }
    }
}
