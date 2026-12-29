using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 清理类债批 · 块三 3A（探针 P-01a / P-05 / P-06 / P-07）锁。
    ///
    /// 可测边界（与 UiProbeWiringLockTests 同口径）：tests 程序集只引 Core，不引插件程序集 ⇒
    ///   · 宿主侧（src/ConsoleCommands.cs 的 ComputeConditionalHiddenPanel / CharSheetPageOfKey、
    ///     src/SkillSystem.cs 的 12a 日志行）只能做**源码形状锁 + 内存变异敏感性**；
    ///   · 判据语义（conditionalHidden 是否为 act=0 豁免）走 Core 纯函数 UiProbeRules.ResolveVerdict 真值断言。
    /// 每条源码锁附一次内存变异（不落盘）：篡改 token / 谓词后同一 predicate 必判红。
    /// </summary>
    public sealed class Probe3ACondLockTests
    {
        private static readonly string[] Page0Expected =
        {
            "charsheet.view.appearance", "appearance.fuseall", "appearance.bonecard.badge",
            "appearance.bonecard.strip", "appearance.bonecard.fuse",
        };

        private static readonly string[] Page1Expected =
        {
            "charsheet.view.skills", "charsheet.entry.forge", "charsheet.entry.tuning",
            "charsheet.entry.admin", "skills.slot",
        };

        private static readonly string[] Page2Expected =
        {
            "charsheet.view.attributes", "stats.detailtab",
        };

        private static readonly string[] NonPageKeys =
        {
            "charsheet.entry", "charsheet.panel", "charsheet.mode.craft", "charsheet.mode.char",
            "charsheet.tab.appearance", "charsheet.tab.skills", "charsheet.tab.attributes",
            "appearance.summary", "appearance.ringslot", "equip.slot", "food.slot", "arrow.slot",
            "charsheet.gear",
        };

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path, new UTF8Encoding(false)).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Host()
        {
            return ReadSource("src", "ConsoleCommands.cs");
        }

        private static string CondPanelBody()
        {
            return SourceLockKit.ExtractMethodBody(Host(), "private static void ComputeConditionalHiddenPanel(");
        }

        private static string CharSheetHelperBody()
        {
            return SourceLockKit.ExtractMethodBody(Host(), "private static int CharSheetPageOfKey(string familyKey)");
        }

        private static string BlockOf(string text, string startAnchor, string endAnchor)
        {
            int a = text.IndexOf(startAnchor, StringComparison.Ordinal);
            Assert.True(a >= 0, "缺少起点锚：" + startAnchor);
            int b = text.IndexOf(endAnchor, a + startAnchor.Length, StringComparison.Ordinal);
            Assert.True(b > a, "缺少终点锚：" + endAnchor);
            return text.Substring(a, b - a);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { n++; at += needle.Length; }
            return n;
        }

        private static void AssertBalanced(string snippet)
        {
            int paren = 0, brace = 0;
            for (int i = 0; i < snippet.Length; i++)
            {
                char c = snippet[i];
                if (c == '{') brace++;
                else if (c == '}') brace--;
                else if (c == '(') paren++;
                else if (c == ')') paren--;
            }
            Assert.Equal(0, brace);
            Assert.Equal(0, paren);
        }

        private static HashSet<string> ParseCaseLabels(string segment)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(segment, "case \"([a-z_.]+)\":"))
                set.Add(m.Groups[1].Value);
            return set;
        }

        private static bool PartitionHolds(string helperBody)
        {
            string body = SourceLockKit.StripComments(helperBody);
            int r0 = body.IndexOf("return 0;", StringComparison.Ordinal);
            int r1 = body.IndexOf("return 1;", StringComparison.Ordinal);
            int r2 = body.IndexOf("return 2;", StringComparison.Ordinal);
            if (r0 < 0 || r1 < r0 || r2 < r1) return false;
            string p0 = body.Substring(0, r0);
            string p1 = body.Substring(r0, r1 - r0);
            string p2 = body.Substring(r1, r2 - r1);
            return ParseCaseLabels(p0).SetEquals(Page0Expected)
                && ParseCaseLabels(p1).SetEquals(Page1Expected)
                && ParseCaseLabels(p2).SetEquals(Page2Expected)
                && body.Contains("return -1;");
        }

        private static bool CharSheetShapeHolds(string condPanel, string helper)
        {
            if (!condPanel.Contains("case \"charsheet\":")) return false;
            string branch = BlockOf(condPanel, "case \"charsheet\":", "case \"admin\":");
            return branch.Contains("CharSheetPageOfKey(familyKey)")
                && branch.Contains("if (page < 0) return;")
                && branch.Contains("CraftingTabHost.Instance == null || !CraftingTabHost.Instance.IsCharacterModeActive")
                && branch.Contains("cond = \"mode_craft\";")
                && branch.Contains("CraftingTabHost.ProbeActiveCharTab != page")
                && branch.Contains("cond = \"tab_hidden\";")
                && !branch.Contains("conditionalHidden = !act")
                && PartitionHolds(helper);
        }

        // ============================================================================================
        // 一、C3-1 P-01a：charsheet 隐含页条件隐藏分支（形状锁 + 键分区 + 变异敏感性 + 头注值域同步）
        // ============================================================================================

        [Fact]
        public void C3_1_CharSheetBranchShapeAndKeyPartition()
        {
            string condPanel = CondPanelBody();
            string helper = CharSheetHelperBody();
            Assert.True(CharSheetShapeHolds(condPanel, helper), "P-01a charsheet 分支形状或键分区不符");

            // 键分区逐一落表（防「只写几个键交差」与「把常驻键也误判成隐含页」）。
            var catalogMap = new HashSet<string>(StringComparer.Ordinal);
            foreach (UiProbeElementSpec spec in UiProbeCatalog.ElementsOf("charsheet"))
                catalogMap.Add(spec.IsFamily ? spec.Family : spec.Key);
            foreach (string key in Page0Expected) Assert.True(catalogMap.Contains(key), "目录无此 charsheet 键/族：" + key);
            foreach (string key in Page1Expected) Assert.True(catalogMap.Contains(key), "目录无此 charsheet 键/族：" + key);
            foreach (string key in Page2Expected) Assert.True(catalogMap.Contains(key), "目录无此 charsheet 键/族：" + key);

            string strippedHelper = SourceLockKit.StripComments(helper);
            foreach (string key in NonPageKeys)
            {
                Assert.Equal(0, CountOf(strippedHelper, "case \"" + key + "\":"));
            }

            // 变异 1：tab_hidden token 篡改成 none ⇒ 形状锁必红。
            string m1 = condPanel.Replace("cond = \"tab_hidden\";", "cond = \"none\";");
            Assert.NotEqual(condPanel, m1);
            AssertBalanced(m1 + helper);
            Assert.False(CharSheetShapeHolds(m1, helper), "M1 存活：tab_hidden 篡改没抓住");

            // 变异 2：把常驻键 appearance.ringslot 混进外观页 ⇒ 分区锁必红。
            string m2 = helper.Replace("case \"appearance.fuseall\":", "case \"appearance.ringslot\":");
            Assert.NotEqual(helper, m2);
            AssertBalanced(condPanel + m2);
            Assert.False(PartitionHolds(m2), "M2 存活：常驻键混入隐含页集合没抓住");

            // M-20：cond 值域头注同步（ComputeConditionalHiddenPanel 前导注释必须列出两个新 token + no_rejections）。
            int sig = Host().IndexOf("private static void ComputeConditionalHiddenPanel(", StringComparison.Ordinal);
            Assert.True(sig > 0);
            string headerComment = Host().Substring(0, sig);
            int commentStart = headerComment.LastIndexOf("// 非 hud 面板的条件隐藏证据支", StringComparison.Ordinal);
            Assert.True(commentStart >= 0, "缺少 ComputeConditionalHiddenPanel 头注起点");
            string block = headerComment.Substring(commentStart);
            Assert.Contains("tab_hidden", block);
            Assert.Contains("mode_craft", block);
            Assert.Contains("no_rejections", block);
            Assert.Contains("overlay_closed", block);
        }

        [Fact]
        public void C3_1_CharSheetHiddenPageVerdictDiscriminatingPair()
        {
            // 分歧对（真值走 Core ResolveVerdict）：同一类别/act 下 conditionalHidden 有无必须给出相反判据。
            // ① real_button（appearance.fuseall / strip / fuse / gear / entry.forge…）
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectEnabled), true, true,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabled)));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectEnabled), true, false,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabled)));
            // ② bare_key_area（charsheet.view.*）
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.BareKeyArea, false, null, "none", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectRectOnly), true, true,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectRectOnly)));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.BareKeyArea, false, null, "none", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectRectOnly), true, false,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectRectOnly)));
            // ③ real_tab（stats.detailtab{i}）：隐藏页里选中态残留也由证据短路豁免。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealTab, false, true, "A", true, true,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectTabSelected), true, true,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectTabSelected)));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealTab, false, true, "A", true, true,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectTabSelected), true, false,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectTabSelected)));
            // ④ 非命中（同页 act=1）不受影响：conditionalHidden=false 才是分支对当前页/常驻键的产出，
            //    此时真错误仍判 bad —— 证明「误豁免」不可能经本分支产生（RealButton act=0 无证据仍 bad 即上方第二断言）。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectEnabled), true, false,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabled)));
        }

        // ============================================================================================
        // 二、C3-3 P-05：forge.library.reject → no_rejections（ProbeFeatureOff 单源）
        // ============================================================================================

        [Fact]
        public void C3_3_P05_LibraryRejectCondShapeAndVerdictPair()
        {
            string condPanel = CondPanelBody();
            string block = BlockOf(condPanel, "if (string.Equals(familyKey, \"forge.library.reject\"", "if (string.Equals(familyKey, \"forge.dropdown.option\"");
            Assert.Contains("conditionalHidden = SkillForgePanel.ProbeFeatureOff(\"libraryreject\");", block);
            Assert.Contains("cond = conditionalHidden ? \"no_rejections\" : null;", block);
            AssertBalanced(block);

            // 变异：token 篡改成 none ⇒ 断言必红（证明锁有牙）。
            string mutated = block.Replace("\"no_rejections\"", "\"none\"");
            Assert.NotEqual(block, mutated);
            Assert.False(mutated.Contains("\"no_rejections\""), "M-P05 存活");

            // 目录判据与区段真源对齐（防改到错键/错区段）。
            UiProbeElementSpec rejectSpec = null;
            foreach (UiProbeElementSpec spec in UiProbeCatalog.ElementsOf("skillforge"))
            {
                if (!spec.IsFamily && spec.Key == "forge.library.reject") rejectSpec = spec;
            }
            Assert.NotNull(rejectSpec);
            Assert.Equal(UiProbeCatalog.ExpectConditionalVisible, rejectSpec.Expect);
            Assert.Equal("libraryreject", rejectSpec.FeatureSection);
            Assert.Contains("case \"libraryreject\":", ReadSource("src", "SkillForgePanel.cs"));

            // 分歧对（Core）：RealButton + conditional_visible：
            //   空库 act=0 + 证据 ⇒ ok（cond=no_rejections）；同态无证据 ⇒ bad；有拒收 act=1 ⇒ ok（cond=none）。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectConditionalVisible), true, true,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectConditionalVisible)));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectConditionalVisible), true, false,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectConditionalVisible)));
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectConditionalVisible), true, false,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectConditionalVisible)));
        }

        // ============================================================================================
        // 三、C3-4 P-06：forge.dropdown.option 复用 overlay_closed（同谓词 ProbeDropdownShown、零新 token）
        // ============================================================================================

        [Fact]
        public void C3_4_P06_DropdownOptionReusesOverlayClosed()
        {
            string host = Host();
            string condPanel = CondPanelBody();
            string block = BlockOf(condPanel, "if (string.Equals(familyKey, \"forge.dropdown.option\"", "return;\n                case \"charsheet\":");
            Assert.Contains("conditionalHidden = !SkillForgePanel.ProbeDropdownShown;", block);
            Assert.Contains("cond = conditionalHidden ? \"overlay_closed\" : null;", block);
            AssertBalanced(block);

            // 零新 token（M-20）：dropdown_closed 全文件 0 命中；overlay_closed 出现面 ≥ 3（backdrop/clearconfirm/share + option，另有 admin/awaken）。
            Assert.Equal(0, CountOf(host, "dropdown_closed"));
            Assert.True(CountOf(condPanel, "\"overlay_closed\"") >= 3);

            // 与 backdrop 同谓词同 token（同一 branch 两处 !SkillForgePanel.ProbeDropdownShown）。
            Assert.True(CountOf(condPanel, "conditionalHidden = !SkillForgePanel.ProbeDropdownShown;") >= 2);

            // 族键真名对齐目录（RuntimeFamily，ExpectEnabled）。
            UiProbeElementSpec optionSpec = null;
            foreach (UiProbeElementSpec spec in UiProbeCatalog.ElementsOf("skillforge"))
            {
                if (spec.IsFamily && spec.Family == "forge.dropdown.option") optionSpec = spec;
            }
            Assert.NotNull(optionSpec);
            Assert.Equal(UiProbeCatalog.ExpectEnabled, optionSpec.Expect);

            // 分歧对（Core）：RealButton enabled：收起后 act=0 + 证据 ⇒ ok；无证据 ⇒ bad；展开 act=1 ⇒ ok。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectEnabled), true, true,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabled)));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectEnabled), true, false,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabled)));
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectEnabled), true, false,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabled)));
        }

        // ============================================================================================
        // 四、C3-8 P-07：12a 日志行追加 legacy 旧格式拒收 N 条（仅 N>0 输出）
        // ============================================================================================

        private static bool LegacySegmentShapeHolds(string systemSource)
        {
            const string logAnchor = "DouluoPlugin.Log.LogInfo(\"[Skills] 12a 自定义定义入池 \"";
            int at = systemSource.IndexOf(logAnchor, StringComparison.Ordinal);
            if (at < 0) return false;
            int semi = systemSource.IndexOf(";", at, StringComparison.Ordinal);
            if (semi < 0) return false;
            string stmt = systemSource.Substring(at, semi - at + 1);
            int cAt = systemSource.IndexOf("// P-07（清理批 3A）", StringComparison.Ordinal);
            if (cAt < 0 || cAt > at) return false;
            string comment = systemSource.Substring(cAt, at - cAt);
            int varAt = systemSource.IndexOf("int legacyRejected = SkillForgeLibraryStore.LastRejectCount;", StringComparison.Ordinal);
            return varAt > cAt && varAt < at
                && stmt.Contains("+ (legacyRejected > 0 ? \"／legacy 旧格式拒收 \" + legacyRejected + \" 条\" : \"\")")
                && !stmt.Contains("未准入")
                && comment.Contains("built.SkippedCount")
                && comment.Contains("admissionRejections")
                && comment.Contains("LastRejectCount")
                && comment.Contains("legacy 旧格式拒收");
        }

        [Fact]
        public void C3_8_P07_TwelveALogLegacyRejectSegment()
        {
            string system = ReadSource("src", "SkillSystem.cs");
            Assert.True(LegacySegmentShapeHolds(system), "P-07 12a 日志段形状不符（措辞/守卫/三层注释）");

            // 三层口径注释落点：①②③ 逐项点名（注释与日志语句分离核对，注释可引用「未准入」说明撞车边界）。
            int at = system.IndexOf("// P-07（清理批 3A）", StringComparison.Ordinal);
            Assert.True(at > 0);
            string comment = system.Substring(at, Math.Min(1400, system.Length - at));
            Assert.Contains("① built.SkippedCount", comment);
            Assert.Contains("② admissionRejections", comment);
            Assert.Contains("③ SkillForgeLibraryStore.LastRejectCount", comment);

            // 时序前提：userDefs 取源（触发 EnsureLoaded → LastRejectCount 赋值）早于 12a 行。
            // B7（D10）：LoadCustomDefinitions 变形为角色分支（客机只读缓存 / 服务器·单机读本地库）⇒ 锚点改为
            // 「函数体内首次 SkillForgeLibraryStore.LoadAll()」；时序判据不变（LoadAll 仍在 12a 日志行之前）。
            int loadDefsAt = system.IndexOf("private static SkillCustomRegistryResult LoadCustomDefinitions()", StringComparison.Ordinal);
            int loadAllAt = loadDefsAt > 0 ? system.IndexOf("SkillForgeLibraryStore.LoadAll()", loadDefsAt, StringComparison.Ordinal) : -1;
            int logAt = system.IndexOf("[Skills] 12a 自定义定义入池 ", StringComparison.Ordinal);
            Assert.True(loadDefsAt > 0 && loadAllAt > loadDefsAt && loadAllAt < logAt, "LoadAll 须早于 12a 日志行");
            Assert.Contains("public static int LastRejectCount { get; private set; }", ReadSource("src", "SkillForgeLibraryStore.cs"));

            // 变异 1：守卫 > 0 改 >= 0 ⇒ 无拒收也会输出空段（违反「无拒收该段不出现」）。
            string m1 = system.Replace("legacyRejected > 0 ? \"／legacy 旧格式拒收 \"", "legacyRejected >= 0 ? \"／legacy 旧格式拒收 \"");
            Assert.NotEqual(system, m1);
            Assert.False(LegacySegmentShapeHolds(m1), "M-P07-1 存活：守卫放宽没抓住");

            // 变异 2：措辞撞车（改成「未准入」）⇒ 形状锁必红。
            string m2 = system.Replace("legacy 旧格式拒收 \"", "未准入 \"");
            Assert.NotEqual(system, m2);
            Assert.False(LegacySegmentShapeHolds(m2), "M-P07-2 存活：措辞撞车没抓住");
        }

        // ============================================================================================
        // 五、续调补丁（监工裁决 2026-12-15）：P-01a Core 缺口最小补丁 —— DeadSlot / PointerClickSlot 消费 conditionalHidden
        //     + 证据 gated 的 charsheet.entry 闭合（角色模式隐藏 ⇒ cond=mode_craft）
        //     授权依据 = checkpoint-probe3a-build.md 文末「监工裁决：P-01a Core 缺口最小补丁」。
        // ============================================================================================

        private static string ResolveVerdictBody()
        {
            return SourceLockKit.ExtractMethodBody(ReadSource("src", "Core", "UiProbeRules.cs"), "public static string ResolveVerdict(");
        }

        [Fact]
        public void C3_1_CoreDeadSlotConsumesConditionalHidden_DiscriminatingPair()
        {
            // 分歧对（Core 真值）：隐含页隐藏死槽 act=0 + 证据 ⇒ ok；同态无证据 ⇒ bad。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.DeadSlot, false, false, "none", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, true));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.DeadSlot, false, false, "none", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, false));
            // 不变量在豁免门之前：真接线违规 / interactable 违规即使带证据仍 bad。
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.DeadSlot, false, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, true));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.DeadSlot, false, true, "none", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, true));
            // 激活态 act=1 照常 ok（不带证据）。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.DeadSlot, true, false, "none", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, false));

            // 源码锁：两分支新门形恰 2 处（DeadSlot + PointerClickSlot）；旧门形恰余 3 处（RealTab 末尾 / DecorativeButton / ManualHit）；
            // DeadSlot 的 chains / interactable 不变量必须排在新门之前。
            string resolve = ResolveVerdictBody();
            Assert.Equal(2, CountOf(resolve, "if (shown && !act && !conditionalHidden) return VerdictBad;"));
            Assert.Equal(3, CountOf(resolve, "if (shown && !act) return VerdictBad;"));
            string dead = BlockOf(resolve, "case UiProbeCategory.DeadSlot:", "case UiProbeCategory.BareKeyArea:");
            int i1 = dead.IndexOf("if (!IsNoChains(chains)) return VerdictBad;", StringComparison.Ordinal);
            int i2 = dead.IndexOf("if (interactable != false) return VerdictBad;", StringComparison.Ordinal);
            int i3 = dead.IndexOf("if (shown && !act && !conditionalHidden) return VerdictBad;", StringComparison.Ordinal);
            Assert.True(i1 >= 0 && i1 < i2 && i2 < i3, "DeadSlot 不变量检查必须在新豁免门之前");
        }

        [Fact]
        public void C3_1_CorePointerClickSlotConsumesConditionalHidden_DiscriminatingPair()
        {
            // 分歧对（Core 真值）：隐含页隐藏槽 act=0 + 证据 ⇒ ok；同态无证据 ⇒ bad。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.PointerClickSlot, false, true, "B+C", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, true));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.PointerClickSlot, false, true, "B+C", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, false));
            // 不变量在豁免门之前：interactable 非 1 / 链路缺 B 即使带证据仍 bad。
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.PointerClickSlot, false, false, "B+C", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, true));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.PointerClickSlot, false, true, "A", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, true));
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.PointerClickSlot, true, true, "B+C", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, false));

            string resolve = ResolveVerdictBody();
            string ptr = BlockOf(resolve, "case UiProbeCategory.PointerClickSlot:", "default:");
            int i1 = ptr.IndexOf("if (interactable != true) return VerdictBad;", StringComparison.Ordinal);
            int i2 = ptr.IndexOf("if (!ChainsContain(chains, 'B')) return VerdictBad;", StringComparison.Ordinal);
            int i3 = ptr.IndexOf("if (shown && !act && !conditionalHidden) return VerdictBad;", StringComparison.Ordinal);
            Assert.True(i1 >= 0 && i1 < i2 && i2 < i3, "PointerClickSlot 不变量检查必须在新豁免门之前");
        }

        private static bool EntryHiddenShapeHolds(string branch)
        {
            int e = branch.IndexOf("string.Equals(familyKey, \"charsheet.entry\"", StringComparison.Ordinal);
            if (e < 0) return false;
            int r = branch.IndexOf("return;", e, StringComparison.Ordinal);
            if (r < 0) return false;
            string blk = branch.Substring(e, r - e + "return;".Length);
            return blk.Contains("CraftingTabHost.Instance != null && CraftingTabHost.Instance.IsCharacterModeActive")
                && blk.Contains("conditionalHidden = true;")
                && blk.Contains("cond = \"mode_craft\";");
        }

        [Fact]
        public void C3_1_CharSheetEntryHiddenInCharacterMode()
        {
            // 证据 gated（监工裁决）：角色模式下 entry 的 dump 读数 act=0（activeInHierarchy=false）且 interactable=1
            // ⇒ 非 disable、系父容器 SetActive 链；源码：entry 挂 _tabParent（m_tabUpgrade 的父，CraftingTabHost.cs:452/465），
            // 角色模式 EnterCharacterMode/EnsureCraftingHidden 把 m_crafting 整块 SetActive(false)（:828-829/:943-951），
            // 宿主自身在角色模式从不对 entry SetActive(false) ⇒ 隐藏系父容器链（dump 证 act=0）。
            string condPanel = CondPanelBody();
            string branch = BlockOf(condPanel, "case \"charsheet\":", "case \"admin\":");
            Assert.True(EntryHiddenShapeHolds(branch), "charsheet 支缺 entry 证据分支或形状不符");

            // 变异：角色模式门拨成 false ⇒ 形状锁必红。
            string mutated = branch.Replace(
                "if (CraftingTabHost.Instance != null && CraftingTabHost.Instance.IsCharacterModeActive)",
                "if (false)");
            Assert.NotEqual(branch, mutated);
            Assert.False(EntryHiddenShapeHolds(mutated), "M-Entry 存活：模式门被抹掉没抓住");

            // 分歧对（Core RealTab always_enabled，展示页 shown=1）：角色模式 act=0 + 证据 ⇒ ok；无证据 ⇒ bad；
            // 工艺模式 act=1 无证据 ⇒ ok。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealTab, false, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectAlwaysEnabled), true, true,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectAlwaysEnabled)));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealTab, false, true, "A", true, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectAlwaysEnabled), true, false,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectAlwaysEnabled)));
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealTab, true, true, "A", false, false,
                UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectAlwaysEnabled), true, false,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectAlwaysEnabled)));

            // 目录事实核对：entry = RealTab / always_enabled（分支依据）。
            UiProbeElementSpec entrySpec = null;
            foreach (UiProbeElementSpec spec in UiProbeCatalog.ElementsOf("charsheet"))
            {
                if (!spec.IsFamily && spec.Key == "charsheet.entry") entrySpec = spec;
            }
            Assert.NotNull(entrySpec);
            Assert.Equal(UiProbeCategory.RealTab, entrySpec.Category);
            Assert.Equal(UiProbeCatalog.ExpectAlwaysEnabled, entrySpec.Expect);
        }

        // ============================================================================================
        // 八、⑧′ A-0 后最小修复：ProbeDropdownShown getter 读真实浮层 GO（防回退：根 Canvas GO 恒 active）
        //    缺陷：s_dropdownCanvasGo 懒建后恒 active（DontDestroyOnLoad，全仓无 SetActive(false)），
        //    CloseDropdown 只关 s_dropdownOverlay ⇒ 旧 getter 恒 true ⇒ backdrop/option 族收起态永不出
        //    overlay_closed（58 键恒 bad）。修法：getter 改读 s_dropdownOverlay.gameObject.activeSelf；
        //    消费面（facts.Shown :5340 / backdrop :5935 / option :5973）语义本就要浮层可见态，全部不动。
        // ============================================================================================

        private static bool DropdownShownGetterReadsOverlay(string propertyBlock)
        {
            Match m = Regex.Match(propertyBlock ?? "", @"get\s*\{([^}]*)\}");
            if (!m.Success) return false;
            string getter = Regex.Replace(m.Groups[1].Value, @"\s+", " ");
            if (!getter.Contains("s_dropdownOverlay != null")) return false;
            if (!getter.Contains("s_dropdownOverlay.gameObject.activeSelf")) return false;
            if (getter.Contains("s_dropdownCanvasGo")) return false;
            // 整式锁：必须恰为「浮层非空 && 浮层 GO activeSelf」，禁追加第三支（如 || / activeInHierarchy）。
            return getter.Trim() == "return s_dropdownOverlay != null && s_dropdownOverlay.gameObject.activeSelf;";
        }

        [Fact]
        public void DropdownShownGetterReadsOverlayNotCanvas()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string block = SourceLockKit.ExtractMethodBlockIncludingSignature(
                panel, "public static bool ProbeDropdownShown");

            // 正锁：getter 读真实浮层 GO 的 activeSelf。
            Assert.True(DropdownShownGetterReadsOverlay(block),
                "ProbeDropdownShown getter 必须读 s_dropdownOverlay != null && s_dropdownOverlay.gameObject.activeSelf");
            // 反向锁：属性块内禁出现 s_dropdownCanvasGo.activeSelf（根 Canvas Go 恒 active，不可作判据）。
            Assert.DoesNotContain("s_dropdownCanvasGo", block);
            Assert.DoesNotContain("s_dropdownCanvasGo.activeSelf", block);

            // doc 头注同步：属性紧邻上一行注释须指向浮层 GO 单源，无旧口径残留。
            int at = panel.IndexOf("public static bool ProbeDropdownShown", StringComparison.Ordinal);
            Assert.True(at > 0);
            int lineStart = panel.LastIndexOf('\n', at - 1);
            int prevLineStart = lineStart > 0 ? panel.LastIndexOf('\n', lineStart - 1) + 1 : 0;
            string docLine = panel.Substring(prevLineStart, lineStart - prevLineStart);
            Assert.Contains("s_dropdownOverlay", docLine);
            Assert.DoesNotContain("s_dropdownCanvasGo.activeSelf", docLine);

            // 非扩面锁：ProbeDropdownRoot / ProbeDropdownCanvas 仍读根 Canvas GO（feature-off 门禁故责，未被动过）。
            string canvasProp = SourceLockKit.ExtractMethodBlockIncludingSignature(
                panel, "public static Canvas ProbeDropdownCanvas");
            Assert.Contains("s_dropdownCanvasGo != null", canvasProp);

            // ---- 内存变异自测（不落盘）----
            // M1 回退变异：改回旧口径（读根 Canvas GO）⇒ 判据必红。
            string m1 = block.Replace(
                "get { return s_dropdownOverlay != null && s_dropdownOverlay.gameObject.activeSelf; }",
                "get { return s_dropdownCanvasGo != null && s_dropdownCanvasGo.activeSelf; }");
            Assert.NotEqual(block, m1);
            Assert.False(DropdownShownGetterReadsOverlay(m1), "M1 存活：回退读根 Canvas GO 没抓住");

            // M2 去 .gameObject：token 面不同 ⇒ 判据必红（钉死读 GO 活跃态口径）。
            string m2 = block.Replace(
                "s_dropdownOverlay.gameObject.activeSelf",
                "s_dropdownOverlay.activeSelf");
            Assert.NotEqual(block, m2);
            Assert.False(DropdownShownGetterReadsOverlay(m2), "M2 存活：丢 .gameObject 没抓住");

            // M3 逻辑变异：&& → ||（浮层已建即恒 true ⇒ 与旧 bug 同形）⇒ 判据必红。
            string m3 = block.Replace(
                "s_dropdownOverlay != null && s_dropdownOverlay.gameObject.activeSelf",
                "s_dropdownOverlay != null || s_dropdownOverlay.gameObject.activeSelf");
            Assert.NotEqual(block, m3);
            Assert.False(DropdownShownGetterReadsOverlay(m3), "M3 存活：&& → || 没抓住");
        }
    }
}
