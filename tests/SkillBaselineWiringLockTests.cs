using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 全面工坊化 · 波 0 · S1b：内置库机制源码锁（规格 §9.1 G 组 / §9.2 L1·L5·L6）。
    //
    // 为什么用源码锁而不是功能用例：`tests/DouluoDalu.Tests.csproj` 只 `ProjectReference` Core
    // （宿主程序集引 Unity，测试项目加载不了）；S1b 交付的 `SkillBaselineLibrary` 是宿主类型 ⇒
    // 「加载口唯一」「零写盘」「lint 口径唯一」这三类不变式只能读源码断言（本仓库既有先例：
    // AdminPanelWiringLockTests / ArmorBreakRulesTests 等）。
    //
    // 本片（S1b）落三条：
    //   G1 `Lock_ManifestSingleSource`   = L1（文件名全 src 恰 1 处）+ L2（退役集合定义点唯一；S3 已收紧为「定义各 == 1」）；
    //   G3 `Lock_NoWriteToBaseline`      = L5（只读资产无写 API、不引用 SkillForgeLibraryFile、Store 写侧无 Baseline）；
    //   G6 `Lock_LintDialectCount`       = L6（内置 lint 口径 `false` 全 src 恰 2 处 + 白名单）。
    // 未在本片落的其余 G 组（G2/G4/G5/G7/G8）分别依赖 S2/S3/S5a 的装配面，按切片顺序归后续片。
    //
    // 波 0 · S2 追加两条（本文件下半部）：
    //   G2 `Lock_MergeSinglePoint_AndOrder`     = L3（Merge 全 src 恰 1 处且在该函数体内）+ L4（快照过滤行号 < 合并行号）；
    //   G7 `Lock_LookupWiring_EntryAndForbiddenFaces` = L7 的**入口半边**（回查入口单源 + 用户库优先 + 禁含面不引用）。
    //      含内置半边（五个消费点都改走 SkillDefinitionLookup）由 S4 的 `Lock_LookupWiringIncludeBuiltin` 承担。
    //
    // 波 0 · S3 追加两条（本文件末尾）：
    //   G4 `Lock_RetirementBeforePlanRegistration` = 退役过滤行 < `RegisterDefinitions(activeRows)`（M5 靶面）
    //      + 断代审计源码锁（规格 §8.3，折入本用例以避免 +9 破坏本片 +8 计数口径）；
    //   G5 `Lock_PassiveUnaffected_AndSecondEntry`  = 主动面不被被动谓词污染（M9 靶面）+ 第二入口同滤（F48）+ L2 消费点白名单。
    //      【被动入池波 S4 2026-12-07 注释同步】主动面的这四个断言一律不动；被动面今天有且只有一条退役谓词
    //      `SkillBaselineRetirementRules.IsRetiredPassiveSkill`（**池侧**，仅 `SkillSystem.EnsureLoaded` 一处消费），
    //      它刻意不进本锁的四个计数字串（`IsRetiredWuhun(` / `FilterRetired(`），因此两套口径互不干扰。
    //      口径差异的理由：主动技老档能按 id 放出 CSV 版 ⇒ 四面同断；被动没有施放面 ⇒ **一断两留**
    //      （池断；行表与显示留给老档）。详见 SkillBaselineRetirementRules 被动段的注释与规格附录 C。
    //
    // 波 0 · S4 追加两条（本文件末尾）：
    //   G7 `Lock_LookupWiringIncludeBuiltin`        = L7 的**含内置半边**（额度闸/远端演出/队友标签/GM 三处/归一化变体/
    //      slot_rebind 六处；规格 §4.3 逐消费点表）——它们今日已接线，可以硬断言了；
    //   G8 `Lock_LookupForbidden_AndPanelBuiltinReadonly` = L7 的**禁含面**（注册表同步 6 处 LoadAll / 模板 tab / Store
    //      写侧既不引用回查类型也不直读内置库）+ 面板 Builtin 段只读且**不跑 Evaluate**（分叉 D6 / m8）。
    //
    // 波 0 · S5a 追加（续写现有 G8 用例，**不新增用例名**以免破本片 +3 计数）：
    //   G8 的 **L8 半截**（规格 §9.2 L8 / §7.3 B2）：`CoopSyncManager` 指纹清单含 `BuiltinLibraryFiles` 且调新口径
    //      `ComputeCoreDataFingerprint`（不得回落 CSV-only）；`HandshakeValidator` 的扩展名白名单同时含 `.csv` 与 `.json`
    //      且旧函数保留。
    // ============================================================================================
    public sealed class SkillBaselineWiringLockTests
    {
        // 内置库文件名（此处是**测试侧**常量，非生产代码路径字面量；生产侧唯一字面量锁在 CoreTableCatalog.cs）。
        private const string BuiltinFileToken = "skill_baseline_v4.json";

        // ---------- G1：清单单源（L1 + L2 前置守卫） ----------

        [Fact]
        public void Lock_ManifestSingleSource()
        {
            // L1：内置库文件名全 src/ **恰 1 处**（注释里也算——第二份字面量就是第二套判据的种子），
            // 且必须落在 CoreTableCatalog.BuiltinLibraryFiles 数组体内（即清单唯一真源本身）。
            var hits = new List<string>();
            foreach (string path in SourceFiles())
            {
                string text = File.ReadAllText(path);
                if (text.IndexOf(BuiltinFileToken, StringComparison.Ordinal) >= 0) hits.Add(RelPath(path));
            }
            Assert.Equal(new[] { "src/Core/CoreTableCatalog.cs" }, hits.ToArray());

            string catalog = ReadSource("src", "Core", "CoreTableCatalog.cs");
            string body = SourceLockKit.ExtractBracedBlockAfter(catalog, "BuiltinLibraryFiles =", "内置库清单");
            Assert.Contains("\"" + BuiltinFileToken + "\"", body);

            // 宿主只能原样转发（自带第二份清单/文件名 = L1 破口）。
            string dataPaths = ReadSource("src", "DataPaths.cs");
            Assert.Contains("BuiltinLibraryFiles = CoreTableCatalog.BuiltinLibraryFiles", dataPaths);
            Assert.DoesNotContain(BuiltinFileToken, dataPaths);

            // L2（退役集合单源）：本波退役集合 = 19 个器武魂（W01–W21 去 W09/W14）的**运行时排除**名单，
            // 唯一定义点必须是 src/Core/SkillBaselineRetirementRules.cs（S3 新建）。
            //
            // 同名跳域已在 S3 **改名切割**（顺序不可反）：src/Core/FourCsvValidator.cs 的「编号永久退役」名单
            // 现名 `PermanentlyRemovedWuhunIds`（W09 覆盖校验跳域），不再与本波运行时退役集合同名。
            // L2 的「定义各 == 1」按**定义行**（`名字 =`）计数，不按裸名字符串计数——
            // 定义文件自身的方法体当然会引用自己的数组（IsRetiredWuhun 循环），那不是第二份定义。
            const string retirementRel = "src/Core/SkillBaselineRetirementRules.cs";
            var allowedDefinitionFiles = new HashSet<string>(StringComparer.Ordinal) { retirementRel };
            foreach (string path in SourceFiles())
            {
                string text = File.ReadAllText(path);
                bool definesRetired = Regex.IsMatch(text, @"\bRetiredWuhunIds\s*=");
                bool definesExempt = Regex.IsMatch(text, @"\bExemptSkillIds\s*=");
                if (!definesRetired && !definesExempt) continue;
                string relPath = RelPath(path);
                Assert.True(allowedDefinitionFiles.Contains(relPath),
                    "退役集合出现第二份定义（禁三面各写一遍 / 禁新建并行清单）: " + relPath);
            }

            // S3 已交付 ⇒ 两个名字在唯一落点各恰 1 条定义；旧名不得回流到 FourCsvValidator（改名先行不可反）；
            // 消费点（四表覆盖校验）必须同步改名后的新名（改名不连带消费点 = 编译错，本锁提前断言）。
            Assert.True(File.Exists(Path.Combine(RepoRoot(), retirementRel)), "S3 退役规则文件缺失：" + retirementRel);
            string retirementText = ReadSource("src", "Core", "SkillBaselineRetirementRules.cs");
            Assert.Single(Regex.Matches(retirementText, @"\bRetiredWuhunIds\s*="));
            Assert.Single(Regex.Matches(retirementText, @"\bExemptSkillIds\s*="));

            string fourCsv = ReadSource("src", "Core", "FourCsvValidator.cs");
            Assert.Contains("PermanentlyRemovedWuhunIds", fourCsv);
            Assert.DoesNotContain("RetiredWuhunIds", fourCsv);
        }

        // ---------- G3：只读资产零写盘（L5） ----------

        [Fact]
        public void Lock_NoWriteToBaseline()
        {
            string[] targets =
            {
                "src/Core/SkillBaselineFile.cs",  // S1a 的 Core 编解码
                "src/SkillBaselineLibrary.cs"     // S1b 的宿主加载面
            };
            string[] forbidden =
            {
                "AtomicWrite",     // Core/SkillForgeLibraryFile 的原子写
                "WriteAllText",    // 直接落盘
                "WriteAllBytes",   // 直接落盘
                "File.Copy",       // 抄用户库 TryLoad 的 .bak 自愈 = 把只读资产写成两份
                "File.Delete"
            };

            foreach (string rel in targets)
            {
                // 注释不剥会误伤（头注释会说明「不写盘」），但生产标识符只可能出现在代码里 ⇒ 先剥注释再扫。
                string code = SourceLockKit.StripComments(ReadSource(rel.Split('/')));
                foreach (string token in forbidden)
                {
                    Assert.DoesNotContain(token, code);
                }
                // L5 的 M3 变异防线：内置库加载不得复用用户库文件读写器（它解析失败会写 .bak）。
                Assert.DoesNotContain("SkillForgeLibraryFile", code);
            }

            // Store 写侧不得出现 Baseline：内置库**不进任何写链**（Save/Delete/Write 路径恒指用户库 config 文件）。
            string store = ReadSource("src", "SkillForgeLibraryStore.cs");
            foreach (string signature in new[]
                     {
                         "public static bool Save(SkillDefV3 def)",
                         "public static bool Delete(string skillId)",
                         "private static bool Write()"
                     })
            {
                string body = SourceLockKit.ExtractMethodBody(store.Replace("\r\n", "\n"), signature);
                Assert.DoesNotContain("Baseline", body);
            }
        }

        // ---------- G6：内置 lint 口径唯一（L6） ----------

        [Fact]
        public void Lock_LintDialectCount()
        {
            // 全 src 恰 2 处 `requireCustomSkillIdShape: false`：
            //   ① src/Core/ForgePermission.cs —— 创造入口预检（既有，M2 审察实读确认）
            //   ② src/SkillBaselineLibrary.cs —— 内置库入池面（内置 id 禁基线形态 ⇒ 该 pass 今日功能等价 inert）
            // 白名单外多出任何一处 = 顺手放宽了用户库门禁（Build 侧必须保持缺省 true）。
            const string token = "requireCustomSkillIdShape: false";
            var hits = new List<string>();
            foreach (string path in SourceFiles())
            {
                // 只剥块/行注释：文档注释里提到该参数名不算「放宽门禁的一行代码」。
                string code = SourceLockKit.StripComments(File.ReadAllText(path));
                if (code.IndexOf(token, StringComparison.Ordinal) >= 0) hits.Add(RelPath(path));
            }
            hits.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "src/Core/ForgePermission.cs", "src/SkillBaselineLibrary.cs" }, hits.ToArray());
        }

        // ---------- G2：合并单点 + 顺序铁律（L3 / L4） ----------

        [Fact]
        public void Lock_MergeSinglePoint_AndOrder()
        {
            // L3：`SkillBaselineMerge.Merge(` 全 src **恰 1 处**——第二个入池点会让「内置 + 用户」在某些路径上只装一半
            // （工坊保存后热重载、客户端同步回写后重载都走同一个入口，但任何新加的入口都会漏掉合并）。
            var hitFiles = new List<string>();
            int total = 0;
            foreach (string path in SourceFiles())
            {
                string code = SourceLockKit.StripComments(File.ReadAllText(path));
                int n = CountOf(code, "SkillBaselineMerge.Merge(");
                if (n == 0) continue;
                hitFiles.Add(RelPath(path));
                total += n;
            }
            Assert.Equal(new[] { "src/SkillSystem.cs" }, hitFiles.ToArray());
            Assert.Equal(1, total);

            string host = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, "private static SkillCustomRegistryResult LoadCustomDefinitions(");
            Assert.Equal(1, CountOf(body, "SkillBaselineMerge.Merge("));

            // L4：同函数体内 `FilterDefsBySnapshot` 行号 **<** `Merge` 行号。
            // 顺序写反的后果：服务器注册表快照只含用户投稿 id、恒不含内置 id ⇒ 联机时内置定义被整批滤掉
            // （单机正常、一联机技能全没）。行为面证据 = SkillBaselineMergeTests.Merge_SnapshotFiltersUserOnly_BuiltinNeverFiltered。
            int filterAt = body.IndexOf("FilterDefsBySnapshot(", StringComparison.Ordinal);
            int mergeAt = body.IndexOf("SkillBaselineMerge.Merge(", StringComparison.Ordinal);
            Assert.True(filterAt >= 0, "LoadCustomDefinitions 体内找不到快照过滤调用（快照门不得被顺手删掉）");
            Assert.True(mergeAt > filterAt,
                "合并必须发生在快照过滤之后：FilterDefsBySnapshot @" + filterAt + " 应早于 Merge @" + mergeAt);

            // 快照过滤的靶面必须是**用户库变量**（若写成 `FilterDefsBySnapshot(defs, …)` 而 defs 是合并结果 = 同一类错）
            Assert.Contains("userDefs = SkillRegistryPlayRules.FilterDefsBySnapshot(userDefs, SkillRegistrySyncRuntime.PlayableSnapshot);", body);

            // 2026-12-07 片 1′ §8 P0-1 修正 2 第二半：用户库合并前 lint 准入的**行号夹心**锁。
            // 顺序写反的后果：合并层「同名用户胜 + 原位替换」⇒ 一条冒牌 `W01_A01a` 在合并那一刻就已经顶掉内置
            // 真技能，之后无论怎么拒都已落盘（内置定义被换掉）。行为面证据（含阴性对照：不过本层则 overridden=1）
            // = SkillUserLibraryAdmissionTests.ImpostorDroppedBeforeMerge_DoesNotOverrideBuiltin_AndNeverEntersPool。
            int admitAt = body.IndexOf("SkillUserLibraryAdmission.RejectLintRed(", StringComparison.Ordinal);
            Assert.True(admitAt >= 0, "LoadCustomDefinitions 体内找不到用户库合并前准入调用（冒牌 id 预检不得被顺手删掉）");
            Assert.True(admitAt > filterAt, "合并前预检必须在快照过滤之后：FilterDefsBySnapshot @" + filterAt + " 应早于准入 @" + admitAt);
            Assert.True(mergeAt > admitAt, "合并前预检必须在 Merge 之前：准入 @" + admitAt + " 应早于 Merge @" + mergeAt);
            // 靶面必须是**用户库变量**：若写成吃 `defs`（合并结果）就会把内置 1082 条一起喂进变体形态红 ⇒ 池清零。
            Assert.Contains("userDefs = SkillUserLibraryAdmission.RejectLintRed(userDefs, admissionRejections);", body);

            // 参数顺序：内置在前、用户在后。两侧形参同为 `IReadOnlyList<SkillDefV3>`，**交换后仍能编译**且
            // B 组用例（直接调 Merge）全绿——只有源码锁能拦住这种「内置静默胜」的接线错误（规格分叉 D2）。
            // lbag-I 随动：内置列表先落到局部 `builtinDefs`（同一份深拷贝既喂合并层、又算「内置来源集合」，
            // 禁为集合二次 LoadAll）。两条断言合起来仍钉死「内置在前、用户在后」的参数顺序；
            // 「只取一次 LoadAll」与来源集合的同批填充由 tests/BuiltinRegistryExemptionTests 另行锁定。
            Assert.Contains("var builtinDefs = SkillBaselineLibrary.LoadAll();", body);
            Assert.Contains("SkillBaselineMerge.Merge(builtinDefs, userDefs, out overriddenBuiltin)", body);

            // 合并结果必须就是 Build 的输入（另建一份列表 = 合并白做、内置不入池）
            Assert.Contains("var defs = SkillBaselineMerge.Merge(", body);
            Assert.Contains("SkillCustomGrantRegistry.Build(defs)", body);
        }

        // ---------- G7：回查入口单源 + 用户库优先 + 禁含面（L7 的 S2 半边） ----------

        [Fact]
        public void Lock_LookupWiring_EntryAndForbiddenFaces()
        {
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillDefinitionLookupRules.cs"));
            string lookup = SourceLockKit.StripComments(ReadSource("src", "SkillDefinitionLookup.cs"));

            // ① 用户胜单源：Prefer 两个重载各恰 1 处定义；优先级判据只能有一份（先判 user 再回落 builtin）。
            Assert.Equal(1, CountOf(rules, "public static SkillDefV3 Prefer(SkillDefV3 user, SkillDefV3 builtin)"));
            Assert.Equal(1, CountOf(rules, "public static SkillDefV3 Prefer(SkillDefV3 user, SkillDefV3 builtin, out bool fromBuiltin)"));
            string preferBody = SourceLockKit.ExtractMethodBody(
                rules.Replace("\r\n", "\n"), "public static SkillDefV3 Prefer(SkillDefV3 user, SkillDefV3 builtin, out bool fromBuiltin)");
            int userReturnAt = preferBody.IndexOf("return user;", StringComparison.Ordinal);
            int builtinReturnAt = preferBody.IndexOf("return builtin;", StringComparison.Ordinal);
            Assert.True(userReturnAt >= 0 && builtinReturnAt > userReturnAt,
                "用户胜单源写反了（builtin 先返回 = 内置静默压过用户作品，规格分叉 D2）");

            // ② 宿主入口全部转调 Prefer（禁各自写 `user ?? builtin`：两处判据必然分叉）。
            //    3 个按 id 回查入口（Find / FindByNormalizedSkillId / FindWithSource）+ 1 个枚举面
            //    （S4 的 ListWithSource：来源逐条仍由 Prefer 判，顺序交给合并层）。
            Assert.Equal(4, CountOf(lookup, "SkillDefinitionLookupRules.Prefer("));

            // ③ 精确入口：用户库在前、内置在后（交换两边 = 内置胜，且交换后仍能编译）。
            string findBody = SourceLockKit.ExtractMethodBody(lookup.Replace("\r\n", "\n"), "public static SkillDefV3 Find(string skillId)");
            int userFindAt = findBody.IndexOf("SkillForgeLibraryStore.Find(", StringComparison.Ordinal);
            int builtinFindAt = findBody.IndexOf("FindBuiltin(", StringComparison.Ordinal);
            Assert.True(userFindAt >= 0 && builtinFindAt > userFindAt, "回查入口必须用户库优先（Find 参数顺序反了 = 内置胜）");
            Assert.Contains("SkillDefinitionLookupRules.Prefer(", findBody);

            // ④ 归一化入口：用户侧沿用既有实现（不重写），内置侧走 Core 助手（委派 ProbeFormatRules）。
            string normBody = SourceLockKit.ExtractMethodBody(
                lookup.Replace("\r\n", "\n"), "public static SkillDefV3 FindByNormalizedSkillId(string skillId)");
            Assert.Contains("SkillForgeLibraryStore.FindByNormalizedSkillId(skillId)", normBody);
            Assert.Contains("SkillDefinitionLookupRules.FindByNormalized(SkillBaselineLibrary.LoadAll(), skillId)", normBody);

            // ⑤ 归一化匹配**单源**：全 src 调 `ProbeFormatRules.IndexOfSkillIdNormalized(` 的文件只能是
            //    「规则层」与「用户库既有实现」两处（后者是波 B 已封板的先例，本片不重写）。
            var normalizationSites = new List<string>();
            foreach (string path in SourceFiles())
            {
                string code = SourceLockKit.StripComments(File.ReadAllText(path));
                if (CountOf(code, "ProbeFormatRules.IndexOfSkillIdNormalized(") == 0) continue;
                normalizationSites.Add(RelPath(path));
            }
            Assert.Equal(new[] { "src/Core/SkillDefinitionLookupRules.cs", "src/SkillForgeLibraryStore.cs" }, normalizationSites.ToArray());

            // ⑥ 禁含面不得引用回查类型（规格 §4.3 逐消费点裁决 / §5.1 / §7.1）：
            //    模板 tab（内置不进编辑器目录）、注册表同步面（内置不进注册表）、用户库写侧（只写用户库）。
            foreach (string rel in new[] { "src/AdminPanel.cs", "src/SkillRegistrySyncRuntime.cs", "src/SkillForgeLibraryStore.cs" })
            {
                string code = SourceLockKit.StripComments(ReadSource(rel.Split('/')));
                Assert.DoesNotContain("SkillDefinitionLookup", code);
            }

            // ⑦ 含内置面（S4 已接线）不得**绕过回查直连**内置库：这四文件恒为零引用
            //    （直连 SkillBaselineLibrary 会绕开「用户胜」优先级，等于第二套回查）。
            //    注：`SkillSystem.cs:2744`（施放额度闸）同属含内置面，但它与合并层同文件（:1438 必须直连
            //    SkillBaselineLibrary.LoadAll()），本锁无法区分，故不在列——那一点的接线断言在
            //    `Lock_LookupWiringIncludeBuiltin` 里按方法体锁。
            foreach (string rel in new[]
                     {
                         "src/CoopSyncManager.cs",
                         "src/TeammateStateLabelView.cs",
                         "src/ConsoleCommands.cs",
                         "src/SkillSlotRebindRuntime.cs"
                     })
            {
                string code = SourceLockKit.StripComments(ReadSource(rel.Split('/')));
                Assert.DoesNotContain("SkillBaselineLibrary", code);
            }
        }

        // ---------- G4：退役门落点（规格 §4.4 ② / L2；M5 变异的靶面） ----------

        [Fact]
        public void Lock_RetirementBeforePlanRegistration()
        {
            // 行号口径：先剥注释——本文件的头注释与落点注释都会提到 FilterRetired，
            // 不剥注释则「删掉代码行只留注释」会让本锁假绿（M5 变异正是删那一行）。
            string host = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));

            // ① 过滤必须在 EnsureLoaded 体内，且在计划注册**之前**（不是之后、不是另起一个函数）。
            string ensureBody = SourceLockKit.ExtractMethodBody(host, "public static void EnsureLoaded()");
            int filterAt = ensureBody.IndexOf("SkillBaselineRetirementRules.FilterRetired(", StringComparison.Ordinal);
            int registerAt = ensureBody.IndexOf("SkillPrimitiveRunner.RegisterDefinitions(activeRows)", StringComparison.Ordinal);
            Assert.True(filterAt >= 0, "EnsureLoaded 体内找不到退役过滤（计划面漏滤 ⇒ 老档仍能按 id 放出 CSV 版）");
            Assert.True(registerAt > filterAt,
                "退役过滤必须发生在计划注册之前：FilterRetired @" + filterAt
                + " 应早于 RegisterDefinitions(activeRows) @" + registerAt);
            Assert.Contains("activeRows = SkillBaselineRetirementRules.FilterRetired(activeRows, out _);", host);

            // ② 必须赋值回 activeRows（另建变量 = 计划面断了、Catalog/Pool 没断）：显示目录入口与注册同一批行。
            Assert.Contains("Catalog = SkillCatalog.CreateFromV2Rows(activeRows, passiveRows, presentationRows", host);

            // ③ 断代审计源码锁（规格 §8.3 / m3）——审计在宿主、Core 测不到，且本片用例预算固定
            //    （C 6 + G4/G5 2 = +8），故折进 G4 而非第 9 条用例。判据必须是**武魂**
            //    （skill.WuhunId）且「本次会话基线计划缺该 id」，否则误报豁免行/自定义定义。
            string auditBody = SourceLockKit.ExtractMethodBody(host, "private static void AuditRetiredWuhunRef(LearnedSkill skill)");
            Assert.Contains("IsRetiredWuhun(skill.WuhunId)", auditBody);
            Assert.Contains("TryGetPlan(skill.SkillId", auditBody);
            Assert.Contains("IsPassiveType(skill.Type)", auditBody);
            Assert.Contains("LooksCustom(skill.SkillId, skill.DefHash, s_customSkillIds)", auditBody);
            Assert.Contains("s_auditedRetiredWuhunRefs.Add(", auditBody);
            string normalizeBody = SourceLockKit.ExtractMethodBody(host, "public static void NormalizeLearned(SoulState soul)");
            Assert.Contains("AuditRetiredWuhunRef(list[i])", normalizeBody);
        }

        // ---------- G5：主动面不被被动谓词污染 + 第二入口同滤（L2 白名单 / F48 / M9 变异靶） ----------
        // 被动入池波 S4：被动面今天有唯一退役谓词 IsRetiredPassiveSkill（池侧）；它不是 FilterRetired(/IsRetiredWuhun(，
        // 因此下面四个计数断言保持原样即可同时守住两条口径（详见文件头注释与 SkillBaselineRetirementRules 被动段）。

        [Fact]
        public void Lock_PassiveUnaffected_AndSecondEntry()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));

            // ① 主动面不受被动谓词影响：全文件 `IsRetiredWuhun(` 只允许 1 处（审计方法体内）；
            //    `FilterRetired(` 只允许 1 处（EnsureLoaded 的注册前一行）。
            //    在主动段插入任一谓词（M9）⇒ 计数变 2 ⇒ 本锁红。
            //    （被动池侧谓词 `IsRetiredPassiveSkill(` 是另一个字串，不计入这里——它的锁在
            //      tests/PassiveW22LandingTests.PoolSideFilter_LockedInHost。）
            Assert.Equal(1, CountOf(host, "IsRetiredWuhun("));
            string auditBody = SourceLockKit.ExtractMethodBody(host, "private static void AuditRetiredWuhunRef(LearnedSkill skill)");
            Assert.Equal(1, CountOf(auditBody, "IsRetiredWuhun("));
            Assert.Equal(1, CountOf(host, "FilterRetired("));
            string ensureBody = SourceLockKit.ExtractMethodBody(host, "public static void EnsureLoaded()");
            Assert.Equal(1, CountOf(ensureBody, "FilterRetired("));
            Assert.Contains("PassiveRuntime.RegisterDefinitions(passiveRows);", host);
            Assert.DoesNotContain("FilterRetired(passiveRows", host);
            Assert.DoesNotContain("IsRetiredWuhun(passiveRow", host);

            // ② 第二注册入口（F48 / m6）同滤：TryLoadDefinitionsFromCsv 体内过滤行必须在 RegisterDefinitions(rows) 之前。
            string runner = SourceLockKit.StripComments(ReadSource("src", "SkillPrimitiveRunner.cs"));
            string loadBody = SourceLockKit.ExtractMethodBody(runner,
                "public static bool TryLoadDefinitionsFromCsv(string csvText, string fileName, out IList<string> errors)");
            int filterAt = loadBody.IndexOf("SkillBaselineRetirementRules.FilterRetired(", StringComparison.Ordinal);
            int registerAt = loadBody.IndexOf("RegisterDefinitions(rows)", StringComparison.Ordinal);
            Assert.True(filterAt >= 0, "第二注册入口漏滤退役行（解析失败早退路径会复活退役行）");
            Assert.True(registerAt > filterAt, "第二入口的过滤必须早于 RegisterDefinitions(rows)");

            // ③ L2 消费点白名单：`FilterRetired(`/`IsRetiredWuhun(` 只允许出现在两个宿主落点；
            //    定义文件自身的互调不算消费点（它是判据单源本身）。
            var consumers = new List<string>();
            foreach (string path in SourceFiles())
            {
                string code = SourceLockKit.StripComments(File.ReadAllText(path));
                if (CountOf(code, "FilterRetired(") == 0 && CountOf(code, "IsRetiredWuhun(") == 0) continue;
                string rel = RelPath(path);
                if (string.Equals(rel, "src/Core/SkillBaselineRetirementRules.cs", StringComparison.Ordinal)) continue;
                consumers.Add(rel);
            }
            Assert.Equal(new[] { "src/SkillPrimitiveRunner.cs", "src/SkillSystem.cs" }, consumers.ToArray());
        }

        // ---------- G7（S4 半边）：含内置的消费点全部走统一定义回查（L7 含内置面） ----------

        [Fact]
        public void Lock_LookupWiringIncludeBuiltin()
        {
            // 规格 §4.3 逐消费点裁决：含内置的面一共六个落点（额度闸 / 远端演出 / 队友标签 / GM 三处含归一化变体 /
            // slot_rebind）。它们今日已接线 ⇒ 可以硬断言「走了回查」+「不再直查用户库」。
            // 为何必须锁源码：宿主类型在测试项目里加载不了（只 ProjectReference Core）⇒ 行为用例无法覆盖；
            // 而漏接的后果都是**静默的**（额度闸 fail-open 绕预算 / 远端演出恒 Fallback / 标签恒「未知魂技」）。

            // ① 施放额度闸（F46-1：内置技 fail-open 绕过预算硬闸）
            string system = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string castBody = SourceLockKit.ExtractMethodBody(
                system, "public static bool CastSkill(SoulState soul, Player player, LearnedSkill skill)");
            Assert.Contains("SkillDefinitionLookup.Find(skill.SkillId)", castBody);
            Assert.DoesNotContain("SkillForgeLibraryStore.Find(", system);                 // 全文件零直查
            Assert.Equal(1, CountOf(system, "SkillForgeLibraryStore.LoadAll()"));           // 池入口特例保留（走 Merge，§4.1）

            // ② 远端施放演出（F46-2：朋友看不到内置技特效 + 刷审计）
            string coop = SourceLockKit.StripComments(ReadSource("src", "CoopSyncManager.cs"));
            string visualBody = SourceLockKit.ExtractMethodBody(
                coop, "private static void RPC_SkillCastVisualEx(long sender, ZPackage pkg)");
            Assert.Contains("SkillDefinitionLookup.Find(skillId)", visualBody);
            Assert.DoesNotContain("SkillForgeLibraryStore.Find(", coop);
            Assert.DoesNotContain("SkillBaselineLibrary", coop);                             // 不自己拼两层（优先级单源）

            // ③ 队友标签（否则内置技恒显「未知魂技」）
            string label = SourceLockKit.StripComments(ReadSource("src", "TeammateStateLabelView.cs"));
            string labelBody = SourceLockKit.ExtractMethodBody(label, "private static string ResolveSkillName(string skillId)");
            Assert.Contains("SkillDefinitionLookup.Find(skillId)", labelBody);
            Assert.DoesNotContain("SkillForgeLibraryStore.Find(", label);
            Assert.DoesNotContain("SkillBaselineLibrary", label);

            // ④ GM 探针三处（含归一化变体；W4 验收工具面）：dd_skills 的 empower 回显 / dd_skilldef 单条+列表 / dd_controldr
            string console = SourceLockKit.StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string empower = SourceLockKit.ExtractMethodBody(
                console, "private static string EmpowerProbeText(int ownerId, ResolvedSkill resolved, float now)");
            Assert.Contains("SkillDefinitionLookup.Find(resolved.SkillId)", empower);
            string defBody = SourceLockKit.ExtractMethodBody(console, "private static void DdSkillDef(Terminal.ConsoleEventArgs args)");
            Assert.Contains("SkillDefinitionLookup.ListWithSource()", defBody);               // 无参列表（入池顺序 + 来源）
            Assert.Contains("SkillDefinitionLookup.FindWithSource(id, out fromBuiltin)", defBody);
            string drBody = SourceLockKit.ExtractMethodBody(console, "private static void DdControlDr(Terminal.ConsoleEventArgs args)");
            Assert.Contains("SkillDefinitionLookup.FindByNormalizedSkillId(skillId)", drBody);  // 归一化变体
            Assert.Equal(0, CountOf(console, "SkillForgeLibraryStore.Find("));
            Assert.Equal(0, CountOf(console, "SkillForgeLibraryStore.FindByNormalizedSkillId("));
            Assert.DoesNotContain("SkillBaselineLibrary", console);                             // 列表不许自己拼两库

            // ⑤ slot_replace 目标（潜伏面：当前草案 slot_replace 全 null）
            string rebind = SourceLockKit.StripComments(ReadSource("src", "SkillSlotRebindRuntime.cs"));
            string targetBody = SourceLockKit.ExtractMethodBody(rebind, "private static SkillDefV3 FindTargetDef(string skillId)");
            Assert.Contains("SkillDefinitionLookup.Find(skillId)", targetBody);
            Assert.Equal(0, CountOf(rebind, "SkillForgeLibraryStore.LoadAll()"));              // 旧实现是 LoadAll + 线性扫
            Assert.DoesNotContain("SkillBaselineLibrary", rebind);

            // ⑥ 回查面本身不得被绕过：枚举面也必须由 Lookup 发（ConsoleCommands 只消费）
            string lookup = SourceLockKit.StripComments(ReadSource("src", "SkillDefinitionLookup.cs"));
            Assert.Contains("public static List<SkillDefinitionSource> ListWithSource()", lookup);
            // 枚举面**不得**再调合并层：入池顺序的唯一实现是 `LoadCustomDefinitions` 里那次 Merge（锁 L3 计数=1），
            // 为一份显示先后再实现一遍「内置在前 + 用户原位替换」就是第二份合并实现；来源仍走 Prefer（§2 已锁 4 处）。
            Assert.DoesNotContain("SkillBaselineMerge.Merge(", lookup);
        }

        // ---------- G8：禁含面（L7 反向）+ 面板 Builtin 只读段（D6 / m8） ----------

        [Fact]
        public void Lock_LookupForbidden_AndPanelBuiltinReadonly()
        {
            // 禁含面 = 只认用户库的三张面（规格 §4.3 / §5.1 / §7.1）：
            //   ① 注册表同步面（内置不进注册表：否则 config 污染 + 额度吃 61%）
            //   ② 模板 tab（内置不进编辑器目录：否则影子副本）
            //   ③ 用户库写侧（只写用户库：否则内置顺着投稿/回写链落进 config）
            // 两道同查：既禁回查类型，也禁直读内置库——「不引用 Lookup 但自己读 Baseline」同样是第二套回查。
            foreach (string rel in new[]
                     {
                         "src/AdminPanel.cs",
                         "src/SkillRegistrySyncRuntime.cs",
                         "src/SkillForgeLibraryStore.cs"
                     })
            {
                string code = SourceLockKit.StripComments(ReadSource(rel.Split('/')));
                Assert.DoesNotContain("SkillDefinitionLookup", code);
                Assert.DoesNotContain("SkillBaselineLibrary", code);
            }

            // 注册表同步面六处 LoadAll 仍是用户库（数量锁：少一处 = 同步漏一个方向；多一处 = 新面没走审查）
            string sync = SourceLockKit.StripComments(ReadSource("src", "SkillRegistrySyncRuntime.cs"));
            Assert.Equal(6, CountOf(sync, "SkillForgeLibraryStore.LoadAll()"));

            // 模板 tab 仍在读用户库（不是被删掉，而是「维持用户库语义」）
            string adminPanel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            Assert.Contains("SkillForgeLibraryStore.LoadAll()", adminPanel);

            // ---- 面板 Builtin 段：只读 + **不跑 Evaluate**（分叉 D6 / m8）----
            string panel = SourceLockKit.StripComments(ReadSource("src", "SkillLibraryAdminPanel.cs"));
            Assert.Contains("\"内置\"", panel);                                        // 有筛选芯片
            string builtinBlock = SourceLockKit.ExtractBracedBlockAfter(
                panel, "var builtins = SkillBaselineLibrary.LoadAll();", "面板内置段");
            Assert.Contains("Kind = SkillLibraryEntryKind.Builtin", builtinBlock);
            Assert.DoesNotContain("Evaluate", builtinBlock);                            // m8：只读段不跑治理闸
            Assert.Equal(1, CountOf(panel, "SkillGovernanceRules.Evaluate("));          // 全文件只有自定义段那一处

            // 只读守：启用/禁用与移除都问单源判定（基线 + 内置），且内置行不会落到用户库写入链
            foreach (string sig in new[]
                     {
                         "private static void OnToggleSelected()",
                         "private static void OnClickRemoveSelected()"
                     })
            {
                string body = SourceLockKit.ExtractMethodBody(panel, sig);
                Assert.Contains("SkillLibraryViewRules.IsReadOnlyKind(e.Kind)", body);
            }
            Assert.Equal(1, CountOf(panel, "SkillForgeLibraryStore.Find("));            // 写侧只认用户库（不是回查面）

            // 判据单源在 Core（面板不自带一份 Kind 判定；枚举与筛选档在 Core 定义）
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillLibraryViewRules.cs"));
            Assert.Contains("public static bool IsReadOnlyKind(SkillLibraryEntryKind kind)", rules);
            Assert.Contains("case SkillLibraryFilter.Builtin:", rules);
            Assert.Contains("Builtin = 2", rules);

            // ---- L8（指纹）：内置库必须真进第一层指纹（规格 §9.2 / §7.3 B2，本片 S5a 补上 G8 的这半截）----
            // 防两件复发：① `CoopSyncManager` 指纹清单只拼四表（内置库同版本手改/漏拷静默漏网）；
            // ② `HandshakeValidator` 扩展名过滤只有 `.csv`（json 键被静默跳过 = 指纹形同虚设）。
            string coop = SourceLockKit.StripComments(ReadSource("src", "CoopSyncManager.cs"));
            Assert.Contains("DataPaths.BuiltinLibraryFiles", coop);          // 清单并入了内置库
            Assert.Contains("ComputeCoreDataFingerprint(", coop);             // 调用收 json 的新口径
            Assert.DoesNotContain("ComputeCoreCsvFingerprint(", coop);        // 不得回落旧 CSV-only 口径
            Assert.Contains("\"missing:\" + missingCount", coop);            // 缺任一 fail-closed 语义不得被删

            string handshake = SourceLockKit.StripComments(ReadSource("src", "Core", "HandshakeValidator.cs"));
            Assert.Contains("public static string ComputeCoreDataFingerprint(", handshake);  // 新函数存在
            Assert.Contains("public static string ComputeCoreCsvFingerprint(", handshake);   // 旧函数保留（旧端零回归）
            // 新口径的扩展名白名单必须同时含 .csv 与 .json（只含 .csv = B2 原缺陷）
            string dataExtBlock = SourceLockKit.ExtractBracedBlockAfter(
                handshake, "CoreDataExtensions =", "指纹扩展名白名单");
            Assert.Contains("\".csv\"", dataExtBlock);
            Assert.Contains("\".json\"", dataExtBlock);
        }

        // ---------- helpers ----------

        private static IEnumerable<string> SourceFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            Assert.True(Directory.Exists(root), "找不到 src 目录：" + root);
            return Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(p => p.IndexOf(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal) < 0)
                .Where(p => p.IndexOf(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal) < 0)
                .OrderBy(p => p, StringComparer.Ordinal);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RelPath(string absolute)
        {
            return Path.GetRelativePath(RepoRoot(), absolute).Replace('\\', '/');
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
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
    }
}
