using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // C32 控制递减（control_dr）：Core 规则真值表 + 本地账本 + 运行时扩展承载。
    // 口径（**阶梯曲线**，2026-12-07 DR 阶梯改造片；取代 W2b-2 的乘性 (1−ratio)^(n−1)）：
    //   · 全额档 n ≤ immune_at−2；半额档 n == immune_at−1（×1−ratio）；免控档 n ≥ immune_at（Duration=0 且宿主不 Record）。
    //   · 定档 1,1,1,1,0.5,0 = ratio 0.5 / immune_at 6（本 mod 现网 7 条阶梯定义的三数另由 F13 数据锁钉死）。
    //   · 永不免疫（immune_at ≤ 0）= 半额平台：第 1 次 1.0、第 2 次起恒为 1−ratio（不再下降，禁退回乘性）。
    //   · ratio=0（缺省）= 不递减；ratio=1 ⇒ 半额档 0（软免控，非 Immune）。
    //   · window ≤ 0 = 计数永不重置；距上次 ≤ window ⇒ 同串（n = count+1），否则 n = 1。
    // ============================================================================================
    // 测试隔离（记债板 flaky 债根治，P0）：SkillControlDrRuntime 是**跨类共享静态账本**（Clear/Record/TryPeek/Count），
    // 与同文件 SkillControlDrWiringLockTests 并行会互踩（本类填 4096 行、对面 Clear/Count ⇒ 首跑红、复跑绿）。
    // xUnit 同一 Collection 内串行 ⇒ 所有消费静态账本的测试类统一归 "StaticRuntimeState"
    // （含 SkillEmptyCastRegistry / SkillSegmentPlanRegistry 的测试类，见各文件同名注释）。
    // 2026-12-11 flaky 根治批（feat/flaky-collection-fix）起原 "LocaleState" 集合**整体并入**本集合：
    // 语言态（L.UseEnglish）与静态账本/旁表从此同域串行，跨集合竞态（desc 确定性金丝雀）一次性消除；
    // 原「一个类只能属一个集合 ⇒ *LocalizationTests 留 LocaleState」的例外随之作废。
    [Collection("StaticRuntimeState")]
    public sealed class SkillControlDrRulesTests : IDisposable
    {
        private const float BaseDur = 4f;

        public void Dispose()
        {
            SkillControlDrRuntime.Clear();
        }

        private static SkillControlDrConfig Cfg(float ratio, float window = 0f, int immuneAt = 0)
        {
            return new SkillControlDrConfig(true, ratio, window, immuneAt);
        }

        // ---------- 1. 未启用 / 空配置：位级恒等（不免疫、计数原样） ----------

        [Fact]
        public void Apply_Disabled_IsBitIdentical_AndNeverImmune()
        {
            const float baseDur = 1.2345678f;
            int baseBits = BitConverter.SingleToInt32Bits(baseDur);

            SkillControlDrDecision nullCfg = SkillControlDrRules.Apply(baseDur, null, 7, 0.1f);
            Assert.Equal(baseBits, BitConverter.SingleToInt32Bits(nullCfg.Duration));
            Assert.Equal(SkillControlDrRules.NeutralFactor, nullCfg.Factor);
            Assert.False(nullCfg.Immune);
            Assert.Equal(7, nullCfg.Count);                 // 未启用 ⇒ 计数原样（不推进）

            SkillControlDrDecision offCfg = SkillControlDrRules.Apply(baseDur, new SkillControlDrConfig(false, 0.9f, 1f, 1), 3, 0.1f);
            Assert.Equal(baseBits, BitConverter.SingleToInt32Bits(offCfg.Duration));
            Assert.Equal(3, offCfg.Count);

            // 负 count 不传播（脏入参回落 0）
            Assert.Equal(0, SkillControlDrRules.Apply(baseDur, null, -5, 0f).Count);
        }

        [Fact]
        public void ConfigOf_NullOrDisabled_ReturnsNull()
        {
            Assert.Null(SkillControlDrRules.ConfigOf(null));
            Assert.Null(SkillControlDrRules.ConfigOf(new SkillDefControlDrV3 { Enabled = false, Ratio = 0.5f }));

            SkillControlDrConfig? cfg = SkillControlDrRules.ConfigOf(
                new SkillDefControlDrV3 { Enabled = true, Ratio = 0.25f, Window = 8f, ImmuneAt = 4 });
            Assert.True(cfg.HasValue);
            Assert.True(cfg.Value.Enabled);
            Assert.Equal(0.25f, cfg.Value.Ratio);
            Assert.Equal(8f, cfg.Value.Window);
            Assert.Equal(4, cfg.Value.ImmuneAt);
        }

        // ---------- 2. 阶梯真值表：n × (ratio, immune_at) → 时长乘数 ----------

        [Theory]
        [InlineData(0.0f, 0, 1, 1.0f)]
        [InlineData(0.0f, 0, 2, 1.0f)]      // ratio=0（缺省）= 不递减（全额档恒 1）
        [InlineData(0.0f, 6, 5, 1.0f)]
        [InlineData(0.5f, 0, 1, 1.0f)]
        [InlineData(0.5f, 0, 2, 0.5f)]      // 永不免疫 ⇒ 半额平台从第 2 次起
        [InlineData(0.5f, 0, 3, 0.5f)]      // 平台不继续下降（乘性会掉到 0.25 ⇒ 乘性回流即红）
        [InlineData(0.5f, 0, 9, 0.5f)]
        [InlineData(0.25f, 0, 3, 0.75f)]    // 半额档保留 = 1 − ratio（不是 ratio 本身）
        [InlineData(1.0f, 0, 1, 1.0f)]
        [InlineData(1.0f, 0, 2, 0.0f)]      // ratio=1 ⇒ 半额档 0（软免控，非 Immune）
        [InlineData(1.0f, 0, 5, 0.0f)]
        [InlineData(0.5f, 6, 4, 1.0f)]      // 阶梯：immune_at=6 时第 4 次仍全额
        public void Apply_TruthTable_StepFactor(float ratio, int immuneAt, int n, float expectedFactor)
        {
            // count = n−1 且窗口内（window=0 永不重置）⇒ 本次即第 n 次
            SkillControlDrDecision d = SkillControlDrRules.Apply(BaseDur, Cfg(ratio, 0f, immuneAt), n - 1, 1f);

            Assert.False(d.Immune);
            Assert.Equal(n, d.Count);
            Assert.Equal(expectedFactor, d.Factor, 6);
            Assert.Equal(BaseDur * expectedFactor, d.Duration, 5);
            Assert.False(d.AnyDirty);
        }

        [Fact]
        public void Apply_FirstHit_IsBitIdentical_ToPassiveDuration()
        {
            const float baseDur = 0.73333335f;
            SkillControlDrDecision d = SkillControlDrRules.Apply(baseDur, Cfg(0.5f, 6f, 3), 0, float.PositiveInfinity);
            Assert.Equal(1, d.Count);
            Assert.Equal(BitConverter.SingleToInt32Bits(baseDur), BitConverter.SingleToInt32Bits(d.Duration));
        }

        // ---------- 3. 免疫表：n ≥ immune_at（前一次 = 半额档） ----------

        [Theory]
        [InlineData(1, 1, true, 0f)]      // immune_at=1 ⇒ 首次即免（设计 §5.7）
        [InlineData(1, 2, false, 0.5f)]   // 半额档 = 免疫前一次
        [InlineData(2, 2, true, 0f)]
        [InlineData(2, 3, false, 0.5f)]   // 半额档
        [InlineData(3, 3, true, 0f)]
        [InlineData(3, 4, false, 0.5f)]   // 半额档（immune_at−1 = 3）
        [InlineData(2, 4, false, 1.0f)]   // 全额档（n ≤ immune_at−2 = 2）
        [InlineData(9, 0, false, 0.5f)]   // 0 = 永不免疫 ⇒ 半额平台（与乘性的 1/256 不同）
        public void Apply_TruthTable_ImmuneAt(int n, int immuneAt, bool expectedImmune, float expectedFactor)
        {
            SkillControlDrDecision d = SkillControlDrRules.Apply(BaseDur, Cfg(0.5f, 0f, immuneAt), n - 1, 1f);

            Assert.Equal(expectedImmune, d.Immune);
            Assert.Equal(n, d.Count);
            Assert.Equal(expectedFactor, d.Factor, 6);
            if (expectedImmune)
            {
                Assert.Equal(0f, d.Duration);   // 免控 ⇒ 不施加
            }
            else
            {
                Assert.Equal(BaseDur * expectedFactor, d.Duration, 5);
            }
        }

        // ---------- 3b. 定档端到端：1, 1, 1, 1, 0.5, 0（ratio 0.5 / window 3 / immune_at 6） ----------

        [Fact]
        public void Apply_Ladder_ImmuneAt6_ChainedHits_Are_1_1_1_1_Half_0()
        {
            var cfg = Cfg(0.5f, 3f, 6);
            float[] expectedDuration = { BaseDur, BaseDur, BaseDur, BaseDur, BaseDur * 0.5f, 0f };
            float[] expectedFactor = { 1f, 1f, 1f, 1f, 0.5f, 0f };

            int count = 0;
            for (int i = 0; i < expectedDuration.Length; i++)
            {
                SkillControlDrDecision d = SkillControlDrRules.Apply(BaseDur, cfg, count, 0.5f);   // 串内 0.5s ≪ window 3s
                Assert.Equal(i + 1, d.Count);
                Assert.Equal(expectedFactor[i], d.Factor, 6);
                Assert.Equal(expectedDuration[i], d.Duration, 5);
                Assert.Equal(i == expectedDuration.Length - 1, d.Immune);
                if (d.Immune) continue;   // 宿主口径：免控不施加、不写账本（count 因此停在 5）
                count = d.Count;
            }
        }

        [Fact]
        public void Apply_Ladder_Window3_BoundaryKeepsChain_OverrunResetsToFirstHit()
        {
            var cfg = Cfg(0.5f, 3f, 6);

            // 恰 3.0s（= window，含边界）⇒ 同串 ⇒ 阶梯继续：第 5 次 = 半额档
            SkillControlDrDecision atBoundary = SkillControlDrRules.Apply(BaseDur, cfg, 4, 3f);
            Assert.Equal(5, atBoundary.Count);
            Assert.Equal(0.5f, atBoundary.Factor, 6);

            // 3.001s ⇒ 超窗口 ⇒ 计数归零、本次按第 1 次算 ⇒ 满时长（位级恒等）
            SkillControlDrDecision overrun = SkillControlDrRules.Apply(BaseDur, cfg, 4, 3.001f);
            Assert.Equal(1, overrun.Count);
            Assert.Equal(1f, overrun.Factor);
            Assert.Equal(BitConverter.SingleToInt32Bits(BaseDur), BitConverter.SingleToInt32Bits(overrun.Duration));

            // 归零后重新爬阶梯：第 1~4 次全全额，第 5 次才减半
            Assert.Equal(1f, SkillControlDrRules.Apply(BaseDur, cfg, 0, 1f).Factor);
            Assert.Equal(1f, SkillControlDrRules.Apply(BaseDur, cfg, 3, 1f).Factor);
            Assert.Equal(0.5f, SkillControlDrRules.Apply(BaseDur, cfg, 4, 1f).Factor);
        }

        [Fact]
        public void Apply_Immune_CountStillReported_ButHostMustNotRecord()
        {
            // 免控时规则仍报 n（诊断用）；宿主按设计「免控 ⇒ continue」不写账本 ⇒ 下一发仍停在同一 n（恒免控）
            SkillControlDrDecision first = SkillControlDrRules.Apply(BaseDur, Cfg(0.5f, 0f, 2), 1, 1f);
            Assert.True(first.Immune);
            Assert.Equal(2, first.Count);
            SkillControlDrDecision again = SkillControlDrRules.Apply(BaseDur, Cfg(0.5f, 0f, 2), first.Count, 1f);
            Assert.True(again.Immune);
            Assert.Equal(3, again.Count);       // n 继续增长但恒 ≥ immune_at ⇒ 仍然免控
        }

        // ---------- 4. 窗口：过期归零 / 0 = 永不重置 ----------

        [Theory]
        [InlineData(5f, 5f, 4)]       // 恰在窗口边界（≤）= 同串
        [InlineData(5f, 5.0001f, 1)]  // 超出 = 归零重算
        [InlineData(5f, 0f, 4)]
        [InlineData(5f, float.PositiveInfinity, 1)]  // 很久以前 ⇒ 归零
        [InlineData(0f, 99999f, 4)]   // window=0 = 永不重置
        [InlineData(-1f, 99999f, 4)]  // 负窗口按 0（脏值 → 不重置）
        public void Apply_TruthTable_WindowReset(float window, float elapsed, int expectedCount)
        {
            SkillControlDrDecision d = SkillControlDrRules.Apply(BaseDur, Cfg(0.5f, window), 3, elapsed);
            Assert.Equal(expectedCount, d.Count);
        }

        [Fact]
        public void Apply_WindowExpired_ResetsFactorToNeutral()
        {
            // 计数虽到 5，但窗口已过 ⇒ 本次按第 1 次算 ⇒ 乘数位级 1.0f
            SkillControlDrDecision d = SkillControlDrRules.Apply(BaseDur, Cfg(0.5f, 5f), 5, 5.5f);
            Assert.Equal(1, d.Count);
            Assert.Equal(1f, d.Factor);
            Assert.Equal(BitConverter.SingleToInt32Bits(BaseDur), BitConverter.SingleToInt32Bits(d.Duration));
        }

        // ---------- 5. 脏值：回落中性 + 标记（方向保守，禁 NaN/负时长） ----------

        [Fact]
        public void Apply_DirtyRatio_FallsBackToNoDecay_WithFlag()
        {
            SkillControlDrDecision nan = SkillControlDrRules.Apply(BaseDur, Cfg(float.NaN), 4, 1f);
            Assert.True(nan.RatioDirty);
            Assert.Equal(1f, nan.Factor);
            Assert.Equal(BaseDur, nan.Duration);
            Assert.Equal(5, nan.Count);          // 计数照常推进（脏值只影响乘数）

            SkillControlDrDecision inf = SkillControlDrRules.Apply(BaseDur, Cfg(float.PositiveInfinity), 2, 1f);
            Assert.True(inf.RatioDirty);
            Assert.Equal(1f, inf.Factor);
            Assert.False(float.IsNaN(inf.Duration));
        }

        [Theory]
        [InlineData(-0.5f, true, 1.0f)]    // 负 ⇒ 钳 0 = 不递减（越界另由 lint CheckRange 红）
        [InlineData(2.0f, true, 0.0f)]     // >1 ⇒ 钳 1 ⇒ 第 2 次起 0
        public void Apply_OutOfRangeRatio_ClampedWithFlag(float ratio, bool expectClamped, float expectedFactor)
        {
            SkillControlDrDecision d = SkillControlDrRules.Apply(BaseDur, Cfg(ratio), 1, 1f);
            Assert.Equal(expectClamped, d.RatioClamped);
            Assert.False(d.RatioDirty);
            Assert.Equal(expectedFactor, d.Factor, 6);
            Assert.True(d.Duration >= 0f);
        }

        [Fact]
        public void Apply_DirtyWindowAndImmuneAt_FallBackConservatively()
        {
            SkillControlDrDecision windowNan = SkillControlDrRules.Apply(BaseDur, Cfg(0.5f, float.NaN), 3, 1e9f);
            Assert.True(windowNan.WindowDirty);
            Assert.Equal(4, windowNan.Count);   // NaN 窗口 ⇒ 不重置（按窗口内）

            SkillControlDrDecision immuneNeg = SkillControlDrRules.Apply(BaseDur, Cfg(0.5f, 0f, -2), 100, 1f);
            Assert.True(immuneNeg.ImmuneAtDirty);
            Assert.False(immuneNeg.Immune);     // 负 immune_at ⇒ 永不免疫

            SkillControlDrDecision elapsedNan = SkillControlDrRules.Apply(BaseDur, Cfg(0.5f, 5f), 2, float.NaN);
            Assert.Equal(3, elapsedNan.Count);  // 脏时钟按窗口内（反滥用方向保守）
        }

        [Fact]
        public void Apply_CountIsCapped()
        {
            SkillControlDrDecision d = SkillControlDrRules.Apply(BaseDur, Cfg(0.5f), SkillControlDrRules.MaxCount + 100, 1f);
            Assert.Equal(SkillControlDrRules.MaxCount, d.Count);
            Assert.True(d.Duration >= 0f);
            Assert.False(float.IsNaN(d.Duration));
        }

        // ---------- 6. 控制种类闭集 ----------

        [Theory]
        [InlineData(SkillDebuffKind.Stun, true)]
        [InlineData(SkillDebuffKind.Taunt, true)]
        [InlineData(SkillDebuffKind.Slow, true)]
        [InlineData(SkillDebuffKind.AttackSlow, true)]
        [InlineData(SkillDebuffKind.Vulnerable, false)]
        [InlineData(SkillDebuffKind.Dot, false)]
        public void IsControlKind_ClosedSet(SkillDebuffKind kind, bool expected)
        {
            Assert.Equal(expected, SkillControlDrRules.IsControlKind(kind));
        }

        [Fact]
        public void IsControlKind_UnknownEnumValue_IsNotControl()
        {
            Assert.False(SkillControlDrRules.IsControlKind((SkillDebuffKind)99));
        }

        // ---------- 7. 账本：键归一 / 读写 / 清空 / 回收 / 容量 ----------

        private static SkillControlDrRuntime.Key K(string skill = "W01_A01", SkillDebuffKind kind = SkillDebuffKind.Stun,
            long user = 1L, uint id = 42u, int inst = 7)
        {
            return new SkillControlDrRuntime.Key(user, id, inst, kind, skill);
        }

        [Fact]
        public void Ledger_RecordPeekClear_Roundtrip()
        {
            SkillControlDrRuntime.Clear();
            Assert.False(SkillControlDrRuntime.TryPeek(K(), out int c0, out float t0));
            Assert.Equal(0, c0);

            Assert.False(SkillControlDrRuntime.Record(K(), 3, 12.5f));
            Assert.True(SkillControlDrRuntime.TryPeek(K(), out int c1, out float t1));
            Assert.Equal(3, c1);
            Assert.Equal(12.5f, t1);
            Assert.Equal(1, SkillControlDrRuntime.Count);

            Assert.Equal(1, SkillControlDrRuntime.Clear());
            Assert.Equal(0, SkillControlDrRuntime.Count);
            Assert.False(SkillControlDrRuntime.TryPeek(K(), out _, out _));
        }

        [Fact]
        public void Ledger_KeyNormalization_TrimsAndLowercases_SkillId()
        {
            SkillControlDrRuntime.Clear();
            SkillControlDrRuntime.Record(K("  W01_A01 "), 2, 1f);
            Assert.True(SkillControlDrRuntime.TryPeek(K("w01_a01"), out int c, out _));
            Assert.Equal(2, c);
            Assert.Equal(K("w01_a01"), K(" W01_A01 "));
        }

        [Fact]
        public void Ledger_KeyDistinguishes_TargetKindAndSkill()
        {
            SkillControlDrRuntime.Clear();
            SkillControlDrRuntime.Record(K("W01_A01", SkillDebuffKind.Stun), 1, 1f);

            Assert.False(SkillControlDrRuntime.TryPeek(K("W01_A01", SkillDebuffKind.Taunt), out _, out _));
            Assert.False(SkillControlDrRuntime.TryPeek(K("W01_A02", SkillDebuffKind.Stun), out _, out _));
            Assert.False(SkillControlDrRuntime.TryPeek(K("W01_A01", SkillDebuffKind.Stun, user: 2L), out _, out _));
            Assert.False(SkillControlDrRuntime.TryPeek(K("W01_A01", SkillDebuffKind.Stun, id: 43u), out _, out _));
            Assert.False(SkillControlDrRuntime.TryPeek(K("W01_A01", SkillDebuffKind.Stun, inst: 8), out _, out _)); // 实例 id 兜底位参与区分
            Assert.True(SkillControlDrRuntime.TryPeek(K("W01_A01", SkillDebuffKind.Stun), out _, out _));
        }

        [Fact]
        public void Ledger_Record_OverwritesSameKey()
        {
            SkillControlDrRuntime.Clear();
            SkillControlDrRuntime.Record(K(), 1, 1f);
            SkillControlDrRuntime.Record(K(), 2, 2f);
            Assert.Equal(1, SkillControlDrRuntime.Count);
            Assert.True(SkillControlDrRuntime.TryPeek(K(), out int c, out float t));
            Assert.Equal(2, c);
            Assert.Equal(2f, t);
        }

        [Fact]
        public void Ledger_PruneExpired_RemovesStaleEntries()
        {
            SkillControlDrRuntime.Clear();
            SkillControlDrRuntime.Record(K(skill: "A"), 1, 0f);
            SkillControlDrRuntime.Record(K(skill: "B"), 1, 500f);

            Assert.Equal(1, SkillControlDrRuntime.PruneExpired(700f, SkillControlDrRuntime.MaxIdleSeconds)); // A 已陈旧
            Assert.Equal(1, SkillControlDrRuntime.Count);
            Assert.False(SkillControlDrRuntime.TryPeek(K(skill: "A"), out _, out _));
            Assert.True(SkillControlDrRuntime.TryPeek(K(skill: "B"), out _, out _));
        }

        [Fact]
        public void Ledger_Capacity_PrunesStaleFirst_ThenClearsWholeTable()
        {
            SkillControlDrRuntime.Clear();
            // 填满上限（同一时刻）⇒ 清陈旧无效 ⇒ 整表清空兜底
            for (int i = 0; i < SkillControlDrRuntime.MaxEntries; i++)
            {
                Assert.False(SkillControlDrRuntime.Record(K(skill: "S" + i), 1, 100f));
            }
            Assert.Equal(SkillControlDrRuntime.MaxEntries, SkillControlDrRuntime.Count);

            bool capacityReset = SkillControlDrRuntime.Record(K(skill: "NEW"), 1, 100f);
            Assert.True(capacityReset);
            Assert.Equal(1, SkillControlDrRuntime.Count);

            // 满表 + 全部陈旧 ⇒ 先清陈旧就够，不触发整表清空
            SkillControlDrRuntime.Clear();
            for (int i = 0; i < SkillControlDrRuntime.MaxEntries; i++)
            {
                SkillControlDrRuntime.Record(K(skill: "T" + i), 1, 0f);
            }
            bool afterPrune = SkillControlDrRuntime.Record(
                K(skill: "LATE"), 1, SkillControlDrRuntime.MaxIdleSeconds + 1f);
            Assert.False(afterPrune);
            Assert.Equal(1, SkillControlDrRuntime.Count);
            SkillControlDrRuntime.Clear();
        }

        // ---------- 8. 运行时扩展承载（extras 是 def → 运行时的唯一通路） ----------

        [Fact]
        public void Extras_Capture_CarriesControlDr_AndMarksNonDefault()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_DR_EXTRAS", DmgScale = 1f };
            SkillRuntimeExtras plain = SkillRuntimeExtras.Capture(def);
            Assert.Null(plain.ControlDr);
            Assert.True(plain.IsDefault);

            def.ControlDr = new SkillDefControlDrV3 { Enabled = true, Ratio = 0.4f, Window = 6f, ImmuneAt = 3 };
            SkillRuntimeExtras captured = SkillRuntimeExtras.Capture(def);
            Assert.Same(def.ControlDr, captured.ControlDr);   // 引用承接（def 是唯一真源）
            Assert.False(captured.IsDefault);                 // 键存在即扩展字段（同 FinisherWindow/ComboWindow）
            Assert.True(SkillControlDrRules.ConfigOf(captured.ControlDr).HasValue);
        }
    }

    // ============================================================================================
    // W2b-2 接线锁：源码字面量 + 顺序锚（先剔注释再断言；注释满足锁 = 假绿）。
    // 变异自证口径见交付报告：删乘/免控不跳/窗口不归零/账本不清 四条变异各自会打红哪一条锁。
    // ============================================================================================
    // 测试隔离（同上）：本类除源码锁外，还有一条行为锁直接 Clear/Count SkillControlDrRuntime
    //（Executor_Guard 未启用不建账本），必须与 SkillControlDrRulesTests 串行；统一归 "StaticRuntimeState"。
    [Collection("StaticRuntimeState")]
    public sealed class SkillControlDrWiringLockTests
    {
        private const string ExecutorFile = "SkillPayloadExecutor.cs";
        private const string SkillSystemFile = "SkillSystem.cs";
        private const string RulesFile = "SkillControlDrRules.cs";
        private const string RuntimeFile = "SkillControlDrRuntime.cs";
        private const string LintFile = "SkillDefV3Lint.cs";

        [Fact]
        public void Executor_DrApply_SitsAfterPassiveMultiplier_AndInsidePerTargetLoop()
        {
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(ReadSource("src", ExecutorFile)),
                "private static int ExecuteApplyDebuff(");

            // 顺序钉死（设计 §5.2）：baseDur × 被动乘区（原表达式一字不改）→ 逐目标 × DR
            const string passive = "float dur = baseDur * Mathf.Max(0.1f, ctx.ControlDurationMultiplier);";
            Assert.Contains(passive, body);
            int passiveAt = body.IndexOf(passive, StringComparison.Ordinal);
            int applyAt = body.IndexOf("SkillControlDrRules.Apply(", StringComparison.Ordinal);
            Assert.True(applyAt > passiveAt, "DR 必须在被动乘区之后算（顺序锁）");

            // R3a2：`immune_window` 机制已删 ⇒ 「免疫跳过的不进 DR 计数」这道前置门整段不存在，
            // DR 现在是敌对门之后的第一道判定（顺序锁退化为 passive → DR）。
            Assert.DoesNotContain("TryEnterImmuneWindow(", body);

            // 逐目标循环内（for 头在 DR 之前）
            int loopAt = body.IndexOf("for (int i = 0; i < targets.Count; i++)", StringComparison.Ordinal);
            Assert.True(loopAt >= 0 && loopAt < applyAt, "DR 必须落在逐目标循环内");

            // 规则调用只一处（禁第二份调用/双份乘法）
            Assert.Equal(1, CountOf(body, "SkillControlDrRules.Apply("));
            Assert.Equal(1, CountOf(body, "SkillControlDrRuntime.TryPeek("));
            Assert.Equal(1, CountOf(body, "SkillControlDrRuntime.Record("));
            Assert.DoesNotContain(".Ratio", body);       // 宿主不得自己碰 ratio（数学单源在 Core）
            Assert.DoesNotContain("Math.Pow", body);
        }

        [Fact]
        public void Executor_FourControlKinds_UseDrDuration()
        {
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(ReadSource("src", ExecutorFile)),
                "private static int ExecuteApplyDebuff(");

            Assert.Contains("targetDur = dr.Duration;", body);   // 变异「不乘」即打红本条
            Assert.Contains("DdEnemyDebuffs.ApplySlow(c, pct, targetDur);", body);
            Assert.Contains("DdEnemyDebuffs.ApplyAttackSlow(c, pct, targetDur);", body);
            Assert.Contains("DdEnemyDebuffs.ApplyStun(c, ctx.Caster, targetDur)", body);
            Assert.Contains("DdEnemyDebuffs.ApplyTaunt(c, ctx.Caster, targetDur)", body);
        }

        [Fact]
        public void Executor_NonControlKinds_StayOnRawDuration()
        {
            // Vulnerable / Dot 不是控制（设计 §5.1）：必须仍用未扣除的 dur
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(ReadSource("src", ExecutorFile)),
                "private static int ExecuteApplyDebuff(");
            Assert.Contains("DdEnemyDebuffs.ApplyVulnerability(c, pct, dur);", body);
            Assert.Contains("DdPrimitiveDot.Apply(c, ctx.Caster, src, debuffTick, dur, 1f, null);", body);
        }

        [Fact]
        public void Executor_Immune_SkipsApply_AndSkipsLedgerRecord()
        {
            // 变异「免控不跳」/「免控仍写账本」即打红本条
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(ReadSource("src", ExecutorFile)),
                "private static int ExecuteApplyDebuff(");

            int immuneAt = body.IndexOf("if (dr.Immune)", StringComparison.Ordinal);
            Assert.True(immuneAt >= 0, "免控分支消失（免控会被照常施加）");
            int recordAt = body.IndexOf("SkillControlDrRuntime.Record(drKey, dr.Count, nowDebuff)", StringComparison.Ordinal);
            Assert.True(recordAt > immuneAt, "账本写入必须在免控 continue 之后（免控不得推进计数）");

            string block = body.Substring(immuneAt, recordAt - immuneAt);
            Assert.Contains("LogControlDrSkip(ctx, c, p.DebuffKind, dr, ", block);  // 如实日志
            Assert.Contains("continue;", block);                                   // 真跳过

            // N-4（W2b-2 微修）：链路 3 的第三环 —— DR 必须在 `BeginMark` 之前（免控目标不领标记、不续 TTL）。
            // 原锁只比 Immune 与 Record，漏了这一环（闸门指出锁比主张弱）。
            int beginMarkAt = body.IndexOf("MarkState markState = BeginMark(", StringComparison.Ordinal);
            Assert.True(beginMarkAt > 0, "BeginMark 锚点消失（标记链断环）");
            Assert.True(immuneAt < beginMarkAt, "DR 裁决必须在 BeginMark 之前（免控目标不得被标记/续 TTL）");
            int applyDocAt = body.IndexOf("SkillControlDrRules.Apply(", StringComparison.Ordinal);
            Assert.True(applyDocAt > 0 && applyDocAt < beginMarkAt, "DR 求值必须在 BeginMark 之前");
        }

        [Fact]
        public void Disabled_DoesNotTouchLedger()
        {
            // N-8（W2b-2 微修）："未启用不建账本" 要有锁。属性由 `if (controlDrApplies)` 守卫（controlDrApplies =
            // 配置非 null 且 种类是四个控制之一），本锁钉住「账本读写全在该守卫内且各只一处」。
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(ReadSource("src", ExecutorFile)),
                "private static int ExecuteApplyDebuff(");

            int guardAt = body.IndexOf("if (controlDrApplies)", StringComparison.Ordinal);
            Assert.True(guardAt > 0, "controlDrApplies 守卫消失（未启用会直接读/写账本）");

            int peekAt = body.IndexOf("SkillControlDrRuntime.TryPeek(", StringComparison.Ordinal);
            int recordAt = body.IndexOf("SkillControlDrRuntime.Record(", StringComparison.Ordinal);
            Assert.True(peekAt > guardAt, "账本读取必须在 controlDrApplies 守卫内（未启用不得读账本）");
            Assert.True(recordAt > guardAt, "账本写入必须在 controlDrApplies 守卫内（未启用不得建账本）");
            Assert.Equal(1, CountOf(body, "SkillControlDrRuntime.TryPeek("));
            Assert.Equal(1, CountOf(body, "SkillControlDrRuntime.Record("));

            // 行为锁：未启用（含 null 配置与 enabled=false）⇒ 计数原样返回（不推进），账本不会被“顺手”写一笔
            SkillControlDrRuntime.Clear();
            SkillControlDrDecision off = SkillControlDrRules.Apply(
                2f, new SkillControlDrConfig(false, 0.5f, 6f, 2), 0, 1f);
            Assert.Equal(0, off.Count);
            Assert.False(off.Immune);
            Assert.Equal(0, SkillControlDrRuntime.Count);
        }

        [Fact]
        public void Executor_LogsCapacityReset()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", ExecutorFile));
            Assert.Contains("if (SkillControlDrRuntime.Record(drKey, dr.Count, nowDebuff)) LogControlDrCapacityReset();", src);
            Assert.Contains("private static void LogControlDrCapacityReset()", src);
        }

        [Fact]
        public void Host_ExitWorld_ClearsLedger()
        {
            // 变异「账本不清」即打红本条（跨档泄漏计数）
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(ReadSource("src", SkillSystemFile)),
                "public static void ResetOnExitWorld(Player player)");
            Assert.Contains("SkillControlDrRuntime.Clear();", body);
        }

        [Fact]
        public void CoreFiles_StayEngineFree()
        {
            string rules = Strip(ReadSource("src", "Core", RulesFile));
            string ledger = Strip(ReadSource("src", "Core", RuntimeFile));
            foreach (string src in new[] { rules, ledger })
            {
                Assert.DoesNotContain("UnityEngine", src);
                Assert.DoesNotContain("Mathf.", src);
                Assert.DoesNotContain("Time.time", src);
                Assert.DoesNotContain("ZRoutedRpc", src);
                Assert.DoesNotContain("ZDOID", src);
            }
            // 阶梯数学单源（全额档 n < halfAt / 半额档 1 − ratio / 免控档 n ≥ immune_at）：
            // 源码必须写明这几处字面量，且**不得**出现幂运算（乘性回流 = Math.Pow ⇒ 本条与真值表同红）
            Assert.Contains("1f - sanitizedRatio", rules);
            Assert.Contains("public static float StepFactor(", rules);
            Assert.Contains("n < halfAt", rules);
            Assert.Contains("immuneAt >= 1 && n >= immuneAt", rules);
            Assert.DoesNotContain("Math.Pow", rules);
            Assert.DoesNotContain("DecayFactor", rules);   // 乘性曲线的名字不许残留（防同名回流）
        }

        [Fact]
        public void Lint_NotWiredYellow_IsGone_AndNewCodesWired()
        {
            string lint = Strip(ReadSource("src", "Core", LintFile));
            Assert.DoesNotContain("YControlDrNotWired", lint);
            Assert.DoesNotContain("control_dr_not_wired", lint);
            Assert.DoesNotContain("CheckControlDrNotWired", lint);

            Assert.Contains("CheckControlDrEffect(def, report);", lint);
            Assert.Contains("YControlDrNoEffect", lint);
            Assert.Contains("YControlDrRatioFullBlock", lint);
            Assert.Contains("RControlDrRatioNotFinite", lint);
            Assert.Contains("RControlDrWindowNotFinite", lint);
        }

        // ---------- helpers ----------

        private static int CountOf(string haystack, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = haystack.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        private static string Strip(string text)
        {
            return SourceLockKit.StripComments(text.Replace("\r\n", "\n"));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }

    // ============================================================================================
    // 新 lint 文案中英成对（W2b-2：禁「未实装」字样；zh/en 两条都在表里）
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class SkillControlDrLocalizationTests : IDisposable
    {
        private readonly bool _origEnglish;

        public SkillControlDrLocalizationTests()
        {
            _origEnglish = L.UseEnglish;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        [Theory]
        [InlineData("forge_control_dr_ratio_not_finite")]
        [InlineData("forge_control_dr_ratio_not_finite_hint")]
        [InlineData("forge_control_dr_window_not_finite")]
        [InlineData("forge_control_dr_window_not_finite_hint")]
        [InlineData("forge_control_dr_no_effect")]
        [InlineData("forge_control_dr_no_effect_hint")]
        [InlineData("forge_control_dr_ratio_full_block")]
        [InlineData("forge_control_dr_ratio_full_block_hint")]
        public void Keys_AreBilingual_AndNeverClaimNotWired(string key)
        {
            L.UseEnglish = false;
            string zh = L.T(key);
            L.UseEnglish = true;
            string en = L.T(key);
            L.UseEnglish = false;

            Assert.NotEqual(key, zh);              // 键在表里（缺键会原样返回 key）
            Assert.NotEqual(key, en);
            Assert.False(string.IsNullOrWhiteSpace(zh));
            Assert.False(string.IsNullOrWhiteSpace(en));
            Assert.NotEqual(zh, en);               // 真成对，不是同一串
            foreach (string s in new[] { zh, en })
            {
                Assert.DoesNotContain("未实装", s);
                Assert.DoesNotContain("not implemented", s, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
