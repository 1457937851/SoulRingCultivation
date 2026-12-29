using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 1b（2026-12-07 换皮规格 §8 P0-8）：左栏模板列表分页规则锁。
    //
    // 背景：片 1′ 把模板源换轨到 v3 全量后左栏 ≈1082 条，`RebuildTemplateList` 每行约 10 个
    // GameObject 且 `OnSearchChanged` 每次按键整表重建 ⇒ 一次按键实例化上万个物体。分页把「活着的行」
    // 钳到一页内（默认 60 行 ≈ 600 个物体）。规则本体在 Core 的 `SkillForgeListPaging`（纯函数），
    // 宿主只做渲染 —— 所以这些断言不拉起客户端即可锁死。
    //
    // 锁什么：
    //   ① 渲染硬上限：任一页的渲染条数 ≤ DefaultPageSize，且 DefaultPageSize 本身在「一屏能活」的量级
    //      （悄悄改成 int.MaxValue 等于没分页 ⇒ 这里必红）；
    //   ② 页码永远可夹持：负数/越界/空结果都不会让宿主拿到非法页码（宿主哪怕忘记复位也不会空列表）；
    //   ③ 分页不丢行：各页拼接 == 完整筛选结果（顺序与元素逐位一致）；
    //   ④ 宿主消费点唯一：面板 `RebuildTemplateList` 的行循环上界必须是本页条数（改回完整结果这里必红）。
    // ============================================================================================
    public sealed class SkillForgeListPagingTests
    {
        // ============================================================================================
        // ① 渲染硬上限
        // ============================================================================================

        [Fact]
        public void DefaultPageSize_KeepsRenderedRowsBounded()
        {
            // 上限本身也是断言对象：分页的全部意义是「一页只活这么多行」。真要换页大小请同步改本断言
            // （并顺手看一眼 60×≈10 物体/行 ≈ 600 个 GameObject 的预算）。
            Assert.Equal(60, SkillForgeListPaging.DefaultPageSize);
            Assert.InRange(SkillForgeListPaging.DefaultPageSize, 1, 200);
        }

        [Fact]
        public void PageSlice_NeverExceedsPageSize_OnShippedCatalogScale()
        {
            var all = Rows(1082);
            int pages = SkillForgeListPaging.PageCount(all.Count);
            Assert.Equal(19, pages);   // 1082 = 18×60 + 2

            for (int page = 0; page < pages; page++)
            {
                List<SkillTemplate> slice = SkillForgeListPaging.PageSlice(all, page);
                Assert.True(slice.Count > 0, "第 " + page + " 页不应为空");
                Assert.True(slice.Count <= SkillForgeListPaging.DefaultPageSize,
                    "第 " + page + " 页渲染了 " + slice.Count + " 条，超过渲染硬上限 "
                    + SkillForgeListPaging.DefaultPageSize);
            }

            // 满页 / 末页不满
            Assert.Equal(SkillForgeListPaging.DefaultPageSize, SkillForgeListPaging.PageSlice(all, 0).Count);
            Assert.Equal(2, SkillForgeListPaging.PageSlice(all, 18).Count);
        }

        [Fact]
        public void ShippedLibrary_IsBiggerThanOnePage_AndStillRenderedBounded()
        {
            // 用随包真库（1082 条）走一遍适配，确认「目录确实超过一页」且分页后仍不越上限：
            // 只写相对关系，不重复登记库条数（条数真源在 SkillForgeBaselineDefsTests）。
            List<SkillTemplate> templates = SkillDefV3TemplateSeeds.AdaptBaselineDefs(LoadShippedDefs());
            Assert.True(templates.Count > SkillForgeListPaging.DefaultPageSize,
                "随包库只有 " + templates.Count + " 条，不足以验证分页（库变小了？）");

            int pages = SkillForgeListPaging.PageCount(templates.Count);
            Assert.True(pages > 1);
            Assert.True(SkillForgeListPaging.PageSlice(templates, pages - 1).Count <= SkillForgeListPaging.DefaultPageSize);
        }

        // ============================================================================================
        // ② 页数 / 页码夹持 / 本页下标
        // ============================================================================================

        [Fact]
        public void PageCount_CeilsRemainder_AndNeverZero()
        {
            Assert.Equal(1, SkillForgeListPaging.PageCount(0));
            Assert.Equal(1, SkillForgeListPaging.PageCount(-5));    // 负总数按 0 处理
            Assert.Equal(1, SkillForgeListPaging.PageCount(1));
            Assert.Equal(1, SkillForgeListPaging.PageCount(60));
            Assert.Equal(2, SkillForgeListPaging.PageCount(61));
            Assert.Equal(19, SkillForgeListPaging.PageCount(1082));
        }

        [Fact]
        public void PageCount_NonPositivePageSize_FallsBackToDefault()
        {
            Assert.Equal(SkillForgeListPaging.PageCount(1082, 60), SkillForgeListPaging.PageCount(1082, 0));
            Assert.Equal(SkillForgeListPaging.PageCount(1082, 60), SkillForgeListPaging.PageCount(1082, -7));
        }

        [Fact]
        public void ClampPage_NegativeAndPastEnd_AreClamped()
        {
            Assert.Equal(0, SkillForgeListPaging.ClampPage(-1, 1082));
            Assert.Equal(0, SkillForgeListPaging.ClampPage(0, 1082));
            Assert.Equal(18, SkillForgeListPaging.ClampPage(18, 1082));
            Assert.Equal(18, SkillForgeListPaging.ClampPage(19, 1082));
            Assert.Equal(18, SkillForgeListPaging.ClampPage(9999, 1082));
            // 空结果只留第 0 页：任何页码都夹到 0（页码文本才不会出现「第 1/0 页」）
            Assert.Equal(0, SkillForgeListPaging.ClampPage(0, 0));
            Assert.Equal(0, SkillForgeListPaging.ClampPage(3, 0));
        }

        [Fact]
        public void FirstIndexAndVisibleCount_MatchPageGrid()
        {
            Assert.Equal(0, SkillForgeListPaging.FirstIndex(0, 1082));
            Assert.Equal(60, SkillForgeListPaging.VisibleCount(0, 1082));

            Assert.Equal(1080, SkillForgeListPaging.FirstIndex(18, 1082));
            Assert.Equal(2, SkillForgeListPaging.VisibleCount(18, 1082));

            // 越界页码先夹持再算（第 99 页 == 末页，不会算出越界下标）
            Assert.Equal(SkillForgeListPaging.FirstIndex(18, 1082), SkillForgeListPaging.FirstIndex(99, 1082));
            Assert.Equal(SkillForgeListPaging.VisibleCount(18, 1082), SkillForgeListPaging.VisibleCount(99, 1082));

            Assert.Equal(0, SkillForgeListPaging.FirstIndex(5, 0));
            Assert.Equal(0, SkillForgeListPaging.VisibleCount(0, 0));
            // 单页目录（14 条原型）整页可见
            Assert.Equal(14, SkillForgeListPaging.VisibleCount(0, 14));
        }

        // ============================================================================================
        // ③ 分页不丢行 / 不改输入
        // ============================================================================================

        [Fact]
        public void PageSlice_ConcatEqualsFullList_InOrder()
        {
            var all = Rows(1082);
            var joined = new List<SkillTemplate>();
            for (int page = 0; page < SkillForgeListPaging.PageCount(all.Count); page++)
            {
                joined.AddRange(SkillForgeListPaging.PageSlice(all, page));
            }

            Assert.Equal(all.Count, joined.Count);
            for (int i = 0; i < all.Count; i++)
            {
                // 元素是原列表引用（模板对象不做拷贝）且顺序与完整结果一致
                Assert.Same(all[i], joined[i]);
            }
        }

        [Fact]
        public void PageSlice_NullOrEmpty_IsEmpty_AndInputNotMutated()
        {
            Assert.Empty(SkillForgeListPaging.PageSlice(null, 0));
            Assert.Empty(SkillForgeListPaging.PageSlice(new List<SkillTemplate>(), 3));

            var all = Rows(10);
            List<SkillTemplate> slice = SkillForgeListPaging.PageSlice(all, 0);
            Assert.Equal(10, all.Count);          // 不改输入
            Assert.NotSame(all, slice);           // 返回新列表
            Assert.Equal(10, slice.Count);
        }

        [Fact]
        public void PageLabel_NoMatchHasNoFakePageNumber_AndShowsTotal()
        {
            Assert.Equal("无匹配", SkillForgeListPaging.PageLabel(0, 0));
            Assert.Equal("无匹配", SkillForgeListPaging.PageLabel(5, -3));

            string first = SkillForgeListPaging.PageLabel(0, 1082);
            Assert.Contains("第 1/19 页", first);
            Assert.Contains("共 1082 条", first);

            // 越界页码按末页显示（夹持口径与 PageSlice 同一套）
            Assert.Contains("第 19/19 页", SkillForgeListPaging.PageLabel(99, 1082));
            Assert.Contains("第 1/1 页", SkillForgeListPaging.PageLabel(0, 14));
        }

        // ============================================================================================
        // ④ 宿主消费点锁：面板只渲「当前页」
        // ============================================================================================

        [Fact]
        public void RebuildTemplateList_RendersOnlyCurrentPage()
        {
            string body = MemberBody(ReadSource("src", "SkillForgePanel.cs"),
                "private static void RebuildTemplateList()");

            // 页码先夹持、再切片 —— 两者缺一都会让「筛选变化后停在旧页」变成空列表
            Assert.Contains("SkillForgeListPaging.ClampPage(", body);
            Assert.Contains("SkillForgeListPaging.PageSlice(", body);

            // 行循环上界必须是本页条数：改回完整结果（all.Count）分页就彻底失效，这里必红
            Assert.Contains("for (int i = 0; i < pageRows.Count; i++)", body);

            // 页脚拿完整结果的总数（页码显示「第 x/y 页 · 共 N 条」，N 不能是本页条数）
            Assert.Contains("RefreshPageFooter(all.Count)", body);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static List<SkillTemplate> Rows(int n)
        {
            var list = new List<SkillTemplate>(n);
            for (int i = 0; i < n; i++)
            {
                list.Add(new SkillTemplate { Id = SkillTemplateRules.Prefix + "T" + i, Source = SkillTemplateSource.Baseline });
            }
            return list;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        /// <summary>取成员体：从签名起直到下一个同级成员（`\n        private static `）。</summary>
        private static string MemberBody(string src, string signature)
        {
            int at = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到成员：" + signature);
            int next = src.IndexOf("\n        private static ", at + signature.Length, StringComparison.Ordinal);
            return next < 0 ? src.Substring(at) : src.Substring(at, next - at);
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            // 数据路径口径同 SkillForgeBaselineDefsTests：仓库根 + data + 内置库清单首项（本文件不写库文件名字面量）。
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
