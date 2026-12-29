using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 5b-1 层导航 + 卡片流层卡 xUnit 锁
    //   L1 卡片流层卡：主动=目标→触发→投送→效果块；被动=仅被动卡
    //   L2 ParamGroupOf 新组映射（触发/被动）
    //   L3 层字段清单：VisibleWhen 求值 + 5 无落点键剔除（projectile 11 键暴露 / 10 键渲染）
    //   L4 投送载体过滤：矩阵三维串联 + empower 单块槽前置条件
    //   L5 D1 额外键只读清单（meta 不认识的键）
    //   L6 机制说明文案非空（§2.7 五条）
    //   L7（收口 D-1）被动层剔除 PassiveEffectDynamic 未接线两行（防哑控件：读显假值/写报「不可写」）
    //   S1 面板源码锁：路由与入口（RebuildParamPanel 走 meta 渲染器；写侧只走 TryWrite）
    // 本类只读 Core 静态表与面板源码，不消费进程级静态账本 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public class ForgePanelLayerNavTests
    {
        // ---------------- L1 卡片流 ----------------

        [Fact]
        public void L1_ActiveFlow_HasTargetingTriggerDeliveryThenPayloads()
        {
            SkillDefV3 def = ActiveDef();
            List<SkillForgeCardNode> cards = SkillForgeWorkbench.BuildCardFlow(def);

            // 批 C P3a（单档化）：基础卡恒在最左（相对断言，不锁绝对下标之外的细节）
            Assert.Equal(SkillForgeCardKind.Common, cards[0].Kind);
            Assert.Equal(SkillForgeCardKind.Targeting, cards[1].Kind);
            Assert.Equal(SkillForgeCardKind.Trigger, cards[2].Kind);
            Assert.Equal(SkillForgeCardKind.Delivery, cards[3].Kind);
            Assert.Equal(SkillForgeCardKind.Payload, cards[4].Kind);
            Assert.DoesNotContain(cards, c => c.Kind == SkillForgeCardKind.Passive);
        }

        [Fact]
        public void L1_PassiveFlow_ShowsOnlyPassiveCard()
        {
            SkillDefV3 def = ActiveDef();
            def.Kind = SkillDefKind.Passive;
            def.PassiveTrigger = PassiveTrigger.HpBelow;
            def.PassiveEffects["damage_pct"] = "12";

            List<SkillForgeCardNode> cards = SkillForgeWorkbench.BuildCardFlow(def);

            // 批 C P3a（单档化）：被动技 = 基础卡 + 被动卡（基础卡「主动被动都加」⇒ 不再是 Single）
            Assert.Equal(2, cards.Count);
            Assert.Equal(SkillForgeCardKind.Common, cards[0].Kind);
            Assert.Equal(SkillForgeCardKind.Passive, cards[1].Kind);
            Assert.Equal("血量低于阈值", cards[1].Title);
            Assert.Contains("伤害 +%", cards[1].Summary);
        }

        [Fact]
        public void L1_PassiveCard_CarriesNoPayloadIndex()
        {
            SkillDefV3 def = ActiveDef();
            def.Kind = SkillDefKind.Passive;
            List<SkillForgeCardNode> cards = SkillForgeWorkbench.BuildCardFlow(def);
            Assert.Equal(-1, cards[0].PayloadIndex);
        }

        // ---------------- L2 ParamGroupOf ----------------

        [Fact]
        public void L2_ParamGroupOf_NewLayers()
        {
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.TriggerParams,
                SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Trigger));
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.PassiveLayer,
                SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Passive));
            // 旧映射不动（加法施工）
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.TargetingParams,
                SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Targeting));
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.PhaseHooks,
                SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Phase));
        }

        // ---------------- L3 层字段清单 ----------------

        [Fact]
        public void L3_TargetSelf_OnlyKindRow()
        {
            SkillDefV3 def = ActiveDef();
            def.Targeting = SkillTargeting.Self;
            List<ForgeFieldMeta> fields = ForgePanelLayerNav.FieldsOf(def, ForgeFieldMetaTable.LayerTarget);
            Assert.Single(fields);
            Assert.Equal("kind", fields[0].Field);
        }

        [Fact]
        public void L3_TargetLine_ShowsLengthWidthRange()
        {
            SkillDefV3 def = ActiveDef();
            def.Targeting = SkillTargeting.EnemyLine;
            var names = FieldsOf(def, ForgeFieldMetaTable.LayerTarget);
            Assert.Contains("kind", names);
            Assert.Contains("length", names);
            Assert.Contains("width", names);
            Assert.Contains("range", names);
            Assert.DoesNotContain("radius", names);
        }

        [Fact]
        public void L3_TriggerReactive_FirstRowIsHitTimingThenWindowCharges()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Instant;
            def.DeliveryParams["reactive_window"] = "1";

            var fields = ForgePanelLayerNav.FieldsOf(def, ForgeFieldMetaTable.LayerTrigger);
            var names = new List<string>();
            foreach (ForgeFieldMeta m in fields) names.Add(m.Field);

            Assert.Equal("kind", names[0]);
            Assert.Equal("hit_timing", names[1]);
            Assert.Contains("window", names);
            Assert.Contains("charges", names);
            // 引导/附加专属键不出现
            Assert.DoesNotContain("duration", names);
            Assert.DoesNotContain("window_time", names);
        }

        [Fact]
        public void L3_TriggerReactive_PassiveHidesWindowAndCharges()
        {
            SkillDefV3 def = ActiveDef();
            def.Kind = SkillDefKind.Passive;
            def.DeliveryParams["reactive_window"] = "1";

            var names = FieldsOf(def, ForgeFieldMetaTable.LayerTrigger);
            Assert.DoesNotContain("window", names);
            Assert.DoesNotContain("charges", names);
        }

        [Fact]
        public void L3_Projectile_ThirteenExposed_NineRendered_NoSlotDropped()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Projectile;

            // 暴露 = meta 14 − Deferred（批 B3 后该表已清空 ⇒ 14；D22/F10 charge_release +1）
            int exposed = 0;
            foreach (ForgeFieldMeta m in ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerDeliveryProjectile))
            {
                bool deferred = false;
                for (int i = 0; i < ForgePanelLayerNav.DeferredProjectileFields.Count; i++)
                {
                    if (string.Equals(ForgePanelLayerNav.DeferredProjectileFields[i], m.Field, StringComparison.Ordinal))
                        deferred = true;
                }
                if (!deferred) exposed++;
            }
            Assert.Equal(14, exposed);
            Assert.Empty(ForgePanelLayerNav.DeferredProjectileFields);

            // 渲染 = 14 − interval（非引导触发）− spawn_height（fall≠1）− guide_orbit（非引导触发）
            //        − orbit_facing（guide_orbit≠1）− charge_release（非引导触发）= 9（新字段也受引导门管，故仍 9）
            // 批 C P3c：`spread` 真身已从 meta 表整行撤走（不是 Hidden）⇒ 这里的 does-not-contain 由「行不存在」
            // 兑现；补上 interval（引导才现）作为「替代 spread 的第十三行」。
            var names = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryProjectile);
            Assert.DoesNotContain("spread", names);
            Assert.DoesNotContain("interval", names);
            Assert.DoesNotContain("guide_orbit", names);
            Assert.DoesNotContain("orbit_facing", names);
            Assert.DoesNotContain("charge_release", names);
            Assert.DoesNotContain("spawn_height", names);
            Assert.Equal(9, names.Count);

            def.DeliveryParams["fall"] = "1";
            names = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryProjectile);
            Assert.Contains("spawn_height", names);
            Assert.Equal(10, names.Count);
        }

        [Fact]
        public void L3_Projectile_ChannelCarrier_RendersGuideOrbitAndFacing()
        {
            // 批 B3 正向：引导×投射物 ⇒ guide_orbit 出现；guide_orbit=1 ⇒ orbit_facing 跟上
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["channel_hold"] = "1";
            def.DeliveryParams["duration"] = "6";

            var names = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryProjectile);
            Assert.Contains("guide_orbit", names);
            // 批 C P3c：引导×投射物 ⇒ 齐射间隔可配（万剑归宗 interval=0.5 的兑现点）
            Assert.Contains("interval", names);
            // D22/F10：蓄力齐放与 guide_orbit 同一道引导门 ⇒ 引导×投射物就渲染
            Assert.Contains("charge_release", names);
            Assert.DoesNotContain("orbit_facing", names);   // 两级条件：还没开环绕

            def.DeliveryParams["guide_orbit"] = "1";
            names = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryProjectile);
            Assert.Contains("guide_orbit", names);
            Assert.Contains("orbit_facing", names);
        }

        [Fact]
        public void L3_Projectile_InstantTrigger_HidesGuideOrbit()
        {
            // 负控（派单要求）：instant 触发的投射物不得渲染 guide_orbit（引导专属字段）
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Projectile;
            var names = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryProjectile);
            Assert.DoesNotContain("guide_orbit", names);
            Assert.DoesNotContain("charge_release", names);

            // 即使作者硬写了 guide_orbit=1（绕过 UI 的旧档/手改 JSON），instant 触发也不渲染该字段
            // （渲染判据只读 VisibleWhen；运行期判据另有一道 IsChannel 门，两处各自独立）
            def.DeliveryParams["guide_orbit"] = "1";
            names = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryProjectile);
            Assert.DoesNotContain("guide_orbit", names);
            // D22/F10 负控：硬写 charge_release=1 也不渲染（同一道引导门）
            def.DeliveryParams["charge_release"] = "1";
            names = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryProjectile);
            Assert.DoesNotContain("charge_release", names);
        }

        [Fact]
        public void L3_NoSlotKeys_AbsentEverywhere()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Projectile;
            var delivery = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryProjectile);
            var trigger = FieldsOf(def, ForgeFieldMetaTable.LayerTrigger);
            Assert.DoesNotContain("spread", delivery);
            // S5b：trigger_point 已接线但 VisibleWhen 是 kind = empower ⇒ 非 empower 定义仍不渲染
            Assert.DoesNotContain("trigger_point", trigger);
        }

        [Fact]
        public void L3_TriggerPoint_VisibleOnlyWhenEmpower_AndRoundTrips()
        {
            // S5b（2026-12-17）：工坊触发层选「赋能」后出现触发时机选项；写 on_swing_end → 读回 → 序列化留键
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 3,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.LaunchProjectile }
            };
            var names = FieldsOf(def, ForgeFieldMetaTable.LayerTrigger);
            Assert.Contains("trigger_point", names);

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerTrigger, "trigger_point", "on_swing_end"));
            string read;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerTrigger, "trigger_point", out read));
            Assert.Equal("on_swing_end", read);
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"trigger_point\":\"on_swing_end\"", json, StringComparison.Ordinal);

            // 写回 on_hit = 缺省：键从序列化消失（旧定义逐字节兼容）
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerTrigger, "trigger_point", "on_hit"));
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerTrigger, "trigger_point", out read));
            Assert.Equal("on_hit", read);
            Assert.DoesNotContain("trigger_point", SkillDefV3Json.Serialize(def), StringComparison.Ordinal);
        }

        [Fact]
        public void L3_EmpowerLaunchCarrier_OnlyLaunchMappedProjectileFields()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Empower;
            def.Payloads.Clear();
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time,
                WindowTime = 5f,
                WindowCount = 3,
                TerrainMult = 1f,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.LaunchProjectile }
            };

            Assert.True(ForgePanelLayerNav.IsEmpowerLaunchCarrier(def));
            var names = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryProjectile);
            Assert.Contains("speed", names);
            Assert.Contains("hit_radius", names);
            Assert.Contains("pierce", names);
            Assert.Contains("count", names);
            // launch 词表没有的键不显示（不造静默失效组合）
            Assert.DoesNotContain("splash_radius", names);
            Assert.DoesNotContain("shape_kind", names);
            Assert.DoesNotContain("fall", names);
        }

        // ---------------- L4 投送过滤 ----------------

        [Fact]
        public void L4_DeliveryOptions_ChannelHold_InstantAndProjectile()
        {
            // 模块组装化批 B2：引导回触发层后投送槽解放 —— 引导×投射物开闸（逐 tick 派发器已实装）；
            // 区域/连锁仍禁（引导里没有逐 tick 派发它们的语义）。
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.ChannelHold;
            List<ForgeTriggerDeliveryBlock> blocked;
            var allowed = ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);

            // 模块组装化批 B4：dash_move 进闭集 ⇒ 引导行多出「自身位移」（矩阵不新禁该组合）
            Assert.Equal(new[] { "instant", "projectile", "dash_move" }, allowed);
            Assert.Equal(2, blocked.Count);
        }

        [Fact]
        public void L4_DeliveryOptions_ReactiveBlocksChain_WithReason()
        {
            SkillDefV3 def = ActiveDef();
            def.DeliveryParams["reactive_window"] = "1";
            List<ForgeTriggerDeliveryBlock> blocked;
            var allowed = ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);

            Assert.Contains("instant", allowed);
            Assert.Contains("projectile", allowed);
            Assert.Contains("persistent_zone", allowed);
            Assert.DoesNotContain("chain_jump", allowed);

            bool hasReason = false;
            for (int i = 0; i < blocked.Count; i++)
            {
                if (string.Equals(blocked[i].Delivery, "chain_jump", StringComparison.Ordinal) && !string.IsNullOrEmpty(blocked[i].Reason))
                    hasReason = true;
            }
            Assert.True(hasReason);
        }

        [Fact]
        public void L4_DeliveryOptions_EmpowerProjectile_RequiresSingleDamageBlock()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Empower;
            def.Payloads.Clear();

            List<ForgeTriggerDeliveryBlock> blocked;
            var allowed = ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);
            Assert.DoesNotContain("projectile", allowed);
            // ⑥（尘拍板）：empower 不再给 instant（无 AttackPayload 写口 ⇒ 选 instant 必红 empower_no_payload）
            Assert.DoesNotContain("instant", allowed);
            Assert.Contains(blocked, b => b.Delivery == "instant" && !string.IsNullOrEmpty(b.Reason));

            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            allowed = ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);
            Assert.Contains("projectile", allowed);
            Assert.DoesNotContain("instant", allowed);
        }

        [Fact]
        public void L4_DeliveryOptions_UnknownTargetWire_IsBypassed()
        {
            SkillDefV3 def = ActiveDef();
            def.Targeting = SkillTargeting.WorldTerrain; // legacy 只读线：不拦也不抛
            List<ForgeTriggerDeliveryBlock> blocked;
            var allowed = ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);
            Assert.Contains("instant", allowed);
            Assert.Contains("projectile", allowed);
        }

        [Fact]
        public void L3_Zone_TriggerOnEnterVocabulary_DrivesTickIntervalVisibility()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.PersistentZone;
            def.DeliveryParams["trigger_on_enter"] = "0"; // v3 线值 0 = 持续领域（zone）

            var names = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryZone);
            Assert.Contains("tick_interval", names);
            Assert.Equal("zone", ForgePanelLayerNav.MetaVisibleValue("delivery.zone", "trigger_on_enter", "0"));

            def.DeliveryParams["trigger_on_enter"] = "1"; // trap：不按跳结算
            names = FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryZone);
            Assert.DoesNotContain("tick_interval", names);
            Assert.Equal("trap", ForgePanelLayerNav.MetaVisibleValue("delivery.zone", "trigger_on_enter", "1"));
        }

        [Fact]
        public void L3_MovePolicy_VocabularyProjection()
        {
            Assert.Equal("free", ForgePanelLayerNav.MetaVisibleValue("trigger", "move_policy", "0"));
            Assert.Equal("locked", ForgePanelLayerNav.MetaVisibleValue("trigger", "move_policy", "1"));
            Assert.Equal("nearest", ForgePanelLayerNav.MetaVisibleValue("target", "sort_by", "nearest"));
        }

        [Fact]
        public void L3_Zone_RadarRadiusDivergence_Detected()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.PersistentZone;
            def.DeliveryParams["radius"] = "10";
            def.TargetParams["radius"] = "4";
            Assert.True(ForgePanelLayerMap.ZoneRadiusKeysDiverge(def));

            def.TargetParams["radius"] = "10";
            Assert.False(ForgePanelLayerMap.ZoneRadiusKeysDiverge(def));
        }

        // ---------------- L5 D1 额外键 ----------------

        [Fact]
        public void L5_ExtraKeys_ListsOnlyUnmappedKeys()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.PersistentZone;
            def.TargetParams["radius"] = "6";
            def.TargetParams["inner_radius"] = "1";
            def.TargetParams["max_targets"] = "5";

            string targetExtra = ForgePanelLayerNav.ExtraKeysSummary(def, ForgeFieldMetaTable.LayerTarget);
            Assert.Contains("inner_radius", targetExtra);
            Assert.Contains("max_targets", targetExtra);
            Assert.DoesNotContain("、radius=", targetExtra);
            Assert.False(targetExtra.StartsWith("radius=", StringComparison.Ordinal), "target 层 radius 是 meta 键，不应进额外键清单");

            // 批 C P3b（toggle 单源）：toggle_origin 升为 delivery.zone 的 meta 行（开关技真开关行）⇒ 属**已归属键**，
            // 不得再落「额外键（表外）」摘要——那正是「同一键两个面」的双写隐患。
            def.DeliveryParams["toggle_origin"] = "1";
            string deliveryExtra = ForgePanelLayerNav.ExtraKeysSummary(def, ForgeFieldMetaTable.LayerDeliveryCommon);
            Assert.DoesNotContain("toggle_origin", deliveryExtra ?? "");
        }

        [Fact]
        public void L5_DeliveryCommon_DoesNotMistakeOwnedParamsForExtraKeys()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "20";
            def.DeliveryParams["duration"] = "8";
            def.DeliveryParams["radius"] = "5";
            Assert.Null(ForgePanelLayerNav.ExtraKeysSummary(def, ForgeFieldMetaTable.LayerDeliveryCommon));

            // 批 C P3b（toggle 单源）：toggle_origin 已是 delivery.zone meta 行 ⇒ 属已归属键，不进额外键摘要。
            def.DeliveryParams["toggle_origin"] = "1";
            string extra = ForgePanelLayerNav.ExtraKeysSummary(def, ForgeFieldMetaTable.LayerDeliveryCommon);
            Assert.DoesNotContain("toggle_origin", extra ?? "");
            Assert.DoesNotContain("speed", extra ?? "");
            Assert.DoesNotContain("duration", extra ?? "");
        }

        [Fact]
        public void L5_ProjectileCompositeShape_PairedWriteControl()
        {
            // 片 5b-2 D-2：5b-1 的只读展示升级为成对写控件（类别 + 造型两行，写侧单源 TryWriteCompositeProjectileShape）
            string src = Src("src/SkillForgePanel.cs");
            Assert.Contains("binding.Slot == ForgeV3Slot.CompositeProjectileShape", src);
            Assert.Contains("BuildProjectileShapeRow(row, def, layer, meta);", src);
            Assert.Contains("ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, \"shape_kind\", wire)", src);
            Assert.Contains("ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, \"shape\", wire)", src);
            Assert.DoesNotContain("造型成对编辑见专家档旧编辑器", src);
        }

        [Fact]
        public void L5_ExtraKeys_NullWhenNothingExtra()
        {
            SkillDefV3 def = new SkillDefV3();
            Assert.Null(ForgePanelLayerNav.ExtraKeysSummary(def, ForgeFieldMetaTable.LayerTarget));
        }

        // ---------------- L6 机制文案 ----------------

        [Fact]
        public void L6_MechanismHints_NonEmptyAndCoverFiveCarriers()
        {
            string delivery = ForgePanelLayerNav.DeliveryMechanismHint();
            Assert.Contains("无载体", delivery);
            Assert.Contains("投射物", delivery);
            Assert.Contains("持续区域", delivery);
            Assert.Contains("连锁跳转", delivery);
            Assert.Contains("自身位移", delivery);
            Assert.False(string.IsNullOrEmpty(ForgePanelLayerNav.TriggerMechanismHint()));
            Assert.False(string.IsNullOrEmpty(ForgePanelLayerNav.TargetMechanismHint()));
        }

        // ---------------- S1 面板源码锁 ----------------

        [Fact]
        public void S1_Panel_RoutesTriggerAndPassiveToMetaRenderer()
        {
            string src = Src("src/SkillForgePanel.cs");
            Assert.Contains("BuildMetaLayerEditor(s_paramScroll.content, def, ForgeFieldMetaTable.LayerTrigger)", src);
            Assert.Contains("BuildMetaLayerEditor(s_paramScroll.content, def, ForgeFieldMetaTable.LayerPassive)", src);
        }

        [Fact]
        public void S1_Panel_MetaWritesGoThroughLayerMapOnly()
        {
            string src = Src("src/SkillForgePanel.cs");
            Assert.Contains("ForgePanelLayerMap.TryWrite(def, layer, meta.Field, v)", src);
            Assert.Contains("ForgePanelLayerMap.TryRead(def, layer, meta.Field, out current)", src);
            // 禁面板直接摸 schema（meta 渲染器区段里不得出现 def.Targeting = 之类的直写）
            int rendererAt = src.IndexOf("private static void BuildMetaLayerEditor", StringComparison.Ordinal);
            Assert.True(rendererAt > 0);
            int nextSection = src.IndexOf("// 显示文案 / 着色", rendererAt, StringComparison.Ordinal);
            Assert.True(nextSection > rendererAt);
            string renderer = src.Substring(rendererAt, nextSection - rendererAt);
            Assert.DoesNotContain("def.Targeting = SkillTargeting.", renderer); // 赋值形（`==` 比较不算）
            Assert.DoesNotContain("def.Delivery = SkillDelivery.", renderer);
            Assert.DoesNotContain("def.TargetParams[", renderer);
            Assert.DoesNotContain("def.DeliveryParams[", renderer);
        }

        [Fact]
        public void S1_Panel_KindSplit_Retired_TypeOnlyInCommonCard()
        {
            // 批 C P3a（单档化，翻面）：顶部主动/被动页签退役 ⇒ type 只剩「基础卡的 common.type 下拉」一个入口。
            // 反向锁：页签创建点 / 切换回调都不得复活（单入口 = type 只有一张卡能改）。
            string src = Src("src/SkillForgePanel.cs");
            Assert.DoesNotContain("TypeSplitBtn", src);
            Assert.DoesNotContain("OnKindSplitClicked", src);
            // 唯一写入口仍在（基础卡 meta 行：common.type 下拉 → ForgePanelLayerMap.TryWrite）
            // D-40（翻面）：写回调改取「被清条件键清单」⇒ 调用字面量多了 out 参数（仍是同一个 TryWrite 单入口）。
            Assert.Contains("ForgePanelLayerMap.TryWrite(def, layer, meta.Field, wire, out sweptConditionKeys)", src);
        }

        [Fact]
        public void S2_ExpertRawWithdrawn_SingleMetaRendererOnly()
        {
            // 批 C P3c（翻面：原 S2_R4Routing「专家走旧字典编辑器」正向锁 → 撤专家 raw 后变反向锁）：
            // 瞄准/投送只剩 meta 渲染器一条路径，旧字典编辑器与档位路由开关必须彻底消失
            //（「专家档旧面」这套双渲染器是单档化要清的最后一块：撤了三档却留一条 Expert 路由 = 假单档）。
            string src = Src("src/SkillForgePanel.cs");
            Assert.DoesNotContain("UsesLegacyLayerEditor", src);
            Assert.DoesNotContain("private static void BuildStageParamEditor(", src);
            Assert.DoesNotContain("private static void BuildDictParamRow(", src);
            Assert.DoesNotContain("private static void BuildLifetimeHybridRow(", src);
            Assert.DoesNotContain("private static void BuildPayloadEditor(", src);
            Assert.DoesNotContain("private static void BuildPayloadParamRow(", src);
            Assert.DoesNotContain("private static void BuildPayloadScaleRow(", src);
            // 保留的那一条：meta 渲染器（读写仍走 ForgePanelLayerMap.TryRead/TryWrite 单源）
            Assert.Contains("BuildMetaLayerEditor(s_paramScroll.content, def, metaLayer);", src);
        }

        [Fact]
        public void S3_DeliveryExtras_MechanismHintBlockedReasonsAndSublayer()
        {
            string src = Src("src/SkillForgePanel.cs");
            Assert.Contains("private static void BuildMetaDeliveryExtras(", src);
            Assert.Contains("ForgePanelLayerNav.DeliveryMechanismHint()", src);
            Assert.Contains("MetaDeliveryBlocked", src);
            Assert.Contains("ForgePanelLayerMap.ZoneRadiusKeysDiverge(def)", src);
            Assert.Contains("ForgePanelLayerNav.DeliverySublayerOf(def)", src);
        }

        // ---------------- L7（片 5b-2 M4：被动属性动态行已接线，D-1 剔除摘除） ----------------

        [Fact]
        public void L7_PassiveLayer_IncludesWiredEffectRowsAndConditionRows()
        {
            SkillDefV3 def = ActiveDef();
            def.Kind = SkillDefKind.Passive;
            def.PassiveTrigger = PassiveTrigger.HpBelow;
            def.PassiveEffects["damage_pct"] = "12";

            List<string> names = FieldsOf(def, ForgeFieldMetaTable.LayerPassive);

            // 5b-2：两行动态行已接线（面板由 BuildPassiveEffectRows 按属性多行渲染，不再剔除）
            Assert.Equal(new[] { "trigger", "hp_pct", "effects.stat", "effects.value" }, names);
        }

        [Fact]
        public void L7_PassiveLayer_NonHpBelow_KeepsConditionAndEffectRows()
        {
            SkillDefV3 def = ActiveDef();
            def.Kind = SkillDefKind.Passive;
            def.PassiveTrigger = PassiveTrigger.OutOfCombat;

            List<string> names = FieldsOf(def, ForgeFieldMetaTable.LayerPassive);
            Assert.Equal(new[] { "trigger", "effects.stat", "effects.value" }, names);
        }

        [Fact]
        public void L7_PassiveEffectRows_MetaSlotFacts_AndDynamicRowEntryPoints()
        {
            // meta 真源五行（passive-condition-tiering：新增 include_self 光环也给自己开关）
            List<string> metaFields = new List<string>();
            foreach (ForgeFieldMeta m in ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerPassive)) metaFields.Add(m.Field);
            Assert.Equal(new[] { "trigger", "hp_pct", "include_self", "effects.stat", "effects.value" }, metaFields);

            // 绑定槽事实不变：两条动态行仍指向 PassiveEffectDynamic（真读写入口 = TryRead/TryWritePassiveEffect，
            // 面板被动层用 BuildPassiveEffectRows 多行渲染，不经单值行）
            string[] rows = { "effects.stat", "effects.value" };
            for (int i = 0; i < rows.Length; i++)
            {
                ForgeLayerBinding b = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerPassive, rows[i]);
                Assert.NotNull(b);
                Assert.Equal(ForgeV3Slot.PassiveEffectDynamic, b.Slot);
            }

            // 动态行真入口可用（行键=属性，成对写；空值删行）
            SkillDefV3 def = ActiveDef();
            def.Kind = SkillDefKind.Passive;
            Assert.True(ForgePanelLayerMap.TryWritePassiveEffect(def, "damage_pct", "12"));
            string value;
            Assert.True(ForgePanelLayerMap.TryReadPassiveEffect(def, "damage_pct", out value));
            Assert.Equal("12", value);
            Assert.True(ForgePanelLayerMap.TryWritePassiveEffect(def, "damage_pct", ""));
            Assert.False(ForgePanelLayerMap.TryReadPassiveEffect(def, "damage_pct", out value));

            // 条件行仍走已接线槽
            Assert.False(ForgePanelLayerNav.IsNoSlotField(ForgeFieldMetaTable.LayerPassive, "trigger"));
            Assert.False(ForgePanelLayerNav.IsNoSlotField(ForgeFieldMetaTable.LayerPassive, "hp_pct"));
        }

        [Fact]
        public void L7_Panel_PassiveRowsUseDynamicRenderer_AndHintMatches()
        {
            string src = Src("src/SkillForgePanel.cs");
            Assert.Contains("BuildPassiveEffectRows(content, def);", src);
            Assert.Contains("ForgePanelLayerMap.TryWritePassiveEffect(", src);
            Assert.Contains("ForgePanelLayerMap.TryReadPassiveEffect(", src);

            string body = MethodBody(src, "private static void BuildPassiveEffectRows(");
            Assert.Contains("ForgeFieldMetaTable.LayerPassive", body);
            Assert.Contains("EnumValues", body); // 35 属性下拉来自 meta 枚举（派生自 ForgeStatVocabulary）

            // 文案不得再自称属性在专家档编辑（哑行剔除时代的旧话术）
            Assert.DoesNotContain("属性加成（可多行）在专家档的参数列表里编辑", src);
            Assert.Contains("PassiveHint", src);
        }

        // ---------------- 助手 ----------------

        private static List<string> FieldsOf(SkillDefV3 def, string layer)
        {
            var names = new List<string>();
            foreach (ForgeFieldMeta m in ForgePanelLayerNav.FieldsOf(def, layer)) names.Add(m.Field);
            return names;
        }

        private static SkillDefV3 ActiveDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "w5b1_nav_probe",
                WuhunId = "W01",
                Name = "层导航探针",
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal),
                TargetParams = new Dictionary<string, string>(StringComparer.Ordinal)
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }

        private static string MethodBody(string text, string signature)
        {
            int at = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到方法：" + signature);
            int depth = 0;
            for (int i = at; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}')
                {
                    depth--;
                    if (depth == 0) return text.Substring(at, i - at + 1);
                }
            }
            return text.Substring(at);
        }

        private static string Src(string rel, [CallerFilePath] string thisFile = null)
        {
            // OutDir 隔离后 AppContext.BaseDirectory 在仓外 ⇒ 以本测试文件路径找仓库根（同既有源码锁范式）
            DirectoryInfo dir = new FileInfo(thisFile).Directory;
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DouluoDalu.csproj")))
                dir = dir.Parent;
            Assert.True(dir != null, "找不到仓库根（DouluoDalu.csproj）");
            return File.ReadAllText(Path.Combine(dir.FullName, rel.Replace('/', Path.DirectorySeparatorChar)));
        }
    }
}
