using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊组合摸底修复批 ③（report.md §4 / report-l4-l5.md §4）：
    //   `effect.damage.type` / `effect.dot.type` 下拉含非法值 `damage`（选了就红 param_value_symbol）。
    //   修法 = 两个效果块字段改用 10 值 EffectDamageTypeOptions()（DamageTypeOptions 仍 11 值供伤害拆散段）。
    // ============================================================================================
    public sealed class ForgeComboFix03DamageTypeDropdownTests
    {
        private static SkillDefV3 DefWith(SkillPayloadKind kind, string type)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f,
                Cd = 5f,
                SkillId = "dd_custom_fix03",
                WuhunId = "W01",
                School = "强攻",
                Name = "伤害类型",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant
            };
            var p = new SkillDefPayloadV3 { Kind = kind };
            p.Params["scale"] = "1";
            p.Params["type"] = type;
            if (kind == SkillPayloadKind.Dot) p.Params["duration"] = "5";
            def.Payloads.Add(p);
            return def;
        }

        private static SkillParamMap MapOf(Dictionary<string, string> dict)
        {
            return SkillParamMap.FromDictionary(new Dictionary<string, string>(dict, StringComparer.Ordinal), "");
        }

        [Fact]
        public void EffectTypeDropdowns_AreTenVocabularyWires_NoUnspecifiedDamage()
        {
            ForgeFieldMeta damageMeta = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerEffectDamage).Single(m => m.Field == "type");
            ForgeFieldMeta dotMeta = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerEffectDot).Single(m => m.Field == "type");
            foreach (ForgeFieldMeta meta in new[] { damageMeta, dotMeta })
            {
                Assert.Equal(10, meta.EnumValues.Length);
                Assert.DoesNotContain(meta.EnumValues, e => e.Wire == "damage");
                foreach (ForgeEnumOption o in meta.EnumValues)
                {
                    SkillDamageType parsed;
                    Assert.True(SkillDamageTypeVocabulary.TryParse(o.Wire, out parsed), o.Wire);
                }
            }
            // 伤害拆散段下拉保持 11 值（F11 锁：含 chop/damage，与 SkillDamageComposition.IsKnownType 对齐）
            ForgeEnumOption[] all = ForgeFieldMetaTable.DamageTypeOptions();
            Assert.Equal(11, all.Length);
            Assert.Contains(all, o => o.Wire == "damage");
            SkillDamageComposition comp;
            string compError;
            Assert.True(SkillDamageComposition.TryParse("damage@1", out comp, out compError), compError);
        }

        [Fact]
        public void EveryDropdownValue_LintsAndCompiles_ForDamageAndDot()
        {
            foreach (string wire in SkillDamageTypeVocabulary.Names)
            {
                foreach (SkillPayloadKind kind in new[] { SkillPayloadKind.Damage, SkillPayloadKind.Dot })
                {
                    SkillDefV3 def = DefWith(kind, wire);
                    SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
                    Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
                    Assert.True(report.CanSave, kind + "/" + wire);
                    Assert.True(SkillParamRules.TryValidatePayload(
                        new SkillPayloadSpec(kind, MapOf(def.Payloads[0].Params), ""), out string error), error);
                }
            }
        }

        [Fact]
        public void HandWrittenUnspecifiedDamage_IsStillRed_NotSilentlyAccepted()
        {
            SkillDefV3 def = DefWith(SkillPayloadKind.Damage, "damage");
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDamage, "type", "damage"));
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.False(report.CanSave);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol
                                                && i.Severity == SkillDefLintSeverity.Red);
        }
    }
}
