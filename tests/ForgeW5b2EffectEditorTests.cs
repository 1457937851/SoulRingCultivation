using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 5b-2 工坊五层面板：效果块编辑器 xUnit 锁（施工批 ①）
    //   E1 选中块下标读写（多同种块不写偏首块；-1 回退首块语义不变）
    //   E2 特殊机制块（非开放 kind）判定 = 反向投影表单源
    //   E3 D1 表外额外键清单（写侧 verbatim 的 UI 侧依据）
    //   E4 composition 复合控件辅助（段拆分 / 合串 / 合计红字判据）
    //   E5 效果块轻量摘要（damage/dot 一行，不含 9 环全表）
    //   E6 「＋效果块」拦截闸（8 块上限单源 / empower 单槽）+ AddPayload 上限闸
    //   E7 面板源码锁：meta 效果块编辑器路由 / 特殊块只读行 / 拆散复合控件 / 额外键提示 / 置灰刷新
    // 本类只读 Core 静态表与面板源码，不消费进程级静态账本 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public class ForgeW5b2EffectEditorTests
    {
        // ---------------- E1 选中块下标 ----------------

        [Fact]
        public void E1_PayloadParam_ReadWriteSelectsBlockByIndex_NotFirstSameKind()
        {
            SkillDefV3 def = TwoDamageDef();

            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerEffectDamage, "scale", 1, out value));
            Assert.Equal("2", value);

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDamage, "scale", 1, "3.5"));
            Assert.Equal("3.5", def.Payloads[1].Params["scale"]);
            Assert.Equal("1", def.Payloads[0].Params["scale"]); // 首块不被改写（5b-2 入口缺陷反面）
        }

        [Fact]
        public void E1_NoIndex_KeepsFirstKindFallbackSemantics()
        {
            SkillDefV3 def = TwoDamageDef();
            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerEffectDamage, "scale", out value));
            Assert.Equal("1", value);
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDamage, "scale", "9"));
            Assert.Equal("9", def.Payloads[0].Params["scale"]);
            Assert.Equal("2", def.Payloads[1].Params["scale"]);
        }

        [Fact]
        public void E1_OutOfRangeIndex_FallsBackToFirstKind()
        {
            SkillDefV3 def = TwoDamageDef();
            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerEffectDamage, "scale", 7, out value));
            Assert.Equal("1", value);
        }

        [Fact]
        public void E1_PayloadKindAndTiming_FollowSelectedIndex()
        {
            SkillDefV3 def = ActiveDef();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot });

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectCommon, "kind", 1, "heal_resource"));
            Assert.Equal(SkillPayloadKind.Damage, def.Payloads[0].Kind);
            Assert.Equal(SkillPayloadKind.HealResource, def.Payloads[1].Kind);

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectCommon, "timing", 1, "per_tick"));
            Assert.Null(def.Payloads[0].Timing);
            Assert.Equal("per_tick", def.Payloads[1].Timing);

            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerEffectCommon, "timing", 1, out value));
            Assert.Equal("per_tick", value);
        }

        [Fact]
        public void E1_ResolvePayloadIndex_SingleSourceSemantics()
        {
            SkillDefV3 def = TwoDamageDef();
            Assert.Equal(1, ForgePanelLayerMap.ResolvePayloadIndex(def, 1, null));
            Assert.Equal(0, ForgePanelLayerMap.ResolvePayloadIndex(def, -1, null));
            Assert.Equal(0, ForgePanelLayerMap.ResolvePayloadIndex(def, 99, "damage")); // 越界 ⇒ 按 kind 首块（此处首块=0）
            Assert.Equal(-1, ForgePanelLayerMap.ResolvePayloadIndex(null, 0, null));
        }

        // ---------------- E2 特殊机制块 ----------------

        [Fact]
        public void E2_OpenAndSpecialKinds_ComeFromReverseProjectionTable()
        {
            string[] open =
            {
                "damage", "dot", "heal_resource", "apply_buff", "apply_debuff", "cleanse",
                "ally_damage_share", "damage_redirect", "summon", "teleport_targets"
            };
            for (int i = 0; i < open.Length; i++)
            {
                Assert.True(ForgePanelLayerMap.IsOpenPayloadKind(open[i]), open[i] + " 应为开放块");
            }
            string[] special = { "break_terrain", "set_cooldown_or_flag", "launch_projectile", "foot_platform", "air_jump" };
            for (int i = 0; i < special.Length; i++)
            {
                Assert.False(ForgePanelLayerMap.IsOpenPayloadKind(special[i]), special[i] + " 应为只读特殊块");
            }
            Assert.False(ForgePanelLayerMap.IsOpenPayloadKind("no_such_kind")); // 未知一律只读，不猜
        }

        [Fact]
        public void E2_SpecialBlock_DetectedAndSummarized()
        {
            SkillDefV3 def = ActiveDef();
            def.Payloads[0] = new SkillDefPayloadV3
            {
                Kind = SkillPayloadKind.SetCooldownOrFlag,
                Params = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "flag", "boss_phase" },
                    { "cooldown", "12" }
                },
                Timing = "on_end"
            };

            Assert.Equal("set_cooldown_or_flag", ForgePanelLayerNav.SpecialPayloadBlockKind(def, 0));
            string summary = ForgePanelLayerMap.PayloadBlockSummary(def, 0);
            Assert.Contains("kind=set_cooldown_or_flag", summary);
            Assert.Contains("cooldown=12", summary);
            Assert.Contains("flag=boss_phase", summary);
            Assert.Contains("timing=on_end", summary);

            // 开放块 → null（走 meta 编辑器）
            SkillDefV3 normal = ActiveDef();
            Assert.Null(ForgePanelLayerNav.SpecialPayloadBlockKind(normal, 0));
        }

        // ---------------- E3 D1 额外键 ----------------

        [Fact]
        public void E3_ExtraPayloadKeys_ExcludeMetaOwnedKeys()
        {
            SkillDefV3 def = ActiveDef();
            def.Payloads[0].Params = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "scale", "1.5" },          // meta 拥有
                { "type", "fire" },          // meta 拥有
                { "flat", "8" },             // D1 表外（W08_A01a/b）
                { "crowd_scale_pct", "15" }  // D1 表外（守魄）
            };

            List<string> extra = ForgePanelLayerMap.PayloadExtraKeys(def, 0);
            Assert.Equal(new[] { "crowd_scale_pct", "flat" }, extra);
        }

        [Fact]
        public void E3_ExtraKeys_SurviveSingleKeyWrite()
        {
            SkillDefV3 def = ActiveDef();
            def.Payloads[0].Params = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "flat", "8" },
                { "scale", "1" }
            };

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDamage, "scale", 0, "2"));
            Assert.Equal("2", def.Payloads[0].Params["scale"]);
            Assert.Equal("8", def.Payloads[0].Params["flat"]); // verbatim 幸存
        }

        // ---------------- E4 composition 辅助 ----------------

        [Fact]
        public void E4_CompositionSegments_RoundTrip()
        {
            List<string> segments = ForgePanelLayerNav.CompositionSegments("fire@0.5+slash@0.5");
            Assert.Equal(ForgePanelLayerNav.CompositionMaxSegments, segments.Count);
            Assert.Equal("fire@0.5", segments[0]);
            Assert.Equal("slash@0.5", segments[1]);
            Assert.Equal("", segments[2]);

            Assert.Equal("fire@0.5+slash@0.3+lightning@0.2",
                ForgePanelLayerNav.ComposeComposition(new[] { "fire@0.5", "", "slash@0.3", "lightning@0.2" }));
            Assert.Equal("", ForgePanelLayerNav.ComposeComposition(new[] { "", "", "", "" }));
        }

        [Fact]
        public void E4_CompositionSumText_RedWhenNotHundred()
        {
            Assert.Equal("合计 100%", ForgePanelLayerNav.CompositionSumText("fire@0.5+slash@0.5"));
            Assert.Equal("合计 80%（须为 100%）", ForgePanelLayerNav.CompositionSumText("fire@0.5+slash@0.3"));
            Assert.Equal("", ForgePanelLayerNav.CompositionSumText(""));
            Assert.Equal(0.8, ForgePanelLayerNav.CompositionRatioSum("fire@0.5+slash@0.3"), 3);
        }

        // ---------------- E5 块级摘要 ----------------

        [Fact]
        public void E5_DamageSummary_MultipliesBlockScaleByGlobalScale()
        {
            SkillDefV3 def = ActiveDef();
            def.DmgScale = 150f;
            def.Payloads[0].Params = new Dictionary<string, string>(StringComparer.Ordinal) { { "scale", "1.2" } };

            string summary = ForgePanelLayerNav.EffectBlockSummary(def, 0);
            Assert.Contains("本块倍率 ×1.2", summary);
            Assert.Contains("技能伤害系数 150", summary);
            Assert.Contains("满档约 180", summary);
            Assert.DoesNotContain("第1环", summary); // 不含 9 环全表（防爆视口）
        }

        [Fact]
        public void E5_NonDamageBlocks_ReturnNull()
        {
            SkillDefV3 def = ActiveDef();
            def.Payloads[0] = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Cleanse };
            Assert.Null(ForgePanelLayerNav.EffectBlockSummary(def, 0));
        }

        // ---------------- E6 ＋效果块拦截闸 ----------------

        [Fact]
        public void E6_CapIsMetaConstant_SingleSource()
        {
            Assert.Equal(8, ForgeFieldMetaTable.MaxEffectBlocks);
            SkillDefV3 def = ActiveDef();
            while (def.Payloads.Count < ForgeFieldMetaTable.MaxEffectBlocks - 1)
            {
                Assert.True(SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage));
            }
            Assert.Null(ForgePanelLayerNav.EffectBlockAddBlockReason(def)); // 7 块可加
            Assert.True(SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage)); // 第 8 块
            Assert.Equal(ForgeFieldMetaTable.MaxEffectBlocks, def.Payloads.Count);
            Assert.NotNull(ForgePanelLayerNav.EffectBlockAddBlockReason(def)); // 第 9 块拦截
            Assert.False(SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage)); // 写侧同拦
        }

        [Fact]
        public void E6_EmpowerTrigger_BlocksAddEvenUnderCap()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time,
                WindowTime = 3f,
                WindowCount = 1,
                TerrainMult = 1f
            };
            string reason = ForgePanelLayerNav.EffectBlockAddBlockReason(def);
            Assert.NotNull(reason);
            Assert.Contains("单槽", reason);
        }

        // ---------------- E7 面板源码锁 ----------------

        [Fact]
        public void E7_Panel_MetaPayloadEditor_IsTheOnlyPayloadRenderer()
        {
            // 批 C P3c（翻面：原「按档位路由 + 专家旧面保留」正向锁）：撤专家 raw 后效果块只剩 meta 渲染器一条路。
            string src = Src("src/SkillForgePanel.cs");
            Assert.Contains("private static void BuildPayloadMetaEditor(RectTransform content, SkillDefV3 def, int index)", src);
            Assert.DoesNotContain("BuildPayloadEditor(", src);
            Assert.DoesNotContain("UsesLegacyLayerEditor", src);
            // 分派点直接调 meta 渲染器（同一条提前 return 路径，不再有 else 分支）
            Assert.Contains("BuildPayloadMetaEditor(s_paramScroll.content, def, s_selectedPayloadIndex);", src);
            Assert.Contains("BuildMetaLayerEditor(s_paramScroll.content, def, metaLayer);", src);
        }

        [Fact]
        public void E7_Panel_SpecialBlockReadOnlyAndNoKindEditor()
        {
            string src = Src("src/SkillForgePanel.cs");
            string body = MethodBody(src, "private static void BuildPayloadMetaEditor(");
            Assert.Contains("ForgePanelLayerNav.SpecialPayloadBlockKind(def, index)", body);
            Assert.Contains("EffectSpecialBlock", body);
            Assert.Contains("ForgePanelLayerMap.PayloadBlockSummary(def, index)", body);
            // 特殊块分支在种类行之前 return（禁改 kind）
            int specialAt = body.IndexOf("SpecialPayloadBlockKind", StringComparison.Ordinal);
            int kindRowAt = body.IndexOf("BuildEffectKindRow(", StringComparison.Ordinal);
            Assert.True(specialAt >= 0 && kindRowAt > specialAt, "特殊块只读分支必须先于种类行");
            int retAt = body.IndexOf("return;", specialAt, StringComparison.Ordinal);
            Assert.True(retAt > specialAt && retAt < kindRowAt, "特殊块分支必须先 return");
        }

        [Fact]
        public void E7_Panel_CompositionCompositeAndExtrasHint()
        {
            string src = Src("src/SkillForgePanel.cs");
            Assert.Contains("private static void BuildCompositionRow(RectTransform content, SkillDefV3 def, int index, string layer, ForgeFieldMeta meta)", src);
            string body = MethodBody(src, "private static void BuildCompositionRow(");
            Assert.Contains("ForgePanelLayerNav.CompositionSegments(raw)", body);
            Assert.Contains("ForgePanelLayerNav.ComposeComposition(parts)", body);
            Assert.Contains("ForgePanelLayerNav.CompositionSumText(raw)", body);
            Assert.Contains("EffectExtraHint", MethodBody(src, "private static void BuildPayloadMetaEditor("));
            Assert.Contains("ForgePanelLayerMap.PayloadExtraKeys(def, index)", src);
        }

        [Fact]
        public void E7_Panel_AddButtonGateRefreshed()
        {
            string src = Src("src/SkillForgePanel.cs");
            Assert.Contains("private static void RefreshAddPayloadGate()", src);
            Assert.Contains("ForgePanelLayerNav.EffectBlockAddBlockReason(s_workbench.EditorDefinition)", src);
            Assert.Contains("s_addPayloadBtn.interactable = reason == null;", src);
            string cardFlow = MethodBody(src, "private static void RebuildCardFlow(");
            Assert.Contains("RefreshAddPayloadGate();", cardFlow); // 卡片流重建时刷新置灰态
        }

        [Fact]
        public void E7_Panel_EffectRowsPassSelectedIndex()
        {
            string src = Src("src/SkillForgePanel.cs");
            string body = MethodBody(src, "private static void BuildPayloadMetaEditor(");
            Assert.Contains("BuildMetaFieldRow(content, def, ForgeFieldMetaTable.LayerEffectCommon, commonFields[i], index)", body);
            Assert.Contains("BuildMetaFieldRow(content, def, effectLayer, fields[i], index)", body);
        }

        // ---------------- E8 R5 特殊机制块锁位 / 禁删 ----------------

        [Fact]
        public void E8_CanMovePayload_SpecialBlockLocksBothSides()
        {
            SkillDefV3 def = ActiveDef();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag });
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });

            Assert.True(SkillForgeEditing.IsLockedPayloadBlock(def, 1));
            Assert.False(SkillForgeEditing.IsLockedPayloadBlock(def, 0));

            Assert.False(SkillForgeEditing.CanMovePayload(def, 1, -1)); // 特殊块自身不可移
            Assert.False(SkillForgeEditing.CanMovePayload(def, 1, 1));
            Assert.False(SkillForgeEditing.CanMovePayload(def, 0, 1));  // 别的块不得跨过它
            Assert.False(SkillForgeEditing.CanMovePayload(def, 2, -1));
        }

        [Fact]
        public void E8_CanMovePayload_OpenBlocksStillMove()
        {
            SkillDefV3 def = TwoDamageDef();
            Assert.True(SkillForgeEditing.CanMovePayload(def, 0, 1));
            Assert.True(SkillForgeEditing.CanMovePayload(def, 1, -1));
            Assert.False(SkillForgeEditing.CanMovePayload(def, 0, -1)); // 边界照旧
        }

        [Fact]
        public void E8_Panel_SpecialBlock_NoRemoveNoMove()
        {
            string src = Src("src/SkillForgePanel.cs");
            string card = MethodBody(src, "private static void BuildFlowCard(");
            Assert.Contains("SkillForgeEditing.IsLockedPayloadBlock(", card);
            Assert.Contains("removeBtn.gameObject.SetActive(false)", card);
            string move = MethodBody(src, "private static void OnMovePayload(");
            Assert.Contains("SkillForgeEditing.CanMovePayload(def, fromIndex, toIndex > fromIndex ? 1 : -1)", move);
            string remove = MethodBody(src, "private static void OnRemovePayload(");
            Assert.Contains("SkillForgeEditing.IsLockedPayloadBlock(def, index)", remove);
        }

        // ---------------- E9 积分兑现第三行 / 年份预览第三行 / 被动动态行 ----------------

        [Fact]
        public void E9_ChargePreviewStub_IsStubOnlyNoSelfPricing()
        {
            // 积分片 c（M6）翻面：桩「待积分引擎」已退役接真值 —— 行文案带「环系数×积分倍率=最终%」。
            // 反锁不变：面板仍不得自造计价（数字全来自 Core 单源）。
            string line = SkillForgeYearPreviewRules.BuildChargePreview(true, 1.5f);
            Assert.NotNull(line);
            Assert.StartsWith("积分兑现：", line);
            Assert.Contains("×", line);
            Assert.Contains("满额", line);
            // 未启用加成项 ⇒ 不渲染（与上方 9 环摘要完全重复 = 纯噪声）
            Assert.Null(SkillForgeYearPreviewRules.BuildChargePreview(false, 1.5f));
            // 脏倍率 ⇒ 不渲染
            Assert.Null(SkillForgeYearPreviewRules.BuildChargePreview(true, 0f));
            Assert.Null(SkillForgeYearPreviewRules.BuildChargePreview(true, float.NaN));

            Assert.False(string.IsNullOrEmpty(SkillForgeYearPreviewRules.ChargePreviewContract));
            Assert.Contains("面板不自造计价", SkillForgeYearPreviewRules.ChargePreviewContract);
            // 旧桩常量禁复活（字面「待积分引擎」不再出现在 Core）
            string core = Src("src/Core/SkillForgeYearPreviewRules.cs");
            Assert.DoesNotContain("待积分引擎", core);
        }

        [Fact]
        public void E9_ChargePreview_NumbersMatchRingCoefficientsTimesBoost()
        {
            // 规格 §15/§16 第三行示例**逐位**锁定：1 环 31%×1.5=47% / 5 环 59%×1.5=89% /
            // 9 环 100%×1.5=150%（满额）。环系数真源 = ArchetypeRules.RingYearCoefficient（9 环满档 150 万年），
            // 倍率真源 = SkillBoostRules.Multiplier（面板只传入，不自造）。
            string line = SkillForgeYearPreviewRules.BuildChargePreview(true, 1.5f);
            Assert.NotNull(line);
            Assert.Contains("1 环 31%×1.5=47%", line);
            Assert.Contains("5 环 59%×1.5=89%", line);
            Assert.Contains("9 环 100%×1.5=150%（满额）", line);
            // 满额标记只挂在「系数×倍率 ≥ 1.0」的环上：1.5 倍时只有 9 环（1.5）达标 ⇒ 只出现 1 次
            Assert.Equal(1, line.Split(new[] { "满额" }, StringSplitOptions.None).Length - 1);

            // 倍率换 2 倍：9 环 200% 仍带满额（满额语义是「超过 100% 上限」而不是「等于 150%」）
            string two = SkillForgeYearPreviewRules.BuildChargePreview(true, 2f);
            Assert.Contains("9 环 100%×2=200%（满额）", two);
        }

        [Fact]
        public void E9_Panel_YearPreviewThirdLine_RendersStubViaHintRow()
        {
            string src = Src("src/SkillForgePanel.cs");
            string body = MethodBody(src, "private static void BuildYearPreviewRows(");
            Assert.Contains("SkillForgeYearPreviewRules.BuildChargePreview(", body);
            // 积分片 c·C4 翻面：主旋钮默认隐藏后，主旋钮口径句不再常驻（只在存量 legacy ≠1 的只读提示里出现）
            // 验收 D3（2026-12-10）：ScaleMainKnobHint 常量已随零消费家族从 Core 删除（deadui 零消费不得静默），
            // 本条面板侧反向断言保留为禁复活门（不依赖符号存在，字串锁）。
            Assert.DoesNotContain("SkillForgeYearPreviewRules.ScaleMainKnobHint", body);
            Assert.Contains("SkillForgeYearPreviewRules.BuildLegacyDmgScaleNote", src);
            Assert.DoesNotContain("NativeTab(", body);   // 第三行不新增控件
            Assert.DoesNotContain("NativeText(", body);
        }

        [Fact]
        public void E9_PassiveDynamicRows_WiredThroughTryWritePassiveEffect()
        {
            SkillDefV3 def = ActiveDef();
            def.Kind = SkillDefKind.Passive;
            def.PassiveEffects["damage_pct"] = "8";
            def.PassiveEffects["attack_pct"] = "5"; // 存量键（36 白名单里但不在 35 下拉）⇒ 只读保留

            // 面板走多行渲染器：两类键都在（下拉/只读分支由源码锁覆盖），且经单源读写入口
            string src = Src("src/SkillForgePanel.cs");
            Assert.Contains("private static void BuildPassiveStatRow(", src);
            string row = MethodBody(src, "private static void BuildPassiveStatRow(");
            Assert.Contains("（存量·名不可改）", row);
            Assert.DoesNotContain("存量只读", row);
            Assert.Contains("ForgePanelLayerMap.TryWritePassiveEffect(def, captured, v)", row);
            Assert.Contains("private static void OnPassiveEffectAdd(", src);
            Assert.Contains("private static void OnPassiveEffectRename(", src);

            // 数据层：改名 = 删旧写新（不静默覆盖同键）
            Assert.True(ForgePanelLayerMap.TryWritePassiveEffect(def, "hp_pct", "10"));
            Assert.True(ForgePanelLayerMap.TryWritePassiveEffect(def, "hp_pct", ""));
            string v;
            Assert.False(ForgePanelLayerMap.TryReadPassiveEffect(def, "hp_pct", out v));
        }

        // ---------------- E10 D-2 造型成对写 + 新控件探针族 ----------------

        [Fact]
        public void E10_ProjectileShape_PairedWriteKeepsKeysExclusive()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Projectile;

            Assert.True(ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, "shape_kind", ForgeShapeCatalog.KindVanilla));
            Assert.True(def.DeliveryParams.ContainsKey(SkillVanillaProjectileCatalog.ParamKey));
            Assert.False(def.DeliveryParams.ContainsKey(SkillVanillaWeaponCatalog.ParamKey));

            Assert.True(ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, "shape_kind", ForgeShapeCatalog.KindWeapon));
            Assert.True(def.DeliveryParams.ContainsKey(SkillVanillaWeaponCatalog.ParamKey));
            Assert.False(def.DeliveryParams.ContainsKey(SkillVanillaProjectileCatalog.ParamKey)); // 旧键成对清掉

            string kind;
            string wire;
            Assert.True(ForgePanelLayerMap.TryReadProjectileShapeParts(def, out kind, out wire));
            Assert.Equal(ForgeShapeCatalog.KindWeapon, kind);
            Assert.True(ForgePanelLayerMap.ShapeWireBelongsToKind(kind, wire)); // 读回 = 目录内合法 wire
        }

        [Fact]
        public void E10_ProjectileShape_RejectsForeignWireAndBadKind()
        {
            SkillDefV3 def = ActiveDef();
            def.Delivery = SkillDelivery.Projectile;
            // 月牙 = v3 缺键缺省形态：写月牙 ⇒ 两条造型键被清掉（回默认），仍算成功
            Assert.True(ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, "shape_kind", ForgeShapeCatalog.KindVanilla));
            Assert.True(ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, "shape_kind", ForgeShapeCatalog.KindCrescent));
            Assert.False(def.DeliveryParams.ContainsKey(SkillVanillaProjectileCatalog.ParamKey));
            Assert.False(def.DeliveryParams.ContainsKey(SkillVanillaWeaponCatalog.ParamKey));

            Assert.False(ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, "shape", "no_such_wire"));
            Assert.False(ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, "shape_kind", "no_such_kind"));
            Assert.False(ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, "other_field", "x"));
        }

        [Fact]
        public void E10_ProbeFamilies_SplitRetired_MetaRowRegistered()
        {
            string catalog = Src("src/Core/UiProbeCatalog.cs");
            // 批 C P3a（单档化，翻面）：forge.split{i} 族退役（撤顶部主动/被动页签），metarow 族保持不变
            Assert.DoesNotContain("\"forge.split{i}\"", catalog);
            Assert.Contains("\"forge.metarow{i}\"", catalog);

            string panel = Src("src/SkillForgePanel.cs");
            Assert.DoesNotContain("case \"forge.split\"", panel);
            Assert.DoesNotContain("ProbeTypeSplit", panel);
            Assert.Contains("case \"forge.metarow\": return ProbeFamilyButtonAt(s_metaRowBtns, index);", panel);
            Assert.Contains("case \"forge.metarow\": return s_metaRowBtns.Count;", panel);
            string clear = MethodBody(panel, "private static void ProbeClearParamFamilyContainers(");
            Assert.Contains("s_metaRowBtns.Clear();", clear);
            Assert.Contains("s_metaRowBtns.Add(", panel);
        }

        // ---------------- 助手 ----------------

        private static SkillDefV3 ActiveDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "w5b2_effect_probe",
                WuhunId = "W01",
                Name = "效果块探针",
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal),
                TargetParams = new Dictionary<string, string>(StringComparer.Ordinal)
            };
            def.Payloads.Add(new SkillDefPayloadV3
            {
                Kind = SkillPayloadKind.Damage,
                Params = new Dictionary<string, string>(StringComparer.Ordinal) { { "scale", "1" } }
            });
            return def;
        }

        private static SkillDefV3 TwoDamageDef()
        {
            SkillDefV3 def = ActiveDef();
            def.Payloads.Add(new SkillDefPayloadV3
            {
                Kind = SkillPayloadKind.Damage,
                Params = new Dictionary<string, string>(StringComparer.Ordinal) { { "scale", "2" } }
            });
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
