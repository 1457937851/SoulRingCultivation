using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 批 C P5（2026-12-11 面板单档化收官片）：**下拉统一 7 组 + 同 wire 单控件计数锁**。
    //
    // 规格：spec-panel-single-tier §7（下拉统一 7 组）+ §10 P5 + 百科全书 §4（下拉一致性审计）/§4.4（统一建议）。
    //
    // 这一片要钉死的事，用一句话说：**同一个语义在全面板只能有一个可编辑控件，且它的选项集只有一个来源**。
    // 此前（P3c 之前）同一语义有 2~3 个入口、且选项集互不相同（targeting 9 vs 7、delivery 11 vs 5），
    // 撤三档 + 撤顶层把入口收到卡片之后，剩下要防的是「以后又长出一个」：
    //   ① meta 表自己内联一份 wire 列表（与矩阵漂移）⇒ A1/B1/C1 逐字+顺序相等锁；
    //   ② 面板另写一条下拉分支（9 值 / 11 值）⇒ A3/B3/D3 源码锁；
    //   ③ 某个字段被两张卡同时认领（两个编辑面）⇒ D1 HomesOf 多认领锁；
    //   ④ 假下拉复辟（drain_resource 三值恒写不进）⇒ E1/E2；
    //   ⑤ 两处伤害倍率互指句被删 ⇒ F1/F2。
    //
    // 本类只读源码文本 + Core 静态表（无进程级静态账本）⇒ 不挂 [Collection]。
    // ============================================================================================
    public sealed class ForgePanelDropdownSingleEntryTests
    {
        // ============================================================================================
        // A. 目标类型（targeting）：7 值单源 + legacy 只读
        // ============================================================================================

        [Fact]
        public void A1_TargetingKind_SevenValues_SingleSource()
        {
            // wire 集合三处必须逐字同序：目标矩阵 / Nav 单源 / meta 表下拉
            IReadOnlyList<string> matrix = ForgeTargetDeliveryMatrix.Targets;
            IReadOnlyList<string> single = ForgePanelLayerNav.AllowedTargetingKinds;
            List<string> metaWires = EnumWires(ForgeFieldMetaTable.LayerTarget, "kind");

            Assert.Equal(7, single.Count);
            Assert.Equal(new List<string>(matrix), new List<string>(single));
            Assert.Equal(new List<string>(single), metaWires);

            // legacy 值一律不在可编辑集合内（R3 预裁）
            Assert.DoesNotContain("world_terrain", new List<string>(single));
            Assert.DoesNotContain("none", new List<string>(single));

            // 中文标签逐字（L7 主锁在 ForgeFieldMetaTableTests；此处防「派生时标签被换掉」）
            Assert.Equal(
                "self|自身|enemy_front_single|单体|enemy_cone|扇形|enemy_circle_self|圆形·自己"
                + "|enemy_circle_point|圆形·指定地点|allies_radius|圆形·指定目标|enemy_line|直线",
                JoinWireLabel(ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerTarget)[0].EnumValues));
        }

        [Fact]
        public void A2_LegacyTargeting_IsReadOnlyRow_NotDropdown()
        {
            // 判定单源：7 值外的非空 wire 都算 legacy 只读（world_terrain 独特技通道 / none 空目标旧口径）
            Assert.True(ForgePanelLayerNav.IsLegacyTargetingKind("world_terrain"));
            Assert.True(ForgePanelLayerNav.IsLegacyTargetingKind("none"));
            Assert.False(ForgePanelLayerNav.IsLegacyTargetingKind("self"));
            Assert.False(ForgePanelLayerNav.IsLegacyTargetingKind("enemy_line"));
            Assert.False(ForgePanelLayerNav.IsLegacyTargetingKind(""));
            Assert.False(ForgePanelLayerNav.IsLegacyTargetingKind(null));

            // 只读行文案：中文取 SkillForgeFieldLabels.Targeting 单源 + 「旧口径保留，只读」
            Assert.Equal("地形范围（旧口径保留，只读）", ForgePanelLayerNav.LegacyTargetLabel("world_terrain"));
            Assert.Equal("无瞄准（旧口径保留，只读）", ForgePanelLayerNav.LegacyTargetLabel("none"));

            // 面板：legacy 分支必须在建控件之前 return（否则同一行既有只读钮又有下拉）
            string panel = ReadPanel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void BuildMetaFieldRow(");
            int legacyBranch = body.IndexOf("if (legacyTargeting)", StringComparison.Ordinal);
            int selectCase = body.IndexOf("case ForgeControlKind.Select:", StringComparison.Ordinal);
            Assert.True(legacyBranch >= 0, "面板缺少 legacy 目标只读分支");
            Assert.True(selectCase > legacyBranch, "legacy 分支必须在 Select 分支之前");
            Assert.Equal(1, CountOf(body, "BuildTargetingLegacyRow(row, current);"));
        }

        [Fact]
        public void A3_Panel_TargetKindDropdown_ReadsSingleSource_NoLegacyNameList()
        {
            string panel = ReadPanel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void OpenMetaEnumDropdown(");
            Assert.Contains("ForgePanelLayerNav.AllowedTargetingKinds", body);
            // 面板任何位置都不许再拿 9 值词表当可选项（那是撤掉的顶层 dropdown 的老账）
            Assert.DoesNotContain("SkillV2Enums.TargetingNames", panel);
        }

        // ============================================================================================
        // B. 投送方式（delivery）：5 值单源（含 dash_move）
        // ============================================================================================

        [Fact]
        public void B1_DeliveryKind_FiveValuesWithDashMove_SingleSource()
        {
            IReadOnlyList<string> matrix = ForgeTargetDeliveryMatrix.Deliveries;
            IReadOnlyList<string> triggerMatrix = ForgeTriggerDeliveryMatrix.Deliveries;
            IReadOnlyList<string> single = ForgePanelLayerNav.AllowedDeliveryKindSet;
            List<string> metaWires = EnumWires(ForgeFieldMetaTable.LayerDeliveryCommon, "kind");

            Assert.Equal(5, single.Count);
            Assert.Equal(new List<string>(matrix), new List<string>(single));
            Assert.Equal(new List<string>(triggerMatrix), new List<string>(single));
            Assert.Equal(new List<string>(single), metaWires);

            // 批 B4 前置（写死在规格里）：dash_move 必须在；7 个无五层语义的值必须不在
            Assert.Contains("dash_move", new List<string>(single));
            foreach (string legacy in new[]
                     {
                         "multi_hit", "swing_launch", "toggle", "channel_hold", "empower", "reactive_window", "none"
                     })
            {
                Assert.DoesNotContain(legacy, new List<string>(single));
                Assert.DoesNotContain(legacy, metaWires);
            }
        }

        [Fact]
        public void B2_FilteredDeliveryOptions_NeverEscapeSingleSource()
        {
            // 过滤版（按当前触发/目标摘禁格）永远是 5 值集合的子集，且禁因必有话
            var cases = new List<SkillDefV3>();
            SkillDefV3 instant = ActiveDef();
            cases.Add(instant);
            SkillDefV3 channel = ActiveDef();
            channel.Delivery = SkillDelivery.ChannelHold;
            cases.Add(channel);
            SkillDefV3 empower = ActiveDef();
            empower.Delivery = SkillDelivery.Empower;
            cases.Add(empower);
            SkillDefV3 reactive = ActiveDef();
            reactive.DeliveryParams["reactive_window"] = "1";
            cases.Add(reactive);

            IReadOnlyList<string> single = ForgePanelLayerNav.AllowedDeliveryKindSet;
            foreach (SkillDefV3 def in cases)
            {
                List<ForgeTriggerDeliveryBlock> blocked;
                List<string> allowed = ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);
                Assert.True(allowed.Count <= single.Count, "可用项多于单源集合");
                foreach (string wire in allowed) Assert.Contains(wire, new List<string>(single));
                foreach (ForgeTriggerDeliveryBlock b in blocked)
                {
                    Assert.False(string.IsNullOrWhiteSpace(b.Reason), "禁格必须给中文禁因");
                    Assert.Contains(b.Delivery, new List<string>(single));
                }
            }
        }

        [Fact]
        public void B3_Panel_DeliveryDropdown_UsesFilteredSingleSource()
        {
            string panel = ReadPanel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void OpenMetaEnumDropdown(");
            Assert.Equal(1, CountOf(body, "ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);"));
            // 面板不许再出现 11 值词表（顶层 dropdown 已随撤顶层消失）
            Assert.DoesNotContain("SkillV2Enums.DeliveryNames", panel);
        }

        // ============================================================================================
        // C. 触发：主动 trigger.kind（4 值）/ 被动 passive.trigger（11 值）各一入口
        // ============================================================================================

        [Fact]
        public void C1_ActiveTriggerKind_FourValues_SingleSource()
        {
            IReadOnlyList<string> matrix = ForgeTriggerDeliveryMatrix.Triggers;
            IReadOnlyList<string> single = ForgePanelLayerNav.AllowedTriggerKinds;
            List<string> metaWires = EnumWires(ForgeFieldMetaTable.LayerTrigger, "kind");

            Assert.Equal(4, single.Count);
            Assert.Equal(new List<string>(matrix), new List<string>(single));
            Assert.Equal(new List<string>(single), metaWires);
            Assert.DoesNotContain("swing_launch", metaWires);
        }

        [Fact]
        public void C2_PassiveTrigger_ElevenValues_SingleSource_AndOtherCard()
        {
            // 被动触发 11 值：wire 单源 = SkillV2Enums.PassiveTriggerNames；
            // 主动触发不读这张表（trigger.kind 是 4 值派生），所以「同一 wire 两个下拉」在数据面也不成立。
            List<string> passiveWires = EnumWires(ForgeFieldMetaTable.LayerPassive, "trigger");
            Assert.Equal(11, passiveWires.Count);
            Assert.Equal(new List<string>(SkillV2Enums.PassiveTriggerNames), passiveWires);
            Assert.NotEqual(new List<string>(ForgePanelLayerNav.AllowedTriggerKinds), passiveWires);

            // 两张卡各一个入口：trigger 层只由触发卡渲、passive 层只由被动卡渲
            Assert.Equal(SkillForgeFieldHome.CardTrigger, SkillForgeFieldHomes.HomeOf("trigger"));
            string panel = ReadPanel();
            Assert.Equal(1, CountOf(panel, "BuildMetaLayerEditor(s_paramScroll.content, def, ForgeFieldMetaTable.LayerTrigger);"));
            Assert.Equal(1, CountOf(panel, "BuildMetaLayerEditor(s_paramScroll.content, def, ForgeFieldMetaTable.LayerPassive);"));
        }

        // ============================================================================================
        // D. 同 wire 单控件（百科全书 §4.4 建议 6 的计数锁）
        // ============================================================================================

        [Fact]
        public void D1_NoFieldOwnedByTwoCards_SevenGroupsHaveOneHome()
        {
            // ① 七组语义键（+ 撤三档时归位的那几个）逐条：恰好一个家，且家 = 预期卡
            var expected = new[]
            {
                Pairing("targeting", SkillForgeFieldHome.CardTargeting),
                Pairing("target_params", SkillForgeFieldHome.CardTargeting),
                Pairing("delivery", SkillForgeFieldHome.CardDelivery),
                Pairing("delivery_params", SkillForgeFieldHome.CardDelivery),
                Pairing("toggle", SkillForgeFieldHome.CardDelivery),
                Pairing("trigger", SkillForgeFieldHome.CardTrigger),
                Pairing("spirit_drain_per_sec", SkillForgeFieldHome.CardTrigger),
                Pairing("channel", SkillForgeFieldHome.CardTrigger),
                Pairing("empower", SkillForgeFieldHome.CardTrigger),
                Pairing("payloads", SkillForgeFieldHome.CardPayload),
                Pairing("finisher_window", SkillForgeFieldHome.CardPayload),
                Pairing("control_dr", SkillForgeFieldHome.CardPayload),
                Pairing("passive_effects", SkillForgeFieldHome.CardPassive),
                Pairing("passive_condition", SkillForgeFieldHome.CardPassive),
                Pairing("chance", SkillForgeFieldHome.CardPassive),
                Pairing("icd", SkillForgeFieldHome.CardPassive),
                Pairing("mode", SkillForgeFieldHome.CardPassive),
                Pairing("special_handler", SkillForgeFieldHome.CardHandler),
                Pairing("type", SkillForgeFieldHome.CommonCard),
                Pairing("dmg_scale", SkillForgeFieldHome.CommonCard)
            };
            foreach (KeyValuePair<string, SkillForgeFieldHome> kv in expected)
            {
                Assert.Equal(kv.Value, SkillForgeFieldHomes.HomeOf(kv.Key));
                List<SkillForgeFieldHome> homes = SkillForgeFieldHomes.HomesOf(kv.Key);
                Assert.True(homes.Count >= 1, "字段无家：" + kv.Key);
                int cardHomes = 0;
                foreach (SkillForgeFieldHome h in homes)
                {
                    if (SkillForgeFieldHomes.IsCardHome(h)) cardHomes++;
                }
                int expectCardHomes = SkillForgeFieldHomes.IsCardHome(kv.Value) ? 1 : 0;
                Assert.True(cardHomes == expectCardHomes, "卡片任务数不对（同一 wire 两个编辑面或归属漏写）：" + kv.Key);
            }

            // ② 全键扫描：75 个顶层键里**没有**任何键被两张卡同时认领
            foreach (string field in SkillDefFieldMetaTable.TopLevelFieldNames)
            {
                List<SkillForgeFieldHome> homes = SkillForgeFieldHomes.HomesOf(field);
                int cardHomes = 0;
                foreach (SkillForgeFieldHome h in homes)
                {
                    if (SkillForgeFieldHomes.IsCardHome(h)) cardHomes++;
                }
                Assert.True(cardHomes <= 1, "顶层键被两张卡同时认领：" + field);
            }
        }

        [Fact]
        public void D2_OneMetaRowFactory_AndRootSectionDedupGuard()
        {
            string panel = ReadPanel();
            // 全面板只有一个 meta 行工厂（第二处建 "MetaRow_" 就是第二个控件入口）
            Assert.Equal(1, CountOf(panel, "\"MetaRow_\""));
            // 根层区段与 common 12 键的重叠三键靠这句跳过 meta 循环（A1 去重）
            Assert.Equal(1, CountOf(panel, "if (SkillForgeFieldLayering.IsHandledByRootSection(fields[i].Field)) continue;"));
            // 每层只由一张卡渲染：基础/触发/被动各恰一次，瞄准与投送走同一个二选一（恰一次）
            Assert.Equal(1, CountOf(panel, "BuildMetaLayerEditor(content, def, ForgeFieldMetaTable.LayerCommon);"));
            Assert.Equal(1, CountOf(panel, "BuildMetaLayerEditor(s_paramScroll.content, def, metaLayer);"));
            Assert.Equal(1, CountOf(panel, "? ForgeFieldMetaTable.LayerTarget"));
            Assert.Equal(1, CountOf(panel, ": ForgeFieldMetaTable.LayerDeliveryCommon;"));
        }

        [Fact]
        public void D3_OneDropdownFunnel_ThreeOptionSourcesOnly()
        {
            string panel = ReadPanel();
            // 两条下拉漏斗各恰一处：顶层字段 Select（OpenSelectDropdown）/ meta 行 Select（OpenMetaEnumDropdown）。
            // 多出一个漏斗 = 第三个下拉体系（就是 P3c 之前顶层平铺与卡片各渲一遍的成因）。
            Assert.Equal(1, CountOf(panel, "private static void OpenSelectDropdown("));
            Assert.Equal(1, CountOf(panel, "delegate { OpenSelectDropdown(row); }"));
            Assert.Equal(1, CountOf(panel, "private static void OpenMetaEnumDropdown("));
            Assert.Equal(1, CountOf(panel, "delegate { OpenMetaEnumDropdown(row, layer, meta, payloadIndex); }"));

            string body = SourceLockKit.ExtractMethodBody(panel, "private static void OpenMetaEnumDropdown(");
            // 选项来源只允许五种：投送过滤集 / 目标 7 值 / timing 按块种过滤（⑤）/ stat2 去主属性同槽位（①补，两者皆 meta 枚举子集）/ meta 表枚举
            Assert.Contains("ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);", body);
            Assert.Contains("ForgePanelLayerNav.AllowedTargetingKinds", body);
            Assert.Contains("ForgePanelLayerNav.AllowedTimingWires(def, payloadIndex);", body);
            Assert.Contains("ForgePanelLayerNav.AllowedApplyBuffStat2Wires(def, payloadIndex);", body);
            Assert.Contains("meta.EnumValues[i].Wire", body);
            // R-s2 s2a：写回调里 SkillV2Enums.ToWire(def.Delivery/Targeting) 是取写后形态线值喂 RebuildParamDictFor
            //（合法接线），选项来源仍只允许三种；SkillV2Enums 只许出现在这两处 RebuildParamDictFor 实参里。
            Assert.Equal(2, CountOf(body, "SkillV2Enums."));
        }

        [Fact]
        public void D4_NoSecondEditors_ChanceIcdAndPassiveEffectsSingleEntry()
        {
            string panel = ReadPanel();
            // chance / icd：只有被动卡容器行（第二入口 passive_link 编辑器已在 P3b 删除）
            Assert.Equal(1, CountOf(panel, "BuildControlRow(content, \"PassiveChanceRow\","));
            Assert.Equal(1, CountOf(panel, "BuildControlRow(content, \"PassiveIcdRow\","));
            Assert.DoesNotContain("BuildPassiveLinkEditor", panel);
            // passive_effects：只有动态行 + 动态行段头提示，旧文本编辑器整簇不在
            Assert.DoesNotContain("BuildPassiveDictRow", panel);
            Assert.Equal(1, CountOf(panel, "BuildFieldWarningRow(content, \"passive_effects\");"));
            // 顶层平铺（第二入口的来源）不存在
            Assert.DoesNotContain("CollectTopLevel(", panel);
        }

        // ============================================================================================
        // E. drain_resource 假下拉删（百科全书 §4.4 建议 4）
        // ============================================================================================

        [Fact]
        public void E1_DrainResource_IsHidden_NoDropdown_ButBindingKept()
        {
            ForgeFieldMeta meta = FindMeta(ForgeFieldMetaTable.LayerTrigger, "drain_resource");
            Assert.NotNull(meta);
            Assert.Equal(ForgeControlKind.Hidden, meta.Control);
            Assert.Empty(meta.EnumValues);          // 三个假值（spirit/hp/stamina）不许再出现在可选项里
            Assert.False(string.IsNullOrEmpty(meta.Notes)); // L4：Hidden 必须写自动规则
            Assert.Equal("spirit", meta.Default);    // 默认值仍是魂力（写侧派生，不改语义）

            // 绑定保留：v3 只有根 spirit_drain_per_sec ⇒ 派生槽仍在
            // （D22/F10 charge_release 加绑定后总数 130 → 131；zone-follow follow_caster +1 ⇒ 132；include_self +1 ⇒ 133）
            ForgeLayerBinding binding = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerTrigger, "drain_resource");
            Assert.NotNull(binding);
            Assert.Equal(ForgeV3Slot.DerivedDrainResource, binding.Slot);

            // 引导扣量仍在（真旋钮 = drain_per_sec）
            ForgeFieldMeta perSec = FindMeta(ForgeFieldMetaTable.LayerTrigger, "drain_per_sec");
            Assert.NotNull(perSec);
            Assert.Equal(ForgeControlKind.Slider, perSec.Control);
            Assert.Equal(133, ForgePanelLayerMap.Bindings.Count);
        }

        [Fact]
        public void E2_Panel_NoFakeDrainButton_NoDrainResourceLiteral()
        {
            string panel = ReadPanel();
            Assert.DoesNotContain("魂力（运行期仅支持魂力）", panel);
            Assert.DoesNotContain("\"drain_resource\"", panel);
        }

        // ============================================================================================
        // F. dmg_scale ↔ effect.damage.scale 互指（百科全书 §4.4 建议 5）
        // ============================================================================================

        [Fact]
        public void F1_CrossRefTexts_AreMutual()
        {
            string root = SkillForgeFieldCrossRef.RootDmgScale;
            string blockDefault = SkillForgeFieldCrossRef.BlockDmgScale(false);
            string blockLegacy = SkillForgeFieldCrossRef.BlockDmgScale(true);

            Assert.True(SkillForgeFieldCrossRef.IsMutual(root, blockDefault));
            Assert.True(SkillForgeFieldCrossRef.IsMutual(root, blockLegacy));
            // 根层句必须点明「改一处不会同步另一处」这层意思（防被精简成一句无信息量的「见效果块」）
            Assert.Contains("不会同步", root);
            // legacy 句必须点明「相乘 / 不是同一个旋钮」
            Assert.Contains("相乘", blockLegacy);
            Assert.Contains("不是同一个旋钮", blockLegacy);
            Assert.NotEqual(blockDefault, blockLegacy);
            Assert.False(SkillForgeFieldCrossRef.IsMutual(root, null));
            Assert.False(SkillForgeFieldCrossRef.IsMutual(null, blockDefault));
        }

        [Fact]
        public void F2_Panel_MountsBothCrossRefs_FromCoreSingleSource()
        {
            string panel = ReadPanel();
            Assert.Equal(1, CountOf(panel, "SkillForgeFieldCrossRef.RootDmgScale"));
            Assert.Equal(1, CountOf(panel, "SkillForgeFieldCrossRef.BlockDmgScale(legacyRoot)"));
            // 面板不再内联这两句（单源在 Core；面板写字面量就是第二份真源）
            Assert.DoesNotContain("两者不是同一个旋钮", panel);
            Assert.DoesNotContain("改一处不会同步另一处", panel);
        }

        // ============================================================================================
        // G. 其余三组单入口（type / special_handler / passive_effects）
        // ============================================================================================

        [Fact]
        public void G1_Type_HasOneEntry_BasicCardOnly_NoTab()
        {
            // 裁决⑦：顶部「主动/被动」页签撤，type 归基础卡单入口（P3a）；顶层 type 行随撤顶层消失（P3c）
            Assert.Equal(SkillForgeFieldHome.CommonCard, SkillForgeFieldHomes.HomeOf("type"));
            string panel = ReadPanel();
            Assert.DoesNotContain("TypeSplitBtn", panel);
            Assert.DoesNotContain("s_typeSplit", panel);
            // meta 表里 type 只在 common 层有一行（卡片拿它做集合开关：改 type ⇒ 卡集合变）
            Assert.NotNull(FindMeta(ForgeFieldMetaTable.LayerCommon, "type"));
            // 同名不同义：effect.damage/dot/cleanse 的 `type` 是**伤害类型**（PayloadParam 落点），不是根 type。
            // 真正的「同一 wire 第二个下拉」判据 = 落点槽把得住的根 type（RootKind）全表只能有一条。
            int rootKindSites = 0;
            foreach (string layer in ForgeFieldMetaTable.LayerNames)
            {
                ForgeFieldMeta meta = FindMeta(layer, "type");
                if (meta == null) continue;
                ForgeLayerBinding binding = ForgePanelLayerMap.Find(layer, "type");
                Assert.NotNull(binding);
                if (binding.Slot == ForgeV3Slot.RootKind) rootKindSites++;
            }
            Assert.Equal(1, rootKindSites);
            Assert.Equal(ForgeV3Slot.RootKind, ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerCommon, "type").Slot);
        }

        [Fact]
        public void G2_SpecialHandler_SixValues_OneHostCard()
        {
            // 机制卡 = 6 值单入口（B6 硬退役 4 值后）；主机是特殊机制卡，不在任何参数卡里重复
            Assert.Equal(6, SkillV2Enums.SpecialHandlerNames.Count);
            Assert.Equal(SkillForgeFieldHome.CardHandler, SkillForgeFieldHomes.HomeOf("special_handler"));
            string panel = ReadPanel();
            // 面板只有一个机制卡渲染入口，且它只建一行（HandlerRow）
            Assert.Equal(1, CountOf(panel, "BuildHandlerEditor(s_paramScroll.content, def);"));
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void BuildHandlerEditor(");
            Assert.Equal(1, CountOf(body, "BuildControlRow(content, \"HandlerRow\", c);"));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static List<string> EnumWires(string layer, string field)
        {
            ForgeFieldMeta meta = FindMeta(layer, field);
            Assert.NotNull(meta);
            var wires = new List<string>();
            foreach (ForgeEnumOption o in meta.EnumValues) wires.Add(o.Wire);
            return wires;
        }

        private static ForgeFieldMeta FindMeta(string layer, string field)
        {
            List<ForgeFieldMeta> rows = ForgeFieldMetaTable.ForLayer(layer);
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(rows[i].Field, field, StringComparison.Ordinal)) return rows[i];
            }
            return null;
        }

        private static string JoinWireLabel(ForgeEnumOption[] options)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < options.Length; i++)
            {
                if (i > 0) sb.Append('|');
                sb.Append(options[i].Wire).Append('|').Append(options[i].Label);
            }
            return sb.ToString();
        }

        private static KeyValuePair<string, SkillForgeFieldHome> Pairing(string field, SkillForgeFieldHome home)
        {
            return new KeyValuePair<string, SkillForgeFieldHome>(field, home);
        }

        private static SkillDefV3 ActiveDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "p5_dropdown_probe",
                WuhunId = "W01",
                Name = "下拉统一探针",
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal),
                TargetParams = new Dictionary<string, string>(StringComparer.Ordinal)
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }

        private static string ReadPanel()
        {
            return SourceLockKit.StripComments(ReadSource("src", "SkillForgePanel.cs"));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string haystack, string needle)
        {
            int n = 0, i = 0;
            while ((i = haystack.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
