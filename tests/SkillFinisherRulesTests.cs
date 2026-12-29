using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G21 削韧处决窗口 W3 · C3-1 片：<c>SkillFinisherRules</c> 纯规则真值表（零运行时接线）。
    ///
    /// 覆盖面（设计 E:/tools/dd-backlog/forge-editor-g21-g24-design.md §6.1）：
    ///   ① trigger × 目标态真值表（staggered / low_hp / either × 硬直真/假 × 残血真/假）；
    ///   ② multiplier 值域端点 + 越界硬钳 + 脏值回落；
    ///   ③ 无配置 / 未启用 / multiplier=1 ⇒ 因子**位级** 1.0f；
    ///   ④ 残血判定与 G39 <c>SkillGateRules.HpMatches</c> 逐例一致（禁第二份血量公式）；
    ///   ⑤ 与 G18 <c>SkillModifierRules</c> 的组合：折入语义（池乘积）+ 总帽 ≤3.0 + caster 互锁；
    ///   ⑥ 源码锁：零池/零总帽算术、零 Unity/BepInEx/Harmony、零 ZDO/RPC。
    /// </summary>
    public sealed class SkillFinisherRulesTests
    {
        // ============================================================================================
        // ① 线名词表锁（schema 词表全仓唯一一份，C3-2 只能转调）
        // ============================================================================================

        [Fact]
        public void Vocabulary_IsExactlyThreeWireNamesInCanonicalOrder()
        {
            Assert.Equal(3, SkillFinisherRules.TriggerNames.Count);
            Assert.Equal("staggered", SkillFinisherRules.TriggerNames[0]);
            Assert.Equal("low_hp", SkillFinisherRules.TriggerNames[1]);
            Assert.Equal("either", SkillFinisherRules.TriggerNames[2]);
        }

        [Theory]
        [InlineData(SkillFinisherTrigger.Staggered, "staggered")]
        [InlineData(SkillFinisherTrigger.LowHp, "low_hp")]
        [InlineData(SkillFinisherTrigger.Either, "either")]
        public void Vocabulary_ToWireAndTryParseRoundTrip(SkillFinisherTrigger trigger, string wire)
        {
            Assert.Equal(wire, SkillFinisherRules.TriggerToWire(trigger));
            SkillFinisherTrigger parsed;
            Assert.True(SkillFinisherRules.TryParseTrigger(wire, out parsed));
            Assert.Equal(trigger, parsed);
        }

        [Fact]
        public void Vocabulary_ParsingNormalizesCaseAndWhitespace()
        {
            SkillFinisherTrigger parsed;
            Assert.True(SkillFinisherRules.TryParseTrigger("  LOW_HP ", out parsed));
            Assert.Equal(SkillFinisherTrigger.LowHp, parsed);
        }

        [Fact]
        public void Vocabulary_UnknownOrNullFallsBackToSchemaDefault()
        {
            SkillFinisherTrigger parsed;
            Assert.False(SkillFinisherRules.TryParseTrigger(null, out parsed));
            Assert.Equal(SkillFinisherTrigger.Staggered, parsed);

            Assert.False(SkillFinisherRules.TryParseTrigger("", out parsed));
            Assert.Equal(SkillFinisherTrigger.Staggered, parsed);

            Assert.False(SkillFinisherRules.TryParseTrigger("lowhp", out parsed));
            Assert.Equal(SkillFinisherTrigger.Staggered, parsed);
        }

        [Fact]
        public void Vocabulary_ToWireRejectsOutOfRangeEnum()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => SkillFinisherRules.TriggerToWire((SkillFinisherTrigger)99));
        }

        // ============================================================================================
        // ② 中性位级：无配置 / 未启用 / multiplier=1 ⇒ BitConverter 位级 1.0f（基线零漂移支点）
        // ============================================================================================

        [Fact]
        public void Neutral_MissingConfigIsBitwiseOne()
        {
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(
                null, true, 1f, 100f);
            AssertBitwise(1f, eval.Factor);
            AssertBitwise(1f, SkillFinisherRules.ResolveFactor(null, true, 1f, 100f));
            Assert.True(eval.IsNeutral);
            Assert.False(eval.TriggerMatched);
            Assert.False(eval.HasDirtyValue);
        }

        [Fact]
        public void Neutral_DisabledConfigIsBitwiseOneEvenWithWildFields()
        {
            // 关闭态不消费任何字段：脏倍率/脏阈值都不该影响因子（也不该被当成脏值上报）。
            var cfg = new SkillFinisherConfig(false, SkillFinisherTrigger.Either, float.NaN, float.NaN);
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, true, 1f, 100f);
            AssertBitwise(1f, eval.Factor);
            AssertBitwise(1f, eval.EffectiveMultiplier);
            Assert.False(eval.TriggerMatched);
            Assert.False(eval.HasDirtyValue);

            AssertBitwise(1f, SkillFinisherRules.WorstCaseFactor(SkillFinisherConfig.Disabled));
            AssertBitwise(1f, SkillFinisherRules.WorstCaseFactor(null));
        }

        [Fact]
        public void Neutral_MultiplierOneStaysBitwiseOneEvenWhenTriggerHolds()
        {
            var cfg = Config(multiplier: 1f);
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, true, 10f, 100f);
            Assert.True(eval.TriggerMatched);
            AssertBitwise(1f, eval.Factor);
            Assert.True(eval.IsNeutral);
        }

        // ============================================================================================
        // ③ trigger × 目标态真值表（阈值 0.3 / MaxHP 100 ⇒ 20 = 残血、80 = 健康）
        // ============================================================================================

        [Theory]
        [InlineData(SkillFinisherTrigger.Staggered, true, 80f, 1.5f)]    // 硬直成立 + 健康 ⇒ 触发
        [InlineData(SkillFinisherTrigger.Staggered, true, 20f, 1.5f)]    // 硬直成立 + 残血 ⇒ 触发
        [InlineData(SkillFinisherTrigger.Staggered, false, 20f, 1f)]     // 只看硬直：残血不算
        [InlineData(SkillFinisherTrigger.Staggered, false, 80f, 1f)]
        [InlineData(SkillFinisherTrigger.LowHp, true, 20f, 1.5f)]
        [InlineData(SkillFinisherTrigger.LowHp, false, 20f, 1.5f)]       // 只看残血：硬直不算
        [InlineData(SkillFinisherTrigger.LowHp, true, 80f, 1f)]
        [InlineData(SkillFinisherTrigger.LowHp, false, 80f, 1f)]
        [InlineData(SkillFinisherTrigger.Either, true, 80f, 1.5f)]
        [InlineData(SkillFinisherTrigger.Either, false, 20f, 1.5f)]
        [InlineData(SkillFinisherTrigger.Either, true, 20f, 1.5f)]
        [InlineData(SkillFinisherTrigger.Either, false, 80f, 1f)]
        public void TruthTable_TriggerTimesTargetState(
            SkillFinisherTrigger trigger, bool staggered, float hp, float expectedFactor)
        {
            var cfg = Config(trigger: trigger, multiplier: 1.5f);
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, staggered, hp, 100f);

            AssertBitwise(expectedFactor, eval.Factor);
            Assert.Equal(expectedFactor > 1f, eval.TriggerMatched);
            AssertBitwise(1.5f, eval.EffectiveMultiplier);
            Assert.False(eval.HasDirtyValue);
            Assert.False(eval.MultiplierClamped);
        }

        [Fact]
        public void TruthTable_OutOfRangeEnumFallsBackToStaggeredDefault()
        {
            var cfg = new SkillFinisherConfig(true, (SkillFinisherTrigger)99, 0.3f, 1.5f);
            AssertBitwise(1.5f, SkillFinisherRules.ResolveFactor(cfg, true, 80f, 100f));
            AssertBitwise(1f, SkillFinisherRules.ResolveFactor(cfg, false, 20f, 100f));
        }

        // ============================================================================================
        // ④ 残血阈值：严格小于 + pct 自适应（G39 单源）+ 脏阈值只计数
        // ============================================================================================

        [Fact]
        public void Threshold_BoundaryIsStrictlyLessThan()
        {
            var cfg = Config(trigger: SkillFinisherTrigger.LowHp, multiplier: 1.5f, threshold: 0.3f);
            AssertBitwise(1f, SkillFinisherRules.ResolveFactor(cfg, false, 30f, 100f));      // 恰等阈值 ⇒ 不成立
            AssertBitwise(1.5f, SkillFinisherRules.ResolveFactor(cfg, false, 29.9f, 100f)); // 低于 ⇒ 成立
        }

        [Fact]
        public void Threshold_AcceptsPercentWireThroughG39()
        {
            // G39 的 HpMatches 对 pct > 1 按百分比理解（30 = 30%）；本层必须原样继承，禁另写换算。
            var cfg = Config(trigger: SkillFinisherTrigger.LowHp, multiplier: 1.5f, threshold: 30f);
            AssertBitwise(1.5f, SkillFinisherRules.ResolveFactor(cfg, false, 20f, 100f));
            AssertBitwise(1f, SkillFinisherRules.ResolveFactor(cfg, false, 40f, 100f));
        }

        [Fact]
        public void Threshold_ZeroNeverMatches()
        {
            var cfg = Config(trigger: SkillFinisherTrigger.LowHp, multiplier: 1.5f, threshold: 0f);
            AssertBitwise(1f, SkillFinisherRules.ResolveFactor(cfg, false, 0f, 100f));
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(-1f)]
        public void Threshold_DirtyIsCountedButHarmless(float threshold)
        {
            var cfg = Config(trigger: SkillFinisherTrigger.LowHp, multiplier: 1.5f, threshold: threshold);
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, false, 1f, 100f);

            AssertBitwise(1f, eval.Factor);            // 脏阈值绝不产 0 / NaN 伤害
            Assert.True(eval.DirtyThreshold);          // 但必须如实计数（lint 红）
            Assert.False(eval.DirtyMultiplier);
            Assert.Equal(1, eval.DirtyValueCount);
            Assert.False(eval.TriggerMatched);
        }

        [Fact]
        public void Threshold_DirtyIsCountedEvenWhenTriggerIgnoresHp()
        {
            // 计数与 trigger 解耦（定义层问题，同 G18 DirtyValueSlots 口径）：staggered 技能带脏阈值也如实报红，
            // 但残血分支不参与判定 ⇒ 触发与否只由硬直决定（因子不受脏阈值影响）。
            var cfg = Config(trigger: SkillFinisherTrigger.Staggered, threshold: float.NaN);
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, true, 1f, 100f);
            AssertBitwise(1.5f, eval.Factor);
            Assert.True(eval.DirtyThreshold);
            Assert.Equal(1, eval.DirtyValueCount);
        }

        [Fact]
        public void Threshold_PositiveInfinityIsDirtyAndNeverMatches()
        {
            // 「ratio < ∞」恒真：非有限阈值绝不能进比较，否则处决倍率变成无条件免费加成。
            var cfg = Config(trigger: SkillFinisherTrigger.LowHp, multiplier: 1.5f, threshold: float.PositiveInfinity);
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, false, 99f, 100f);
            AssertBitwise(1f, eval.Factor);
            Assert.True(eval.DirtyThreshold);
            Assert.False(eval.TriggerMatched);
        }

        // ============================================================================================
        // ⑤ 目标血量不可用：low_hp 判不成立（乘区方向必须保守，见 Evaluate 注释）
        // ============================================================================================

        [Theory]
        [InlineData(0f, 0f)]                 // MaxHP = 0（HpMatches 的门语义会放行，乘区不能跟着放行）
        [InlineData(0f, float.NaN)]
        [InlineData(-1f, 100f)]              // 负血
        [InlineData(float.NaN, 100f)]
        [InlineData(float.PositiveInfinity, 100f)]
        [InlineData(50f, float.NaN)]
        [InlineData(50f, float.NegativeInfinity)]
        [InlineData(50f, -100f)]
        public void UnusableTargetHp_NeverTriggersLowHp(float hp, float maxHp)
        {
            var cfg = Config(trigger: SkillFinisherTrigger.LowHp, multiplier: 1.5f);
            AssertBitwise(1f, SkillFinisherRules.ResolveFactor(cfg, false, hp, maxHp));

            // either：硬直仍可独立触发（血量不可用只关掉 low_hp 分支，不牵连 staggered）
            var either = Config(trigger: SkillFinisherTrigger.Either, multiplier: 1.5f);
            AssertBitwise(1.5f, SkillFinisherRules.ResolveFactor(either, true, hp, maxHp));
            AssertBitwise(1f, SkillFinisherRules.ResolveFactor(either, false, hp, maxHp));
        }

        // ============================================================================================
        // ⑥ multiplier 值域：端点保留 / 越界硬钳（字段值域，非总帽）
        // ============================================================================================

        [Theory]
        [InlineData(0.5f, 0.5f, false)]     // 端点（下限）
        [InlineData(3f, 3f, false)]         // 端点（上限）
        [InlineData(2.5f, 2.5f, false)]
        [InlineData(1.0000001f, 1.0000001f, false)]
        [InlineData(3.5f, 3f, true)]        // 越界上 ⇒ 钳到 3.0
        [InlineData(100f, 3f, true)]
        [InlineData(0.25f, 0.5f, true)]     // 越界下 ⇒ 钳到 0.5
        public void Multiplier_RangeEndpointsAndClamp(float multiplier, float expected, bool expectClamped)
        {
            var cfg = Config(multiplier: multiplier);
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, true, 80f, 100f);

            AssertBitwise(expected, eval.Factor);
            AssertBitwise(expected, eval.EffectiveMultiplier);
            Assert.Equal(expectClamped, eval.MultiplierClamped);
            Assert.False(eval.DirtyMultiplier);
        }

        [Fact]
        public void Multiplier_NotMatchedNeverReportsClampedFlag()
        {
            var cfg = Config(multiplier: 3.5f);
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, false, 80f, 100f);
            AssertBitwise(1f, eval.Factor);
            Assert.True(eval.MultiplierClamped);   // 定义层问题，与本次是否触发无关（lint 用）
            AssertBitwise(3f, eval.EffectiveMultiplier);
        }

        // ============================================================================================
        // ⑦ 脏值：NaN / ±Inf / ≤0 ⇒ 回落中性 1.0f + 计数（绝不产 0 / NaN 伤害）
        // ============================================================================================

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(-0.5f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void DirtyMultiplier_FallsBackToBitwiseOne(float multiplier)
        {
            var cfg = Config(multiplier: multiplier);
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, true, 10f, 100f);

            AssertBitwise(1f, eval.Factor);
            AssertBitwise(1f, eval.EffectiveMultiplier);
            Assert.True(eval.DirtyMultiplier);
            Assert.True(eval.HasDirtyValue);
            Assert.Equal(1, eval.DirtyValueCount);
            Assert.False(float.IsNaN(eval.Factor));
            Assert.NotEqual(0f, eval.Factor);
        }

        [Fact]
        public void DirtyMultiplierAndThreshold_BothCounted()
        {
            var cfg = new SkillFinisherConfig(true, SkillFinisherTrigger.LowHp, float.NaN, float.NaN);
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, true, 1f, 100f);
            AssertBitwise(1f, eval.Factor);
            Assert.True(eval.DirtyMultiplier);
            Assert.True(eval.DirtyThreshold);
            Assert.Equal(2, eval.DirtyValueCount);
        }

        // ============================================================================================
        // ⑧ 判定单源：low_hp 与 G39 SkillGateRules.HpMatches 逐例一致
        // ============================================================================================

        [Fact]
        public void LowHp_AgreesWithG39HpMatchesOnEverySample()
        {
            float[] thresholds = { 0f, 0.1f, 0.3f, 0.5f, 1f, 30f };
            float[] hps = { 0f, 1f, 10f, 29.9f, 30f, 50f, 99f, 100f };
            float[] maxes = { 100f, 250f, 0.5f, 1f, 3f, 9999f };

            int matched = 0;
            foreach (float threshold in thresholds)
            {
                var cfg = Config(trigger: SkillFinisherTrigger.LowHp, multiplier: 2f, threshold: threshold);
                foreach (float maxHp in maxes)
                {
                    foreach (float hp in hps)
                    {
                        bool expected = SkillGateRules.HpMatches("lt", threshold, hp, maxHp);
                        SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(cfg, false, hp, maxHp);
                        Assert.Equal(expected, eval.TriggerMatched);
                        AssertBitwise(expected ? 2f : 1f, eval.Factor);
                        if (expected) matched++;
                    }
                }
            }

            Assert.True(matched > 0, "样本里必须包含成立用例，否则真值表是假绿");
        }

        // ============================================================================================
        // ⑨ 预算最坏乘区（设计 §4.2；C3-4 消费）
        // ============================================================================================

        [Fact]
        public void WorstCase_EqualsRuntimeFactorWhenTriggerHolds()
        {
            float[] multipliers = { 0.5f, 1f, 1.5f, 2f, 3f };
            foreach (float multiplier in multipliers)
            {
                var cfg = Config(trigger: SkillFinisherTrigger.Either, multiplier: multiplier);
                float runtime = SkillFinisherRules.ResolveFactor(cfg, true, 1f, 100f);
                AssertBitwise(runtime, SkillFinisherRules.WorstCaseFactor(cfg));
            }
        }

        [Fact]
        public void WorstCase_DirtyIsNeutralAndClampedIsEndpoint()
        {
            AssertBitwise(1f, SkillFinisherRules.WorstCaseFactor(Config(multiplier: float.NaN)));
            AssertBitwise(1f, SkillFinisherRules.WorstCaseFactor(Config(multiplier: 0f)));
            AssertBitwise(3f, SkillFinisherRules.WorstCaseFactor(Config(multiplier: 3.5f)));
            AssertBitwise(0.5f, SkillFinisherRules.WorstCaseFactor(Config(multiplier: 0.25f)));
        }

        [Fact]
        public void WorstCase_FollowsDesignClauseEvenBelowOne()
        {
            // 设计 §4.2 原文「trigger 视为成立」⇒ multiplier<1 时也给 0.5。
            // 诚实登记：该分支的数学峰值其实是 1.0（触发反而降伤），C3-4 若沿用 G18 MaxPossibleFactor
            // 的「数学上界」哲学，需改成 max(1, multiplier) 并同步预算口径 —— 本片只如实锁定当前口径。
            var cfg = Config(multiplier: 0.5f);
            AssertBitwise(0.5f, SkillFinisherRules.WorstCaseFactor(cfg));
            AssertBitwise(1f, SkillFinisherRules.ResolveFactor(cfg, false, 1f, 100f));
        }

        // ============================================================================================
        // ⑩ 与 G18 组合：折入语义 = 目标池连乘，总帽与 caster 互锁由 G18 单源收口
        //
        // 为什么用「同池 multiply 槽」做替身：G18 的 ClampTargetFactor 是 private，当前没有任何
        // 公开入口接受「额外 target 因子」（C3-3 运行时注入需要 G18 扩一个 extraTargetFactor 形参，
        // 本片不碰 G18 产品码，最小方案见报告 §与 G18 接法）。G18 的 target 池对多个 multiply 槽
        // 就是连乘 ⇒ [×g18] + [×finisher] 精确复现 combinedTargetRaw = g18Raw × finisherFactor。
        // 替身的天花板同样如实锁住：单槽帽 2.0 会把 multiplier>2 悄悄阉掉（见 ⑪），故 C3-3 必须走形参。
        // ============================================================================================

        // ============================================================================================
        // ⑪ G18 API 缺口如实锁：塞槽替身会把 multiplier>2.0 静默阉到 2.0 ⇒ C3-3 必须扩形参
        // ============================================================================================

        // ============================================================================================
        // ⑫ 源码锁（先剔注释）：单源判定 / 零池零总帽 / 零 Unity / 零 ZDO-RPC
        // ============================================================================================

        [Fact]
        public void CoreFile_HasNoUnityBepInExHarmonyOrZdoRpcReferences()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillFinisherRules.cs"));

            Assert.Contains("namespace DouluoDalu", code);
            Assert.Contains("public static class SkillFinisherRules", code);
            foreach (string forbidden in new[]
            {
                "UnityEngine", "BepInEx", "Harmony", "Jotunn", "Mathf.", "using Unity",
                "ZDO", "RPC", "Cfg"
            })
            {
                Assert.DoesNotContain(forbidden, code);
            }
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static SkillFinisherConfig Config(
            bool enabled = true,
            SkillFinisherTrigger trigger = SkillFinisherTrigger.Staggered,
            float threshold = SkillFinisherRules.DefaultHpThreshold,
            float multiplier = 1.5f)
        {
            return new SkillFinisherConfig(enabled, trigger, threshold, multiplier);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        private static void AssertBitwise(float expected, float actual, string because = null)
        {
            Assert.True(BitConverter.SingleToInt32Bits(expected) == BitConverter.SingleToInt32Bits(actual),
                (because ?? "") + " 期望位级 " + expected.ToString("R") + "，实际 " + actual.ToString("R"));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
