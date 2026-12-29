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
    /// 批 C · P4「必填置灰 + 字段红点」的执行面锁（spec-panel-single-tier §8 / §10 P4）。
    ///
    /// 三件事，件件都有反作用面：
    ///   ① **保存按钮置灰** = <c>interactable = report.CanSave</c>（CanSave = RedCount==0，**不是恒 true**）；
    ///      点击路径的红码拦截（OnSaveToLibrary / 分享导出）原样保留——置灰是事前看得见，拦截是事后兜得住。
    ///   ② **字段红点 / 「缺：X」** 的映射单源 = <see cref="SkillForgeRequiredHints"/>（本文件锁表）；
    ///      **复用** lint 既有红码，一条都不新增（负控 = lint 规则码常量条数不变）。
    ///   ③ uiprobe <c>forge.save</c> 判据从 enabled 翻成 enabled_conditional（禁用的保存钮是合法业务态）。
    /// </summary>
    public sealed class ForgePanelP4RequiredHintsTests
    {
        // ============================================================================================
        // 一、映射单源：六条必填红码 → 宿主（卡/行）+「缺：X」文案
        // ============================================================================================

        [Fact]
        public void RequiredCodes_AreExactlyTheExistingLintCodes()
        {
            // 复用而非新造：逐字等于 lint 既有常量（不新增 lint 码的执行面证据之一）。
            var expected = new List<string>
            {
                SkillDefV3Lint.RRequiredWuhunId,
                SkillDefV3Lint.RRequiredName,
                SkillDefV3Lint.RActiveSchoolRequired,
                SkillDefV3Lint.RPayloadRequiredKeyMissing,
                SkillDefV3Lint.RDeliveryRequiredKeyMissing,
                SkillDefV3Lint.RPassiveEffectsRequired,
            };
            Assert.Equal(expected.Count, SkillForgeRequiredHints.Codes.Count);
            for (int i = 0; i < expected.Count; i++)
                Assert.Equal(expected[i], SkillForgeRequiredHints.Codes[i]);
            // 字面值也照抄一遍：常量被改名/改值时这里立刻红（比只看常量相等更硬）。
            Assert.Equal("required_wuhun_id", SkillForgeRequiredHints.Codes[0]);
            Assert.Equal("required_name", SkillForgeRequiredHints.Codes[1]);
            Assert.Equal("active_school_required", SkillForgeRequiredHints.Codes[2]);
            Assert.Equal("payload_required_key_missing", SkillForgeRequiredHints.Codes[3]);
            Assert.Equal("delivery_required_key_missing", SkillForgeRequiredHints.Codes[4]);
            Assert.Equal("passive_effects_required", SkillForgeRequiredHints.Codes[5]);
        }


        [Fact]
        public void Mapping_RowHosts_ForWuhunIdNameAndSchool()
        {
            SkillForgeRequiredHit wuhun = SkillForgeRequiredHints.From(SkillDefV3Lint.RRequiredWuhunId, "wuhun_id");
            Assert.True(wuhun.Matched);
            Assert.Equal(SkillForgeRequiredHostKind.Row, wuhun.Host);
            Assert.Equal("wuhun_id", wuhun.RowField);
            Assert.Equal("缺：归属武魂", wuhun.Text);

            SkillForgeRequiredHit name = SkillForgeRequiredHints.From(SkillDefV3Lint.RRequiredName, "name");
            Assert.True(name.Matched);
            Assert.Equal(SkillForgeRequiredHostKind.Row, name.Host);
            Assert.Equal("name", name.RowField);
            Assert.Equal(SkillForgeCardKind.Common, name.Card);   // 该行所属的卡（基础卡）
            Assert.Equal("缺：技能名", name.Text);

            SkillForgeRequiredHit school = SkillForgeRequiredHints.From(SkillDefV3Lint.RActiveSchoolRequired, "school");
            Assert.True(school.Matched);
            Assert.Equal(SkillForgeRequiredHostKind.Row, school.Host);
            Assert.Equal("school", school.RowField);
            Assert.Equal("缺：流派", school.Text);

            // 字段对不上 ⇒ 属必填但无宿主（不把红点打到无关行上）。
            SkillForgeRequiredHit stray = SkillForgeRequiredHints.From(SkillDefV3Lint.RRequiredName, "common/name");
            Assert.True(stray.Matched);
            Assert.Equal(SkillForgeRequiredHostKind.None, stray.Host);
        }

        [Fact]
        public void Mapping_PayloadHost_ResolvesCardAndBlockIndex()
        {
            SkillForgeRequiredHit first = SkillForgeRequiredHints.From(SkillDefV3Lint.RPayloadRequiredKeyMissing, "payloads[0].params");
            Assert.True(first.Matched);
            // fix 批 4 · D-09 伴修：宿主 Card → RowAndCard（卡级行为不变，多出「该行也报缺」）
            Assert.Equal(SkillForgeRequiredHostKind.RowAndCard, first.Host);
            Assert.Equal(SkillForgeCardKind.Payload, first.Card);
            Assert.Equal(0, first.PayloadIndex);
            Assert.Equal("缺：效果块必需参数", first.Text);

            SkillForgeRequiredHit seventh = SkillForgeRequiredHints.From(SkillDefV3Lint.RPayloadRequiredKeyMissing, "payloads[6].params");
            Assert.Equal(6, seventh.PayloadIndex);

            // 空放分支 fallback（已撤编辑面的 empty_cast 容器）⇒ 属必填但无 UI 宿主。
            SkillForgeRequiredHit fallback = SkillForgeRequiredHints.From(SkillDefV3Lint.RPayloadRequiredKeyMissing, "empty_cast.fallback.params");
            Assert.True(fallback.Matched);
            Assert.Equal(SkillForgeRequiredHostKind.None, fallback.Host);
            Assert.Equal(-1, fallback.PayloadIndex);

            int idx;
            Assert.False(SkillForgeRequiredHints.TryPayloadIndex("payloads[].params", out idx));
            Assert.False(SkillForgeRequiredHints.TryPayloadIndex("payloads[x].params", out idx));
            Assert.False(SkillForgeRequiredHints.TryPayloadIndex(null, out idx));
            Assert.True(SkillForgeRequiredHints.TryPayloadIndex("payloads[12]", out idx));
            Assert.Equal(12, idx);
        }

        [Fact]
        public void Mapping_DeliveryAndPassive_AreCardHosts()
        {
            SkillForgeRequiredHit delivery = SkillForgeRequiredHints.From(SkillDefV3Lint.RDeliveryRequiredKeyMissing, "delivery_params");
            Assert.True(delivery.Matched);
            // fix 批 4 · D-09 伴修：宿主 Card → RowAndCard（同上）
            Assert.Equal(SkillForgeRequiredHostKind.RowAndCard, delivery.Host);
            Assert.Equal(SkillForgeCardKind.Delivery, delivery.Card);
            Assert.Equal(-1, delivery.PayloadIndex);
            Assert.Equal("缺：投送必需参数", delivery.Text);

            SkillForgeRequiredHit passive = SkillForgeRequiredHints.From(SkillDefV3Lint.RPassiveEffectsRequired, "passive_effects");
            Assert.True(passive.Matched);
            Assert.Equal(SkillForgeRequiredHostKind.Card, passive.Host);
            Assert.Equal(SkillForgeCardKind.Passive, passive.Card);
            Assert.Equal("缺：被动效果", passive.Text);

            // 前缀对不上 ⇒ 无宿主（投送红只认 delivery_params 域）。
            SkillForgeRequiredHit stray = SkillForgeRequiredHints.From(SkillDefV3Lint.RDeliveryRequiredKeyMissing, "delivery");
            Assert.True(stray.Matched);
            Assert.Equal(SkillForgeRequiredHostKind.None, stray.Host);
        }

        [Fact]
        public void Mapping_NonRequiredCodes_AreNeverClaimed()
        {
            // 非必填红码（同属红但归 lint 面板/其它片）：一律不打点，防「红点满天飞」。
            string[] others = { "school_invalid", "school_six", "payload_timing_invalid", "payload_count_exceeded",
                                "delivery_params_rejected_by_shape", "passive_effect_unknown_key", "dmg_scale_high" };
            for (int i = 0; i < others.Length; i++)
            {
                SkillForgeRequiredHit hit = SkillForgeRequiredHints.From(others[i], "school");
                Assert.False(hit.Matched, "非必填码被当成必填：" + others[i]);
                Assert.Equal("", hit.Text);
            }
            Assert.False(SkillForgeRequiredHints.From(null, "name").Matched);
            Assert.False(SkillForgeRequiredHints.From("", "name").Matched);
        }

        // ============================================================================================
        // 二、查询面：只有红 + 只有本宿主（黄同码不打点 / 别的卡不串台）
        // ============================================================================================

        private static SkillDefLintReport Report(params SkillDefLintIssue[] issues)
        {
            var report = new SkillDefLintReport();
            for (int i = 0; i < issues.Length; i++) report.Issues.Add(issues[i]);
            return report;
        }

        private static SkillDefLintIssue Issue(string code, SkillDefLintSeverity severity, string field)
        {
            return new SkillDefLintIssue(code, severity, field, "m", "s");
        }

        [Fact]
        public void RowHintText_OnlyRed_AndOnlyItsOwnRow()
        {
            // 黄档同码 ⇒ 不打点（黄可存，红才拦保存）。
            SkillDefLintReport yellow = Report(Issue(SkillDefV3Lint.RRequiredName, SkillDefLintSeverity.Yellow, "name"));
            Assert.Equal("", SkillForgeRequiredHints.RowHintText(yellow, "name"));

            SkillDefLintReport red = Report(
                Issue(SkillDefV3Lint.RRequiredName, SkillDefLintSeverity.Red, "name"),
                Issue(SkillDefV3Lint.RPayloadRequiredKeyMissing, SkillDefLintSeverity.Red, "payloads[0].params"));
            Assert.Equal("缺：技能名", SkillForgeRequiredHints.RowHintText(red, "name"));
            Assert.Equal("", SkillForgeRequiredHints.RowHintText(red, "school"));
            Assert.Equal("", SkillForgeRequiredHints.RowHintText(red, "wuhun_id"));
            // 卡片红不污染行槽
            Assert.Equal("", SkillForgeRequiredHints.RowHintText(red, "payloads[0].params"));
            Assert.Equal("", SkillForgeRequiredHints.RowHintText(null, "name"));
            Assert.Equal("", SkillForgeRequiredHints.RowHintText(red, ""));
        }

        [Fact]
        public void CardHintText_PerCardAndPerBlockIndex()
        {
            SkillDefLintReport report = Report(
                Issue(SkillDefV3Lint.RRequiredName, SkillDefLintSeverity.Red, "name"),
                Issue(SkillDefV3Lint.RPayloadRequiredKeyMissing, SkillDefLintSeverity.Red, "payloads[1].params"),
                Issue(SkillDefV3Lint.RDeliveryRequiredKeyMissing, SkillDefLintSeverity.Red, "delivery_params"),
                Issue(SkillDefV3Lint.RPassiveEffectsRequired, SkillDefLintSeverity.Red, "passive_effects"));

            Assert.Equal("缺：技能名", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Common, -1));
            // 同一张卡两条缺项 ⇒ 合并成一句（不藏后一条）
            SkillDefLintReport twoRows = Report(
                Issue(SkillDefV3Lint.RRequiredName, SkillDefLintSeverity.Red, "name"),
                Issue(SkillDefV3Lint.RActiveSchoolRequired, SkillDefLintSeverity.Red, "school"));
            Assert.Equal("缺：技能名、流派", SkillForgeRequiredHints.CardHintText(twoRows, SkillForgeCardKind.Common, -1));
            Assert.Equal("缺：效果块必需参数", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Payload, 1));
            // 第 2 块缺键不得点亮第 1 块/第 3 块（块下标逐块匹配）
            Assert.Equal("", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Payload, 0));
            Assert.Equal("", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Payload, 2));
            // payload 卡不许被「非块下标」查询命中
            Assert.Equal("", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Payload, -1));
            Assert.Equal("缺：投送必需参数", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Delivery, -1));
            Assert.Equal("缺：被动效果", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Passive, -1));
            // 没有红的卡一律空（瞄准/触发/机制卡不在必填集里）
            Assert.Equal("", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Targeting, -1));
            Assert.Equal("", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Trigger, -1));
            Assert.Equal("", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Handler, -1));
            Assert.Equal("", SkillForgeRequiredHints.CardHintText(null, SkillForgeCardKind.Common, -1));
        }

        [Fact]
        public void RequiredRedCount_CountsOnlyRedRequiredIssues()
        {
            SkillDefLintReport report = Report(
                Issue(SkillDefV3Lint.RRequiredName, SkillDefLintSeverity.Red, "name"),
                Issue(SkillDefV3Lint.RRequiredName, SkillDefLintSeverity.Yellow, "name"),
                Issue("school_invalid", SkillDefLintSeverity.Red, "school"),
                Issue(SkillDefV3Lint.RDeliveryRequiredKeyMissing, SkillDefLintSeverity.Red, "delivery_params"));
            Assert.Equal(2, SkillForgeRequiredHints.RequiredRedCount(report));
            Assert.Equal(0, SkillForgeRequiredHints.RequiredRedCount(null));
        }

        [Fact]
        public void MissingPrefix_IsSingleSource_AndEveryLabelIsNonEmpty()
        {
            Assert.Equal("缺：", SkillForgeRequiredHints.MissingPrefix);
            Assert.Equal("缺：技能名", SkillForgeRequiredHints.TextOf("技能名"));
            Assert.Equal("", SkillForgeRequiredHints.TextOf(""));
            Assert.Equal("", SkillForgeRequiredHints.TextOf(null));
            for (int i = 0; i < SkillForgeRequiredHints.Rules.Count; i++)
            {
                SkillForgeRequiredRule rule = SkillForgeRequiredHints.Rules[i];
                Assert.False(string.IsNullOrEmpty(rule.Label), "映射行缺标签：" + rule.Code);
                Assert.StartsWith(SkillForgeRequiredHints.MissingPrefix, SkillForgeRequiredHints.TextOf(rule.Label));
            }
        }

        // ============================================================================================
        // 三、面板接线（源码锁：面板进不了测试进程，用源码文本锁「接线在、且只一处」）
        // ============================================================================================

        [Fact]
        public void Panel_SaveButton_IsGreyedByCanSave()
        {
            string panel = Source("src", "SkillForgePanel.cs");
            // 置灰判据：CanSave（RedCount==0）——改回恒 true / 恒 false 都会让这条红。
            Assert.Equal(1, CountOf(panel, "s_saveBtn.interactable = report.CanSave;"));
            Assert.Equal(0, CountOf(panel, "s_saveBtn.interactable = true"));
            Assert.Equal(1, CountOf(panel, "s_saveBtn.interactable = false;"));  // 唯一一处 = ClearLintCache（无模板/无定义）
            // 置灰用真灰档（默认 Disabled=当前页签激活档，会被读成「已选中」）。
            // 2026-12-19 配色语义统一（尘拍方案 A）：整个工坊面板的按钮都经 ForgeTab 创建 ⇒ 自带动作按钮外观
            // （可点=深炭底+金框；不可点=浅灰玻璃底+无框+淡灰字），不再需要逐钮调旧的 SetDisabledLookDim。
            Assert.Equal(1, CountOf(panel, "s_saveBtn = ForgeTab(s_panelRoot, \"SaveBtn\", \"提交服务器\","));
            Assert.Equal(0, CountOf(panel, "SetDisabledLookDim("));
            // 缓存 + 同一条定义的引用相等校验（换模板不串台）
            Assert.Contains("s_lintReport = report;", panel);
            Assert.Contains("s_lintReportDef = def;", panel);
            Assert.Contains("return ReferenceEquals(s_lintReportDef, def) ? s_lintReport : null;", panel);
            // 四调用点源码锁不许破：P4 不新增第五处 LintForEdit（置灰/红点只读缓存）
            Assert.Equal(4, CountOf(panel, "SkillForgeEditing.LintForEdit("));
        }

        [Fact]
        public void Panel_CardDot_AndHintRows_AreWiredToTheMap()
        {
            string panel = Source("src", "SkillForgePanel.cs");
            // 卡片红点：BuildFlowCard 末尾逐卡调用，点形象 = ReqDot
            Assert.Equal(1, CountOf(panel, "BuildRequiredCardDot(root, node.Kind, payloadIndex);"));
            Assert.Equal(1, CountOf(panel, "DdUiKit.NewImage(root, \"ReqDot\""));
            // 行级「缺：X」：共享控件行逐行挂（常驻武魂行 + 身份组 name/school）
            // R-s2 s2b：+3 处提交回调补调（OnControlCommit/meta 回调/切主枚举）⇒ 1 + 3 = 4
            // fix 批 3（D-03 H1）：+1 处 = RefreshRequiredRowHints 全行补刷 ⇒ 5
            // fix 批 4（D-09 伴修）：+1 处 = BuildMetaFieldRow 尾部补刷（meta 行原本没有行级提示）⇒ 6
            Assert.Equal(6, CountOf(panel, "ApplyRequiredRowHint(row);"));
            Assert.Equal(1, CountOf(panel, "SkillForgeRequiredHints.RowHintText("));
            // 卡级提示行：基础卡 / 效果块卡 / 投送卡 / 被动卡 四张卡各一处
            Assert.Equal(4, CountOf(panel, "BuildRequiredHintRow(content, SkillForgeCardKind."));
            Assert.Contains("BuildRequiredHintRow(content, SkillForgeCardKind.Common, -1);", panel);
            Assert.Contains("BuildRequiredHintRow(content, SkillForgeCardKind.Payload, index);", panel);
            Assert.Contains("BuildRequiredHintRow(content, SkillForgeCardKind.Delivery, -1);", panel);
            Assert.Contains("BuildRequiredHintRow(content, SkillForgeCardKind.Passive, -1);", panel);
            // 映射查询单源：面板只经 SkillForgeRequiredHints 问，不自己写红码字面量
            Assert.Equal(0, CountOf(panel, "\"required_name\""));
            Assert.Equal(0, CountOf(panel, "\"payload_required_key_missing\""));
        }

        [Fact]
        public void Catalog_ForgeSave_IsConditional_AndRuleIsConditional()
        {
            string catalog = Source("src", "Core", "UiProbeCatalog.cs");
            Assert.Contains(
                "AddFixed(list, \"forge.save\", \"skillforge\", UiProbeCategory.RealButton, \"A\", ExpectEnabledConditional,",
                catalog);
            // 目录条目本身（运行时面）：判据 token + 规则映射
            UiProbeElementSpec save = null;
            for (int i = 0; i < UiProbeCatalog.Elements.Count; i++)
            {
                if (string.Equals(UiProbeCatalog.Elements[i].Key, "forge.save", StringComparison.Ordinal)) save = UiProbeCatalog.Elements[i];
            }
            Assert.NotNull(save);
            Assert.Equal(UiProbeCatalog.ExpectEnabledConditional, save.Expect);
            Assert.Equal(UiProbeRules.UiProbeEnableRule.Conditional,
                UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabledConditional));
        }

        // ============================================================================================
        // helper
        // ============================================================================================

        private static string Source(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(needle)) return 0;
            int n = 0, i = 0;
            while (true)
            {
                int at = text.IndexOf(needle, i, StringComparison.Ordinal);
                if (at < 0) return n;
                n++;
                i = at + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
