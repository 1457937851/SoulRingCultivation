using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 引导技能输入规则：点按开启 / 0.4 秒防误触 / 过窗再按提前结算 / 右键与翻滚取消 / 组合键任一修饰键先松手也不卡死
    public sealed class ChannelInputRulesTests
    {
        [Fact]
        public void GuardWindow_IsFourTenthsOfASecond()
        {
            Assert.Equal(0.4f, ChannelInputRules.GuardSeconds);
        }

        [Fact]
        public void FirstPress_AlwaysBeginsChannel()
        {
            Assert.Equal(ChannelPressDecision.Begin, ChannelInputRules.DecidePress(false, 0f));
            Assert.Equal(ChannelPressDecision.Begin, ChannelInputRules.DecidePress(false, 5f));
        }

        [Fact]
        public void SecondPress_InsideGuardWindow_IsIgnored()
        {
            // 连点两下的第二次落在 0.4 秒内 ⇒ 视为误触，既不结算也不取消（例如手抖双击）
            Assert.Equal(ChannelPressDecision.IgnoreGuard, ChannelInputRules.DecidePress(true, 0f));
            Assert.Equal(ChannelPressDecision.IgnoreGuard, ChannelInputRules.DecidePress(true, 0.39f));
        }

        [Fact]
        public void SecondPress_AfterGuardWindow_SettlesEarly()
        {
            // 过窗后再按同一槽位 = 提前结算（万剑归宗齐射 / 斧刃风暴收招）
            Assert.Equal(ChannelPressDecision.SettleEarly, ChannelInputRules.DecidePress(true, 0.4f));
            Assert.Equal(ChannelPressDecision.SettleEarly, ChannelInputRules.DecidePress(true, 3f));
        }

        [Fact]
        public void RightClick_CancelsChannel()
        {
            Assert.True(ChannelInputRules.ShouldCancel(true, false, false, false));
        }

        [Fact]
        public void Escape_CancelsChannel_OnlyWhenNoModalCapturedIt()
        {
            // 面板打开时 Esc 属于面板，不应同时打断引导
            Assert.True(ChannelInputRules.ShouldCancel(false, true, false, false));
            Assert.False(ChannelInputRules.ShouldCancel(false, true, true, false));
        }

        [Fact]
        public void Dodge_CancelsChannel()
        {
            Assert.True(ChannelInputRules.ShouldCancel(false, false, false, true));
        }

        [Fact]
        public void NoCancelInput_KeepsChannel()
        {
            Assert.False(ChannelInputRules.ShouldCancel(false, false, false, false));
        }

        [Fact]
        public void ComboHeld_RequiresMainKeyAndEveryModifier()
        {
            Assert.True(ChannelInputRules.IsComboHeld(true, 0, 0));
            Assert.True(ChannelInputRules.IsComboHeld(true, 1, 1));
            Assert.False(ChannelInputRules.IsComboHeld(false, 1, 1));
            // 关键缺陷回归：LeftShift+Z 中先松 Shift 也必须判定为「已松手」，否则引导会卡到超时
            Assert.False(ChannelInputRules.IsComboHeld(true, 1, 0));
            Assert.False(ChannelInputRules.IsComboHeld(true, 2, 1));
        }

        [Fact]
        public void TapInsideGuardWindow_DoesNotSettleChannel()
        {
            // 点按开启：按下后立刻抬手属于「点按」，引导继续（由再按同一键提前结算）
            var tracker = new ChannelHoldTracker();
            Assert.False(tracker.Tick(0.1f, false));
            Assert.False(tracker.ConfirmedHold);
        }

        [Fact]
        public void HoldingPastGuardWindow_ThenReleasing_SettlesChannel()
        {
            var tracker = new ChannelHoldTracker();
            Assert.False(tracker.Tick(0.1f, true));   // 仍在校验窗口内：不确认
            Assert.False(tracker.ConfirmedHold);
            Assert.False(tracker.Tick(0.5f, true));   // 过窗仍按住 ⇒ 确认长按模式
            Assert.True(tracker.ConfirmedHold);
            Assert.True(tracker.Tick(1.2f, false));   // 之后松手 ⇒ 正常结算
        }

        [Fact]
        public void ModifierReleasedBeforeMainKey_SettlesChannel()
        {
            // LeftShift+Z 先松 Shift：主键仍按住但组合键已破 ⇒ 必须结算而不是卡到 15/20 秒超时
            var tracker = new ChannelHoldTracker();
            Assert.False(tracker.Tick(0.5f, true));
            Assert.True(tracker.ConfirmedHold);
            Assert.True(tracker.Tick(0.9f, ChannelInputRules.IsComboHeld(true, 1, 0)));
        }

        [Fact]
        public void Tracker_Reset_ClearsConfirmedHold()
        {
            var tracker = new ChannelHoldTracker();
            Assert.False(tracker.Tick(0.6f, true));
            Assert.True(tracker.ConfirmedHold);
            tracker.Reset();
            Assert.False(tracker.ConfirmedHold);
            Assert.False(tracker.Tick(2f, false));
        }
    }
}
