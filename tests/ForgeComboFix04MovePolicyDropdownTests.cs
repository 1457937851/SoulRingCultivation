using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊组合摸底修复批 ④（report.md §11）：
    //   `trigger.move_policy` 下拉含 slow，但五层写口只认 free/locked（写 lock_move 0/1 布尔）⇒ 选 slow 写不进。
    //   修法 = 下拉去 slow（保留 free/locked，与写口/读回投影一一对应）；slow 仍由数据层 channel.move_policy 表达。
    // ============================================================================================
    public sealed class ForgeComboFix04MovePolicyDropdownTests
    {
        private static SkillDefV3 ChannelDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f,
                Cd = 5f,
                SkillId = "dd_custom_fix04",
                WuhunId = "W01",
                School = "强攻",
                Name = "移动限制",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.ChannelHold
            };
            def.DeliveryParams["duration"] = "5";
            return def;
        }

        [Fact]
        public void Meta_MovePolicy_OnlyFreeAndLocked()
        {
            ForgeFieldMeta meta = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerTrigger)
                .Single(m => m.Field == "move_policy");
            Assert.Equal("free", meta.Default);
            Assert.Equal("free|locked", string.Join("|", meta.EnumValues.Select(e => e.Wire)));
            Assert.DoesNotContain(meta.EnumValues, e => e.Wire == "slow");
        }

        [Fact]
        public void EveryDropdownValue_WritesAndReadsBack_ThroughLayerMap()
        {
            foreach (ForgeEnumOption o in ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerTrigger)
                         .Single(m => m.Field == "move_policy").EnumValues)
            {
                SkillDefV3 def = ChannelDef();
                Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerTrigger, "move_policy", o.Wire), o.Wire);
                string expectedLockMove = o.Wire == "locked" ? "1" : "0";
                Assert.Equal(expectedLockMove, def.DeliveryParams["lock_move"]);

                string read;
                Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerTrigger, "move_policy", out read));
                Assert.Equal(o.Wire, ForgePanelLayerNav.MetaVisibleValue("trigger", "move_policy", read));
            }
        }

        [Fact]
        public void Slow_IsStillNotWritable_ByFiveLayerPath()
        {
            // 如实钉住：slow 在数据层合法（channel.move_policy），但五层面板写口写不进（v3 lock_move 是 0/1 布尔）
            SkillDefV3 def = ChannelDef();
            def.DeliveryParams["lock_move"] = "1";
            Assert.False(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerTrigger, "move_policy", "slow"));
            Assert.Equal("1", def.DeliveryParams["lock_move"]);
        }
    }
}
