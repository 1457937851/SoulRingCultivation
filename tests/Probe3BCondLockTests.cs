using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 清理类债批 · 块三 3B（探针债）：RealButton/RealSlot 判据不对称修复锁。
    ///
    /// 缺陷：`UiProbeRules.ResolveVerdict` 的 RealButton/RealSlot 分支把 interactable 判据排在
    /// conditionalHidden 证据消费之前；RealTab 有 MAJ-3 证据短路（`if (conditionalHidden) return VerdictOk;`）。
    /// ⇒ 外观页隐含页的 13 键（appearance.fuseall + bonecard*.strip×6 + bonecard*.fuse×6）在
    /// conditionalHidden=true 且 interactable 停旧值/置灰时先被 interactable 判据打死（恒判 bad）。
    ///
    /// 修法：RealButton/RealSlot 在 `ChainsContain(chains,'A')` 检查**之后**、interactable 判据**之前**
    /// 补与 RealTab 同语义的 `if (conditionalHidden) return VerdictOk;` 短路。
    /// 锁分两层：Core 纯函数真值断言（分歧对）＋ 源码形状锁 + 内存变异（不落盘）。
    /// </summary>
    public sealed class Probe3BCondLockTests
    {
        private const string ChainsCheckLine = "if (!ChainsContain(chains, 'A')) return VerdictBad;";
        private const string CondShortCircuitLine = "if (conditionalHidden) return VerdictOk;";
        private const string InteractableCheckLine =
            "if (enableRule != UiProbeEnableRule.Conditional && interactable != true) return VerdictBad;";
        private const string ShownCheckLine = "if (!shown) return VerdictOk;";
        private const string GateCheckLine = "if (!gateOn) return VerdictOk;";
        private const string TailLine = "return act || conditionalHidden ? VerdictOk : VerdictBad;";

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

        private static string ResolveVerdictBody()
        {
            return SourceLockKit.ExtractMethodBody(
                ReadSource("src", "Core", "UiProbeRules.cs"), "public static string ResolveVerdict(");
        }

        private static string RealButtonSlotBranch(string resolveBody)
        {
            int a = resolveBody.IndexOf("case UiProbeCategory.RealButton:", StringComparison.Ordinal);
            Assert.True(a >= 0, "缺少 RealButton 分支起点");
            int b = resolveBody.IndexOf("case UiProbeCategory.RealTab:", a, StringComparison.Ordinal);
            Assert.True(b > a, "缺少 RealTab 分支终点锚");
            return resolveBody.Substring(a, b - a);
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

        /// <summary>
        /// RealButton/RealSlot 分支形状判据：
        ///   chains 检查 → conditionalHidden 短路 → interactable 判据 → shown → gate → 末行证据豁免；
        ///   六段俱全且顺序严格（短路不得在 chains 之前，也不得跳过之后的门禁/显示检查）。
        /// </summary>
        private static bool RealButtonShapeHolds(string resolveBody)
        {
            string branch = RealButtonSlotBranch(resolveBody);
            int chains = branch.IndexOf(ChainsCheckLine, StringComparison.Ordinal);
            int cond = branch.IndexOf(CondShortCircuitLine, StringComparison.Ordinal);
            int inter = branch.IndexOf(InteractableCheckLine, StringComparison.Ordinal);
            int shown = branch.IndexOf(ShownCheckLine, StringComparison.Ordinal);
            int gate = branch.IndexOf(GateCheckLine, StringComparison.Ordinal);
            int tail = branch.IndexOf(TailLine, StringComparison.Ordinal);
            return chains >= 0 && cond > chains && inter > cond && shown > inter && gate > shown && tail > gate;
        }

        // ============================================================================================
        // 一、Core 判据对称性（需求 a–d + RealSlot）
        // ============================================================================================

        [Fact]
        public void ResolveVerdict_RealButtonConditionalHiddenShortCircuitsInteractable()
        {
            UiProbeRules.UiProbeEnableRule rule = UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabled);
            Assert.Equal(UiProbeRules.UiProbeEnableRule.Enabled, rule);

            // a. 核心用例：RealButton + Enabled + interactable=false + conditionalHidden=true + 链路 A + gateOn=true ⇒ ok
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, true, rule));
            // 同证据下 act=1 但 interactable=false（置灰）同样 ok。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, true, rule));

            // b. 同条件去掉证据（conditionalHidden=false）⇒ 仍 bad（不得放宽成无条件放过）
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, false, rule));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, false, rule));

            // c. 证据不得跳过 chains 检查：链路缺 A ⇒ 仍 bad
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, false, "none", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, true, rule));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "B+C", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, true, rule));

            // d. gateOn=false + act=0 ⇒ ok（既有门禁语义不变，带/不带证据均 ok）
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, false, false, rule));
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, false, true, rule));
            // gate 不豁免 interactable 违规（无证据时 interactable=false 仍 bad，顺序不变）。
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, false, false, rule));

            // enabled_conditional 语义不受影响：仍双向不判 interactable，但仍判 act/chains。
            UiProbeRules.UiProbeEnableRule condRule = UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabledConditional);
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, false, condRule));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, false, condRule));
        }

        [Fact]
        public void ResolveVerdict_RealSlotSharesConditionalHiddenShortCircuit()
        {
            UiProbeRules.UiProbeEnableRule rule = UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabled);
            // RealSlot 与 RealButton 同分支：隐藏槽（act=0 + interactable 停旧值 false）+ 证据 ⇒ ok。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealSlot, false, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, true, rule));
            // 无证据 ⇒ 仍 bad（不放宽）。
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealSlot, false, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, false, rule));
            // 证据不得跳过 chains 检查。
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealSlot, false, false, "none", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, true, rule));
            // 既有行为：可见槽 act=0 且 interactable=true 无证据仍 bad；act=1 且 interactable=1 ⇒ ok。
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealSlot, false, true, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, false, rule));
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealSlot, true, true, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, false, rule));
        }

        // ============================================================================================
        // 二、外观页 13 键真值（conditionalHidden 有/无 分歧对）
        // ============================================================================================

        [Fact]
        public void ResolveVerdict_AppearanceThirteenKeysBenefitFromEvidence()
        {
            var expected = new List<UiProbeElementSpec>();
            foreach (UiProbeElementSpec spec in UiProbeCatalog.ElementsOf("charsheet"))
            {
                string key = spec.IsFamily ? spec.Family : spec.Key;
                if (key == "appearance.fuseall"
                    || key == "appearance.bonecard.strip"
                    || key == "appearance.bonecard.fuse")
                {
                    expected.Add(spec);
                }
            }
            Assert.Equal(3, expected.Count);

            int expanded = 0;
            foreach (UiProbeElementSpec spec in expected)
            {
                string label = spec.IsFamily ? spec.Family : spec.Key;
                Assert.Equal(UiProbeCategory.RealButton, spec.Category);
                Assert.Equal("A", spec.Chains);
                // 夜间批（2026-12-16，探针债停手项 ①）：这 13 键在可见态也会因业务条件置灰（空骨位/无可融合更优/
                // 部位锁/背包满）⇒ 目录判据从 enabled 翻成 enabled_conditional（interactable 双向都不判）。
                Assert.Equal(UiProbeCatalog.ExpectEnabledConditional, spec.Expect);
                if (spec.IsFamily)
                {
                    Assert.Equal(BoneCompareRules.MaxBoneSlots, spec.Count);
                    // 两个族各 6 槽 ⇒ strip×6 + fuse×6。
                    Assert.Equal("appearance.bonecard" + (label == "appearance.bonecard.strip" ? ".strip" : ".fuse"), spec.Family);
                }
                int n = spec.IsFamily ? spec.Count : 1;
                expanded += n;

                UiProbeRules.UiProbeEnableRule rule = UiProbeRules.EnableRuleFor(spec.Expect);
                Assert.Equal(UiProbeRules.UiProbeEnableRule.Conditional, rule);
                UiProbeRules.UiProbeTabRule tab = UiProbeRules.TabRuleFor(spec.Expect);
                // 隐含页隐藏态：act=0 + interactable 置灰 false + 证据 ⇒ ok（3B 修复点，仍成立）。
                Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                    spec.Category, false, false, spec.Chains, true, false, tab, true, true, rule));
                // 可见态业务置灰（夜间批新口径）：act=1 + interactable=false + 无证据 ⇒ ok（interactable 双向都不判）。
                Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                    spec.Category, true, false, spec.Chains, true, false, tab, true, false, rule));
                // 不判 interactable ≠ 不判 act：act=0 且无证据 ⇒ 仍 bad。
                Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                    spec.Category, false, true, spec.Chains, true, false, tab, true, false, rule));
            }
            Assert.Equal(13, expanded);   // 1 固定 + 6 strip + 6 fuse
        }

        // ============================================================================================
        // 三、源码形状锁 + 内存变异（不落盘）
        // ============================================================================================

        [Fact]
        public void CoreRealButtonConditionalHiddenShortCircuitPositionLock()
        {
            string resolve = ResolveVerdictBody();
            Assert.True(RealButtonShapeHolds(resolve), "RealButton/RealSlot 判据顺序不符（短路线必须在 chains 之后、interactable 之前）");
            // 与 RealTab 的 MAJ-3 同语义短路恰两处（RealButton/RealSlot 共用一处 + RealTab 一处）。
            Assert.Equal(2, CountOf(resolve, CondShortCircuitLine));

            // 源码文本锁（MAJ-7 既有 4 行保持原样，不因新增短路被删改）。
            Assert.Contains(ChainsCheckLine, resolve);
            Assert.Contains(InteractableCheckLine, resolve);
            Assert.Contains(GateCheckLine, resolve);
            Assert.Contains(TailLine, resolve);

            // 变异 1：删掉短路行（回退旧缺陷）⇒ 形状锁必红。
            string m1 = resolve.Replace(CondShortCircuitLine, "// removed");
            Assert.NotEqual(resolve, m1);
            Assert.False(RealButtonShapeHolds(m1), "M1 存活：删掉 conditionalHidden 短路没抓住");

            // 变异 2：把短路挪到 chains 检查之前（分支首行，违红线）⇒ 形状锁必红。
            string branch = RealButtonSlotBranch(resolve);
            string branchNoCond = branch.Replace(CondShortCircuitLine + "\n", "");
            Assert.NotEqual(branch, branchNoCond);
            string movedBranch = branchNoCond.Replace(ChainsCheckLine,
                CondShortCircuitLine + "\n                    " + ChainsCheckLine);
            Assert.NotEqual(branchNoCond, movedBranch);
            string m2 = resolve.Replace(branch, movedBranch);
            Assert.NotEqual(resolve, m2);
            Assert.False(RealButtonShapeHolds(m2), "M2 存活：短路挪到 chains 检查之前没抓住");

            // 变异 3：把证据条件改成恒真（无条件放过）⇒ 形状锁必红。
            string m3 = resolve.Replace(CondShortCircuitLine, "if (true) return VerdictOk;");
            Assert.NotEqual(resolve, m3);
            Assert.False(RealButtonShapeHolds(m3), "M3 存活：无条件跳过 interactable 判据没抓住");

            // 变异 4：interactable 判据被删（放宽）⇒ 形状锁必红。
            string m4 = resolve.Replace(InteractableCheckLine, "// removed");
            Assert.NotEqual(resolve, m4);
            Assert.False(RealButtonShapeHolds(m4), "M4 存活：删掉 interactable 判据没抓住");
        }
    }
}
