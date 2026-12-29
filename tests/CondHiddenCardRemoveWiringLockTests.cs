using System;
using System.IO;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 探针停手③（2026-12-16）：`forge.card{i}.remove` 条件隐藏证据支锁。
    ///
    /// 背景：SkillForgePanel 对 Trigger/Passive 固有层卡与只读特殊机制块（IsLockedPayloadBlock）的 × 执行
    /// SetActive(false)，节点在册但 act=0；修复走「宿主证据支」（conditionalHidden + card_remove_hidden），
    /// **不是**走 enabled_conditional 白名单（那 4 条是可见但业务置灰，语义不同）。
    ///
    /// 可测边界（与 UiProbeWiringLockTests / Probe3ACondLockTests 同口径）：tests 程序集只引 Core，不引插件程序集 ⇒
    ///   · 宿主侧（ConsoleCommands.ComputeConditionalHiddenPanel / SkillForgePanel.ProbeCardRemoveHiddenByRule）
    ///     只能做源码形状锁 + 内存变异敏感性；
    ///   · 判据语义（有/无 conditionalHidden 的判分）走 Core 纯函数 UiProbeRules.ResolveVerdict 真值断言。
    /// </summary>
    public sealed class CondHiddenCardRemoveWiringLockTests
    {
        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path, new UTF8Encoding(false)).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Host()
        {
            return ReadSource("src", "ConsoleCommands.cs");
        }

        private static string Forge()
        {
            return ReadSource("src", "SkillForgePanel.cs");
        }

        private static string Rules()
        {
            return ReadSource("src", "Core", "UiProbeRules.cs");
        }

        private static string CondPanelBody()
        {
            return SourceLockKit.ExtractMethodBody(Host(), "private static void ComputeConditionalHiddenPanel(");
        }

        private static string AccessorBody()
        {
            return SourceLockKit.ExtractMethodBody(Forge(), "public static bool ProbeCardRemoveHiddenByRule(int index)");
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { n++; at += needle.Length; }
            return n;
        }

        private static string MutateOnce(string text, string from, string to)
        {
            Assert.Equal(1, CountOf(text, from));
            return text.Replace(from, to);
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

        /// <summary>宿主证据支形状：只对 forge.card.remove 族、经单一访问器取宿主事实、cond token 为 card_remove_hidden。</summary>
        private static bool BranchShapeHolds(string condPanel)
        {
            string code = SourceLockKit.StripComments(condPanel);
            if (!code.Contains("string.Equals(familyKey, \"forge.card.remove\", StringComparison.Ordinal)")) return false;
            if (!code.Contains("conditionalHidden = SkillForgePanel.ProbeCardRemoveHiddenByRule(index);")) return false;
            if (!code.Contains("cond = conditionalHidden ? \"card_remove_hidden\" : null;")) return false;
            if (CountOf(code, "\"card_remove_hidden\"") != 1) return false;     // 只此一支产出该 token
            if (CountOf(code, "ProbeCardRemoveHiddenByRule") != 1) return false; // 只消费这一个宿主查询
            // 该分支必须位于 skillforge case 内、return 之前；不牵扯别的面板/族。
            int forgeCase = code.IndexOf("case \"skillforge\":", StringComparison.Ordinal);
            int branch = code.IndexOf("forge.card.remove", StringComparison.Ordinal);
            int charCase = code.IndexOf("case \"charsheet\":", StringComparison.Ordinal);
            return forgeCase >= 0 && branch > forgeCase && charCase > branch;
        }

        /// <summary>宿主查询形状：规则命中（Trigger/Passive 或 IsLockedPayloadBlock）AND 节点确实未激活（activeSelf==false）。</summary>
        private static bool AccessorShapeHolds(string body)
        {
            string code = SourceLockKit.StripComments(body);
            if (!code.Contains("if (btn == null || btn.gameObject.activeSelf) return false;")) return false;
            if (!code.Contains("SkillForgeWorkbench.BuildCardFlow(def, s_presence)")) return false;
            if (!code.Contains("if (node.Kind == SkillForgeCardKind.Trigger || node.Kind == SkillForgeCardKind.Passive) return true;")) return false;
            if (!code.Contains("return node.PayloadIndex >= 0 && SkillForgeEditing.IsLockedPayloadBlock(def, node.PayloadIndex);")) return false;
            // 顺序锁：先钉「节点确实未激活」的前置闸，再判禁删规则（防只凭 activeSelf 无条件豁免）。
            int gate = code.IndexOf("activeSelf) return false;", StringComparison.Ordinal);
            int rule = code.IndexOf("IsLockedPayloadBlock", StringComparison.Ordinal);
            return gate >= 0 && rule > gate;
        }

        // ============================================================================================
        // 一、宿主证据支（ConsoleCommands）与宿主查询（SkillForgePanel）
        // ============================================================================================

        [Fact]
        public void CardRemoveHiddenEvidenceBranch_ShapeAndScopeLock()
        {
            string condPanel = CondPanelBody();
            Assert.True(BranchShapeHolds(condPanel), "forge.card.remove 条件隐藏证据支缺失或形状不符");
            Assert.True(AccessorShapeHolds(AccessorBody()), "ProbeCardRemoveHiddenByRule 形状不符（须规则命中 AND 节点未激活）");

            // 目录侧刻意不改判据 token（不走 enabled_conditional 白名单：本条是真隐藏，不是业务置灰）。
            UiProbeElementSpec removeEntry = null;
            foreach (UiProbeElementSpec spec in UiProbeCatalog.ElementsOf("skillforge"))
            {
                if (spec.IsFamily && string.Equals(spec.Family, "forge.card.remove", StringComparison.Ordinal)) removeEntry = spec;
            }
            Assert.NotNull(removeEntry);
            Assert.Equal(UiProbeCatalog.ExpectEnabled, removeEntry.Expect);
            Assert.NotEqual(UiProbeCatalog.ExpectEnabledConditional, removeEntry.Expect);

            // 头注值域名同步（ComputeConditionalHiddenPanel 前导注释必须列 card_remove_hidden）。
            int sig = Host().IndexOf("private static void ComputeConditionalHiddenPanel(", StringComparison.Ordinal);
            Assert.True(sig > 0);
            string head = Host().Substring(0, sig);
            int start = head.LastIndexOf("// 非 hud 面板的条件隐藏证据支", StringComparison.Ordinal);
            Assert.True(start >= 0);
            Assert.Contains("card_remove_hidden", head.Substring(start));
        }

        [Fact]
        public void CardRemoveHiddenEvidenceBranch_MutationsAreCaught()
        {
            string condPanel = CondPanelBody();
            // 变异 1：token 篡改成 none ⇒ 形状锁必红。
            string m1 = MutateOnce(condPanel, "cond = conditionalHidden ? \"card_remove_hidden\" : null;",
                                   "cond = conditionalHidden ? \"none\" : null;");
            Assert.NotEqual(condPanel, m1);
            AssertBalanced(m1);
            Assert.False(BranchShapeHolds(m1), "M1 存活：card_remove_hidden token 篡改没抓住");

            // 变异 2：改走无条件豁免（只凭 activeSelf，删掉规则判定）⇒ 访问器形状锁必红。
            string body = AccessorBody();
            string m2 = MutateOnce(body,
                "return node.PayloadIndex >= 0 && SkillForgeEditing.IsLockedPayloadBlock(def, node.PayloadIndex);",
                "return true;");
            Assert.NotEqual(body, m2);
            AssertBalanced(m2);
            Assert.False(AccessorShapeHolds(m2), "M2 存活：去掉禁删规则判定（无条件豁免）没抓住");

            // 变异 3：删掉 activeSelf 前置闸 ⇒ 同样必红（规则判定不得单独充当证据，节点必须真未激活）。
            string m3 = MutateOnce(body, "if (btn == null || btn.gameObject.activeSelf) return false;", "");
            Assert.NotEqual(body, m3);
            AssertBalanced(m3);
            Assert.False(AccessorShapeHolds(m3), "M3 存活：删掉 activeSelf 前置闸没抓住");
        }

        // ============================================================================================
        // 二、判据语义（Core 真值走 UiProbeRules.ResolveVerdict；判据本体未被本次改动）
        // ============================================================================================

        [Fact]
        public void ConditionalHiddenEvidence_IsRequired_ForInactiveRealButton()
        {
            // 有证据：act=0 豁免（含 interactable 停旧值 false 的隐藏态）⇒ ok。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, true, UiProbeRules.UiProbeEnableRule.Enabled));
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "A", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, true, UiProbeRules.UiProbeEnableRule.Enabled));

            // 无证据：act=0 仍判 bad（不是无条件豁免）。
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "A", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, false, UiProbeRules.UiProbeEnableRule.Enabled));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, false, UiProbeRules.UiProbeEnableRule.Enabled));

            // 无证据但节点激活（正常允许删的 ×）⇒ 照常 ok（回归面不变）。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, true, "A", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, false, UiProbeRules.UiProbeEnableRule.Enabled));

            // 判据本体未被本次改动：Core 不含宿主 token，短路仍位于 chains 检查之后、interactable 之前。
            string rules = Rules();
            int chains = rules.IndexOf("if (!ChainsContain(chains, 'A')) return VerdictBad;", StringComparison.Ordinal);
            int cond = rules.IndexOf("if (conditionalHidden) return VerdictOk;", StringComparison.Ordinal);
            int interactable = rules.IndexOf("if (enableRule != UiProbeEnableRule.Conditional && interactable != true) return VerdictBad;",
                StringComparison.Ordinal);
            Assert.True(chains > 0 && cond > chains && interactable > cond);
            Assert.Equal(0, CountOf(SourceLockKit.StripComments(rules), "card_remove_hidden"));
        }
    }
}
