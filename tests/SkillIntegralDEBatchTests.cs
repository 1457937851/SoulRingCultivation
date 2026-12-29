using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 积分-d 收尾批 · 单 2：E 诊断产物 + 分账门面转发（§7）
    //
    // 锁三件事：
    //   ① 门面 `SkillForgeBudget.Estimate` 转发引擎四字段（BoostCost / StructuralCost /
    //      StructuralShortfall / BoostOverflow）——此前只有测试直读引擎，门面静默丢字段；
    //   ② `dev/diagnostics/integral.tsv` 与引擎**逐行同值**（等价于 GateTool `--check` 的
    //      漂移判据，但以「重算 vs 落盘」而不是字节比，能定位到具体技能行）；
    //   ③ 汇总面：负分 0 / 主动最低 +0.5153 / 被动最低 +21.0683 / 裕量分档 / M7 14 行标记。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class SkillIntegralDEBatchTests
    {
        private const string DiagnosticsRelativePath = "dev/diagnostics/integral.tsv";

        // ---------------------------------------------------------------- 0. 基建

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            return result.Defs;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            return File.ReadAllText(path);
        }

        private static int CountOccurrences(string text, string token)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(token, at, StringComparison.Ordinal)) >= 0) { n++; at += token.Length; }
            return n;
        }

        // ---------------------------------------------------------------- 1. 门面转发四字段

        [Fact]
        public void Facade_ForwardsEngineLedgerFields()
        {
            // 同时有加成项与结构耗分的定义：四字段都非零可比。
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active, DmgScale = 1f, Slot = 3,
                BoostKind = SkillBoostKind.Damage, BoostPoints = 2f
            };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "2";
            payload.Params["type"] = "slash";
            def.Payloads.Add(payload);

            SkillDefBudgetEstimate facade = SkillForgeBudget.Estimate(def);
            SkillIntegralEstimate engine = SkillForgeIntegralRules.Estimate(def);

            Assert.Equal(engine.BoostCost, facade.BoostCost, 4);
            Assert.Equal(engine.StructuralCost, facade.StructuralCost, 4);
            Assert.Equal(engine.StructuralShortfall, facade.StructuralShortfall, 4);
            Assert.Equal(engine.BoostOverflow, facade.BoostOverflow, 4);
            // 四字段真非零（防「全是 0 也算相等」的假绿）
            Assert.Equal(2f, facade.BoostCost, 4);
            Assert.True(facade.StructuralCost > 0f);
            Assert.True(facade.BoostOverflow > 0f, "无超限额外积分却买 boost ⇒ 超额量必须 > 0");
            Assert.Equal(engine.Cost - engine.BoostCost, facade.StructuralCost, 4);
        }

        [Fact]
        public void Facade_MatchesEngineOnShippedRows()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);
            int boostRows = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                SkillDefBudgetEstimate facade = SkillForgeBudget.Estimate(def);
                SkillIntegralEstimate engine = SkillForgeIntegralRules.Estimate(def);
                Assert.Equal(engine.Total, facade.Total, 4);
                Assert.Equal(engine.Cost, facade.Cost, 4);
                Assert.Equal(engine.Quota, facade.Quota, 4);
                Assert.Equal(engine.Credits, facade.Credits, 4);
                Assert.Equal(engine.BoostCost, facade.BoostCost, 4);
                Assert.Equal(engine.StructuralCost, facade.StructuralCost, 4);
                Assert.Equal(engine.StructuralShortfall, facade.StructuralShortfall, 4);
                Assert.Equal(engine.BoostOverflow, facade.BoostOverflow, 4);
                if (facade.BoostCost > 0f) boostRows++;
            }
            // 内置库 1082 行按 H9 全量零 boost（加成项 v4 零使用，属预期）⇒
            // 四字段逐行等价仍成立（全 0 也比），「非零可比」由 Facade_ForwardsEngineLedgerFields 的构造型用例承担。
            Assert.Equal(0, boostRows);
        }

        // ---------------------------------------------------------------- 2. 诊断产物 ↔ 引擎等价

        [Fact]
        public void Diagnostics_FileMatchesEngineRowByRow()
        {
            string path = Path.Combine(RepoRoot(), DiagnosticsRelativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "缺少诊断产物（重生成：GateTool integral-diagnostics . src/Core/bin/Release/DouluoDalu.Core.dll）：" + path);
            string[] lines = File.ReadAllText(path).Replace("\r\n", "\n").Split('\n');

            Assert.Equal("skill_id\tkind\tslot\tdesign_year\ttotal\tquota\tbase\tyear\tover\tcredits\tcost\teffect\tgeometry\ttrigger\troot\tboost_cost\tstructural_cost\tshortfall\tboost_overflow\tm7", lines[0]);

            var byId = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++) byId[defs[i].SkillId] = defs[i];

            int rows = 0;
            var m7 = new List<string>();
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                string[] c = lines[i].Split('\t');
                Assert.Equal(20, c.Length);
                rows++;
                SkillDefV3 def;
                Assert.True(byId.TryGetValue(c[0], out def), "诊断产物出现库里没有的技能：" + c[0]);
                SkillIntegralEstimate e = SkillForgeIntegralRules.Estimate(def);

                Assert.Equal(e.DesignYear.ToString(CultureInfo.InvariantCulture), c[3]);
                Assert.Equal(Fmt(e.Total), c[4]);
                Assert.Equal(Fmt(e.Quota), c[5]);
                Assert.Equal(Fmt(e.BaseQuota), c[6]);
                Assert.Equal(Fmt(e.YearQuota), c[7]);
                Assert.Equal(Fmt(e.OverQuota), c[8]);
                Assert.Equal(Fmt(e.Credits), c[9]);
                Assert.Equal(Fmt(e.Cost), c[10]);
                Assert.Equal(Fmt(e.EffectCost), c[11]);
                Assert.Equal(Fmt(e.GeometryCost), c[12]);
                Assert.Equal(Fmt(e.TriggerCost), c[13]);
                Assert.Equal(Fmt(e.RootCost), c[14]);
                Assert.Equal(Fmt(e.BoostCost), c[15]);
                Assert.Equal(Fmt(e.StructuralCost), c[16]);
                Assert.Equal(Fmt(e.StructuralShortfall), c[17]);
                Assert.Equal(Fmt(e.BoostOverflow), c[18]);
                Assert.Equal(def.Kind == SkillDefKind.Active ? "Active" : "Passive", c[1]);
                Assert.Equal(def.Slot.ToString(CultureInfo.InvariantCulture), c[2]);
                if (c[19] == "M7") m7.Add(c[0]);
            }
            Assert.Equal(1562, rows);

            // M7：标准-b 登记的 14 行深削行（只打标，不参与计价）
            string[] expectedM7 =
            {
                "W02_A05a", "W20_A05a",
                "S01_A07a", "S02_A07a", "S03_A07a", "S04_A07a",
                "S05_A07a", "S06_A07a", "S07_A07a", "S08_A07a",
                "B08_A07a", "B11_A07a",
                "W06_A03a", "W15_A01a"
            };
            m7.Sort(StringComparer.Ordinal);
            var want = new List<string>(expectedM7);
            want.Sort(StringComparer.Ordinal);
            Assert.Equal(want, m7);
        }

        [Fact]
        public void Diagnostics_RollupIsLocked()
        {
            string path = Path.Combine(RepoRoot(), DiagnosticsRelativePath.Replace('/', Path.DirectorySeparatorChar));
            string[] lines = File.ReadAllText(path).Replace("\r\n", "\n").Split('\n');

            int active = 0, negative = 0;
            double minActive = double.MaxValue, minPassive = double.MaxValue;
            int b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0;
            var sample = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                string[] c = lines[i].Split('\t');
                double total = double.Parse(c[4], CultureInfo.InvariantCulture);
                if (c[0] == "W16_A02a" || c[0] == "W04_A07a" || c[0] == "W18_A02a" || c[0] == "W05_A02a")
                {
                    sample[c[0]] = total;
                }
                if (c[1] != "Active") { if (total < minPassive) minPassive = total; continue; }
                active++;
                if (total < 0) negative++;
                if (total < minActive) minActive = total;
                if (total < 1) b1++;
                else if (total < 3) b2++;
                else if (total < 10) b3++;
                else if (total < 50) b4++;
                else b5++;
            }

            Assert.Equal(578, active);
            // legacy 退役批·R1b（A11 甲折算 · 尘签字「免费权力诚实收费」）：W08_A01a 剩余 +0.5216 → −3.0784、
            // W08_A01b +0.6416 → −6.5584（flat 15 折进 scale +0.30 后耗分上升）⇒ 负分 0 → **2**，
            // 最低值 0.5153（W16_A02a）→ **−6.5584**（W08_A01b）。额度闸已退役（G28 净分），负值仅工坊黄字参考不拦施放。
            // C 平衡批 · C4（2026-12-14，O-5 = R-1 / O-12）：目标几何新增 range 费率（free 8 / step 5 / 1 分）
            // + 缺 angle 的 front_single 按生效 180° 计费 ⇒ **119 行 Total 下降，总 Δ −410.6**（实跑逐行 diff，见同批重生成的 tsv）：
            //   负分 2 → **13**（新进 11 行：W05_A02b / W06_A07a / W07_A01a / W07_A03a / W07_A03b / W07_A04a /
            //   W08_A03a / W08_A04a / W08_A05a / W08_A09a / W10_A09a，与规格 §3.4.7 独立重算名单逐 id 一致）；
            //   最低值 −6.5584 → **−13.9584**（W08_A01b：range 30 ⇒ 4.4 + 缺 angle 3 = 7.4）。
            // 计价缺口批（2026-12-15 P1=(c)：cost_spirit 每 20 点 +1 分，cost_stamina 每 15 点 +1 分）：
            //   v4 active 577 行 cost_spirit>0（唯一 0 = W05_A03a）全员产分、cost_stamina 内置全 0 ⇒ 577 行 Total 上移；
            //   负分仍 **13**（集合不变）；minActive −13.9584 → **−12.8584**（W08_A01b，spirit 22 ⇒ +1.1）；
            //   被动侧不动（minPassive 10.5683 逐位不变）；逐行实跑见同批重生成的 dev/diagnostics/integral.tsv（577 行 diff）。
            // 2026-12-22 年份额度改造（额度 = 8 + 6.5×T(年)，高槽额度抬高）：实跑翻面：
            //   负分 13 → **7**（转正的 6 行：W06_A07a / W07_A04a / W08_A03a / W08_A05a / W08_A09a / W10_A09a）；
            //   minActive −12.8584 → **−13.2385**（仍 W08_A01b）；
            //   被动侧 minPassive 10.5683 → **10.1882**（W15_P01a）；逐行实跑见同批重生成的 dev/diagnostics/integral.tsv。
            // 2026-12-22 第 2 批 伤害当量池统一（瞬发/DoT×0.9/赋能×触发×弹射/launch×shots 合并只过一次免费档 1.0，
            // 每 1.0 当量 −4）：内置库 140 余条 empower 触发技的载荷当量 × 触发次数 ⇒ 耗分上升、41 条 DoT 行重算：
            //   负分 7 → **51**（新增 44 行：B01~B28_A01a 28 行 + S01~S08_A01a 8 行 + W01/W02/W19/W20 的 A01a/A01b 共 8 行）；
            //   minActive −13.2385 → **−81.7118**（W07_A01a：载荷 1.24×触发 4×弹射 5 = 24.8 当量、叠窗口与几何）；
            //   被动侧 minPassive **10.1882** 逐位不变（被动无 payloads）；逐行实跑见同批重生成的 dev/diagnostics/integral.tsv。
            // 2026-12-22 第 3 批（增益归一化 + 4 处漏斗补齐）：136 行 Total 下移（stat2 计费 / dash 计费 /
            // 受击窗口计费 / attack_speed·crit·抗性分母与固定值去 ×5）：
            //   负分 51 → **55**（新增 4：W01_A08b / W06_A01a / SHARED_CASTLE / W19_A08b）；
            //   minActive **−81.7118**（W07_A01a）与 minPassive **10.1882**（W15_P01a）均逐位不动；
            //   分档 53/6/53/466/0 → **57/5/56/460/0**；逐行实跑见同批重生成的 dev/diagnostics/integral.tsv。
            // 2026-12-22 第 6 批 负分调值（尘拍：调数据把 55 条负分拉回 ≥0；甲组 36 + 乙组 14 + 丙组 5）：
            //   负分 55 → **0**（全库主动 578 行零负分）；
            //   minActive −81.7118（W07_A01a）→ **0.0015**（W08_A01a：scale 3.09→1.61 + scale 计费回落，贴 0 但 ≥0）；
            //   裕量分档 57/5/56/460/0 **不变**（55 条原全在 <1 档，调值后仍在 <1 档；53 条落 <0.5、2 条回到 ≥0.5）；
            //   minPassive 10.1882 逐位不变；逐行实跑见同批重生成的 dev/diagnostics/integral.tsv。
            Assert.Equal(0, negative);
            Assert.Equal(0.0015, Math.Round(minActive, 4));
            // 被动平衡批 3a（丙计耗分）：被动 Total = 额度 − 被动耗分 ⇒ 最小剩余从「== 额度 21.0683」
            // 变为 W15_P01a 的 21.0683 − 10.5 = 10.5683；2026-12-22 新额度下 W15_P01a 额度 20.6882 − 10.5 = **10.1882**。
            // [规格同步 · 2026-12-25 组合拳批] 被动大幅放大 ⇒ 被动剩余分整体贴地：minPassive 10.1882 → 0.9981（B01_P08a 等）
            Assert.Equal(0.9981, Math.Round(minPassive, 4));
            // 裕量分档：实跑值（规格 §7 写 [3,10)=81/[10,50)=381，重算为 82/380 —— 以实跑为准，见报告偏离）
            // 模块组装化批 B5a：82/380 → **84/378**（W01_A02a 34.7969 → 7.9649、W19_A02a 33.8369 → 7.1969，
            // 两行从 [10,50) 档落进 [3,10) 档；成因＝引导产分×载体强度 + 载荷×0.8 + 13 发总弹数耗分，见 tsv 2 行 diff）。
            // legacy 退役批·R1b（A11 甲静态 ×1.3）：W03_A05a / W21_A05a 剩余 12.9026 → **9.8066**
            // （shield 40→52 / dmg_taken 20→26，耗分 10.32 → 13.416）⇒ 两行从 [10,50) 落进 [3,10)：84/378 → **86/376**。
            // fix 批 5 · D-16（开关型 zone 持续时间不计加成）：8 行跨档（逐行实跑，见同批重生成的 tsv 41 行 diff）：
            //   b5 → b4 五行：W05_A03a 142.5417→32.5417、W01_A09b / W19_A09b 54.2667→18.8667、
            //     W02_A08a / W20_A08a 53.3638→17.9638（全部退出 ≥50 档 ⇒ **≥50 档归零**）；
            //   b4 → b3 两行：W01_A08b / W19_A08b 21.0605→8.0105；
            //   b3 → b2 一行：W18_A02a 5.9036→2.7536。
            // ⇒ 91/20/86/376/5 → **91/21/87/379/0**（总行数 578 不变；b1 91 不动）。
            // C 平衡批 · C4：119 行耗分上升（总 Δ −410.6）⇒ 跨档后实跑 **97/20/97/364/0**
            // （b1 新增 13 条负分行 + W16_A02a 落回 <1 档；b4 有 15 行跌进 b3/b2）。
            // 2026-12-22 年份额度改造：高槽额度抬高（槽 9 23.4 → 40.47）⇒ 实跑 13/90/102/373/0 → **11/48/50/469/0**（b1 = 7 负分 + 4 行 [0,1)）。
            // 2026-12-22 第 2 批 伤害当量池统一：44 行新进负分（b1 吃进 44 负分 + 原 [3,10) 档 5 行回落 ⇒ 53/6/53/466/0）。
            // [规格同步 · 2026-12-25 组合拳批] 主动全体 cd/cost→1 并放大主效果吃盈余 ⇒ 槽位额度只吃底子 ⇒ 分档实跑 321/51/19/187/0
            // [规格同步 · 2026-12-26 击杀节奏重设] cd/cost 回填 + scale 重设 ⇒ 分档 321/51/19/187/0 → 64/87/145/282/0
            Assert.Equal(61, b1);
            Assert.Equal(86, b2);
            Assert.Equal(147, b3);
            Assert.Equal(284, b4);
            Assert.Equal(0, b5);
            // 分档合计必须等于总行数（n1：旧串 11+48+50+469+0 是上批分档，虽同值 578 但失去自检对照意义）
            Assert.Equal(61 + 86 + 147 + 284 + 0, active);

            // 2026-12-22 年份额度改造（实跑回填）：
            //   W16_A02a 1.2153 → **1.8085**；W04_A07a 20.0631 → **28.8241**；
            //   W18_A02a 3.8536 → **4.4468**；W05_A02a 18.0536 → **18.6468**。
            // [规格同步 · 2026-12-25 组合拳批] 四行样例按实跑同步
            Assert.Equal(5.8418, Math.Round(sample["W16_A02a"], 4));
            // [规格同步 · 2026-12-26 击杀节奏重设] W04_A07a / W18_A02a / W05_A02a cd/cost 回填 ⇒ 按实跑同步
            Assert.Equal(24.4575, Math.Round(sample["W04_A07a"], 4));
            Assert.Equal(3.5151, Math.Round(sample["W18_A02a"], 4));
            Assert.Equal(17.3468, Math.Round(sample["W05_A02a"], 4));
        }

        [Fact]
        public void SourceLock_DiagnosticsCommandIsWiredAndCheckable()
        {
            string program = ReadSource("dev", "GateTool", "Program.cs");
            Assert.Equal(2, CountOccurrences(program, "int IntegralDiagnostics("));
            Assert.Contains("if (cmd == \"integral-diagnostics\") return IntegralDiagnostics(args);", program);
            Assert.Contains("\"dev/diagnostics/integral.tsv\"", program);
            Assert.Contains("INTEGRAL-DIAGNOSTICS OK (--check)", program);
            // 红线段：反射失败必须打 FAIL 并返回 1（禁哑 catch —— 本命令内不得出现空 catch 块）
            Assert.DoesNotContain("catch { }", program);
            Assert.DoesNotContain("catch {", program);
        }

        private static string Fmt(float v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
