using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 夜间批（2026-12-16）· 探针债停手项 ①②：外观页 13 键 + <c>forge.addpayload</c> 的「可见态业务置灰」
    /// 从 <c>enabled</c> 改判 <c>enabled_conditional</c>（interactable 双向都不判）。
    ///
    /// 为什么不借 <c>conditionalHidden</c> 证据位：那个位的语义是「节点被条件隐藏（act=0 有正当理由）」，
    /// 这 4 条目（外观 13 键展开 + ＋效果块）是**可见（act=1）且按业务条件正当置灰**，不是隐藏；
    /// 借用会污染语义（且 RealButton 短路会让证据吞掉 act 判据）。改判 <c>enabled_conditional</c> 后
    /// <c>act</c>/<c>chains</c>/<c>gate</c> 仍照判 ⇒ 真异常（节点未激活、链路断、门禁越权）依然抓得住。
    ///
    /// 锁面：
    ///   ① 目录四条判据为 enabled_conditional（外观 strip/fuse 是各 6 槽的族；展开后 13 键）；
    ///   ② 真值表：可见置灰（act=1/interactable=0/无证据）⇒ ok；act=0 无证据 ⇒ 仍 bad；缺链路 A ⇒ bad；
    ///   ③ 负对照：同一输入用默认 Enabled 判据 ⇒ bad（白名单是唯一变因，不是判据整体放宽）。
    /// </summary>
    public sealed class ProbeDebtBusinessGreyWhitelistTests
    {
        private static string FindSpecKey(UiProbeElementSpec spec)
        {
            return spec.IsFamily ? spec.Family : spec.Key;
        }

        private static List<UiProbeElementSpec> NewlyWhitelisted(string panel)
        {
            var list = new List<UiProbeElementSpec>();
            foreach (UiProbeElementSpec spec in UiProbeCatalog.ElementsOf(panel))
            {
                string key = FindSpecKey(spec);
                if (key == "appearance.fuseall"
                    || key == "appearance.bonecard.strip"
                    || key == "appearance.bonecard.fuse"
                    || key == "forge.addpayload")
                {
                    list.Add(spec);
                }
            }
            return list;
        }

        [Fact]
        public void Catalog_AppearanceThirteenKeysAndAddPayload_AreEnabledConditional()
        {
            List<UiProbeElementSpec> charsheet = NewlyWhitelisted("charsheet");
            Assert.Equal(3, charsheet.Count);   // appearance.fuseall 固定 + strip/fuse 两族
            int expanded = 0;
            foreach (UiProbeElementSpec spec in charsheet)
            {
                Assert.Equal(UiProbeCategory.RealButton, spec.Category);
                Assert.Equal("A", spec.Chains);
                Assert.Equal(UiProbeCatalog.ExpectEnabledConditional, spec.Expect);
                expanded += spec.IsFamily ? spec.Count : 1;
            }
            Assert.Equal(13, expanded);         // 1 固定 + 6 strip + 6 fuse

            List<UiProbeElementSpec> forge = NewlyWhitelisted("skillforge");
            Assert.Single(forge);
            Assert.Equal("forge.addpayload", forge[0].Key);
            Assert.Equal(UiProbeCategory.RealButton, forge[0].Category);
            Assert.Equal("A", forge[0].Chains);
            Assert.Equal(UiProbeCatalog.ExpectEnabledConditional, forge[0].Expect);
        }

        [Fact]
        public void VisibleBusinessGrey_IsOk_UnderConditionalRule()
        {
            UiProbeRules.UiProbeEnableRule conditional = UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabledConditional);
            Assert.Equal(UiProbeRules.UiProbeEnableRule.Conditional, conditional);

            foreach (UiProbeElementSpec spec in NewlyWhitelisted("charsheet"))
            {
                UiProbeRules.UiProbeTabRule tab = UiProbeRules.TabRuleFor(spec.Expect);
                // 可见态业务置灰：act=1、interactable=false、无隐藏证据、面板 shown、gate 开 ⇒ ok。
                Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                    spec.Category, true, false, spec.Chains, true, false, tab, true, false, conditional));
                // 可点态：act=1、interactable=true ⇒ ok（双向都不判）。
                Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                    spec.Category, true, true, spec.Chains, true, false, tab, true, false, conditional));
                // act=0 且无隐藏证据 ⇒ 仍 bad（不判 interactable ≠ 不判 act）。
                Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                    spec.Category, false, true, spec.Chains, true, false, tab, true, false, conditional));
                // 链路缺 A ⇒ 仍 bad（判据白名单不豁免接线检查）。
                Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                    spec.Category, true, false, "none", true, false, tab, true, false, conditional));
            }

            // forge.addpayload 同型四态。
            UiProbeRules.UiProbeTabRule forgeTab = UiProbeRules.TabRuleFor(UiProbeCatalog.ExpectEnabledConditional);
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, false, "A", true, false, forgeTab, true, false, conditional));
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, true, "A", true, false, forgeTab, true, false, conditional));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, false, true, "A", true, false, forgeTab, true, false, conditional));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, false, "none", true, false, forgeTab, true, false, conditional));
        }

        [Fact]
        public void SameVisibleGrey_IsBad_UnderDefaultEnabledRule()
        {
            // 负对照：白名单是唯一变因（默认 Enabled 判据下，可见态置灰仍 bad）。
            UiProbeRules.UiProbeEnableRule enabled = UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabled);
            Assert.Equal(UiProbeRules.UiProbeEnableRule.Enabled, enabled);
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.RealButton, true, false, "A", true, false,
                UiProbeRules.UiProbeTabRule.TabSelected, true, false, enabled));
        }
    }
}
