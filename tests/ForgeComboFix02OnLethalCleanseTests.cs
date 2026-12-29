using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊组合摸底修复批 ②（report-l4-l5.md §4）：
    //   `apply_buff.on_lethal_cleanse` 面板控件 Toggle 写 0/1、语法层要 none/all/custom/vanilla。
    //   修法 = meta 控件改四词 Select（与词表对齐）+ lint 复用既有红码 param_value_symbol 兜底旧 0/1。
    // ============================================================================================
    public sealed class ForgeComboFix02OnLethalCleanseTests
    {
        private static SkillDefV3 DeathWardDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f,
                Cd = 5f,
                SkillId = "dd_custom_fix02",
                WuhunId = "W01",
                School = "强攻",
                Name = "免死清负面",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant
            };
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            p.Params["stat"] = "death_ward";
            p.Params["value"] = "1";
            p.Params["duration"] = "5";
            def.Payloads.Add(p);
            return def;
        }

        private static ForgeFieldMeta Meta()
        {
            return ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerEffectApplyBuff)
                .Single(m => m.Field == DeathWardSaveRules.OnLethalCleanseKey);
        }

        private static SkillParamMap MapOf(Dictionary<string, string> dict)
        {
            return SkillParamMap.FromDictionary(new Dictionary<string, string>(dict, StringComparer.Ordinal), "");
        }

        [Fact]
        public void Meta_IsSelectWithFourCleanseWords_SingleSource()
        {
            ForgeFieldMeta meta = Meta();
            Assert.Equal(ForgeControlKind.Select, meta.Control);
            Assert.Equal(DeathWardSaveRules.CleanseNoneWire, meta.Default);
            Assert.Equal("stat = death_ward", meta.VisibleWhen);
            Assert.Equal(string.Join("|", DeathWardSaveRules.CleanseNames),
                string.Join("|", meta.EnumValues.Select(e => e.Wire)));
            for (int i = 0; i < meta.EnumValues.Length; i++)
            {
                string wire = meta.EnumValues[i].Wire;
                Assert.Equal(SkillForgeFieldLabels.ParamValue(DeathWardSaveRules.OnLethalCleanseKey, wire), meta.EnumValues[i].Label);
                // 下拉每个值都必须被语法层词表接受（控件与词表同源）
                bool hasCleanse;
                SkillCleanseScope scope;
                Assert.True(DeathWardSaveRules.TryParseCleanse(wire, out hasCleanse, out scope));
            }
        }

        [Fact]
        public void WriteAndRead_AllFourWords_RoundTrip_AndCompile()
        {
            foreach (string wire in DeathWardSaveRules.CleanseNames)
            {
                SkillDefV3 def = DeathWardDef();
                Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectApplyBuff,
                    DeathWardSaveRules.OnLethalCleanseKey, wire));
                Assert.Equal(wire, def.Payloads[0].Params[DeathWardSaveRules.OnLethalCleanseKey]);

                string read;
                Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerEffectApplyBuff,
                    DeathWardSaveRules.OnLethalCleanseKey, out read));
                Assert.Equal(wire, read);

                Assert.True(SkillParamRules.TryValidatePayload(
                    new SkillPayloadSpec(SkillPayloadKind.ApplyBuff, MapOf(def.Payloads[0].Params), ""), out string error), error);
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                    i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            }
        }

        [Theory]
        [InlineData("0")]
        [InlineData("1")]
        [InlineData("control")]
        [InlineData("dot")]
        [InlineData("ALL")]
        public void Lint_LegacyToggleOrOutOfVocabulary_IsRed_ParamValueSymbol(string raw)
        {
            SkillDefV3 def = DeathWardDef();
            def.Payloads[0].Params[DeathWardSaveRules.OnLethalCleanseKey] = raw;
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.False(report.CanSave);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol
                                                && i.Severity == SkillDefLintSeverity.Red);
            // 语法层同样拒收（两层同判）
            Assert.False(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.ApplyBuff, MapOf(def.Payloads[0].Params), ""), out string _));
        }
    }
}
