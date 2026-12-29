using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // AlertModal 跨断线驻留纯规则：Show/Hide 对 KeepAcrossDisconnect 的重置语义（工单 01 切片 A）
    public sealed class AlertModalLifecycleRulesTests
    {
        [Fact]
        public void ShowWithKeepAcrossDisconnect_SurvivesDisconnect()
        {
            var rules = new AlertModalLifecycleRules();

            rules.Show(keepAcrossDisconnect: true);

            Assert.True(rules.IsShown);
            Assert.True(rules.KeepAcrossDisconnect);
            Assert.True(rules.ShouldSurviveDisconnect());
        }

        [Fact]
        public void ShowWithoutKeep_DoesNotSurviveDisconnect()
        {
            var rules = new AlertModalLifecycleRules();

            rules.Show(keepAcrossDisconnect: false);

            Assert.True(rules.IsShown);
            Assert.False(rules.KeepAcrossDisconnect);
            Assert.False(rules.ShouldSurviveDisconnect());
        }

        [Fact]
        public void Hide_ResetsKeepFlag_SoItNeverSurvives()
        {
            var rules = new AlertModalLifecycleRules();
            rules.Show(keepAcrossDisconnect: true);

            rules.Hide();

            Assert.False(rules.IsShown);
            Assert.False(rules.KeepAcrossDisconnect);
            Assert.False(rules.ShouldSurviveDisconnect());
        }

        [Fact]
        public void ReShow_OverridesPreviousKeepDecision()
        {
            var rules = new AlertModalLifecycleRules();
            rules.Show(keepAcrossDisconnect: true);
            Assert.True(rules.ShouldSurviveDisconnect());

            rules.Show(keepAcrossDisconnect: false);
            Assert.True(rules.IsShown);
            Assert.False(rules.ShouldSurviveDisconnect());

            rules.Show(keepAcrossDisconnect: true);
            Assert.True(rules.ShouldSurviveDisconnect());
        }

        [Fact]
        public void HideThenShow_StartsFresh()
        {
            var rules = new AlertModalLifecycleRules();
            rules.Show(keepAcrossDisconnect: true);
            rules.Hide();

            rules.Show(keepAcrossDisconnect: false);

            Assert.True(rules.IsShown);
            Assert.False(rules.ShouldSurviveDisconnect());
        }
    }
}
