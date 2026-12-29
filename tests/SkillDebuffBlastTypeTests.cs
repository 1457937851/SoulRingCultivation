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
    /// <summary>
    /// 机制补齐波 · 批 3 · S2 · P1-8：mark 引爆伤害类型（`apply_debuff:type`）——4 例。
    ///
    /// 规格：mechanism-wave-batch3-spec.md R2 §3.2（T1-T4）/ §6 用例清单。
    /// 口径：`type` 是**既有键的新 per-kind 放行**（第 4 语境 = 引爆伤害类型），**禁改名**；
    /// 不写 `type` ⇒ 引爆仍落 `"damage"`（逐字节旧行为）；写了 `type` 却没写 `mark` ⇒ 黄字提醒。
    /// </summary>
    public sealed class SkillDebuffBlastTypeTests
    {
        private const string WithType =
            "apply_debuff:stat=dot,value=6,duration=4,mark=w06_poison,mark_blast_flat=60,max_stacks=5,type=poison";

        private const string WithoutType =
            "apply_debuff:stat=dot,value=6,duration=4,mark=w06_poison,mark_blast_flat=60,max_stacks=5";

        // ============================================================================================
        // ① T1：减益块上的 type 被解析成「主伤害类型」（引爆据此结算毒伤/毒抗/元素附着）
        // ============================================================================================

        [Fact]
        public void DebuffType_ParsesIntoDamageType()
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(Row(WithType), out plan, out error), error);

            PayloadPlan p = plan.Payloads[0];
            Assert.True(p.HasDamageType);
            Assert.Equal(SkillDamageType.Poison, p.DamageType);
            // 引爆消费点写的是 wire 串（DetonateMark 直接把它喂给 ComputeSkillDamage/WriteDamage）
            Assert.Equal("poison", SkillDamageTypeVocabulary.ToWire(p.DamageType));

            // 词表仍是单源：非法值硬拒（与 damage/dot 同一张词表，禁第二套）
            SkillPrimitivePlan bad;
            string badError;
            Assert.False(SkillPrimitivePlan.TryCompile(
                Row(WithType.Replace("type=poison", "type=unknown")), out bad, out badError));
            Assert.Contains("type", badError);
        }

        // ============================================================================================
        // ② T2：不写 type ⇒ hasDamageType=false，引爆回落 "damage"（旧行为逐字节不变）
        // ============================================================================================

        [Fact]
        public void DebuffNoType_KeepsLegacyDamage()
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(Row(WithoutType), out plan, out error), error);
            Assert.False(plan.Payloads[0].HasDamageType);

            // 源码锁：DetonateMark 的回落分支仍在（`p.HasDamageType ? … : "damage"`）——
            // 变异「mark 类型回落 damage」若把 HasDamageType 分支删掉，本断言判红。
            string detonate = ExtractMethod(ReadSource("src/SkillPayloadExecutor.cs"), "private static void DetonateMark(");
            Assert.Contains("p.HasDamageType", detonate);
            Assert.Contains("\"damage\"", detonate);
        }

        // ============================================================================================
        // ③ T1/T3：引爆**用**解析出来的类型（DetonateMark 零改动，纯函数层 + 源码锁双证）
        // ============================================================================================

        [Fact]
        public void Detonate_UsesParsedType()
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(Row(WithType), out plan, out error), error);

            // 纯函数层：DetonateMark 取的就是这条表达式的结果（ToWire(DamageType)），断言它与声明一致
            PayloadPlan p = plan.Payloads[0];
            Assert.Equal("poison", SkillDamageTypeVocabulary.ToWire(p.DamageType));

            // 源码锁（M8-1 判红出口）：引爆类型解析表达式在 DetonateMark 内**只出现 1 次**，
            // 且必须是 `p.HasDamageType ? SkillDamageTypeVocabulary.ToWire(p.DamageType) : "damage"` 这一支。
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            string detonate = ExtractMethod(executor, "private static void DetonateMark(");
            Assert.Equal(1, CountOf(detonate, "SkillDamageTypeVocabulary.ToWire(p.DamageType)"));
            Assert.Contains(": \"damage\";", detonate);
        }

        // ============================================================================================
        // ④ T3/T4：写了 type 不写 mark ⇒ 黄 `debuff_type_without_mark`；写了 mark / 非减益块 ⇒ 不黄
        // ============================================================================================

        [Fact]
        public void DebuffTypeWithoutMark_LintYellow()
        {
            var hit = SkillDefV3Lint.LintSingle(Def(SkillPayloadKind.ApplyDebuff, ("stat", "dot"), ("type", "poison")));
            var issue = hit.Issues.Single(i => i.Code == SkillDefV3Lint.YDebuffTypeWithoutMark);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("payloads[].params", issue.Field);

            // 有 mark（引爆真的会发生）⇒ 不黄
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(
                Def(SkillPayloadKind.ApplyDebuff, ("stat", "dot"), ("type", "poison"), ("mark", "w06_poison"))).Issues,
                i => i.Code == SkillDefV3Lint.YDebuffTypeWithoutMark);

            // 别的 kind 的 type 是别的语境（damage=伤害类型），不需要 mark
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(
                Def(SkillPayloadKind.Damage, ("scale", "1"), ("type", "poison"))).Issues,
                i => i.Code == SkillDefV3Lint.YDebuffTypeWithoutMark);

            // 没写 type 也不黄（旧定义零噪音）
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(
                Def(SkillPayloadKind.ApplyDebuff, ("stat", "dot"))).Issues,
                i => i.Code == SkillDefV3Lint.YDebuffTypeWithoutMark);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 Def(SkillPayloadKind kind, params (string Key, string Value)[] pairs)
        {
            var payload = new SkillDefPayloadV3 { Kind = kind };
            foreach (var kv in pairs) payload.Params[kv.Key] = kv.Value;
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_S2_BLAST_TYPE",
                WuhunId = "W06",
                School = "敏攻",
                Name = "引爆类型",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Payloads = new List<SkillDefPayloadV3> { payload }
            };
        }

        private static ActiveSkillRowV2 Row(string payloadRaw)
        {
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloadRaw, out payloads, out error), error);

            var target = SkillParamMap.FromDictionary(
                new Dictionary<string, string>(StringComparer.Ordinal) { { "radius", "5" } }, "radius=5");
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_S2_BLAST_TYPE",
                WuhunId = "W06",
                Slot = 3,
                NameBase = "引爆类型",
                School = "敏攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = target,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = SkillParamMap.Empty,
                Payloads = payloads
            };
        }

        /// <summary>从源码里截出某个方法体（从签名到下一个同级闭合花括号，够用即可）。</summary>
        private static string ExtractMethod(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "源码里找不到方法：" + signature);
            int end = source.IndexOf("\r\n        }\r\n", start, StringComparison.Ordinal);
            Assert.True(end > start, "方法体未闭合：" + signature);
            return source.Substring(start, end - start);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += needle.Length;
            }
            return count;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
