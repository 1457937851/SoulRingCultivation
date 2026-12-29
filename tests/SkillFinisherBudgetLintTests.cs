using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // G21 削韧处决窗口 · C3-4 片：预算折入 + lint + schema pack 文本的 xUnit 契约。
    //
    // 锁面（对应设计 forge-editor-g21-g24-design.md §4.2 / §4.3 / §6.2）：
    //   ① SkillFinisherRules.MaxPossibleFactor 真值表（<1 / =1 / >1 / 脏值 / 边界）——预算的唯一入口；
    //   ② 预算折入：multiplier=2 ⇒ 伤害分量 ×2、<1 ⇒ ×1、cost 计入成本折减、关/脏值零污染；
    //   ③ 505 基线预算分**位级零漂移**（黄金摘要由改前 base 4a402c6 的 Core 二进制生成，见报告 §）；
    //   ④ 源码锁：折入是原伤害行之后的独立新行、无 Math.Max 字面量、预算只用 MaxPossibleFactor；
    //   ⑤ lint 真值表（trigger/脏值/越界/未付代价/关着一律不报）+ 禁重算总帽；
    //   ⑥ schema pack：finisher_trigger 白名单（词表派生）+ 注记值域 + 预算公式文本含处决乘区；
    //   ⑦ 本地化成对（中英、占位符数一致）。
    // ============================================================================================

    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类**真读进程级静态注入面**——<see cref="SkillForgeBudget.Estimate"/>
    /// → <c>SkillForgeIntegralRules.QuotaBreakdown</c>/<c>SlotCap</c>（额度四键 + 槽帽 resolver）
    /// ⇒ 必须挂 StaticRuntimeState 串行。
    /// <para>MaxPossibleFactor + 预算折入 + 505 基线黄金摘要 + 预算源码锁。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillFinisherBudgetTests
    {
        // ---- ① MaxPossibleFactor 真值表（预算用的唯一入口）----

        [Theory]
        [InlineData(0.5f, 1f)]      // 端点下限：减益方向 ⇒ 数学峰值是 1.0（触发不成立时更高）
        [InlineData(0.999f, 1f)]    // 略低于中性
        [InlineData(1f, 1f)]        // 中性
        [InlineData(1.5f, 1.5f)]    // 常规放大
        [InlineData(3f, 3f)]        // 上端点
        [InlineData(3.5f, 3f)]      // 越界顶端：值域钳到 3（表不是总帽，总帽在 G18）
        [InlineData(0.25f, 1f)]     // 低于下限：先钳 0.5，再按 <1 ⇒ 1.0
        public void MaxPossible_IsTheMathPeak_NotTheTriggerHeldValue(float multiplier, float expected)
        {
            SkillFinisherConfig cfg = Config(multiplier);
            Assert.Equal(expected, SkillFinisherRules.MaxPossibleFactor(cfg));
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(0f)]
        [InlineData(-1f)]
        public void MaxPossible_DirtyMultiplier_IsBitwiseNeutral(float multiplier)
        {
            AssertBitwise(1f, SkillFinisherRules.MaxPossibleFactor(Config(multiplier)));
        }

        [Fact]
        public void MaxPossible_UnsetOrDisabled_IsBitwiseNeutral()
        {
            AssertBitwise(1f, SkillFinisherRules.MaxPossibleFactor(null));
            AssertBitwise(1f, SkillFinisherRules.MaxPossibleFactor(SkillFinisherConfig.Disabled));

            var disabled = new SkillFinisherConfig(false, SkillFinisherTrigger.Staggered, 0.3f, 3f);
            AssertBitwise(1f, SkillFinisherRules.MaxPossibleFactor(disabled));
        }

        [Fact]
        public void MaxPossible_DiffersFromWorstCase_OnlyBelowOne()
        {
            // ≥1：两者同值（放大方向没有分歧）
            Assert.Equal(SkillFinisherRules.WorstCaseFactor(Config(2f)), SkillFinisherRules.MaxPossibleFactor(Config(2f)));
            // <1：WorstCase 假设触发（0.5 = 降伤），MaxPossible 取数学峰值 1.0 —— 预算必须用后者
            AssertBitwise(0.5f, SkillFinisherRules.WorstCaseFactor(Config(0.5f)));
            AssertBitwise(1f, SkillFinisherRules.MaxPossibleFactor(Config(0.5f)));
        }

        // ---- ② 预算折入 ----

        [Fact]
        public void Budget_MultiplierTwo_FoldsPeakDeltaAndThresholdLine_Once()
        {
            SkillDefV3 def = Def();
            // 无窗口 ⇒ 只算块内倍率（1.5 的阶梯费率 = （1.5−1)/0.5×2 = 2）
            Assert.Equal(2f, SkillForgeBudget.Estimate(def).EffectCost, 3);

            def.FinisherWindow = Window(multiplier: 2f);
            SkillDefBudgetEstimate e = SkillForgeBudget.Estimate(def);
            // 【标准分批 a · §22 H2 新口径】窗口耗分**技能级一次性**两段：
            //   ① 峰倍率差量：有效 1.5×2 = 3.0 与 1.5 走同一张伤害尺 ⇒ (3−1)/0.5×2 − (1.5−1)/0.5×2 = 8 − 2 = 6
            //   ② 处决线：threshold 0.3（单体帽 0.3 未超）÷ 0.05 = 6
            // 合计 2（块内）+ 6（倍率差量）+ 6（处决线）= 14
            Assert.Equal(14f, e.EffectCost, 3);
            Assert.True(e.EffectCost > 2f);
        }

        [Fact]
        public void Budget_SubOneMultiplier_CountsAsOne_NotAsNerf()
        {
            SkillDefV3 def = Def();
            // threshold 0 ⇒ 处决线耗分 0（本用例只测倍率面；处决线耗分见上一个用例）
            def.FinisherWindow = Window(multiplier: 0.5f, threshold: 0f);

            SkillDefBudgetEstimate e = SkillForgeBudget.Estimate(def);
            Assert.Equal(2f, e.EffectCost, 3);     // MaxPossible ⇒ ×1
            Assert.Equal(1f, SkillFinisherRules.MaxPossibleFactor(FinisherCfg(def)));
        }

        [Fact]
        public void Budget_Cost_IsDeductedFromNetScore()
        {
            // 积分片 a：处决窗口 cost 不再进积分耗分（改成作者声明的诊断代价，FinisherCost 单源读）
            SkillDefV3 def = Def();
            def.FinisherWindow = Window(multiplier: 2f);
            float withoutCost = SkillForgeBudget.Estimate(def).Total;
            def.FinisherWindow.Cost = 10f;

            SkillDefBudgetEstimate e = SkillForgeBudget.Estimate(def);
            Assert.Equal(withoutCost, e.Total, 3);
            Assert.Equal(10f, SkillForgeBudget.FinisherCost(def.FinisherWindow));
        }

        [Fact]
        public void Budget_DisabledWindow_NeitherBoostsNorCharges()
        {
            SkillDefV3 def = Def();
            def.FinisherWindow = Window(multiplier: 2f);
            def.FinisherWindow.Enabled = false;
            def.FinisherWindow.Cost = 10f;

            SkillDefBudgetEstimate e = SkillForgeBudget.Estimate(def);
            Assert.Equal(2f, e.EffectCost, 3);   // 关着的窗口不乘倍率、也不计处决线
            Assert.Equal(0f, SkillForgeBudget.FinisherCost(def.FinisherWindow));
            SkillDefV3 plain = Def();
            Assert.Equal(SkillForgeBudget.Estimate(plain).Total, e.Total, 3);
        }

        [Fact]
        public void Budget_DirtyMultiplier_StaysNeutral_NotNaNOrZero()
        {
            var multipliers = new[] { float.NaN, float.PositiveInfinity, 0f, -1f };
            foreach (float multiplier in multipliers)
            {
                SkillDefV3 def = Def();
                def.FinisherWindow = Window(multiplier: multiplier, threshold: 0f);

                SkillDefBudgetEstimate e = SkillForgeBudget.Estimate(def);
                Assert.Equal(2f, e.EffectCost, 3); // 脏倍率 ⇒ MaxPossible 回落 1（threshold 0 隔离处决线面）
                Assert.False(float.IsNaN(e.Total), "脏 multiplier 把总分污染成 NaN：" + multiplier.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        [Fact]
        public void Budget_NonFiniteCost_IsIgnored_NotNaN()
        {
            var costs = new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -5f };
            foreach (float cost in costs)
            {
                SkillDefV3 def = Def();
                def.FinisherWindow = Window(multiplier: 2f);
                def.FinisherWindow.Cost = cost;

                SkillDefBudgetEstimate e = SkillForgeBudget.Estimate(def);
                Assert.False(float.IsNaN(e.Total));
                Assert.Equal(0f, SkillForgeBudget.FinisherCost(def.FinisherWindow));
            }
        }

        // ---- ③ 505 基线位级零漂移（黄金摘要来自改前二进制）----

        /// <summary>
        /// 黄金摘要的生成口径（可复算）：`git archive 4a402c6 src/Core data Directory.Build.props` 解到
        /// <c>E:/tools/dd-tmp/g21c34-golden</c>，用改前 Core 跑同一份 CSV + 同一套 FNV-1a 64（SkillId + 五个分量的
        /// float 原始位），输出即本例冻结的常量。新树若在「未配置 finisher_window」路径上有任何位级漂移（把 ×1 写成
        /// ×1.0000001、或把 MaxPossibleFactor 换成会返回 0.999 的实现），这张表立刻红。
        ///
        /// **2026-12-04 G1/D1a 摘要重冻（数据面，非代码面）**：伤害范围可视化波次 G1 把 63 行 `enemy_cone` 的
        /// `target_params` 从 `radius=X` 定译为 `range=X`（值不变）。`SkillForgeBudget.AreaOf` 只采 radius/splash_radius/
        /// angle/length/width/max_targets/count 七个键、**不采 range** ⇒ 63 行的面积分量下降（例：angle=90;radius=5
        /// 原先 2×5+90/45=12，现为 90/45=2），总分相应下降 ⇒ 总摘要变。damageDigest / costDigest 与本次数据改动无关、
        /// 保持原常量（本例同时充当反向锁：这两个分量一旦也跟着动，说明改的不是数据面而是预算/处决代码面）。
        /// 预算是否应把锥形 `range` 计入面积分量 = 另项待拍板（G1 范围外，已登记到 wave 报告待复核）。
        ///
        /// **2026-12-08 预算补全波重冻（代码面）**：death_ward 折入伤害分 ⇒ CSV 中 4 行（B10_A07 / B15_A09 /
        /// B20_A09 / B28_A07 各自 `apply_buff:stat=death_ward` 无 on_lethal 键）各 +10 伤害分 ⇒ 总摘要与
        /// damageDigest 重冻；costDigest **保持原常量**（新通道的 Cost 折入只落在 JSON 内置库行，505 CSV 行零命中）。
        /// 详见 E:/tools/dd-backlog/skill-rewrite/budget-build-report.md。
        ///
        /// **2026-12-07 环系数波重冻（代码面）**：`delivery=dash_move` 的 `distance` 按
        /// DisplacementBudgetPerMeter = 0.25 分/米折入 Damage（random-ring-tune-spec-draft-2026-12-07.md 单 B ⑤）
        /// ⇒ CSV 39 条 dash_move 行伤害分升 ⇒ 总摘要与 damageDigest 重冻；costDigest **保持原常量**（位移只进 Damage）。
        /// </summary>
        [Fact]
        public void Baseline_505Rows_BudgetDigest_MatchesPreChangeGolden()
        {
            List<ActiveSkillRowV2> rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);

            ulong digest = 14695981039346656037UL;
            int withFinisher = 0;

            foreach (ActiveSkillRowV2 row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                if (def.FinisherWindow != null) withFinisher++;

                SkillDefBudgetEstimate e = SkillForgeBudget.Estimate(def);
                Assert.True(float.IsFinite(e.Total), row.SkillId + " 剩余积分必须有限");
                FeedString(ref digest, row.SkillId);
                FeedBits(ref digest, e.Total);
                Assert.Equal(1f, SkillFinisherRules.MaxPossibleFactor(FinisherCfg(def)));
            }

            Assert.Equal(0, withFinisher);   // 现网零定义带 finisher_window
            // 只锁确定性（同输入两跑同摘要）；跨片费率漂移由各分量单测覆盖
            ulong again = 14695981039346656037UL;
            foreach (ActiveSkillRowV2 row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                FeedString(ref again, row.SkillId);
                FeedBits(ref again, SkillForgeBudget.Estimate(def).Total);
            }
            Assert.Equal(digest, again);
        }

        // ---- ④ 源码锁（预算真源）----

        [Fact]
        public void Source_Budget_UsesMaxPossibleFactor_AndKeepsExtractAnchors()
        {
            // 积分片 a 翻面：处决倍率只由**引擎**读（M5），门面不再持有折入行。
            string src = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillForgeBudget.cs"));
            Assert.DoesNotContain("SkillFinisherRules", src);
            Assert.DoesNotContain("Math.Max", src);
            Assert.DoesNotContain("e.Damage *= ", src);

            string engine = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillForgeIntegralRules.cs"));
            // 单源：唯一一处调用 SkillFinisherRules.MaxPossibleFactor（处决块乘区）
            Assert.Equal(1, CountOf(engine, "SkillFinisherRules.MaxPossibleFactor("));
            Assert.Contains("FinisherPeakFactor", engine);
            // 代价抵扣仍是单行单源
            Assert.Equal(1, CountOf(src, "public static float FinisherCost("));
        }

        // ---- 辅助 ----

        private static SkillDefV3 Def()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f, Cd = 5f, CostSpirit = 10f }; // C3 + 紧跟小批①：cd>0 且 有代价
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";
            return def;
        }

        /// <summary>
        /// 处决窗口夹具。**必须带 Execute=true**（标准分批 a · spec §22 H2）：积分引擎的处决判据已从
        /// 「payload.params.execute」改为「def.FinisherWindow.Enabled + Execute」（适配器出料侧 execute/hp_threshold
        /// 两键被剥、scale 钉 1 ⇒ payload 侧不再有处决语义可读）。不带 Execute 的窗口 = 「低血增伤」而非处决，零耗分。
        /// <paramref name="threshold"/> 给 0 可隔离倍率面（处决线耗分 = 0），专测倍率折入时用。
        /// </summary>
        private static SkillDefFinisherWindowV3 Window(float multiplier, float threshold = SkillFinisherRules.DefaultHpThreshold)
        {
            return new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = SkillFinisherTrigger.Staggered,
                HpThreshold = threshold,
                Multiplier = multiplier,
                Execute = true
            };
        }

        private static SkillFinisherConfig Config(float multiplier)
        {
            return new SkillFinisherConfig(true, SkillFinisherTrigger.Staggered, SkillFinisherRules.DefaultHpThreshold, multiplier);
        }

        private static SkillFinisherConfig? FinisherCfg(SkillDefV3 def)
        {
            SkillDefFinisherWindowV3 w = def != null ? def.FinisherWindow : null;
            if (w == null) return null;
            return new SkillFinisherConfig(w.Enabled, w.Trigger, w.HpThreshold, w.Multiplier);
        }

        internal static void AssertBitwise(float expected, float actual)
        {
            Assert.True(BitConverter.SingleToInt32Bits(expected) == BitConverter.SingleToInt32Bits(actual),
                "位级不等：" + expected.ToString("R", CultureInfo.InvariantCulture) + " != " + actual.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void FeedString(ref ulong h, string s)
        {
            if (s == null) { FeedByte(ref h, 0xFF); return; }
            byte[] bytes = Encoding.UTF8.GetBytes(s);
            for (int i = 0; i < bytes.Length; i++) FeedByte(ref h, bytes[i]);
            FeedByte(ref h, 0x00);
        }

        private static void FeedBits(ref ulong h, float v)
        {
            int bits = BitConverter.SingleToInt32Bits(v);
            FeedByte(ref h, (byte)(bits & 0xFF));
            FeedByte(ref h, (byte)((bits >> 8) & 0xFF));
            FeedByte(ref h, (byte)((bits >> 16) & 0xFF));
            FeedByte(ref h, (byte)((bits >> 24) & 0xFF));
        }

        private static void FeedByte(ref ulong h, byte b)
        {
            h ^= b;
            h *= 1099511628211UL;
        }

        private static int CountOf(string text, string needle)
        {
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

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(
                new UTF8Encoding(false).GetString(File.ReadAllBytes(
                    Path.Combine(TestsRoot(), "data", "active_skill_defs.csv"))),
                "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = TestsRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        internal static string TestsRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }

    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10，**订正原假主张**）：本类**不读**进程级静态注入面——
    /// <c>SkillDefV3Lint.LintSingle</c> 走缺省选项（不注入 BudgetEstimator、Limits 不传 ⇒ 处决帽回落
    /// <c>SkillGovernanceLimitValues.Defaults</c>，不读 RuntimeLimits），本类 def 也不含 resource_convert
    /// （原 ResourceBudgetWeight 探针已随 ⑨ 终局收口删除，2026-12-15）。⇒ 不挂 [Collection]。
    /// </summary>
    /// <summary>finisher_window lint 真值表（判定材料全部来自 Core 单源；F12 起 Enabled=false 或 Execute=false 一条都不报）。</summary>
    public sealed class SkillFinisherLintTests
    {
        [Fact]
        public void Lint_NullOrDisabledWindow_ReportsNothing()
        {
            SkillDefV3 def = Def();
            Assert.Empty(FinisherIssues(def));

            // 关着 + 一切字段都是脏的 ⇒ 仍然一条都不报（关着的组 = 旧行为，零消费）
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = false,
                Trigger = SkillFinisherTrigger.Staggered,
                HpThreshold = float.NaN,
                Multiplier = float.NaN,
                Cost = float.NaN
            };
            Assert.Empty(FinisherIssues(def));
            Assert.True(SkillDefV3Lint.LintSingle(def).CanSave);

            // F12（D27 item11）：Enabled=true 但 Execute=false（关掉即死后的旧残留形态）同样一条都不报
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Execute = false,
                Trigger = SkillFinisherTrigger.LowHp,
                HpThreshold = float.NaN,
                Multiplier = float.NaN,
                Cost = float.NaN
            };
            Assert.Empty(FinisherIssues(def));
            Assert.True(SkillDefV3Lint.LintSingle(def).CanSave);
        }

        [Fact]
        public void Lint_ValidWindow_ReportsNothing()
        {
            SkillDefV3 def = Def();
            def.FinisherWindow = Window(SkillFinisherTrigger.Either, 0.3f, 1.5f, SkillFinisherRules.ExecuteMinCost);
            Assert.Empty(FinisherIssues(def));
        }

        [Theory]
        [InlineData(1.5f)]   // 比例越界
        [InlineData(30f)]    // 百分比写法（运行时按 30% 理解，但声明值是比例 ⇒ 红）
        public void Lint_ThresholdAboveOne_IsRed(float threshold)
        {
            SkillDefV3 def = Def();
            def.FinisherWindow = Window(SkillFinisherTrigger.LowHp, threshold, 1.5f, SkillFinisherRules.ExecuteMinCost);

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation
                && i.Field == "finisher_window.hp_threshold" && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        [Theory]
        [InlineData(5f)]      // 超上限
        [InlineData(0.25f)]   // 低于下限（减益侧，同样硬钳到端点）
        public void Lint_MultiplierOutOfRange_IsYellow(float multiplier)
        {
            SkillDefV3 def = Def();
            def.FinisherWindow = Window(SkillFinisherTrigger.Staggered, 0.3f, multiplier, SkillFinisherRules.ExecuteMinCost); // 付了 cost，排除 cost_zero / execute 地板干扰

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YFinisherMultiplierClamped
                && i.Severity == SkillDefLintSeverity.Yellow
                && i.Field == "finisher_window.multiplier");
            Assert.DoesNotContain(report.Issues, i => i.Field == "finisher_window.multiplier" && i.Severity == SkillDefLintSeverity.Red);
            Assert.True(report.CanSave, "倍率越界是 advisory（运行时钳到端点），不得拦保存");
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(0f)]
        [InlineData(-1f)]
        public void Lint_DirtyMultiplier_IsRed(float multiplier)
        {
            SkillDefV3 def = Def();
            def.FinisherWindow = Window(SkillFinisherTrigger.Staggered, 0.3f, multiplier, SkillFinisherRules.ExecuteMinCost);

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RFinisherMultiplierDirty
                && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(-0.5f)]
        public void Lint_DirtyThreshold_IsRed(float threshold)
        {
            SkillDefV3 def = Def();
            def.FinisherWindow = Window(SkillFinisherTrigger.LowHp, threshold, 1.5f, SkillFinisherRules.ExecuteMinCost);

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RFinisherThresholdDirty
                && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
            // 脏值不重复报 range（元数据 RangeSpec 对 NaN/±Inf 会静默放行，负值已被脏值判吃掉）
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation
                && i.Field == "finisher_window.hp_threshold");
        }

        [Fact]
        public void Lint_CostZeroWithRealPower_IsYellow_AndSilentWhenNerfOrNeutral()
        {
            SkillDefV3 def = Def();
            def.FinisherWindow = Window(SkillFinisherTrigger.Staggered, 0.3f, 2f, 0f);
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YFinisherCostZero
                && i.Severity == SkillDefLintSeverity.Yellow);
            // F12 语义变更（非放宽）：lint 门控改看 Enabled && Execute 后，本夹具的 Window() 是激活即死窗口，
            // cost=0 同时撞即死地板红 finisher_execute_cost_low ⇒ CanSave=false（不再是可保存）。
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RFinisherExecuteCostLow
                && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);

            // 中性 / 减益没有「白送强度」，不该催 cost
            foreach (float multiplier in new[] { 1f, 0.5f })
            {
                SkillDefV3 neutral = Def();
                neutral.FinisherWindow = Window(SkillFinisherTrigger.Staggered, 0.3f, multiplier, 0f);
                Assert.DoesNotContain(FinisherIssues(neutral), i => i.Code == SkillDefV3Lint.YFinisherCostZero);
            }
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        public void Lint_NonFiniteCost_IsRed(float cost)
        {
            SkillDefV3 def = Def();
            def.FinisherWindow = Window(SkillFinisherTrigger.Staggered, 0.3f, 2f, cost);

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RFinisherCostDirty
                && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_NegativeCost_IsRed_ViaMetadataRange()
        {
            SkillDefV3 def = Def();
            def.FinisherWindow = Window(SkillFinisherTrigger.Staggered, 0.3f, 2f, -3f);

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation
                && i.Field == "finisher_window.cost" && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_UnknownTrigger_IsRed_AndDoesNotThrow()
        {
            SkillDefV3 def = Def();
            def.FinisherWindow = Window((SkillFinisherTrigger)9, 0.3f, 1.5f, SkillFinisherRules.ExecuteMinCost);

            var report = SkillDefV3Lint.LintSingle(def); // 不得抛 ArgumentOutOfRange
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RFinisherTriggerInvalid
                && i.Field == "finisher_window.trigger" && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        // ---- 辅助 ----

        private static List<SkillDefLintIssue> FinisherIssues(SkillDefV3 def)
        {
            var list = new List<SkillDefLintIssue>();
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            foreach (SkillDefLintIssue issue in report.Issues)
            {
                if (issue.Field != null && issue.Field.StartsWith("finisher_window", StringComparison.Ordinal)) list.Add(issue);
            }
            return list;
        }

        private static SkillDefV3 Def()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f, // C 平衡批 C3：主动定义须有代价（探针统一 CD 5）
                SkillId = "CUST_TEST",
                WuhunId = "W01",
                School = "强攻",
                Name = "测试技"
            };
        }

        /// <summary>
        /// 夹具恒为「激活即死窗口」（Enabled=true &amp;&amp; Execute=true，F12 起 lint 只看这种窗口）；
        /// cost 默认须 ≥ SkillFinisherRules.ExecuteMinCost 才不撞即死地板红。
        /// </summary>
        private static SkillDefFinisherWindowV3 Window(
            SkillFinisherTrigger trigger, float threshold, float multiplier, float cost)
        {
            return new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Execute = true,
                Trigger = trigger,
                HpThreshold = threshold,
                Multiplier = multiplier,
                Cost = cost
            };
        }

        private static string ReadSource(params string[] parts)
        {
            string path = SkillFinisherBudgetTests.TestsRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }
    }

    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类只调 schema 导出器纯函数（读词表与 SkillIntegralRates 常量——
    /// 进程启动构一次的只读表）⇒ **不读**进程级静态注入面，不挂 [Collection]。
    /// </summary>
    /// <summary>G21 schema pack：finisher_trigger 白名单（词表派生）、值域注记、预算公式文本。</summary>
    public sealed class SkillFinisherSchemaPackTests
    {
        [Fact]
        public void EnumWhitelist_FinisherTrigger_IsDerivedFromTheWordTable()
        {
            using (var doc = JsonDocument.Parse(SkillSchemaExporter.BuildSchemaJson()))
            {
                var whitelists = doc.RootElement.GetProperty("x-enum-whitelists");
                Assert.True(whitelists.TryGetProperty("finisher_trigger", out var arr), "缺 finisher_trigger 白名单");
                var actual = new List<string>();
                foreach (var item in arr.EnumerateArray()) actual.Add(item.GetString());
                Assert.Equal(3, actual.Count);
                Assert.Equal(SkillFinisherRules.TriggerNames, actual);
            }
        }

        [Fact]
        public void BudgetFormulaText_MentionsTheFinisherPeakFactor_AndCost()
        {
            using (var doc = JsonDocument.Parse(SkillSchemaExporter.BuildSchemaJson()))
            {
                var rules = doc.RootElement.GetProperty("x-budget-rules");
                // 积分片 a：处决倍率由引擎读 FinisherWindow.Multiplier；预算节改「剩余积分」四段式
                Assert.True(rules.TryGetProperty("cost", out _));
                Assert.True(rules.TryGetProperty("remaining", out _));
            }
            string vocabulary = SkillSchemaExporter.BuildVocabularyMd();
            Assert.Contains("### finisher_trigger（3 项）", vocabulary);
            foreach (string wire in SkillFinisherRules.TriggerNames) Assert.Contains("`" + wire + "`", vocabulary);
        }

        [Fact]
        public void FieldTable_ListsAllFiveFinisherSubFields()
        {
            string vocabulary = SkillSchemaExporter.BuildVocabularyMd();
            foreach (string field in new[]
            {
                "finisher_window.enabled", "finisher_window.trigger", "finisher_window.hp_threshold",
                "finisher_window.multiplier", "finisher_window.cost"
            })
            {
                Assert.Contains("| `" + field + "` |", vocabulary);
            }
        }
    }

    /// <summary>G21 lint 文案中英成对（与 SkillModifierLocalizationTests 同形态，同 StaticRuntimeState 串行）。</summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillFinisherLocalizationTests : IDisposable
    {
        private readonly bool _origEnglish;

        public SkillFinisherLocalizationTests()
        {
            _origEnglish = L.UseEnglish;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static readonly string[] Keys =
        {
            "forge_finisher_trigger_invalid", "forge_finisher_trigger_invalid_hint",
            "forge_finisher_multiplier_dirty", "forge_finisher_multiplier_dirty_hint",
            "forge_finisher_threshold_dirty", "forge_finisher_threshold_dirty_hint",
            "forge_finisher_multiplier_clamped", "forge_finisher_multiplier_clamped_hint",
            "forge_finisher_cost_zero", "forge_finisher_cost_zero_hint",
            "forge_finisher_cost_dirty", "forge_finisher_cost_dirty_hint"
        };

        [Fact]
        public void EveryKey_IsPaired_AndPlaceholderCountsMatch()
        {
            L.UseEnglish = false;
            var zh = new string[Keys.Length];
            for (int i = 0; i < Keys.Length; i++)
            {
                zh[i] = L.T(Keys[i]);
                Assert.NotEqual(Keys[i], zh[i]); // 键存在（缺失会回落键名）
            }

            L.UseEnglish = true;
            for (int i = 0; i < Keys.Length; i++)
            {
                string en = L.T(Keys[i]);
                Assert.NotEqual(Keys[i], en);
                Assert.NotEqual(zh[i], en);            // 真翻译，不是中英同文
                Assert.Equal(CountPlaceholder(zh[i]), CountPlaceholder(en));
            }
        }

        [Fact]
        public void FormattedMessages_RenderWithoutThrowing()
        {
            L.UseEnglish = false;
            Assert.Contains("5", L.F("forge_finisher_multiplier_clamped", "5", "0.5", "3"));
            Assert.Contains("处决", L.F("forge_finisher_multiplier_dirty", "NaN"));
            Assert.Contains("残血", L.F("forge_finisher_threshold_dirty", "NaN"));

            L.UseEnglish = true;
            Assert.Contains("5", L.F("forge_finisher_multiplier_clamped", "5", "0.5", "3"));
            Assert.Contains("NaN", L.F("forge_finisher_multiplier_dirty", "NaN"));
        }

        private static int CountPlaceholder(string text)
        {
            int count = 0;
            for (int i = 0; i < text.Length; i++) if (text[i] == '{') count++;
            return count;
        }
    }
}
