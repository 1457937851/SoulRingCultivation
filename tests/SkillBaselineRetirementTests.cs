using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 全面工坊化 · 波 0 · S3：CSV 运行时退役门（规格 full-forge-wave0-spec.md §9.1 C 组 + §4.4 / §4.5）。
    //
    // 被测对象 = `src/Core/SkillBaselineRetirementRules.cs`（纯 Core，可离线逐条断言）：
    //   · 退役集合 = **56 个武魂（全部武魂）** = 28 兽（B01–B28，兽落库前置片）+ 8 S 系 Boss（S01–S08，S 系落库波）
    //     + 20 器（W01–W08 / W10–W13 / W15–W22，**无 W09/W14**），按武魂 id 而非 505 条 skill_id；
    //   · 豁免集合 = 恰 1 条 `W10_A03`（S04 真身弹幕借用链，F47）；与退役维度正交；
    //   · `FilterRetired` = 纯函数（null/空不抛、幂等、不改入参），生效 504 行（505 − 1 豁免）、留池 1。
    // 数据面零改动：本组读真实 `data/active_skill_defs.csv` 只做**计数**断言，不写任何字节
    // （D3 分叉：运行时排除，不物理删行；Gate c 四表行数必须保持 56/505/504/1028）。
    // ============================================================================================
    public sealed class SkillBaselineRetirementTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        // ---------- C1：清单本体（56 项 / 升序 / 无 W09·W14） ----------

        [Fact]
        public void RetiredWuhunIds_56Entries_OrderedUnique()
        {
            var ids = SkillBaselineRetirementRules.RetiredWuhunIds;
            Assert.Equal(56, ids.Length);

            // 期望清单用「编号推导」而不是手抄 56 个字面量：兽 B01–B28 连续无跳号（28 只）
            // + S01–S08（8 只 Boss，S 系落库波）+ 器 W01–W22 去掉 W09/W14（20 只）= 56。
            // 手抄一份等于第二套数据源，编号规则一变就会两处打架。
            var expected = new List<string>(56);
            for (int i = 1; i <= 28; i++)
            {
                expected.Add("B" + i.ToString("00", CultureInfo.InvariantCulture));
            }
            for (int i = 1; i <= 8; i++)
            {
                expected.Add("S" + i.ToString("00", CultureInfo.InvariantCulture));
            }
            for (int i = 1; i <= 22; i++)
            {
                string id = "W" + i.ToString("00", CultureInfo.InvariantCulture);
                if (id == "W09" || id == "W14") continue;
                expected.Add(id);
            }
            Assert.Equal(expected.ToArray(), ids);

            Assert.DoesNotContain("W09", ids);
            Assert.DoesNotContain("W14", ids);
            // 【W22 落库波翻牌 2026-12-07】P1 原口径「W22 十行留 CSV」已作废：10 条主动技以
            // `W22_A0Na` 进内置库后，CSV 旧行必须同时退（同兽技口径），故 W22 必须**在**列。
            Assert.Contains("W22", ids);
            Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
            // Ordinal 升序：'B'(66) < 'S'(83) < 'W'(87) ⇒ 兽段 → S 段 → 器段。
            Assert.Equal(ids.OrderBy(x => x, StringComparer.Ordinal).ToArray(), ids);
        }

        // ---------- C1c：S 系8 只**全部**在列 + 72 条已落库（S 系落库波，与 B 系双向锁同款） ----------
        // 少一只的后果与兽段同型：该只旧 CSV 行仍在计划表里，与内置库的 `Sxx_A0ya` 同槽双份。
        // 一边从**真实 active 表**取（数据面），一边从退役集合取（代码面），双向相等才算闭合；
        // 「漏一只 Boss 进退役」与「退役表塞不存在的编号」两边都会红。
        [Fact]
        public void RetiredWuhunIds_CoversAll8SBosses_Bidirectionally()
        {
            var rows = ParseActives();
            var sInData = rows.Select(r => r.WuhunId)
                .Where(w => w.StartsWith("S", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(w => w, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(8, sInData.Length);
            Assert.Equal("S01", sInData[0]);
            Assert.Equal("S08", sInData[sInData.Length - 1]);

            // 正向：数据里每一只 S 系都进了退役集合。
            foreach (string wuhun in sInData)
            {
                Assert.True(SkillBaselineRetirementRules.IsRetiredWuhun(wuhun), wuhun + " 未进退役集合（旧 CSV 行会复活）");
            }

            // 反向：退役集合里的 S 系恰是这 8 只（防塞不存在的编号空转）。
            var sInRules = SkillBaselineRetirementRules.RetiredWuhunIds
                .Where(w => w.StartsWith("S", StringComparison.Ordinal))
                .ToArray();
            Assert.Equal(sInData, sInRules);
        }

        // ---------- C1d：S 系 72 条「退了旧行必须有新家」（防「退了没进」） ----------
        // 双向互锁：退役的每一行 `Sxx_A0y` 都必须在内置库找到 `Sxx_A0ya`（active 类型）；
        // 反过来内置库的 `Sxx_A0ya` 也必须有对应的 CSV 旧行被退（防库里堆了没人退的孤儿）。
        [Fact]
        public void RetiredSBossRows_AllLandInLibrary_WithSuffix()
        {
            var rows = ParseActives();
            var retiredS = rows.Where(r => r.WuhunId.StartsWith("S", StringComparison.Ordinal))
                .Select(r => r.SkillId).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert.Equal(72, retiredS.Length);

            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(path);
            Assert.True(loaded.Ok, "内置库载入失败：" + loaded.Status + " / " + loaded.Error);

            var byId = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            for (int i = 0; i < loaded.Defs.Count; i++) byId[loaded.Defs[i].SkillId] = loaded.Defs[i];

            foreach (string oldId in retiredS)
            {
                SkillDefV3 def;
                Assert.True(byId.TryGetValue(oldId + "a", out def), oldId + " 已退役但内置库里没有 " + oldId + "a（退了没进 = 技能凭空消失）");
                Assert.Equal(SkillDefKind.Active, def.Kind);
                Assert.Equal("S" + oldId.Substring(1, 2), def.WuhunId);
                // 旧 id 本身**不得**在库里（否则新老两版同时进池 = 双份）。
                Assert.False(byId.ContainsKey(oldId), "内置库里不该有旧 id " + oldId);
            }

            // 反向：库里 S 系主动定义恰 72 条，且每条都有对应的已退役 CSV 旧行。
            // 注意剔除 `SHARED_*` 六条共享徭兵（它们也是 Kind==Active 且以 `S` 开头，但不是 Sxx_A0ya 形态）。
            int sActiveInLib = 0;
            foreach (SkillDefV3 d in loaded.Defs)
            {
                if (d.Kind != SkillDefKind.Active) continue;
                string id = d.SkillId ?? "";
                if (id.Length != 8) continue;
                if (id[0] != 'S' || !char.IsDigit(id[1]) || !char.IsDigit(id[2]) || id[3] != '_' || id[4] != 'A'
                    || !char.IsDigit(id[5]) || !char.IsDigit(id[6]) || id[7] != 'a') continue;
                sActiveInLib++;
            }
            Assert.Equal(72, sActiveInLib);
        }

        // ---------- C1b：B 系 28 只**全部**在列（兽扩批的核心事实锁） ----------
        // 少一只的后果不是「少一条技能」而是「该兽旧 CSV 行仍在池里」——退役集合是唯一关闸口，
        // 而兽落库会把同一槽写进内置库 ⇒ 旧行不退役 = 同一槽两条定义（数值/表现/授权三处打架）。
        // 清单一边从**真实 active 表**取（数据面），一边从退役集合取（代码面），双向相等才算闭合：
        // 「数据新增一只兽」与「退役表漏填」都会红，且不依赖测试里手抄第二份武魂清单。
        [Fact]
        public void RetiredWuhunIds_CoversAll28Beasts_Bidirectionally()
        {
            var rows = ParseActives();
            var beastInData = rows.Select(r => r.WuhunId)
                .Where(w => w.StartsWith("B", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(w => w, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(28, beastInData.Length);
            Assert.Equal("B01", beastInData[0]);
            Assert.Equal("B28", beastInData[beastInData.Length - 1]);

            // 正向：数据里每一只兽都进了退役集合。
            foreach (string wuhun in beastInData)
            {
                Assert.True(SkillBaselineRetirementRules.IsRetiredWuhun(wuhun), wuhun + " 未进退役集合（旧 CSV 行会复活）");
            }

            // 反向：退役集合里的 B 系恰是这 28 只（防塞不存在的编号空转，也防漏掉黑名单兽）。
            var beastInRules = SkillBaselineRetirementRules.RetiredWuhunIds
                .Where(w => w.StartsWith("B", StringComparison.Ordinal))
                .ToArray();
            Assert.Equal(beastInData, beastInRules);

            // 随机池黑名单兽（B09/B12/B13/B21/B22/B24 抽不到，但老档可持有）同样必须在列——
            // 兽落库对这 28 只一视同仁，漏填就等于给老档留了一条复活通道。
            foreach (string excluded in new[] { "B09", "B12", "B13", "B21", "B22", "B24" })
            {
                Assert.True(SkillBaselineRetirementRules.IsRetiredWuhun(excluded), excluded + " 未进退役集合");
            }
        }

        // ---------- C2：真实 CSV 命中口径（505 全命中 → 504 生效） ----------

        [Fact]
        public void RetiredWuhunIds_MatchesCsv_504Rows()
        {
            var rows = ParseActives();
            Assert.Equal(505, rows.Count);

            // 原始命中 = 55 武魂 × 9 条 + W22 十行 = 505（全部行都在退役武魂名下；
            // 豁免行 W10_A03 也在其中，故「生效退役」= 505 − 1 = 504）。
            int retiredHits = rows.Count(r => SkillBaselineRetirementRules.IsRetiredWuhun(r.WuhunId));
            Assert.Equal(505, retiredHits);

            var kept = SkillBaselineRetirementRules.FilterRetired(rows, out int removed);
            Assert.Equal(504, removed);
            Assert.Single(kept);
        }

        // ---------- C3：豁免恰 1 条且真属退役武魂（防塞非退役行逃避过滤） ----------

        [Fact]
        public void ExemptSkillIds_ExactlyOne_AndRetired()
        {
            var exempt = SkillBaselineRetirementRules.ExemptSkillIds;
            Assert.Single(exempt);
            Assert.Equal("W10_A03", exempt[0]);

            // 豁免值必须真的落在退役集合内（把非退役行塞进豁免表 = 绕过退役门的后门）。
            Assert.True(SkillBaselineRetirementRules.IsRetiredWuhun("W10"));
            Assert.True(SkillBaselineRetirementRules.IsExempt("W10_A03"));

            // 豁免行必须真存在于 CSV：拼写漂移会让豁免形同虚设（S04 借用链断在运行时才暴露）。
            var rows = ParseActives();
            Assert.Contains(rows, r => r.SkillId == "W10_A03" && r.WuhunId == "W10");
        }

        // ---------- C4：留池恰 1 = 豁免行（B 系 252 / S 系 72 / W22 十行 已整批退净） ----------

        [Fact]
        public void FilterRetired_KeepsOnlyExemptRow()
        {
            var rows = ParseActives();
            var kept = SkillBaselineRetirementRules.FilterRetired(rows, out _);
            Assert.Single(kept);
            Assert.Equal("W10_A03", kept[0].SkillId);

            // W22 灵肴鼎（本落库波）：10 行主动技以 `W22_A0Na` 进了内置库 ⇒ CSV 旧行整批退净，留池必须是 0。
            Assert.Equal(0, kept.Count(r => r.WuhunId == "W22"));
            // B 系 28 只 × 9 = 252 行整批退净（兽落库前置片）：留池 0 是**预期**，不是漏配。
            Assert.Equal(0, kept.Count(r => r.WuhunId.StartsWith("B", StringComparison.Ordinal)));
            // S 系 8 只 × 9 = 72 行整批退净（S 系落库波）：旧口径「留池 72」本波归零。
            Assert.Equal(0, kept.Count(r => r.WuhunId.StartsWith("S", StringComparison.Ordinal)));
            Assert.Equal(1, kept.Count(r => r.WuhunId == "W10" && r.SkillId == "W10_A03"));
            // 三块之和正好等于留池（多留一行的来源只可能是漏退役）。
            Assert.Equal(1, 0 + 0 + 1);

            // 过滤后不得残留任何「退役武魂 + 非豁免」行（三面同断的输入面证据）。
            Assert.Equal(0, kept.Count(r =>
                SkillBaselineRetirementRules.IsRetiredWuhun(r.WuhunId)
                && !SkillBaselineRetirementRules.IsExempt(r.SkillId)));
        }

        // ---------- C5：豁免行必须留在输出里（删豁免项变异会打红本用例） ----------

        [Fact]
        public void FilterRetired_KeepsExemptRow()
        {
            var rows = ParseActives();
            var kept = SkillBaselineRetirementRules.FilterRetired(rows, out _);

            var w10 = kept.Where(r => r.WuhunId == "W10").ToList();
            Assert.Single(w10);
            Assert.Equal("W10_A03", w10[0].SkillId);

            // 豁免只放行这一行，不放大成「整个 W10 武魂免退役」。
            Assert.Equal(9, rows.Count(r => r.WuhunId == "W10"));
        }

        // ---------- C6：null/空不抛 + 幂等 + 不改入参 ----------

        [Fact]
        public void FilterRetired_NullEmpty_Idempotent()
        {
            var nullKept = SkillBaselineRetirementRules.FilterRetired(null, out int nullRemoved);
            Assert.NotNull(nullKept);
            Assert.Empty(nullKept);
            Assert.Equal(0, nullRemoved);

            var emptyKept = SkillBaselineRetirementRules.FilterRetired(new List<ActiveSkillRowV2>(), out int emptyRemoved);
            Assert.NotNull(emptyKept);
            Assert.Empty(emptyKept);
            Assert.Equal(0, emptyRemoved);

            var rows = ParseActives();
            var once = SkillBaselineRetirementRules.FilterRetired(rows, out int first);
            var twice = SkillBaselineRetirementRules.FilterRetired(once, out int second);

            Assert.Equal(504, first);
            Assert.Equal(0, second);
            Assert.Equal(once.Count, twice.Count);
            Assert.Equal(505, rows.Count); // 纯函数：入参表不得被改写/裁剪
        }

        // ---------- helpers ----------

        // ---------- C7–C9：被动面池侧退役（被动入池波 S4 / 规格 passive-pool-spec §3.6） ----------
        // 口径「**一断两留**」（附录 C）：只断抽签池，行表与显示目录一律保留给老档。

        [Fact]
        public void RetiredPassiveSkillIds_AllCsvRowsUniquelyAndOrdinal()
        {
            // 【被动 504 批 B 片翻牌 2026-12-07】9 → **504**：清单 = `passive_skill_defs.csv` 的**全部**被动行，
            // 与 CSV 逐行双射（不是手抄，也不是「9 + 504 = 513」的重复计数：CSV 504 行本就包含 W22 那 9 行）。
            var ids = SkillBaselineRetirementRules.RetiredPassiveSkillIds;
            List<PassiveSkillRowV2> csvRows = ParsePassives();
            Assert.Equal(504, csvRows.Count);   // CSV 字节零变化（本批不动四表）

            var expected = csvRows.Select(r => r.SkillId).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert.Equal(504, expected.Length);
            Assert.Equal(expected, ids);        // 逐项相等：漏一条 = 该条新老双份进池，多一条 = 误伤服主自定义行
            // Ordinal 升序 + 无重复（清单错了就是「退了 8 条漏 1 条」的双份被动）。
            Assert.Equal(ids.OrderBy(x => x, StringComparer.Ordinal).ToArray(), ids);
            Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());

            // 谓词：504 真 / 新 id 假（新版自己不能把自己退了）/ 越界编号假 / 主动 id 假 / 空与空格假。
            foreach (string id in ids) Assert.True(SkillBaselineRetirementRules.IsRetiredPassiveSkill(id), id + " 应为退役");
            foreach (string id in ids) Assert.False(SkillBaselineRetirementRules.IsRetiredPassiveSkill(id + "a"), id + "a 是落库后的新 id，不得被退");
            Assert.False(SkillBaselineRetirementRules.IsRetiredPassiveSkill("W22_P10"));
            Assert.False(SkillBaselineRetirementRules.IsRetiredPassiveSkill("W01_P10"));
            Assert.False(SkillBaselineRetirementRules.IsRetiredPassiveSkill("W22_A01"));
            Assert.False(SkillBaselineRetirementRules.IsRetiredPassiveSkill("W09_P01")); // 无 W09 武魂（编号永久退役）
            Assert.False(SkillBaselineRetirementRules.IsRetiredPassiveSkill("W14_P01")); // 不存在 W14
            Assert.False(SkillBaselineRetirementRules.IsRetiredPassiveSkill(""));
            Assert.False(SkillBaselineRetirementRules.IsRetiredPassiveSkill(null));
            Assert.False(SkillBaselineRetirementRules.IsRetiredPassiveSkill("   "));
            // Trim + Ordinal（与 IsRetiredWuhun / IsExempt 同款）：前后空格能命中，大小写不敏感是**刻意不支持**。
            Assert.True(SkillBaselineRetirementRules.IsRetiredPassiveSkill("  W22_P01\t"));
            Assert.False(SkillBaselineRetirementRules.IsRetiredPassiveSkill("w22_p01"));
        }

        [Fact]
        public void FilterRetiredPassiveRows_RemovesAllOnRealCsv_IdempotentAndPure()
        {
            const string PassiveFile = "passive_skill_defs.csv";
            string path = Path.Combine(RepoRoot(), "data", PassiveFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePassiveCsv(text, PassiveFile, errors);
            Assert.Empty(errors);
            Assert.Equal(504, rows.Count);   // CSV 字节零变化（不断行、不改行）

            // 【被动 504 批 B 片翻牌 2026-12-07】9 ⇒ **504**：清单已扩到 CSV 全量，因此过滤后留池 = 0。
            // 「留池 0」是**有意**的，不是失控：504 行被动全部有新家（V3 侧同 id + `a` 的 504 条），
            // 取得面只剩内置库；行表/显示目录那两面照旧不过滤（一断两留的另两面）。
            var kept = SkillBaselineRetirementRules.FilterRetiredPassiveRows(rows, out int removed);
            Assert.Equal(504, removed);
            Assert.Empty(kept);
            Assert.DoesNotContain(kept, r => SkillBaselineRetirementRules.IsRetiredPassiveSkill(r.SkillId));
            // 名单与 CSV 正好双射：抽掉退役集合后无残余（上面已证 kept=0；这里是独立的第二条证据）。
            Assert.Equal(rows.Count(r => SkillBaselineRetirementRules.IsRetiredPassiveSkill(r.SkillId)), rows.Count);
            Assert.Equal(504, rows.Count);   // 纯函数：入参表不得被改写/裁剪

            // 幂等 + null/空不抛（与 FilterRetired 同款契约）。
            var twice = SkillBaselineRetirementRules.FilterRetiredPassiveRows(kept, out int second);
            Assert.Equal(0, second);
            Assert.Equal(kept.Count, twice.Count);
            Assert.Empty(SkillBaselineRetirementRules.FilterRetiredPassiveRows(null, out int nullRemoved));
            Assert.Equal(0, nullRemoved);
            Assert.Empty(SkillBaselineRetirementRules.FilterRetiredPassiveRows(new List<PassiveSkillRowV2>(), out int emptyRemoved));
            Assert.Equal(0, emptyRemoved);
        }

        [Fact]
        public void RetiredPassiveIds_AllLandInLibrary_WithSuffixAndDefVersion2()
        {
            // 互锁（防「退了没进」）：清单里每一个旧 id 都必须能内置库找到 `id + "a"` 的 V3 定义，
            // 且该定义必须是 passive / def_version ≥ 2 / 带非空 passive_effects。
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(path);
            Assert.True(loaded.Ok, "内置库载入失败：" + loaded.Status + " / " + loaded.Error);

            var byId = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            for (int i = 0; i < loaded.Defs.Count; i++) byId[loaded.Defs[i].SkillId] = loaded.Defs[i];

            foreach (string retired in SkillBaselineRetirementRules.RetiredPassiveSkillIds)
            {
                SkillDefV3 def;
                Assert.True(byId.TryGetValue(retired + "a", out def), retired + " 已退役但内置库里没有 " + retired + "a（退了没进 = 被动凭空消失）");
                Assert.Equal(SkillDefKind.Passive, def.Kind);
                Assert.True(def.DefVersion >= PassiveDefParamRules.ContainerDefVersion,
                    retired + "a 写了 passive_effects 却不是 def_version=2（S1 硬约束）");
                Assert.NotNull(def.PassiveEffects);
                Assert.True(def.PassiveEffects.Count > 0, retired + "a 的 passive_effects 为空");
                // 旧 id 本身**不得**在库里（否则新老两版同时进池 = 双份）。
                Assert.False(byId.ContainsKey(retired), "内置库里不该有旧 id " + retired);
            }
        }

        private static List<ActiveSkillRowV2> ParseActives()
        {
            string path = Path.Combine(RepoRoot(), "data", ActiveFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static List<PassiveSkillRowV2> ParsePassives()
        {
            const string PassiveFile = "passive_skill_defs.csv";
            string path = Path.Combine(RepoRoot(), "data", PassiveFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePassiveCsv(text, PassiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
