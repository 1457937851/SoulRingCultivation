using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊组合摸底修复批 ⑤（report.md §4 / report-l4-l5.md §4）：
    //   `effect.common.timing=per_tick` 只该给 damage / heal_resource 效果块。
    //   修法 = 单源 SkillZoneTimingRules.IsPerTickKindAllowed：lint 改读它 + 面板下拉过滤 AllowedTimingWires
    //          + 五层写口 TryWritePayloadTiming 拒写非白名单 per_tick。
    // ============================================================================================
    public sealed class ForgeComboFix05TimingPerTickTests
    {
        private static SkillDefV3 ZoneDef(SkillPayloadKind kind)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f,
                Cd = 5f,
                SkillId = "dd_custom_fix05",
                WuhunId = "W01",
                School = "强攻",
                Name = "时机白名单",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.PersistentZone
            };
            def.DeliveryParams["duration"] = "5";
            def.DeliveryParams["radius"] = "4";
            def.DeliveryParams["tick_interval"] = "1";
            var p = new SkillDefPayloadV3 { Kind = kind };
            if (kind == SkillPayloadKind.ApplyBuff)
            {
                p.Params["stat"] = "damage_pct";
                p.Params["value"] = "10";
                p.Params["duration"] = "5";
            }
            else if (kind == SkillPayloadKind.Damage)
            {
                p.Params["scale"] = "1";
                p.Params["type"] = "slash";
            }
            else if (kind == SkillPayloadKind.HealResource)
            {
                p.Params["resource"] = "hp";
                p.Params["amount"] = "10";
            }
            else
            {
                p.Params["scale"] = "1";
                p.Params["type"] = "slash";
                p.Params["duration"] = "3";
            }
            def.Payloads.Add(p);
            return def;
        }

        [Fact]
        public void Predicate_OnlyDamageAndHealResource()
        {
            foreach (SkillPayloadKind kind in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                bool expected = kind == SkillPayloadKind.Damage || kind == SkillPayloadKind.HealResource;
                Assert.Equal(expected, SkillZoneTimingRules.IsPerTickKindAllowed(kind));
            }
        }

        [Fact]
        public void AllowedTimingWires_FiltersPerTickBySelectedBlockKind()
        {
            Assert.Equal("on_cast|on_end|per_tick",
                string.Join("|", ForgePanelLayerNav.AllowedTimingWires(ZoneDef(SkillPayloadKind.Damage), -1)));
            Assert.Equal("on_cast|on_end|per_tick",
                string.Join("|", ForgePanelLayerNav.AllowedTimingWires(ZoneDef(SkillPayloadKind.HealResource), 0)));
            Assert.Equal("on_cast|on_end",
                string.Join("|", ForgePanelLayerNav.AllowedTimingWires(ZoneDef(SkillPayloadKind.ApplyBuff), 0)));
            Assert.Equal("on_cast|on_end",
                string.Join("|", ForgePanelLayerNav.AllowedTimingWires(ZoneDef(SkillPayloadKind.Dot), 0)));

            // 按选中块下标（第二块 apply_buff 不给 per_tick，第一块 damage 给）
            SkillDefV3 def = ZoneDef(SkillPayloadKind.Damage);
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            Assert.Contains("per_tick", ForgePanelLayerNav.AllowedTimingWires(def, 0));
            Assert.DoesNotContain("per_tick", ForgePanelLayerNav.AllowedTimingWires(def, 1));
        }

        [Fact]
        public void WriteGate_RejectsPerTickOnNonDamageHeal_AllowsOthers()
        {
            SkillDefV3 buff = ZoneDef(SkillPayloadKind.ApplyBuff);
            Assert.False(ForgePanelLayerMap.TryWrite(buff, ForgeFieldMetaTable.LayerEffectCommon, "timing", 0, "per_tick"));
            Assert.Null(buff.Payloads[0].Timing);
            Assert.True(ForgePanelLayerMap.TryWrite(buff, ForgeFieldMetaTable.LayerEffectCommon, "timing", 0, "on_end"));
            Assert.Equal("on_end", buff.Payloads[0].Timing);

            SkillDefV3 dmg = ZoneDef(SkillPayloadKind.Damage);
            Assert.True(ForgePanelLayerMap.TryWrite(dmg, ForgeFieldMetaTable.LayerEffectCommon, "timing", 0, "per_tick"));
            Assert.Equal("per_tick", dmg.Payloads[0].Timing);
            SkillDefV3 heal = ZoneDef(SkillPayloadKind.HealResource);
            Assert.True(ForgePanelLayerMap.TryWrite(heal, ForgeFieldMetaTable.LayerEffectCommon, "timing", 0, "per_tick"));
            Assert.Equal("per_tick", heal.Payloads[0].Timing);
        }

        [Fact]
        public void Lint_PerTickOnBuff_IsRed_PerTickOnDamageHeal_IsGreen_WithSingleSource()
        {
            SkillDefV3 buff = ZoneDef(SkillPayloadKind.ApplyBuff);
            buff.Payloads[0].Timing = "per_tick";
            Assert.Contains(SkillDefV3Lint.LintSingle(buff).Issues,
                i => i.Code == SkillDefV3Lint.RPayloadTimingInvalid && i.Severity == SkillDefLintSeverity.Red);

            foreach (SkillPayloadKind kind in new[] { SkillPayloadKind.Damage, SkillPayloadKind.HealResource })
            {
                SkillDefV3 ok = ZoneDef(kind);
                ok.Payloads[0].Timing = "per_tick";
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(ok).Issues,
                    i => i.Code == SkillDefV3Lint.RPayloadTimingInvalid);
            }
        }
    }
}
