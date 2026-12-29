using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // v3.2 第 3 步：额度（成长预算）纯函数 + 施放硬闸。公式 = BaseBudget + Σ RingTierIndex(魂环年份)。
    // 宿主接线（SkillSystem 施放入口 / cfg 两键）离线不可测的部分走源码锁（见本文件尾）。
    // L.UseEnglish 注入残留会串类 → 与 AffixTests 等同放 StaticRuntimeState collection 串行。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class PlayerBudgetRulesTests : IDisposable
    {
        private readonly bool _origEnglish;

        public PlayerBudgetRulesTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static List<AbsorbedRingRecord> Rings(params int[] years)
        {
            var list = new List<AbsorbedRingRecord>();
            if (years == null) return list;
            for (int i = 0; i < years.Length; i++) list.Add(new AbsorbedRingRecord { Year = years[i] });
            return list;
        }

        private static int[] Repeat(int count, int year)
        {
            var arr = new int[count];
            for (int i = 0; i < count; i++) arr[i] = year;
            return arr;
        }

        // ============================================================================================
        // 表驱动：设计稿 §3.1 表逐行 + 混合环示例 + 六档边界阶梯（复用 RingTierIndex 单源的间接证据）
        // ============================================================================================

        public static IEnumerable<object[]> BudgetRows()
        {
            yield return new object[] { Repeat(0, 100), 0, 20f, "0 环新手 = 纯基础" };
            yield return new object[] { Repeat(9, 100), 9, 29f, "9 环全百年（tier1）≈阈值线" };
            yield return new object[] { Repeat(9, 10000), 27, 47f, "9 环全万年（tier3）1.5 倍创作空间" };
            yield return new object[] { Repeat(9, 100000), 36, 56f, "9 环全十万年（tier4）接近 2 倍" };
            yield return new object[] { Repeat(9, 1000000), 45, 65f, "9 环全百万年（tier5）上限" };
            yield return new object[] { new[] { 10, 100, 1000, 10000, 100000, 1000000 }, 15, 35f, "混合六档环示例" };
            yield return new object[] { new[] { 99, 100, 999, 1000, 9999, 10000, 99999, 100000, 999999, 1000000 }, 25, 45f, "六档边界阶梯（与 RingTierIndex 同边界）" };
        }

        [Theory]
        [MemberData(nameof(BudgetRows))]
        public void BudgetFor_TableDriven(int[] years, int expectedTierSum, float expectedBudget, string label)
        {
            var rings = Rings(years);
            Assert.True(expectedTierSum == PlayerBudgetRules.RingTierSum(rings), label + "（tier 合计）");
            Assert.True(expectedBudget == PlayerBudgetRules.BudgetFor(PlayerBudgetRules.DefaultBaseBudget, rings), label + "（额度）");
        }

        [Fact]
        public void BudgetFor_NullRings_BaseOnly()
        {
            Assert.Equal(PlayerBudgetRules.DefaultBaseBudget, PlayerBudgetRules.BudgetFor(PlayerBudgetRules.DefaultBaseBudget, null));
        }

        // ============================================================================================
        // 出厂常量（Core 默认值单源；cfg 缺省从它派生）
        // ============================================================================================

        [Fact]
        public void DefaultConstants_AreTwentyAndGateOn()
        {
            Assert.Equal(20f, PlayerBudgetRules.DefaultBaseBudget);
            Assert.True(PlayerBudgetRules.DefaultGateEnabled);
        }

        // ============================================================================================
        // 施放硬闸判定（Score > Budget 拒 + ReasonKey；等分放行；开关关旁路）
        // ============================================================================================

        [Fact]
        public void Evaluate_ScoreBelowBudget_Allowed_NoReasonKey()
        {
            PlayerBudgetVerdict v = PlayerBudgetRules.Evaluate(10f, PlayerBudgetRules.DefaultBaseBudget, Rings(100), true);
            Assert.True(v.Allowed);
            Assert.False(v.Denied);
            Assert.Equal("", v.ReasonKey);
        }

        [Fact]
        public void Evaluate_ScoreEqualsBudget_Allowed_BoundaryInclusive()
        {
            // 0 环 → 额度 = 基础 20；20 分技能放行（严格大于才拒，设计稿「> 额度」口径）
            PlayerBudgetVerdict v = PlayerBudgetRules.Evaluate(20f, PlayerBudgetRules.DefaultBaseBudget, Rings(), true);
            Assert.True(v.Allowed);
            Assert.Equal("", v.ReasonKey);
        }

        [Fact]
        public void Evaluate_ScoreAboveBudget_Denied_WithReasonKey()
        {
            PlayerBudgetVerdict v = PlayerBudgetRules.Evaluate(21f, PlayerBudgetRules.DefaultBaseBudget, Rings(), true);
            Assert.False(v.Allowed);
            Assert.True(v.Denied);
            Assert.Equal("soulbudget_deny_detail", v.ReasonKey);
            Assert.Equal(PlayerBudgetRules.DenyReasonKey, v.ReasonKey);
        }

        [Fact]
        public void Evaluate_ThresholdThirty_VsNineHundredYearRings_Denied()
        {
            // 设计稿 §3.3 表：9 环全百年额度 29 < 阈值 30 → 阈值线技能被拒（额度到位前用不了）
            PlayerBudgetVerdict v = PlayerBudgetRules.Evaluate(30f, PlayerBudgetRules.DefaultBaseBudget, Rings(Repeat(9, 100)), true);
            Assert.True(v.Denied);
            Assert.Equal(29f, v.Budget);
        }

        [Fact]
        public void Evaluate_GateDisabled_BypassesEvenWayOver()
        {
            // cfg 额度闸开关=关 → 施放硬闸跳过（旁路，房主锁）；数字仍完整给出供提示/审计
            PlayerBudgetVerdict v = PlayerBudgetRules.Evaluate(1000f, PlayerBudgetRules.DefaultBaseBudget, Rings(), false);
            Assert.True(v.Allowed);
            Assert.Equal("", v.ReasonKey);
            Assert.Equal(1000f, v.Score);
            Assert.Equal(20f, v.Budget);
        }

        [Fact]
        public void Evaluate_VerdictCarriesFullNumbers()
        {
            // 拒绝提示与审计共用同一实例口径：Score/Budget/BaseBudget/RingTierSum 全带出
            PlayerBudgetVerdict v = PlayerBudgetRules.Evaluate(50f, PlayerBudgetRules.DefaultBaseBudget, Rings(100, 10000), true);
            Assert.True(v.Denied);
            Assert.Equal(50f, v.Score);
            Assert.Equal(20f, v.BaseBudget);
            Assert.Equal(4, v.RingTierSum); // 百年1 + 万年3
            Assert.Equal(24f, v.Budget);
        }

        // ============================================================================================
        // 拒绝人话单源（本地化键 + 数字拼接；宿主只透传不拼串）
        // ============================================================================================

        [Fact]
        public void DenyDetail_ComposesNumbersViaLocalizationKey()
        {
            L.UseEnglish = false;
            PlayerBudgetVerdict v = PlayerBudgetRules.Evaluate(47f, PlayerBudgetRules.DefaultBaseBudget, Rings(Repeat(9, 100)), true);
            Assert.True(v.Denied);
            string detail = PlayerBudgetRules.DenyDetail(v);
            Assert.Contains("47", detail);
            Assert.Contains("29", detail); // 基础 20 + 百年×9 = 29
            Assert.Contains("20", detail);
            Assert.Contains("9", detail);  // 魂环档合计
            Assert.Contains("额度", detail);
        }

        [Fact]
        public void DenyDetail_EnglishWhenEnabled()
        {
            L.UseEnglish = true;
            PlayerBudgetVerdict v = PlayerBudgetRules.Evaluate(30f, PlayerBudgetRules.DefaultBaseBudget, Rings(), true);
            Assert.Contains("Needs", PlayerBudgetRules.DenyDetail(v));
            L.UseEnglish = false;
        }

        // ============================================================================================
        // 源码锁：cfg 缺省值单源派生 / RingTierIndex 复用 / 双闸分层注释 / 施放硬闸接线
        // 微补轮口径：锁断言一律先 StripComments 剔注释（注释满足锁 = 假绿，先例 AimFeedbackRulesTests）；
        // 每把锁配变异自证负控（删真实代码/回落分支/闩制造红，禁以插入注释文本制造红）。
        // ============================================================================================

        [Fact]
        public void SourceLock_CfgDefaultsDeriveFromCoreConstants()
        {
            string src = StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillGovernanceConfig.cs")));
            Assert.True(CfgDefaultsInvariant(src),
                "cfg 缺省值必须从 Core 出厂常量单源派生（剔注释锁）；访问器回落与负值收敛分支不可删");
        }

        [Fact]
        public void SourceLock_CfgBind_CommentDoesNotSatisfyLock()
        {
            // M1 负控：把真 Bind 注释掉（留注释文本）→ 剔注释后锁必须红（禁注释满足锁，防两键静默消失无红灯）
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillGovernanceConfig.cs"));
            string mutated = raw.Replace(
                "CfgBudgetBase = plugin.Config.Bind(\"治理-成长预算\", \"基础额度\", PlayerBudgetRules.DefaultBaseBudget,",
                "// CfgBudgetBase = plugin.Config.Bind(\"治理-成长预算\", \"基础额度\", PlayerBudgetRules.DefaultBaseBudget,");
            Assert.True(mutated != raw, "变异自证：真 Bind 行未命中替换");
            Assert.False(CfgDefaultsInvariant(StripComments(mutated)), "注释里的 Bind 字样必须不能满足锁");
        }

        [Fact]
        public void SourceLock_BudgetBaseValue_ClampRemoval_IsCaught()
        {
            // M2 负控：删负值收敛（坏 cfg 负值直穿改废成长线）→ 锁红
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillGovernanceConfig.cs"));
            string mutated = raw.Replace(
                "return v < 0f ? PlayerBudgetRules.DefaultBaseBudget : v;",
                "return v;");
            Assert.True(mutated != raw, "变异自证：负值收敛分支未命中替换");
            Assert.False(CfgDefaultsInvariant(StripComments(mutated)), "删除负值收敛必须被锁判红");
        }

        [Fact]
        public void SourceLock_RingTierIndexReuse_NoBoundaryLiterals()
        {
            // 年份档单源复用锁：额度求和必须走 MonsterScalingRules.RingTierIndex，
            // 本类不得另写年份边界字面量（1000 覆盖 10000/100000/1000000 子串，注释已剔除干净）
            string src = StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "PlayerBudgetRules.cs")));
            Assert.Contains("MonsterScalingRules.RingTierIndex", src);
            Assert.DoesNotContain("1000", src);
            Assert.DoesNotContain("1000000", src);
        }

        [Fact]
        public void SourceLock_TwoGateLayersCommentPresent()
        {
            // 双闸分层注释锁：钳制 = 绝对天花板、额度 = 个人成长线，谁也不能替代谁（防两闸被合并/误删）
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "PlayerBudgetRules.cs"));
            Assert.Contains("钳制", src);
            Assert.Contains("绝对天花板", src);
            Assert.Contains("个人成长线", src);
            Assert.Contains("谁也不能替代谁", src);
            // M4 副本防漂移：宿主侧只引用 Core 口径，不逐字重复全文（真源只在 Core 一份）
            string host = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            Assert.True(HostTwoLayerCommentInvariant(host),
                "SkillSystem 侧必须只引用 Core 双闸分层口径，不逐字重复全文");
        }

        [Fact]
        public void SourceLock_TwoGateLayers_HostDuplicate_IsCaught()
        {
            // M4 负控：宿主侧把短引用改回逐字副本 → 锁红
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string mutated = raw.Replace(
                "                // 两层关系口径引用 Core：PlayerBudgetRules.cs 顶部「双闸分层」注释（本侧不重复全文，",
                "                // 两层关系（与治理钳制互不替代）：钳制 = 绝对天花板（SkillGovernanceRules/RuntimeLimits");
            Assert.True(mutated != raw, "变异自证：短引用行未命中替换");
            Assert.False(HostTwoLayerCommentInvariant(mutated), "宿主侧逐字副本必须被锁判红");
        }

        [Fact]
        public void SourceLock_EvaluateReusesBudgetFor()
        {
            // M3 单源锁：Evaluate 的额度必须调 BudgetFor（公式只此一份，禁 baseBudget + RingTierSum 各写一处）
            string src = StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "PlayerBudgetRules.cs")));
            Assert.True(BudgetFormulaSingleSourceInvariant(src), "Evaluate 必须调 BudgetFor 单源算额度");
        }

        [Fact]
        public void SourceLock_Evaluate_FormulaFork_IsCaught()
        {
            // M3 负控：Evaluate 改回内联公式（与 BudgetFor 分叉）→ 锁红
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "PlayerBudgetRules.cs"));
            string mutated = raw.Replace(
                "verdict.Budget = BudgetFor(baseBudget, rings);",
                "verdict.Budget = baseBudget + verdict.RingTierSum;");
            Assert.True(mutated != raw, "变异自证：BudgetFor 调用未命中替换");
            Assert.False(BudgetFormulaSingleSourceInvariant(StripComments(mutated)), "公式分叉必须被锁判红");
        }

        [Fact]
        public void SourceLock_DenyDetail_TwoDecimalPrecision()
        {
            // M6：拒绝提示数字两位小数（显示口径先例 SkillForgeDescription "0.##"）
            string src = StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "PlayerBudgetRules.cs")));
            Assert.True(DenyDetailPrecisionInvariant(src), "拒绝提示数字格式必须两位小数");
        }

        [Fact]
        public void SourceLock_DenyDetail_PrecisionRegression_IsCaught()
        {
            // M6 负控：格式退回 "0.#" → 锁红
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "PlayerBudgetRules.cs"));
            string mutated = raw.Replace(
                "value.ToString(\"0.##\", CultureInfo.InvariantCulture)",
                "value.ToString(\"0.#\", CultureInfo.InvariantCulture)");
            Assert.True(mutated != raw, "变异自证：格式串未命中替换");
            Assert.False(DenyDetailPrecisionInvariant(StripComments(mutated)), "格式精度回退必须被锁判红");
        }

        [Fact]
        public void SourceLock_CastGateWired_CustomOnly_BeforeCostAndGate()
        {
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string src = StripComments(raw);
            // 积分片 a（H4）：施放路径的额度判据已从 PlayerBudgetRules.Evaluate 翻成「剩余积分 < 0」，
            // 且仍然只算分不拒绝（禁止在此恢复拒绝分支）。
            Assert.DoesNotContain("PlayerBudgetRules.Evaluate(", src);
            Assert.Contains("SkillForgeBudget.Score(budgetDef)", src);
            Assert.Contains("score.Value < 0f", src);
            Assert.DoesNotContain("return false; // budget", src);
            // fail-open 留证仍在（判不了就不改变旧行为）
            Assert.Contains("fail-open", raw);
        }

        [Fact]
        public void SourceLock_CastGate_CommentCallDoesNotSatisfyLock()
        {
            // M1 负控改造：把「剩余积分 < 0」判据注释掉后，判据串不得再出现在剔注释文本里。
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string mutated = raw.Replace(
                "if (score.HasValue && score.Value < 0f)",
                "// if (score.HasValue && score.Value < 0f)");
            Assert.True(mutated != raw, "变异自证：判据行未命中替换");
            Assert.DoesNotContain("score.Value < 0f", StripComments(mutated));
        }

        [Fact]
        public void SourceLock_BudgetFailOpen_OnceLatchPresent()
        {
            // M5：fail-open 日志必须过 once 闩（施放高频路径防刷屏；同 s_auditedMissingResolveDefs 口径）
            string src = StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs")));
            Assert.True(FailOpenLatchInvariant(src, out string why), why);
        }

        [Fact]
        public void SourceLock_BudgetFailOpen_LatchRemoval_IsCaught()
        {
            // M5 负控：去掉 once 闩直接日志 → 锁红
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string mutated = raw.Replace(
                "if (s_auditedBudgetFailOpenIds.Add(skill.SkillId ?? \"\"))",
                "if (true)");
            Assert.True(mutated != raw, "变异自证：once 闩未命中替换");
            Assert.False(FailOpenLatchInvariant(StripComments(mutated), out _), "去掉 once 闩必须被锁判红");
        }

        [Fact]
        public void SourceLock_EditorSaveHookMarkerOnly_ZeroImplementation()
        {
            // 创作预校验软提示归第 5 步编辑器批：本单只在保存点留接线注释，代码侧零实装
            string panel = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillForgePanel.cs"));
            int marker = panel.IndexOf("创作预校验软提示", StringComparison.Ordinal);
            Assert.True(marker >= 0, "第 5 步接线点注释缺失（OnSaveToLibrary）");
            int save = panel.IndexOf("SkillForgeLibraryStore.Save(def)", marker, StringComparison.Ordinal);
            Assert.True(save > marker, "接线点注释必须在保存调用之前");
            string codeOnly = StripComments(panel.Substring(marker, save - marker));
            Assert.DoesNotContain("PlayerBudgetRules.Evaluate(", codeOnly);
            Assert.DoesNotContain("SkillCastFailureFeedback", codeOnly);
        }

        // ============================================================================================
        // 源码锁不变式（正测与变异自证共用，变异逐条实测真红）
        // ============================================================================================

        private static bool CfgDefaultsInvariant(string src)
        {
            return src.Contains("\"治理-成长预算\", \"基础额度\", PlayerBudgetRules.DefaultBaseBudget")
                && src.Contains("\"治理-成长预算\", \"额度闸开关\", PlayerBudgetRules.DefaultGateEnabled")
                // 缺省值禁在 Bind 处另写一份（Core 出厂常量单源派生）
                && !src.Contains("\"基础额度\", 20f")
                && !src.Contains("\"额度闸开关\", true")
                // 访问器回落 Core 默认（坏绑定不把闸悄悄关掉、不改废成长线）
                && src.Contains("public static float BudgetBaseValue()")
                && src.Contains("public static bool BudgetGateEnabled()")
                // M2：坏 cfg 负值收敛回 Core 默认（删收敛分支 = 锁红）
                && src.Contains("return v < 0f ? PlayerBudgetRules.DefaultBaseBudget : v;");
        }

        private static bool HostTwoLayerCommentInvariant(string host)
        {
            return host.Contains("两层关系口径引用 Core")
                && !host.Contains("绝对天花板（SkillGovernanceRules/RuntimeLimits");
        }

        private static bool BudgetFormulaSingleSourceInvariant(string src)
        {
            return src.Contains("verdict.Budget = BudgetFor(baseBudget, rings);")
                && !src.Contains("verdict.Budget = baseBudget");
        }

        private static bool DenyDetailPrecisionInvariant(string src)
        {
            return src.Contains("value.ToString(\"0.##\", CultureInfo.InvariantCulture)")
                && !src.Contains("value.ToString(\"0.#\", CultureInfo.InvariantCulture)");
        }

        private static bool CastGateFeedbackSingleSourceInvariant(string src)
        {
            return src.Contains("SkillCastFailure.SoulBudget")
                && src.Contains("PlayerBudgetRules.DenyDetail(budgetVerdict)")
                && src.Contains("SkillGovernanceConfig.BudgetBaseValue()")
                && src.Contains("SkillGovernanceConfig.BudgetGateEnabled()")
                && src.Contains("SkillDefinitionLookup.Find(skill.SkillId)")   // S4：回查含内置（否则内置技 fail-open 绕闸）
                && src.Contains("SkillForgeBudget.Score(budgetDef)");
        }

        private static bool FailOpenLatchInvariant(string src, out string why)
        {
            why = "";
            if (!src.Contains("private static readonly HashSet<string> s_auditedBudgetFailOpenIds"))
            {
                why = "fail-open once 闩字段缺失";
                return false;
            }
            int warn = src.IndexOf("[Skills] 额度闸查不到定义，跳过（fail-open）", StringComparison.Ordinal);
            if (warn < 0) { why = "fail-open 日志缺失"; return false; }
            int latch = src.LastIndexOf("s_auditedBudgetFailOpenIds.Add(", warn, StringComparison.Ordinal);
            if (latch < 0 || latch >= warn) { why = "fail-open 日志必须过 once 闩"; return false; }
            return true;
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）。旧拷贝不识别字符串，会把 `Data/*.csv` 这类字符串里的 `/*` 当块注释入口吃掉后文；本文件实际输入（Core/PlayerBudgetRules、SkillGovernanceConfig、SkillSystem、SkillForgePanel 片段）逐字节不变，委托后更稳。</summary>
        private static string StripComments(string src)
        {
            return SourceLockKit.StripComments(src);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
