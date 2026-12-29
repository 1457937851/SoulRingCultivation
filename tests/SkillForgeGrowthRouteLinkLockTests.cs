using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 可视化成长路线 · B4（spec §5.1 口径 4 / §8.2）：工坊 `fixed_ring` 保存时的路线联动源码锁。
    ///
    /// <para>锁面：① 保存成功后把路线该槽改为该技能（OnSaveToLibrary 成功分支调 ApplyGrowthRouteLinkOnSave）；
    /// ② fixed_ring 行下追加黄字提醒（BuildCollapsibleFieldGroup 里 AppendGrowthRouteFixedRingHint）；
    /// ③ 判定单源 = Core GrowthRouteForgeRules.Evaluate（面板不自拼字/不自判）；
    /// ④ 写口唯一 = GrowthRouteRuntime.TrySetRouteSlot；
    /// ⑤ Esc 预处理器链式化（ConsumeDropdownEscape 公开 + 尾链 GrowthRoutePanel.ConsumeEscPreHandler）。</para>
    /// </summary>
    public sealed class SkillForgeGrowthRouteLinkLockTests
    {
        private const string ForgeFile = "SkillForgePanel.cs";

        [Fact]
        public void SaveSuccessBranch_CallsRouteLink_AfterLibrarySave()
        {
            string code = StripComments(ReadSource("src", ForgeFile));
            // B5 · m12：路线联动已提到 if (s_lintText != null) 之外（权威写入不由展示组件决定）
            Assert.True(LinksRouteAfterLibrarySave(code), "路线联动必须在保存成功（LoadSavedCustoms 之后）且无条件执行");
            string body = SourceLockKit.ExtractMethodBody(code, "private static void OnSaveToLibrary()");
            Assert.Contains("string routeNote = ApplyGrowthRouteLinkOnSave(def);", body, StringComparison.Ordinal);
            int setLint = body.IndexOf("SetLintText(doneText + routeNote)", StringComparison.Ordinal);
            int lintGate = setLint > 0 ? body.LastIndexOf("if (s_lintText != null)", setLint, StringComparison.Ordinal) : -1;
            int call = body.IndexOf("ApplyGrowthRouteLinkOnSave(def)", StringComparison.Ordinal);
            Assert.True(setLint > 0 && lintGate > 0 && call < lintGate, "ApplyGrowthRouteLinkOnSave 必须在 s_lintText 展示门之前（m12）");
            Assert.False(SourceLockKit.IsInsideBracedBlock(body, lintGate, call), "路线联动不得包在 s_lintText 门内（m12）");
        }

        [Fact]
        public void ResolveRouteSkillName_UsesLightSnapshotFirst_PoolViewOnlyAsFallback()
        {
            // B5 · m12：名字解析先读定义快照（零整库深拷贝）；未命中才回落授予池视图（唯一池装配口）
            string code = StripComments(ReadSource("src", ForgeFile));
            string resolve = SourceLockKit.ExtractMethodBody(code, "private static string ResolveGrowthRouteSkillName(string wuhunId, string skillId)");
            int snap = resolve.IndexOf("SkillSystem.TryGetDefSnapshot(skillId, out snap)", StringComparison.Ordinal);
            int pool = resolve.IndexOf("SkillSystem.GrantPoolViewOf(", StringComparison.Ordinal);
            Assert.True(snap >= 0, "名字解析未接轻量快照口 SkillSystem.TryGetDefSnapshot");
            Assert.True(pool > snap, "GrantPoolViewOf 只允许做快照未命中时的回落（必须排在 TryGetDefSnapshot 之后）");
        }

        [Fact]
        public void FixedRingRow_AppendsRouteConflictHint()
        {
            string code = StripComments(ReadSource("src", ForgeFile));
            string body = SourceLockKit.ExtractMethodBody(code, "private static void BuildCollapsibleFieldGroup(");
            Assert.Contains("AppendGrowthRouteFixedRingHint(content, rowName + \"_fixed_ring\", def)", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Helpers_UseCoreForgeRulesAndRuntimePort()
        {
            string code = StripComments(ReadSource("src", ForgeFile));
            string eval = SourceLockKit.ExtractMethodBody(code, "private static GrowthRouteForgeDecision EvaluateGrowthRouteForgeLink(");
            Assert.Contains("GrowthRouteForgeRules.Evaluate(", eval, StringComparison.Ordinal);
            Assert.Contains("GrowthRouteRuntime.CurrentRoute(soul)", eval, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.ParseSkillRefs(", eval, StringComparison.Ordinal);

            string hint = SourceLockKit.ExtractMethodBody(code, "private static void AppendGrowthRouteFixedRingHint(");
            Assert.Contains("decision.HintZh", hint, StringComparison.Ordinal);
            Assert.Contains("BuildWarnHintRow(", hint, StringComparison.Ordinal);
            Assert.Contains("BuildHintRow(", hint, StringComparison.Ordinal);

            string apply = SourceLockKit.ExtractMethodBody(code, "private static string ApplyGrowthRouteLinkOnSave(");
            Assert.Contains("decision.ShouldSetRouteSlot", apply, StringComparison.Ordinal);
            Assert.Contains("GrowthRouteRuntime.TrySetRouteSlot(", apply, StringComparison.Ordinal);

            // 文案单源：面板里不得手拼冲突黄字逐字文案
            Assert.DoesNotContain("保存会替换掉", code, StringComparison.Ordinal);
            Assert.DoesNotContain("路线上已有 ", code, StringComparison.Ordinal);
        }

        [Fact]
        public void EscPreHandler_IsPublicAndChainsToGrowthRoute()
        {
            string code = StripComments(ReadSource("src", ForgeFile));
            Assert.Contains("public static bool ConsumeDropdownEscape()", code, StringComparison.Ordinal);
            string body = SourceLockKit.ExtractMethodBody(code, "public static bool ConsumeDropdownEscape()");
            Assert.Contains("CloseDropdown();", body, StringComparison.Ordinal);
            Assert.Contains("return GrowthRoutePanel.ConsumeEscPreHandler();", body, StringComparison.Ordinal);
            // 先收工坊下拉、再尾链成长路线浮层（顺序锁）
            int close = body.IndexOf("CloseDropdown();", StringComparison.Ordinal);
            int chain = body.IndexOf("GrowthRoutePanel.ConsumeEscPreHandler()", StringComparison.Ordinal);
            Assert.True(close >= 0 && chain > close, "链式顺序：工坊下拉优先收自身，再交成长路线浮层");
        }

        [Fact]
        public void Mutation_RemovingRouteLinkOrHint_IsCaught()
        {
            // B5：变异自证改成**真变异**——把代码真改掉，再拿与正式锁**同一个判据函数**去量（不得恒真的同义反复）。
            string code = StripComments(ReadSource("src", ForgeFile));
            Assert.True(LinksRouteAfterLibrarySave(code));
            Assert.True(HintRowWired(code));
            Assert.True(EscChainWired(code));

            // M1：删掉路线联动调用 ⇒ 判据判红
            string m1 = code.Replace("string routeNote = ApplyGrowthRouteLinkOnSave(def);", "string routeNote = \"\";");
            Assert.NotEqual(code, m1);
            Assert.False(LinksRouteAfterLibrarySave(m1));

            // M2：把路线联动提到落库之前（顺序错）⇒ 判据判红（在提取出的方法体内真替换）
            string body = SourceLockKit.ExtractMethodBody(code, "private static void OnSaveToLibrary()");
            Assert.True(LinksRouteAfterLibrarySaveInBody(body));
            string movedBody = body.Replace("LoadSavedCustoms();", "ApplyGrowthRouteLinkOnSave(def); LoadSavedCustoms();");
            Assert.NotEqual(body, movedBody);
            Assert.False(LinksRouteAfterLibrarySaveInBody(movedBody));

            // M3：删掉 fixed_ring 行的黄字提醒调用 ⇒ 判据判红
            string m3 = code.Replace(
                "AppendGrowthRouteFixedRingHint(content, rowName + \"_fixed_ring\", def)",
                "AppendGrowthRouteFixedRingHint(content, rowName, def)");
            Assert.NotEqual(code, m3);
            Assert.False(HintRowWired(m3));

            // M4：断掉 Esc 尾链 ⇒ 判据判红
            string m4 = code.Replace("return GrowthRoutePanel.ConsumeEscPreHandler();", "return false;");
            Assert.NotEqual(code, m4);
            Assert.False(EscChainWired(m4));
        }

        // ---- 判据本体（正式锁与变异自证共用） ----

        /// <summary>路线联动存在且排在落库成功（LoadSavedCustoms）之后。</summary>
        private static bool LinksRouteAfterLibrarySave(string code)
        {
            return LinksRouteAfterLibrarySaveInBody(SourceLockKit.ExtractMethodBody(code, "private static void OnSaveToLibrary()"));
        }

        private static bool LinksRouteAfterLibrarySaveInBody(string body)
        {
            int saved = body.IndexOf("LoadSavedCustoms();", StringComparison.Ordinal);
            int linked = body.IndexOf("ApplyGrowthRouteLinkOnSave(def)", StringComparison.Ordinal);
            return saved >= 0 && linked > saved;
        }

        private static bool HintRowWired(string code)
        {
            string body = SourceLockKit.ExtractMethodBody(code, "private static void BuildCollapsibleFieldGroup(");
            return body.IndexOf("AppendGrowthRouteFixedRingHint(content, rowName + \"_fixed_ring\", def)", StringComparison.Ordinal) >= 0;
        }

        private static bool EscChainWired(string code)
        {
            string body = SourceLockKit.ExtractMethodBody(code, "public static bool ConsumeDropdownEscape()");
            int close = body.IndexOf("CloseDropdown();", StringComparison.Ordinal);
            int chain = body.IndexOf("GrowthRoutePanel.ConsumeEscPreHandler()", StringComparison.Ordinal);
            return close >= 0 && chain > close;
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text.Replace("\r\n", "\n"));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
