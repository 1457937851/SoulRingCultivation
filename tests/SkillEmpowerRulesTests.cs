using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// W2b-5a / B4（G29 赋能状态机）xUnit 契约：
    /// 窗口口径真值表（T 到期 / N 用尽 / 先到期）/ 重施三态（refresh·extend·ignore）/ 脏值中性格 /
    /// attack_payload 旁表合成与清理 / 账本存取回收与容量 / runner 接线形状锁 / 预算计数帽。
    /// 纯核心层（零 Unity），设计 forge-editor-w2b-design.md §3.2/§3.3/§3.7。
    ///
    /// W2b-5b 命中钩子已落地：本文件的 <see cref="SkillEmpowerRuntime.TryConsume"/> 用例锁「扣次契约」，
    /// 第十三节宿主源码锁另锁「谁来调」（钩子形状 / 防递归在消费前 / 单一扣次点）。
    /// </summary>
    // 测试隔离（与 main `28057a4` 的 P0 热修同口径）：本类操作三个**跨类共享静态**——
    // SkillEmpowerRuntime（账本）/ SkillEmpowerPayloadRegistry（旁表）/ SkillCustomPlanRegistry（执行计划表），
    // 与集合外用例并行会互踩（首跑红、复跑绿）。xUnit 同一 Collection 内串行 ⇒ 消费全局静态账本/旁表的
    // 测试类统一归 "StaticRuntimeState"（SkillControlDrRuntime / SkillEmptyCastRegistry / SkillSegmentPlanRegistry
    // 三族已由 main 热修并入同一集合；本类随该口径。2026-12-11 flaky 根治批起原 "LocaleState" 集合整体并入
    // "StaticRuntimeState"（语言态与账本态同域串行，不再有跨集合竞态）⇒ 本类与全部 *LocalizationTests 同集合。
    // 已知残留（登记不修，归测试硬化批 N6）：SkillSlotRebindRulesTests 也写 SkillCustomPlanRegistry 但无 [Collection]，
    // 本类 Dispose 的 Clear() 理论上可撞它的 Register→TryGet 窗口；该表是"每类自清"的既有口径，单独立项收口。
    [Collection("StaticRuntimeState")]
    public sealed class SkillEmpowerRulesTests : IDisposable
    {
        /// <summary>测试卫生：静态账本/旁表每个用例后清场。</summary>
        public void Dispose()
        {
            SkillEmpowerPayloadRegistry.Clear();
            SkillEmpowerRuntime.ClearAll();
            SkillCustomPlanRegistry.Clear();   // 全局静态表：本类会写它（可注册性锁），用完必须清
        }

        // ============================================================================================
        // 一、配置求值（SkillEmpowerRules.Resolve）：窗口口径 + 脏值方向
        // ============================================================================================

        [Fact]
        public void Resolve_Null_NotOpenable_NoConsumption()
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(null);
            Assert.False(spec.Enabled);
            Assert.False(spec.Openable);          // 未配置 ⇒ 恒不赋能（基线位级中性的支点）
            Assert.True(spec.UnlimitedWindow);
            Assert.Equal(0, SkillEmpowerRules.BudgetTriggerCount(null));
        }

        [Fact]
        public void Resolve_DefaultEitherZeroZero_IsUnlimitedWindow()
        {
            // schema 缺省 = { Either, 0, 0, Refresh } ⇒ 窗口既不按时也不按次到期（lint 黄 empower_unlimited_window 已实装，W2b-5b）
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3());
            Assert.True(spec.Enabled);
            Assert.True(spec.Openable);
            Assert.Equal(SkillDefWindowType.Either, spec.WindowType);
            Assert.False(spec.TimeLimited);
            Assert.False(spec.CountLimited);
            Assert.True(spec.UnlimitedWindow);
            Assert.Equal(SkillDefRepeatMode.Refresh, spec.Repeat);
            Assert.False(spec.Dirty);
        }

        [Fact]
        public void Resolve_TimeMode_IgnoresCountField()
        {
            // time 模式只消费 T：N 写多少都不进窗口（也不产生 count 约束）
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time,
                WindowTime = 5f,
                WindowCount = 3
            });
            Assert.True(spec.TimeLimited);
            Assert.Equal(5f, spec.WindowTime);
            Assert.False(spec.CountLimited);
            Assert.Equal(0, spec.WindowCount);
            Assert.False(spec.UnlimitedWindow);
        }

        [Fact]
        public void Resolve_CountMode_IgnoresTimeField()
        {
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowTime = 5f,
                WindowCount = 3
            });
            Assert.False(spec.TimeLimited);
            Assert.True(spec.CountLimited);
            Assert.Equal(3, spec.WindowCount);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(-1f)]
        public void Resolve_DirtyWindowTime_RefusesToArm(float dirty)
        {
            // 脏 T 不回落 0（0 在本 schema = 不限 = 白送强度），而是**拒绝武装**（不赋能）——最保守方向
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time,
                WindowTime = dirty
            });
            Assert.True(spec.Enabled);
            Assert.True(spec.Dirty);
            Assert.False(spec.Openable);
        }

        [Fact]
        public void Resolve_NegativeCount_RefusesToArm()
        {
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = -2
            });
            Assert.True(spec.Dirty);
            Assert.False(spec.Openable);
        }

        [Fact]
        public void Resolve_DirtyFieldsOfUnconsumedMode_DoNotPoisonTheWindow()
        {
            // count 模式里一个无意义的 WindowTime=-1 / time 模式里 WindowCount=-1 都不该把好好的窗口打死
            var countMode = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 4,
                WindowTime = -1f
            });
            Assert.False(countMode.Dirty);
            Assert.True(countMode.Openable);

            var timeMode = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time,
                WindowTime = 4f,
                WindowCount = -1
            });
            Assert.False(timeMode.Dirty);
            Assert.True(timeMode.Openable);
        }

        [Fact]
        public void Resolve_OutOfRangeEnums_FallBackAndMarkDirty()
        {
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = (SkillDefWindowType)99,
                Repeat = (SkillDefRepeatMode)99,
                WindowCount = 2
            });
            Assert.Equal(SkillDefWindowType.Either, spec.WindowType);   // 回落缺省
            Assert.Equal(SkillDefRepeatMode.Refresh, spec.Repeat);
            Assert.True(spec.Dirty);
            Assert.False(spec.Openable);
        }

        [Fact]
        public void WeaponFilterOf_NullIsAny_AndOutOfRangeIsAny()
        {
            Assert.Equal(SkillDefWeaponFilter.Any, SkillEmpowerRules.WeaponFilterOf(null));
            Assert.Equal(SkillDefWeaponFilter.BowOnly,
                SkillEmpowerRules.WeaponFilterOf(new SkillDefWeaponFilterV3 { Filter = SkillDefWeaponFilter.BowOnly }));
            Assert.Equal(SkillDefWeaponFilter.Any,
                SkillEmpowerRules.WeaponFilterOf(new SkillDefWeaponFilterV3 { Filter = (SkillDefWeaponFilter)77 }));
        }

        // ============================================================================================
        // 二、窗口到期真值表：T 到期 / N 用尽 / 先到期者为准
        // ============================================================================================

        [Fact]
        public void Window_TimeMode_ExpiresExactlyAtDeadline()
        {
            SkillEmpowerState s = ArmState(SkillDefWindowType.Time, time: 10f, count: 0, now: 0f);
            Assert.True(SkillEmpowerRules.IsActive(s, 0f));
            Assert.True(SkillEmpowerRules.IsActive(s, 9.999f));
            Assert.False(SkillEmpowerRules.IsActive(s, 10f));      // 半开区间 [0, T)
            Assert.False(SkillEmpowerRules.IsActive(s, 11f));
        }

        [Fact]
        public void Window_CountMode_ExhaustsAfterExactlyNCarries()
        {
            SkillEmpowerState s = ArmState(SkillDefWindowType.Count, time: 0f, count: 2, now: 0f);

            SkillEmpowerState next;
            Assert.True(SkillEmpowerRules.Consume(s, 1f, out next));
            Assert.Equal(1, next.Remaining);
            Assert.True(SkillEmpowerRules.IsActive(next, 1f));

            SkillEmpowerState next2;
            Assert.True(SkillEmpowerRules.Consume(next, 2f, out next2));
            Assert.Equal(0, next2.Remaining);
            // 扣到 0 的**当次仍算携带**（载荷已发出），此后窗口不再活跃
            Assert.False(SkillEmpowerRules.IsActive(next2, 2f));
            Assert.True(SkillEmpowerRules.ShouldPrune(next2, 2f));
        }

        [Fact]
        public void Window_CountMode_NeverExpiresByTime()
        {
            SkillEmpowerState s = ArmState(SkillDefWindowType.Count, time: 0f, count: 3, now: 0f);
            Assert.True(SkillEmpowerRules.IsActive(s, 1e6f));      // 只数次数，不看钟
        }

        [Fact]
        public void Window_Either_FirstExpiryWins_TimeFirst()
        {
            SkillEmpowerState s = ArmState(SkillDefWindowType.Either, time: 10f, count: 5, now: 0f);
            Assert.Equal(5, s.Remaining);
            Assert.False(SkillEmpowerRules.IsActive(s, 10f));      // 时间先到 ⇒ 不活跃（次数还剩 5 也不救）
        }

        [Fact]
        public void Window_Either_FirstExpiryWins_CountFirst()
        {
            SkillEmpowerState s = ArmState(SkillDefWindowType.Either, time: 100f, count: 1, now: 0f);

            SkillEmpowerState next;
            Assert.True(SkillEmpowerRules.Consume(s, 1f, out next));
            Assert.Equal(0, next.Remaining);
            Assert.False(SkillEmpowerRules.IsActive(next, 1f));     // 次数先到 ⇒ 不活跃（时间还剩 99 秒也不救）
        }

        [Fact]
        public void Window_Unlimited_NeverExpires()
        {
            SkillEmpowerState s = ArmState(SkillDefWindowType.Either, time: 0f, count: 0, now: 0f);
            Assert.True(SkillEmpowerRules.IsActive(s, 1e9f));
            Assert.False(SkillEmpowerRules.ShouldPrune(s, 1e9f));

            SkillEmpowerState next;
            Assert.True(SkillEmpowerRules.Consume(s, 1e9f, out next));
            Assert.True(SkillEmpowerRules.IsActive(next, 1e9f));    // 纯时间/双不限窗不扣次
        }

        [Fact]
        public void Window_NaNAge_IsConservative()
        {
            SkillEmpowerState s = ArmState(SkillDefWindowType.Time, time: 10f, count: 0, now: 0f);
            Assert.False(SkillEmpowerRules.IsActive(s, float.NaN));  // 脏时钟不续命
            Assert.False(SkillEmpowerRules.IsActive(SkillEmpowerState.None, 0f));
        }

        [Fact]
        public void Consume_TimeOnlyWindow_CountsTriggersAndStopsAtCap()
        {
            // 2026-12-22 第 2 批：纯时间窗不扣 Remaining（仍为 0），但计入 Triggered；
            // 同一窗口最多触发 EmpowerBudgetCountCap（=10，与预算同源）⇒ 第 11 次起不再携带（IsActive 假）。
            SkillEmpowerState s = ArmState(SkillDefWindowType.Time, time: 10f, count: 0, now: 0f);
            Assert.Equal(0, s.Triggered);
            for (int i = 1; i <= SkillEmpowerRules.EmpowerBudgetCountCap; i++)
            {
                SkillEmpowerState next;
                Assert.True(SkillEmpowerRules.Consume(s, 1f, out next));
                Assert.Equal(0, next.Remaining);
                Assert.Equal(i, next.Triggered);
                Assert.Equal(i < SkillEmpowerRules.EmpowerBudgetCountCap, SkillEmpowerRules.IsActive(next, 1f));
                s = next;
            }
            Assert.True(SkillEmpowerRules.ShouldPrune(s, 1f));   // 达帽即耗尽，账本可回收
            SkillEmpowerState after;
            Assert.False(SkillEmpowerRules.Consume(s, 1f, out after));
            Assert.Equal(s, after);
        }

        [Fact]
        public void Consume_TimeOnlyWindow_RefreshResetsTriggerCount()
        {
            // Refresh 开新窗 ⇒ Triggered 归零；Extend 是同一窗口延续 ⇒ 累加不回退。
            SkillEmpowerState s = ArmState(SkillDefWindowType.Time, time: 10f, count: 0, now: 0f);
            SkillEmpowerState next;
            Assert.True(SkillEmpowerRules.Consume(s, 1f, out next));
            Assert.Equal(1, next.Triggered);

            var refreshSpec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 10f, Repeat = SkillDefRepeatMode.Refresh
            });
            SkillEmpowerState refreshed = SkillEmpowerRules.OnTrigger(
                next, true, refreshSpec, 2f, "CUST_X", 1, SkillDefWeaponFilter.Any, TestPlan());
            Assert.Equal(0, refreshed.Triggered);

            var extendSpec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 10f, Repeat = SkillDefRepeatMode.Extend
            });
            SkillEmpowerState extended = SkillEmpowerRules.OnTrigger(
                next, true, extendSpec, 2f, "CUST_X", 1, SkillDefWeaponFilter.Any, TestPlan());
            Assert.Equal(1, extended.Triggered);
        }

        [Fact]
        public void OnTrigger_CountWindow_ClampsRemainingToTriggerCap()
        {
            // count 窗口剩余次数在武装时钳到 EmpowerBudgetCountCap：写了 20 次也只给 10 次（与预算同帽）。
            SkillEmpowerState s = ArmState(SkillDefWindowType.Count, time: 0f, count: 20, now: 0f);
            Assert.Equal(SkillEmpowerRules.EmpowerBudgetCountCap, s.Remaining);
            Assert.Equal(SkillEmpowerRules.BudgetTriggerCount(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count, WindowCount = 20
            }), s.Remaining);
        }

        [Fact]
        public void Consume_ExpiredWindow_ReturnsFalse()
        {
            SkillEmpowerState s = ArmState(SkillDefWindowType.Time, time: 5f, count: 0, now: 0f);
            SkillEmpowerState next;
            Assert.False(SkillEmpowerRules.Consume(s, 5f, out next));
            Assert.Equal(s, next);   // 不变（不扣、不续）
        }

        // ============================================================================================
        // 三、重施三态：refresh 重置 / extend 累加 / ignore 不动（设计 §3.2 伪码 (c)）
        // ============================================================================================

        [Fact]
        public void Repeat_Refresh_ResetsTimeAndCount()
        {
            SkillEmpowerState prev = ArmState(SkillDefWindowType.Either, time: 10f, count: 5, now: 0f);
            SkillEmpowerState consumed;
            SkillEmpowerRules.Consume(prev, 1f, out consumed);      // 先扣掉一次，验证 refresh 会补回满

            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either, WindowTime = 10f, WindowCount = 5,
                Repeat = SkillDefRepeatMode.Refresh
            });
            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                consumed, true, spec, 4f, "CUST_X", 1, SkillDefWeaponFilter.Any, TestPlan());

            Assert.Equal(14f, next.ExpireAt);   // now + T（不是旧到期 + T）
            Assert.Equal(5, next.Remaining);    // 重置为 N
        }

        [Fact]
        public void Repeat_Extend_AccumulatesTimeAndCount_WhenActive()
        {
            SkillEmpowerState prev = ArmState(SkillDefWindowType.Either, time: 10f, count: 5, now: 0f);
            SkillEmpowerState consumed;
            SkillEmpowerRules.Consume(prev, 1f, out consumed);      // 剩 4

            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either, WindowTime = 10f, WindowCount = 5,
                Repeat = SkillDefRepeatMode.Extend
            });
            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                consumed, true, spec, 4f, "CUST_X", 1, SkillDefWeaponFilter.Any, TestPlan());

            Assert.Equal(20f, next.ExpireAt);   // 旧到期 10 + T 10（累加，不是 now+T=14）
            Assert.Equal(9, next.Remaining);    // 旧剩余 4 + N 5（累加）
        }

        [Fact]
        public void Repeat_Ignore_LeavesActiveWindowUntouched()
        {
            SkillEmpowerState prev = ArmState(SkillDefWindowType.Either, time: 10f, count: 5, now: 0f);
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either, WindowTime = 10f, WindowCount = 5,
                Repeat = SkillDefRepeatMode.Ignore
            });
            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                prev, true, spec, 4f, "CUST_X", 1, SkillDefWeaponFilter.Any, TestPlan());

            Assert.Equal(prev.ExpireAt, next.ExpireAt);
            Assert.Equal(prev.Remaining, next.Remaining);
            Assert.Equal(prev.TouchedAt, next.TouchedAt);   // 不重写：无意义写入也要避免
        }

        [Fact]
        public void Repeat_IgnoreOnExpiredWindow_OpensFreshWindow()
        {
            SkillEmpowerState prev = ArmState(SkillDefWindowType.Time, time: 5f, count: 0, now: 0f);
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 5f, Repeat = SkillDefRepeatMode.Ignore
            });
            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                prev, true, spec, 8f, "CUST_X", 1, SkillDefWeaponFilter.Any, TestPlan());

            Assert.True(SkillEmpowerRules.IsActive(next, 8f));
            Assert.Equal(13f, next.ExpireAt);   // 过期后按 now + T 重开
        }

        [Fact]
        public void Repeat_ExtendOnExpiredWindow_DoesNotAccumulateStaleValue()
        {
            // 与过期残值累加会得到「now 之前」的到期时刻 = 重施当场死窗（白扣费），故过期一律按 now + T 重开
            SkillEmpowerState prev = ArmState(SkillDefWindowType.Time, time: 5f, count: 0, now: 0f);
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 5f, Repeat = SkillDefRepeatMode.Extend
            });
            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                prev, true, spec, 100f, "CUST_X", 1, SkillDefWeaponFilter.Any, TestPlan());

            Assert.Equal(105f, next.ExpireAt);
            Assert.True(SkillEmpowerRules.IsActive(next, 100f));
        }

        [Fact]
        public void OnTrigger_NotOpenable_ReturnsNone()
        {
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3 { WindowTime = float.NaN, WindowType = SkillDefWindowType.Time });
            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                SkillEmpowerState.None, false, spec, 0f, "CUST_X", 1, SkillDefWeaponFilter.Any, TestPlan());
            Assert.False(next.IsDefined);
            Assert.False(SkillEmpowerRules.IsActive(next, 0f));
        }

        [Fact]
        public void OnTrigger_NaNAge_KeepsPreviousState()
        {
            SkillEmpowerState prev = ArmState(SkillDefWindowType.Time, time: 10f, count: 0, now: 0f);
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 10f, Repeat = SkillDefRepeatMode.Refresh
            });
            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                prev, true, spec, float.NaN, "CUST_X", 1, SkillDefWeaponFilter.Any, TestPlan());
            Assert.Equal(prev.ExpireAt, next.ExpireAt);   // 脏时钟不写账本
        }

        [Fact]
        public void OnTrigger_Extend_DoesNotOverflowIntoNegativeRemaining()
        {
            SkillEmpowerState prev = new SkillEmpowerState(
                true, "CUST_OVF", 1, false, 0f, true, int.MaxValue - 1, SkillDefWeaponFilter.Any, TestPlan(), 0f, 0, 0f, 1f, 0f);
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count, WindowCount = 10, Repeat = SkillDefRepeatMode.Extend
            });
            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                prev, true, spec, 1f, "CUST_X", 1, SkillDefWeaponFilter.Any, TestPlan());
            // 2026-12-22：运行期硬封 10 次（EmpowerBudgetCountCap）比饱和上限更严 ⇒ 结果钳到 10（绝不回绕成负数）。
            Assert.True(next.Remaining > 0);
            Assert.Equal(SkillEmpowerRules.EmpowerBudgetCountCap, next.Remaining);
        }

        // ============================================================================================
        // 四、预算计数帽（设计 §3.3 决策 B4：min(max(N,1), 10)）
        // ============================================================================================

        [Theory]
        [InlineData(0, 10)]    // N=0 不限 ⇒ 按帽计（不给「不限 = 无穷强度」开口）
        [InlineData(1, 1)]
        [InlineData(3, 3)]
        [InlineData(10, 10)]
        [InlineData(11, 10)]   // 超帽硬钳
        [InlineData(999, 10)]
        public void BudgetTriggerCount_MatchesDecisionFormula(int count, int expected)
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = count };
            Assert.Equal(expected, SkillEmpowerRules.BudgetTriggerCount(cfg));
        }

        [Fact]
        public void BudgetTriggerCount_TimeOnlyWindow_UsesCap()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 15f };
            Assert.Equal(SkillEmpowerRules.EmpowerBudgetCountCap, SkillEmpowerRules.BudgetTriggerCount(cfg));
        }

        [Fact]
        public void BudgetTriggerCount_CapIsTen()
        {
            Assert.Equal(10, SkillEmpowerRules.EmpowerBudgetCountCap);
        }

        // ============================================================================================
        // 五、attack_payload 旁表（加载期合成 + 施放期查表）
        // ============================================================================================

        [Fact]
        public void Register_CompilesAttackPayloadOnly_NotMainPayloads()
        {
            var def = EmpowerDef("CUST_EMP1");
            def.Payloads.Add(Heal());                                            // 主载荷（施放不发射，不该进表）
            def.Empower.AttackPayload = Debuff("stat=slow");                     // 攻击载荷（必须进表）

            var diagnostics = new List<string>();
            int applied = SkillEmpowerPayloadRegistry.Register(new[] { def }, diagnostics);

            Assert.Equal(1, applied);
            Assert.Equal(1, SkillEmpowerPayloadRegistry.Count);
            Assert.Empty(diagnostics);

            SkillPrimitivePlan plan;
            Assert.True(SkillEmpowerPayloadRegistry.TryGet("CUST_EMP1", out plan));
            Assert.NotNull(plan);
            Assert.Single(plan.Payloads);                                        // 只有攻击载荷那一块
            Assert.Equal(SkillPayloadKind.ApplyDebuff, plan.Payloads[0].Kind);
        }

        [Fact]
        public void Register_PreservesExtras_SoWeaponFilterAndModifiersStayReadable()
        {
            var def = EmpowerDef("CUST_EMP2");
            def.WeaponFilter = new SkillDefWeaponFilterV3 { Filter = SkillDefWeaponFilter.BowOnly };
            def.Empower.AttackPayload = Debuff("stat=slow");

            SkillEmpowerPayloadRegistry.Register(new[] { def }, null);

            SkillPrimitivePlan plan = SkillEmpowerPayloadRegistry.PlanOf("CUST_EMP2");
            Assert.NotNull(plan);
            // W2b-5b 靠 plan.Extras 读武器过滤 / G18 乘区：合成计划必须原样承接主定义的 Extras
            Assert.Same(def.Empower, plan.Extras.Empower);
            Assert.Equal(SkillDefWeaponFilter.BowOnly, plan.Extras.WeaponFilter.Filter);
        }

        [Fact]
        public void Register_MissingAttackPayload_NotRegistered_WithDiagnostic()
        {
            var def = EmpowerDef("CUST_EMP3");
            def.Empower.AttackPayload = null;

            var diagnostics = new List<string>();
            int applied = SkillEmpowerPayloadRegistry.Register(new[] { def }, diagnostics);

            Assert.Equal(0, applied);
            Assert.Equal(0, SkillEmpowerPayloadRegistry.Count);
            Assert.Null(SkillEmpowerPayloadRegistry.PlanOf("CUST_EMP3"));
            Assert.Contains(diagnostics, d => d.Contains("attack_payload") && d.Contains("CUST_EMP3"));
        }

        [Fact]
        public void Register_IgnoresDefinitionsThatAreNotEmpowerDelivery()
        {
            // 非 empower 投送挂了 empower 块 = 无意义配置，不得进表（不放宽消费面）
            var def = EmpowerDef("CUST_EMP4");
            def.Delivery = SkillDelivery.Instant;
            def.Empower.AttackPayload = Debuff("stat=slow");

            Assert.Equal(0, SkillEmpowerPayloadRegistry.Register(new[] { def }, null));
            Assert.Equal(0, SkillEmpowerPayloadRegistry.Count);
        }

        [Fact]
        public void Register_HonorsAcceptedSkillIds()
        {
            var a = EmpowerDef("CUST_EMP_A");
            a.Empower.AttackPayload = Debuff("stat=slow");
            var b = EmpowerDef("CUST_EMP_B");
            b.Empower.AttackPayload = Debuff("stat=slow");

            int applied = SkillEmpowerPayloadRegistry.Register(
                new[] { a, b }, null, new HashSet<string>(StringComparer.Ordinal) { "CUST_EMP_A" });

            Assert.Equal(1, applied);
            Assert.NotNull(SkillEmpowerPayloadRegistry.PlanOf("CUST_EMP_A"));
            Assert.Null(SkillEmpowerPayloadRegistry.PlanOf("CUST_EMP_B"));
        }

        [Fact]
        public void Register_DuplicateId_KeepsFirst_WithDiagnostic()
        {
            var first = EmpowerDef("CUST_EMP_DUP");
            first.Empower.AttackPayload = Debuff("stat=slow");
            var second = EmpowerDef("CUST_EMP_DUP");
            second.Empower.AttackPayload = Damage("scale=9");

            var diagnostics = new List<string>();
            SkillEmpowerPayloadRegistry.Register(new[] { first, second }, diagnostics);

            SkillPrimitivePlan plan = SkillEmpowerPayloadRegistry.PlanOf("CUST_EMP_DUP");
            Assert.NotNull(plan);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, plan.Payloads[0].Kind);   // 第一份生效
            Assert.Contains(diagnostics, d => d.Contains("重复"));
        }

        [Fact]
        public void Register_IsFullRebuild_NotAccumulation()
        {
            var a = EmpowerDef("CUST_EMP_OLD");
            a.Empower.AttackPayload = Debuff("stat=slow");
            SkillEmpowerPayloadRegistry.Register(new[] { a }, null);
            Assert.NotNull(SkillEmpowerPayloadRegistry.PlanOf("CUST_EMP_OLD"));

            var b = EmpowerDef("CUST_EMP_NEW");
            b.Empower.AttackPayload = Debuff("stat=slow");
            SkillEmpowerPayloadRegistry.Register(new[] { b }, null);

            Assert.Null(SkillEmpowerPayloadRegistry.PlanOf("CUST_EMP_OLD"));   // 旧定义删了就不能继续赋能
            Assert.NotNull(SkillEmpowerPayloadRegistry.PlanOf("CUST_EMP_NEW"));
        }

        [Fact]
        public void Register_BrokenAttackPayload_DiagnosticNotEmpty()
        {
            var def = EmpowerDef("CUST_EMP_BAD");
            var bad = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            bad.Params["stat"] = "not_a_real_debuff";     // 值域硬校验（同一条编译链）
            def.Empower.AttackPayload = bad;

            var diagnostics = new List<string>();
            int applied = SkillEmpowerPayloadRegistry.Register(new[] { def }, diagnostics);

            Assert.Equal(0, applied);
            Assert.Equal(0, SkillEmpowerPayloadRegistry.Count);
            Assert.NotEmpty(diagnostics);
        }

        [Fact]
        public void PlanOf_MissingOrEmptyId_ReturnsNull()
        {
            Assert.Null(SkillEmpowerPayloadRegistry.PlanOf("NOPE"));
            Assert.Null(SkillEmpowerPayloadRegistry.PlanOf(""));
            Assert.Null(SkillEmpowerPayloadRegistry.PlanOf(null));
        }

        // ============================================================================================
        // 六、账本（SkillEmpowerRuntime）：存取 / 扣次 / 回收 / 容量 / 清场
        // ============================================================================================

        [Fact]
        public void Arm_WritesActiveState_AndPeekReadsIt()
        {
            var def = EmpowerDef("CUST_LEDGER1");
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either, WindowTime = 30f, WindowCount = 3,
                Repeat = SkillDefRepeatMode.Refresh
            };

            Assert.True(SkillEmpowerRuntime.Arm(1001, "CUST_LEDGER1", 3, def.Empower, TestPlan(), SkillDefWeaponFilter.MeleeOnly, 10f));
            Assert.Equal(1, SkillEmpowerRuntime.Count);

            SkillEmpowerState state;
            Assert.True(SkillEmpowerRuntime.TryPeek(1001, "CUST_LEDGER1", 11f, out state));
            Assert.Equal(40f, state.ExpireAt);
            Assert.Equal(3, state.Remaining);
            Assert.Equal(3, state.Order);
            Assert.Equal(SkillDefWeaponFilter.MeleeOnly, state.WeaponFilter);
            Assert.Same(TestPlan(), state.AttackPayloadPlan);   // TestPlan 是单例（见下）
        }

        [Fact]
        public void Arm_MissingPlan_RefusesAndClearsPreviousState()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 30f };
            Assert.True(SkillEmpowerRuntime.Arm(7, "CUST_X", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.Equal(1, SkillEmpowerRuntime.Count);

            // 旁表没有计划（空赋能/编译失败/被池拒）⇒ 不武装，且旧态必须清掉（不得带旧计划继续生效）
            Assert.False(SkillEmpowerRuntime.Arm(7, "CUST_X", 1, cfg, null, SkillDefWeaponFilter.Any, 1f));
            Assert.Equal(0, SkillEmpowerRuntime.Count);
        }

        [Fact]
        public void Arm_DirtyConfig_RefusesAndClearsPreviousState()
        {
            Assert.True(SkillEmpowerRuntime.Arm(8, "CUST_D", 1,
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 5f },
                TestPlan(), SkillDefWeaponFilter.Any, 0f));

            Assert.False(SkillEmpowerRuntime.Arm(8, "CUST_D", 1,
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = float.NaN },
                TestPlan(), SkillDefWeaponFilter.Any, 1f));
            Assert.Equal(0, SkillEmpowerRuntime.Count);
        }

        [Fact]
        public void Arm_Ignore_DoesNotRewriteActiveWindow()
        {
            var cfg = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time, WindowTime = 10f, Repeat = SkillDefRepeatMode.Ignore
            };
            Assert.True(SkillEmpowerRuntime.Arm(9, "CUST_I", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.True(SkillEmpowerRuntime.Arm(9, "CUST_I", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 5f));

            SkillEmpowerState state;
            Assert.True(SkillEmpowerRuntime.TryPeek(9, "CUST_I", 5f, out state));
            Assert.Equal(10f, state.ExpireAt);   // 忽略：第二次施放不动窗口
        }

        [Fact]
        public void TryConsume_DecrementsAndPrunesAtZero()
        {
            var cfg = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count, WindowCount = 2, Repeat = SkillDefRepeatMode.Refresh
            };
            Assert.True(SkillEmpowerRuntime.Arm(42, "CUST_C", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            SkillEmpowerState consumed;
            Assert.True(SkillEmpowerRuntime.TryConsume(42, "CUST_C", 1f, out consumed));
            Assert.Equal(2, consumed.Remaining);   // 消费前快照（当次携带的仍是满次数态）
            Assert.True(SkillEmpowerRuntime.TryConsume(42, "CUST_C", 2f, out consumed));
            Assert.False(SkillEmpowerRuntime.TryConsume(42, "CUST_C", 3f, out consumed));   // 用尽
            Assert.Equal(0, SkillEmpowerRuntime.Count);                                     // 归零即回收
        }

        [Fact]
        public void TryConsume_ExpiredWindow_ReturnsFalseAndPrunes()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 5f };
            Assert.True(SkillEmpowerRuntime.Arm(43, "CUST_T", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            SkillEmpowerState consumed;
            Assert.False(SkillEmpowerRuntime.TryConsume(43, "CUST_T", 5f, out consumed));
            Assert.Equal(0, SkillEmpowerRuntime.Count);
        }

        [Fact]
        public void SnapshotActive_ReturnsOnlyLiveStatesAndPrunesDeadOnes()
        {
            var shortCfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 5f };
            var longCfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 50f };
            Assert.True(SkillEmpowerRuntime.Arm(44, "SHORT", 1, shortCfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.True(SkillEmpowerRuntime.Arm(44, "LONG", 2, longCfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.True(SkillEmpowerRuntime.Arm(45, "OTHER", 1, longCfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            var buffer = new List<SkillEmpowerState>();
            Assert.Equal(1, SkillEmpowerRuntime.SnapshotActive(44, 10f, buffer));   // 只剩 LONG
            Assert.Equal("LONG", buffer[0].SkillId);                                  // 5b 靠它回查扣次
            Assert.Equal(2, SkillEmpowerRuntime.Count);                              // SHORT 已被回收
        }

        [Fact]
        public void Prune_RemovesOnlyExpiredOfThatOwner()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 5f };
            Assert.True(SkillEmpowerRuntime.Arm(50, "A", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.True(SkillEmpowerRuntime.Arm(50, "B", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            Assert.Equal(0, SkillEmpowerRuntime.Prune(50, 1f));    // 未到期不动
            Assert.Equal(2, SkillEmpowerRuntime.Prune(50, 9f));
            Assert.Equal(0, SkillEmpowerRuntime.Count);
        }

        [Fact]
        public void ClearOwner_And_ClearAll_AreScoped()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Either };
            Assert.True(SkillEmpowerRuntime.Arm(60, "A", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.True(SkillEmpowerRuntime.Arm(61, "A", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            Assert.Equal(1, SkillEmpowerRuntime.ClearOwner(60));
            Assert.Equal(1, SkillEmpowerRuntime.Count);            // 别人的赋能态不受影响
            Assert.Equal(1, SkillEmpowerRuntime.ClearAll());
            Assert.Equal(0, SkillEmpowerRuntime.Count);
            Assert.Equal(0, SkillEmpowerRuntime.ClearAll());       // 幂等
        }

        // ---------- M3：单键移除 Remove（toggle 关闭联退 empower 窗口） ----------

        [Fact]
        public void Remove_RemovesOnlyThatKey_SameOwnerOtherSkillSurvives()
        {
            // M3-2 变异守护：实现换成 ClearOwner（清全玩家）时本条必红。
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Either };
            Assert.True(SkillEmpowerRuntime.Arm(4100, "CUST_M3_A", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.True(SkillEmpowerRuntime.Arm(4100, "CUST_M3_B", 2, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            Assert.True(SkillEmpowerRuntime.Remove(4100, "CUST_M3_A"));

            SkillEmpowerState state;
            Assert.False(SkillEmpowerRuntime.TryPeek(4100, "CUST_M3_A", 1f, out state));   // 关掉的那个走了
            Assert.True(SkillEmpowerRuntime.TryPeek(4100, "CUST_M3_B", 1f, out state));    // 同玩家其它技原样在
            Assert.Equal("CUST_M3_B", state.SkillId);
            Assert.False(SkillEmpowerRuntime.Remove(4100, "CUST_M3_A"));                  // 恰摘了这一把键
        }

        [Fact]
        public void Remove_OtherOwnerUnaffected()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Either };
            Assert.True(SkillEmpowerRuntime.Arm(4110, "CUST_M3_X", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.True(SkillEmpowerRuntime.Arm(4111, "CUST_M3_X", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            // 键 = (玩家, 技能)：同名技在别人身上不受影响
            Assert.True(SkillEmpowerRuntime.Remove(4110, "CUST_M3_X"));
            SkillEmpowerState state;
            Assert.True(SkillEmpowerRuntime.TryPeek(4111, "CUST_M3_X", 1f, out state));
            Assert.True(SkillEmpowerRuntime.Remove(4111, "CUST_M3_X"));   // 别人那条还在（还能被摘到）
            Assert.False(SkillEmpowerRuntime.TryPeek(4110, "CUST_M3_X", 1f, out state));
        }

        [Fact]
        public void Remove_MissingKey_ReturnsFalse_ThenIdempotent()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 5f };
            // 未命中：账本里没这个键 ⇒ false，且不抛
            Assert.False(SkillEmpowerRuntime.Remove(4120, "CUST_M3_NONE"));

            Assert.True(SkillEmpowerRuntime.Arm(4120, "CUST_M3_ONE", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.True(SkillEmpowerRuntime.Remove(4120, "CUST_M3_ONE"));
            // 幂等：连调第二次恒 false（关闭重入/重连重放不得报错也不得误杀）
            Assert.False(SkillEmpowerRuntime.Remove(4120, "CUST_M3_ONE"));
        }

        [Fact]
        public void Remove_EmptyOrNullSkillId_ReturnsFalse_NoChange()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Either };
            Assert.True(SkillEmpowerRuntime.Arm(4130, "CUST_M3_KEEP", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            Assert.False(SkillEmpowerRuntime.Remove(4130, ""));
            Assert.False(SkillEmpowerRuntime.Remove(4130, null));
            SkillEmpowerState state;
            Assert.True(SkillEmpowerRuntime.TryPeek(4130, "CUST_M3_KEEP", 1f, out state));   // 空 id 不得当成「全部」或「前缀」
        }

        [Fact]
        public void Remove_SnapshotActiveCountDrops()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Either };
            Assert.True(SkillEmpowerRuntime.Arm(4140, "CUST_M3_S1", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.True(SkillEmpowerRuntime.Arm(4140, "CUST_M3_S2", 2, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            var buffer = new List<SkillEmpowerState>();
            Assert.Equal(2, SkillEmpowerRuntime.SnapshotActive(4140, 1f, buffer));

            Assert.True(SkillEmpowerRuntime.Remove(4140, "CUST_M3_S2"));
            // 命中钩子看得到的那份快照同步变小（关后不再携带该技载荷）
            Assert.Equal(1, SkillEmpowerRuntime.SnapshotActive(4140, 1f, buffer));
            Assert.Equal("CUST_M3_S1", buffer[0].SkillId);
        }

        [Fact]
        public void Remove_DoesNotConsumeRemainingCharges()
        {
            // M3-4 变异守护：Remove 里误加 TryConsume ⇒ 次数窗扣到 0 会先被回收，Remove 只能返回 false，本条红。
            // 语义：关闭是「撤窗」不是「再携带一次」——不扣次、不按到期口径结算。
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = 1 };
            Assert.True(SkillEmpowerRuntime.Arm(4150, "CUST_M3_LAST", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));

            Assert.True(SkillEmpowerRuntime.Remove(4150, "CUST_M3_LAST"));

            // 再武装拿回满次数（窗口是被撤掉的，不是被消耗完的）
            Assert.True(SkillEmpowerRuntime.Arm(4150, "CUST_M3_LAST", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 1f));
            SkillEmpowerState state;
            Assert.True(SkillEmpowerRuntime.TryPeek(4150, "CUST_M3_LAST", 1f, out state));
            Assert.Equal(1, state.Remaining);
        }

        [Fact]
        public void Arm_PerOwnerCapacity_RefusesNewArmsWithoutEvictingLiveOnes()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Either };   // 双不限 = 永不过期
            for (int i = 0; i < SkillEmpowerRuntime.MaxStatesPerOwner; i++)
            {
                Assert.True(SkillEmpowerRuntime.Arm(70, "S" + i, i, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            }
            Assert.False(SkillEmpowerRuntime.Arm(70, "OVERFLOW", 99, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.Equal(SkillEmpowerRuntime.MaxStatesPerOwner, SkillEmpowerRuntime.Count);

            // 既有活跃窗口一个都不能被淘汰（拒绝新武装 > 悄悄抹掉正在生效的赋能）
            SkillEmpowerState state;
            Assert.True(SkillEmpowerRuntime.TryPeek(70, "S0", 1f, out state));

            // 刷新既有条目不受容量影响
            Assert.True(SkillEmpowerRuntime.Arm(70, "S0", 0, cfg, TestPlan(), SkillDefWeaponFilter.Any, 2f));
        }

        [Fact]
        public void Arm_ExpiredFullHouse_NewSkillArms_NoStaleCapacityBlock()
        {
            // 找茬 n1 回归：16 条 1s 窗在 now=1000 全过期后，新 id 必须能武装。
            // 宿主 runner 在调 Arm 之前已经扣费/进 CD（Arm 的 false 被静默丢弃）⇒ 这条路径不修就是「白扣费」。
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 1f };
            for (int i = 0; i < SkillEmpowerRuntime.MaxStatesPerOwner; i++)
            {
                Assert.True(SkillEmpowerRuntime.Arm(71, "EXPIRE" + i, i, cfg, TestPlan(),
                    SkillDefWeaponFilter.Any, 0f));
            }
            Assert.Equal(SkillEmpowerRuntime.MaxStatesPerOwner, SkillEmpowerRuntime.Count);

            // 一次 Arm 先按 now 回收 16 条过期 → 新技拿到窗口（不需要宿主先 TryPeek 才回收）
            Assert.True(SkillEmpowerRuntime.Arm(71, "FRESH", 99, cfg, TestPlan(),
                SkillDefWeaponFilter.Any, 1000f));
            Assert.Equal(1, SkillEmpowerRuntime.Count);
            SkillEmpowerState fresh;
            Assert.True(SkillEmpowerRuntime.TryPeek(71, "FRESH", 1000f, out fresh));
            Assert.Equal(1001f, fresh.ExpireAt);   // now+T = 1001（新窗口确实以 now 开窗）
        }

        [Fact]
        public void Arm_SixteenActive_RejectsNew_ActiveWindowsSurviveIntact()
        {
            // 真·超帽（16 条活跃）仍按 5a 拍板拒绝；账本侧不白扣费的半边：被拒的新发不写任何条目，
            // 既有 16 条一条不少、一条不被改写或扣次（宿主侧退费属修法 b，未采纳，见报告残留）。
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = 3 };
            for (int i = 0; i < SkillEmpowerRuntime.MaxStatesPerOwner; i++)
            {
                Assert.True(SkillEmpowerRuntime.Arm(72, "LIVE" + i, i, cfg, TestPlan(),
                    SkillDefWeaponFilter.Any, 0f));
            }

            Assert.False(SkillEmpowerRuntime.Arm(72, "OVERFLOW", 99, cfg, TestPlan(),
                SkillDefWeaponFilter.Any, 1f));
            Assert.Equal(SkillEmpowerRuntime.MaxStatesPerOwner, SkillEmpowerRuntime.Count);

            for (int i = 0; i < SkillEmpowerRuntime.MaxStatesPerOwner; i++)
            {
                SkillEmpowerState st;
                Assert.True(SkillEmpowerRuntime.TryPeek(72, "LIVE" + i, 1f, out st));
                Assert.Equal(3, st.Remaining);   // 拒绝新武装不淘汰、不扣次既有活跃窗口
            }
            Assert.False(SkillEmpowerRuntime.TryPeek(72, "OVERFLOW", 1f, out _));
        }

        [Fact]
        public void Arm_ClockDirty_KeepsPreviousState_AndWritesNothing()
        {
            // 找茬 n2：时钟脏是「拒武装但**保留既有窗口**」，不是「清旧态」。
            Assert.True(SkillEmpowerRuntime.Arm(73, "CLOCK", 1, CountCfg(5), TestPlan(),
                SkillDefWeaponFilter.Any, 0f));
            SkillEmpowerState before;
            Assert.True(SkillEmpowerRuntime.TryPeek(73, "CLOCK", 0f, out before));

            Assert.False(SkillEmpowerRuntime.Arm(73, "CLOCK", 1, CountCfg(5), TestPlan(),
                SkillDefWeaponFilter.Any, float.NaN));
            SkillEmpowerState after;
            Assert.True(SkillEmpowerRuntime.TryPeek(73, "CLOCK", 0f, out after));
            Assert.Equal(before.Remaining, after.Remaining);
            Assert.Equal(before.ExpireAt, after.ExpireAt);
            Assert.Equal(before.TouchedAt, after.TouchedAt);

            // 新键 + Inf 时钟：同样不写任何条目（NaN/Inf 都不污染账本）
            Assert.False(SkillEmpowerRuntime.Arm(73, "NEW_DIRTY", 2, CountCfg(5), TestPlan(),
                SkillDefWeaponFilter.Any, float.PositiveInfinity));
            Assert.Equal(1, SkillEmpowerRuntime.Count);
        }

        [Fact]
        public void Arm_GlobalCapacity_RefusesWhenAllEntriesAreLive()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Either };   // 永不过期 ⇒ 不可回收
            for (int i = 0; i < SkillEmpowerRuntime.MaxEntries; i++)
            {
                Assert.True(SkillEmpowerRuntime.Arm(10000 + i, "S", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            }
            Assert.False(SkillEmpowerRuntime.Arm(999999, "S", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.Equal(SkillEmpowerRuntime.MaxEntries, SkillEmpowerRuntime.Count);
        }

        [Fact]
        public void Arm_EmptySkillId_IsRejected()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Either };
            Assert.False(SkillEmpowerRuntime.Arm(1, "", 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.False(SkillEmpowerRuntime.Arm(1, null, 1, cfg, TestPlan(), SkillDefWeaponFilter.Any, 0f));
            Assert.Equal(0, SkillEmpowerRuntime.Count);
        }

        // ============================================================================================
        // 七、接线形状锁（源码文本，先 StripComments）
        // ============================================================================================

        [Fact]
        public void Runner_EmpowerCase_ArmsLedgerAndNeverExecutesPayloads()
        {
            string runner = Code("src", "SkillPrimitiveRunner.cs");

            int at = runner.IndexOf("case SkillDelivery.Empower:", StringComparison.Ordinal);
            Assert.True(at > 0, "runner 缺少 case SkillDelivery.Empower（不 Arm ⇒ 赋能态永不写入 ⇒ 本片全死）");
            Assert.Equal(1, CountOf(runner, "case SkillDelivery.Empower:"));

            int end = runner.IndexOf("default:", at, StringComparison.Ordinal);
            Assert.True(end > at, "empower case 之后找不到 default（分派结构被改）");
            string block = runner.Substring(at, end - at);

            Assert.Contains("SkillEmpowerRuntime.Arm(", block);
            Assert.Contains("SkillEmpowerPayloadRegistry.PlanOf(", block);
            // S5a 适配：当代 runner 的武器过滤走 SkillWeaponFilterRules.Resolve（旧 SkillEmpowerRules.WeaponFilterOf
            // 已迁单源），且旁表计划先经治理帽钳出快照实例
            Assert.Contains("SkillWeaponFilterRules.Resolve(", block);
            Assert.Contains("SkillGovernanceRuntimeClamp.ClampPlan(", block);
            // 本片硬约束：施放**不发射载荷**（载荷由 W2b-5b 的命中钩子携带）
            Assert.DoesNotContain("ExecutePayloads", block);
            // 窗口/次数/重施语义禁止在宿主这一层重写（单源在 Core）
            Assert.DoesNotContain("WindowTime", block);
            Assert.DoesNotContain("WindowCount", block);
            Assert.DoesNotContain("SkillDefRepeatMode", block);
        }

        [Fact]
        public void Runner_ExitWorld_ClearsEmpowerLedger()
        {
            string runner = Code("src", "SkillPrimitiveRunner.cs");
            string body = SourceLockKit.ExtractMethodBody(runner, "public static void ResetOnExitWorld()");
            Assert.Contains("SkillEmpowerRuntime.ClearAll()", body);
        }

        [Fact]
        public void SkillSystem_ClearsEmpowerTables_OnEmptyAndFailurePaths()
        {
            string system = Code("src", "SkillSystem.cs");
            // 旁表 1 处注册 + 2 处清空（定义库空 / 异常回落）；账本同链 2 处清空（旧计划随定义作废）
            Assert.Equal(2, CountOf(system, "SkillEmpowerPayloadRegistry.Clear();"));
            Assert.Equal(2, CountOf(system, "SkillEmpowerRuntime.ClearAll();"));
        }

        // ============================================================================================
        // 八、编译闸门正向锁（W2b-5a-pre：缺口①语法层分支 + 缺口②零主载荷放行）
        // ============================================================================================

        [Fact]
        public void DeliveryParams_Empower_AcceptsEmptyMap()
        {
            // 缺口①正向锁：empower 已登记进 per-shape 白名单，且「无必需键」（与 DeliveryRequiredKeys.ForShape
            // 的宣称同源：instant / empower / none 三者皆空集）。
            string error;
            Assert.True(SkillParamRules.TryValidateDeliveryParams(SkillDelivery.Empower, SkillParamMap.Empty, out error));
            Assert.Null(error);
            Assert.Empty(DeliveryRequiredKeys.ForShape(SkillDelivery.Empower));
        }

        [Fact]
        public void DeliveryParams_Empower_RejectsAnyParam()
        {
            // 缺口①反向锁：赋能的窗口/载荷在 empower 块里，投送阶段收到任何键都必须拒（不是静默忽略）。
            var known = new Dictionary<string, string>(StringComparer.Ordinal) { { "window", "3" } };
            string error;
            Assert.False(SkillParamRules.TryValidateDeliveryParams(SkillDelivery.Empower, MapOf(known), out error));
            Assert.Contains("delivery=empower", error);
            Assert.Contains("window", error);
            // window 是**共享**投送键（不在形态专属表里）⇒ 会越过前置归属门，落到本形态自己的空参数分支；
            // 断言这句话就等于锁住了「新分支确实在跑」，而不是被前面的白名单顺手拦掉。
            Assert.Contains("不接受任何参数", error);

            // 未知键同样拒（白名单先行，不给「写错键静默生效」留口）
            var unknown = new Dictionary<string, string>(StringComparer.Ordinal) { { "zzz", "1" } };
            Assert.False(SkillParamRules.TryValidateDeliveryParams(SkillDelivery.Empower, MapOf(unknown), out error));
            Assert.Contains("delivery=empower", error);
        }

        [Fact]
        public void EmpowerDef_ZeroMainPayloads_CompilesIntoPlan()
        {
            // 缺口②正向锁：零主载荷 + attack_payload 是 empower 的自然写法，必须能编译出主计划。
            var def = EmpowerDef("CUST_GATE_1");
            Assert.Empty(def.Payloads);
            Assert.Equal(SkillDelivery.Empower, def.Delivery);

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "empower 主计划编译失败：" + error);
            Assert.NotNull(plan);
            Assert.Empty(plan.Payloads);                                  // 施放不发射载荷（载荷在旁表）
            Assert.Equal(SkillDelivery.Empower, plan.Delivery.Kind);
            Assert.Same(def.Empower, plan.Extras.Empower);
        }

        [Fact]
        public void NonEmpowerDef_ZeroPayloads_StillRejectedByEmptyPayloadGate()
        {
            // 缺口②反向锁：放行只对 empower，其余形态的「至少一个效果块」硬门逐字不变。
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_GATE_2",
                WuhunId = "W01",
                School = "强攻",
                Name = "空载荷夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                DefVersion = 3
            };

            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillDefV3Downcast.TryCompile(def, out plan, out error));
            Assert.Contains("payloads 不能为空", error);
        }

        [Fact]
        public void EmpowerDef_PassesPoolBuildAndPlanRegistry()
        {
            // 端到端「可注册」证据：入池 Build（含 lint 门）→ 执行计划注册 → 按 id 查得到。
            // 开闸前这条链在第一步就断（TryCompile 报「delivery=empower 不是合法的 delivery」）。
            var def = EmpowerDef("CUST_GATE_REG");
            def.Empower.AttackPayload = Debuff("stat=slow");

            var built = SkillCustomGrantRegistry.Build(new[] { def });
            Assert.Empty(built.Diagnostics);
            Assert.Single(built.Plans);
            Assert.Single(built.Entries);

            SkillCustomPlanRegistry.Clear();
            try
            {
                var diagnostics = new List<string>();
                int applied = SkillCustomPlanRegistry.Register(built.Plans, null, diagnostics, built.Extras);
                Assert.Empty(diagnostics);
                Assert.Equal(1, applied);

                SkillPrimitivePlan plan;
                Assert.True(SkillCustomPlanRegistry.TryGet("CUST_GATE_REG", out plan));
                Assert.Empty(plan.Payloads);
                Assert.Equal(SkillDelivery.Empower, plan.Delivery.Kind);
            }
            finally
            {
                SkillCustomPlanRegistry.Clear();
            }
        }

        [Fact]
        public void Baseline505_HasNoEmpowerDefinition_SoPayloadTableStaysEmpty()
        {
            // 基线零漂移：现网 505 行 CSV 零 empower 定义 ⇒ 旁表 0 条、账本 0 条（开闸不影响任何既有技）。
            var defs = LoadBaselineDefs();
            Assert.Equal(505, defs.Count);
            Assert.DoesNotContain(defs, d => d != null && d.Delivery == SkillDelivery.Empower);

            var diagnostics = new List<string>();
            Assert.Equal(0, SkillEmpowerPayloadRegistry.Register(defs, diagnostics));
            Assert.Equal(0, SkillEmpowerPayloadRegistry.Count);
            Assert.Empty(diagnostics);

        }

        // ============================================================================================
        // 九、B3 武器过滤真值表（W2b-5b）：filter × Skills.SkillType ⇒ qualify
        // ============================================================================================

        [Theory]
        [InlineData(SkillDefWeaponFilter.Any, SkillEmpowerRules.WeaponSkillSwords, true)]
        [InlineData(SkillDefWeaponFilter.Any, SkillEmpowerRules.WeaponSkillAxes, true)]
        [InlineData(SkillDefWeaponFilter.Any, SkillEmpowerRules.WeaponSkillBows, true)]
        [InlineData(SkillDefWeaponFilter.Any, SkillEmpowerRules.WeaponSkillElementalMagic, true)]
        [InlineData(SkillDefWeaponFilter.Any, SkillEmpowerRules.WeaponSkillUnarmed, false)]   // 徒手不算「有武器」
        [InlineData(SkillDefWeaponFilter.Any, SkillEmpowerRules.WeaponSkillNone, false)]      // 无武器语义
        [InlineData(SkillDefWeaponFilter.BowOnly, SkillEmpowerRules.WeaponSkillBows, true)]
        [InlineData(SkillDefWeaponFilter.BowOnly, SkillEmpowerRules.WeaponSkillCrossbows, true)]
        [InlineData(SkillDefWeaponFilter.BowOnly, SkillEmpowerRules.WeaponSkillSwords, false)]
        [InlineData(SkillDefWeaponFilter.BowOnly, SkillEmpowerRules.WeaponSkillUnarmed, false)]
        [InlineData(SkillDefWeaponFilter.MeleeOnly, SkillEmpowerRules.WeaponSkillSwords, true)]
        [InlineData(SkillDefWeaponFilter.MeleeOnly, SkillEmpowerRules.WeaponSkillAxes, true)]
        [InlineData(SkillDefWeaponFilter.MeleeOnly, 12, true)]                                 // Pickaxes（设计 §2.2 列的镐）
        [InlineData(SkillDefWeaponFilter.MeleeOnly, 4, true)]                                  // Polearms（Atgeir）
        [InlineData(SkillDefWeaponFilter.MeleeOnly, 3, true)]                                  // Clubs（锤/棍）
        [InlineData(SkillDefWeaponFilter.MeleeOnly, SkillEmpowerRules.WeaponSkillBows, false)]
        [InlineData(SkillDefWeaponFilter.MeleeOnly, SkillEmpowerRules.WeaponSkillCrossbows, false)]
        [InlineData(SkillDefWeaponFilter.MeleeOnly, SkillEmpowerRules.WeaponSkillElementalMagic, false)]
        [InlineData(SkillDefWeaponFilter.MeleeOnly, SkillEmpowerRules.WeaponSkillUnarmed, false)]
        public void WeaponQualifies_TruthTable(SkillDefWeaponFilter filter, int skillType, bool expected)
        {
            Assert.Equal(expected, SkillEmpowerRules.WeaponQualifies(filter, skillType));
        }

        [Fact]
        public void WeaponQualifies_OutOfRangeEnum_TreatedAsAny()
        {
            // 读者面不接受越界枚举：回落「不过滤」（真 Any = 有武器即合格）而不是打死赋能（与 WeaponFilterOf 同口径）
            Assert.True(SkillEmpowerRules.WeaponQualifies((SkillDefWeaponFilter)77, SkillEmpowerRules.WeaponSkillSwords));
            Assert.True(SkillEmpowerRules.WeaponQualifies((SkillDefWeaponFilter)77, SkillEmpowerRules.WeaponSkillUnarmed));
        }

        [Fact]
        public void IsKnownWeaponFilter_ClosedSet_AndLintGuard()
        {
            Assert.True(SkillEmpowerRules.IsKnownWeaponFilter(SkillDefWeaponFilter.Any));
            Assert.True(SkillEmpowerRules.IsKnownWeaponFilter(SkillDefWeaponFilter.BowOnly));
            Assert.True(SkillEmpowerRules.IsKnownWeaponFilter(SkillDefWeaponFilter.MeleeOnly));
            Assert.False(SkillEmpowerRules.IsKnownWeaponFilter((SkillDefWeaponFilter)77));
        }

        // ============================================================================================
        // 十、命中消费链（W2b-5b CollectCarryHits：SnapshotActive → 过滤 → TryConsume）
        //     钩子本体在 Unity 宿主（源码锁在十三节）；本节锁纯决策层的语义。
        // ============================================================================================

        private static SkillDefEmpowerV3 CountCfg(int count)
        {
            return new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = count };
        }

        private static int Collect(int owner, float now, int skillType, List<SkillEmpowerState> carry)
        {
            return SkillEmpowerRuntime.CollectCarryHits(owner, now, skillType, 0, carry);
        }

        [Fact]
        public void CollectCarryHits_CountWindow_ConsumesOnePerHit_AndCarriesPlan()
        {
            Assert.True(SkillEmpowerRuntime.Arm(7, "CUST_HIT", 1, CountCfg(2), TestPlan(),
                SkillDefWeaponFilter.Any, 0f));
            var carry = new List<SkillEmpowerState>();

            Assert.Equal(1, Collect(7, 1f, SkillEmpowerRules.WeaponSkillSwords, carry));
            Assert.Same(TestPlan(), carry[0].AttackPayloadPlan);   // 开窗时载荷快照（不是每次查表）

            SkillEmpowerState st;
            Assert.True(SkillEmpowerRuntime.TryPeek(7, "CUST_HIT", 1f, out st));
            Assert.Equal(1, st.Remaining);                        // 命中 → 扣 1 次

            Assert.Equal(1, Collect(7, 2f, SkillEmpowerRules.WeaponSkillSwords, carry));
            Assert.False(SkillEmpowerRuntime.TryPeek(7, "CUST_HIT", 2f, out st));   // 扣到 0：条目回收
            Assert.Equal(0, Collect(7, 3f, SkillEmpowerRules.WeaponSkillSwords, carry));
        }

        [Fact]
        public void CollectCarryHits_TimeOnlyWindow_NeverConsumesCount()
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 10f };
            Assert.True(SkillEmpowerRuntime.Arm(8, "CUST_TIME", 1, cfg, TestPlan(),
                SkillDefWeaponFilter.Any, 0f));
            var carry = new List<SkillEmpowerState>();

            Assert.Equal(1, Collect(8, 1f, SkillEmpowerRules.WeaponSkillSwords, carry));
            Assert.Equal(1, Collect(8, 2f, SkillEmpowerRules.WeaponSkillSwords, carry));
            Assert.True(SkillEmpowerRuntime.TryPeek(8, "CUST_TIME", 2f, out _));   // 纯时间窗：连打两次仍在窗

            Assert.Equal(0, Collect(8, 11f, SkillEmpowerRules.WeaponSkillSwords, carry));   // 到期不携带
            Assert.Equal(0, SkillEmpowerRuntime.Count);
        }

        [Fact]
        public void CollectCarryHits_WeaponFilter_MismatchDoesNotConsume()
        {
            Assert.True(SkillEmpowerRuntime.Arm(9, "CUST_BOW", 1, CountCfg(2), TestPlan(),
                SkillDefWeaponFilter.BowOnly, 0f));
            var carry = new List<SkillEmpowerState>();

            // 近战击：不合格 ⇒ 不携带也不扣次（过滤器是触发条件，不是后悔药）
            Assert.Equal(0, Collect(9, 1f, SkillEmpowerRules.WeaponSkillSwords, carry));
            SkillEmpowerState st;
            Assert.True(SkillEmpowerRuntime.TryPeek(9, "CUST_BOW", 1f, out st));
            Assert.Equal(2, st.Remaining);

            Assert.Equal(1, Collect(9, 2f, SkillEmpowerRules.WeaponSkillBows, carry));
            Assert.Same(TestPlan(), carry[0].AttackPayloadPlan);
        }

        [Fact]
        public void CollectCarryHits_MultipleWindows_SettlesInOrderOrder()
        {
            Assert.True(SkillEmpowerRuntime.Arm(10, "CUST_B", 5, CountCfg(1), TestPlan(),
                SkillDefWeaponFilter.Any, 0f));
            Assert.True(SkillEmpowerRuntime.Arm(10, "CUST_A", 2, CountCfg(1), TestPlan(),
                SkillDefWeaponFilter.Any, 0f));
            var carry = new List<SkillEmpowerState>();

            Assert.Equal(2, Collect(10, 1f, SkillEmpowerRules.WeaponSkillSwords, carry));
            Assert.Equal("CUST_A", carry[0].SkillId);   // Order 升序（2 < 5），禁依赖字典顺序
            Assert.Equal("CUST_B", carry[1].SkillId);
        }

        [Fact]
        public void CollectCarryHits_NullCarryOrUnknownOwner_IsNeutral()
        {
            Assert.Equal(0, SkillEmpowerRuntime.CollectCarryHits(11, 0f, SkillEmpowerRules.WeaponSkillSwords, 0, null));
            Assert.Equal(0, Collect(11, 0f, SkillEmpowerRules.WeaponSkillSwords, new List<SkillEmpowerState>()));
        }

        // ============================================================================================
        // 十一、预算折入（N3 硬项：必须调 BudgetTriggerCount）
        // ============================================================================================

        private static SkillDefV3 BudgetEmpowerDef(SkillDefWindowType type, float time, int count)
        {
            var def = EmpowerDef("CUST_BUDGET_E");
            def.Empower.WindowType = type;
            def.Empower.WindowTime = time;
            def.Empower.WindowCount = count;
            def.Empower.AttackPayload = Damage("scale=1");
            return def;
        }

        private static float BudgetSingleDamage()
        {
            var control = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_BUDGET_C",
                WuhunId = "W01",
                School = "强攻",
                Name = "预算对照",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                DefVersion = 3
            };
            control.Payloads.Add(Damage("scale=1"));
            return SkillForgeBudget.Estimate(control).Damage;
        }

        [Theory]
        [InlineData(0, 10)]    // N=0 不限 ⇒ BudgetTriggerCount 给帽 10（字面式 min(max(0,1),10) 会给 1 ⇒ 必须调函数）
        [InlineData(1, 1)]
        [InlineData(3, 3)]
        [InlineData(11, 10)]   // 超帽硬钳
        public void Budget_EmpowerAttackPayload_FoldsSingleShotTimesTriggerCount(int count, int expectedTriggers)
        {
            var def = BudgetEmpowerDef(SkillDefWindowType.Count, 0f, count);
            def.Empower.AttackPayload.Params["scale"] = "2";
            float single = SkillForgeIntegralRules.CostComponentWithPayloads(def, new[] { def.Empower.AttackPayload });
            Assert.True(single > 0f, "对照单发耗分必须 >0（夹具坏了）");

            // 2026-12-22 伤害当量池：载荷 D(2) × 触发次数 合并后**只过一次免费档** ⇒ DamageEquivalentCost(2×N)。
            float cost = SkillForgeBudget.Estimate(def).EffectCost;
            Assert.Equal(76f, SkillForgeIntegralRules.DamageEquivalentCost(2f * 10f), 3);   // 10 次 = 20 当量 ⇒ 76
            Assert.Equal(SkillForgeIntegralRules.DamageEquivalentCost(2f * expectedTriggers), cost, 3);
        }

        [Fact]
        public void Budget_EmpowerTimeOnlyWindow_UsesCap()
        {
            // 2026-12-22 伤害当量池：载荷 D(1) × 帽 10 = 10 当量 ⇒ (10−1)×4 = 36 分
            //（旧口径单发 ×10 因单发 <1 吃免费档而白送 0 分）。
            var def = BudgetEmpowerDef(SkillDefWindowType.Time, 15f, 0);
            Assert.Equal(SkillForgeIntegralRules.DamageEquivalentCost(1f * SkillEmpowerRules.EmpowerBudgetCountCap),
                SkillForgeBudget.Estimate(def).Damage, 3);
            Assert.Equal(36f, SkillForgeBudget.Estimate(def).Damage, 3);
        }

        [Fact]
        public void Budget_EmpowerWithoutAttackPayload_IsBitNeutral()
        {
            var def = EmpowerDef("CUST_BUDGET_EMPTY");
            def.Empower.AttackPayload = null;
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).Damage, 3);
        }

        [Fact]
        public void Budget_SingleShotOverride_DoesNotFoldEmpowerAgain_NoRecursion()
        {
            // 递归终止锁：DamageComponentWithPayloads 内部走 override≠null ⇒ 跳过 empower 折入行。
            // 若去掉那道守卫，本用例会无限递归（栈溢出）而不是“多算一份”。
            float single = BudgetSingleDamage();
            var def = BudgetEmpowerDef(SkillDefWindowType.Count, 0f, 10);
            float overrideDamage = SkillForgeBudget.DamageComponentWithPayloads(
                def, new[] { def.Empower.AttackPayload });
            Assert.Equal(single, overrideDamage, 3);
        }

        // ============================================================================================
        // 十二、lint 新规则（W2b-5b）：旧黄码销账 + empower 两黄一红 + 武器过滤黄/值域红
        // ============================================================================================

        private static SkillDefV3 LintDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f, // C 平衡批 C3：主动定义须有代价（lint 夹具不得自带零代价红）
                SkillId = "CUST_LINT_E",
                WuhunId = "W01",
                School = "强攻",
                Name = "lint 夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                DefVersion = 3
            };
            def.Payloads.Add(Damage("scale=1"));
            return def;
        }

        [Fact]
        public void Lint_EmpowerNotWired_CodeIsGone()
        {
            string src = Code("src", "Core/SkillDefV3Lint.cs");
            Assert.DoesNotContain("empower_not_wired", src);
        }

        [Fact]
        public void Lint_EmpowerWithoutAttackPayload_Red()
        {
            var def = LintDef();
            def.Delivery = SkillDelivery.Empower;
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.REmpowerNoPayload && i.Severity == SkillDefLintSeverity.Red);

            def.Empower = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = 1 };
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.REmpowerNoPayload && i.Severity == SkillDefLintSeverity.Red);

            def.Empower.AttackPayload = Damage("scale=1");
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.REmpowerNoPayload);
        }

        [Fact]
        public void Lint_EmpowerUnlimitedWindow_Yellow_AndCountHigh_Yellow()
        {
            var def = LintDef();
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either,
                WindowTime = 0f,
                WindowCount = 0,
                AttackPayload = Damage("scale=1")
            };
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YEmpowerUnlimitedWindow && i.Severity == SkillDefLintSeverity.Yellow);

            def.Empower.WindowType = SkillDefWindowType.Count;
            def.Empower.WindowCount = SkillDefV3Lint.EmpowerCountAdvisoryMax + 1;
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YEmpowerCountHigh && i.Severity == SkillDefLintSeverity.Yellow);

            def.Empower.WindowCount = SkillDefV3Lint.EmpowerCountAdvisoryMax;
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YEmpowerCountHigh);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YEmpowerUnlimitedWindow);
            Assert.True(report.CanSave);
        }

        [Fact]
        public void Lint_WeaponFilter_NonEmpower_Yellow_ButEmpowerIsConsumed()
        {
            var def = LintDef();
            def.WeaponFilter = new SkillDefWeaponFilterV3 { Filter = SkillDefWeaponFilter.MeleeOnly };
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YWeaponFilterNotConsumed && i.Severity == SkillDefLintSeverity.Yellow);

            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 1,
                AttackPayload = Damage("scale=1")
            };
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YWeaponFilterNotConsumed);
        }

        [Fact]
        public void Lint_WeaponFilter_OutOfRangeEnum_RedWithoutThrowing()
        {
            var def = LintDef();
            def.WeaponFilter = new SkillDefWeaponFilterV3 { Filter = (SkillDefWeaponFilter)77 };

            var report = SkillDefV3Lint.LintSingle(def);   // 不得抛 ArgumentOutOfRangeException
            Assert.Contains(report.Issues,
                i => i.Code == SkillDefV3Lint.REnumInvalid && i.Field == "weapon_filter.filter"
                     && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void Lint_DisabledDefinition_ReportsNoneOfTheNewRules()
        {
            var def = LintDef();
            def.Enabled = false;
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either,
                WindowTime = 0f,
                WindowCount = 0
            };
            def.WeaponFilter = new SkillDefWeaponFilterV3 { Filter = (SkillDefWeaponFilter)77 };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.REmpowerNoPayload);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YEmpowerUnlimitedWindow);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YEmpowerCountHigh);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YWeaponFilterNotConsumed);
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.REnumInvalid && i.Field == "weapon_filter.filter");
        }

        // ============================================================================================
        // 十三、宿主接线源码锁（先 StripComments）：防递归 + 单一扣次点 + 载荷执行链
        // ============================================================================================

        [Fact]
        public void HostPatch_EmpowerHit_GuardsRecursionBeforeConsuming()
        {
            string src = Code("src", "CombatPatches.cs");
            int at = src.IndexOf("public static class PatchCombatEmpowerHit", StringComparison.Ordinal);
            Assert.True(at > 0, "CombatPatches 缺少 empower 命中钩子类（命中口径无人消费）");

            // Harmony 特性必须真的挂在这个类上（不是只写了注释/另一个类）
            int attr = src.LastIndexOf("[HarmonyPatch(typeof(Character), \"Damage\")]", at, StringComparison.Ordinal);
            Assert.True(attr > 0 && at - attr < 160, "empower 钩子类前面没有 [HarmonyPatch(typeof(Character), \"Damage\")]");

            // 锁必须从本类起点切（同文件前面还有同签名的 PatchCombatAttackScale.Postfix，直接按签名会锚错方法）
            string patchClass = src.Substring(at);
            string body = SourceLockKit.ExtractMethodBody(
                patchClass, "static void Postfix(Character __instance, HitData hit, bool __runOriginal)");

            int guard = body.IndexOf("if (SkillHitScope.IsActive) return;", StringComparison.Ordinal);
            int consumeChain = body.IndexOf("SkillEmpowerRuntime.CollectCarryHits(", StringComparison.Ordinal);
            Assert.True(guard > 0, "命中钩子缺少 `!SkillHitScope.IsActive` 防递归早退（载荷伤害会自我喂养）");
            Assert.True(consumeChain > guard, "防递归早退必须在消费链之前（先判作用域再扣次）");

            Assert.Contains("SkillEmpowerRuntime.CollectCarryHits(", body);
            Assert.Contains("(int)hit.m_skill", body);
            // 扣次只能有一处（在 Core 的 CollectCarryHits 内）；宿主不得手算次数
            Assert.DoesNotContain("TryConsume", body);
            Assert.DoesNotContain("Remaining", body);

            // 载荷执行链在同一个补丁类里（Postfix → ExecuteAttackPayload）
            Assert.Contains("SkillPayloadExecutor.ExecutePayloads(", patchClass);
            Assert.Contains("used.AttackPayloadPlan", patchClass);
        }

        [Fact]
        public void Runtime_CollectCarryHits_SingleConsumePoint_AndNoHandRolledCount()
        {
            string rt = Code("src", "Core/SkillEmpowerRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(rt, "public static int CollectCarryHits(");

            Assert.Contains("SnapshotActive(", body);
            Assert.Contains("SkillEmpowerRules.WeaponQualifies(", body);
            Assert.Equal(1, CountOf(body, "TryConsume("));
            Assert.DoesNotContain("Remaining", body);
        }

        [Fact]
        public void PayloadDamage_RunsInsideSkillHitScope_SoTheGuardCanSeeIt()
        {
            // 防递归闭环：payload 伤害必须包在 SkillHitScope 里，钩子的 IsActive 早退才真的生效。
            string exec = Code("src", "SkillPayloadExecutor.cs");
            string damageBody = SourceLockKit.ExtractMethodBody(exec, "private static int ExecuteDamage(");
            Assert.Contains("SkillHitScope.Enter()", damageBody);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        /// <summary>夹具用主计划单例（Arm 只存引用；断言用 Same 验证快照语义）。</summary>
        private static SkillPrimitivePlan s_plan;

        private static SkillPrimitivePlan TestPlan()
        {
            if (s_plan != null) return s_plan;

            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_PLAN_FIXTURE",
                WuhunId = "W01",
                School = "强攻",
                Name = "夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                DefVersion = 3
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "夹具计划编译失败：" + error);
            s_plan = plan;
            return s_plan;
        }

        private static SkillDefV3 EmpowerDef(string skillId)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f, // C 平衡批 C3：主动定义须有代价
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "赋能夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                DefVersion = 3
            };
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 1,
                Repeat = SkillDefRepeatMode.Refresh,
                AttackPayload = Debuff("stat=slow")
            };
            return def;
        }

        private static SkillDefPayloadV3 Debuff(string param)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            int eq = param.IndexOf('=');
            p.Params[param.Substring(0, eq)] = param.Substring(eq + 1);
            return p;
        }

        private static SkillDefPayloadV3 Damage(string param)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            int eq = param.IndexOf('=');
            p.Params[param.Substring(0, eq)] = param.Substring(eq + 1);
            return p;
        }

        private static SkillDefPayloadV3 Heal()
        {
            return new SkillDefPayloadV3 { Kind = SkillPayloadKind.HealResource };
        }

        private static SkillParamMap MapOf(Dictionary<string, string> dict)
        {
            return SkillParamMap.FromDictionary(new Dictionary<string, string>(dict, StringComparer.Ordinal), "");
        }

        /// <summary>现网 505 行基线定义（CSV → V2 行 → V3 定义），用于「零 empower ⇒ 零漂移」的证据面。</summary>
        private static List<SkillDefV3> LoadBaselineDefs([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            string root = Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
            string full = Path.Combine(root, "data", "active_skill_defs.csv");
            Assert.True(File.Exists(full), "找不到基线表：" + full);
            string text = new System.Text.UTF8Encoding(false).GetString(File.ReadAllBytes(full));

            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            var defs = new List<SkillDefV3>(rows.Count);
            for (int i = 0; i < rows.Count; i++) defs.Add(SkillDefV3Migrator.FromActiveRowV2(rows[i]));
            return defs;
        }

        /// <summary>按配置武装一个窗口态（走 OnTrigger 的同一条路径，禁测试里手搓状态语义）。</summary>
        private static SkillEmpowerState ArmState(SkillDefWindowType type, float time, int count, float now)
        {
            var cfg = new SkillDefEmpowerV3 { WindowType = type, WindowTime = time, WindowCount = count };
            var spec = SkillEmpowerRules.Resolve(cfg);
            return SkillEmpowerRules.OnTrigger(
                SkillEmpowerState.None, false, spec, now, "CUST_ARM", 1, SkillDefWeaponFilter.Any, TestPlan());
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        /// <summary>读取仓库源码（先剥注释：注释里出现同名串会假绿）。</summary>
        private static string Code(string folder, string file, [CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            string root = Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
            string full = Path.Combine(root, folder, file);
            Assert.True(File.Exists(full), "找不到源码：" + full);
            return SourceLockKit.StripComments(File.ReadAllText(full));
        }
    }

    /// <summary>
    /// W2b-5b lint 文案本地化：八个新键必须中英成对、非空、不是同一串、占位符数量一致，且都被 lint 引用（禁死键）。
    /// 与 G21/G24/W2b-2/W2b-3 同范式（StaticRuntimeState 串行，防 L.UseEnglish 注入残留）。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillEmpowerLocalizationTests : IDisposable
    {
        private readonly bool _origEnglish;

        public SkillEmpowerLocalizationTests()
        {
            _origEnglish = L.UseEnglish;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static readonly string[] Keys =
        {
            "forge_empower_no_payload", "forge_empower_no_payload_hint",
            "forge_empower_unlimited_window", "forge_empower_unlimited_window_hint",
            "forge_empower_count_high", "forge_empower_count_high_hint",
            "forge_weapon_filter_not_consumed", "forge_weapon_filter_not_consumed_hint"
        };

        [Fact]
        public void EveryKey_IsPaired_AndPlaceholderCountsMatch()
        {
            L.UseEnglish = false;
            var zh = new string[Keys.Length];
            for (int i = 0; i < Keys.Length; i++)
            {
                zh[i] = L.T(Keys[i]);
                Assert.NotEqual(Keys[i], zh[i]);   // 缺键会回落键名
                Assert.False(string.IsNullOrWhiteSpace(zh[i]));
            }

            L.UseEnglish = true;
            for (int i = 0; i < Keys.Length; i++)
            {
                string en = L.T(Keys[i]);
                Assert.NotEqual(Keys[i], en);
                Assert.False(string.IsNullOrWhiteSpace(en));
                Assert.NotEqual(zh[i], en);            // 真翻译，不是中英同文
                Assert.Equal(CountPlaceholder(zh[i]), CountPlaceholder(en));
            }
        }

        [Fact]
        public void EveryKey_IsUsedByTheLint_NoDeadKeys()
        {
            string src = ReadLintSource();
            foreach (string key in Keys) Assert.Contains("\"" + key + "\"", src);
        }

        private static string ReadLintSource([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            string root = Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
            string full = Path.Combine(root, "src", "Core", "SkillDefV3Lint.cs");
            Assert.True(File.Exists(full), "找不到 lint 源码：" + full);
            return SourceLockKit.StripComments(File.ReadAllText(full));
        }

        [Fact]
        public void FormattedMessages_RenderWithoutThrowing()
        {
            L.UseEnglish = false;
            Assert.Contains("weapon_filter", L.F("forge_weapon_filter_not_consumed", "melee_only"));
            Assert.Contains("21", L.F("forge_empower_count_high", 21, 20));

            L.UseEnglish = true;
            Assert.Contains("melee_only", L.F("forge_weapon_filter_not_consumed", "melee_only"));
            Assert.Contains("21", L.F("forge_empower_count_high", 21, 20));
        }

        private static int CountPlaceholder(string text)
        {
            int count = 0;
            for (int i = 0; i < text.Length; i++) if (text[i] == '{') count++;
            return count;
        }
    }
}
