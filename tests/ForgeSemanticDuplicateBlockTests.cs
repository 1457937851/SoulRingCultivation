using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 语义荒谬收紧批 · S9：完全相同效果块重复（黄 duplicate_payload_block）。
    // 窄判据单源 SkillTargetEffectDirectionRules.IsSamePayloadBlock（同 kind + 同参数 + 同块级时机 + 同曲线；
    // 忽略空值项；带块级条件 / 嵌套子技能的块不参与比较）。
    // ============================================================================================
    public sealed class ForgeSemanticDuplicateBlockTests
    {
        private static SkillDefV3 Def(SkillTargeting targeting, SkillDelivery delivery, params SkillPayloadKind[] kinds)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_semdup",
                WuhunId = "W01",
                School = "强攻",
                Name = "重复块样本",
                CostSpirit = 10f,
                Cd = 5f,
                Targeting = targeting,
                Delivery = delivery
            };
            foreach (SkillPayloadKind kind in kinds)
            {
                def.Payloads.Add(Block(kind));
            }
            return def;
        }

        private static SkillDefPayloadV3 Block(SkillPayloadKind kind)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            switch (kind)
            {
                case SkillPayloadKind.Damage:
                    p.Params["scale"] = "1";
                    p.Params["type"] = "slash";
                    break;
                case SkillPayloadKind.Dot:
                    p.Params["scale"] = "1";
                    p.Params["type"] = "slash";
                    p.Params["duration"] = "3";
                    break;
                case SkillPayloadKind.ApplyBuff:
                    p.Params["stat"] = "damage_pct";
                    p.Params["value"] = "10";
                    p.Params["duration"] = "5";
                    break;
                default:
                    break;
            }
            return p;
        }

        private static List<SkillDefLintIssue> Lint(SkillDefV3 def)
        {
            return SkillDefV3Lint.LintSingle(def).Issues;
        }

        private static bool Has(List<SkillDefLintIssue> issues, string code)
        {
            return issues.Any(i => i.Code == code);
        }

        // ============================================================================================
        // 五、S9 完全相同效果块重复（黄）
        // ============================================================================================

        [Fact]
        public void S9_IdenticalBlocks_IsYellow()
        {
            SkillDefV3 def = Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage, SkillPayloadKind.Damage);
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            SkillDefLintIssue issue = report.Issues.SingleOrDefault(i => i.Code == SkillDefV3Lint.YDuplicatePayloadBlock);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("payloads[1].kind", issue.Field);
            Assert.Contains("第 1 个", issue.Message);
            Assert.Contains("第 2 个", issue.Message);
            Assert.False(string.IsNullOrWhiteSpace(issue.Suggestion));
            Assert.True(report.CanSave);   // 黄：可存

            // 三块全同 ⇒ 恰 2 条（不是 3 条）
            SkillDefV3 three = Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant,
                SkillPayloadKind.Damage, SkillPayloadKind.Damage, SkillPayloadKind.Damage);
            Assert.Equal(2, Lint(three).Count(i => i.Code == SkillDefV3Lint.YDuplicatePayloadBlock));

            // 其它 kind 的完全相同块同样报
            Assert.True(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff, SkillPayloadKind.ApplyBuff)), SkillDefV3Lint.YDuplicatePayloadBlock));
            Assert.True(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Dot, SkillPayloadKind.Dot)), SkillDefV3Lint.YDuplicatePayloadBlock));
        }

        [Fact]
        public void S9_EmptyValueIsTreatedAsMissing()
        {
            // stat2="" 与「未写 stat2」视同 ⇒ 两块仍是完全相同
            SkillDefV3 def = Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff, SkillPayloadKind.ApplyBuff);
            def.Payloads[1].Params["stat2"] = "";
            Assert.True(Has(Lint(def), SkillDefV3Lint.YDuplicatePayloadBlock));
        }

        [Fact]
        public void S9_DifferentParamsSameKind_NoCode()
        {
            // 同 kind 不同参数：合法（不同伤害类型 / 不同属性），不报
            SkillDefV3 dmg = Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage, SkillPayloadKind.Damage);
            dmg.Payloads[1].Params["scale"] = "2";
            Assert.False(Has(Lint(dmg), SkillDefV3Lint.YDuplicatePayloadBlock));

            SkillDefV3 dmgType = Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage, SkillPayloadKind.Damage);
            dmgType.Payloads[1].Params["type"] = "fire";
            Assert.False(Has(Lint(dmgType), SkillDefV3Lint.YDuplicatePayloadBlock));

            SkillDefV3 buff = Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff, SkillPayloadKind.ApplyBuff);
            buff.Payloads[1].Params["stat"] = "crit_chance_pct";
            Assert.False(Has(Lint(buff), SkillDefV3Lint.YDuplicatePayloadBlock));

            // 不同 kind（即使都无参数）：不算重复
            SkillDefV3 diffKind = Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage, SkillPayloadKind.Dot);
            Assert.False(Has(Lint(diffKind), SkillDefV3Lint.YDuplicatePayloadBlock));
        }

        [Fact]
        public void S9_EscapeDoors_TimingConditionCurve_NoCode()
        {
            // ① 块级 timing 不同（on_cast vs on_end）⇒ 语义不同的两块
            SkillDefV3 timing = Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage, SkillPayloadKind.Damage);
            timing.Payloads[0].Timing = "on_cast";
            timing.Payloads[1].Timing = "on_end";
            Assert.False(Has(Lint(timing), SkillDefV3Lint.YDuplicatePayloadBlock));

            // ② 缺键 timing（null = 旧行为每跳全量）与显式 on_cast 不是同一语义
            SkillDefV3 timingNull = Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage, SkillPayloadKind.Damage);
            timingNull.Payloads[1].Timing = "on_cast";
            Assert.False(Has(Lint(timingNull), SkillDefV3Lint.YDuplicatePayloadBlock));

            // ③ 带块级条件的块不参与比较
            SkillDefV3 cond = Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage, SkillPayloadKind.Damage);
            cond.Payloads[1].Condition = new SkillDefConditionV3 { Kind = SkillDefConditionKind.StatusEffect, Params = new Dictionary<string, string> { { "stat", "slow" } } };
            Assert.False(Has(Lint(cond), SkillDefV3Lint.YDuplicatePayloadBlock));

            // ④ 块级曲线不同 ⇒ 不是同一块
            SkillDefV3 curve = Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage, SkillPayloadKind.Damage);
            curve.Payloads[1].ScaleByChannel.Rate = 0.5f;
            Assert.False(Has(Lint(curve), SkillDefV3Lint.YDuplicatePayloadBlock));

            // ⑤ 单块定义不可能重复
            Assert.False(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage)), SkillDefV3Lint.YDuplicatePayloadBlock));
        }
    }
}
