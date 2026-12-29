using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 批 B · UI 小项四件的执行面锁（夜间自主批）。
    ///
    /// 件 1：面板四条 LintForEdit 传**整库**定义（库级红黄 variant_group / shared_for 在编辑器可见）；
    /// 件 2：共享哨兵 <c>wuhun_id="shared"</c> 的显示名 =「共享」（见 <see cref="WuhunDataTests"/> 与
    /// <see cref="SkillForgeFieldControlsTests"/> 的同批用例）；
    /// 件 3：Core 内 .cs 一律 UTF-8 无 BOM；
    /// 件 4：<c>support</c> 进 vfx_preset 候选表（见 <see cref="PresentationResourceCatalogTests"/> 同批用例）。
    /// </summary>
    public sealed class BatchBUiSmallTests
    {
        // ============================================================================================
        // 件 1：编辑器整库 lint 视图
        // ============================================================================================

        private static SkillDefV3 Active(string id, string wuhun, string variantGroup = null)
        {
            SkillTemplate t = SkillDefV3TemplateSeeds.BuildArchetypes()[0];
            SkillDefV3 def = t.Definition;
            def.SkillId = id;
            def.WuhunId = wuhun;
            def.VariantGroup = variantGroup;
            def.Enabled = true;
            return def;
        }

        private static bool HasCode(SkillDefLintReport report, string code)
        {
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        [Fact]
        public void LintForEdit_NoLibrary_GroupMemberYellowInvisible()
        {
            // 负控（老口径）：siblingDefs=null 只判「本条 + 基线」⇒ 变体组单成员黄看不见。
            // 这就是本件要修的现状：面板四处全传 null，库级判据在编辑器侧等于死码。
            var mine = Active("dd_batchb_solo", "W01", "batchb_group");
            var report = SkillForgeEditing.LintForEdit(mine, null, null, SkillForgeEditing.BudgetLintOptions());

            Assert.False(HasCode(report, SkillDefV3Lint.YVariantGroupSingleMember),
                "单条口径不该判出库级黄（组里只有它一条是「调用方式造成的」，不是作者写错）");
        }

        [Fact]
        public void LintForEdit_WithLibrary_ExposesGroupMemberYellow()
        {
            // 正向：传整库 ⇒ 本条定义的变体组单成员黄进报告（组里确实只有它一条）。
            var mine = Active("dd_batchb_solo", "W01", "batchb_group");
            var others = new List<SkillDefV3> { Active("dd_batchb_other", "W01", "other_group") };
            var library = new List<SkillDefV3>(others) { mine };

            var report = SkillForgeEditing.LintForEdit(mine, null, library, SkillForgeEditing.BudgetLintOptions());

            SkillDefLintIssue hit = report.Issues.FirstOrDefault(i => i.Code == SkillDefV3Lint.YVariantGroupSingleMember);
            Assert.NotNull(hit);
            Assert.Equal(SkillDefLintSeverity.Yellow, hit.Severity);
            Assert.Equal("variant_group", hit.Field);
        }

        [Fact]
        public void LintForEdit_WithLibrary_OtherDefsIssuesDoNotLeak()
        {
            // 反向：别人的库级条目不能并进本条报告（否则「别人组的错」会拦死「我这条」的保存）。
            var mine = Active("dd_batchb_mine", "W01", null);
            var neighbor = Active("dd_batchb_neighbor", "W02", "neighbor_group");
            var library = new List<SkillDefV3> { neighbor, mine };

            var report = SkillForgeEditing.LintForEdit(mine, null, library, SkillForgeEditing.BudgetLintOptions());

            Assert.False(HasCode(report, SkillDefV3Lint.YVariantGroupSingleMember),
                "邻条的单成员黄归属邻条，不该记在本条头上");
            // 邻条自己能看到（同一份库，换主体即命中）——证明上一条的「没漏进来」不是因为判据压根没跑
            var neighborReport = SkillForgeEditing.LintForEdit(neighbor, null, library, SkillForgeEditing.BudgetLintOptions());
            Assert.True(HasCode(neighborReport, SkillDefV3Lint.YVariantGroupSingleMember));
        }

        [Fact]
        public void LintForEdit_WithLibrary_JudgesEditedValueNotLibrarySnapshot()
        {
            // 编辑态替换：库快照里本条还是旧组名（独自一组），编辑器里已改成邻条那组 ⇒ 判据要吃**编辑中的值**。
            var snapshot = Active("dd_batchb_edit", "W01", "old_group");
            var neighbor = Active("dd_batchb_edit_sib", "W01", "new_group");
            var library = new List<SkillDefV3> { snapshot, neighbor };
            var editing = Active("dd_batchb_edit", "W01", "new_group");

            var report = SkillForgeEditing.LintForEdit(editing, null, library, SkillForgeEditing.BudgetLintOptions());

            Assert.False(HasCode(report, SkillDefV3Lint.YVariantGroupSingleMember),
                "改后的组已有兄弟成员，仍判单成员 = 判的是库快照的旧值（编辑态没替换进去）");
        }

        [Fact]
        public void LintForEdit_WithLibrary_SharedNameCollisionVisible_AndOnlyOnSharedDef()
        {
            // shared_for 类库级黄：共享定义与引用魂的本地定义同名 ⇒ 记在**共享定义**上。
            var shared = Active("dd_batchb_shared_roar", SkillDefV3Wire.SharedWuhunId);
            shared.Name = "批B战吼";
            shared.SharedFor = new List<string> { "W02" };
            shared.AcquireMode = SkillDefAcquireMode.Random;
            shared.Slot = 0;
            shared.FixedRing = 0;
            var local = Active("dd_batchb_local_roar", "W02");
            local.Name = "批B战吼";
            var library = new List<SkillDefV3> { shared, local };

            var sharedReport = SkillForgeEditing.LintForEdit(shared, null, library, SkillForgeEditing.BudgetLintOptions());
            SkillDefLintIssue hit = sharedReport.Issues.FirstOrDefault(i => i.Code == SkillDefV3Lint.YSharedReferenceWithLocalCopy);
            Assert.NotNull(hit);
            Assert.Equal("shared_for", hit.Field);

            var localReport = SkillForgeEditing.LintForEdit(local, null, library, SkillForgeEditing.BudgetLintOptions());
            Assert.False(HasCode(localReport, SkillDefV3Lint.YSharedReferenceWithLocalCopy),
                "同名副本黄归属共享定义，本地定义侧不该重复报");
        }

        [Fact]
        public void Workbench_CollectLibraryDefs_ReturnsEveryTemplateDefinition()
        {
            var wb = SkillForgeWorkbench.FromArchetypes();
            List<SkillDefV3> defs = wb.CollectLibraryDefs();
            Assert.Equal(wb.Templates.Count, defs.Count);
            Assert.All(defs, d => Assert.NotNull(d));
            // 库级 lint 视图直接用得上（不是空表、也不是只含一条）
            Assert.True(defs.Count > 1);
        }

        [Fact]
        public void Workbench_CollectLibraryDefs_SeesSaveAsTemplate()
        {
            // 另存为进来的自定义定义必须在库视图里（否则编辑器永远判不到「我刚存的那条」的兄弟关系）。
            var wb = SkillForgeWorkbench.FromArchetypes();
            int before = wb.CollectLibraryDefs().Count;
            var def = Active("dd_batchb_saved", "W01", "batchb_new_group");
            var tpl = new SkillTemplate { Id = "TMPL_dd_batchb_saved", Definition = def, Source = SkillTemplateSource.SaveAs };
            Assert.True(wb.AddTemplate(tpl));
            Assert.Equal(before + 1, wb.CollectLibraryDefs().Count);
            Assert.Contains(wb.CollectLibraryDefs(), d => d.SkillId == "dd_batchb_saved");
        }

        [Fact]
        public void LintForEdit_ShippedCatalogBaselineTemplates_ProduceNoLibraryNoise()
        {
            // 防噪声底线：空白/原型/基线 505 都不带 variant_group / shared_for，
            // 所以整库视图对它们必须零库级条目（否则编辑器一打开就是一片黄，真问题被噪声淹没）。
            var errors = new List<string>();
            string csvPath = Path.Combine(RepoRoot(), "data", "active_skill_defs.csv");
            var rows = SkillCsvV2Parser.ParseActiveCsv(File.ReadAllText(csvPath, System.Text.Encoding.UTF8), "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            var wb = SkillForgeWorkbench.FromAllTemplates(rows);
            List<SkillDefV3> library = wb.CollectLibraryDefs();
            Assert.True(library.Count > 505);

            foreach (string id in new[] { "W01_A01", "W03_A02", "B01_A01" })
            {
                SkillDefV3 def = library.FirstOrDefault(d => d.SkillId == id);
                if (def == null) continue;   // 基线表改名不让本例变脆：取得到哪条就验哪条
                var report = SkillForgeEditing.LintForEdit(def, null, library, SkillForgeEditing.BudgetLintOptions());
                Assert.False(HasCode(report, SkillDefV3Lint.YVariantGroupSingleMember), id + " 应无变体组单成员黄");
                Assert.False(HasCode(report, SkillDefV3Lint.YVariantGroupCrossWuhun), id + " 应无变体组跨魂黄");
                Assert.False(HasCode(report, SkillDefV3Lint.RVariantGroupTypeMismatch), id + " 应无变体组类型红");
                Assert.False(HasCode(report, SkillDefV3Lint.YSharedReferenceWithLocalCopy), id + " 应无共享同名黄");
            }
        }

        // ============================================================================================
        // 件 1 源码锁：面板四条 LintForEdit 必须传整库定义（禁回 null）
        // ============================================================================================

        [Fact]
        public void PanelLock_FourLintForEditSites_PassLibraryDefs()
        {
            string body = PanelSource();
            const string withLibrary =
                "SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, s_workbench.CollectLibraryDefs(), SkillForgeEditing.BudgetLintOptions());";
            int hits = CountOccurrences(body, withLibrary);
            Assert.True(hits == 4, "面板应有 4 处 LintForEdit 传整库定义，实际 " + hits + " 处");

            // 反向：一处都不许再传 null（这条是变异判据：改回 null ⇒ 本断言红）
            Assert.Equal(0, CountOccurrences(body,
                "SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, null, SkillForgeEditing.BudgetLintOptions());"));
        }

        // ============================================================================================
        // 件 3：.cs 一律 UTF-8 无 BOM（批 2 · 件 2：范围从 src/Core 扩到 src + tests）
        // ============================================================================================

        [Fact]
        public void SourceAndTestCsFiles_HaveNoUtf8Bom()
        {
            // 批 2 · 件 2：批 B 件 3 的范围只到 src/Core；这里扩到 **src + tests 全部源码**
            //（tests/ 当时还剩 7 个带 BOM 的 .cs，已同批剥掉）。obj/bin 是生成物，不属源码面。
            string repo = RepoRoot();
            string[] roots = new[] { Path.Combine(repo, "src"), Path.Combine(repo, "tests") };
            var offenders = new List<string>();
            foreach (string root in roots)
            {
                Assert.True(Directory.Exists(root), "找不到源码目录：" + root);
                foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
                {
                    if (path.Contains("\\obj\\") || path.Contains("\\bin\\")) continue;   // 生成物不是真源
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                    {
                        var head = new byte[3];
                        int n = fs.Read(head, 0, 3);
                        if (n == 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF)
                            offenders.Add(path.Substring(repo.Length).TrimStart('\\'));
                    }
                }
            }
            Assert.True(offenders.Count == 0,
                "src/ 与 tests/ 下这些 .cs 带 UTF-8 BOM（批 B 件 3 口径 + 批 2 件 2 扩面：一律无 BOM）："
                + string.Join(" / ", offenders.ToArray()));
        }

        [Fact]
        public void UiProbeCatalog_HasNoUtf8Bom_AndStillParsesAsSource()
        {
            // 件 3 的具体标的（此前是 Core 里唯一带 BOM 的 .cs）：剥 BOM 后首字符必须是 using 的 'u'，
            // 且行数不变（剥 BOM 只该动三个字节，不许顺手动内容/换行）。
            string path = Path.Combine(RepoRoot(), "src", "Core", "UiProbeCatalog.cs");
            byte[] bytes = File.ReadAllBytes(path);
            Assert.False(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                "UiProbeCatalog.cs 又出现 BOM 了");
            Assert.Equal((byte)'u', bytes[0]);
            // 内容未被成割伤（不钉死行数：他窗合并会正常增行，钉死会把合并打成假红）
            string text = System.Text.Encoding.UTF8.GetString(bytes);
            Assert.StartsWith("using System;", text);
            Assert.True(CountLines(bytes) > 1000, "UiProbeCatalog.cs 行数异常：" + CountLines(bytes));
            Assert.True(text.EndsWith("\n"), "文件末尾换行丢了（剥 BOM 不该动内容尾部）");
        }

        private static int CountLines(byte[] bytes)
        {
            int lines = 0;
            for (int i = 0; i < bytes.Length; i++) if (bytes[i] == (byte)'\n') lines++;
            return lines;
        }

        // ---------------- 助手 ----------------

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string PanelSource([CallerFilePath] string testFile = "")
        {
            string path = Path.Combine(RepoRoot(testFile), "src", "SkillForgePanel.cs");
            Assert.True(File.Exists(path), "找不到面板源码：" + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
