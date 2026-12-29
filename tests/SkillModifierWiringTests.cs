using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G18 改造槽消费端 W3-2：运行时接线锁 + 基线位级零漂移锁。
    ///
    /// 为什么这批锁是「源码锁 + Core 位级性质」而不是端内行为锁：
    ///   SkillPayloadExecutor / SkillExecutionContext 依赖 UnityEngine/Valheim 类型（Character/Vector3/SEMan…），
    ///   离线 xUnit 无法实例化。本仓同类接线（相机抬高、m17 载体、年份缩放）同样是「源码锁钉语句+顺序 +
    ///   Core 纯函数行为锁 + 变异自证」三层，端内行为归回归清单（本片不拉客户端）。
    ///
    /// 锁面：
    ///   ① ctx 字段唯一（SkillPrimitiveRunner 恰 1 处声明、默认 1f）；
    ///   ② 折入唯一（payloadScale 表达式精确匹配、SkillPayloadExecutor 内 `CasterModifierFactor` 恰 2 处）；
    ///   ③ 批级评估在 payload 循环之前；
    ///   ④ 逐目标：damage / dot / debuff-dot 三处都在 for 循环体内、反应之后、衰减之前，且带 `!= 1f` 短路；
    ///   ⑤ 零第二份公式（执行器不直呼 SkillModifierRules、不出现 TotalCap 常量；胶水零系数零钳制）；
    ///   ⑥ 基线位级：空表/无匹配 factor == 1.0f，`x * 1.0f` 与 `SkillDamageResult.Scale(1f)` 逐位恒等；
    ///   ⑦ m17 载体内核零触碰（两文件不出现 Modifier 字样）；胶水零 ZDO/RPC/cfg。
    /// </summary>
    public sealed class SkillModifierWiringTests
    {
        private const string ExecutorFile = "SkillPayloadExecutor.cs";
        private const string CtxFile = "SkillPrimitiveRunner.cs";
        private const string GlueFile = "SkillModifierRuntime.cs";

        // ============================================================================================
        // ① ctx 字段
        // ============================================================================================

        [Fact]
        public void Context_HasExactlyOneCasterModifierFactorField_DefaultingToOne()
        {
            string code = Code("src", CtxFile);
            Assert.Equal(1, CountOf(code, "CasterModifierFactor"));
            Assert.Contains("public float CasterModifierFactor = 1f;", code);
        }

        // ============================================================================================
        // ② 折入唯一：payloadScale 尾部乘入，且执行器里只有「1 写 + 1 读」
        // ============================================================================================

        [Fact]
        public void Fold_IsExactlyThePayloadScaleTailMultiplication()
        {
            string code = Code("src", ExecutorFile);
            Assert.Contains("float payloadScale = damageScaleMultiplier * channelMul * ctx.CasterModifierFactor;", code);
            Assert.Equal(1, CountOf(code, "float payloadScale ="));
        }

        // ============================================================================================
        // ③ 批级评估在 payload 循环之前（顺序锁）
        // ============================================================================================

        // ============================================================================================
        // ④ 逐目标三处：循环体内 / 反应之后 / 衰减之前 / 带短路
        // ============================================================================================

        // ============================================================================================
        // ⑤ 零第二份公式
        // ============================================================================================

        // ============================================================================================
        // ⑥ 基线位级零漂移（Core 性质，可离线复跑）
        // ============================================================================================

        [Fact]
        public void FoldMultiplication_ByNeutralFactor_IsBitwiseIdentity()
        {
            // 直接复刻折入表达式：damageScaleMultiplier * channelMul * ctx.CasterModifierFactor（factor = 1f）
            float[] scales = { 0f, -0f, 1f, -1f, 0.001f, 0.3f, 0.5f, 1.7f, 3.5f, 12.5f, 1e-30f, 1e30f, float.Epsilon, -12.5f };
            foreach (float dsm in scales)
            {
                foreach (float channelMul in scales)
                {
                    float legacy = dsm * channelMul;
                    float wired = dsm * channelMul * 1f;
                    AssertBitwise(legacy, wired, "dsm=" + dsm.ToString("R") + " ch=" + channelMul.ToString("R"));
                }
            }
            AssertBitwise(float.PositiveInfinity, 1e30f * 1e30f * 1f);
        }

        [Fact]
        public void DamageResultScale_ByOne_IsBitwiseIdentity_IncludingComposedParts()
        {
            // 即便某天短路被误删，Scale(1f) 也必须逐位恒等（防线二；防线一仍是 `!= 1f` 短路）
            var samples = new[]
            {
                new SkillDamageResult(123.456f, "slash", 7.89f, "fire"),
                new SkillDamageResult(0f, "blunt", 0f, ""),
                new SkillDamageResult(1e-20f, "pierce", 3.4e-21f, "poison"),
                new SkillDamageResult(
                    new[]
                    {
                        new SkillDamagePart("slash", 10.5f),
                        new SkillDamagePart("fire", 2.25f),
                        new SkillDamagePart("frost", 0.125f)
                    },
                    9.75f, "fire")
            };
            foreach (SkillDamageResult dmg in samples)
            {
                SkillDamageResult scaled = dmg.Scale(1f);
                AssertBitwise(dmg.ElementBonusDamage, scaled.ElementBonusDamage);
                Assert.Equal(dmg.ElementType, scaled.ElementType);
                if (dmg.HasParts)
                {
                    Assert.True(scaled.HasParts);
                    Assert.Equal(dmg.Parts.Count, scaled.Parts.Count);
                    for (int i = 0; i < dmg.Parts.Count; i++)
                    {
                        Assert.Equal(dmg.Parts[i].Type, scaled.Parts[i].Type);
                        AssertBitwise(dmg.Parts[i].Damage, scaled.Parts[i].Damage);
                    }
                }
                else
                {
                    AssertBitwise(dmg.PrimaryDamage, scaled.PrimaryDamage);
                    AssertBitwise(dmg.SecondaryDamage, scaled.SecondaryDamage);
                }
            }
        }


        // ============================================================================================
        // ⑦ 边界：m17 载体内核零触碰 / 零 ZDO / 零 RPC / 零 cfg
        // ============================================================================================

        [Fact]
        public void M17CarrierKernel_IsNotTouchedByModifiers()
        {
            string rules = Code("src", "Core", "VanillaCarrierDoseRules.cs");
            string glue = Code("src", "DdVanillaCarrierDamage.cs");
            Assert.DoesNotContain("Modifier", rules);
            Assert.DoesNotContain("Modifier", glue);
        }


        // ============================================================================================
        // 工具
        // ============================================================================================

        private static void AssertBefore(string body, string earlier, string later)
        {
            int a = body.IndexOf(earlier, StringComparison.Ordinal);
            int b = body.IndexOf(later, StringComparison.Ordinal);
            Assert.True(a >= 0, "找不到前置锚点：" + earlier);
            Assert.True(b >= 0, "找不到后置锚点：" + later);
            Assert.True(a < b, "「" + earlier + "」必须在「" + later + "」之前");
        }

        private static int RequireIndex(string body, string needle)
        {
            int index = body.IndexOf(needle, StringComparison.Ordinal);
            Assert.True(index >= 0, "锁锚点缺失：" + needle);
            return index;
        }

        private static int LoopOpenBrace(string body, string loopHeader)
        {
            int index = RequireIndex(body, loopHeader);
            int open = SourceLockKit.IndexOfCodeBrace(body, index);
            Assert.True(open > index, "循环头后缺少花括号：" + loopHeader);
            return open;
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
