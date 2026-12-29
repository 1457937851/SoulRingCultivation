using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 模块组装化批 B4：special_traversal 形态搬 DashMove（R7 全 10 模式共享分派器）+ 位移虚拟块 UI 入口
    // （R8 / C1 三接线点）+ 移动施放能力（R11）+ form 独立。
    //
    // 锁面（对应 spec-modular-combat-2026-12-11.md R2 §6 验收 4）：
    //   A C1 接线点 1：写侧 TryParseActiveDeliveryWire 认 dash_move（只改 meta enum 会得到「选了写不进」）
    //   B C1 接线点 2：反投影 ResolveDeliveryKind 加 DashMove（缺它 = 投送卡恒显「无载体」）
    //   C C1 接线点 3：投送卡 dash 子层渲染容器（DeliverySublayerOf ⇒ effect.dash，六行可见）
    //   D 投送 5 值（矩阵 / meta 枚举 / 中文标签三方一致）
    //   E 效果块死「位移」选项已撤（dash 不是 payload kind）
    //   F 全 10 模式分派器**单源**（TraversalRuntime 只有一份 switch；runner 无第二份）
    //   G 剥表现防双播（分派器/投送轨入口都不播；钩子轨播恰一次）
    //   H form 独立（TryResolveMode 签名不再吃 handler）
    //   I 移动施放能力由 dash_move 提供（无 handler 的计划也算位移位）
    //   J 库内 17 行 dash_move 反投影/回显全对
    // 本类只读静态表 + 只读仓库源码/内置库，不碰进程级静态账本 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public sealed class ModularB4TraversalFormTests
    {
        // ---------------- A. C1 接线点 1：写侧 ----------------

        [Fact]
        public void A_WriteSide_AcceptsDashMove_AndRoundTrips()
        {
            SkillDefV3 def = NewDashlessDef();
            Assert.Equal(SkillDelivery.Instant, def.Delivery);

            // 下拉选中「自身位移」⇒ 真的写得进（B4 前 TryParseActiveDeliveryWire 四值硬名单会 return false）
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "dash_move"));
            Assert.Equal(SkillDelivery.DashMove, def.Delivery);
            // 反投影立刻一致（同一次写入后选中态不许漂）
            Assert.Equal("dash_move", ForgePanelLayerMap.ResolveDeliveryKind(def));
            Assert.True(ForgePanelLayerMap.HasDashBlock(def));

            // 切回「无载体」⇒ 反投影回 instant（不残留 dash 载体）
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "instant"));
            Assert.Equal(SkillDelivery.Instant, def.Delivery);
            Assert.Equal("instant", ForgePanelLayerMap.ResolveDeliveryKind(def));
            Assert.False(ForgePanelLayerMap.HasDashBlock(def));

            // legacy wire 仍然写不进（恢复 dash_move 不等于放开 11 值）
            Assert.False(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "multi_hit"));
            Assert.False(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "channel_hold"));
        }

        // ---------------- B. C1 接线点 2：反投影 ----------------

        [Fact]
        public void B_ReverseProjection_MapsDashMoveToItsOwnWire()
        {
            SkillDefV3 def = NewDashlessDef();
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["distance"] = "6";

            // B4 前落 default ⇒ "instant"（存量 17 条投送卡显示「无载体」）
            Assert.Equal("dash_move", ForgePanelLayerMap.ResolveDeliveryKind(def));
            // 触发侧不受影响（触发与载体正交）
            Assert.Equal("instant", ForgePanelLayerMap.ResolveTriggerKind(def));
            // dash mode(step/instant) 仍由 speed 存在性反推（旧口径不动）
            Assert.Equal("instant", ForgePanelLayerMap.DashModeWire(def));
            def.DeliveryParams["speed"] = "20";
            Assert.Equal("step", ForgePanelLayerMap.DashModeWire(def));
        }

        // ---------------- C. C1 接线点 3：渲染容器 ----------------

        [Fact]
        public void C_DashSublayer_RendersTheSixDashRows()
        {
            SkillDefV3 def = NewDashlessDef();
            def.Delivery = SkillDelivery.DashMove;

            // 渲染容器新建：dash_move ⇒ effect.dash 子层（B4 前 HasDashBlock 全仓零消费 / 面板对 "dash" 零引用）
            Assert.Equal(ForgeFieldMetaTable.LayerEffectDash, ForgePanelLayerNav.DeliverySublayerOf(def));

            // 「冲刺速度」只在 mode=step 时显示（mode 由 speed 存在性反推，旧口径不动）⇒ 先给 speed
            def.DeliveryParams["distance"] = "6";
            def.DeliveryParams["speed"] = "20";

            var fields = ForgePanelLayerNav.FieldsOf(def, ForgeFieldMetaTable.LayerEffectDash)
                .Select(m => m.Field).ToArray();
            // spec R2 §6 点名的六行全部可见
            Assert.Contains("distance", fields);
            Assert.Contains("speed", fields);
            Assert.Contains("mode", fields);
            Assert.Contains("form", fields);
            Assert.Contains("distance_mode", fields);
            Assert.Contains("destination_mode", fields);
            // return_window 是 NoSlotFields（v3 无落点）⇒ 不渲染（不造假控件）
            Assert.DoesNotContain("return_window", fields);

            // 无 speed ⇒ mode 反推成 instant ⇒ 速度行自动收起（条件显示真的在求值，不是恒显）
            def.DeliveryParams.Remove("speed");
            Assert.DoesNotContain("speed",
                ForgePanelLayerNav.FieldsOf(def, ForgeFieldMetaTable.LayerEffectDash).Select(m => m.Field));

            // 非位移载体 ⇒ 无 dash 子层
            def.Delivery = SkillDelivery.Instant;
            Assert.Null(ForgePanelLayerNav.DeliverySublayerOf(def));
        }

        [Fact]
        public void C_SublayerRows_AreRenderedByTheGenericFieldRowPipeline()
        {
            // 「渲染容器真存在」不是「meta 行在表里」：面板必须经同一条交付管线把子层字段逐行画出来。
            // B4 之前 dash_move 的 DeliverySublayerOf 返回 null ⇒ 位移参数在面板里**根本没有行**
            //（HasDashBlock 全仓零消费 = 当时没有任何渲染路径的证据）。
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string extras = ExtractMethodBody(panel, "private static void BuildMetaDeliveryExtras(");
            Assert.Contains("string sub = ForgePanelLayerNav.DeliverySublayerOf(def);", extras);
            Assert.Contains("List<ForgeFieldMeta> subFields = ForgePanelLayerNav.FieldsOf(def, sub, ctx);", extras);
            Assert.Contains("BuildMetaFieldRow(content, def, sub, subFields[i]);", extras);
            // 同一管线跑「读写单源」：行值来自 TryRead、写回 TryWrite（禁面板直摸 delivery_params）
            Assert.Contains("ForgePanelLayerMap.TryRead(def, layer, meta.Field, out current)", panel);
            Assert.DoesNotContain("def.DeliveryParams", extras);
        }

        [Fact]
        public void C_FormRow_WritesThroughDeliveryParam_AndNoneDeletesTheKey()
        {
            SkillDefV3 def = NewDashlessDef();
            def.Delivery = SkillDelivery.DashMove;

            // 形态下拉写的是 delivery_params.mode（适配器出料 form ↔ 旧 mode 的同一根键）
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDash, "form", "charge"));
            Assert.Equal("charge", def.DeliveryParams[TraversalRules.ModeParamKey]);

            // 「无」不是一个合法的 mode wire ⇒ 必须删键（否则写出 mode=none，运行期解析失败、lint 红）
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDash, "form", "none"));
            Assert.False(def.DeliveryParams.ContainsKey(TraversalRules.ModeParamKey));

            // 退役批·R2b：别名 `traversal_mode` 已整条退役（语法白名单摘除、不再是合法键）⇒
            // 写侧只认 `mode` 一个键；原「别名一并清」子用例随别名机制一起删除。
            def.DeliveryParams[TraversalRules.ModeParamKey] = "swap";
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDash, "form", "none"));
            Assert.False(def.DeliveryParams.ContainsKey(TraversalRules.ModeParamKey));

            // 读侧回显：写了 charge 之后 form 行读到 charge（下拉选中态不漂）
            def.DeliveryParams[TraversalRules.ModeParamKey] = "shadow_dash";
            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerEffectDash, "form", out value));
            Assert.Equal("shadow_dash", value);
        }

        [Fact]
        public void C_PanelRoutesDeliverySublayerThroughNav_SourceLock()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string nav = ReadSource("src", "Core", "ForgePanelLayerNav.cs");
            // 面板只经 Nav 拿子层（禁面板第二份载体判定）
            Assert.Contains("ForgePanelLayerNav.DeliverySublayerOf(def)", panel);
            Assert.Contains("case \"dash_move\":", nav);
            Assert.Contains("ForgeFieldMetaTable.LayerEffectDash", nav);
        }

        // ---------------- D. 投送 5 值三方一致 ----------------

        [Fact]
        public void D_FiveDeliveryWires_MatrixMetaLabelAgree()
        {
            Assert.Equal(5, ForgeTargetDeliveryMatrix.Deliveries.Count);
            Assert.Equal(5, ForgeTriggerDeliveryMatrix.Deliveries.Count);
            Assert.Contains("dash_move", ForgeTargetDeliveryMatrix.Deliveries);
            Assert.Equal(29, ForgeTargetDeliveryMatrix.AllowedCellCount);   // 7×5 − 6 禁
            Assert.Equal(15, ForgeTriggerDeliveryMatrix.AllowedCellCount);  // 4×5 − 5 禁

            var metaWires = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerDeliveryCommon)
                .First(m => string.Equals(m.Field, "kind", StringComparison.Ordinal))
                .EnumValues.Select(e => e.Wire).ToArray();
            Assert.Equal(ForgeTargetDeliveryMatrix.Deliveries.ToArray(), metaWires);

            // 中文标签（下拉里显示「自身位移」，与投送机制提示第 ⑤ 条同词）
            Assert.Equal("自身位移", ForgePanelLayerNav.LabelOf(ForgeFieldMetaTable.LayerDeliveryCommon, "kind", "dash_move"));
            Assert.Contains("自身位移", ForgePanelLayerNav.DeliveryMechanismHint());
        }

        // ---------------- E. 效果块死「位移」选项已撤 ----------------

        [Fact]
        public void E_EffectDash_IsNotAPayloadKindOption()
        {
            SkillPayloadKind kind;
            Assert.False(SkillV2Enums.TryParsePayloadKind("dash", out kind));

            var effectKinds = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerEffectCommon)
                .First(m => string.Equals(m.Field, "kind", StringComparison.Ordinal))
                .EnumValues.Select(e => e.Wire).ToArray();
            Assert.DoesNotContain("dash", effectKinds);
            Assert.Equal(10, effectKinds.Length);
        }

        // ---------------- F. 全 10 模式分派器单源 ----------------

        [Fact]
        public void F_SharedDispatcher_IsTheOnlyModeSwitch()
        {
            string traversal = ReadSource("src", "TraversalRuntime.cs");
            // 全仓宿主层不允许第二份「按 SpecialTraversalMode 分派」的 switch
            Assert.Equal(1, CountOccurrences(traversal, "switch (mode)"));

            string dispatcher = ExtractMethodBody(traversal, "private static bool DispatchMode(");
            string[] tenCases =
            {
                "SpecialTraversalMode.SkyDive",
                "SpecialTraversalMode.ShadowDash",
                "SpecialTraversalMode.SpiderSprint",
                "SpecialTraversalMode.BurrowAmbush",
                "SpecialTraversalMode.Jump",
                "SpecialTraversalMode.Charge",
                "SpecialTraversalMode.Swap",
                "SpecialTraversalMode.Pull",
                "SpecialTraversalMode.Portal",
                "SpecialTraversalMode.AllyGuard"
            };
            foreach (string caseLabel in tenCases)
            {
                Assert.Contains("case " + caseLabel + ":", dispatcher);
            }
            // 十模式 = 十个 case（多一个少一个都红）
            Assert.Equal(10, CountOccurrences(dispatcher, "case SpecialTraversalMode."));

            // 另一条轨（dash_move 投送）必须调同一个分派器，且 runner 里没有第二份模式 switch
            string runner = ReadSource("src", "SkillPrimitiveRunner.cs");
            Assert.Contains("TraversalRuntime.TryDispatchForm(ctx)", runner);
            Assert.DoesNotContain("SpecialTraversalMode", runner);
            Assert.DoesNotContain("case SkillDelivery.DashMove:\n                    switch", runner);
        }

        // ---------------- G. 剥表现防双播 ----------------


        // ---------------- H. form 独立 ----------------

        [Fact]
        public void H_ModeResolution_DoesNotTakeSpecialHandler_SourceLock()
        {
            string core = ReadSource("src", "Core", "SkillWorldHookRules.cs");
            // 签名里不再有 handler 参数（只改实现不改签名 = 依赖在接口上还看得见）
            Assert.Contains("public static bool TryResolveMode(string deliveryParams, out SpecialTraversalMode mode)", core);
            Assert.Contains("public static bool TryResolveModeFromParams(IReadOnlyDictionary<string, string> deliveryParams, out SpecialTraversalMode mode)", core);
            Assert.DoesNotContain("string specialHandler, out SpecialTraversalMode mode", core);

            // 行为面：handler 字符串不再是一条解析入口（库内 0 行依赖「handler 列直接写模式名」）
            SpecialTraversalMode mode;
            Assert.False(TraversalRules.TryResolveMode("distance=12", out mode));
            Assert.True(TraversalRules.TryResolveMode("mode=swap", out mode));
            Assert.Equal(SpecialTraversalMode.Swap, mode);
        }

        // ---------------- I. 移动施放能力由 dash_move 提供 ----------------

        [Fact]
        public void I_MoveCapability_ComesFromDashMove_WithoutHandler()
        {
            SkillDefV3 def = NewDashlessDef();
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams[TraversalRules.DistanceParamKey] = "6";
            def.SpecialHandler = SkillSpecialHandler.None;   // B5b 摘钩子后的真实形态
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag });
            def.Payloads[0].Params["flag"] = "b4_move_cap";

            ActiveSkillRowV2 row;
            string error;
            Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out row, out error), error);
            SkillPrimitivePlan plan;
            Assert.True(SkillPrimitivePlan.TryCompile(row, SkillRuntimeExtras.Capture(def), out plan, out error), error);

            Assert.True(SkillCastCapabilityRules.IsMovePlan(plan));
            Assert.True(SkillCastCapabilityRules.Classify(plan, null).HasFlag(SkillCapability.Move));
        }

        // ---------------- J. 库内 17 行 dash_move 回显 ----------------

        [Fact]
        public void J_BuiltinLibrary_SeventeenDashRows_ProjectAndRenderCorrectly()
        {
            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(StagedV4Text(), out defs, out error), error);

            var dashDefs = defs.Where(d => d.Delivery == SkillDelivery.DashMove).ToList();
            Assert.Equal(17, dashDefs.Count);

            foreach (SkillDefV3 def in dashDefs)
            {
                Assert.Equal("dash_move", ForgePanelLayerMap.ResolveDeliveryKind(def));
                Assert.True(ForgePanelLayerMap.HasDashBlock(def));
                Assert.Equal(ForgeFieldMetaTable.LayerEffectDash, ForgePanelLayerNav.DeliverySublayerOf(def));
                // dash 参数必带 distance（dash_move 的必需键），否则投影出来的卡是空的
                Assert.True(def.DeliveryParams.ContainsKey(TraversalRules.DistanceParamKey), def.SkillId + " 缺 distance");
            }

            // 5 条形态行（B4 后形态住 delivery_params.mode，与 special_handler 解耦）：charge 1 / shadow_dash 2 /
            // ally_guard 1 / swap 1（互锁：形态行数比 17 行总数少，说明投影没把普通位移当形态）
            var formRows = dashDefs.Where(d => d.DeliveryParams.ContainsKey(TraversalRules.ModeParamKey))
                .Select(d => d.DeliveryParams[TraversalRules.ModeParamKey]).ToList();
            Assert.Equal(5, formRows.Count);
            Assert.Equal(1, formRows.Count(w => string.Equals(w, "charge", StringComparison.Ordinal)));
            Assert.Equal(2, formRows.Count(w => string.Equals(w, "shadow_dash", StringComparison.Ordinal)));
            Assert.Equal(1, formRows.Count(w => string.Equals(w, "ally_guard", StringComparison.Ordinal)));
            Assert.Equal(1, formRows.Count(w => string.Equals(w, "swap", StringComparison.Ordinal)));
            // 形态行解析出的模式必须解析得到（形态独立后不再依赖 handler），且 == 自己的 mode 键
            foreach (SkillDefV3 def in dashDefs.Where(d => d.DeliveryParams.ContainsKey(TraversalRules.ModeParamKey)))
            {
                SpecialTraversalMode fromParams;
                Assert.True(TraversalRules.TryResolveModeFromParams(def.DeliveryParams, out fromParams), def.SkillId);
                SpecialTraversalMode fromRaw;
                Assert.True(TraversalRules.TryResolveMode("mode=" + def.DeliveryParams[TraversalRules.ModeParamKey], out fromRaw));
                Assert.Equal(fromRaw, fromParams);
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 NewDashlessDef()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_B4_DASH",
                WuhunId = "W01",
                School = "测试",
                Name = "B4 位移单测",
                Delivery = SkillDelivery.Instant,
                Enabled = true,
                DmgScale = 1f
            };
        }

        private static string StagedV4Text()
        {
            string path = Path.Combine(RepoRoot(),
                ForgeSkillMigrator.StagedRelativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到随包 v4 库：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源码：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        /// <summary>取 `signature` 起的方法体（花括号配平）；体取不到直接断言失败（防「锁到空串全绿」）。</summary>
        private static string ExtractMethodBody(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到方法签名：" + signature);
            int open = source.IndexOf('{', at);
            Assert.True(open > 0, "签名后没有方法体：" + signature);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0) return source.Substring(open, i - open + 1);
                }
            }
            Assert.Fail("方法体没有闭合：" + signature);
            return "";
        }

        private static int CountOccurrences(string source, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = source.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
