using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M8-20b：forge 滚轮系统级兜底纯函数锁（DdWheelScrollRules）。
    // 权威 = InputSystem PR#1289（旧 Input.mouseScrollDelta 每格 ±1、向上滚 = 正）+
    //        InputSystem issue#113（新 <Mouse>/scroll/y Windows 向下滚 = 正）。
    public sealed class DdWheelScrollRulesTests
    {
        // ---------- 方向归一化：统一「向上滚 = 正」 ----------

        [Fact]
        public void NormalizeWheelDelta_LegacyUpPositive_Preferred()
        {
            // 旧输入向上滚 = +1，即便新输入同时给反向值也以旧输入为准。
            Assert.Equal(1f, DdWheelScrollRules.NormalizeWheelDelta(1f, -1f));
        }

        [Fact]
        public void NormalizeWheelDelta_LegacyDownNegative_Preferred()
        {
            Assert.Equal(-1f, DdWheelScrollRules.NormalizeWheelDelta(-1f, 1f));
        }

        [Fact]
        public void NormalizeWheelDelta_LegacyZero_FallsBackToNegatedZInput()
        {
            // 新输入 Windows 向下滚 = 正，取反后 = 负（即「向下滚」）。
            Assert.Equal(-1f, DdWheelScrollRules.NormalizeWheelDelta(0f, 1f));
            // 新输入向上滚 = 负，取反后 = 正（即「向上滚」）。
            Assert.Equal(1f, DdWheelScrollRules.NormalizeWheelDelta(0f, -1f));
        }

        [Fact]
        public void NormalizeWheelDelta_BothZero_StaysZero()
        {
            Assert.Equal(0f, DdWheelScrollRules.NormalizeWheelDelta(0f, 0f));
        }

        // ---------- 增量换算 ----------

        [Fact]
        public void WheelToNormalizedDelta_WheelUp_ProducesPositiveIncrement()
        {
            // 向上滚（正）→ 增量正 → verticalNormalizedPosition 增大（朝顶/头部滚）。
            Assert.Equal(0.5f, DdWheelScrollRules.WheelToNormalizedDelta(1f, 100f, 200f));
        }

        [Fact]
        public void WheelToNormalizedDelta_WheelDown_ProducesNegativeIncrement()
        {
            Assert.Equal(-0.5f, DdWheelScrollRules.WheelToNormalizedDelta(-1f, 100f, 200f));
        }

        [Fact]
        public void WheelToNormalizedDelta_NotScrollable_ReturnsZero()
        {
            Assert.Equal(0f, DdWheelScrollRules.WheelToNormalizedDelta(1f, 100f, 0f));
            Assert.Equal(0f, DdWheelScrollRules.WheelToNormalizedDelta(1f, 100f, -5f));
        }

        [Fact]
        public void WheelToNormalizedDelta_NonPositiveSensitivity_ReturnsZero()
        {
            Assert.Equal(0f, DdWheelScrollRules.WheelToNormalizedDelta(1f, 0f, 200f));
            Assert.Equal(0f, DdWheelScrollRules.WheelToNormalizedDelta(1f, -10f, 200f));
        }

        // ---------- clamp ----------

        [Fact]
        public void ClampNormalized_WithinRange_PassesThrough()
        {
            Assert.Equal(0.7f, DdWheelScrollRules.ClampNormalized(0.5f, 0.2f));
        }

        [Fact]
        public void ClampNormalized_ClampsToZeroAndOne()
        {
            Assert.Equal(0f, DdWheelScrollRules.ClampNormalized(0.1f, -0.5f));
            Assert.Equal(1f, DdWheelScrollRules.ClampNormalized(0.9f, 0.5f));
        }

        // ---------- 消费判定 ----------

        [Fact]
        public void ShouldConsumeWheel_AllConditionsMet_True()
        {
            Assert.True(DdWheelScrollRules.ShouldConsumeWheel(true, true, false, 1f));
        }

        [Fact]
        public void ShouldConsumeWheel_PointerOutside_False()
        {
            Assert.False(DdWheelScrollRules.ShouldConsumeWheel(false, true, false, 1f));
        }

        [Fact]
        public void ShouldConsumeWheel_NoEnabledAxis_False()
        {
            Assert.False(DdWheelScrollRules.ShouldConsumeWheel(true, false, false, 1f));
        }

        [Fact]
        public void ShouldConsumeWheel_ZeroDelta_False()
        {
            Assert.False(DdWheelScrollRules.ShouldConsumeWheel(true, true, false, 0f));
        }
    }
}
