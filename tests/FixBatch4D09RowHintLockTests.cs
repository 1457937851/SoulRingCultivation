using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// fix 批 4 · D-09 commit 2（宿主伴修：必需键红 Card → Row+Card）。
    /// <para>四件钉死：① lint 的必需键 issue <c>Field</c> 带具体键（`delivery_params.speed` /
    /// `payloads[0].params.duration`），Message/Suggestion/条数逐字不变；② <see cref="SkillForgeRequiredHostKind.RowAndCard"/>
    /// 解析出 <c>DictKey</c>，卡级文案仍用 rule.Label（「缺：投送必需参数」，不翻）；③ 行匹配**三重判据**
    /// （域前缀 `delivery.`/`effect.` + 键后缀 + 块下标），跨域/跨块反例必须为空；④ 面板
    /// <c>ApplyRequiredRowHint</c> 身份行优先、其次字典键；meta 行尾部先补刷再入容器。</para>
    /// </summary>
    public sealed class FixBatch4D09RowHintLockTests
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

        // ============================================================================================
        // 一、From()：两必需键码宿主 = RowAndCard + 解析 DictKey
        // ============================================================================================

        [Fact]
        public void From_ParsesDictKey_ForBothRequiredKeyCodes()
        {
            SkillForgeRequiredHit payload = SkillForgeRequiredHints.From(
                SkillDefV3Lint.RPayloadRequiredKeyMissing, "payloads[0].params.duration");
            Assert.True(payload.Matched);
            Assert.Equal(SkillForgeRequiredHostKind.RowAndCard, payload.Host);
            Assert.Equal(SkillForgeCardKind.Payload, payload.Card);
            Assert.Equal(0, payload.PayloadIndex);
            Assert.Equal("duration", payload.DictKey);
            // 卡级文案不变（label，不是键名）
            Assert.Equal("缺：效果块必需参数", payload.Text);

            SkillForgeRequiredHit delivery = SkillForgeRequiredHints.From(
                SkillDefV3Lint.RDeliveryRequiredKeyMissing, "delivery_params.speed");
            Assert.Equal(SkillForgeRequiredHostKind.RowAndCard, delivery.Host);
            Assert.Equal(-1, delivery.PayloadIndex);
            Assert.Equal("speed", delivery.DictKey);
            Assert.Equal("缺：投送必需参数", delivery.Text);

            // 旧式裸 field（历史合成 issue / 空放 fallback）仍按原口径：宿主对、无键名。
            SkillForgeRequiredHit bare = SkillForgeRequiredHints.From(
                SkillDefV3Lint.RDeliveryRequiredKeyMissing, "delivery_params");
            Assert.Equal(SkillForgeRequiredHostKind.RowAndCard, bare.Host);
            Assert.Equal("", bare.DictKey);
            Assert.Equal(SkillForgeRequiredHostKind.None, SkillForgeRequiredHints.From(
                SkillDefV3Lint.RDeliveryRequiredKeyMissing, "delivery").Host);

            // 被动码不动：仍是纯 Card 宿主、无键名。
            SkillForgeRequiredHit passive = SkillForgeRequiredHints.From(
                SkillDefV3Lint.RPassiveEffectsRequired, "passive_effects");
            Assert.Equal(SkillForgeRequiredHostKind.Card, passive.Host);
            Assert.Equal("", passive.DictKey);
        }

        // ============================================================================================
        // 二、RowHintTextForField 三重判据真值表（含 B-2 跨域/跨块反例）
        // ============================================================================================

        [Fact]
        public void RowHintTextForField_MatchesDeliveryRowByKey()
        {
            SkillDefLintReport report = Report(Issue(SkillDefV3Lint.RDeliveryRequiredKeyMissing,
                SkillDefLintSeverity.Red, "delivery_params.duration"));

            Assert.Equal("缺：duration", SkillForgeRequiredHints.RowHintTextForField(report, "delivery.zone/duration", -1));
            // 键后缀不符 ⇒ 空
            Assert.Equal("", SkillForgeRequiredHints.RowHintTextForField(report, "delivery.zone/radius", -1));
            // B-2 反例①（跨域）：投送 issue 不得点亮 trigger 层同名键行
            Assert.Equal("", SkillForgeRequiredHints.RowHintTextForField(report, "trigger/duration", -1));
            // 黄档同码不打点
            SkillDefLintReport yellow = Report(Issue(SkillDefV3Lint.RDeliveryRequiredKeyMissing,
                SkillDefLintSeverity.Yellow, "delivery_params.duration"));
            Assert.Equal("", SkillForgeRequiredHints.RowHintTextForField(yellow, "delivery.zone/duration", -1));
            Assert.Equal("", SkillForgeRequiredHints.RowHintTextForField(null, "delivery.zone/duration", -1));
            Assert.Equal("", SkillForgeRequiredHints.RowHintTextForField(report, "", -1));
        }

        [Fact]
        public void RowHintTextForField_MatchesPayloadRowByKeyAndBlockIndex()
        {
            SkillDefLintReport report = Report(Issue(SkillDefV3Lint.RPayloadRequiredKeyMissing,
                SkillDefLintSeverity.Red, "payloads[0].params.scale"));

            Assert.Equal("缺：scale", SkillForgeRequiredHints.RowHintTextForField(report, "effect.damage/scale", 0));
            // B-2 反例②（跨域）：payload issue 不得点亮投送层同名键行（delivery.projectile/scale 的 wire 是 weapon_scale）
            Assert.Equal("", SkillForgeRequiredHints.RowHintTextForField(report, "delivery.projectile/scale", -1));
            // 块下标不符 ⇒ 空（判据③）
            Assert.Equal("", SkillForgeRequiredHints.RowHintTextForField(report, "effect.damage/scale", 1));
            Assert.Equal("", SkillForgeRequiredHints.RowHintTextForField(report, "effect.damage/scale", -1));

            // B-2 反例③（跨块）：第 2 块缺 duration 不得点亮第 1 块的同名行
            SkillDefLintReport second = Report(Issue(SkillDefV3Lint.RPayloadRequiredKeyMissing,
                SkillDefLintSeverity.Red, "payloads[1].params.duration"));
            Assert.Equal("", SkillForgeRequiredHints.RowHintTextForField(second, "effect.dot/duration", 0));
            Assert.Equal("缺：duration", SkillForgeRequiredHints.RowHintTextForField(second, "effect.dot/duration", 1));
        }

        // ============================================================================================
        // 三、卡级行为逐字不变（Keyed field 不影响 label 拼接与块下标过滤）
        // ============================================================================================

        [Fact]
        public void CardHintText_StaysLabelBased_WithKeyedFields()
        {
            SkillDefLintReport report = Report(
                Issue(SkillDefV3Lint.RDeliveryRequiredKeyMissing, SkillDefLintSeverity.Red, "delivery_params.speed"),
                Issue(SkillDefV3Lint.RPayloadRequiredKeyMissing, SkillDefLintSeverity.Red, "payloads[1].params.duration"));

            Assert.Equal("缺：投送必需参数", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Delivery, -1));
            Assert.Equal("缺：效果块必需参数", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Payload, 1));
            Assert.Equal("", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Payload, 0));
            Assert.Equal("", SkillForgeRequiredHints.CardHintText(report, SkillForgeCardKind.Payload, -1));
        }

        // ============================================================================================
        // 四、源码接线（lint 带键 / 面板身份行优先 + 尾部补刷 / 计数单源）
        // ============================================================================================

        [Fact]
        public void Lint_RequiredKeyIssue_FieldCarriesKey()
        {
            string lint = SourceLockKit.StripComments(Src("src", "Core", "SkillDefV3Lint.cs"));
            string body = SourceLockKit.ExtractMethodBody(lint, "private static void AddMissingRequiredKeys<T>(");
            // 一行覆盖三个调用点：field + "." + key
            Assert.Contains("field + \".\" + key", body);
            Assert.Equal(1, CountOf(body, "report.Issues.Add(Red("));
            // 文案/建议/严重度不动：仍是同一个 Red(...) 骨架
            Assert.Contains("缺少必需参数「", body);
        }

        [Fact]
        public void Panel_ApplyRequiredRowHint_IdentityRowFirst_ThenDictKey()
        {
            string panel = Panel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void ApplyRequiredRowHint(");
            int identity = body.IndexOf("SkillForgeRequiredHints.RowHintText(", StringComparison.Ordinal);
            int byField = body.IndexOf("SkillForgeRequiredHints.RowHintTextForField(", StringComparison.Ordinal);
            Assert.True(identity > 0, "身份行查询丢失（name/school/wuhun_id 提示会消失）");
            Assert.True(byField > identity, "字典键查询必须在身份行查询之后（先身份后兜底）");
            Assert.Contains("row.PayloadIndex", body);

            // 计数单源：两个查询各恰一处面板调用
            Assert.Equal(1, CountOf(panel, "SkillForgeRequiredHints.RowHintText("));
            Assert.Equal(1, CountOf(panel, "SkillForgeRequiredHints.RowHintTextForField("));
        }

        [Fact]
        public void Panel_BuildMetaFieldRow_WiresHintBeforeContainerAdd()
        {
            string panel = Panel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void BuildMetaFieldRow(");
            int hint = body.IndexOf("ApplyRequiredRowHint(row);", StringComparison.Ordinal);
            // 方法体内有三处 s_controlRows.Add(row)（legacy 目标 / 复合造型两个早退分支 + 方法尾），
            // 判据只认**最后那处**（主尾）：补刷必须紧贴它之前。
            int add = body.LastIndexOf("s_controlRows.Add(row);", StringComparison.Ordinal);
            Assert.True(hint > 0, "meta 行缺行级「缺：X」接线");
            Assert.True(add > hint, "先补刷再入容器（与 BuildControlRow 同范式）");
            Assert.Contains("row.PayloadIndex = payloadIndex;", body);
            // ControlRow 需要块下标字段（默认 −1 = 非块行）
            Assert.Contains("public int PayloadIndex = -1;", panel);
        }
    }
}
