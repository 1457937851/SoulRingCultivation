using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class BalanceClampRulesTests
    {
        [Theory]
        [InlineData(0f, 100f, 1.0f)]
        [InlineData(50f, 100f, 1.5f)]
        [InlineData(150f, 100f, 2.0f)]
        [InlineData(150f, 150f, 2.5f)]
        [InlineData(40f, 0f, 1.0f)]
        [InlineData(40f, -20f, 1.0f)]
        [InlineData(-90f, 100f, 0.3f)]
        public void AttackSpeedMultiplier_HonorsConfiguredCapAndMinFloor(float atkSpeedPct, float capPct, float expected)
        {
            Assert.Equal(expected, BalanceClampRules.AttackSpeedMultiplier(atkSpeedPct, capPct), 3);
        }

        [Theory]
        [InlineData(60f, 60f, 0.6f)]
        [InlineData(80f, 80f, 0.8f)]
        [InlineData(0f, 0f, 0f)]
        [InlineData(-15f, 0f, 0f)]
        [InlineData(140f, 100f, 1.0f)]
        public void ResistCap_ClampsPercentageAndFractionBetweenZeroAndHundred(float capPct, float expectedPct, float expectedFrac)
        {
            Assert.Equal(expectedPct, BalanceClampRules.ResistCapPct(capPct), 3);
            Assert.Equal(expectedFrac, BalanceClampRules.ResistCapFraction(capPct), 3);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(1f, 1f)]
        [InlineData(5.5f, 5.5f)]
        [InlineData(30f, 30f)]
        [InlineData(-3f, 0f)]
        public void BeastFormCooldown_DoesNotClampAboveOneSecond_AndClampsNegativeToZero(float configured, float expected)
        {
            Assert.Equal(expected, BalanceClampRules.BeastFormCooldown(configured), 3);
        }

        [Theory]
        [InlineData(0f, 0f, false)]   // now == readyAt → 不在冷却（恰好在就绪点放行）
        [InlineData(0f, 1f, true)]    // now < readyAt → 冷却中
        [InlineData(1f, 0f, false)]   // now > readyAt → 已就绪
        [InlineData(5f, 5.5f, true)]
        public void InCooldown_BlocksWhenNowBeforeReadyAt(float now, float readyAt, bool expected)
        {
            // 切片十e：收放冷却双向门禁（开→关、关→开）共用此纯函数；切换后 CD 内再切换一律拒绝
            Assert.Equal(expected, BalanceClampRules.InCooldown(now, readyAt));
        }
    }
}
