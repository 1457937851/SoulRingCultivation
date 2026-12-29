using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 26c C1/D2 片：模块化阶段模板排序 + 卡片删除含固定阶段 + 完整性告警 + 清空含固定阶段撤销恢复。
    /// 纯核心层契约（不碰 Unity/面板），面板仅接线。
    /// </summary>
    public sealed class SkillForgeModularTests
    {
        private static ActiveSkillRowV2 BaselineRow()
        {
            return new ActiveSkillRowV2
            {
                SkillId = "W01_1_1",
                WuhunId = "W01",
                Slot = 1,
                School = "强攻",
                NameBase = "基线测试技",
                DisplayDesc = "基线测试",
                Targeting = SkillTargeting.EnemyFrontSingle,
                Delivery = SkillDelivery.Instant,
            };
        }

        // ============================================================================================
        // C1：三模块模板 + 目录排序
        // ============================================================================================

        [Fact]
        public void BuildModuleTemplates_Three_IdsMatchModularConstants()
        {
            var modules = SkillDefV3TemplateSeeds.BuildModuleTemplates();
            Assert.Equal(3, modules.Count);
            Assert.Equal(SkillForgeModular.ModuleTargetingId, modules[0].Id);
            Assert.Equal(SkillForgeModular.ModuleDeliveryId, modules[1].Id);
            Assert.Equal(SkillForgeModular.ModuleHandlerId, modules[2].Id);
        }

        [Fact]
        public void ModuleStageOf_MapsThreeIdsToKinds()
        {
            Assert.Equal(SkillForgeCardKind.Targeting, SkillForgeModular.ModuleStageOf(SkillForgeModular.ModuleTargetingId));
            Assert.Equal(SkillForgeCardKind.Delivery, SkillForgeModular.ModuleStageOf(SkillForgeModular.ModuleDeliveryId));
            Assert.Equal(SkillForgeCardKind.Handler, SkillForgeModular.ModuleStageOf(SkillForgeModular.ModuleHandlerId));
            Assert.Null(SkillForgeModular.ModuleStageOf("TMPL_weapon_meteor"));
            Assert.False(SkillForgeModular.IsModuleTemplateId(SkillForgeWorkbench.FromScratchTemplateId));
        }

        [Fact]
        public void FromAllTemplates_FromScratchFirst_ThenThreeModules_ThenArchetypes()
        {
            var wb = SkillForgeWorkbench.FromAllTemplates(new[] { BaselineRow() });
            var all = wb.Query(null, "");

            Assert.Equal(SkillForgeWorkbench.FromScratchTemplateId, all[0].Id);
            Assert.Equal(SkillForgeModular.ModuleTargetingId, all[1].Id);
            Assert.Equal(SkillForgeModular.ModuleDeliveryId, all[2].Id);
            Assert.Equal(SkillForgeModular.ModuleHandlerId, all[3].Id);
            // 三模块之后才是 14 原型（武器陨石居首）
            Assert.Equal(SkillTemplateRules.Prefix + "weapon_meteor", all[4].Id);
        }

        // ============================================================================================
        // C1：模块应用 + 卡片删除（含固定阶段）
        // ============================================================================================

        [Fact]
        public void ApplyModule_AddsTargetingStage_WithoutClobberingOthers()
        {
            var modules = SkillDefV3TemplateSeeds.BuildModuleTemplates();
            var def = new SkillDefV3 { SkillId = "CUST_X", Name = "我的技能" };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            var presence = new SkillForgeStagePresence { HasTargeting = false, HasDelivery = true };

            Assert.True(SkillForgeModular.ApplyModule(def, presence, SkillForgeCardKind.Targeting, modules[0].Definition));
            Assert.True(presence.HasTargeting);
            Assert.Equal(SkillTargeting.EnemyCirclePoint, def.Targeting);
            Assert.Equal("5", def.TargetParams["radius"]);
            // 不覆盖身份/效果块
            Assert.Equal("我的技能", def.Name);
            Assert.Single(def.Payloads);
        }

        [Fact]
        public void RemoveStage_RealDelete_WritesNoneAndClearsParams_NoOpWhenAbsent()
        {
            var def = new SkillDefV3
            {
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Projectile,
                SpecialHandler = SkillSpecialHandler.SpawnObstacle,
            };
            def.TargetParams["radius"] = "5";
            def.DeliveryParams["speed"] = "25";
            var presence = new SkillForgeStagePresence();

            Assert.True(SkillForgeModular.RemoveStage(def, presence, SkillForgeCardKind.Targeting));
            Assert.Equal(SkillTargeting.None, def.Targeting); // 真删回写 def（保存再选回不复活）
            Assert.Empty(def.TargetParams);
            Assert.False(presence.HasTargeting);
            Assert.False(SkillForgeModular.RemoveStage(def, presence, SkillForgeCardKind.Targeting)); // 已删 → false

            Assert.True(SkillForgeModular.RemoveStage(def, presence, SkillForgeCardKind.Delivery));
            Assert.Equal(SkillDelivery.None, def.Delivery);
            Assert.Empty(def.DeliveryParams);
            Assert.False(presence.HasDelivery);

            Assert.True(SkillForgeModular.RemoveStage(def, presence, SkillForgeCardKind.Handler));
            Assert.Equal(SkillSpecialHandler.None, def.SpecialHandler);
            Assert.False(SkillForgeModular.RemoveStage(def, presence, SkillForgeCardKind.Handler)); // 已无钩子 → false
        }

        [Fact]
        public void FromDef_DerivesPresenceFromNoneState()
        {
            var def = new SkillDefV3 { Targeting = SkillTargeting.None, Delivery = SkillDelivery.Projectile };
            var p = SkillForgeStagePresence.FromDef(def);
            Assert.False(p.HasTargeting);
            Assert.True(p.HasDelivery);

            Assert.True(SkillForgeStagePresence.FromDef(new SkillDefV3()).HasTargeting); // 默认 self/instant 非 None
            Assert.True(SkillForgeStagePresence.FromDef(null).HasTargeting); // 空回落全在
        }

        [Fact]
        public void Downcast_NoneTargetingOrDelivery_FailsCompile()
        {
            var noTarget = new SkillDefV3
            {
                SkillId = "CUST_X",
                Targeting = SkillTargeting.None,
                Delivery = SkillDelivery.Instant,
            };
            noTarget.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillDefV3Downcast.TryCompile(noTarget, out plan, out error));
            Assert.Contains("瞄准", error);

            var noDelivery = new SkillDefV3
            {
                SkillId = "CUST_Y",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.None,
            };
            noDelivery.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            Assert.False(SkillDefV3Downcast.TryCompile(noDelivery, out plan, out error));
            Assert.Contains("投送", error);
        }

        [Fact]
        public void BuildCardFlow_OmitsMissingTargetingDelivery()
        {
            var def = new SkillDefV3 { Targeting = SkillTargeting.EnemyCirclePoint, Delivery = SkillDelivery.Projectile };
            var presence = new SkillForgeStagePresence { HasTargeting = false, HasDelivery = true };
            var cards = SkillForgeWorkbench.BuildCardFlow(def, presence);

            // 片 5b-1：触发卡（S5/H9 层导航）恒在主动技首位，然后是投送；瞄准被省略。
            // 批 C P3a（单档化）：基础卡更在触发卡之前（恒最左）。
            Assert.Equal(SkillForgeCardKind.Common, cards[0].Kind);
            Assert.Equal(SkillForgeCardKind.Trigger, cards[1].Kind);
            Assert.Equal(SkillForgeCardKind.Delivery, cards[2].Kind);
            Assert.DoesNotContain(cards, c => c.Kind == SkillForgeCardKind.Targeting);
        }

        // ============================================================================================
        // C1：完整性告警（缺瞄准/投送，不硬拦截）
        // ============================================================================================

        [Fact]
        public void IsFlowComplete_RequiresTargetingAndDelivery()
        {
            var p = new SkillForgeStagePresence();
            Assert.True(SkillForgeModular.IsFlowComplete(p));

            p.HasTargeting = false;
            Assert.False(SkillForgeModular.IsFlowComplete(p));
            Assert.Contains("目标", SkillForgeModular.MissingStageHint(p));
            Assert.DoesNotContain("瞄准", SkillForgeModular.MissingStageHint(p));

            p.HasDelivery = false;
            Assert.False(SkillForgeModular.IsFlowComplete(p));
            Assert.Contains("投送", SkillForgeModular.MissingStageHint(p));

            Assert.Equal("", SkillForgeModular.MissingStageHint(new SkillForgeStagePresence()));
        }

        // ============================================================================================
        // D2：清空含固定阶段 + 撤销恢复
        // ============================================================================================

        [Fact]
        public void ClearAll_ClearsFixedStagesAndPayloads_UndoRestoresAll()
        {
            var def = new SkillDefV3
            {
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Projectile,
                // 模块组装化批 B5b：`special_traversal` 已硬退役 ⇒ 用留存钩子 spawn_obstacle 继续钉
                // 「清空/撤销能带着 handler 往返」这条行为。
                SpecialHandler = SkillSpecialHandler.SpawnObstacle,
            };
            def.TargetParams["radius"] = "5";
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            var presence = new SkillForgeStagePresence();

            var history = new SkillForgeHistory();
            history.Reset(def, presence);

            Assert.True(SkillForgeModular.ClearAll(def, presence));
            Assert.False(presence.HasTargeting);
            Assert.False(presence.HasDelivery);
            Assert.Empty(def.Payloads);
            Assert.Equal(SkillSpecialHandler.None, def.SpecialHandler);
            Assert.Equal(SkillTargeting.None, def.Targeting); // 真删回写 def
            Assert.Equal(SkillDelivery.None, def.Delivery);
            Assert.Empty(def.TargetParams);
            Assert.Empty(def.DeliveryParams);

            history.Record(def, presence);
            SkillDefV3 restored;
            SkillForgeStagePresence rp;
            Assert.True(history.Undo(out restored, out rp));
            Assert.Equal(SkillTargeting.EnemyCirclePoint, restored.Targeting);
            Assert.Equal(SkillDelivery.Projectile, restored.Delivery);
            Assert.Equal(SkillSpecialHandler.SpawnObstacle, restored.SpecialHandler);
            Assert.Single(restored.Payloads);
            Assert.True(rp.HasTargeting);
            Assert.True(rp.HasDelivery);
        }

        [Fact]
        public void ClearAll_Empty_ReturnsFalse_AndCanClearFalse()
        {
            var def = new SkillDefV3 { Targeting = SkillTargeting.None, Delivery = SkillDelivery.None }; // 空：无卡
            var presence = SkillForgeStagePresence.FromDef(def);
            Assert.False(SkillForgeModular.CanClear(def, presence));
            Assert.False(SkillForgeModular.ClearAll(def, presence));
        }
    }
}
