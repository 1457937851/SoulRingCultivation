using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S5 · C4（王车易位：友军优先 + 单人换敌回落）xUnit 契约。
    ///
    /// 规格 = `E:/tools/dd-backlog/skill-rewrite/c-wave-spec.md` §4（R3 定稿），关键裁决：
    /// <list type="bullet">
    /// <item><b>A4</b>：无合格友军 ⇒ **照常与最近敌换位**（撤销 R2 的「不换位、只 buff」降级）。</item>
    /// <item><b>A12 取 (a) 两档</b>：本机预校验不过 ⇒ 谁都不动；目标端拒绝/复检失败 ⇒ 友军不动、我已动。</item>
    /// <item><b>M5</b>：`swap_caster` 是 `SkillTeleportRules` 的**内部 wire 常量**，不进任何作者可见值域
    ///   （所以「不在 wire 表里」是要求，不是遗漏）。</item>
    /// </list>
    ///
    /// 测试边界（规格 §0.5）：本文件只覆盖 ① Core 纯规则（两纯函数 / 常量 / 词表 / lint 出码）。
    /// 宿主行为（发包顺序、TeleportTo 的两跳）由 <see cref="AllySwapLockTests"/> 的源码锁 + W4 端内两拓扑验收承担。
    /// </summary>
    public sealed class AllySwapRulesTests
    {
        // ============================================================================================
        // 一、目标三态（A4 的核心：无友军不是失败）
        // ============================================================================================

        /// <summary>
        /// 四象限真值表：`ResolveSwapTargetKind(primaryIsAlly, hasAnyEnemy)`。
        /// 关键两行是 (false,true) = Enemy（A4 回落）与 (false,false) = None（才允许报 NoTarget）。
        /// </summary>
        [Theory]
        [InlineData(true, true, SwapTargetKind.Ally)]    // 有友军也有怪 ⇒ 友军优先（不抢怪）
        [InlineData(true, false, SwapTargetKind.Ally)]   // 只有友军
        [InlineData(false, true, SwapTargetKind.Enemy)]  // 单人/无友军 ⇒ 落到对敌换位（A4）
        [InlineData(false, false, SwapTargetKind.None)]  // 连怪也没有 ⇒ NoTarget
        public void ResolveSwapTargetKind_FourQuadrants(bool primaryIsAlly, bool hasAnyEnemy, SwapTargetKind expected)
        {
            Assert.Equal(expected, TraversalRules.ResolveSwapTargetKind(primaryIsAlly, hasAnyEnemy));
        }

        /// <summary>
        /// 位移路径二选一：R3 撤销 `SelfOnly` 后只剩两条路。
        /// 这条用例同时钉住「`hasAlly=false` 不等于不换位」（返回 EnemySwap 而不是 None）。
        /// </summary>
        [Fact]
        public void ResolveAllySwapMode_TwoValuesOnly_AndNoAllyStillSwaps()
        {
            Assert.Equal(AllySwapMode.AllySwap, TraversalRules.ResolveAllySwapMode(true));
            Assert.Equal(AllySwapMode.EnemySwap, TraversalRules.ResolveAllySwapMode(false));

            // 值域锁：只有两个成员（旧的 SelfOnly 已被 A4 撤销，回来一条就该红）
            string[] names = Enum.GetNames(typeof(AllySwapMode));
            Assert.Equal(new[] { "AllySwap", "EnemySwap" }, names);
            Assert.DoesNotContain(names, n => n.IndexOf("SelfOnly", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>
        /// **有友军就不抢怪**（§4.6 用例）：kind 为 Ally 时 mode 必为 AllySwap —— 两个函数由同一份事实派生，
        /// 不允出现「kind=Ally 却走对敌路径」的组合。
        /// </summary>
        [Fact]
        public void ResolveSwapTargetKind_Ally_ImpliesAllySwapMode()
        {
            SwapTargetKind kind = TraversalRules.ResolveSwapTargetKind(true, true);
            Assert.Equal(SwapTargetKind.Ally, kind);
            Assert.Equal(AllySwapMode.AllySwap, TraversalRules.ResolveAllySwapMode(kind == SwapTargetKind.Ally));
        }

        // ============================================================================================
        // 二、内部 wire 常量 `swap_caster`（M5：不进任何作者可见值域）
        // ============================================================================================

        [Fact]
        public void SwapDeliverMode_IsTheInternalWireConstant()
        {
            Assert.Equal("swap_caster", SkillTeleportRules.SwapDeliverMode);
            Assert.Equal(2.5f, SkillTeleportRules.SwapCasterDriftToleranceMeters);
            // mp-client-restrict-relax（R5）：非 swap_caster 落点漂移容差 1m→2m（Core 单源）
            Assert.Equal(2f, SkillTeleportRules.DeliverDriftToleranceMeters);
        }

        /// <summary>
        /// **相对口径**（M5 明文要求，禁写死计数）：`swap_caster` 不得出现在
        /// `DestinationModeWireNames` / `TeleportDestinationWireNames` / `ModeWireNames` 任何一张作者可见表里。
        /// 写死「5 项」会在 B 波 `to_throw_mark` 合入后必红，所以这里只断言「不含」。
        /// </summary>
        [Fact]
        public void SwapCasterWire_IsInNoAuthorFacingModeTable()
        {
            Assert.DoesNotContain(SkillTeleportRules.SwapDeliverMode,
                SkillDisplacementRules.DestinationModeWireNames as IEnumerable<string>);
            Assert.DoesNotContain(SkillTeleportRules.SwapDeliverMode,
                SkillDisplacementRules.TeleportDestinationWireNames as IEnumerable<string>);
            Assert.DoesNotContain(SkillTeleportRules.SwapDeliverMode,
                TraversalRules.ModeWireNames as IEnumerable<string>);
        }

        /// <summary>线名表与枚举一一对应（新增 `ally_guard` 后仍成立；计数取相对口径而非写死 10）。</summary>
        [Fact]
        public void ModeWireNames_MatchEnumOneToOne_AndRoundTrip()
        {
            Assert.Equal(Enum.GetValues(typeof(SpecialTraversalMode)).Length, TraversalRules.ModeWireNames.Count);
            Assert.Contains("ally_guard", TraversalRules.ModeWireNames as IEnumerable<string>);

            for (int i = 0; i < TraversalRules.ModeWireNames.Count; i++)
            {
                string wire = TraversalRules.ModeWireNames[i];
                SpecialTraversalMode mode;
                Assert.True(TraversalRules.TryParseMode(wire, out mode), "线名解析失败：" + wire);
                Assert.Equal(wire, TraversalRules.ToWire(mode));
            }
        }

        /// <summary>
        /// 字典入口与字符串入口**同优先级**（`mode` → 别名）：lint 用前者、运行时用后者，
        /// 两处一旦漂移就会出现「编辑器不报、进游戏不生效」的静默断环。
        /// <para>模块组装化批 B4（形态独立）：两入口都不再吃 `special_handler`（签名已无该参数），
        /// 指望「handler 列直接写模式名」的旧回落随 B4 退役——库内 0 行依赖它，且 B5b 要摘钩子枚举值。</para>
        /// </summary>
        [Fact]
        public void TryResolveModeFromParams_AgreesWithStringForm()
        {
            var cases = new List<Dictionary<string, string>>
            {
                new Dictionary<string, string> { { "mode", "swap" } },
                new Dictionary<string, string> { { "mode", "Jump" } },
                new Dictionary<string, string>(),
                new Dictionary<string, string> { { "distance", "12" } },
            };

            for (int i = 0; i < cases.Count; i++)
            {
                var map = cases[i];
                string raw = string.Join(";", map.Select(kv => kv.Key + "=" + kv.Value));

                SpecialTraversalMode fromParams;
                SpecialTraversalMode fromRaw;
                bool okParams = TraversalRules.TryResolveModeFromParams(map, out fromParams);
                bool okRaw = TraversalRules.TryResolveMode(raw, out fromRaw);

                Assert.True(okParams == okRaw, "两入口对同一份参数给出不同结论（第 " + i + " 例）");
                if (okParams) Assert.Equal(fromRaw, fromParams);
            }
        }

        /// <summary>
        /// B4 形态独立翻面：旧用例断言「空字典 + handler='swap' ⇒ 解出 Swap」（handler 当模式名用）。
        /// 现口径 = **handler 不参与解析**，没有 `mode` 键就是「没有形态」（返回 false）。
        /// </summary>
        [Fact]
        public void TryResolveModeFromParams_EmptyMap_NoHandlerFallback()
        {
            SpecialTraversalMode mode;
            Assert.False(TraversalRules.TryResolveModeFromParams(null, out mode));
            Assert.False(TraversalRules.TryResolveModeFromParams(new Dictionary<string, string>(), out mode));
            Assert.False(TraversalRules.TryResolveMode(null, out mode));
            // handler 字符串本身仍可被 TryParseMode 认出（词表没动），但它不再是一条解析入口：
            // 空参数 + "swap" 的 handler 行 ⇒ 没有形态（B5b 摘 special_traversal 后这类行本来也跑不到）。
            Assert.True(TraversalRules.TryParseMode("swap", out mode));
            Assert.False(TraversalRules.TryResolveModeFromParams(new Dictionary<string, string> { { "distance", "12" } }, out mode));
        }

        // ============================================================================================
        // 三、换位距离规则逐字节旧行为（A4 只改「选谁」，不改「怎么算距离」）
        // ============================================================================================

        [Fact]
        public void ComputeSwap_UnchangedByThisSlice()
        {
            SwapTraversalPlan plan = TraversalRules.ComputeSwap(12f);
            Assert.Equal(12f, plan.MaxSwapDistanceMeters);
            Assert.Equal(0.4f, plan.ContactBufferMeters);

            // 未写 distance ⇒ 缺省 12 米（与 lint 红码 swap_traversal_missing_distance 同一事实：静默默认值）
            Assert.Equal(12f, TraversalRules.ComputeSwap(0f).MaxSwapDistanceMeters);
            // 上限收口 40 米
            Assert.Equal(40f, TraversalRules.ComputeSwap(999f).MaxSwapDistanceMeters);
            // 贴身余量之内不可换（这条是 A4 单人换敌时「怪贴脸」的防线）
            Assert.False(TraversalRules.CanSwap(0.3f, plan));
            Assert.True(TraversalRules.CanSwap(1f, plan));
            Assert.False(TraversalRules.CanSwap(12.5f, plan));
        }

        // ============================================================================================
        // 四、lint 两条（红：换位缺 distance；黄：换位配 targeting=self）
        // ============================================================================================

        [Fact]
        public void Lint_SwapMode_OnNonDashMoveShape_IsNotJudged()
        {
            // B4 翻面（原 Lint_SwapWithoutDistance_OnNonDashMoveShape_IsRed）：
            // 形态搬运后**换位分支只在 dash_move 投送轨分派**（runner 的 DashMove case → 共享分派器），
            // 非 dash_move 投送写 mode=swap 只是一条无人读的普通投送参数 ⇒ 不再报红/黄
            // （旧红是「钩子绕投送槽」时代的真话：那时 handler=special_traversal 会无视投送槽直接跑 swap）。
            SkillDefV3 def = SwapDef(SkillDelivery.PersistentZone, SkillTargeting.AlliesRadius, "mode", "swap");
            def.DeliveryParams["duration"] = "5";

            List<SkillDefLintIssue> issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RSwapTraversalMissingDistance);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YSwapTargetingSelf);
        }

        /// <summary>
        /// B4「形态独立」锁（变异靶④）：换位诊断**只看「投送 = dash_move + mode=swap」**，
        /// **完全不看 `special_handler`**。本用例把 handler 置空（= B5b 摘掉 `special_traversal` 之后的真实形态），
        /// 红码与黄码必须照旧命中——否则「摘钩子」那天这两条诊断会连技能一起静默失效。
        /// </summary>
        [Fact]
        public void Lint_SwapSemantics_DoNotDependOnSpecialHandler()
        {
            SkillDefV3 def = SwapDef(SkillDelivery.DashMove, SkillTargeting.Self,
                TraversalRules.ModeParamKey, "swap");
            def.SpecialHandler = SkillSpecialHandler.None;   // 关键：没有钩子

            List<SkillDefLintIssue> issues = SkillDefV3Lint.LintSingle(def).Issues;
            // 黄码必须照旧命中（不依赖 handler）
            Assert.Contains(issues, i => i.Code == SkillDefV3Lint.YSwapTargetingSelf);
            // 红码在 dash_move 上**刻意不双报**：缺 distance 已由 delivery_required_key_missing 红过
            // （本形态的必需键就是 distance）⇒ 这里断言「只红一次」，与 Lint_SwapWithoutDistance_OnDashMove_IsNotDoubleReported 互锁
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RSwapTraversalMissingDistance);
            Assert.Contains(issues, i => i.Code == SkillDefV3Lint.RDeliveryRequiredKeyMissing);
        }

        [Fact]
        public void Lint_SwapWithoutDistance_OnDashMove_IsNotDoubleReported()
        {
            // dash_move 的缺 distance 已由 delivery_required_key_missing（+ 语法层）红过一遍 ⇒ 本条不双报
            SkillDefV3 def = SwapDef(SkillDelivery.DashMove, SkillTargeting.AlliesRadius, "mode", "swap");
            List<SkillDefLintIssue> issues = SkillDefV3Lint.LintSingle(def).Issues;

            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RSwapTraversalMissingDistance);
            Assert.Contains(issues, i => i.Code == SkillDefV3Lint.RDeliveryRequiredKeyMissing);
        }

        [Fact]
        public void Lint_SwapWithDistance_EmitsNoSwapCodes()
        {
            SkillDefV3 def = SwapDef(SkillDelivery.DashMove, SkillTargeting.AlliesRadius, "mode", "swap");
            def.DeliveryParams[TraversalRules.DistanceParamKey] = "12";

            List<SkillDefLintIssue> issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RSwapTraversalMissingDistance);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YSwapTargetingSelf);
        }

        [Fact]
        public void RetiredAliasKey_NoLongerResolvesMode_AndIsUnknownKeyRed()
        {
            // 退役批·R2b 翻面：别名键 `traversal_mode` 已从语法白名单摘除 ⇒ ①不再解析出任何模式；
            // ②写成投送参数就是**未知键**（lint 红），不可能是「另一种写法的换位」。
            const string RetiredAliasKey = "traversal_mode";
            SpecialTraversalMode mode;
            Assert.False(TraversalRules.TryResolveModeFromParams(
                new Dictionary<string, string> { { RetiredAliasKey, "swap" } }, out mode));
            Assert.False(TraversalRules.TryResolveMode(RetiredAliasKey + "=swap", out mode));
            Assert.DoesNotContain(RetiredAliasKey, SkillParamRules.DeliveryParamKeys);

            SkillDefV3 def = SwapDef(SkillDelivery.DashMove, SkillTargeting.Self, RetiredAliasKey, "swap");
            def.DeliveryParams["distance"] = "8";
            List<SkillDefLintIssue> issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.Contains(issues, i => i.Code == SkillDefV3Lint.YUnknownParamKey);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YSwapTargetingSelf);
        }

        [Fact]
        public void Lint_SwapTargetingSelf_IsYellowWithExecutableSuggestion()
        {
            SkillDefV3 def = SwapDef(SkillDelivery.DashMove, SkillTargeting.Self, "mode", "swap");
            def.DeliveryParams[TraversalRules.DistanceParamKey] = "12";

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YSwapTargetingSelf);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("targeting", issue.Field);
            // R3 文案订正：不再是「永远 SelfOnly」——单人仍会落到对敌换位
            Assert.Contains("最近敌", issue.Message);
            Assert.DoesNotContain("SelfOnly", issue.Message);
            Assert.Contains("allies_radius", issue.Suggestion);
        }

        [Fact]
        public void Lint_NonTraversalHandler_EmitsNoSwapCodes()
        {
            // 没有 special_traversal 钩子 ⇒ 换位分支根本不会跑，写 mode=swap 只是普通投送参数，别误报
            SkillDefV3 def = SwapDef(SkillDelivery.PersistentZone, SkillTargeting.Self, "mode", "swap");
            def.DeliveryParams["duration"] = "5";
            def.SpecialHandler = SkillSpecialHandler.None;

            List<SkillDefLintIssue> issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RSwapTraversalMissingDistance);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YSwapTargetingSelf);
        }

        [Fact]
        public void Lint_NonSwapTraversalMode_EmitsNoSwapCodes()
        {
            SkillDefV3 def = SwapDef(SkillDelivery.PersistentZone, SkillTargeting.Self, "mode", "ally_guard");
            def.DeliveryParams["duration"] = "5";

            List<SkillDefLintIssue> issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RSwapTraversalMissingDistance);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YSwapTargetingSelf);
        }

        // ============================================================================================
        // 五、标签（编辑器/文案面：新值没有中文标签就只剩裸线名）
        // ============================================================================================

        [Fact]
        public void FieldLabel_AllyGuardHasChineseName()
        {
            Assert.Equal("援护", SkillForgeFieldLabels.TraversalMode("ally_guard"));
        }

        // ============================================================================================
        // 六、数据批 sketch 的可存性（数据不落库，但 sketch 必须过真 lint）
        // ============================================================================================

        /// <summary>
        /// `SHARED_CASTLE` 的 R3 sketch（规格 §4.3-5）：`dash_move` + `special_traversal` +
        /// `delivery_params{mode=swap,distance=12}` + `targeting=allies_radius` + 护盾/减伤 + 嘲讽。
        /// **只验形状不落库**：数据改动全归后续数据批（m31）；这里卡住的是「sketch 本身存不进去」那类返工。
        /// </summary>
        [Fact]
        public void Sketch_SharedCastle_IsLintCleanForSwapCodes()
        {
            var def = new SkillDefV3
            {
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f, // C 平衡批 C3：Kind 缺省=Active ⇒ 须有代价，否则 zero_cost_no_pressure 红
                SkillId = "SHARED_CASTLE",
                WuhunId = "shared",
                Name = "王车易位",
                School = "控制",
                Targeting = SkillTargeting.AlliesRadius,
                Delivery = SkillDelivery.DashMove,
                // 模块组装化批 B5b：`special_traversal` 钩子已硬退役（换位形态由 mode=swap 自带）
                SharedFor = new List<string> { "W12", "W18" }
            };
            def.DeliveryParams["mode"] = "swap";
            def.DeliveryParams["distance"] = "12";
            def.TargetParams["radius"] = "12";

            def.Payloads.Add(Buff("shield_hp", "80", "10"));
            def.Payloads.Add(Buff("damage_taken_pct", "20", "10"));
            var taunt = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            taunt.Params["stat"] = "taunt";
            taunt.Params["value"] = "1";
            taunt.Params["duration"] = "10";
            def.Payloads.Add(taunt);

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RSwapTraversalMissingDistance);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YSwapTargetingSelf);
            Assert.True(report.CanSave, "sketch 过不了 lint 就不能交给数据批："
                + string.Join(" | ", report.Issues.Select(i => i.Code + ":" + i.Message)));
        }

        private static SkillDefPayloadV3 Buff(string stat, string value, string duration)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            p.Params["stat"] = stat;
            p.Params["value"] = value;
            p.Params["duration"] = duration;
            return p;
        }

        private static SkillDefV3 SwapDef(SkillDelivery delivery, SkillTargeting targeting, params string[] keyValues)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_C4_SWAP",
                WuhunId = "W12",
                Name = "王车易位",
                School = "控制",
                Targeting = targeting,
                Delivery = delivery
                // 模块组装化批 B5b：`special_traversal` 钩子已硬退役（形态由 delivery_params.mode 表达）
            };
            for (int i = 0; i + 1 < keyValues.Length; i += 2) def.DeliveryParams[keyValues[i]] = keyValues[i + 1];

            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            return def;
        }
    }
}
