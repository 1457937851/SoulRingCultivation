using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-05 切片 C：间歇眩晕脉冲纯函数（TrueBodyWeaknessRules.IsStunPulseActive）真值表锁。
    // 权威 = recon D1 + issue 05 拍板 2：0.5s 锁 / 1.5s 周期 / 6s 窗约 3 次（首次 0s 起，之后每 1.5s）。
    // 显形 scope 纯测部分已由 TrueBodyWeaknessRulesTests 锁（毒虫 spec 含 Stun|Reveal）；本地玩家 + 窗口门禁为端内验证点。
    public sealed class WeaknessPulseRulesTests
    {
        // ---------- 毒虫定档真值表（0.5 锁 / 1.5 周期 / 共 3 次） ----------

        [Theory]
        // 第 0 次脉冲 [0, 0.5)
        [InlineData(0.0f, true)]
        [InlineData(0.25f, true)]
        [InlineData(0.499f, true)]
        [InlineData(0.5f, false)]   // 恰在脉冲末（开区间右端点）
        // 第 0 次与第 1 次之间的空档 [0.5, 1.5)
        [InlineData(0.6f, false)]
        [InlineData(1.0f, false)]
        [InlineData(1.499f, false)]
        // 第 1 次脉冲 [1.5, 2.0)
        [InlineData(1.5f, true)]
        [InlineData(1.75f, true)]
        [InlineData(2.0f, false)]
        // 第 1 次与第 2 次之间的空档 [2.0, 3.0)
        [InlineData(2.5f, false)]
        [InlineData(2.999f, false)]
        // 第 2 次脉冲 [3.0, 3.5)
        [InlineData(3.0f, true)]
        [InlineData(3.25f, true)]
        [InlineData(3.5f, false)]
        // 第 2 次之后 → 永久 false（共 3 次，6s 窗剩余时间无脉冲）
        [InlineData(4.0f, false)]
        [InlineData(5.0f, false)]
        [InlineData(6.0f, false)]
        [InlineData(100f, false)]
        // 负值 / 越界
        [InlineData(-0.1f, false)]
        [InlineData(-1.0f, false)]
        public void IsStunPulseActive_VenomTruthTable(float elapsed, bool expected)
        {
            Assert.Equal(expected, TrueBodyWeaknessRules.IsStunPulseActive(elapsed));
        }

        [Fact]
        public void IsStunPulseActive_VenomCountsExactlyThreePulses()
        {
            // 逐 0.01s 采样整 6s 窗，统计进入脉冲的次数（应恰为 3 次）
            int risingEdges = 0;
            bool prev = false;
            for (float t = 0f; t <= 6.01f; t += 0.01f)
            {
                bool cur = TrueBodyWeaknessRules.IsStunPulseActive(t);
                if (cur && !prev) risingEdges++;
                prev = cur;
            }
            Assert.Equal(3, risingEdges);
        }

        // ---------- 通用重载：参数合法性 / 可配性 ----------

        [Fact]
        public void IsStunPulseActive_InvalidParams_ReturnsFalse()
        {
            Assert.False(TrueBodyWeaknessRules.IsStunPulseActive(0.25f, 0f, 1.5f, 3));      // lock <= 0
            Assert.False(TrueBodyWeaknessRules.IsStunPulseActive(0.25f, 0.5f, 0f, 3));      // period <= 0
            Assert.False(TrueBodyWeaknessRules.IsStunPulseActive(0.25f, 0.5f, 1.5f, 0));    // maxPulses <= 0
            Assert.False(TrueBodyWeaknessRules.IsStunPulseActive(-0.1f, 0.5f, 1.5f, 3));    // elapsed < 0
        }

        [Fact]
        public void IsStunPulseActive_GeneralOverload_MatchesPulseLayout()
        {
            // 自定义：1.0s 锁 / 2.0s 周期 / 共 2 次 → [0,1) 与 [2,3)
            Assert.True(TrueBodyWeaknessRules.IsStunPulseActive(0.5f, 1.0f, 2.0f, 2));
            Assert.False(TrueBodyWeaknessRules.IsStunPulseActive(1.5f, 1.0f, 2.0f, 2));
            Assert.True(TrueBodyWeaknessRules.IsStunPulseActive(2.5f, 1.0f, 2.0f, 2));
            Assert.False(TrueBodyWeaknessRules.IsStunPulseActive(3.5f, 1.0f, 2.0f, 2));
        }

        // ---------- 定档常量对拍（0.5s 锁 / 1.5s 周期 / 3 次；窗长走 E2 公式） ----------

        [Fact]
        public void VenomConstants_MatchP5AndIssueBoard()
        {
            Assert.Equal(0.5f, TrueBodyWeaknessRules.VenomStunLockSeconds, 3);
            Assert.Equal(1.5f, TrueBodyWeaknessRules.VenomStunPeriodSeconds, 3);
            // E7（需求 truebody-v1，尘 2026-12-07 拍板）：脉冲**恒 3 次**，不随 19s 窗缩放
            Assert.Equal(3, TrueBodyWeaknessRules.VenomStunMaxPulses);
        }

        // T4-a §E7：19s 虚弱窗下只有前 4.5s 三次高压锁输入，之后只显形不锁输入。
        // 这条同时是 E10 的反向锁：WeaknessControl 若拿旧的剖面常量（6s）当分母反推 elapsed，
        // elapsed 会算出 6−19=−13 → 钳 0 → IsStunPulseActive(0)=true ⇒ **整段 19s 持续锁输入**。
        [Fact]
        public void VenomWindow19s_OnlyFirstThreePulsesLockInput()
        {
            Assert.True(TrueBodyWeaknessRules.IsStunPulseActive(0f));       // 0.0 - 0.5
            Assert.False(TrueBodyWeaknessRules.IsStunPulseActive(1.0f));
            Assert.True(TrueBodyWeaknessRules.IsStunPulseActive(1.5f));      // 1.5 - 2.0
            Assert.True(TrueBodyWeaknessRules.IsStunPulseActive(3.0f));      // 3.0 - 3.5
            Assert.False(TrueBodyWeaknessRules.IsStunPulseActive(4.5f));     // 三次用完
            Assert.False(TrueBodyWeaknessRules.IsStunPulseActive(18.9f));    // 窗尾不得锁输入
        }
    }
}
