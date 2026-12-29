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
    /// 机制补齐波 · 批 1 · M5-part0（P0-7 次数型核销通道扩展 · 第 0 片）xUnit 契约。
    ///
    /// 本片交付面（规格 §5.2/§5.4）：`PayloadPlan` 新增**载荷域**字段 `AttackCharges`（键名 `attack_charges`
    /// = 核销次数；与投送域 `charges`（窗口次数）同名不同义、载荷域永不复用该名，B9 裁决）+ 四处承接
    /// （类字段 / 构造器 / `RescalePayload` / 段计划重建）+ 值域硬拒 + lint 红 `attack_charges_invalid`。
    ///
    /// **消费语义不在本片**：`StatusLedger.TryConsumeCharge`、`SkillPayloadExecutor.ApplySingleBuffEntry`
    /// 的 `chargeBased`/`Charges` 改写、`SkillChargeRules` 触发维单源、两个黄码
    /// （`charges_without_consumer` / `ally_charges_unsupported`）均由同批后续片（M5 消费语义片，
    /// 用例见 `SkillChargeRulesTests`）交付；本文件保留字段/值域/承接三段契约，
    /// 且第 ⑤ 条已随那片从「执行器零引用」tripwire 翻转为「两处调用点都传本字段」。
    /// 因此本文件一条运行时行为都不断言，只钉四件事：字段有没有、值对不对、非法值是否被拒、重建会不会丢。
    /// </summary>
    // 段旁表用例会写共享静态旁表（SkillSegmentPlanRegistry），与 SkillSegmentPlanTests 同一串行域。
    [Collection("StaticRuntimeState")]
    public sealed class AttackChargesPlanTests 
    {

        // ============================================================================================
        // 一、解析：键进计划（规格 §5.4-3「解析在 SkillPrimitivePlan 载荷分支」）
        // ============================================================================================

        [Fact]
        public void Parse_AttackCharges_LandsInPayloadPlan()
        {
            SkillPrimitivePlan plan = Compile(BuffDef("CUST_AC_PARSE", "damage_taken_pct", "3"));
            PayloadPlan p = plan.Payloads[0];

            Assert.Equal(SkillPayloadKind.ApplyBuff, p.Kind);
            Assert.Equal(3, p.AttackCharges);
            // 旧键语义不被新键夹带：没写 max_stacks 就还是缺省 1（T6 的逐位兼容前提）
            Assert.Equal(1, p.MaxStacks);
            Assert.Equal(50f, p.Value);
        }

        [Fact]
        public void Default_IsZero_WhenKeyAbsent_SoOldDefinitionsKeepOldSemantics()
        {
            // 基线/存量定义都不带本键 ⇒ 字段恒 0（M5 消费点据此仍走「旧三 stat 判据」分支 = 逐位旧行为）
            Assert.Equal(0, Compile(BuffDef("CUST_AC_LEGACY1", "next_attack_pct", null)).Payloads[0].AttackCharges);
            Assert.Equal(0, Compile(BuffDef("CUST_AC_LEGACY2", "shield_hp", null)).Payloads[0].AttackCharges);
            Assert.Equal(0, Compile(BuffDef("CUST_AC_LEGACY3", "move_speed_pct", null)).Payloads[0].AttackCharges);

            // 其它效果块（damage）不带本键 ⇒ 同样恒 0
            Assert.Equal(0, Compile(DamageDef("CUST_AC_LEGACY4")).Payloads[0].AttackCharges);
        }

        [Fact]
        public void Key_IsAllowedByApplyBuffOnly_AndOtherKindsHardRejectAtCompile()
        {
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.ApplyBuff, SkillParamRules.AttackChargesKey));
            foreach (SkillPayloadKind kind in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                if (kind == SkillPayloadKind.ApplyBuff) continue;
                Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(kind, SkillParamRules.AttackChargesKey),
                    kind + " 不该消费载荷域 attack_charges（核销次数只挂在状态条目上）");
            }

            // 编译层硬拒（不是静默忽略）：伤害块写本键 ⇒ 整条定义编译失败（T8 的编译层一半）
            SkillDefV3 def = BaseDef("CUST_AC_DAMAGE_KEY");
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1";
            dmg.Params[SkillParamRules.AttackChargesKey] = "3";
            def.Payloads.Add(dmg);

            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillDefV3Migrator.TryCompile(def, out plan, out error));
            Assert.Null(plan);
            Assert.Contains("不接受参数 '" + SkillParamRules.AttackChargesKey + "'", error);
        }

        // ============================================================================================
        // 二、值域：整数 [1, 99]，越界/非整数一律编译错（不静默钳制）
        // ============================================================================================

        [Theory]
        [InlineData("1", 1)]
        [InlineData("3", 3)]
        [InlineData("99", 99)]
        public void ValueDomain_AcceptsIntegerInRange(string raw, int expected)
        {
            SkillPrimitivePlan plan = Compile(BuffDef("CUST_AC_OK" + expected, "damage_taken_pct", raw));
            Assert.Equal(expected, plan.Payloads[0].AttackCharges);
        }

        [Theory]
        [InlineData("0")]     // 0 只作「未声明」哨兵：显式写 0 = 无操作，按 <1 红（规格 §5.4-8）
        [InlineData("-1")]
        [InlineData("2.5")]   // 非整数
        [InlineData("100")]   // 上限 99（单源 SkillParamRules.MaxAttackCharges）
        [InlineData("abc")]
        public void ValueDomain_RejectsOutOfRange(string raw)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillDefV3Migrator.TryCompile(BuffDef("CUST_AC_BAD", "damage_taken_pct", raw), out plan, out error));
            Assert.Null(plan);
            Assert.Contains(SkillParamRules.AttackChargesKey, error);

            // 上限被「拦住」而不是「默默改成 99」：错误文案报实际值与合法上限
            if (raw == "100")
            {
                Assert.Contains("99", error);
                Assert.Contains("100", error);
            }
            if (raw == "2.5" || raw == "abc")
            {
                Assert.Contains("整数", error);
            }
        }

        [Fact]
        public void ValueDomain_UpperBoundConstantIsTheSingleSource()
        {
            // 上限不是一个散落的魔数：语法层与 lint 红共读同一个常量（改上限只需改这一处）
            Assert.Equal(99, SkillParamRules.MaxAttackCharges);
            string enums = ReadSource("src/Core/SkillV2Enums.cs");
            Assert.Contains("CheckRange(spec.Params, AttackChargesKey, 1f, MaxAttackCharges", enums);
            string lint = ReadSource("src/Core/SkillDefV3Lint.cs");
            Assert.Contains("SkillParamRules.MaxAttackCharges", lint);
        }

        // ============================================================================================
        // 三、承接②③：年份重建（RescalePayload）与段计划重建都不丢字段
        // ============================================================================================

        // ============================================================================================
        // 四、lint：`attack_charges_invalid`（红）只在值域越界时出，且不抢别的红的活
        // ============================================================================================

        [Theory]
        [InlineData("3", false)]
        [InlineData("99", false)]
        [InlineData("0", true)]
        [InlineData("100", true)]
        [InlineData("2.5", true)]
        [InlineData("-1", true)]
        public void Lint_RedOnlyForOutOfDomainValues(string raw, bool expectRed)
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(BuffDef("CUST_AC_LINT", "damage_taken_pct", raw));
            SkillDefLintIssue issue = FindCode(report, SkillDefV3Lint.RAttackChargesInvalid);
            Assert.Equal(expectRed, issue != null);
            if (!expectRed) return;

            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Contains("核销次数", issue.Message);       // 标签人话化（不是英文 wire 原样回退）
            Assert.Contains("1", issue.Suggestion);           // 建议区给出合法区间
            Assert.Contains("99", issue.Suggestion);
        }

        [Fact]
        public void Lint_NonNumber_IsReportedOnce_NotAsAttackChargesInvalid()
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(BuffDef("CUST_AC_LINT2", "damage_taken_pct", "abc"));
            Assert.Null(FindCode(report, SkillDefV3Lint.RAttackChargesInvalid));       // 值域红不抢「非数字」的活
            Assert.NotNull(FindCode(report, SkillDefV3Lint.RParamValueNotNumber));     // 由既有单源接管
        }

        [Fact]
        public void Lint_WrongKind_IsYellowNotConsumedByKind_NotValueDomainRed()
        {
            SkillDefV3 def = BaseDef("CUST_AC_LINT3");
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1";
            dmg.Params[SkillParamRules.AttackChargesKey] = "3";
            def.Payloads.Add(dmg);

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            // 值本身合法（3）⇒ 值域红不该出；「写错块」由 per-kind 单源黄字说一次（两层分开说）
            Assert.Null(FindCode(report, SkillDefV3Lint.RAttackChargesInvalid));
            Assert.NotNull(FindCode(report, SkillDefV3Lint.YParamNotConsumedByKind));
        }

        // ============================================================================================
        // 五、源码锁：键名单源 + 四处承接实体都在 + 执行器两处调用点都传本字段（消费语义见 SkillChargeRulesTests）
        // ============================================================================================

        [Fact]
        public void SourceLock_KeyNameHasSingleLiteral_AndEveryCarryPointIsPresent()
        {
            string enums = ReadSource("src/Core/SkillV2Enums.cs");
            string plan = ReadSource("src/Core/SkillPrimitivePlan.cs");
            string lint = ReadSource("src/Core/SkillDefV3Lint.cs");
            string labels = ReadSource("src/Core/SkillForgeFieldLabels.cs");
            string executor = ReadSource("src/SkillPayloadExecutor.cs");

            // ① 键名单源：全仓 src 只允许「常量定义」一处裸字面量（其余引用一律走 AttackChargesKey）——
            //    想改键名只需改一处；任何地方手写第二份字面量，本锁即红（防两域键名悄悄串味）
            Assert.Equal(1, CountOccurrences(AllSrcText(), "\"attack_charges\""));
            Assert.Contains("public const string AttackChargesKey = \"attack_charges\";", enums);

            // ② 登记面四链（缺一条 = 写不进去 / 校验不到 / 标签英文）
            Assert.Contains("AttackChargesKey",
                SourceLockKit.ExtractBracedBlockAfter(enums,
                    "public static readonly IReadOnlyList<string> PayloadParamKeys = new[]", "PayloadParamKeys"));
            Assert.Contains("AttackChargesKey",
                SourceLockKit.ExtractMethodBody(enums, "private static HashSet<string> AllowedPayloadKeys(SkillPayloadKind kind)"));
            Assert.Contains("AttackChargesKey",
                SourceLockKit.ExtractBracedBlockAfter(enums,
                    "private static readonly HashSet<string> s_payloadInteger = ToSet(new[]", "s_payloadInteger"));
            Assert.Contains("AttackChargesKey",
                SourceLockKit.ExtractBracedBlockAfter(enums,
                    "private static readonly HashSet<string> s_numericParamKeys = ToSet(new[]", "s_numericParamKeys"));
            Assert.Contains("case SkillParamRules.AttackChargesKey: return \"核销次数\";", labels);

            // ③ 四处承接的实体：类字段 / 构造器赋值（复制构造）/ 解析 / RescalePayload
            Assert.Contains("public readonly int AttackCharges;", plan);
            Assert.Contains("AttackCharges = attackCharges;", plan);
            Assert.Contains("ReadInt(map, SkillParamRules.AttackChargesKey, 0)", plan);
            Assert.Contains("p.AttackCharges",
                SourceLockKit.ExtractMethodBody(plan,
                    "private static PayloadPlan RescalePayload(PayloadPlan p, float rangeMul, float durationMul, float stacksMul)"));

            // ④ 构造器参数**必填**（无默认值）：未来 M1 的 `RescaledForQuality` 想漏掉承接就是编译错，
            //    而不是「静默归 0」（规格 §5.4-2 ④ 的兜底机制——比注释承诺可靠）
            Assert.Contains("int attackCharges,", plan);
            Assert.DoesNotContain("int attackCharges =", plan);

            // ⑤ M5 消费语义片已落地（原 tripwire 到此翻转）：执行器**必须**引用本字段——
            //    两个 buffStat 调用点各传一次（漏传 = 该 stat 退化成旧口径，静默不扣次）
            Assert.Equal(2, CountOccurrences(executor, "p.AttackCharges"));

            // ⑥ lint 红码只此一处定义（码值字面量单源）
            Assert.Contains("public const string RAttackChargesInvalid = \"attack_charges_invalid\";", lint);
        }

        // ============================================================================================
        // 构造辅助
        // ============================================================================================

        /// <summary>`apply_buff` 单块定义（stat/value=50/duration=60；<paramref name="attackCharges"/> 为 null 则不写本键）。</summary>
        private static SkillDefV3 BuffDef(string skillId, string stat, string attackCharges)
        {
            SkillDefV3 def = BaseDef(skillId);
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = stat;
            buff.Params["value"] = "50";
            buff.Params["duration"] = "60";
            if (attackCharges != null) buff.Params[SkillParamRules.AttackChargesKey] = attackCharges;
            def.Payloads.Add(buff);
            return def;
        }

        private static SkillDefV3 DamageDef(string skillId)
        {
            SkillDefV3 def = BaseDef(skillId);
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1";
            def.Payloads.Add(dmg);
            return def;
        }

        private static SkillDefV3 BaseDef(string skillId)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "核销次数测试技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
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

        /// <summary>全仓 `src/**.cs` 原文拼接（键名字面量全域普查用；单字面量锁）。</summary>
        private static string AllSrcText()
        {
            string srcRoot = Path.Combine(RepoRoot(), "src");
            Assert.True(Directory.Exists(srcRoot), "找不到源码根：" + srcRoot);
            var sb = new StringBuilder();
            string[] files = Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);   // 顺序确定 ⇒ 失败信息可复现
            for (int i = 0; i < files.Length; i++)
            {
                sb.Append(new UTF8Encoding(false).GetString(File.ReadAllBytes(files[i]))).Append('\n');
            }
            return sb.ToString();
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
