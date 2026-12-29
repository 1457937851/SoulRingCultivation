using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // M8-14a 治理审计行格式化（GovernanceAuditRules）：字段顺序 / 转义 / 缺字段兜底。
    // 落盘宿主（DdGovernanceAudit）不在离线可测范围，这里锁格式契约（02 单复用同一份）。
    // ============================================================================================
    public sealed class GovernanceAuditRulesTests
    {
        [Fact]
        public void Format_ProducesOrderedPipeSeparatedLine()
        {
            string line = GovernanceAuditRules.Format(1234.5, "write_rejected", "尘", "CUST_g44a", "CUST_g44a", "rejected", "dmg_scale 999 → 10");
            Assert.Equal("1234.5 | write_rejected | 尘 | CUST_g44a | CUST_g44a | rejected | dmg_scale 999 → 10", line);
        }

        [Fact]
        public void Format_MissingFields_BecomeDash()
        {
            string line = GovernanceAuditRules.Format(0, "cast_budget_rejected", null, "", null, "over_budget", "");
            Assert.Equal("0 | cast_budget_rejected | - | - | - | over_budget | -", line);
        }

        [Fact]
        public void Format_EscapesNewlinesAndTabs()
        {
            string line = GovernanceAuditRules.Format(1, "registry_clamp", "a\nb\tc", "-", "-", "clamped", "x\ry");
            Assert.DoesNotContain("\n", line);
            Assert.DoesNotContain("\t", line);
            Assert.DoesNotContain("\r", line);
        }

        [Fact]
        public void Format_EscapesSeparatorSubstring()
        {
            // 字段内出现分隔符子串会伪造列位——必须换成不会混淆的写法
            string line = GovernanceAuditRules.Format(2, "a | b", "-", "-", "-", "-", "-");
            Assert.DoesNotContain("a | b", line);
        }

        [Fact]
        public void Format_NaNTime_FallsBackToZero()
        {
            string line = GovernanceAuditRules.Format(double.NaN, "op", "-", "-", "-", "-", "-");
            Assert.StartsWith("0 | op", line);
        }

        [Fact]
        public void EscapeField_WhitespaceOnly_IsDash()
        {
            Assert.Equal("-", GovernanceAuditRules.EscapeField("   "));
            Assert.Equal("-", GovernanceAuditRules.EscapeField(null));
            Assert.Equal("-", GovernanceAuditRules.EscapeField(""));
        }
    }
}
