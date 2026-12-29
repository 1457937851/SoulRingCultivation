using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M2 越级强吸：4 轮混合真实伤害灵魂震荡（档位百分比 + 4 + 3×环位）
    public sealed class SoulShockRulesTests
    {
        [Theory]
        [InlineData(1000, 0f, false)]     // R = 1.00：刚好等于上限，不震荡
        [InlineData(1010, 0.13f, true)]   // R = 1.01
        [InlineData(1250, 0.13f, true)]   // R = 1.25 上沿
        [InlineData(1260, 0.21f, true)]   // R = 1.26
        [InlineData(1550, 0.21f, true)]   // R = 1.55 上沿
        [InlineData(1560, 0.31f, true)]   // R = 1.56
        [InlineData(1850, 0.31f, true)]   // R = 1.85 上沿
        [InlineData(1860, 0.55f, true)]   // R = 1.86 起最重一档
        public void DamagePct_SplitsFourTiers_AtExactBoundaries(int ringYear, float expectedPct, bool expectedShock)
        {
            Assert.Equal(expectedShock, SoulShockRules.RequiresShock(ringYear, 1000f));
            Assert.Equal(expectedPct, SoulShockRules.DamagePct(ringYear, 1000f), 4);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-500f)]
        public void RequiresShock_IsFalse_WhenSlotCapIsNotPositive(float slotCap)
        {
            Assert.False(SoulShockRules.RequiresShock(999999, slotCap));
            Assert.Equal(0f, SoulShockRules.DamagePct(999999, slotCap), 4);
            Assert.Equal(0f, SoulShockRules.PerRoundDamage(999999, slotCap, 100f, 3), 4);
        }

        [Fact]
        public void PerRoundDamage_IsZero_WhenRingFitsTheSlot()
        {
            // 423 年魂环塞进第 3 环（上限 1760）不该有任何惩罚
            Assert.False(SoulShockRules.RequiresShock(423, 1760f));
            Assert.Equal(0f, SoulShockRules.PerRoundDamage(423, 1760f, 75f, 3), 4);
            Assert.Equal(0f, SoulShockRules.TotalDamage(423, 1760f, 75f, 3), 4);
        }

        [Theory]
        [InlineData(1, 7f)]
        [InlineData(2, 10f)]
        [InlineData(5, 19f)]
        [InlineData(9, 31f)]
        [InlineData(0, 7f)]    // 钳到第 1 环
        [InlineData(10, 31f)]  // 钳到第 9 环
        public void FixedDamagePerRound_GrowsThreePerRing_AndClampsSlotToNine(int ringSlot, float expected)
        {
            Assert.Equal(expected, SoulShockRules.FixedDamagePerRound(ringSlot), 3);
        }

        [Theory]
        [InlineData(1, 7f)]
        [InlineData(9, 31f)]
        public void PerRoundDamage_WithZeroHealth_EqualsFixedPart(int ringSlot, float expected)
        {
            Assert.Equal(expected, SoulShockRules.PerRoundDamage(1100, 1000f, 0f, ringSlot), 3);
            Assert.Equal(expected, SoulShockRules.PerRoundDamage(1100, 1000f, -50f, ringSlot), 3);
        }

        [Fact]
        public void FirstRingSeventyFiveHealth_TakesSixteenPointSevenFivePerRound_AndSurvivesSixtySevenTotal()
        {
            // 第 1 环、R = 1.1、75 血：75×13% = 9.75 + 固定 7 = 每轮 16.75，4 轮合计 67.0
            Assert.Equal(16.75f, SoulShockRules.PerRoundDamage(1100, 1000f, 75f, 1), 4);
            Assert.Equal(67.0f, SoulShockRules.TotalDamage(1100, 1000f, 75f, 1), 3);
            Assert.True(SoulShockRules.TotalDamage(1100, 1000f, 75f, 1) < 75f);
        }

        [Fact]
        public void FirstRingTwentyFiveHealth_DiesOnTheThirdRound()
        {
            // 25×13% = 3.25 + 7 = 10.25/轮：2 轮 20.5 还活着，第 3 轮累计 30.75 直接震死（无保底 1 血）
            float per = SoulShockRules.PerRoundDamage(1100, 1000f, 25f, 1);
            Assert.Equal(10.25f, per, 4);
            Assert.True(per * 2 < 25f);
            Assert.True(per * 3 > 25f);
            Assert.Equal(30.75f, per * 3, 3);
        }

        [Fact]
        public void FourthTierOnNinthRing_IsTheWorstCase()
        {
            // R > 1.85 且第 9 环：100 血 × 55% + 31 = 86/轮，4 轮 344
            Assert.Equal(86f, SoulShockRules.PerRoundDamage(2000, 1000f, 100f, 9), 3);
            Assert.Equal(344f, SoulShockRules.TotalDamage(2000, 1000f, 100f, 9), 3);
        }

        [Fact]
        public void Session_RecordsAbsorbContext_AndStepsFourRoundsAtOneSecondInterval()
        {
            var session = new SoulShockSession(1100, 1000f, 1, "stout,sharp", SoulShockSource.Inventory, 0f);

            Assert.Equal(1100, session.RingYear);
            Assert.Equal(1000f, session.SlotCap, 4);
            Assert.Equal(1, session.TargetSlot);
            Assert.Equal("stout,sharp", session.AffixCsv);
            Assert.Equal(SoulShockSource.Inventory, session.SourceType);
            Assert.Equal(SoulShockRules.RoundCount, session.TotalRounds);
            Assert.Equal(4, session.TotalRounds);
            Assert.Equal(0, session.CurrentRound);
            Assert.Equal(1.0f, session.NextTickAt, 4);
            Assert.False(session.IsComplete);
            Assert.Equal(4, session.RemainingRounds);
            Assert.Equal(16.75f, session.PerRoundDamage(75f), 4);

            Assert.Equal(0, session.Advance(0.99f));
            Assert.Equal(1, session.Advance(1.0f));
            Assert.Equal(1, session.CurrentRound);
            Assert.Equal(2.0f, session.NextTickAt, 4);
            Assert.Equal(0, session.Advance(1.9f));
            Assert.Equal(1, session.Advance(2.0f));
            Assert.Equal(1, session.Advance(3.0f));
            Assert.Equal(3, session.CurrentRound);
            Assert.Equal(1, session.Advance(4.0f));
            Assert.Equal(4, session.CurrentRound);
            Assert.True(session.IsComplete);
            Assert.Equal(0, session.RemainingRounds);

            // 结束后不再继续扣血
            Assert.Equal(0, session.Advance(100f));
            Assert.Equal(4, session.CurrentRound);
        }

        [Fact]
        public void Session_AdvancesAllFourRounds_OnSingleLateTick()
        {
            var session = new SoulShockSession(2000, 423f, 2, "", SoulShockSource.GroundDrop, 100f);
            Assert.Equal(101.0f, session.NextTickAt, 4);

            Assert.Equal(4, session.Advance(200f));
            Assert.Equal(4, session.CurrentRound);
            Assert.True(session.IsComplete);
            Assert.Equal(SoulShockSource.GroundDrop, session.SourceType);
        }
    }
}
