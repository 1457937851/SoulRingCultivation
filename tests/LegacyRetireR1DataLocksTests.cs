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
    /// legacy 退役批 · R1a（a2 纯报废）落定锁：被动 `passive_condition.radius` / `duration` 连机制带数据一起退役，
    /// 光环与真身领域落引擎缺省 **12 米持续展开**（脉冲语义放弃，行为变已登记 spec §4.1）。
    ///
    /// 三面数据同锁（v3 源 / v4 随包库 / 被动 CSV 运行期源）：
    ///   · v3 源 57 行 + v4 57 行 + CSV 60 行（多出 W22_P07/P08/P09——v3/v4 无 condition 但 CSV 写了 radius=12）；
    ///   · 其余行零触碰：hp_pct 4 行原值保留，全库只允许这 4 行带 condition（负锁，防「顺手删了别的键」）；
    ///   · 55 条真身行 desc 改写为「以 12 米为界持续展开领域」，禁残留「脉冲」文案。
    /// 引擎面：真身光环 Radius 恒 12（condition 写了也不读）、ally_aura 同样恒 12。
    ///
    /// 行数不变锁：被动 504 / 主动 578 —— a2 是键面退役不是删行。
    /// </summary>
    public sealed class LegacyRetireR1DataLocksTests
    {
        private const string PassiveFile = "passive_skill_defs.csv";
        private const string DescTail = "以 12 米为界持续展开领域";

        /// <summary>spec 附录 A 的 57 行（55 true_body_active + W11_P06a/W18_P06a 两条 ally_aura）。</summary>
        private static readonly string[] RetiredIds =
        {
            "W01_P08a", "W02_P09a", "W03_P08a", "W04_P08a", "W05_P08a", "W06_P08a",
            "W07_P08a", "W08_P08a", "W10_P07a", "W11_P06a", "W11_P07a", "W12_P08a",
            "W13_P08a", "W15_P08a", "W16_P08a", "W17_P08a", "W18_P06a", "W18_P08a",
            "W19_P07a", "W20_P08a", "W21_P08a", "B01_P09a", "B02_P09a", "B03_P09a",
            "B04_P08a", "B05_P07a", "B06_P08a", "B07_P08a", "B08_P09a", "B09_P08a",
            "B10_P07a", "B11_P08a", "B12_P08a", "B13_P08a", "B14_P07a", "B15_P08a",
            "B16_P08a", "B17_P08a", "S01_P07a", "S02_P08a", "S03_P07a", "S04_P07a",
            "S05_P07a", "S06_P07a", "S07_P07a", "S08_P08a", "B18_P09a", "B19_P09a",
            "B20_P08a", "B21_P08a", "B22_P08a", "B23_P08a", "B24_P09a", "B25_P09a",
            "B26_P08a", "B27_P08a", "B28_P07a"
        };

        /// <summary>hp_pct 4 行（保留不动，不在附录 A 表内）。</summary>
        // 2026-12-25 条件型被动扩充批：新增 52 条 hp_below（坦克/防御装 hp_pct=35、其余 hp_pct=50）
        // ⇒ 带 passive_condition 的被动从 4 条 → 56 条（唯一条件键仍是 hp_pct，逐 id 锁钉）。
        /// <summary>四表 CSV 冻结口径的原 4 条 hp_pct 条件被动（CSV 无 480 条新增 v4-only 被动）。</summary>
        private static readonly string[] LegacyHpPctIds = { "W02_P04a", "W20_P04a", "B02_P01a", "B25_P01a" };

        private static readonly string[] HpPctIds =
        {
            "B01_P13a", "B02_P01a", "B03_P14a", "B04_P14a", "B05_P14a", "B06_P14a", "B07_P13a", "B08_P13a",
            "B09_P14a", "B10_P14a", "B11_P13a", "B12_P14a", "B13_P14a", "B14_P14a", "B15_P14a", "B16_P14a",
            "B17_P13a", "B18_P13a", "B19_P14a", "B20_P13a", "B21_P14a", "B22_P14a", "B23_P14a", "B24_P13a",
            "B25_P01a", "B26_P14a", "B27_P13a", "B28_P13a", "S01_P14a", "S02_P13a", "S03_P13a", "S04_P14a",
            "S05_P14a", "S06_P14a", "S07_P14a", "S08_P13a", "W01_P14a", "W02_P04a", "W03_P14a", "W04_P14a",
            "W05_P14a", "W06_P13a", "W07_P14a", "W08_P14a", "W10_P14a", "W11_P13a", "W12_P13a", "W13_P14a",
            "W15_P14a", "W16_P14a", "W17_P14a", "W18_P13a", "W19_P14a", "W20_P04a", "W21_P14a", "W22_P14a"
        };

        // ---------------------------------------------------------------- 数据面

        [Fact]
        public void A2_V3Source_57Rows_RadiusDurationCleared_AndOnlyHpPctRemains()
        {
            List<SkillDefV3> passives = LoadV3Passives();
            var byId = passives.ToDictionary(d => d.SkillId, StringComparer.Ordinal);
            foreach (string id in RetiredIds)
            {
                Assert.True(byId.TryGetValue(id, out SkillDefV3 def), "v3 源库缺行：" + id);
                Assert.False(HasRetiredKey(def), id + " 仍残留 passive_condition.radius/duration（v3 源库）");
                Assert.True(def.PassiveCondition == null || def.PassiveCondition.Count == 0,
                    id + " 的 passive_condition 应整体缺席（a2 后该行再无其他条件键）");
            }
            AssertOnlyHpPctCarriesCondition(passives, "v3 源库");
        }

        [Fact]
        public void A2_V4Library_57Rows_RadiusDurationCleared_AndOnlyHpPctRemains()
        {
            List<SkillDefV3> passives = LoadV4Passives();
            var byId = passives.ToDictionary(d => d.SkillId, StringComparer.Ordinal);
            foreach (string id in RetiredIds)
            {
                Assert.True(byId.TryGetValue(id, out SkillDefV3 def), "v4 随包库缺行：" + id);
                Assert.False(HasRetiredKey(def), id + " 仍残留 passive_condition.radius/duration（v4 随包库）");
                Assert.True(def.PassiveCondition == null || def.PassiveCondition.Count == 0,
                    id + " 的 passive_condition 应整体缺席（v4）");
            }
            AssertOnlyHpPctCarriesCondition(passives, "v4 随包库");
        }

        [Fact]
        public void A2_PassiveCsv_60Rows_RadiusDurationCleared_IncludingW22Three()
        {
            List<PassiveSkillRowV2> rows = LoadPassiveCsv();
            Assert.Equal(504, rows.Count);                       // 行数不变（a2 不删行）
            var byId = rows.ToDictionary(r => r.SkillId, StringComparer.Ordinal);

            // 57 行（v3/v4 共有）+ W22_P07/P08/P09（仅 CSV 写 radius=12，阻塞 1 修正）
            foreach (string id in RetiredIds)
            {
                string csvId = id.Substring(0, id.Length - 1);
                Assert.True(byId.TryGetValue(csvId, out PassiveSkillRowV2 row), "CSV 缺行：" + csvId);
                Assert.False(HasRetiredKey(row.Condition), csvId + " 仍残留 condition.radius/duration（CSV）");
            }
            foreach (string id in new[] { "W22_P07", "W22_P08", "W22_P09" })
            {
                Assert.True(byId.TryGetValue(id, out PassiveSkillRowV2 row), "CSV 缺行：" + id);
                Assert.False(HasRetiredKey(row.Condition), id + " 仍残留 condition.radius（CSV，W22 三行）");
                Assert.True(row.Condition.IsEmpty, id + " 的 condition 应整体为空（W22 三行只剩已退役的 radius）");
            }

            // 四表 CSV 红线冻结：仍只剩原 4 行 hp_pct 带条件（新增 52 条 hp_below 是 v4-only，CSV 无行）
            var withCondition = rows.Where(r => !r.Condition.IsEmpty).Select(r => r.SkillId).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var expect = LegacyHpPctIds.Select(x => x.Substring(0, x.Length - 1)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert.Equal(expect, withCondition);
            foreach (string id in expect)
            {
                Assert.True(byId[id].Condition.Has("hp_pct"), id + " 的 hp_pct 丢了");
                Assert.Single(byId[id].Condition.Keys);
            }
        }

        [Fact]
        public void A2_HpPctValues_AreUntouched()
        {
            // 负锁：a2 只碰 radius/duration，hp_below 触发的 4 行原值必须逐位不变（50 / 40 / 30 / 25）。
            var expect = new Dictionary<string, string>
            {
                { "W02_P04a", "50" }, { "W20_P04a", "50" }, { "B02_P01a", "35" }, { "B25_P01a", "35" }
            };
            var v3 = LoadV3Passives().ToDictionary(d => d.SkillId, StringComparer.Ordinal);
            var v4 = LoadV4Passives().ToDictionary(d => d.SkillId, StringComparer.Ordinal);
            foreach (var kv in expect)
            {
                Assert.Equal(kv.Value, v3[kv.Key].PassiveCondition["hp_pct"]);
                Assert.Equal(kv.Value, v4[kv.Key].PassiveCondition["hp_pct"]);
            }
        }

        [Fact]
        public void A2_TrueBodyDesc_RewrittenToSustainedDomain_NoPulseWording()
        {
            var v4 = LoadV4Passives().ToDictionary(d => d.SkillId, StringComparer.Ordinal);
            int rewritten = 0;
            foreach (string id in RetiredIds)
            {
                SkillDefV3 def = v4[id];
                if (id == "W11_P06a" || id == "W18_P06a") continue;   // ally_aura 两行半径=缺省，文案不动
                rewritten++;
                string desc = def.DisplayDesc ?? "";
                Assert.Contains(DescTail, desc, StringComparison.Ordinal);
                Assert.DoesNotContain("脉冲", desc);
                // 生成器同口径核：读点已删 ⇒ Generate 恒落「12 米持续展开」缺省串（不再渲染自定义半径/脉冲）。
                string generated = SkillForgeDescription.Generate(def);
                Assert.Contains(DescTail, generated, StringComparison.Ordinal);
                Assert.DoesNotContain("脉冲", generated);
            }
            Assert.Equal(55, rewritten);
        }

        // ---------------------------------------------------------------- 引擎面（a2 缺省 12m 持续）

        [Fact]
        public void A2_Engine_TrueBodyAura_DefaultsTo12m_AndIgnoresConditionRadius()
        {
            // 用 CSV 真实行（W01_P08）构造引擎输入：condition 已空 ⇒ 半径走缺省；再手工塞一个 radius=30
            // 证明「键即使写了也不再被读」（a2 后引擎零读点）。
            List<PassiveSkillRowV2> rows = LoadPassiveCsv();
            PassiveSkillRowV2 row = rows.First(r => r.SkillId == "W01_P08");
            Assert.True(row.Condition.IsEmpty);

            var ctx = new PassiveContext { SoulId = "W01", IsTrueBodyActive = true };
            PassiveAggregateResult linked = PassiveEngine.Compute(new[] { new PassiveSkillEntry(row, 10f, 1) }, ctx);
            Assert.Single(linked.TrueBodyAuras);
            Assert.Equal(12f, linked.TrueBodyAuras[0].Radius, 3);   // 拍板缺省 12 米（字面锁，禁改成引用常量自证）

            SkillParamMap condMap;
            Assert.True(SkillParamRules.TryParseCondition(PassiveTrigger.TrueBodyActive, "radius=30", out condMap, out string err), err);
            var patched = new PassiveSkillRowV2
            {
                SkillId = row.SkillId, WuhunId = row.WuhunId, Slot = row.Slot, NameBase = row.NameBase,
                DisplayDesc = row.DisplayDesc, Mode = row.Mode, Trigger = row.Trigger, ScopeTag = row.ScopeTag,
                Effects = row.Effects, Condition = condMap
            };
            PassiveAggregateResult linked2 = PassiveEngine.Compute(new[] { new PassiveSkillEntry(patched, 10f, 1) }, ctx);
            Assert.Single(linked2.TrueBodyAuras);
            Assert.Equal(12f, linked2.TrueBodyAuras[0].Radius, 3);   // condition.radius=30 写了也不读
        }

        [Fact]
        public void A2_Engine_AllyAura_DefaultsTo12m_AndIgnoresConditionRadius()
        {
            List<PassiveSkillRowV2> rows = LoadPassiveCsv();
            PassiveSkillRowV2 row = rows.First(r => r.SkillId == "W11_P06");
            Assert.True(row.Condition.IsEmpty);
            var ctx = new PassiveContext { SoulId = "W11", HasFriendlyAlliesInAura = true };
            PassiveEventResult res = PassiveEngine.EvaluateAllyAura(new[] { new PassiveSkillEntry(row, 10f, 1) }, ctx);
            Assert.True(res.Triggered);
            Assert.Equal(12f, res.Radius, 3);   // 拍板缺省 12 米（字面锁）

            SkillParamMap condMap;
            Assert.True(SkillParamRules.TryParseCondition(PassiveTrigger.AllyAura, "radius=30", out condMap, out string err), err);
            var patched = new PassiveSkillRowV2
            {
                SkillId = row.SkillId, WuhunId = row.WuhunId, Slot = row.Slot, NameBase = row.NameBase,
                DisplayDesc = row.DisplayDesc, Mode = row.Mode, Trigger = row.Trigger, ScopeTag = row.ScopeTag,
                Effects = row.Effects, Condition = condMap
            };
            PassiveEventResult res2 = PassiveEngine.EvaluateAllyAura(new[] { new PassiveSkillEntry(patched, 10f, 1) }, ctx);
            Assert.True(res2.Triggered);
            Assert.Equal(12f, res2.Radius, 3);   // condition.radius=30 写了也不读
        }

        // ---------------------------------------------------------------- 源码锁（禁复辟）

        [Fact]
        public void A2_Source_PulseSchedulingDeleted_And_NoConditionRadiusDurationReads()
        {
            string engine = ReadSource("src", "Core", "PassiveEngine.cs");
            string runtime = ReadSource("src", "PassiveRuntime.cs");
            string rules = ReadSource("src", "Core", "PassiveDefParamRules.cs");

            // a2：duration 语义退役 ⇒ 真身光环脉冲调度整链（字段/分支/方法/计数表）不得复辟。
            Assert.DoesNotContain("PulseIntervalSeconds", engine);
            Assert.DoesNotContain("PulseIntervalSeconds", runtime);
            Assert.DoesNotContain("ExecuteTrueBodyPulse", runtime);
            Assert.DoesNotContain("TrueBodyNextPulseAt", runtime);

            // a2：被动引擎不再读 condition.radius / condition.duration（读点已删，半径恒缺省 12）。
            Assert.DoesNotContain("GetFloat(\"radius\"", engine);
            Assert.DoesNotContain("GetFloat(\"duration\"", engine);

            // 消费判据翻面：radius/duration 归零消费黄码单源，不再进 trigger 消费表。
            Assert.Contains("\"radius\", \"duration\"", rules);
        }

        // ---------------------------------------------------------------- 行数不变锁

        [Fact]
        public void A2_RowCounts_Active578_Passive504_Unchanged()
        {
            List<SkillDefV3> v4 = LoadV4All();
            Assert.Equal(1562, v4.Count);
            Assert.Equal(578, v4.Count(d => d.Kind == SkillDefKind.Active));
            Assert.Equal(984, v4.Count(d => d.Kind == SkillDefKind.Passive));
        }

        // ---------------------------------------------------------------- 辅助

        private static bool HasRetiredKey(SkillDefV3 def)
        {
            return def.PassiveCondition != null
                   && (def.PassiveCondition.ContainsKey("radius") || def.PassiveCondition.ContainsKey("duration"));
        }

        private static bool HasRetiredKey(SkillParamMap map)
        {
            return map.Has("radius") || map.Has("duration");
        }

        private static void AssertOnlyHpPctCarriesCondition(List<SkillDefV3> passives, string label)
        {
            var withCondition = passives
                .Where(d => d.PassiveCondition != null && d.PassiveCondition.Count > 0)
                .Select(d => d.SkillId)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            var expect = HpPctIds.OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert.Equal(expect, withCondition);
            foreach (SkillDefV3 def in passives.Where(d => d.PassiveCondition != null && d.PassiveCondition.Count > 0))
            {
                Assert.Equal(new[] { "hp_pct" }, def.PassiveCondition.Keys.ToArray());
                Assert.Equal(PassiveTrigger.HpBelow, def.PassiveTrigger);
            }
            Assert.Equal(984, passives.Count);   // [2026-12-25 条件型被动扩充批] 504 → 984（+480）
        }

        private static List<SkillDefV3> LoadV4All()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            return new List<SkillDefV3>(result.Defs);
        }

        private static List<SkillDefV3> LoadV4Passives()
        {
            return LoadV4All().Where(d => d.Kind == SkillDefKind.Passive).ToList();
        }

        private static List<SkillDefV3> LoadV3Passives()
        {
            // v3 归档库直读 codec（与 golden oracle 同口径：不走版本门）
            string path = Path.Combine(RepoRoot(), "dev", "migration", "skill_baseline_v3.json");
            Assert.True(File.Exists(path), "找不到 v3 源库：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillForgeLibraryCodec.TryParse(text, out defs, out error), path + "：" + error);
            return defs.Where(d => d.Kind == SkillDefKind.Passive).ToList();
        }

        private static List<PassiveSkillRowV2> LoadPassiveCsv()
        {
            string path = Path.Combine(RepoRoot(), "data", PassiveFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            List<PassiveSkillRowV2> rows = SkillCsvV2Parser.ParsePassiveCsv(text, PassiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
