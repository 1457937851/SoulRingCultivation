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
    /// M8 接线收口片 xUnit 契约：
    ///   G1 payload per-kind 三面补齐（lint YParamNotConsumedByKind / 候选过滤 / TryAddPayloadParam 硬拒）；
    ///   G2 ApplyDebuff 不放行 cleanse_tag（敌人侧标签登记归 13，记债）；
    ///   G3 位移空值豁免单源（distance_mode=/destination_mode= 按未设）；
    ///   falloff 键登记 + 计划层解析；组成值文法 @ 与 + 的 CSV 往返；组成归一/异配方 lint。
    /// 全部纯核心层，零 Unity 依赖。
    /// </summary>
    public sealed class SkillPayloadKindGateTests
    {
        private static SkillDefV3 Def(SkillPayloadKind kind, params (string k, string v)[] pairs)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_KIND",
                WuhunId = "W01",
                School = "强攻",
                Name = "测试技",
            };
            var payload = new SkillDefPayloadV3 { Kind = kind };
            for (int i = 0; i < pairs.Length; i++) payload.Params[pairs[i].k] = pairs[i].v;
            def.Payloads.Add(payload);
            return def;
        }

        // ============================================================================================
        // G1 ① lint YParamNotConsumedByKind（黄）
        // ============================================================================================

        [Fact]
        public void Lint_ApplyBuffMask_IsYellowNotConsumedByKind()
        {
            var def = Def(SkillPayloadKind.ApplyBuff, ("stat", "damage_pct"), ("mask", "tree"));
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByKind);
        }

        // ============================================================================================
        // G1 ④ TryAddPayloadParam 硬拒非本 kind 键
        // ============================================================================================

        [Fact]
        public void TryAddPayloadParam_RejectsNonKindKey()
        {
            var def = Def(SkillPayloadKind.ApplyBuff, ("stat", "damage_pct"));
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.NotConsumedByKind,
                SkillForgeEditing.TryAddPayloadParam(def, 0, "first_tick_delay", "0.5"));
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.NotConsumedByKind,
                SkillForgeEditing.TryAddPayloadParam(def, 0, "mask", "tree"));
        }

        [Fact]
        public void TryAddPayloadParam_AllowsConsumedKey()
        {
            var def = Def(SkillPayloadKind.Damage, ("scale", "1"));
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.Added,
                SkillForgeEditing.TryAddPayloadParam(def, 0, "stagger", "1.5"));
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.Added,
                SkillForgeEditing.TryAddPayloadParam(def, 0, "composition", "fire@0.5+slash@0.5"));
        }

        // ============================================================================================
        // G1 ② 候选按 kind 过滤
        // ============================================================================================

        [Fact]
        public void PayloadParamKeyCandidates_AreFilteredByKind()
        {
            var applyBuff = SkillForgeEditing.PayloadParamKeyCandidates(SkillPayloadKind.ApplyBuff);
            Assert.Contains("stat", applyBuff);
            Assert.Contains("max_stacks", applyBuff);
            // R3a2：cleanse_tag / first_tick_delay 已随机制删出全表 ⇒ apply_buff 候选里也没有
            Assert.DoesNotContain("cleanse_tag", applyBuff);
            Assert.DoesNotContain("first_tick_delay", applyBuff);
            Assert.DoesNotContain("mask", applyBuff);
            Assert.DoesNotContain("composition", applyBuff);

            var damage = SkillForgeEditing.PayloadParamKeyCandidates(SkillPayloadKind.Damage);
            Assert.Contains("composition", damage);
            // R3a2 留口键仍可写（语法白名单在）但零消费：候选表照旧列出，故只断言组合键与拒收面
            Assert.DoesNotContain("stat", damage);
        }

        // ============================================================================================
        // falloff 键登记 + 计划层解析
        // ============================================================================================

        private static ActiveSkillRowV2 Row(SkillPayloadKind kind, string paramRaw)
        {
            var payload = new SkillPayloadSpec(
                kind,
                SkillParamMap.FromDictionary(
                    new Dictionary<string, string>(StringComparer.Ordinal) { { "falloff", paramRaw } },
                    "falloff=" + paramRaw),
                kind.ToString().ToLowerInvariant() + ":falloff=" + paramRaw);
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_FALLOFF",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = Map("radius=5"),
                Delivery = SkillDelivery.Instant,
                Payloads = new List<SkillPayloadSpec> { payload },
            };
        }

        // ============================================================================================
        // P2 ShowMsg 语义错位：新枚举人话文案
        // ============================================================================================

        [Fact]
        public void Describe_NoSkillInSlot_PassiveSkill_DataMissing()
        {
            Assert.Equal("第 3 位没有魂技", SkillCastFailureRules.Describe(SkillCastFailure.NoSkillInSlot, "3"));
            Assert.Equal("被动魂技无需释放", SkillCastFailureRules.Describe(SkillCastFailure.PassiveSkill, null));
            Assert.Equal("技能数据缺失，请检查 Data/*.csv 是否完整", SkillCastFailureRules.Describe(SkillCastFailure.DataMissing, null));
        }

        // ============================================================================================
        // 组成值文法 @ 与 + 的 CSV 往返
        // ============================================================================================

        [Fact]
        public void Composition_RoundTripsThroughCsvPayloadList()
        {
            // 把 composition 写进 payload 原文，走完整语法层 → 组成解析，验证 @ 与 + 不撞 payload 分隔符
            string raw = "damage:scale=1.2,composition=fire@0.5+slash@0.5;dot:duration=3,composition=fire@1";
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(raw, out payloads, out error), error);
            Assert.Equal(2, payloads.Count);

            Assert.True(SkillParamRules.TryValidatePayload(payloads[0], out error), error);
            Assert.True(SkillParamRules.TryValidatePayload(payloads[1], out error), error);

            var row = new ActiveSkillRowV2
            {
                SkillId = "CUST_COMP_CSV",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = Map("radius=5"),
                Delivery = SkillDelivery.Instant,
                Payloads = payloads,
            };
            SkillPrimitivePlan plan;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            Assert.Equal(2, plan.Payloads[0].Composition.Ratios.Count);
            Assert.True(plan.Payloads[1].Composition.IsSingleType);
        }

        // ============================================================================================
        // 组成归一 / 异配方 lint（黄）
        // ============================================================================================

        [Fact]
        public void Lint_CompositionNotSumOne_IsYellowNormalized()
        {
            var def = Def(SkillPayloadKind.Damage, ("composition", "fire@2+lightning@6"));
            var issue = Assert.Single(
                SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YCompositionNormalized);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Contains("归一", issue.Message);
        }

        [Fact]
        public void Lint_CompositionInvalid_IsRed()
        {
            // lint 值校验：非法组成红（编辑器回弹），与计划编译期拒绝同口径
            var def = Def(SkillPayloadKind.Damage, ("composition", "holy@0.5"));
            var issue = Assert.Single(
                SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RCompositionInvalid);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Contains("词表", issue.Message);
        }

        [Fact]
        public void Lint_CompositionMixedRecipes_IsYellow()
        {
            var def = Def(SkillPayloadKind.Damage, ("composition", "fire@0.5+slash@0.5"));
            var second = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            second.Params["composition"] = "frost@1";
            def.Payloads.Add(second);

            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.YCompositionMixedRecipes);
        }

        [Fact]
        public void Lint_CompositionMultipleNormalized_IsMergedIntoOne()
        {
            // P3-4：同块多 composition 逐块重复 → 合并成一条归一黄（列效果块下标）
            var def = Def(SkillPayloadKind.Damage, ("composition", "fire@2+lightning@6"));
            var second = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            second.Params["composition"] = "frost@2+slash@6";
            def.Payloads.Add(second);

            var issues = SkillDefV3Lint.LintSingle(def).Issues;
            int normalizedCount = 0;
            SkillDefLintIssue theIssue = null;
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i].Code == SkillDefV3Lint.YCompositionNormalized) { normalizedCount++; theIssue = issues[i]; }
            }
            Assert.Equal(1, normalizedCount);
            // refine#3 P2：块下标 1-based（与卡片 UI 一致）
            Assert.Contains("第 1、2 个效果块", theIssue.Message);
        }

        [Fact]
        public void Lint_CompositionSameRecipe_IsNotWarned()
        {
            var def = Def(SkillPayloadKind.Damage, ("composition", "fire@0.5+slash@0.5"));
            var second = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            second.Params["composition"] = "fire@1+slash@1";
            def.Payloads.Add(second);

            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.YCompositionMixedRecipes);
        }

        // ============================================================================================
        // G3 位移空值豁免单源
        // ============================================================================================

        [Fact]
        public void DisplacementEmptyValue_IsTreatedAsUnset()
        {
            Assert.True(SkillParamRules.AllowsEmptyValueAsUnset(SkillDisplacementRules.DistanceModeKey));
            Assert.True(SkillParamRules.AllowsEmptyValueAsUnset(SkillDisplacementRules.DestinationModeKey));

            SkillDisplacementSpec spec;
            string error;
            Assert.True(SkillDisplacementRules.TryResolve("distance_mode=;destination_mode=", out spec, out error), error);
            Assert.True(spec.IsDefault);
        }

        // ============================================================================================
        // refine#3 P1：falloff 仅圆域形态消费
        // ============================================================================================

        private static SkillDefV3 DefWithTargeting(SkillTargeting targeting, SkillPayloadKind kind, params (string k, string v)[] pairs)
        {
            var def = Def(kind, pairs);
            def.Targeting = targeting;
            return def;
        }

        // ============================================================================================
        // refine#3 P2：WantsSound 三新枚举显式表态
        // ============================================================================================

        [Fact]
        public void WantsSound_ThreeNewEnums_ExplicitFalse()
        {
            Assert.False(SkillCastFailureRules.WantsSound(SkillCastFailure.NoSkillInSlot));
            Assert.False(SkillCastFailureRules.WantsSound(SkillCastFailure.PassiveSkill));
            Assert.False(SkillCastFailureRules.WantsSound(SkillCastFailure.DataMissing));
        }

        // ============================================================================================
        // refine#3 P2：ExecuteDot falloff 接线源码锁
        // ============================================================================================

        [Fact]
        public void SelfTest_ReflectionFailure_EntersTotalVerdict_SourceLock()
        {
            // refine#4：位移反射自检失败真进 SelfTest 总判定（不是只 LogError）
            string body = ExtractMethodBody(ReadSource("src", "DouluoDalu.cs"), "public static void Run()");
            Assert.True(body.IndexOf("bool reflectOk = reflectProblems.Count == 0", StringComparison.Ordinal) >= 0,
                "位移反射自检必须算 reflectOk 旗标");
            int failIdx = body.IndexOf("FAIL 总判定：位移反射依赖断链", StringComparison.Ordinal);
            Assert.True(failIdx >= 0, "位移反射断链必须进总判定 FAIL");
            int retIdx = body.IndexOf("return;", failIdx, StringComparison.Ordinal);
            Assert.True(retIdx >= 0, "位移反射断链 FAIL 之后必须 return（不静默放过）");
            int passIdx = body.IndexOf("PASS CSV health check", StringComparison.Ordinal);
            Assert.True(retIdx < passIdx, "位移反射断链 return 必须发生在 PASS CSV 之前（不得落到 PASS）");
        }

        private static SkillParamMap Map(string raw)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            string error;
            Assert.True(SkillParamSyntax.TryParsePairs(raw, ';', dict, out error), error);
            return SkillParamMap.FromDictionary(dict, raw);
        }

        // ============================================================================================
        // 源码锁 helper（照 SkillDisplacementFamilyTests 范式）
        // ============================================================================================

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ExtractMethodBody(string source, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(source, signature);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
