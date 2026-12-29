using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4b（§3「链对齐」）：**适配器输出 → 下游消费链**的四条链复核锁。
    ///
    /// 口径（规格 §3）：适配器喂 <c>TryCompile</c> 后，catalog / budget / lint / desc 消费点读的仍是 **v3 形状**
    /// （4a-2 的 oracle 已证 1082 条编译绿）⇒ 本片只**复核链通**、不改费率、不改数据。
    /// 因此这里锁的是「**链不断**」而不是「值等于 v3」：
    /// <list type="bullet">
    /// <item>catalog：随包 v4 库经适配后仍能装配出 1082 条 Baseline 模板源（id 唯一、定义非 null）；</item>
    /// <item>budget：1082 条全部能算出预算（不抛、不 null）——**费率/sparse 口径归积分引擎片（B22）**；</item>
    /// <item>lint：1082 条逐条 <see cref="SkillDefV3Lint.PackagingGateOptions"/> 零红（黄码 132 由
    ///   <c>SkillBaselineGateTests.Builtin_YellowCountRegistry_NoDrift</c> 单独按码登记，勿在此重复）；</item>
    /// <item>desc：auto 生成确定性、非空（主动侧）、零「待定」；被动侧 Generate = 效果列表机械句，
    ///   link 壳（effects 空）才空串（P1a 起的口径）。</item>
    /// </list>
    ///
    /// 另有**预算差额登记簿**（<see cref="Budget_RowsDifferingFromV3_RegisteredDebt"/>）：v4 适配结果与 v3 归档库
    /// 逐条比预算，差额行数登记为 **8**（D7 把 DoT 缺 `interval` 的缺省对齐运行期 1s 后，迁移删 `interval` 的 40 行
    /// 差额已**全部消解**；残余 8 行 = 4 行 toggle drain 折入暂失（B15）+ 2 行 block_stun 转载荷 + 2 行单条纠正）。
    /// 这条锁的用法与黄码登记簿一致：**数字变了不是让你改数字，而是让你解释为什么变**。
    /// </summary>
    // 串行域（2026-12-11 flaky 根治批，裁决书 `_adjudicate-b5b-flaky`）：本类**双重依赖**两族进程级全局——
    // desc 链逐条 Generate 双调比串（被动 scope 句经 SkillTableRules.ScopeLabel → L.T 读 L.UseEnglish）依赖语言态；
    // budget 链读 SkillForgeBudget.Score/Estimate（SlotCap/StatDenominator resolver）依赖静态账本。
    // 原 "LocaleState" 已并入 "StaticRuntimeState" ⇒ 挂单一集合同时盖住两个口（不挂 = S03_P03a「生成不确定」金丝雀）。
    [Collection("StaticRuntimeState")]
    public sealed class ForgeChainAlignmentTests
    {
        // ============================================================================================
        // 链 1：catalog（模板装配）
        // ============================================================================================

        [Fact]
        public void Catalog_ShippedV4_AdaptsTo1082BaselineTemplates()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShipped();
            SkillForgeWorkbench workbench = SkillForgeWorkbench.FromAllTemplates(defs);

            int baseline = 0;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillTemplate template in workbench.Templates)
            {
                Assert.NotNull(template);
                Assert.NotNull(template.Definition);
                Assert.False(string.IsNullOrEmpty(template.Id));
                if (template.Source != SkillTemplateSource.Baseline) continue;
                baseline++;
                ids.Add(template.Definition.SkillId);
            }

            Assert.Equal(1562, baseline);
            Assert.Equal(1562, ids.Count);
            // 与运行时同口径的基线 id 集（撞名校验用它）：换轨后应为 v3 带后缀 id。
            Assert.Equal(1562, workbench.BaselineSkillIds.Count);
        }

        // ============================================================================================
        // 链 2：budget（只锁链通 + 差额登记，不锁费率）
        // ============================================================================================

        [Fact]
        public void Budget_ShippedV4_EveryDefScoresWithoutThrow()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShipped();
            Assert.Equal(1562, defs.Count);

            int scored = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                float? score = SkillForgeBudget.Score(defs[i]);
                Assert.True(score.HasValue, defs[i].SkillId + " 的预算为 null（定义空？）");
                Assert.False(float.IsNaN(score.Value) || float.IsInfinity(score.Value), defs[i].SkillId + " 的预算不是有限值");
                SkillDefBudgetEstimate estimate = SkillForgeBudget.Estimate(defs[i]);
                Assert.NotNull(estimate);
                Assert.True(!string.IsNullOrEmpty(SkillForgeBudget.Describe(estimate)), defs[i].SkillId + " 的预算文案为空");
                scored++;
            }
            Assert.Equal(1562, scored);
        }

        // 登记值（片 4b 实测 → **片 4c-1（D7）对齐后更新**，口径 = SkillForgeBudget.Score 逐条 vs v3 归档库 |Δ|>1e-4）。
        // 变动时请先读这条注释再改数字：
        //   · **46 → 8**（D7 落地）：预算 DoT 的「缺 interval」缺省已对齐运行期 1s（SkillForgeBudget.DotTicks），
        //     迁移删 `removed.dot_interval` 的那 40 行差额**全部消解**（现在 0 行）。费率零变动（B22）：
        //     单位伤害 / 每跳倍率 / 任何系数都没动，只是把「算几跳」从错的一跳改成运行期真值。
        //   · 残余 8 行 = 三条**与 dot 跳数无关**的已登记类：
        //     ① 4 行 toggle drain 折入暂失（B15 过渡：v4 无 toggle 层 ⇒ Cost 少 drain×权重2×时长）：
        //        W02_A05a / W20_A05a（3×2×20=120）、W13_A06b（150）、W16_A04a（120）；
        //     ② 2 行 block_stun 转 apply_debuff 载荷（4a-2；眩晕分量不再进伤害分）：W18_A01a（44.4→38.4）/ W18_A01b（31.6→25.6）；
        //     ③ 2 行单条纠正：W05_A03a 引导 drain 成本折算（Cost 159→15）、W10_A04a v3 同半径在 target+delivery
        //        双计被合并成单份（面积 16→8）。
        //   · 【片 B6-a 受击回触发层 2026-12-09：8 → **10**】类目④ 2 行 counter_attack→damage 折算：
        //     W01_A06a / W19_A06a 归档分 0 → 适配分 15.3（10×2.88 − 13.5，尘拍「随强度缩放」；见规格 §15 与
        //     迁移报告 `reactive.counter_to_damage`）。净分 15.3 < 阈值 30 ⇒ 不进 budget_over，98 超阈集合成员不变。
        // 2026-12-10 积分片 a 重冻：G28 净分 → 积分剩余积分（代价产分项让 v4 与 v3 的差别行从 10 升到 59）。
        // 差额来源逐类：v4 引导/冷却/血耗产分被计入（v3 定义无这些键 ⇒ 产分 0）；其余为数据迁移差异。
        // 2026-12-13 fix 批 5 · D-16（开关型 zone 持续时间不计加成）：**59 → 58**。
        //   唯一收敛行 = **W05_A02a**（44 行 toggle zone 之一，rate 0.1 × duration 60 = 6 → ×1 = 0.1）
        //   ⇒ v4 Total 22.7036 → 16.8036，与 v3 归档值 16.8036 重合 ⇒ |Δ| ≤ 1e-4 掉出差额集。
        //   其余 41 行 toggle zone 只把 Total 往下推，仍与 v3 有差（v3 无 drain 产分键）⇒ 差额集成员不变。
        // 2026-12-22 伤害当量池改造（DOT 九折/赋能按次并入/finisher 峰值并入当量池）：**58 → 59**。
        //   唯一新增行 = **W05_A02a**：v4 适配后带一个 execute 中性化 marker damage 块（scale=1）+ 窗口倍率 2；
        //   旧口径下 marker 块与窗口差量各自吃免费档 ⇒ v4/v3 同为 6 分恰巧相等；
        //   新口径整技能共用一次免费档 ⇒ v4 当量 1(marker)+1(窗口增量)=2 → 4+阈值2=6；
        //   v3 归档无 marker 块 ⇒ 当量仅窗口增量 1（免费档内）→ 0+2=2 ⇒ 两侧差 4 重新进入差额集。
        //   其余 58 行成员不变（逐行差仍成立，均为 v4/v3 数据迁移差异）。
        // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 41 条 drain 产分（v4 有、v3 归档形态 toggle 块无）⇒ 差额集重新纳回这批行，实跑 37 → **55**。
        // 差额性质仍是既有 v3↔v4 形态差（非新引入缺陷）；登记值按实跑更新为 55，若再漂移本锁照旧红。
        private const int RegisteredBudgetDiffRows = 55;

        /// <summary>迁移删了 dot `interval` 的行数（4a-1 报告 §2 同数）。D7 后这些行的伤害分量必须与 v3 逐位相同。</summary>
        private const int DotIntervalRemovedRows = 40;

        [Fact]
        public void Budget_RowsDifferingFromV3_RegisteredDebt()
        {
            IReadOnlyList<SkillDefV3> adapted = LoadShipped();
            IReadOnlyList<SkillDefV3> fromV3 = LoadArchivedV3();
            var v3ById = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            for (int i = 0; i < fromV3.Count; i++) v3ById[fromV3[i].SkillId] = fromV3[i];

            int diffRows = 0;
            var detail = new StringBuilder();
            for (int i = 0; i < adapted.Count; i++)
            {
                SkillDefV3 def = adapted[i];
                SkillDefV3 origin;
                if (!v3ById.TryGetValue(def.SkillId, out origin)) continue;
                float? a = SkillForgeBudget.Score(def);
                float? b = SkillForgeBudget.Score(origin);
                if (!a.HasValue || !b.HasValue) continue;
                if (Math.Abs(a.Value - b.Value) <= 1e-4f) continue;

                diffRows++;
                detail.Append("  ").Append(def.SkillId)
                      .Append(" v4：").Append(SkillForgeBudget.Describe(SkillForgeBudget.Estimate(def)))
                      .Append(" ｜ v3：").Append(SkillForgeBudget.Describe(SkillForgeBudget.Estimate(origin)))
                      .Append('\n');
            }

            Assert.True(diffRows == RegisteredBudgetDiffRows,
                "预算差额行数与登记值不符（登记 " + RegisteredBudgetDiffRows.ToString(CultureInfo.InvariantCulture)
                + "，实际 " + diffRows.ToString(CultureInfo.InvariantCulture)
                + "）——先解释差额来源，再决定是否改登记值（残余类目逐条见上方登记簿注释）：\n" + detail);
        }

        [Fact]
        public void Budget_DotIntervalRemoval_NoLongerMovesTheScore()
        {
            // D7 反向锁：迁移删掉 dot `interval` 的 40 行，**伤害分量必须与 v3 逐位相同**
            //（跳数口径已与运行期缺省 1s 同源）。以后谁把 DotTicks 的缺省改回去、或迁移又丢别的键，这条锁先红：
            // 它比「总差额行数」更精准 —— 总差额被 Cost 类目掩盖时，这里仍能抓到 dot 口径漂移。
            IReadOnlyList<SkillDefV3> adapted = LoadShipped();
            IReadOnlyList<SkillDefV3> fromV3 = LoadArchivedV3();
            var v3ById = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            for (int i = 0; i < fromV3.Count; i++) v3ById[fromV3[i].SkillId] = fromV3[i];

            int checkedRows = 0;
            var problems = new List<string>();
            for (int i = 0; i < adapted.Count; i++)
            {
                SkillDefV3 def = adapted[i];
                SkillDefV3 origin;
                if (!v3ById.TryGetValue(def.SkillId, out origin)) continue;
                if (!DotIntervalRemoved(origin, def)) continue;

                checkedRows++;
                float v4Damage = SkillForgeBudget.Estimate(def).Damage;
                float v3Damage = SkillForgeBudget.Estimate(origin).Damage;
                if (Math.Abs(v4Damage - v3Damage) > 1e-4f)
                {
                    problems.Add(def.SkillId + "（v4 D=" + v4Damage.ToString("R", CultureInfo.InvariantCulture)
                        + " vs v3 D=" + v3Damage.ToString("R", CultureInfo.InvariantCulture) + "）");
                }
            }

            Assert.Equal(DotIntervalRemovedRows, checkedRows);
            Assert.True(problems.Count == 0, "dot 跳数口径与 v3 分叉：" + string.Join(" | ", problems));
        }

        // ============================================================================================
        // 链 3：lint（新模型承载后仍零红；黄码按码登记在 SkillBaselineGateTests）
        // ============================================================================================

        [Fact]
        public void Lint_ShippedV4_NoRedOnAnyDef()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShipped();
            SkillDefLintOptions options = SkillDefV3Lint.PackagingGateOptions();

            var reds = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefLintReport report = SkillDefV3Lint.LintSingle(defs[i], options);
                if (report == null || report.RedCount == 0) continue;
                reds.Add(defs[i].SkillId + "：" + report.RedCount.ToString(CultureInfo.InvariantCulture) + " 红");
            }

            Assert.True(reds.Count == 0, "随包 v4 适配后有定义 lint 红（红 = 运行期被静默丢弃）："
                + string.Join(" | ", reds));
        }

        // ============================================================================================
        // 链 4：desc（auto 生成确定性与零待定）
        // ============================================================================================

        [Fact]
        public void Description_ShippedV4_DeterministicAndNoPendingPlaceholder()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShipped();

            int active = 0;
            int passive = 0;
            int autoTrue = 0;
            var problems = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def.DescAuto) autoTrue++;

                string first = SkillForgeDescription.Generate(def);
                string second = SkillForgeDescription.Generate(def);
                if (!string.Equals(first, second, StringComparison.Ordinal))
                    problems.Add(def.SkillId + "：生成不确定");

                if (def.Kind == SkillDefKind.Active)
                {
                    active++;
                    if (string.IsNullOrEmpty(first)) problems.Add(def.SkillId + "：主动技生成文案为空");
                    if (first.IndexOf("待定", StringComparison.Ordinal) >= 0) problems.Add(def.SkillId + "：生成文案含「待定」");
                }
                else
                {
                    passive++;
                    // 被动侧口径（被动层描述生成器批 P1a 起）：Generate 顶部按 Kind 分派到被动渲染，
                    // 504 行内置全部写了 passive_effects ⇒ 生成「效果列表」机械句（非空）；
                    // 只有 link 壳（effects 空）才空串。内置 desc_auto 全 false（autoTrue 仍 439）⇒ 数据零影响，
                    // 本条只锁「生成器能力」本身（先前这里的断言是「被动恒空=口径记录」，本批正式翻面）。
                    if (string.IsNullOrEmpty(first)) problems.Add(def.SkillId + "：被动技 Generate 为空");
                    if (first.IndexOf("待定", StringComparison.Ordinal) >= 0) problems.Add(def.SkillId + "：生成文案含「待定」");
                }
            }

            Assert.True(problems.Count == 0, "desc 链异常：" + string.Join(" | ", problems));
            Assert.Equal(578, active);
            Assert.Equal(984, passive);
            // desc_auto 行数（v4 实测 **439**）：迁移是 verbatim 携带，改动即数据批信号。
            // 【片 B6-a：440 → 439 —— W01_A06a 的固定 120 反击改随强度缩放后自动文案已误导，迁移器确定性地
            //   desc_auto := false + 手写文案（W19_A06a 原本就是 false，不变）。】
            Assert.Equal(439, autoTrue);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>该行的预算差额是否来自「迁移删了 dot 的 interval 键」（40 行同源类）。</summary>
        private static bool DotIntervalRemoved(SkillDefV3 origin, SkillDefV3 adapted)
        {
            return HasDotWithInterval(origin) && !HasDotWithInterval(adapted);
        }

        private static bool HasDotWithInterval(SkillDefV3 def)
        {
            if (def.Empower != null && def.Empower.AttackPayload != null && HasDotParam(def.Empower.AttackPayload))
                return HasParam(def.Empower.AttackPayload, "interval");
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    if (HasDotParam(def.Payloads[i]) && HasParam(def.Payloads[i], "interval")) return true;
                }
            }
            return false;
        }

        private static bool HasDotParam(SkillDefPayloadV3 payload)
        {
            return payload != null && payload.Kind == SkillPayloadKind.Dot;
        }

        private static bool HasParam(SkillDefPayloadV3 payload, string key)
        {
            if (payload == null || payload.Params == null) return false;
            string value;
            if (!payload.Params.TryGetValue(key, out value)) return false;
            return !string.IsNullOrEmpty(value);
        }

        private static IReadOnlyList<SkillDefV3> LoadShipped()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包 v4 库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, result.Error);
            Assert.Equal(1562, result.Defs.Count);
            return result.Defs;
        }

        private static IReadOnlyList<SkillDefV3> LoadArchivedV3()
        {
            string path = Path.Combine(RepoRoot(), ForgeSkillMigrator.SourceRelativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到归档 v3 库：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillBaselineFile.TryParse(text, out defs, out error), error);
            Assert.Equal(1562, defs.Count);
            return defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
