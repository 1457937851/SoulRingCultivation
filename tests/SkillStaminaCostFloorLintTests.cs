using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波 · 批 3 · S1 · P1-14：体力消耗下限 10% 的 lint 黄（2 例）。
    ///
    /// 规格：mechanism-wave-batch3-spec.md R2 §2.4（T3-T4）/ §6 用例清单。
    /// 判据：`apply_buff:stat=stamina_cost_pct` 且 `value ≤ -90`（已到乘率下限 0.1）。
    /// 黄不红：行为合法，只是作者的「-100 = 免费」预期会落空（数值仍按 10% 下限算）。
    /// 与 StaticRuntimeState 集合串行：本类断言文案里的中文（“不会”），而 `AffixTests` 等会翻进程级 `L.UseEnglish`。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillStaminaCostFloorLintTests
    {
        /// <summary>T3：-90（恰到底）与 -100（写更低）都必须出黄，且文案引用常量换算后的百分比。</summary>
        [Fact]
        public void StaminaFloor_LintYellow_Hits()
        {
            foreach (string value in new[] { "-90", "-100" })
            {
                var report = SkillDefV3Lint.LintSingle(Def("stamina_cost_pct", value));
                var issue = report.Issues.Single(i => i.Code == SkillDefV3Lint.YStaminaCostFloorClamped);
                Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
                Assert.Equal("payloads[0].value", issue.Field);
                Assert.Contains("10%", issue.Message);   // 乘率下限 = 常量换算（不是手写文案）
                Assert.Contains("90%", issue.Message);   // 最多可省 = 100 - 10
                Assert.Contains("不会", issue.Message);
            }
        }

        /// <summary>T4：-25（未到底）不黄；非体力 stat 写 -100 也不黄（判据按 stat 单源分词）。</summary>
        [Fact]
        public void StaminaFloor_LintYellow_Misses()
        {
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(Def("stamina_cost_pct", "-25")).Issues,
                i => i.Code == SkillDefV3Lint.YStaminaCostFloorClamped);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(Def("damage_taken_pct", "-100")).Issues,
                i => i.Code == SkillDefV3Lint.YStaminaCostFloorClamped);
            // 体力「加价」方向当然也不黄（value > -90）。
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(Def("stamina_cost_pct", "50")).Issues,
                i => i.Code == SkillDefV3Lint.YStaminaCostFloorClamped);
        }

        private static SkillDefV3 Def(string stat, string value)
        {
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = stat;
            payload.Params["value"] = value;
            payload.Params["duration"] = "6";
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_STAMINA_FLOOR",
                WuhunId = "W01",
                School = "强攻",
                Name = "体耗下限",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Payloads = new List<SkillDefPayloadV3> { payload }
            };
        }
    }
}
