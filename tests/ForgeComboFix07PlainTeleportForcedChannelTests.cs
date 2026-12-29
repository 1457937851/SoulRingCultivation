using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊组合摸底修复批 ⑦（report.md §4 / report-l4-l5.md §3）：
    //   五层写口缺 ApplyPlainForcedChannelDefaults 自动切强制引导 ⇒ 选 to_marked_point_plain 直接红
    //   plain_teleport_forced_channel。
    //   修法 = ForgePanelLayerMap.TryWriteDeliveryParam 写 destination_mode 成功后调
    //          SkillForgeEditing.ApplyPlainForcedChannelDefaults（与旧 SetValue 路径同一模式/同一判据）。
    // ============================================================================================
    public sealed class ForgeComboFix07PlainTeleportForcedChannelTests
    {
        private static SkillDefV3 DashDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f,
                Cd = 5f,
                SkillId = "dd_custom_fix07",
                WuhunId = "W01",
                School = "强攻",
                Name = "纯地图传送",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.DashMove
            };
            def.DeliveryParams["distance"] = "6";
            def.DeliveryParams["distance_mode"] = "fixed";
            return def;
        }

        [Fact]
        public void FiveLayerWrite_DestinationModePlain_AutoSwitchesForcedChannel_AndLintGreen()
        {
            SkillDefV3 def = DashDef();
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDash,
                SkillDisplacementRules.DestinationModeKey, "to_marked_point_plain"));

            Assert.Equal(SkillDelivery.ChannelHold, def.Delivery);
            Assert.Equal("10", def.DeliveryParams[SkillDisplacementRules.PlainChannelDurationKey]);
            Assert.Equal("1", def.DeliveryParams[SkillDisplacementRules.PlainChannelLockMoveKey]);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RPlainTeleportForcedChannel);
            Assert.Equal("channel_hold", ForgePanelLayerMap.ResolveTriggerKind(def));
        }

        [Fact]
        public void FiveLayerWrite_OtherDestinationMode_LeavesDeliveryAlone()
        {
            SkillDefV3 def = DashDef();
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDash,
                SkillDisplacementRules.DestinationModeKey, "to_aim_point"));
            Assert.Equal(SkillDelivery.DashMove, def.Delivery);
            Assert.False(def.DeliveryParams.ContainsKey(SkillDisplacementRules.PlainChannelDurationKey));
            Assert.False(def.DeliveryParams.ContainsKey(SkillDisplacementRules.PlainChannelLockMoveKey));
        }

        [Fact]
        public void FiveLayerWrite_Plain_RespectsLongerDuration_AndMovePolicyForm()
        {
            SkillDefV3 def = DashDef();
            def.DeliveryParams[SkillDisplacementRules.PlainChannelDurationKey] = "15";
            def.DeliveryParams[SkillDisplacementRules.PlainChannelMovePolicyKey] = "free";
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDash,
                SkillDisplacementRules.DestinationModeKey, "to_marked_point_plain"));
            Assert.Equal("15", def.DeliveryParams[SkillDisplacementRules.PlainChannelDurationKey]);
            Assert.Equal(SkillDisplacementRules.PlainChannelMovePolicyLocked,
                def.DeliveryParams[SkillDisplacementRules.PlainChannelMovePolicyKey]);
            Assert.False(def.DeliveryParams.ContainsKey(SkillDisplacementRules.PlainChannelLockMoveKey));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RPlainTeleportForcedChannel);
        }
    }
}
