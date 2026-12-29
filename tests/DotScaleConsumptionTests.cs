using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 4c-1（2026-12-09，Q15/D6）：dot 幅度统一读 `scale`。
    //
    // 背景（摸底 tool-output-ce019bd1807c4acf §1）：`apply_debuff:stat=dot` 的执行分支历史上读 `value`
    // （≤5 当系数乘投送倍率、>5 当绝对点数），与 `kind=dot`（读 `scale`）是两套口径 ⇒ 同一个作者意图
    // 在两个 kind 上要靠不同键表达，且 `value` 在 dot 上还兼「引爆固伤」（mark 系列）语义。
    //
    // 本片落点（三处同批）：
    //   ① 执行器 `SkillDebuffKind.Dot` 分支删 `p.Value` 读、改 `p.Scale`（与 ExecuteDot 同一条
    //      SkillPayloadScaleRules.ComputePayloadCoeff 链，缺省回退 DefaultDotTickScale=0.35）；
    //   ② D6 措辞修：`SkillV2Enums` 里「dot 块的 scale 可编译但不被消费 ⇒ 幅度暂 0」的过渡口径删掉，
    //      改为实口径（未写 scale = 0.35 兜底，不是 0）；
    //   ③ lint 黄 `dot_value_not_scale`：写了 value 没写 scale 的作者意图静默失效提示。
    //
    // 40 条 `kind=dot` 块本来就读 scale（ExecuteDot），本片零改动 —— 用「口径同源」约束锁住。
    // ============================================================================================
    public sealed class DotScaleConsumptionTests
    {
        // ---------------------------------------------------------------- ① 执行器口径

        [Fact]
        public void SourceLock_DebuffDotBranch_ReadsScale_NotValue()
        {
            string executor = SourceLockKit.StripComments(ReadSource("src", "SkillPayloadExecutor.cs"));
            string body = SourceLockKit.ExtractMethodBodyCode(executor, "private static int ExecuteApplyDebuff(");
            int dotCase = body.IndexOf("case SkillDebuffKind.Dot:", System.StringComparison.Ordinal);
            Assert.True(dotCase > 0, "找不到 dot 减益分支");

            // 只截 dot 分支到下一个 case 为止（避免把别分支的 p.Value 读算进来）
            int nextCase = body.IndexOf("case SkillDebuffKind.", dotCase + 10, System.StringComparison.Ordinal);
            string branch = nextCase > dotCase ? body.Substring(dotCase, nextCase - dotCase) : body.Substring(dotCase);

            // 行为锁：dot 分支里必须走同一份 ComputePayloadCoeff + DefaultDotTickScale 兜底
            Assert.Contains("SkillPayloadScaleRules.ComputePayloadCoeff(", branch);
            Assert.Contains("SkillPayloadScaleRules.DefaultDotTickScale", branch);
            Assert.Contains("p.Scale", branch);
            // 反向锁：dot 分支不得再读 p.Value（旧双义口径）
            Assert.DoesNotContain("p.Value", branch);
        }

        [Fact]
        public void SourceLock_KindDotBranch_UsesSameScaleChain()
        {
            // 「与 kind=dot :770 同口径」= 两处都调 ComputePayloadCoeff(…, DefaultDotTickScale)
            string executor = SourceLockKit.StripComments(ReadSource("src", "SkillPayloadExecutor.cs"));
            string dotExec = SourceLockKit.ExtractMethodBodyCode(executor, "private static int ExecuteDot(");
            Assert.Contains("SkillPayloadScaleRules.ComputePayloadCoeff(", dotExec);
            Assert.Contains("SkillPayloadScaleRules.DefaultDotTickScale", dotExec);
            Assert.Contains("p.Scale", dotExec);
        }

        [Fact]
        public void ScaleChain_DefaultFallbackIsThirtyFivePercent()
        {
            // D6 措辞的事实依据：缺 scale ⇒ 0.35（不是 0）
            Assert.Equal(0.35f, SkillPayloadScaleRules.DefaultDotTickScale, 4);
            Assert.Equal(0.35f, SkillPayloadScaleRules.ComputePayloadCoeff(0f, 0f, 1f, SkillPayloadScaleRules.DefaultDotTickScale), 4);
            // 写了 scale ⇒ 生效（乘 ratio 缺省 1，乘投送倍率）
            Assert.Equal(0.5f, SkillPayloadScaleRules.ComputePayloadCoeff(0.5f, 0f, 1f, SkillPayloadScaleRules.DefaultDotTickScale), 4);
            Assert.Equal(1.0f, SkillPayloadScaleRules.ComputePayloadCoeff(0.5f, 0f, 2f, SkillPayloadScaleRules.DefaultDotTickScale), 4);
        }

        [Fact]
        public void Plan_ApplyDebuffDot_CarriesScaleThrough()
        {
            // 解析层：apply_debuff:stat=dot 的 scale 进 PayloadPlan.Scale（与 kind=dot 同字段）
            SkillDefV3 def = DotDebuffDef("CUST_4C1_SCALE", scale: "0.5", value: null);
            Assert.True(SkillDefV3Migrator.TryCompile(def, out SkillPrimitivePlan plan, out string error), error);
            PayloadPlan p = plan.Payloads[0];
            Assert.Equal(SkillDebuffKind.Dot, p.DebuffKind);
            Assert.Equal(0.5f, p.Scale, 4);
            Assert.Equal(0f, p.Value, 4);
        }

        // ---------------------------------------------------------------- ② D6 措辞

        [Fact]
        public void SourceLock_D6Wording_NoLongerSaysAmplitudeZero()
        {
            // D6 措辞本身就是注释 ⇒ 本锁必须读**原文**（StripComments 会把被锁的字串剥掉）
            string enums = ReadSource("src", "Core", "SkillV2Enums.cs");
            // 过渡口径「幅度暂时为 0」必须消失（D6：实为 0.35 缺省回退）
            Assert.DoesNotContain("幅度暂时为 0", enums);
            // 实口径必须落字：读 scale + 0.35 兜底
            Assert.Contains("统一读 `scale`", enums);
            Assert.Contains("DefaultDotTickScale", enums);
        }

        // ---------------------------------------------------------------- ③ lint 黄

        [Fact]
        public void Lint_YellowCodeConstantExists()
        {
            string lint = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillDefV3Lint.cs"));
            Assert.Contains("public const string YDotValueNotScale = \"dot_value_not_scale\";", lint);
            string body = SourceLockKit.ExtractMethodBodyCode(lint,
                "private static void CheckDotScaleSemantics(SkillDefV3 def, SkillDefLintReport report)");
            Assert.Contains("SkillGovernanceRules.EnumerateAllPayloads", body);
            Assert.Contains("YDotValueNotScale", body);
        }

        [Fact]
        public void Lint_ValueWithoutScale_IsYellow()
        {
            SkillDefV3 def = DotDebuffDef("CUST_4C1_LINT1", scale: null, value: "6");
            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YDotValueNotScale);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
        }

        [Fact]
        public void Lint_ScaleWritten_IsClean()
        {
            SkillDefV3 def = DotDebuffDef("CUST_4C1_LINT2", scale: "0.5", value: "6");
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YDotValueNotScale);
        }

        [Fact]
        public void Lint_NeitherKey_IsClean()
        {
            // 两边都没写 = 纯缺省语义（0.35），不唠叨
            SkillDefV3 def = DotDebuffDef("CUST_4C1_LINT3", scale: null, value: null);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YDotValueNotScale);
        }

        [Fact]
        public void Lint_NonDotDebuff_IsNotAffected()
        {
            // slow 的 value 仍是减益幅度（合法主路径）⇒ 不该被 dot 黄码点名
            SkillDefV3 def = DebuffDef("CUST_4C1_LINT4", "slow", "40");
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YDotValueNotScale);
        }

        [Fact]
        public void Lint_EmpowerContainerDot_IsAlsoScanned()
        {
            var def = BaseDef("CUST_4C1_LINT5");
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = "dot";
            p.Params["value"] = "6";
            p.Params["duration"] = "4";
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = p };

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YDotValueNotScale);
            Assert.NotNull(issue);
            Assert.Equal("empower.attack_payload.params", issue.Field);
        }

        // ---------------------------------------------------------------- ④ 基线数据

        [Fact]
        public void Baseline_V06A03a_UsesScaleNotValue()
        {
            // 4a-1 已把毒刃折算成 scale=0.5（无 value）⇒ 本片消费后立刻生效，且不再触发黄码。
            // 用结构化解析（不靠 JSON 排版字符位置：单行紧凑 JSON 的字段顺序不代表范围）
            Assert.True(SkillBaselineFile.TryParse(ReadSource("data", "skill_baseline_v4.json"),
                out List<SkillDefV3> defs, out string error), error);
            SkillDefV3 def = defs.FirstOrDefault(d => d.SkillId == "W06_A03a");
            Assert.NotNull(def);
            // 该行 trigger=empower ⇒ 适配器把效果块搬进 empower.attack_payload（不是根 payloads）
            SkillDefPayloadV3 dot = AllPayloads(def).FirstOrDefault(p => p != null && p.Kind == SkillPayloadKind.ApplyDebuff);
            Assert.NotNull(dot);
            Assert.Equal("dot", dot.Params["stat"]);
            Assert.Equal("0.5", dot.Params["scale"]);
            Assert.False(dot.Params.ContainsKey("value"));
        }

        [Fact]
        public void Baseline_KindDotBlocks_AllUseScale()
        {
            // 40 条 kind=dot 本来就只写 scale —— 口径统一后仍是同一张脸（禁有人趁机回填 value）
            Assert.True(SkillBaselineFile.TryParse(ReadSource("data", "skill_baseline_v4.json"),
                out List<SkillDefV3> defs, out string error), error);
            Assert.NotNull(defs);

            int dotBlocks = 0;
            foreach (SkillDefV3 def in defs)
            {
                foreach (SkillDefPayloadV3 p in AllPayloads(def))
                {
                    if (p == null || p.Kind != SkillPayloadKind.Dot) continue;
                    dotBlocks++;
                    Assert.True(p.Params.ContainsKey("scale"), def.SkillId + " 的 dot 块缺 scale");
                    Assert.False(p.Params.ContainsKey("value"), def.SkillId + " 的 dot 块写了 value（双义键回潮）");
                }
            }
            Assert.Equal(40, dotBlocks);
        }

        // ---------------------------------------------------------------- 小工具

        private static IEnumerable<SkillDefPayloadV3> AllPayloads(SkillDefV3 def)
        {
            if (def?.Payloads != null)
            {
                foreach (var p in def.Payloads) yield return p;
            }
            foreach (SkillGovernancePayloadSite site in SkillGovernanceRules.EnumerateAllPayloads(def))
            {
                if (site.Payload != null) yield return site.Payload;
            }
        }

        private static SkillDefV3 BaseDef(string id)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "dot 口径",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
            };
        }

        private static SkillDefV3 DotDebuffDef(string id, string scale, string value)
        {
            var def = BaseDef(id);
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = "dot";
            p.Params["duration"] = "4";
            if (scale != null) p.Params["scale"] = scale;
            if (value != null) p.Params["value"] = value;
            def.Payloads.Add(p);
            return def;
        }

        private static SkillDefV3 DebuffDef(string id, string stat, string value)
        {
            var def = BaseDef(id);
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = stat;
            p.Params["value"] = value;
            p.Params["duration"] = "4";
            def.Payloads.Add(p);
            return def;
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
