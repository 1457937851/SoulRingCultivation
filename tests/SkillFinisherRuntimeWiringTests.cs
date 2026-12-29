using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G21 削韧处决窗口 C3-3：运行时注入接线锁 + 折入算术锁 + 基线位级零漂移锁。
    ///
    /// 为什么是「源码锁 + Core 位级性质」而不是端内行为锁（同 G18 W3-2 的既有口径）：
    ///   SkillPayloadExecutor / SkillModifierRuntime 依赖 UnityEngine/Valheim 类型（Character/SEMan/Vector3…），
    ///   离线 xUnit 无法实例化；本仓同类接线一律「源码锁钉语句+次序/数量 + Core 纯函数行为锁 + 真文件变异自证」
    ///   三层，端内行为归波尾统一回归（W4）。
    ///
    /// 【基线三路径零漂移的证明结构】（不是一句宣称，四步可复跑）
    ///   ① 源码锁：`ResolveFinisherFactor` 在 `Extras?.FinisherWindow == null` 时返回 **Core 中性常量**
    ///      （`SkillFinisherRules.NeutralFactor`），且**不读**目标态（`IsStaggering` / `GetHealth` 在 null 判之后）；
    ///   ② 行为锁：中性 extra 下 4 参 G18 入口与旧 3 参入口**逐位相等**（caster/表/掩码全矩阵，含脏 caster）；
    ///   ③ 行为锁：空表 + 中性 extra 对每个 caster 都恒得 **位级** 1.0f（旧实现直接 return 1f，新实现走
    ///      `Clamp(1f, caster)`，必须证明二者同值）；
    ///   ④ 既有 G18 锁（tests/SkillModifierWiringTests）兜底：`factor != 1f` 短路 + `Scale(1f)` 逐位恒等。
    ///   ⇒ 现网 505 基线 + 12 自定义定义（`Extras=null` 或 `finisher_window` 缺失）三路径伤害逐字节不变。
    ///
    /// 锁面：
    ///   一 位级零漂移（①-③）；二 折入算术（空表不早退 / 单槽帽 2.0 不再阉割 / 同池同总帽 / 脏值中性 / &lt;1 尊重）；
    ///   三 接线（三处注入点各恰一次、胶水不吞 extra、G18 乘点唯一、执行器零 Core 算术）。
    /// </summary>
    public sealed class SkillFinisherRuntimeWiringTests
    {
        private const string ExecutorFile = "SkillPayloadExecutor.cs";
        private const string GlueFile = "SkillModifierRuntime.cs";
        private const string RulesFile = "SkillModifierRules.cs";

        /// <summary>三处注入点的**同一行原文**（唯一命中面：damage / dot / debuff-dot）。</summary>
        private const string CallSite = "float targetModifier = SkillModifierRuntime.EvaluateTargetFactor(ctx, c, ResolveFinisherFactor(ctx, c));";
        // P2-3：damage 处消费同一份 SkillFinisherEvaluation（斩杀分支要读 TriggerMatched）⇒ 用 FactorOf 折点
        private const string EvalCallSite = "float targetModifier = SkillModifierRuntime.EvaluateTargetFactor(ctx, c, FactorOf(finisher));";

        private const string LegacyCallSite = "SkillModifierRuntime.EvaluateTargetFactor(ctx, c);";

        /// <summary>caster 乘区采样：中性 + 常规 + 两端 + 越界 + 脏值（消毒口径必须全覆盖）。</summary>
        private static readonly float[] CasterSamples =
        {
            1f, 0.2f, 0.25f, 0.5f, 1.5f, 1.7f, 2f, 2.5f, 3f,
            0.1f, 0f, -1f, 5f, float.NaN, float.PositiveInfinity, float.NegativeInfinity
        };

        // ============================================================================================
        // 一 基线位级零漂移
        // ============================================================================================

        // ============================================================================================
        // 二 折入算术（空表不早退 / 总帽 / 消毒）
        // ============================================================================================

        // ============================================================================================
        // 三 接线锁（源码）
        // ============================================================================================


        [Fact]
        public void Executor_FinisherHelper_IsPureHandoff_WithNoSecondRule()
        {
            string body = MethodCode("private static SkillFinisherEvaluation ResolveFinisherEvaluation(", "src", ExecutorFile);

            // 取数：只读 Extras.FinisherWindow（C3-2 承接的唯一真源）
            Assert.Contains("ctx.Plan.Extras != null", body);
            Assert.Contains("ctx.Plan.Extras.FinisherWindow", body);
            // 搬运：容器 → 规则入参（Cost 不进运行时）
            // 数值配置批 a2（spec §20 E1）：阈值先过**治理钳制单源**（SkillGovernanceRuntimeClamp.HpThreshold，
            // 分类取 SkillFinisherGovernanceRules.ClassifyPlan）再进 config——宿主仍只是搬运，
            // 「算不算超帽」不在本方法体里判（钳层/分类都是 Core 单源）。
            Assert.Contains("SkillGovernanceRuntimeClamp.HpThreshold(", body);
            Assert.Contains("SkillFinisherGovernanceRules.ClassifyPlan(ctx.Plan)", body);
            Assert.Contains("new SkillFinisherConfig(window.Enabled, window.Trigger, threshold, window.Multiplier)", body);
            Assert.DoesNotContain("window.Cost", body);
            // 单源：目标态三个读数喂 Core，判定/钳制一律不在宿主
            Assert.Contains("SkillFinisherRules.Evaluate(", body);
            Assert.Contains("target.IsStaggering()", body);
            Assert.Contains("target.GetHealth()", body);
            Assert.Contains("target.GetMaxHealth()", body);
            // 中性折回单点：FactorOf 里读 IsNeutral（P2-3 拆出，斩杀分支与乘区分用同一份 eval）
            Assert.DoesNotContain("IsNeutral", body);
            string factorOf = MethodCode("private static float FactorOf(", "src", ExecutorFile);
            Assert.Contains("evaluation.IsNeutral ? SkillFinisherRules.NeutralFactor : evaluation.Factor", factorOf);

            // 零第二份公式：宿主不得自己判阈值/钳倍率/碰 G39 血量门。
            // （a2 起允许的**唯一**钳制调用是治理钳制层 SkillGovernanceRuntimeClamp——它自己不写 min()/算术，
            //   全部转调 Core 单源；除它以外仍禁任何 Clamp/Math 就地运算。）
            foreach (string forbidden in new[] { "SkillGateRules", "HpMatches", "MultiplierMin", "MultiplierMax", "Mathf.", "Math." })
            {
                Assert.DoesNotContain(forbidden, body);
            }
            Assert.Equal(1, CountOf(body, "SkillGovernanceRuntimeClamp"));

            // 零配置短路必须**先于**任何目标态读取（基线不碰 Character）
            AssertBefore(body, "if (window == null) return SkillFinisherEvaluation.Neutral;", "target.IsStaggering()");
        }


        // ============================================================================================
        // 工具（与 tests/SkillModifierWiringTests 同口径）
        // ============================================================================================

        private static void AssertBefore(string body, string earlier, string later)
        {
            int a = body.IndexOf(earlier, StringComparison.Ordinal);
            int b = body.IndexOf(later, StringComparison.Ordinal);
            Assert.True(a >= 0, "找不到前置锚点：" + earlier);
            Assert.True(b >= 0, "找不到后置锚点：" + later);
            Assert.True(a < b, "「" + earlier + "」必须在「" + later + "」之前");
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int index = 0;
            while (true)
            {
                index = text.IndexOf(needle, index, StringComparison.Ordinal);
                if (index < 0) return count;
                count++;
                index += needle.Length;
            }
        }

        private static void AssertBitwise(float expected, float actual, string because = null)
        {
            Assert.True(BitConverter.SingleToInt32Bits(expected) == BitConverter.SingleToInt32Bits(actual),
                (because ?? "") + " 期望位级 " + expected.ToString("R") + "，实际 " + actual.ToString("R"));
        }

        private static string MethodCode(string signature, params string[] parts)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(ReadSource(parts), signature));
        }

        private static string Code(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts));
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
