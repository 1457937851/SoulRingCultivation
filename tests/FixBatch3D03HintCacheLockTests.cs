using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// fix 批 3 · D-03（H1「缓存时效」）锁：**lint 缓存刷新后回头补刷已建行**的行级「缺：X」。
    /// <para>病根：<c>RefreshEditor</c> 的顺序是「建行（RebuildParamPanel）→ 算 lint（RebuildLint）」，
    /// 换模板走 JSON 克隆 ⇒ 建行当拍缓存引用判等必不中 ⇒ 首建时**所有行**都没有提示，收起/展开一下才出现。</para>
    /// <para>三条钉死：① 补刷调用必须在 <c>RebuildLint</c> 的缓存三连写**之后**、「无红无黄」早退**之前**
    /// （挂方法末尾会漏早退④）；② 补刷方法只遍历 <c>s_controlRows</c> 调既有 <c>ApplyRequiredRowHint</c>，
    /// **不得重算 lint**（<c>RebuildLint</c> / <c>LintForEdit</c> 一律不出现，防递归与第五调用点）；
    /// ③ 定义与调用各恰一处（防重复补刷）。执行面计数锁（<c>ApplyRequiredRowHint(row);</c> 4→5）在
    /// <see cref="ForgePanelP4RequiredHintsTests"/> 里翻面。</para>
    /// </summary>
    public sealed class FixBatch3D03HintCacheLockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts))).Replace("\r\n", "\n");
        }

        /// <summary>剥注释后的面板源码（注释里提到方法名不算接线；核对指标全在代码上）。</summary>
        private static string Panel()
        {
            return SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        [Fact]
        public void D03_RebuildLint_RefreshesRowHints_AfterCacheWrite_BeforeNoRedNoYellowExit()
        {
            string panel = Panel();
            string rebuild = SourceLockKit.ExtractMethodBodyCode(panel, "private static void RebuildLint()");
            // 接线在：RebuildLint 体里确有补刷调用。
            Assert.Contains("RefreshRequiredRowHints()", rebuild);

            // 落点：缓存三连写（s_lintReport / s_lintReportDef / s_saveBtn）+ richText 之后……
            int cacheReport = rebuild.IndexOf("s_lintReport = report;", StringComparison.Ordinal);
            int cacheDef = rebuild.IndexOf("s_lintReportDef = def;", StringComparison.Ordinal);
            int richText = rebuild.IndexOf("s_lintText.richText = true;", StringComparison.Ordinal);
            int call = rebuild.IndexOf("RefreshRequiredRowHints()", StringComparison.Ordinal);
            Assert.True(cacheReport > 0 && cacheDef > cacheReport, "缓存写入对不见了（s_lintReport / s_lintReportDef）");
            Assert.True(richText > cacheDef, "richText 赋值应在缓存写入之后");
            Assert.True(call > richText, "RefreshRequiredRowHints 必须在缓存写入 + richText 之后（缓存未就绪时刷等于白刷）");

            // ……且在「无红无黄」早退之前：挂方法末尾会漏掉这条路径（spec §1.6 B-1 / step0 §2.4 钉死）。
            int earlyExit = rebuild.IndexOf("report.RedCount == 0 && report.YellowCount == 0", StringComparison.Ordinal);
            Assert.True(earlyExit > call, "RefreshRequiredRowHints 必须在「无红无黄」早退之前，否则该路径漏刷");
        }

        [Fact]
        public void D03_RefreshRowHints_IteratesControlRows_WithoutLintRecompute()
        {
            string panel = Panel();
            string refresh = SourceLockKit.ExtractMethodBodyCode(panel, "private static void RefreshRequiredRowHints()");
            // 逐行补刷：扫 s_controlRows + 调既有 ApplyRequiredRowHint（唯一行级写口）。
            Assert.Contains("s_controlRows", refresh);
            Assert.Contains("ApplyRequiredRowHint(row);", refresh);
            // 防递归 / 防第五调用点：补刷方法内不得重算 lint，也不得回调 RebuildLint。
            Assert.DoesNotContain("RebuildLint(", refresh);
            Assert.DoesNotContain("LintForEdit(", refresh);
            // 只写既有 Error 槽：不重建控件、不抢焦点（不得出现面板重建/控件工厂）。
            Assert.DoesNotContain("RebuildParamPanel(", refresh);
            Assert.DoesNotContain("NativeText(", refresh);
        }

        [Fact]
        public void D03_RefreshRowHints_HasSingleDefinitionAndSingleCallSite()
        {
            string panel = Panel();
            Assert.Equal(1, CountOf(panel, "private static void RefreshRequiredRowHints()"));
            // 定义行以 ')' 收尾、调用行带 ';' ⇒ 这条只数调用点，恰一处（防重复补刷）。
            Assert.Equal(1, CountOf(panel, "RefreshRequiredRowHints();"));
        }
    }
}
