using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 批 C P4（2026-12-11 必填禁保存片）：**必填红点 / 「缺：X」提示的映射单源**。
    //
    // 为什么需要它：保存按钮现在恒可点，红码只在「点了保存」之后由 OnSaveToLibrary / 分享路径的
    // `!report.CanSave ⇒ ShowSaveInterception` 兜住。P4 把拦截**前置**成「按钮置灰 + 字段级红点」，
    // 于是「哪条红码该点亮哪张卡/哪一行」必须只有一张表：面板按它渲染，xUnit 按它锁；
    // 面板里禁再写第二份 if/else（两份一旦漂移，玩家看到的红点与真正拦保存的红码就不是同一批）。
    //
    // **不新增 lint 码**：本表的 Code 全部逐字取自 <see cref="SkillDefV3Lint"/> 既有常量
    // （required_wuhun_id / required_name / active_school_required / payload_required_key_missing /
    // delivery_required_key_missing / passive_effects_required）；判据仍是 lint 自己说了算，
    // 本类只回答「这条红该显示在哪」（纯映射，不判定义、不看 def）。
    // ============================================================================================

    /// <summary>必填红码的**宿主种类**：卡片级红点 / 行级「缺：X」提示 / 无 UI 宿主（已撤面的容器）。</summary>
    public enum SkillForgeRequiredHostKind
    {
        /// <summary>无 UI 宿主（例：空放分支 fallback 属于已撤编辑面的 <c>empty_cast</c> 容器）——仍由 lint 拦保存，只是无处打点。</summary>
        None = 0,

        /// <summary>常驻行/基础卡行：命中后在该行右侧打「缺：X」（行 <c>ControlRow.Field</c> 逐字相等）。</summary>
        Row = 1,

        /// <summary>卡片级红点：命中后在卡片流对应卡上打红点（点它可进该卡参数面板看细节）。</summary>
        Card = 2,

        /// <summary>
        /// **行 + 卡双宿主**（fix 批 4 · D-09 伴修）：卡上照旧打红点/提示，同时**该行也能拿到「缺：X」**。
        /// <para>用于「字典键缺失」这类自带具体键的码（`delivery_params.&lt;key&gt;` / `payloads[i].params.&lt;key&gt;`）——
        /// 玩家看到卡上红点后能直接在那一行看到缺的是哪个键（行匹配三重判据见
        /// <see cref="SkillForgeRequiredHints.RowHintTextForField"/>）。</para>
        /// </summary>
        RowAndCard = 3,
    }

    /// <summary>一条「必填红码 → 宿主」映射（表的行类型；字段全 readonly，构造即定）。</summary>
    public readonly struct SkillForgeRequiredRule
    {
        /// <summary>lint 红码（逐字取自 <see cref="SkillDefV3Lint"/> 常量，禁写字面量）。</summary>
        public readonly string Code;

        /// <summary>宿主种类。</summary>
        public readonly SkillForgeRequiredHostKind Host;

        /// <summary>行宿主：命中行的 <c>ControlRow.Field</c>（如 <c>wuhun_id</c> / <c>name</c> / <c>school</c>）。</summary>
        public readonly string RowField;

        /// <summary>卡宿主：要点亮红点的卡片种类（<see cref="SkillForgeCardKind"/>；行宿主时是「该行所属的卡」，仅供文档语义）。</summary>
        public readonly SkillForgeCardKind Card;

        /// <summary>卡宿主的**字段前缀**（卡级命中判据；payload 例外：按 <c>payloads[i]</c> 解析块下标）。</summary>
        public readonly string FieldPrefix;

        /// <summary>「缺：X」里的 X（缺的是什么，人话；不进 lint 文案，lint 自己有完整句子）。</summary>
        public readonly string Label;

        public SkillForgeRequiredRule(string code, SkillForgeRequiredHostKind host, string rowField,
            SkillForgeCardKind card, string fieldPrefix, string label)
        {
            Code = code == null ? "" : code;
            Host = host;
            RowField = rowField == null ? "" : rowField;
            Card = card;
            FieldPrefix = fieldPrefix == null ? "" : fieldPrefix;
            Label = label == null ? "" : label;
        }
    }

    /// <summary>一条 lint 红码解析出的「打点位置」（<see cref="SkillForgeRequiredHit.Matched"/> = 属必填集）。</summary>
    public readonly struct SkillForgeRequiredHit
    {
        /// <summary>该 Code 是否属于必填集（false ⇒ 这条红不归 P4 打点，仍由 lint 面板与保存拦截照常处理）。</summary>
        public readonly bool Matched;

        public readonly string Code;

        /// <summary>解析后的宿主（字段对不上前缀时退化为 <see cref="SkillForgeRequiredHostKind.None"/>）。</summary>
        public readonly SkillForgeRequiredHostKind Host;

        public readonly string RowField;

        public readonly SkillForgeCardKind Card;

        /// <summary>效果块下标（仅为 <see cref="SkillForgeCardKind.Payload"/> 卡宿主解析；其余 -1）。</summary>
        public readonly int PayloadIndex;

        /// <summary>「缺：X」整句（<see cref="SkillForgeRequiredHints.MissingPrefix"/> + X）。</summary>
        public readonly string Text;

        /// <summary>
        /// 行宿主（<see cref="SkillForgeRequiredHostKind.RowAndCard"/>）解析出的**字典键名**（如 <c>duration</c>）；
        /// 其余宿主 / 字段里没带键 ⇒ 空串。行级文案「缺：&lt;DictKey&gt;」与行匹配的键后缀判据都用它。
        /// </summary>
        public readonly string DictKey;

        public SkillForgeRequiredHit(bool matched, string code, SkillForgeRequiredHostKind host, string rowField,
            SkillForgeCardKind card, int payloadIndex, string text, string dictKey)
        {
            Matched = matched;
            Code = code == null ? "" : code;
            Host = host;
            RowField = rowField == null ? "" : rowField;
            Card = card;
            PayloadIndex = payloadIndex;
            Text = text == null ? "" : text;
            DictKey = dictKey == null ? "" : dictKey;
        }
    }

    /// <summary>
    /// 必填红点映射单源（批 C P4；fix 批 4 扩出 <see cref="RowHintTextForField"/>）。面板只读 <see cref="RowHintText"/> /
    /// <see cref="RowHintTextForField"/> / <see cref="CardHintText"/> 三个查询，
    /// 判据（哪条是红）永远来自 <see cref="SkillDefLintReport.Issues"/> 的 <see cref="SkillDefLintSeverity.Red"/>。
    /// </summary>
    public static class SkillForgeRequiredHints
    {
        /// <summary>「缺：」前缀（面板与 xUnit 同源；禁在两处各写一遍）。</summary>
        public const string MissingPrefix = "缺：";

        /// <summary>payload 卡宿主的字段前缀（<c>payloads[&lt;i&gt;].params</c>；下标从字段里解析，不在表里写死）。</summary>
        public const string PayloadFieldPrefix = "payloads[";

        /// <summary>投送字典键 issue 的行域前缀（审察 B-2 判据①：只匹配投送层的行，不去认 trigger/effect 的同名键）。</summary>
        public const string DeliveryRowLayerPrefix = "delivery.";

        /// <summary>效果块字典键 issue 的行域前缀（审察 B-2 判据①：只匹配 effect.* 行）。</summary>
        public const string EffectRowLayerPrefix = "effect.";

        /// <summary>
        /// 六条必填红码 → 宿主（顺序 = 规格 §8 表序）。**不新增 lint 码**：Code 全部引用 lint 既有常量。
        /// </summary>
        public static readonly IReadOnlyList<SkillForgeRequiredRule> Rules = new[]
        {
            // 27a 常驻武魂行（RebuildParamPanel 任何分支前先渲）：缺武魂 = 技能挂不进魂环池。
            new SkillForgeRequiredRule(SkillDefV3Lint.RRequiredWuhunId, SkillForgeRequiredHostKind.Row,
                "wuhun_id", SkillForgeCardKind.Common, "", "归属武魂"),
            // 基础卡身份组：名字缺失 = 列表/HUD 无名可显示。
            new SkillForgeRequiredRule(SkillDefV3Lint.RRequiredName, SkillForgeRequiredHostKind.Row,
                "name", SkillForgeCardKind.Common, "", "技能名"),
            // 基础卡身份组：主动技不选流派 = 进不了授予加权池。
            new SkillForgeRequiredRule(SkillDefV3Lint.RActiveSchoolRequired, SkillForgeRequiredHostKind.Row,
                "school", SkillForgeCardKind.Common, "", "流派"),
            // 效果块卡：块内缺必需参数 ⇒ 整条技能编译失败（运行时只写一条 LogWarning，技能静默消失）。
            // fix 批 4 · D-09 伴修：宿主 Card → **RowAndCard**（卡级行为逐字不变，多出「该行也报缺」）。
            new SkillForgeRequiredRule(SkillDefV3Lint.RPayloadRequiredKeyMissing, SkillForgeRequiredHostKind.RowAndCard,
                "", SkillForgeCardKind.Payload, PayloadFieldPrefix, "效果块必需参数"),
            // 投送卡：投送形态缺必需键 ⇒ 同上，整条技能加载不出。
            new SkillForgeRequiredRule(SkillDefV3Lint.RDeliveryRequiredKeyMissing, SkillForgeRequiredHostKind.RowAndCard,
                "", SkillForgeCardKind.Delivery, "delivery_params", "投送必需参数"),
            // 被动卡：被动容器空且无联动 ⇒ 两条通道都进不去，入池必然无感。
            new SkillForgeRequiredRule(SkillDefV3Lint.RPassiveEffectsRequired, SkillForgeRequiredHostKind.Card,
                "", SkillForgeCardKind.Passive, "passive_effects", "被动效果"),
        };

        /// <summary>表内全部红码（xUnit 用它锁「全部来自 lint 既有常量、一条不新增」）。</summary>
        public static readonly IReadOnlyList<string> Codes = BuildCodes();

        private static IReadOnlyList<string> BuildCodes()
        {
            var codes = new List<string>(Rules.Count);
            for (int i = 0; i < Rules.Count; i++) codes.Add(Rules[i].Code);
            return codes;
        }

        /// <summary>按 Code 取映射行（找不到返回 false；不是必填码的红/黄一律 false）。</summary>
        public static bool TryGetRule(string code, out SkillForgeRequiredRule rule)
        {
            for (int i = 0; i < Rules.Count; i++)
            {
                if (string.Equals(Rules[i].Code, code, StringComparison.Ordinal))
                {
                    rule = Rules[i];
                    return true;
                }
            }
            rule = default(SkillForgeRequiredRule);
            return false;
        }

        /// <summary>「缺：X」整句（X 空 ⇒ 返回空串，面板据此不渲行）。</summary>
        public static string TextOf(string label)
        {
            if (string.IsNullOrEmpty(label)) return "";
            return MissingPrefix + label;
        }

        /// <summary>
        /// 把一条 issue 的 (Code, Field) 解析成打点位置。非必填码 ⇒ <c>Matched=false</c>；
        /// 必填码但字段对不上前缀（例：空放 fallback 属已撤面的 empty_cast 容器）⇒ <c>Host=None</c>。
        /// </summary>
        public static SkillForgeRequiredHit From(string code, string field)
        {
            SkillForgeRequiredRule rule;
            if (!TryGetRule(code, out rule))
                return new SkillForgeRequiredHit(false, code, SkillForgeRequiredHostKind.None, "", default(SkillForgeCardKind), -1, "", "");

            string text = TextOf(rule.Label);
            if (rule.Host == SkillForgeRequiredHostKind.Row)
            {
                bool fieldOk = string.Equals(field, rule.RowField, StringComparison.Ordinal);
                return new SkillForgeRequiredHit(true, rule.Code,
                    fieldOk ? SkillForgeRequiredHostKind.Row : SkillForgeRequiredHostKind.None,
                    rule.RowField, rule.Card, -1, text, "");
            }

            if (rule.Card == SkillForgeCardKind.Payload)
            {
                int index;
                bool indexOk = TryPayloadIndex(field, out index);
                string dictKey = indexOk ? ParsePayloadDictKey(field) : "";
                return new SkillForgeRequiredHit(true, rule.Code,
                    indexOk ? rule.Host : SkillForgeRequiredHostKind.None,
                    "", rule.Card, indexOk ? index : -1, text, dictKey);
            }

            bool prefixOk = !string.IsNullOrEmpty(rule.FieldPrefix)
                            && field != null
                            && field.StartsWith(rule.FieldPrefix, StringComparison.Ordinal);
            // fix 批 4 · D-09 伴修：必需键码（RowAndCard）才解析后缀键名；其余卡级码（如被动）DictKey 恒空。
            string tailKey = prefixOk && rule.Host == SkillForgeRequiredHostKind.RowAndCard
                ? ParseDictKeyTail(field, rule.FieldPrefix)
                : "";
            return new SkillForgeRequiredHit(true, rule.Code,
                prefixOk ? rule.Host : SkillForgeRequiredHostKind.None,
                "", rule.Card, -1, text, tailKey);
        }

        /// <summary><c>payloads[&lt;i&gt;].params.&lt;key&gt;</c> ⇒ 键名（无 <c>.params.</c> 段 / 键名带点 ⇒ 空串）。</summary>
        private static string ParsePayloadDictKey(string field)
        {
            if (field == null) return "";
            const string marker = "].params.";
            int at = field.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return "";
            return SimpleDictKey(field.Substring(at + marker.Length));
        }

        /// <summary><c>&lt;前缀&gt;.&lt;key&gt;</c> ⇒ 键名（前缀不匹配 / 键名带点 / 空 ⇒ 空串）。</summary>
        private static string ParseDictKeyTail(string field, string fieldPrefix)
        {
            if (string.IsNullOrEmpty(field) || string.IsNullOrEmpty(fieldPrefix)) return "";
            string head = fieldPrefix + ".";
            if (!field.StartsWith(head, StringComparison.Ordinal)) return "";
            return SimpleDictKey(field.Substring(head.Length));
        }

        /// <summary>字典键名合法性（非空且不含点；带点的路径（如被动 effects.stat）不属键名口径）。</summary>
        private static string SimpleDictKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            for (int i = 0; i < key.Length; i++)
            {
                if (key[i] == '.') return "";
            }
            return key;
        }

        /// <summary><c>payloads[&lt;i&gt;]...</c> → 块下标（下标必须是纯数字；解析不了一律 false）。</summary>
        public static bool TryPayloadIndex(string field, out int index)
        {
            index = -1;
            if (field == null || !field.StartsWith(PayloadFieldPrefix, StringComparison.Ordinal)) return false;
            int close = field.IndexOf(']', PayloadFieldPrefix.Length);
            if (close <= PayloadFieldPrefix.Length) return false;
            string digits = field.Substring(PayloadFieldPrefix.Length, close - PayloadFieldPrefix.Length);
            int parsed;
            if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out parsed)) return false;
            index = parsed;
            return true;
        }

        /// <summary>必填红的条数（审计/日志用；与 <see cref="SkillDefLintReport.CanSave"/> 同源，只数红）。</summary>
        public static int RequiredRedCount(SkillDefLintReport report)
        {
            if (report == null) return 0;
            int n = 0;
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i].Severity != SkillDefLintSeverity.Red) continue;
                if (TryGetRule(report.Issues[i].Code, out _)) n++;
            }
            return n;
        }

        /// <summary>某一行宿主（<c>ControlRow.Field</c> 逐字相等）该显示的「缺：X」；无 ⇒ 空串（面板不写该槽）。</summary>
        public static string RowHintText(SkillDefLintReport report, string rowField)
        {
            if (report == null || string.IsNullOrEmpty(rowField)) return "";
            for (int i = 0; i < report.Issues.Count; i++)
            {
                SkillDefLintIssue issue = report.Issues[i];
                if (issue.Severity != SkillDefLintSeverity.Red) continue;
                SkillForgeRequiredHit hit = From(issue.Code, issue.Field);
                if (!hit.Matched || hit.Host != SkillForgeRequiredHostKind.Row) continue;
                if (string.Equals(hit.RowField, rowField, StringComparison.Ordinal)) return hit.Text;
            }
            return "";
        }

        /// <summary>
        /// 某一行（<c>ControlRow.Field</c> = 层名/字段名，如 <c>delivery.zone/duration</c>）该显示的「缺：&lt;wire 键名&gt;」
        /// —— **字典键缺失专用**（RowAndCard 宿主）；无 ⇒ 空串。
        /// <para><b>三重判据（审察 B-2，三条缺一不可）</b>：只靠「键后缀」会跨域/跨块误标
        /// （`payloads[0].params.scale` 会点亮 `delivery.projectile/scale`、`delivery_params.duration` 会点亮
        /// `trigger/duration`）。① **域前缀**：`delivery_params.` 的 issue 只匹配 <c>row.Field</c> 以 `delivery.`
        /// 开头的行，`payloads[i].params.` 的 issue 只匹配 `effect.` 开头的行；② **键后缀**：<c>row.Field</c>
        /// 必须以「/」+键名收尾；③ **块下标**：payload issue 的 i 必须等于该行的 <paramref name="payloadIndex"/>
        /// （非块行 = −1，所以块缺键永远不会点亮块外行）。</para>
        /// <para>已知覆盖边界（如实登记，交 max 裁定）：域前缀按**层名**判，因此挂在 <c>trigger</c> 层或
        /// <c>effect.dash</c> 层但实际读写投送字典的必需键（channel_hold 的 duration、reactive_window 的 window、
        /// dash_move 的 distance）**不会**在本批点亮行级提示（卡级红点与 lint 文本照旧）。若日后要扩，
        /// 口径应是「按绑定落点判域」（`ForgePanelLayerMap.Find(layer, field).Slot`），而非放宽层名前缀。</para>
        /// </summary>
        public static string RowHintTextForField(SkillDefLintReport report, string rowField, int payloadIndex)
        {
            if (report == null || string.IsNullOrEmpty(rowField)) return "";
            for (int i = 0; i < report.Issues.Count; i++)
            {
                SkillDefLintIssue issue = report.Issues[i];
                if (issue.Severity != SkillDefLintSeverity.Red) continue;
                SkillForgeRequiredHit hit = From(issue.Code, issue.Field);
                if (!hit.Matched || hit.Host != SkillForgeRequiredHostKind.RowAndCard) continue;
                if (string.IsNullOrEmpty(hit.DictKey)) continue;

                bool payloadDomain = issue.Field != null
                                     && issue.Field.StartsWith(PayloadFieldPrefix, StringComparison.Ordinal);
                if (payloadDomain)
                {
                    if (!rowField.StartsWith(EffectRowLayerPrefix, StringComparison.Ordinal)) continue;
                    if (hit.PayloadIndex != payloadIndex) continue;
                }
                else
                {
                    if (!rowField.StartsWith(DeliveryRowLayerPrefix, StringComparison.Ordinal)) continue;
                }

                if (!rowField.EndsWith("/" + hit.DictKey, StringComparison.Ordinal)) continue;
                return TextOf(hit.DictKey);
            }
            return "";
        }

        /// <summary>
        /// 某张卡该显示的「缺：X」；无 ⇒ 空串（面板据此不渲提示行、不打红点）。
        /// <para>行宿主的红（<c>name</c>/<c>school</c>）也算**本卡**的红：那一行就住在这张卡里，
        /// 卡片不亮点的话玩家在卡片流里根本看不出基础卡缺东西（身份组还可能是收起的）。</para>
        /// <para>效果块卡按 <paramref name="payloadIndex"/> 逐块匹配（第 2 块缺键只点亮第 2 块）；
        /// 同卡多条缺项合并成一句（<c>缺：技能名、流派</c>），不藏后一条。</para>
        /// </summary>
        public static string CardHintText(SkillDefLintReport report, SkillForgeCardKind card, int payloadIndex)
        {
            if (report == null) return "";
            List<string> labels = null;
            for (int i = 0; i < report.Issues.Count; i++)
            {
                SkillDefLintIssue issue = report.Issues[i];
                if (issue.Severity != SkillDefLintSeverity.Red) continue;
                SkillForgeRequiredHit hit = From(issue.Code, issue.Field);
                if (!hit.Matched || hit.Host == SkillForgeRequiredHostKind.None || hit.Card != card) continue;
                // 卡级（Card）与行卡双宿主（RowAndCard）都按块下标过滤：第 2 块缺键只点亮第 2 块。
                if (card == SkillForgeCardKind.Payload && hit.PayloadIndex != payloadIndex) continue;
                SkillForgeRequiredRule rule;
                if (!TryGetRule(hit.Code, out rule) || string.IsNullOrEmpty(rule.Label)) continue;
                if (labels == null) labels = new List<string>(2);
                if (labels.Contains(rule.Label)) continue;
                labels.Add(rule.Label);
            }
            if (labels == null || labels.Count == 0) return "";
            return MissingPrefix + string.Join("、", labels);
        }
    }
}
