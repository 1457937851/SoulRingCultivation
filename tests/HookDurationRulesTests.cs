using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B 波 · D 片：**世界钩子时长合法载体 + 文案订正**的 xUnit 契约。
    ///
    /// 本片三件事（规格 b-wave-spec.md §7 R2）：
    ///   ① 载荷域放行 `set_cooldown_or_flag{duration}`（per-kind 放行表 +1，照 C14 `ally_damage_share` 先例）；
    ///   ② 单源解析 <see cref="HookDurationRules.Resolve"/>：**投送时长 &gt; 首个带 duration 的「冷却/标记」载荷 &gt; 兜底**，
    ///      最后 clamp(min,max)（m14：对齐 C14 先例，**故意不采用「载荷优先」写法**——四条技全是 instant，
    ///      两种优先级在单机下结果相同，那就没有第二个口径的理由）；
    ///   ③ 三条内置定义的 `duration` 按**现状值**落位（12/12?→见下）+ `display_desc` 把谎报的 15/30 订正为 12/25。
    ///
    /// 数值面：**零数值变更**（12/25/25/7 与今天运行时逐位一致）——本片改的是「时长从哪来」，不是「多长」。
    /// 15/30 的目标值归定档批（§9 拍板 #13）。
    /// </summary>
    public sealed class HookDurationRulesTests
    {
        // ============================================================================================
        // 一、解析优先级真值表（规格 §7.6 用例 1–6、8）
        // ============================================================================================

        [Fact]
        public void Resolve_DeliveryDuration_Wins_OverPayload_AligningC14()
        {
            // 这是 m14 的硬约束：C14（ally_damage_share）的口径就是「delivery 优先 → payload 兜底」。
            // 变异 M-D-1（把优先级改成载荷优先）必须让本用例红——否则等于两份口径并存。
            SkillPrimitivePlan plan = Compile(ZoneDefWithFlag("dd_hook_prio_1", zoneDuration: "9", flagDuration: "12"));

            Assert.Equal(9f, plan.Delivery.Duration, 3);
            Assert.Equal(12f, plan.Payloads[0].Duration, 3);
            Assert.Equal(9f, HookDurationRules.Resolve(
                plan.Delivery.Duration, plan.Payloads, 25f,
                HookDurationRules.MinWindowSeconds, HookDurationRules.MaxWindowSeconds), 3);
        }

        [Fact]
        public void Resolve_NoDeliveryDuration_TakesPayload_WhenInstantShape()
        {
            // 四条内置技的真实形态：instant（投送时长恒 0）⇒ 载荷 duration 是唯一来源
            SkillPrimitivePlan plan = Compile(InstantDefWithFlag("dd_hook_prio_2", flagDuration: "12"));

            Assert.Equal(0f, plan.Delivery.Duration, 3);
            Assert.Equal(12f, HookDurationRules.Resolve(
                plan.Delivery.Duration, plan.Payloads, 25f,
                HookDurationRules.MinWindowSeconds, HookDurationRules.MaxWindowSeconds), 3);
        }

        [Fact]
        public void Resolve_NeitherDeclared_FallsBack_ToLegacyDefault()
        {
            SkillPrimitivePlan plan = Compile(InstantDefWithFlag("dd_hook_prio_3", flagDuration: null));

            // 逐位旧行为：不写 duration 的旧定义（全部存量定义）必须拿到原兜底
            Assert.Equal(12f, HookDurationRules.Resolve(
                plan.Delivery.Duration, plan.Payloads, 12f,
                HookDurationRules.MinWindowSeconds, HookDurationRules.MaxWindowSeconds), 3);
            Assert.Equal(25f, HookDurationRules.Resolve(0f, plan.Payloads, 25f, 1f, 600f), 3);
            Assert.Equal(BoneWallRules.DefaultLifetimeSeconds, HookDurationRules.Resolve(0f, plan.Payloads, 7f, 0f, float.MaxValue), 3);
        }

        [Fact]
        public void Resolve_MultipleFlagPayloads_TakesFirst_Deterministically()
        {
            SkillPrimitivePlan plan = Compile(InstantDefWithFlags("dd_hook_prio_4", "12", "30"));
            Assert.Equal(2, plan.Payloads.Count);
            Assert.Equal(12f, HookDurationRules.Resolve(0f, plan.Payloads, 25f, 1f, 600f), 3);

            // 顺序反过来 ⇒ 结果跟着第一块走（不是取 max/min，是取首个）
            SkillPrimitivePlan reversed = Compile(InstantDefWithFlags("dd_hook_prio_5", "30", "12"));
            Assert.Equal(30f, HookDurationRules.Resolve(0f, reversed.Payloads, 25f, 1f, 600f), 3);
        }

        [Fact]
        public void Resolve_IgnoresDurationOnOtherKinds_OnlyFlagPayloadCounts()
        {
            // apply_buff 的 duration 是**状态持续**，不是世界钩子窗口：同技里两者并存时只认 flag 块
            SkillDefV3 def = InstantDefWithFlag("dd_hook_prio_6", flagDuration: "12");
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "damage_pct";
            buff.Params["value"] = "10";
            buff.Params["duration"] = "60";
            def.Payloads.Insert(0, buff); // 让 buff 排在前面，证明「首个带 duration 的载荷」按 kind 过滤

            SkillPrimitivePlan plan = Compile(def);
            Assert.Equal(12f, HookDurationRules.Resolve(0f, plan.Payloads, 25f, 1f, 600f), 3);

            // 只有 apply_buff 带 duration、flag 块不带 ⇒ 仍走兜底（不许跨 kind 借时长）
            SkillDefV3 onlyBuff = InstantDefWithFlag("dd_hook_prio_7", flagDuration: null);
            var buff2 = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff2.Params["stat"] = "damage_pct";
            buff2.Params["value"] = "10";
            buff2.Params["duration"] = "60";
            onlyBuff.Payloads.Insert(0, buff2);
            SkillPrimitivePlan plan2 = Compile(onlyBuff);
            Assert.Equal(25f, HookDurationRules.Resolve(0f, plan2.Payloads, 25f, 1f, 600f), 3);
        }

        [Fact]
        public void Resolve_ClampsToCallerBounds_SameAsLegacyClampLifetime()
        {
            // 藤蔓墙/骨墙口径：6~8 秒（单源 BoneWallRules.Min/MaxLifetimeSeconds）
            SkillPrimitivePlan tooLong = Compile(InstantDefWithFlag("dd_hook_clamp_1", flagDuration: "999"));
            Assert.Equal(999f, tooLong.Payloads[0].Duration, 3);
            Assert.Equal(8f, HookDurationRules.Resolve(0f, tooLong.Payloads, 7f,
                BoneWallRules.MinLifetimeSeconds, BoneWallRules.MaxLifetimeSeconds), 3);
            // 骨墙既有钳制链不变：ClampLifetime 仍是那一段的终点（T8：999 ⇒ 8s）
            Assert.Equal(8f, BoneWallRules.ClampLifetime(
                HookDurationRules.Resolve(0f, tooLong.Payloads, BoneWallRules.DefaultLifetimeSeconds, 0f, float.MaxValue)), 3);

            SkillPrimitivePlan tooShort = Compile(InstantDefWithFlag("dd_hook_clamp_2", flagDuration: "1"));
            Assert.Equal(6f, HookDurationRules.Resolve(0f, tooShort.Payloads, 7f,
                BoneWallRules.MinLifetimeSeconds, BoneWallRules.MaxLifetimeSeconds), 3);

            // 世界钩子窗口口径：1~600（MinWindowSeconds/MaxWindowSeconds）
            Assert.Equal(HookDurationRules.MinWindowSeconds, HookDurationRules.Resolve(0f, tooShort.Payloads, 12f,
                HookDurationRules.MinWindowSeconds, HookDurationRules.MaxWindowSeconds), 3);
            Assert.Equal(HookDurationRules.MaxWindowSeconds, HookDurationRules.Resolve(0f, tooLong.Payloads, 12f,
                HookDurationRules.MinWindowSeconds, HookDurationRules.MaxWindowSeconds), 3);

            // 上下界写反不抛、等价于交换（防手写调用点传反）
            Assert.Equal(8f, HookDurationRules.Resolve(0f, tooLong.Payloads, 7f, 8f, 6f), 3);
        }

        [Fact]
        public void Resolve_DirtyValues_FallBack_ThenClamp()
        {
            SkillPrimitivePlan none = Compile(InstantDefWithFlag("dd_hook_dirty_1", flagDuration: null));

            // NaN / ±∞ / 负 / 0 一律视为「未声明」（float.NaN > 0 为 false，但显式判定在这里锁死）
            Assert.Equal(25f, HookDurationRules.Resolve(float.NaN, none.Payloads, 25f, 1f, 600f), 3);
            Assert.Equal(25f, HookDurationRules.Resolve(-3f, none.Payloads, 25f, 1f, 600f), 3);
            Assert.Equal(25f, HookDurationRules.Resolve(float.PositiveInfinity, none.Payloads, 25f, 1f, 600f), 3);
            Assert.Equal(25f, HookDurationRules.Resolve(0f, none.Payloads, 25f, 1f, 600f), 3);

            Assert.False(HookDurationRules.IsDeclared(0f));
            Assert.False(HookDurationRules.IsDeclared(-1f));
            Assert.False(HookDurationRules.IsDeclared(float.NaN));
            Assert.False(HookDurationRules.IsDeclared(float.NegativeInfinity));
            Assert.True(HookDurationRules.IsDeclared(0.5f));

            // 兜底本身也脏 ⇒ 返回 0（「未声明」语义），不假装钳到 min 变成设计值
            Assert.Equal(0f, HookDurationRules.Resolve(float.NaN, none.Payloads, float.NaN, 1f, 600f), 3);
        }

        [Fact]
        public void Resolve_InstantShape_FourInputCombinations_AllYieldPayloadValue()
        {
            // §7.6 用例 8：instant 技（投送时长恒 0）下，四组输入都必须得到**载荷值**——
            // 这就是「与 C14 口径不冲突」的执行面证据（delivery 那一层恒不可达）
            SkillPrimitivePlan plan = Compile(InstantDefWithFlag("dd_hook_instant_1", flagDuration: "12"));

            Assert.Equal(12f, HookDurationRules.Resolve(plan.Delivery.Duration, plan.Payloads, 12f, 1f, 600f), 3);
            Assert.Equal(12f, HookDurationRules.Resolve(plan.Delivery.Duration, plan.Payloads, 25f, 1f, 600f), 3);
            Assert.Equal(12f, HookDurationRules.Resolve(plan.Delivery.Duration, plan.Payloads, 7f, 0f, float.MaxValue), 3);
            // 极端：外层把它当骨墙钳到 6~8 ⇒ 12 被钳到 8（钳制来自调用方区间，不是第二套优先级）
            Assert.Equal(8f, HookDurationRules.Resolve(plan.Delivery.Duration, plan.Payloads, 7f,
                BoneWallRules.MinLifetimeSeconds, BoneWallRules.MaxLifetimeSeconds), 3);
        }

        // ============================================================================================
        // 二、放行表 + 解析全链（规格 §7.6 用例 7；T6 值域红）
        // ============================================================================================

        [Fact]
        public void Allowlist_DurationIsConsumedBySetCooldownOrFlagOnly()
        {
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.SetCooldownOrFlag, "duration"),
                "set_cooldown_or_flag 必须放行 duration（世界钩子的唯一合法载体）");

            // 全 kind 双向锁：`duration` 的合法消费面 = 下列 6 种（各自体系的时长）+ 本片新增的
            // set_cooldown_or_flag。多一个少一个都红——防止将来“顺手”把窗口时长借给别的块。
            // R3a2：HealResource 摘除（`overflow` 治疗过量转盾已删 ⇒ heal 的 duration 零消费）。
            var expected = new HashSet<SkillPayloadKind>
            {
                SkillPayloadKind.Dot,               // DoT 持续
                SkillPayloadKind.ApplyBuff,         // 状态持续
                SkillPayloadKind.ApplyDebuff,       // 减益持续
                SkillPayloadKind.AllyDamageShare,   // C14 先例（分摊窗口）
                SkillPayloadKind.Summon,            // 召唤存在时长
                SkillPayloadKind.SetCooldownOrFlag  // B 波 D 片：世界钩子/障碍窗时长载体
            };
            foreach (SkillPayloadKind kind in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                Assert.True(expected.Contains(kind) == SkillParamRules.IsPayloadKeyConsumedByKind(kind, "duration"),
                    kind + " 的 duration 放行状态与预期不符（预期=" + expected.Contains(kind) + "）");
            }
        }

        [Fact]
        public void Parse_SetCooldownOrFlagDuration_LandsInPayloadPlan()
        {
            // 端到端：V3 定义（字符串参数）→ 计划。放行表缺这一行时本用例会编译失败（整条定义被拒），
            // 这正是变异 M-D-3 的执行面。
            SkillPrimitivePlan plan = Compile(InstantDefWithFlag("dd_hook_parse_1", flagDuration: "12"));
            PayloadPlan p = plan.Payloads[0];
            Assert.Equal(SkillPayloadKind.SetCooldownOrFlag, p.Kind);
            Assert.Equal("w15_ore_bonus", p.FlagRaw);
            Assert.Equal(12f, p.Duration, 3);
            // 与 cooldown 互不替代：本定义没写 cooldown ⇒ 仍是 0（旗标 TTL 口径没被 duration 顶替）
            Assert.Equal(0f, p.Cooldown, 3);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-5")]
        [InlineData("abc")]
        [InlineData("")]
        public void InvalidDuration_IsHardRejected_AtCompile(string raw)
        {
            SkillDefV3 def = InstantDefWithFlag("dd_hook_bad_1", flagDuration: raw);
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillDefV3Migrator.TryCompile(def, out plan, out error),
                "非正/非数字的 duration 必须让整条定义编译失败（不是静默忽略），输入=" + raw);
            Assert.False(string.IsNullOrEmpty(error));
        }

        // ============================================================================================
        // 三、lint 黄码 hook_duration_multi_flag（§7.2 T7）
        // ============================================================================================

        [Fact]
        public void Lint_MultiFlagDuration_YellowPresent_OnSecondBlock()
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(InstantDefWithFlags("dd_hook_lint_1", "12", "30"));
            SkillDefLintIssue hit = FindCode(report, SkillDefV3Lint.YHookDurationMultiFlag);
            Assert.NotNull(hit);
            Assert.Equal(SkillDefLintSeverity.Yellow, hit.Severity);
            // 报在**第二块**上（第一块生效，不冤报）
            Assert.Contains("payloads[1]", hit.Field);
            Assert.Equal(0, report.RedCount);
        }

        [Fact]
        public void Lint_SingleFlagDuration_And_FlagWithoutDuration_AreSilent()
        {
            Assert.Null(FindCode(SkillDefV3Lint.LintSingle(InstantDefWithFlag("dd_hook_lint_2", "12")),
                SkillDefV3Lint.YHookDurationMultiFlag));
            Assert.Null(FindCode(SkillDefV3Lint.LintSingle(InstantDefWithFlags("dd_hook_lint_3", "12", null)),
                SkillDefV3Lint.YHookDurationMultiFlag));
            Assert.Null(FindCode(SkillDefV3Lint.LintSingle(InstantDefWithFlag("dd_hook_lint_4", null)),
                SkillDefV3Lint.YHookDurationMultiFlag));
        }

        // ============================================================================================
        // 四、内置库数据断言（12/25/25 + 文案 12/25 + 藤蔓墙 7 的既有来源）
        // ============================================================================================

        [Fact]
        public void Builtin_HookDurations_LandedAtCurrentRuntimeValues()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            AssertFlagDuration(defs, "W15_A07a", "w15_ore_bonus", "12");
            AssertFlagDuration(defs, "W17_A02a", "w17_fertile", "25");
            AssertFlagDuration(defs, "W17_A03a", "w17_harvest", "25");

            // 零数值变更：这三条与今天运行时逐位一致（12 / 25 / 25），本片不动数值（M10 口径）
            SkillDefV3 a07 = FindDef(defs, "W15_A07a");
            Assert.Contains("12 秒", a07.DisplayDesc);
            Assert.DoesNotContain("15 秒", a07.DisplayDesc);

            SkillDefV3 a02 = FindDef(defs, "W17_A02a");
            Assert.Contains("25 秒", a02.DisplayDesc);
            Assert.DoesNotContain("30 秒", a02.DisplayDesc);

            SkillDefV3 a03 = FindDef(defs, "W17_A03a");
            Assert.Contains("25 秒", a03.DisplayDesc); // 本来就诚实（运行时巧合一致），断言防回退

            // 藤蔓墙（**B 波 V 片翻牌**，规格 §7.1 挂账项）：载体已落位——载荷从死载荷 break_terrain 换成
            // `set_cooldown_or_flag{flag=dd_w17_vine_wall; duration=7}`，于是 7 秒从「兜底巧合」变成「声明值」。
            // 本段原先是反向 tripwire（证明 A09a 当时**没有** duration）；V 片落载体后按规格翻牌为正问断言。
            SkillDefV3 a09 = FindDef(defs, "W17_A09a");
            Assert.Contains("7 秒", a09.DisplayDesc);
            AssertFlagDuration(defs, "W17_A09a", BoneWallSkinRules.VineWallFlag, "7");
            SkillPrimitivePlan wallPlan = Compile(a09);
            Assert.Equal(7f, wallPlan.Payloads[0].Duration, 3);
            Assert.Equal(7f, HookDurationRules.Resolve(wallPlan.Delivery.Duration, wallPlan.Payloads,
                BoneWallRules.DefaultLifetimeSeconds, BoneWallRules.MinLifetimeSeconds, BoneWallRules.MaxLifetimeSeconds), 3);
            // 声明值与兜底如今同为 7s（规格 §7.2 T4：数值零变化，只是来源从巧合变声明）
            Assert.Equal(7f, BoneWallRules.DefaultLifetimeSeconds, 3);

            // 邻居不许被顺手改：W15_A06a 也声明 w15_ore_bonus（门控 + 震碎地形），但它不配窗口时长
            SkillDefV3 a06 = FindDef(defs, "W15_A06a");
            foreach (SkillDefPayloadV3 p in a06.Payloads)
            {
                if (p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                Assert.False(p.Params.ContainsKey("duration"), "W15_A06a 只是门控开关，不该带窗口时长");
            }
        }

        [Fact]
        public void Builtin_AllShippedDefinitions_CompileWithDurationKeyAllowed()
        {
            // 放行表 +1 不得让任何既有定义变红：整库按运行时同一条编译链跑一遍（红 = 定义被静默丢弃）
            // 【被动入池波 S4 翻牌 2026-12-07】名字去掉了硬编码条数（旧名 All506Definitions）——条数每批都变，
            // 口径统一归 SkillBaselineFileTests.A1；本用例只负责「全库能编译」。被动定义**没有施放面**
            // （`SkillDefV3Migrator.TryCompile` 走 `ToActiveRowV2`，被动必失败）⇒ 编译域 = `Kind == Active`。
            //
            // 【2026-12-07 门禁增强片】遍历与判据收口到 `BuiltinLibraryGateKit`（与 F5 同一个函数）：
            // 「整库逐条编译成功」已升为 `SkillBaselineGateTests.F5 Builtin_AllCastableDefinitions_CompileOk`
            // 的正式门——**职责转移完成**，本用例从此只作为「duration 放行表不得拖累既有定义」的回归证据。
            // 禁再在本文件另写一份编译循环（两份循环对编译域口径的取值一旦不同，门禁就自相矛盾）。
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);   // 【S 系落库波 2026-12-07】1010 → 1082（+72 条 S 系 Boss 主动技）（+495 条 CSV 被动）→ 1082（+72 条 S 系 Boss 主动）
            BuiltinLibraryGateKit.CompileAllResult compiled = BuiltinLibraryGateKit.CompileAllCastable(defs);
            Assert.True(compiled.Ok, "整库编译有失败：" + compiled.FailureText());
            Assert.Equal(578, compiled.Compiled);   // 1082 − 504 条被动（编译域 = Kind==Active = 578）
        }

        // ============================================================================================
        // 五、源码锁（§7.6 三条）
        // ============================================================================================

        [Fact]
        public void SourceLock_ThreeReadPoints_GoThroughSingleResolver()
        {
            string world = ReadSource("src/WorldHookRuntime.cs");
            string wall = ReadSource("src/BoneWallRuntime.cs");

            // ① HookDurationRules.Resolve( 调用点恰 3（两个世界钩子读点 + 骨墙）
            Assert.Equal(3, CountOccurrences(world + wall, "HookDurationRules.Resolve("));

            // ② 负向锁：三处不再各自写 `ctx.Plan.Delivery.Duration > 0f ?` 的三目（同文件其它用途不算，
            //    所以按「三目 + 兜底常数」这一特征串计数）
            Assert.Equal(0, CountOccurrences(world, "ctx.Plan.Delivery.Duration > 0f ? ctx.Plan.Delivery.Duration : 12f"));
            Assert.Equal(0, CountOccurrences(world, "ctx.Plan.Delivery.Duration > 0f ? ctx.Plan.Delivery.Duration : 25f"));
            Assert.Equal(0, CountOccurrences(wall, "ctx.Plan.Delivery.Duration > 0f"));

            // ③ 骨墙 6~8 钳制仍只有 ClampLifetime 一处（本片不复制第二份 6/8）：
            //    Resolve 在骨墙读点故意传开区间（0 / float.MaxValue），钳制点仍是 ClampLifetime。
            Assert.Contains("BoneWallRules.ClampLifetime(requestedLife)", wall);
            Assert.Equal(3, CountOccurrences(wall, "BoneWallRules.ClampLifetime("));
            // 骨墙读点传给 Resolve 的是开区间（钳制交给 ClampLifetime，不在这里抄一份 6/8）
            Assert.Equal(1, CountOccurrences(wall, "float.MaxValue"));

            // ④ 放行表：SetCooldownOrFlag 分支体内确实有 "duration" 字面量。
            //    该 case 标签在文件里出现 3 次（ToWire / RequireSymbol / 放行表）⇒ 用**最后一个**（放行表），
            //    并以同分支里的 "cd_op" 字面量确认取对了块（否则取到词表/必需键分支就是假绿）。
            string enums = ReadSource("src/Core/SkillV2Enums.cs");
            int lastLabel = enums.LastIndexOf("case SkillPayloadKind.SetCooldownOrFlag:", StringComparison.Ordinal);
            Assert.True(lastLabel > 0, "找不到 SetCooldownOrFlag 的放行表分支");
            string branch = SourceLockKit.ExtractBracedBlockAfter(
                enums.Substring(lastLabel), "case SkillPayloadKind.SetCooldownOrFlag:", "SetCooldownOrFlag 放行表");
            Assert.Contains("\"cd_op\"", branch);
            Assert.Contains("\"duration\"", branch);
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        private static SkillDefV3 BaseDef(string skillId)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "时长载体测试技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
        }

        /// <summary>instant 技 + 一条 `set_cooldown_or_flag`（flagDuration=null ⇒ 不写 duration）。</summary>
        private static SkillDefV3 InstantDefWithFlag(string skillId, string flagDuration)
        {
            SkillDefV3 def = BaseDef(skillId);
            def.Payloads.Add(FlagPayload("w15_ore_bonus", flagDuration));
            return def;
        }

        /// <summary>instant 技 + 两条 `set_cooldown_or_flag`（各自可带 duration，用于「多块取首个」）。</summary>
        private static SkillDefV3 InstantDefWithFlags(string skillId, string first, string second)
        {
            SkillDefV3 def = BaseDef(skillId);
            var a = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            a.Params["flag"] = "w15_ore_bonus";
            if (first != null) a.Params["duration"] = first;
            def.Payloads.Add(a);

            var b = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            b.Params["flag"] = "w17_harvest";
            if (second != null) b.Params["duration"] = second;
            def.Payloads.Add(b);
            return def;
        }

        /// <summary>带投送时长的形态（persistent_zone 收 duration）+ 一条带 duration 的 flag 块。</summary>
        private static SkillDefV3 ZoneDefWithFlag(string skillId, string zoneDuration, string flagDuration)
        {
            SkillDefV3 def = BaseDef(skillId);
            def.Delivery = SkillDelivery.PersistentZone;
            def.DeliveryParams["duration"] = zoneDuration;
            def.DeliveryParams["radius"] = "4";
            def.Payloads.Add(FlagPayload("w17_harvest", flagDuration));
            return def;
        }

        private static SkillDefPayloadV3 FlagPayload(string flag, string flagDuration)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            p.Params["flag"] = flag;
            if (flagDuration != null) p.Params["duration"] = flagDuration;
            return p;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            Assert.NotNull(plan);
            return plan;
        }

        private static SkillDefLintIssue FindCode(SkillDefLintReport report, string code)
        {
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) return report.Issues[i];
            }
            return null;
        }

        private static SkillDefV3 FindDef(IReadOnlyList<SkillDefV3> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库里找不到 " + skillId);
            return null;
        }

        private static void AssertFlagDuration(IReadOnlyList<SkillDefV3> defs, string skillId, string flag, string expected)
        {
            SkillDefV3 def = FindDef(defs, skillId);
            int hits = 0;
            foreach (SkillDefPayloadV3 p in def.Payloads)
            {
                if (p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                hits++;
                string raw;
                Assert.True(p.Params.TryGetValue("flag", out raw));
                Assert.Equal(flag, raw);
                string duration;
                Assert.True(p.Params.TryGetValue("duration", out duration),
                    skillId + " 的「冷却/标记」块必须显式声明 duration（本片把它从代码兜底搬进数据）");
                Assert.Equal(expected, duration);
            }
            Assert.Equal(1, hits);
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
