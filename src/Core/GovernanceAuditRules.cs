using System;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14 治理审计行格式化（纯核心层，零 Unity / 零 IO）：统一格式
    //   `ts | op | actor | target | skillId | result | detail`
    // 落盘（世界存档侧 governance.log，不可用回落 BepInEx/config）在宿主 DdGovernanceAudit，
    // 本层只负责把任意字段变成**单行、无分隔符歧义**的文本（xUnit 直测）。
    // 与 02 单的关系：本设施 14 先做，02 可直接复用（交付报告已显式声明）。
    // ============================================================================================

    public static class GovernanceAuditRules
    {
        /// <summary>字段分隔符（含两侧空格，人读 + 脚本可拆）。</summary>
        public const string FieldSeparator = " | ";

        /// <summary>缺字段兜底符（审计行不出现空字段——「没写」与「写空」在排查时无法区分）。</summary>
        public const string MissingField = "-";

        /// <summary>
        /// 单行审计格式：时间戳（unix 秒，InvariantCulture "0.###"）起头，后接六个字段。
        /// 各字段内容先经 <see cref="EscapeField"/> 消毒（换行/制表/分隔符子串换成空格），
        /// 保证一行一条、| 只出现在分隔位置。
        /// </summary>
        public static string Format(double unixSeconds, string op, string actor, string target, string skillId, string result, string detail)
        {
            double ts = double.IsNaN(unixSeconds) || double.IsInfinity(unixSeconds) ? 0d : unixSeconds;
            return ts.ToString("0.###", CultureInfo.InvariantCulture)
                + FieldSeparator + Field(op)
                + FieldSeparator + Field(actor)
                + FieldSeparator + Field(target)
                + FieldSeparator + Field(skillId)
                + FieldSeparator + Field(result)
                + FieldSeparator + Field(detail);
        }

        /// <summary>字段消毒：null/空白 → 兜底符；换行/制表/回车 → 空格；分隔符子串 → 空格（防伪造列位）。</summary>
        public static string EscapeField(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return MissingField;
            string s = raw;
            if (s.IndexOf('\n') >= 0 || s.IndexOf('\r') >= 0 || s.IndexOf('\t') >= 0)
            {
                s = s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
            }
            if (s.IndexOf('|') >= 0)
            {
                s = s.Replace(" | ", " / ").Replace("|", " / ");
            }
            if (string.IsNullOrWhiteSpace(s)) return MissingField;
            return s;
        }

        private static string Field(string raw)
        {
            return EscapeField(raw);
        }
    }
}
