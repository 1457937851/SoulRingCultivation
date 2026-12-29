using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 赋能·纯次数型冷却改口径（尘拍板）：window_type=count 的赋能技能**施放时不写 CD**，
    /// 等次数用完那一刻（扣到 0）才写完整 CD；窗口超时到期 / 被 Remove / 死亡 / 换魂 / 退世界不写 CD。
    ///
    /// 锁面：
    ///   ① Core 判据 <see cref="SkillEmpowerRules.ShouldDeferCooldownOnCast(SkillEmpowerSpec)"/>（spec + plan 级）
    ///      与 <see cref="SkillEmpowerRules.IsFinalCountConsume(SkillEmpowerState)"/> 真值表；
    ///   ② 账本管线：Arm（N 次）→ TryConsume 直到扣前剩余 1 那一下 ⇒ IsFinalCountConsume 恰在末次为真；
    ///   ③ 宿主源码锁：CastSkill 跳过写出点、耗尽写点单源 <c>SkillSystem.ApplyEmpowerExhaustCooldown</c>
    ///      （同一写点含 ApplyCooldownGroup）、三条消费路径（命中 / 地形 / 挥砍）耗尽调用、其它结束不写；
    ///   ④ 施放闸门（尘拍板 2026-12-22「次数没用完不准再次施放」）：Core 判据
    ///      <see cref="SkillEmpowerRules.IsWindowBlockingRecast(SkillEmpowerState, string, float)"/> 真值表、
    ///      两本账（命中型 + 挥砍触发变体）在次数没用完前都拦、宿主源码锁（CastSkill 里闸门位于全部扣费/写 CD 之前，
    ///      查的是同 owner+skillId、含挥砍窗口判据）、提示枚举 <see cref="SkillCastFailure.EmpowerCountPending"/>。
    /// </summary>
    // 静态面：管线用例真写 SkillEmpowerRuntime 全局账本 ⇒ 归 StaticRuntimeState 串行域
    [Collection("StaticRuntimeState")]
    public sealed class EmpowerCountCooldownTests : IDisposable
    {
        public void Dispose()
        {
            SkillEmpowerRuntime.ClearAll();
            SkillSwingTriggerRuntime.ClearAll();
            SkillEmpowerPayloadRegistry.Clear();
            SkillCustomPlanRegistry.Clear();
        }

        // ============================================================================================
        // 一、Core 判据真值表
        // ============================================================================================

        private static SkillEmpowerSpec Spec(SkillDefWindowType type, float time, int count)
        {
            return SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = type,
                WindowTime = time,
                WindowCount = count,
            });
        }

        [Fact]
        public void ShouldDeferCooldown_CountWithPositiveN_IsTrue()
        {
            Assert.True(SkillEmpowerRules.ShouldDeferCooldownOnCast(Spec(SkillDefWindowType.Count, 0f, 4)));
        }

        [Theory]
        [InlineData(SkillDefWindowType.Count, 0f, 0)]        // count 但 N=0 = 不限次数（永不到「用完」）⇒ 不推迟（否则永不进 CD）
        [InlineData(SkillDefWindowType.Time, 6f, 0)]         // 时间型照旧施放即进 CD
        [InlineData(SkillDefWindowType.Time, 6f, 4)]         // time 不看 N
        [InlineData(SkillDefWindowType.Either, 6f, 4)]       // either 双值不推迟
        [InlineData(SkillDefWindowType.Either, 0f, 4)]       // either 只有次数也不推迟（本批只落地尘拍板的「纯次数型」）
        [InlineData(SkillDefWindowType.Either, 0f, 0)]       // 双不限
        public void ShouldDeferCooldown_OtherShapes_AreFalse(SkillDefWindowType type, float time, int count)
        {
            Assert.False(SkillEmpowerRules.ShouldDeferCooldownOnCast(Spec(type, time, count)));
        }

        [Fact]
        public void ShouldDeferCooldown_NullOrDirtySpec_IsFalse()
        {
            Assert.False(SkillEmpowerRules.ShouldDeferCooldownOnCast(SkillEmpowerRules.Resolve(null)));
            // 脏值（负次数 ⇒ Dirty/Openable=false）不推迟
            Assert.False(SkillEmpowerRules.ShouldDeferCooldownOnCast(Spec(SkillDefWindowType.Count, 0f, -1)));
        }

        [Fact]
        public void ShouldDeferCooldown_PlanOverload_ReadsExtrasEmpower()
        {
            Assert.True(SkillEmpowerRules.ShouldDeferCooldownOnCast(
                Compile(EmpowerDef("CUST_CD_PLAN_COUNT", SkillDefWindowType.Count, 0f, 3))));
            Assert.False(SkillEmpowerRules.ShouldDeferCooldownOnCast(
                Compile(EmpowerDef("CUST_CD_PLAN_TIME", SkillDefWindowType.Time, 5f, 0))));
            Assert.False(SkillEmpowerRules.ShouldDeferCooldownOnCast(
                Compile(EmpowerDef("CUST_CD_PLAN_EITHER", SkillDefWindowType.Either, 5f, 3))));
            Assert.False(SkillEmpowerRules.ShouldDeferCooldownOnCast(null));
        }

        [Fact]
        public void IsFinalCountConsume_TrueWhenPreConsumeRemainingIsOneOrTriggeredReachesCap()
        {
            SkillEmpowerState none = SkillEmpowerState.None;
            Assert.False(SkillEmpowerRules.IsFinalCountConsume(none));

            // time 型窗口 state（CountLimited=false）永不视作「次数用完」
            var timeState = new SkillEmpowerState(
                true, "CUST_T", 1, true, 10f, false, 0,
                new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0),
                null, 0f, SkillBounceRules.BounceCountUnset, SkillBounceRules.BounceRadiusUnset, 1f, 0f);
            Assert.False(SkillEmpowerRules.IsFinalCountConsume(timeState));

            foreach (int remaining in new[] { 3, 2 })
            {
                var st = new SkillEmpowerState(
                    true, "CUST_C", 1, false, 0f, true, remaining,
                    new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0),
                    null, 0f, SkillBounceRules.BounceCountUnset, SkillBounceRules.BounceRadiusUnset, 1f, 0f);
                Assert.False(SkillEmpowerRules.IsFinalCountConsume(st));
            }
            var last = new SkillEmpowerState(
                true, "CUST_C", 1, false, 0f, true, 1,
                new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0),
                null, 0f, SkillBounceRules.BounceCountUnset, SkillBounceRules.BounceRadiusUnset, 1f, 0f);
            Assert.True(SkillEmpowerRules.IsFinalCountConsume(last));

            // 审核 m7：达 10 帽耗尽也算「本次扣完」——即使 Remaining 仍 > 1（either 窗 Extend 续次数才会走到）
            var atCapMinusOne = new SkillEmpowerState(
                true, "CUST_C", 1, false, 0f, true, 5,
                new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0),
                null, 0f, SkillBounceRules.BounceCountUnset, SkillBounceRules.BounceRadiusUnset, 1f, 0f, 0f,
                SkillEmpowerRules.EmpowerBudgetCountCap - 1);
            Assert.True(SkillEmpowerRules.IsFinalCountConsume(atCapMinusOne));
            var capMinusTwo = new SkillEmpowerState(
                true, "CUST_C", 1, false, 0f, true, 5,
                new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0),
                null, 0f, SkillBounceRules.BounceCountUnset, SkillBounceRules.BounceRadiusUnset, 1f, 0f, 0f,
                SkillEmpowerRules.EmpowerBudgetCountCap - 2);
            Assert.False(SkillEmpowerRules.IsFinalCountConsume(capMinusTwo));
        }

        // 审核 m7 链锁：Consume 到硬封前最后一次，扣前快照必须是 final（与 Consume 的 Triggered+1 语义闭环）
        [Fact]
        public void Rules_ConsumeReachingCap_LastPreSnapshotIsFinal_EvenWithRemainingAboveOne()
        {
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count, WindowCount = SkillEmpowerRules.EmpowerBudgetCountCap, Repeat = SkillDefRepeatMode.Refresh
            });
            SkillEmpowerState s = SkillEmpowerRules.OnTrigger(
                SkillEmpowerState.None, false, spec, 0f, "CUST_CAP_FINAL", 1, SkillDefWeaponFilter.Any,
                Compile(EmpowerDef("CUST_CAP_FINAL", SkillDefWindowType.Count, 0f, SkillEmpowerRules.EmpowerBudgetCountCap)));
            for (int i = 0; i < SkillEmpowerRules.EmpowerBudgetCountCap; i++)
            {
                SkillEmpowerState next;
                Assert.True(SkillEmpowerRules.Consume(s, 1f, out next));
                bool last = i == SkillEmpowerRules.EmpowerBudgetCountCap - 1;
                Assert.Equal(last, SkillEmpowerRules.IsFinalCountConsume(s));
                s = next;
            }
            Assert.False(SkillEmpowerRules.IsActive(s, 1f));
            SkillEmpowerState after;
            Assert.False(SkillEmpowerRules.Consume(s, 1f, out after));
        }

        // ============================================================================================
        // 二、账本管线（Arm + TryConsume 末次识别）
        // ============================================================================================

        [Fact]
        public void Pipeline_CountWindow_LastConsumeIsFlagged()
        {
            const int owner = 91701;
            const string id = "CUST_CD_PIPE";
            SkillPrimitivePlan payloadPlan = Compile(EmpowerDef(id, SkillDefWindowType.Count, 0f, 2));
            var config = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = 2 };
            var filter = new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0);

            Assert.True(SkillEmpowerRuntime.Arm(owner, id, 3, config, payloadPlan, filter, 10f));

            SkillEmpowerState used;
            Assert.True(SkillEmpowerRuntime.TryConsume(owner, id, 11f, out used));
            Assert.False(SkillEmpowerRules.IsFinalCountConsume(used));   // 扣前剩余 2
            Assert.True(SkillEmpowerRuntime.TryConsume(owner, id, 12f, out used));
            Assert.True(SkillEmpowerRules.IsFinalCountConsume(used));    // 扣前剩余 1 ⇒ 本次扣到 0
            Assert.False(SkillEmpowerRuntime.TryConsume(owner, id, 13f, out used));   // 已用尽回收
        }

        [Fact]
        public void Pipeline_SwingLedger_LastConsumeIsFlagged()
        {
            const int owner = 91702;
            const string id = "CUST_CD_SWING_PIPE";
            SkillDefEmpowerV3 config = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 1,
                TriggerPoint = "on_swing_end",
                AttackPayload = LaunchPayload(),
            };
            var swingDef = EmpowerDef(id, SkillDefWindowType.Count, 0f, 1);
            swingDef.Empower = config;
            SkillEmpowerPayloadRegistry.Clear();
            var diag = new List<string>();
            Assert.Equal(1, SkillEmpowerPayloadRegistry.Register(new[] { swingDef }, diag));
            SkillPrimitivePlan payloadPlan = SkillEmpowerPayloadRegistry.PlanOf(id);
            Assert.NotNull(payloadPlan);
            var filter = new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0);
            Assert.True(SkillSwingTriggerRuntime.Arm(owner, id, 4, config, payloadPlan, filter, 10f));

            var launches = new List<SkillEmpowerState>();
            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 11f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.True(SkillEmpowerRules.IsFinalCountConsume(launches[0]));
            Assert.Equal(0, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 12f, SkillEmpowerRules.WeaponSkillSwords, launches));
        }

        // ============================================================================================
        // 三、宿主接线源码锁（SkillSystem / 三条消费路径 / 其它结束不写）
        // ============================================================================================

        [Fact]
        public void Lock_CastSkill_SkipsCooldownForDeferPlan_AndWritesForOthers()
        {
            string body = Extract(Code("src/SkillSystem.cs"), "public static bool CastSkill(");
            Assert.Contains("bool empowerDeferCd = castOk && SkillEmpowerRules.ShouldDeferCooldownOnCast(v2Plan);", body, StringComparison.Ordinal);
            Assert.Contains("bool skipCastCooldown = toggleOnCast || empowerDeferCd;", body, StringComparison.Ordinal);
            Assert.Equal(2, CountOf(body, "if (!skipCastCooldown)"));   // 扣层分支 + 未尽层分支各一处
            int guard = body.IndexOf("if (!skipCastCooldown)", StringComparison.Ordinal);
            int writeCd = body.IndexOf("soul.SetCooldown(skill.Order, v2Plan.Cd);", StringComparison.Ordinal);
            int group = body.IndexOf("ApplyCooldownGroup(soul, v2Plan, skill.Order);", StringComparison.Ordinal);
            Assert.True(guard > 0 && writeCd > guard, "非推迟计划照旧写 CD（守卫包住既有写点）");
            Assert.True(group > guard, "非推迟计划照旧写冷却组");
            Assert.True(writeCd - guard < 400, "守卫与写 CD 紧邻（防被裁成恒真/恒假）");
        }

        [Fact]
        public void Lock_ApplyEmpowerExhaustCooldown_SingleWritePoint()
        {
            string src = Code("src/SkillSystem.cs");
            string body = Extract(src, "internal static bool ApplyEmpowerExhaustCooldown(");
            Assert.Contains("if (!SkillEmpowerRules.ShouldDeferCooldownOnCast(plan)) return false;", body, StringComparison.Ordinal);
            Assert.Contains("soul.SetCooldown(order, scaled.Cd);", body, StringComparison.Ordinal);
            Assert.Contains("ApplyCooldownGroup(soul, scaled, order);", body, StringComparison.Ordinal);
            Assert.Contains("SkillYearScalingRules.ScaleForYear(plan, EffectiveRingYear(soul, learned))", body, StringComparison.Ordinal);
            // 完整 CD 单点：禁 AfterCdr / 禁第二份算术
            Assert.DoesNotContain("SetCooldownAfterCdr", body, StringComparison.Ordinal);
            Assert.DoesNotContain("RefundSeconds", body, StringComparison.Ordinal);

            // 全仓宿主写点唯一：定义 1 处（SkillSystem）+ 三条消费路径各 1 调用
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string rel in new[]
                     {
                         "src/SkillSystem.cs", "src/CombatPatches.cs", "src/TerrainBonusPatch.cs",
                         "src/SkillSwingTriggerPatches.cs",
                     })
            {
                counts[rel] = CountOf(Code(rel), "ApplyEmpowerExhaustCooldown(");
            }
            Assert.Equal(1, counts["src/SkillSystem.cs"]);
            Assert.Equal(1, counts["src/CombatPatches.cs"]);
            Assert.Equal(1, counts["src/TerrainBonusPatch.cs"]);
            Assert.Equal(1, counts["src/SkillSwingTriggerPatches.cs"]);
        }

        [Fact]
        public void Lock_ThreeConsumePaths_WriteOnExhaustOnly()
        {
            string combat = Code("src/CombatPatches.cs");
            string hitHook = Extract(combat.Substring(combat.IndexOf("public static class PatchCombatEmpowerHit", StringComparison.Ordinal)),
                "static void Postfix(Character __instance, HitData hit, bool __runOriginal)");
            Assert.Contains("if (SkillEmpowerRules.IsFinalCountConsume(s_carry[i]))", hitHook, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.ApplyEmpowerExhaustCooldown(carrySoul, s_carry[i].Order, s_carry[i].SkillId)", hitHook, StringComparison.Ordinal);
            int consumeAt = hitHook.IndexOf("SkillEmpowerRuntime.CollectCarryHits(", StringComparison.Ordinal);
            int writeAt = hitHook.IndexOf("ApplyEmpowerExhaustCooldown(", StringComparison.Ordinal);
            Assert.True(consumeAt > 0 && writeAt > consumeAt, "耗尽写 CD 必须在扣次结果拿到之后");

            string terrainRules = Extract(Code("src/Core/TerrainBonusRules.cs"), "public static float ConsumeForTerrainHit(");
            Assert.Contains("if (exhausted != null && SkillEmpowerRules.IsFinalCountConsume(used)) exhausted.Add(used);", terrainRules, StringComparison.Ordinal);
            string terrainPatch = Extract(Code("src/TerrainBonusPatch.cs"), "internal static void Apply(HitData hit, SkillTerrainMask category)");
            Assert.Contains("if (SkillSystem.ApplyEmpowerExhaustCooldown(soul, s_exhausted[i].Order, s_exhausted[i].SkillId))", terrainPatch, StringComparison.Ordinal);

            string swing = Extract(Code("src/SkillSwingTriggerPatches.cs"),
                "static void Postfix(Attack __instance, SwingTriggerStopState __state)");
            Assert.Contains("if (SkillEmpowerRules.IsFinalCountConsume(s_stopBuffer[i]))", swing, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.ApplyEmpowerExhaustCooldown(swingSoul, s_stopBuffer[i].Order, s_stopBuffer[i].SkillId)", swing, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock_OtherEndConditions_NeverWriteCooldown()
        {
            string sys = Code("src/SkillSystem.cs");
            // 被 Remove（开关关闭联动退窗）/ 换魂清场 / 退世界：均无 ApplyEmpowerExhaustCooldown 调用
            Assert.DoesNotContain("ApplyEmpowerExhaustCooldown", Extract(sys, "private static void RemoveToggleOwnedState("), StringComparison.Ordinal);
            Assert.DoesNotContain("ApplyEmpowerExhaustCooldown", Extract(sys, "internal static void ClearSkillOwnedStateForSoulChange("), StringComparison.Ordinal);
            Assert.DoesNotContain("ApplyEmpowerExhaustCooldown", Extract(sys, "public static void ResetOnExitWorld("), StringComparison.Ordinal);
            string runner = Code("src/SkillPrimitiveRunner.cs");
            Assert.DoesNotContain("ApplyEmpowerExhaustCooldown", Extract(runner, "public static void ResetOnExitWorld("), StringComparison.Ordinal);
            // 窗口超时到期走 Core Prune/SnapshotActive（纯账本，不认识冷却）⇒ Core 账本里零写 CD 痕迹
            string rt = Code("src/Core/SkillEmpowerRuntime.cs");
            Assert.DoesNotContain("SetCooldown", rt, StringComparison.Ordinal);
            string swingRt = Code("src/Core/SkillSwingTriggerRuntime.cs");
            Assert.DoesNotContain("SetCooldown", swingRt, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 四、施放闸门：次数没用完不准再次施放（尘拍板 2026-12-22）
        // ============================================================================================

        [Fact]
        public void IsWindowBlockingRecast_CountWindowWithRemaining_IsTrue()
        {
            SkillEmpowerState st = StateOf(true, "CUST_GATE", false, 0f, true, 3);
            Assert.True(SkillEmpowerRules.IsWindowBlockingRecast(st, "CUST_GATE", 10f));
        }

        [Theory]
        [InlineData(0)]    // 次数用完（那一刻已写 CD 并由账本回收）
        [InlineData(-1)]   // 极端/脏值：≤0 一律不拦
        public void IsWindowBlockingRecast_NoRemainingLeft_IsFalse(int remaining)
        {
            SkillEmpowerState st = StateOf(true, "CUST_GATE", false, 0f, true, remaining);
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(st, "CUST_GATE", 10f));
        }

        [Fact]
        public void IsWindowBlockingRecast_DifferentSkillOrUnarmed_IsFalse()
        {
            SkillEmpowerState st = StateOf(true, "CUST_GATE", false, 0f, true, 2);
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(st, "CUST_OTHER", 10f));   // 别的技能不互相拦
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(st, "cust_gate", 10f));    // 序数语义（不折叠大小写）
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(st, "", 10f));
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(st, null, 10f));
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(SkillEmpowerState.None, "CUST_GATE", 10f));
            // 未武装但字段「看起来有次数」⇒ 仍不拦（Armed 是第一道闸）
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(
                StateOf(false, "CUST_GATE", false, 0f, true, 2), "CUST_GATE", 10f));
        }

        [Fact]
        public void IsWindowBlockingRecast_TimeOnlyWindow_IsFalse()
        {
            // 纯时间窗（CountLimited=false）没有「次数没用完」这回事 ⇒ 不拦
            SkillEmpowerState st = StateOf(true, "CUST_T", true, 20f, false, 0);
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(st, "CUST_T", 10f));
        }

        [Fact]
        public void IsWindowBlockingRecast_ExpiredWindowOrDirtyClock_IsFalse()
        {
            // 同时受时间约束（either）：时间已到期 ⇒ 不活跃 ⇒ 不拦；未到期且还剩次数 ⇒ 拦
            SkillEmpowerState st = StateOf(true, "CUST_GATE", true, 5f, true, 2);
            Assert.True(SkillEmpowerRules.IsWindowBlockingRecast(st, "CUST_GATE", 4.9f));
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(st, "CUST_GATE", 5f));
            // 脏时钟（NaN）不续命 ⇒ 不拦（IsActive 保守判不活跃）
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(st, "CUST_GATE", float.NaN));
        }

        [Fact]
        public void Pipeline_HitLedger_BlocksRecastUntilExhausted()
        {
            const int owner = 91711;
            const string id = "CUST_GATE_HIT";
            var filter = new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0);

            Assert.True(SkillEmpowerRuntime.Arm(owner, id, 1,
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = 2 },
                Compile(EmpowerDef(id, SkillDefWindowType.Count, 0f, 2)), filter, 10f));

            SkillEmpowerState st;
            Assert.True(SkillEmpowerRuntime.TryPeek(owner, id, 10f, out st));
            Assert.True(SkillEmpowerRules.IsWindowBlockingRecast(st, id, 10f));

            SkillEmpowerState used;
            Assert.True(SkillEmpowerRuntime.TryConsume(owner, id, 11f, out used));   // 剩 1：仍拦重施
            Assert.True(SkillEmpowerRuntime.TryPeek(owner, id, 11f, out st));
            Assert.True(SkillEmpowerRules.IsWindowBlockingRecast(st, id, 11f));

            Assert.True(SkillEmpowerRuntime.TryConsume(owner, id, 12f, out used));   // 用完 ⇒ 账本回收
            Assert.False(SkillEmpowerRuntime.TryPeek(owner, id, 12f, out st));
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(st, id, 12f));
        }

        [Fact]
        public void Pipeline_SwingLedger_BlocksRecastUntilExhausted()
        {
            const int owner = 91712;
            const string id = "CUST_GATE_SWING";
            var filter = new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0);
            var config = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 2,
                TriggerPoint = "on_swing_end",
                AttackPayload = LaunchPayload(),
            };
            SkillDefV3 def = EmpowerDef(id, SkillDefWindowType.Count, 0f, 2);
            def.Empower = config;
            SkillEmpowerPayloadRegistry.Clear();
            var diag = new List<string>();
            Assert.Equal(1, SkillEmpowerPayloadRegistry.Register(new[] { def }, diag));
            SkillPrimitivePlan payloadPlan = SkillEmpowerPayloadRegistry.PlanOf(id);
            Assert.NotNull(payloadPlan);
            Assert.True(SkillSwingTriggerRuntime.Arm(owner, id, 2, config, payloadPlan, filter, 10f));

            SkillEmpowerState st;
            Assert.True(SkillSwingTriggerRuntime.TryPeek(owner, id, 10f, out st));
            Assert.True(SkillEmpowerRules.IsWindowBlockingRecast(st, id, 10f));   // 挥砍变体窗口同样拦

            var launches = new List<SkillEmpowerState>();
            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 11f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.True(SkillSwingTriggerRuntime.TryPeek(owner, id, 11f, out st));
            Assert.True(SkillEmpowerRules.IsWindowBlockingRecast(st, id, 11f));   // 剩 1 次：仍拦

            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 12f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.False(SkillSwingTriggerRuntime.TryPeek(owner, id, 12f, out st));
            Assert.False(SkillEmpowerRules.IsWindowBlockingRecast(st, id, 12f));
        }

        [Fact]
        public void EmpowerCountPending_IsTailAppendedReasonWithTextAndSound()
        {
            Assert.Equal(28, (int)SkillCastFailure.EmpowerCountPending);   // 尾追加不改旧值
            Assert.Equal(27, (int)SkillCastFailure.NeedHeldWeapon);
            string text = SkillCastFailureRules.Describe(SkillCastFailure.EmpowerCountPending, null);
            Assert.Contains("赋能次数还没用完", text);
            Assert.True(SkillCastFailureRules.WantsSound(SkillCastFailure.EmpowerCountPending));
        }

        // ---------------- 宿主源码锁（CastSkill 闸门位置 / 两本账 / 零副作用） ----------------

        [Fact]
        public void Lock_CastSkill_EmpowerRecastGate_SitsBeforeAnyCostOrCooldownWrite()
        {
            string body = Extract(Code("src/SkillSystem.cs"), "public static bool CastSkill(");
            const string gateAnchor = "if (SkillEmpowerRules.ShouldDeferCooldownOnCast(v2Plan)";
            int gateAt = body.IndexOf(gateAnchor, StringComparison.Ordinal);
            Assert.True(gateAt > 0, "CastSkill 缺次数型赋能施放闸门");
            Assert.Equal(1, CountOf(body, gateAnchor));   // 唯一（防死码/双份）

            // 条件两段：① 只对纯次数型赋能生效（其它类型/非赋能零影响）② 同 owner + skillId 查账本
            string gateHead = body.Substring(gateAt, 220);
            Assert.Contains("SkillEmpowerRules.ShouldDeferCooldownOnCast(v2Plan)", gateHead, StringComparison.Ordinal);
            Assert.Contains("&& IsEmpowerCountWindowPending(player.GetInstanceID(), v2Plan.SkillId, Time.time)", gateHead, StringComparison.Ordinal);

            // 块内：统一失败反馈 + 硬拒；零副作用（不扣费/不写 CD/不扣层/不跑 Execute/不刷新窗口）
            string gateBlock = SourceLockKit.ExtractBracedBlockAfter(body.Substring(gateAt), gateAnchor, "赋能重施闸门");
            Assert.Contains("SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.EmpowerCountPending, null);", gateBlock, StringComparison.Ordinal);
            Assert.Contains("return false;", gateBlock, StringComparison.Ordinal);
            Assert.True(gateBlock.IndexOf("Report(", StringComparison.Ordinal) < gateBlock.IndexOf("return false;", StringComparison.Ordinal),
                "先报提示再 return false");
            foreach (string forbidden in new[]
                     {
                         "Spend", "SetCooldown", "Save(", "ConsumeCharge", "Execute(",
                         "PaySecondaryCosts", "RefundSpirit", "SkillEmpowerRuntime.", "SkillSwingTriggerRuntime.",
                     })
            {
                Assert.DoesNotContain(forbidden, gateBlock);
            }

            // 位置：引导同槽再按豁免之后（toggle 关闭更早），冷却门与全部扣费/扣层/写 CD/Execute 之前
            int repressAt = body.IndexOf("if (SkillCooldownGateRules.IsChannelRepress(", StringComparison.Ordinal);
            int cooldownGate = body.IndexOf("if (cooldownRemaining > 0f)", StringComparison.Ordinal);
            Assert.True(repressAt >= 0 && repressAt < gateAt, "闸门必须在引导同槽再按豁免之后（引导再按不是新施放）");
            Assert.True(gateAt < cooldownGate, "闸门必须在冷却门之前（与冷却同族、且早于全部扣费）");
            foreach (string later in new[]
                     {
                         "SkillCostRules.Resolve(v2Plan.Extras",
                         "soul.Spirit -= castCost;",
                         "SkillCastStateRuntime.ConsumeCharge(",
                         "soul.SetCooldown(skill.Order, v2Plan.Cd);",
                         "SkillPrimitiveRunner.Execute(player, soul, v2Plan, skill, out castCtx)",
                     })
            {
                int at = body.IndexOf(later, StringComparison.Ordinal);
                Assert.True(at > gateAt, "闸门必须早于：" + later);
            }
        }

        [Fact]
        public void Lock_IsEmpowerCountWindowPending_ChecksBothLedgersByOwnerAndSkillId()
        {
            string body = Extract(Code("src/SkillSystem.cs"), "private static bool IsEmpowerCountWindowPending(");
            Assert.Contains("SkillEmpowerRuntime.TryPeek(ownerId, skillId, now, out state)", body, StringComparison.Ordinal);
            Assert.Contains("SkillSwingTriggerRuntime.TryPeek(ownerId, skillId, now, out state)", body, StringComparison.Ordinal);
            // 判据单源在 Core（两本账各判一次，禁宿主自写 Remaining/CountLimited 比较）
            Assert.Equal(2, CountOf(body, "SkillEmpowerRules.IsWindowBlockingRecast(state, skillId, now)"));
            Assert.DoesNotContain(".Remaining", body, StringComparison.Ordinal);
            Assert.DoesNotContain(".CountLimited", body, StringComparison.Ordinal);
            // 纯读：不扣费/不写 CD/不改账本
            Assert.DoesNotContain("SetCooldown", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Spend", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Remove(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Arm(", body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static SkillEmpowerState StateOf(
            bool armed, string skillId, bool timeLimited, float expireAt, bool countLimited, int remaining)
        {
            return new SkillEmpowerState(
                armed, skillId, 1, timeLimited, expireAt, countLimited, remaining,
                new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0),
                null, 0f, SkillBounceRules.BounceCountUnset, SkillBounceRules.BounceRadiusUnset, 1f, 0f);
        }

        private static SkillDefPayloadV3 LaunchPayload()
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.LaunchProjectile };
            p.Params["direction"] = "auto";
            return p;
        }

        private static SkillDefV3 EmpowerDef(string id, SkillDefWindowType type, float time, int count)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f,
                Cd = 5f,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "赋能夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                DefVersion = 3,
            };
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = type,
                WindowTime = time,
                WindowCount = count,
                Repeat = SkillDefRepeatMode.Refresh,
            };
            return def;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "定义编译失败：" + error);
            Assert.NotNull(plan);
            return plan;
        }

        private static string Code(string rel)
        {
            return SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar))));
        }

        private static string Extract(string text, string signature)
        {
            string body = SourceLockKit.ExtractMethodBody(text, signature);
            Assert.NotEmpty(body);
            return body;
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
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
