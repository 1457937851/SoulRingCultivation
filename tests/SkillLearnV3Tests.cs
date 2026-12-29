using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 学习面 v3 兜底（feat/learn-v3 本单）：
    /// <para>
    /// **症状**：玩家 <c>dd_learnbyname</c> 拿不到 v3 内置库版本（带后缀 id，如 <c>W01_A01a</c>），
    /// 只落到 CSV 旧 id（<c>W01_A01</c>）；拿到旧 id 后 <c>SkillDefinitionLookup.Find</c> 在 v3 库里查不到定义
    /// ⇒ 环系数（<see cref="ArchetypeRules.RingYearCoefficient"/>）与精调（<see cref="TuneInvestmentRules"/>）
    /// 双双拿不到定义 ⇒ 玩家侧「还是老技能」。
    /// </para>
    /// <para>
    /// **根因**：<c>LearnSpecific</c> 只查 <c>PoolOf(wuhunId)</c>，而 <c>PoolOf</c> 由 <c>EnsureLoaded</c> 从
    /// <c>active_skill_defs.csv</c> 填充；v3 内置库（<c>SkillBaselineLibrary.LoadAll</c>）不在按名查找面里。
    /// 更硬的一层：48 个武魂的 CSV 主动行已整批运行时退役（<see cref="SkillBaselineRetirementRules.FilterRetired"/>），
    /// 这些武魂连池子都不存在 ⇒ <c>PoolOf</c> 返回 null ⇒ 旧实现在查名字之前就 return null。
    /// </para>
    /// <para>
    /// **本单修法**：CSV 池按名查不到时兜到 v3 内置库按（武魂 + 名字）找第一条；两条查找面共用一个
    /// <c>GrantNamedSkill</c> 收尾（去重/槽位/落盘只有一份）。
    /// </para>
    /// <para>
    /// **测试面说明（为什么一半是源码锁）**：tests 工程只引用 Core（<c>SkillSystem</c> 在宿主 Unity 程序集里，
    /// xUnit 拿不到），所以「宿主怎么接线」只能锁源码文本（<see cref="SourceLockKit.ExtractMethodBodyCode"/>，
    /// 剥注释与字符串字面量，注释里的伪调用骗不过断言）；「判定规则对不对」则用 Core 真实执行
    /// （<see cref="SkillLearnedGate"/> / <see cref="SkillSlotRules"/> / <see cref="SkillBaselineRetirementRules"/> /
    /// <see cref="SkillBaselineFile"/>）。
    /// </para>
    /// </summary>
    public class SkillLearnV3Tests
    {
        private const string ActiveFile = "active_skill_defs.csv";
        private const string BuiltinFile = "skill_baseline_v4.json";
        private const string LearnSpecificSig = "public static LearnedSkill LearnSpecific(";
        private const string GrantHelperSig = "private static LearnedSkill GrantNamedSkill(";

        // ------------------------------------------------------------------------------------------
        // A 用例（玩家实际报的那一条）：W01 剑气斩
        //   CSV：W01_A01（无后缀，旧 id）  |  v3：W01_A01a（带后缀）  |  W01 的 CSV 主动行已整批退役
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void CaseA_W01_JianQiZhan_CsvHoldsUnsuffixedId_V3HoldsSuffixedId()
        {
            var csv = ActiveByName("W01", "剑气斩");
            Assert.NotNull(csv);
            Assert.Equal("W01_A01", csv.SkillId);     // CSV 只有无后缀旧 id
            Assert.Equal(1, csv.Slot);

            var v3 = BuiltinById("W01_A01a");
            Assert.NotNull(v3);
            Assert.Equal("W01", v3.WuhunId);
            Assert.Equal("剑气斩", v3.Name);
            Assert.Equal(SkillDefKind.Active, v3.Kind);
            Assert.Equal(1, v3.Slot);

            // 两个 id 不是一个东西 —— 这就是「学到旧 id ⇒ v3 库查不到定义 ⇒ 环系数/精调失效」的证据
            Assert.NotEqual(csv.SkillId, v3.SkillId);
            Assert.EndsWith("a", v3.SkillId, StringComparison.Ordinal);
            // 旧 id 在 v3 库里**不存在**（只有带后缀的新版）
            Assert.Null(BuiltinById("W01_A01"));
        }

        [Fact]
        public void CaseA_W01_PoolIsNullAfterRetirement_SoOldGateWouldBlockFallback()
        {
            // 退役集合含 W01 ⇒ EnsureLoaded 里 FilterRetired 会把 W01 的主动行整批滤掉 ⇒ Pool 里没有 W01 键
            Assert.True(SkillBaselineRetirementRules.IsRetiredWuhun("W01"));

            var rows = ParseActiveRows();
            int w01Rows = 0;
            foreach (var r in rows) if (r.WuhunId == "W01") w01Rows++;
            Assert.True(w01Rows > 0, "CSV 里本来就该有 W01 行（退役是运行时行为，不动数据）");

            int removed;
            var live = SkillBaselineRetirementRules.FilterRetired(rows, out removed);
            Assert.True(removed > 0);
            foreach (var r in live) Assert.NotEqual("W01", r.WuhunId);

            // 结论：对 W01 而言 PoolOf 返回 null ⇒ 旧实现的 `if (pool == null) return null;` 会让兜底永不达，
            // 本单因此把这条提前返回改成「池空也继续走兜底」（源码锁 LearnSpecific_Source_* 把这条锁死）。
        }

        // ------------------------------------------------------------------------------------------
        // B 用例（池非空、但按名查不到）：W10 —— 池里只剩豁免行 W10_A03（冰锥），
        //   v3 有 W10_A03a（冰锥雨）：同武魂同槽，名字只在内置库有。
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void CaseB_W10_NameOnlyInBuiltin_LivePoolHasJustTheExemptRow()
        {
            int removed;
            var live = SkillBaselineRetirementRules.FilterRetired(ParseActiveRows(), out removed);
            var w10 = new List<ActiveSkillRowV2>();
            foreach (var r in live) if (r.WuhunId == "W10") w10.Add(r);
            Assert.Single(w10);                        // 只留豁免行（S04 真身弹幕借用链）
            Assert.Equal("W10_A03", w10[0].SkillId);
            Assert.Equal("冰锥", w10[0].NameBase);

            // 池里没有「冰锥雨」这个名字 ⇒ 旧实现 def == null ⇒ 返回 null；新实现在 v3 里找得到带后缀的一条
            Assert.Null(FindIn(w10, "冰锥雨"));
            var v3 = BuiltinByName("W10", "冰锥雨");
            Assert.NotNull(v3);
            Assert.Equal("W10_A03a", v3.SkillId);
            Assert.EndsWith("a", v3.SkillId, StringComparison.Ordinal);
            Assert.Null(BuiltinById("W10_A03"));       // 旧 id 在 v3 库里同样查不到
        }

        // ------------------------------------------------------------------------------------------
        // 源码锁：兜底位置（在 CSV 命中分支之后、只调一次）与口径（别名归一 → 两条查找面）
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void LearnSpecific_Source_BuiltinFallbackRunsAfterCsvMissAndOnlyOnce()
        {
            string code = LearnSpecificCode();

            const string load = "SkillBaselineLibrary.LoadAll()";
            Assert.Contains(load, code);                            // ① 兜底必须在（删掉就是回退）
            Assert.Equal(1, CountOf(code, load));                   // ② 整库深拷贝只准调一次（P7 热点）

            int csvBranch = code.IndexOf("if (def != null)", StringComparison.Ordinal);
            Assert.True(csvBranch > 0, "CSV 命中分支不见了（旧路径必须保留）");
            int fallbackAt = code.IndexOf(load, StringComparison.Ordinal);
            Assert.True(fallbackAt > csvBranch,
                "v3 兜底必须排在 CSV 命中分支之后：命中旧路径时禁加载整库（禁提前加载）");

            // ③ 池扫描在兜底之前（先 CSV 后 v3，顺序不可反）
            int scan = code.IndexOf("SkillDef def = null", StringComparison.Ordinal);
            Assert.True(scan > 0 && scan < csvBranch);

            // ④ 别名归一必须早于两条查找面：v3 兜底用的是同一个 wantName（旧名/别名口径不漂）
            int alias = code.IndexOf("Aliases.TryResolveNameAlias", StringComparison.Ordinal);
            Assert.True(alias > 0 && alias < scan, "别名归一必须早于按名查找");

            // ⑤ 禁把「池为空就立刻返回」加回来：48 个退役武魂的池恒为 null，加回来 = 兜底对它们全部不可达
            Assert.DoesNotContain("if (pool == null) return null;", code);
            Assert.Contains("if (pool != null)", code);
        }

        // ------------------------------------------------------------------------------------------
        // 源码锁：单一收尾（去重/槽位/落盘只有 helper 一份，禁第二份）
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void LearnSpecific_Source_SingleGrantTail_NoSecondCopy()
        {
            string code = LearnSpecificCode();

            // LearnSpecific 自身只留「查找身份」，收尾一律在 helper：
            Assert.DoesNotContain("new LearnedSkill", code);
            Assert.DoesNotContain("soul.Save()", code);
            Assert.DoesNotContain("soul.LearnedSkills = SaveLearned", code);
            Assert.DoesNotContain("IsLearnedEntry(BuildLearnedKeys", code);
            Assert.DoesNotContain("SkillSlotRules.NextOrder", code);
            Assert.DoesNotContain("FirstFreeNormalSlot", code);
            // 两条查找面各一次调用（CSV 一条 + v3 一条）
            Assert.Equal(2, CountOf(code, "GrantNamedSkill(soul,"));

            string helper = SourceLockKit.ExtractMethodBodyCode(Source("src", "SkillSystem.cs"), GrantHelperSig);
            Assert.Contains("new LearnedSkill()", helper);
            Assert.Contains("if (learned.Count >= MaxSkills) return null;", helper);        // 满位闸
            Assert.Contains("IsLearnedEntry(BuildLearnedKeys(learned)", helper);            // 已学门单源
            Assert.Contains("SkillGrantEntry.FromFields(skillId, wuhunId, type, school, name, csvSlot, 1, 0, 1f)", helper);
            Assert.Contains("SkillSlotRules.NextOrder(OrdersOf(learned))", helper);         // 序号单源
            Assert.Contains("SkillSlotRules.FirstFreeNormalSlot(s => SlotUsed(learned, s))", helper);
            Assert.Contains("if (slot <= 0) return null;", helper);
            Assert.Contains("soul.LearnedSkills = SaveLearned(learned);", helper);
            Assert.Contains("soul.RefreshPassiveBonus();", helper);
            Assert.Contains("soul.Save();", helper);
            // helper 内部禁再 EnsureLoaded / 禁再解析存档（外层已做，重复即双份读盘）
            Assert.DoesNotContain("EnsureLoaded", helper);
            Assert.DoesNotContain("ParseLearned", helper);
        }

        // ------------------------------------------------------------------------------------------
        // 源码锁：旧路径逐位不变（CSV 命中仍用池条目的无后缀身份）+ v3 分支口径
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void LearnSpecific_Source_CsvBranchForwardsPoolIdentityVerbatim()
        {
            string code = LearnSpecificCode();
            Assert.Contains(
                "GrantNamedSkill(soul, wuhunId, def.SkillId, def.Type, def.School, def.Name, def.CsvSlot, learned)",
                code);
            // 池扫描口径不变：归一后的 wantName 精确比较 + 取第一条
            Assert.Contains("pool[i].Name == wantName", code);
            Assert.DoesNotContain("pool[i].Name == name)", code);
        }

        [Fact]
        public void LearnSpecific_Source_BuiltinBranchFirstMatchByNameAndKindToType()
        {
            string code = LearnSpecificCode();
            // 与 CSV 池同口径：WuhunId + Name 双精确匹配
            Assert.Contains("b.WuhunId != wuhunId || b.Name != wantName", code);
            // 类型串走单源常量（等于 active/passive 字面量，禁在宿主手写第二份）
            Assert.Contains("b.Kind == SkillDefKind.Passive ? SkillIdFormat.TypePassive : SkillIdFormat.TypeActive", code);
            // 命中即 return（取第一条，不是 continue 覆盖成最后一条）
            int match = code.IndexOf("b.WuhunId != wuhunId || b.Name != wantName", StringComparison.Ordinal);
            int ret = code.IndexOf("return GrantNamedSkill(soul, wuhunId, b.SkillId,", StringComparison.Ordinal);
            Assert.True(match > 0 && ret > match, "v3 分支必须命中即返回第一条");
            // 身份字段：v3 的 SkillId（带后缀）/ Name / School / Slot + 传入的 wuhunId
            Assert.Contains("b.School, b.Name, b.Slot, learned);", code);
            // 查完没有命中才返回 null（不是无条件 null）
            Assert.Contains("return null;", code);
        }

        // ------------------------------------------------------------------------------------------
        // Core 判据回响：helper 的两道 null 闸到底判什么（重复学 / 槽位满）
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void DuplicateLearn_SameV3Id_HitsLearnedByIdAndIsRejected()
        {
            var entry = SkillGrantEntry.FromFields("W01_A01a", "W01", "active", "强攻", "剑气斩", 1, 1, 0, 1f);

            // 第一次：空表 ⇒ New（可授予）
            Assert.Equal(LearnedGateOutcome.New, SkillLearnedGate.Classify(entry, new List<LearnedSkillKey>()));

            // 第二次：已学同一条（同 id）⇒ LearnedById ⇒ helper 返回 null
            var keys = new List<LearnedSkillKey> { new LearnedSkillKey { SkillId = "W01_A01a", Name = "剑气斩" } };
            Assert.Equal(LearnedGateOutcome.LearnedById, SkillLearnedGate.Classify(entry, keys));
        }

        [Fact]
        public void SlotFull_AllSlotsUsed_FirstFreeNormalSlotReturnsZero()
        {
            // 满位时 helper 走 `if (slot <= 0) return null;`（与满位闸 learned.Count >= MaxSkills 同一结局）
            Assert.Equal(0, SkillSlotRules.FirstFreeNormalSlot(_ => true));
            Assert.Equal(1, SkillSlotRules.FirstFreeNormalSlot(_ => false));
            // 真身位永远不参与普通技分配：只剩第 7 位空 ⇒ 也没位置
            Assert.Equal(0, SkillSlotRules.FirstFreeNormalSlot(s => s != SkillSlotRules.TrueBodySlot));
        }

        [Fact]
        public void Residual_LegacyHolderOfOldCsvId_StillBlockedByNameGate()
        {
            // **本用例记录现状，不是本单目标**：老档里已持有 CSV 旧 id（W01_A01/剑气斩）的玩家，
            // 按同名再学 v3 的 W01_A01a 会被已学门的「名字兜底」判成 LearnedByNameDifferentId ⇒ helper 返回 null。
            // 即本单修的是「按名学得到带后缀新版」，**不含**「老档自动换成新版」；要自愈需另行决策 id 迁移/切名。
            // 修那个残留时应同步改本用例（它是残留的显式登记，不是期望行为）。
            var entry = SkillGrantEntry.FromFields("W01_A01a", "W01", "active", "强攻", "剑气斩", 1, 1, 0, 1f);
            var keys = new List<LearnedSkillKey> { new LearnedSkillKey { SkillId = "W01_A01", Name = "剑气斩" } };
            Assert.Equal(LearnedGateOutcome.LearnedByNameDifferentId, SkillLearnedGate.Classify(entry, keys));
        }

        // ------------------------------------------------------------------------------------------
        // 读取面（无副作用、逐条断言，不吞异常）
        // ------------------------------------------------------------------------------------------

        private static string LearnSpecificCode()
        {
            return SourceLockKit.ExtractMethodBodyCode(Source("src", "SkillSystem.cs"), LearnSpecificSig);
        }

        private static string Source(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static byte[] ReadDataFile(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return File.ReadAllBytes(path);
        }

        private static string Decode(byte[] bytes)
        {
            return new UTF8Encoding(false).GetString(bytes);
        }

        private static List<ActiveSkillRowV2> ParseActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(Decode(ReadDataFile(ActiveFile)), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static ActiveSkillRowV2 ActiveByName(string wuhunId, string name)
        {
            foreach (var r in ParseActiveRows())
                if (string.Equals(r.WuhunId, wuhunId, StringComparison.Ordinal)
                    && string.Equals(r.NameBase, name, StringComparison.Ordinal)) return r;
            return null;
        }

        private static ActiveSkillRowV2 FindIn(List<ActiveSkillRowV2> rows, string name)
        {
            foreach (var r in rows) if (string.Equals(r.NameBase, name, StringComparison.Ordinal)) return r;
            return null;
        }

        /// <summary>内置库整库（真读随包 JSON，走 Core 的 <see cref="SkillBaselineFile.Load"/> 同一编解码面）。</summary>
        private static IReadOnlyList<SkillDefV3> BuiltinDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", BuiltinFile);
            var result = SkillBaselineFile.Load(path);
            Assert.Equal(SkillBaselineLoadStatus.Loaded, result.Status);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static SkillDefV3 BuiltinById(string skillId)
        {
            foreach (var d in BuiltinDefs())
                if (d != null && string.Equals(d.SkillId, skillId, StringComparison.Ordinal)) return d;
            return null;
        }

        private static SkillDefV3 BuiltinByName(string wuhunId, string name)
        {
            foreach (var d in BuiltinDefs())
                if (d != null && string.Equals(d.WuhunId, wuhunId, StringComparison.Ordinal)
                    && string.Equals(d.Name, name, StringComparison.Ordinal)) return d;
            return null;
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                at = hit + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
