using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // M8-14e 技能库治理面板数据源（SkillLibraryViewRules）：搜索大小写不敏感（id/名称/作者）、
    // 筛选 chips、统计计数（xUnit 锁定点 §12 第 24 条）。
    // ============================================================================================
    public sealed class SkillLibraryViewRulesTests
    {
        private static List<SkillLibraryEntry> Fixture()
        {
            return new List<SkillLibraryEntry>
            {
                new SkillLibraryEntry { SkillId = "CUST_g44a", Name = "流星火雨", Author = "尘", WuhunId = "W01", Enabled = true, Kind = SkillLibraryEntryKind.Custom },
                new SkillLibraryEntry { SkillId = "CUST_g40x", Name = "剑阵束缚", Author = "小明", WuhunId = "W01", Enabled = true, BudgetOver = true, Kind = SkillLibraryEntryKind.Custom },
                new SkillLibraryEntry { SkillId = "CUST_off1", Name = "废弃实验", Author = "尘", WuhunId = "W02", Enabled = false, Kind = SkillLibraryEntryKind.Custom },
                new SkillLibraryEntry { SkillId = "W01_A01", Name = "剑气斩", Author = "", WuhunId = "W01", Enabled = true, Kind = SkillLibraryEntryKind.Baseline },
            };
        }

        [Fact]
        public void Search_CaseInsensitive_ById()
        {
            var result = SkillLibraryViewRules.Filter(Fixture(), "g44a", SkillLibraryFilter.All);
            Assert.Single(result);
            Assert.Equal("CUST_g44a", result[0].SkillId);
        }

        [Fact]
        public void Search_ByName()
        {
            var result = SkillLibraryViewRules.Filter(Fixture(), "流星", SkillLibraryFilter.All);
            Assert.Single(result);
            Assert.Equal("CUST_g44a", result[0].SkillId);
        }

        [Fact]
        public void Search_ByAuthor_CaseInsensitive()
        {
            var result = SkillLibraryViewRules.Filter(Fixture(), "小明", SkillLibraryFilter.All);
            Assert.Single(result);
            Assert.Equal("CUST_g40x", result[0].SkillId);
        }

        [Fact]
        public void Search_Empty_MatchesAll()
        {
            var result = SkillLibraryViewRules.Filter(Fixture(), "", SkillLibraryFilter.All);
            Assert.Equal(4, result.Count);
        }

        [Fact]
        public void Search_WhitespaceOnly_MatchesAll()
        {
            var result = SkillLibraryViewRules.Filter(Fixture(), "   ", SkillLibraryFilter.All);
            Assert.Equal(4, result.Count);
        }

        [Fact]
        public void Filter_Baseline_OnlyBaseline()
        {
            var result = SkillLibraryViewRules.Filter(Fixture(), "", SkillLibraryFilter.Baseline);
            Assert.Single(result);
            Assert.Equal(SkillLibraryEntryKind.Baseline, result[0].Kind);
        }

        [Fact]
        public void Filter_Custom_OnlyCustom()
        {
            var result = SkillLibraryViewRules.Filter(Fixture(), "", SkillLibraryFilter.Custom);
            Assert.Equal(3, result.Count);
        }

        [Fact]
        public void Filter_Disabled_OnlyDisabled()
        {
            var result = SkillLibraryViewRules.Filter(Fixture(), "", SkillLibraryFilter.Disabled);
            Assert.Single(result);
            Assert.False(result[0].Enabled);
        }

        [Fact]
        public void Filter_OverBudget_OnlyFlagged()
        {
            var result = SkillLibraryViewRules.Filter(Fixture(), "", SkillLibraryFilter.OverBudget);
            Assert.Single(result);
            Assert.Equal("CUST_g40x", result[0].SkillId);
        }

        [Fact]
        public void Filter_SortOrder_BaselineFirstThenById()
        {
            var result = SkillLibraryViewRules.Filter(Fixture(), "", SkillLibraryFilter.All);
            Assert.Equal(4, result.Count);
            Assert.Equal("W01_A01", result[0].SkillId);      // 基线在前
            Assert.Equal("CUST_g40x", result[1].SkillId);    // 自定义按 id 升序
            Assert.Equal("CUST_g44a", result[2].SkillId);
            Assert.Equal("CUST_off1", result[3].SkillId);
        }

        [Fact]
        public void Stats_CountsCorrectly()
        {
            var stats = SkillLibraryViewRules.Stats(Fixture());
            Assert.Equal(4, stats.Total);
            Assert.Equal(1, stats.Disabled);
            Assert.Equal(1, stats.OverBudget);
            Assert.Equal(0, stats.Clamped);
            Assert.Equal(0, stats.PendingReview);
        }

        [Fact]
        public void Stats_ClampedCountedFromPreviews()
        {
            var fixture = Fixture();
            fixture[0].ClampPreviews.Add("radius 45 → 30");
            var stats = SkillLibraryViewRules.Stats(fixture);
            Assert.Equal(1, stats.Clamped);
        }

        [Fact]
        public void Filter_NullInput_EmptyResult()
        {
            Assert.Empty(SkillLibraryViewRules.Filter(null, "", SkillLibraryFilter.All));
            Assert.Equal(0, SkillLibraryViewRules.Stats(null).Total);
        }

        // ============================================================================================
        // 面板宿主源码锁（端内回归缺陷 1/2 的修复回写锁）
        // ============================================================================================

        [Fact]
        public void Panel_RowRoot_HasLayoutElementPreferredHeight()
        {
            // 缺陷 1：VerticalLayoutGroup childControlHeight=true 会把无 LayoutElement 的行压成 0 高不可点
            string panel = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillLibraryAdminPanel.cs"));
            int rowCreate = panel.IndexOf("var rowRoot = DdUiKit.NewRect(content", System.StringComparison.Ordinal);
            Assert.True(rowCreate >= 0, "缺列表行创建代码");
            int layoutAdd = panel.IndexOf("rowRoot.gameObject.AddComponent<LayoutElement>()", rowCreate, System.StringComparison.Ordinal);
            Assert.True(layoutAdd > rowCreate, "行创建处缺 AddComponent<LayoutElement>");
            int prefH = panel.IndexOf("rowLayout.preferredHeight = rowH - 2f", layoutAdd, System.StringComparison.Ordinal);
            Assert.True(prefH > layoutAdd, "LayoutElement 缺 preferredHeight = rowH - 2f");
        }

        [Fact]
        public void Panel_SearchInput_HasOnEndEditFallback_AndConsoleOpensInventory()
        {
            // 缺陷 2：搜索输入路径必须有 onEndEdit 兑底；控制台入口必须先开原版背包（输入环境对齐先例）
            string panel = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillLibraryAdminPanel.cs"));
            Assert.Contains("s_searchField.onEndEdit.AddListener", panel);
            int openConsole = panel.IndexOf("public static void OpenForConsole", System.StringComparison.Ordinal);
            int showInv = panel.IndexOf("InventoryGui.instance.Show(null, 0)", openConsole, System.StringComparison.Ordinal);
            int callOpen = panel.IndexOf("Open();", showInv, System.StringComparison.Ordinal);
            Assert.True(showInv > openConsole && callOpen > showInv,
                "OpenForConsole 必须先开背包（Show）再调 Open（输入屏蔽环境对齐 PresentationTuningPanel 先例）");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}
