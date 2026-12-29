using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊组合摸底修复批 ①（.scratch/forge-combo-sweep/report-l4-l5.md §4）：
    //   apply_buff 的 stat2 与 value2 必须成对。
    //   修法 = 五层写口写非空 stat2 时自动补 value2 缺省（已有值不覆盖 / 清 stat2 连清 value2）
    //          + lint 复用既有红码 payload_required_key_missing 兜底成对缺失（不新增 code 种类）。
    // ============================================================================================
    public sealed class ForgeComboFix01Stat2Value2PairTests
    {
        private static SkillDefV3 DefWithBuff()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f,
                Cd = 5f,
                SkillId = "dd_custom_fix01",
                WuhunId = "W01",
                School = "强攻",
                Name = "副属性成对",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant
            };
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            p.Params["stat"] = "damage_pct";
            p.Params["value"] = "10";
            p.Params["duration"] = "5";
            def.Payloads.Add(p);
            return def;
        }

        private static SkillParamMap MapOf(Dictionary<string, string> dict)
        {
            return SkillParamMap.FromDictionary(new Dictionary<string, string>(dict, StringComparer.Ordinal), "");
        }

        [Fact]
        public void WriteStat2_OnApplyBuff_AutoFillsValue2Default_AndCompiles()
        {
            SkillDefV3 def = DefWithBuff();
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectApplyBuff, "stat2", "move_speed_pct"));
            SkillDefPayloadV3 p = def.Payloads[0];
            Assert.Equal("move_speed_pct", p.Params["stat2"]);
            Assert.Equal(ForgePanelLayerMap.ApplyBuffSecondValueDefault, p.Params["value2"]);

            // 语法层（TryCompile 的前置硬校验）通过 + lint 无红
            Assert.True(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(p.Kind, MapOf(p.Params), ""), out string error), error);
            Assert.True(SkillDefV3Lint.LintSingle(def).CanSave);
        }

        [Fact]
        public void WriteStat2_DoesNotOverwriteExistingValue2_IncludingExplicitZero()
        {
            SkillDefV3 def = DefWithBuff();
            def.Payloads[0].Params["value2"] = "25";
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectApplyBuff, "stat2", "crit_chance_pct"));
            Assert.Equal("25", def.Payloads[0].Params["value2"]);

            SkillDefV3 zero = DefWithBuff();
            zero.Payloads[0].Params["value2"] = "0";
            Assert.True(ForgePanelLayerMap.TryWrite(zero, ForgeFieldMetaTable.LayerEffectApplyBuff, "stat2", "crit_chance_pct"));
            Assert.Equal("0", zero.Payloads[0].Params["value2"]);
            // 边界「写 stat2 但 value2=0」：成对在场且数值合法 ⇒ 语法层过 + lint 不报成对红
            Assert.True(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(zero.Payloads[0].Kind, MapOf(zero.Payloads[0].Params), ""), out string error), error);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(zero).Issues,
                i => i.Code == SkillDefV3Lint.RPayloadRequiredKeyMissing);
        }

        [Fact]
        public void ClearStat2_RemovesBothKeys_NoOrphanValue2()
        {
            SkillDefV3 def = DefWithBuff();
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectApplyBuff, "stat2", "move_speed_pct"));
            Assert.True(def.Payloads[0].Params.ContainsKey("value2"));

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectApplyBuff, "stat2", ""));
            Assert.False(def.Payloads[0].Params.ContainsKey("stat2"));
            Assert.False(def.Payloads[0].Params.ContainsKey("value2"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RPayloadRequiredKeyMissing);
        }

        [Fact]
        public void Lint_Stat2WithoutValue2_IsRed_WithExistingCode()
        {
            SkillDefV3 def = DefWithBuff();
            def.Payloads[0].Params["stat2"] = "move_speed_pct";
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.False(report.CanSave);
            SkillDefLintIssue issue = report.Issues.Single(i => i.Code == SkillDefV3Lint.RPayloadRequiredKeyMissing);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("payloads[0].params.value2", issue.Field);
            Assert.Contains("value2", issue.Message);
            Assert.Contains("value2", issue.Suggestion);
        }

        [Fact]
        public void Lint_Value2WithoutStat2_IsRed_AndNamesStat2()
        {
            SkillDefV3 def = DefWithBuff();
            def.Payloads[0].Params["value2"] = "10";
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.False(report.CanSave);
            SkillDefLintIssue issue = report.Issues.Single(i => i.Code == SkillDefV3Lint.RPayloadRequiredKeyMissing);
            Assert.Equal("payloads[0].params.stat2", issue.Field);
            Assert.Contains("stat2", issue.Suggestion);
        }

        [Fact]
        public void Lint_PairedStat2Value2_NoRequiredKeyRed()
        {
            SkillDefV3 def = DefWithBuff();
            def.Payloads[0].Params["stat2"] = "move_speed_pct";
            def.Payloads[0].Params["value2"] = "0";
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RPayloadRequiredKeyMissing);
        }

        [Fact]
        public void WriteStat2_SameAsStat_IsRejected_AndStatToStat2Too()
        {
            SkillDefV3 def = DefWithBuff();   // stat=damage_pct
            Assert.False(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectApplyBuff, "stat2", "damage_pct"));
            Assert.False(def.Payloads[0].Params.ContainsKey("stat2"));
            Assert.False(def.Payloads[0].Params.ContainsKey("value2"));

            // 先写合法副属性，再把主属性改成同槽位 ⇒ 同样拒写
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectApplyBuff, "stat2", "move_speed_pct"));
            Assert.False(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectApplyBuff, "stat", "move_speed_pct"));
            Assert.Equal("damage_pct", def.Payloads[0].Params["stat"]);
            Assert.Equal("move_speed_pct", def.Payloads[0].Params["stat2"]);
        }

        [Fact]
        public void Dropdown_Stat2ExcludesCurrentStat_SingleSource()
        {
            SkillDefV3 def = DefWithBuff();
            List<string> options = ForgePanelLayerNav.AllowedApplyBuffStat2Wires(def, 0);
            Assert.DoesNotContain("damage_pct", options);
            Assert.Equal(33, options.Count);   // 34 - 与 stat 同槽位那 1 个
        }

        [Fact]
        public void Lint_SameStatAndStat2_IsRed_ParamValueSymbol()
        {
            SkillDefV3 def = DefWithBuff();
            def.Payloads[0].Params["stat2"] = "damage_pct";
            def.Payloads[0].Params["value2"] = "5";
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.False(report.CanSave);
            SkillDefLintIssue issue = report.Issues.Single(i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("payloads[0].params.stat2", issue.Field);
            Assert.Contains("同一个属性", issue.Message);
            // 与计划编译层同结论（TryCompile 同样拒）
            Assert.False(SkillDefV3Downcast.TryCompile(def, out _, out string compileError));
            Assert.Contains("同一个属性", compileError);
        }
    }
}
