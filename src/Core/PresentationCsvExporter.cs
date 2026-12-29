using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-03b CSV 回流导出器（纯核心，零 IO）。
    //
    // 把「演出覆盖层」（存档内 dd_pres_overlay）显式回流成 data/skill_presentation.csv 的新内容：
    // 生成行差异预览 → 人工确认写盘 → 提示跑 dev/check.ps1。这是显式人工动作，写盘后四表指纹变化，
    // 朋友需换整包（覆盖层本身只影响本机存档，不发包）。
    //
    // 只更新真源表里已存在的 skill_id 行；真源表里没有的（如 CUST_ 自定义技）会被跳过并在 skipped 里
    // 返回 —— 因为 FourCsvValidator 要求表现行与主被动表 1:1，擅自新增会造孤儿行、卡 check.ps1。
    // ============================================================================================

    /// <summary>一条回流差异（1-based 行号 + 旧行 + 新行）。</summary>
    public sealed class PresentationCsvChange
    {
        public int Line;
        public string SkillId = "";
        public string OldLine = "";
        public string NewLine = "";
    }

    public static class PresentationCsvExporter
    {

        /// <summary>
        /// 单行序列化：字段 trim + 校验（`|` 与换行不可入列，本 CSV 方言无转义）；浮点恒 2 位小数不变式。
        /// 合法返回 true，非法返回 false 且 error 给出行号无关的人话。
        /// </summary>
        public static bool FormatRow(SkillPresentationRowV2 row, out string line, out string error)
        {
            line = null;
            error = null;
            if (row == null) { error = "行为空"; return false; }

            string skillId = row.SkillId == null ? "" : row.SkillId.Trim();
            if (skillId.Length == 0) { error = "skill_id 为空"; return false; }

            string[] strFields =
            {
                skillId,
                row.AnimSpec == null ? "" : row.AnimSpec.Trim(),
                row.EffectText == null ? "" : row.EffectText.Trim(),
                row.SoundKey == null ? "" : row.SoundKey.Trim(),
                row.VfxPreset == null ? "" : row.VfxPreset.Trim(),
                row.VfxColor == null ? "" : row.VfxColor.Trim()
            };
            for (int i = 0; i < strFields.Length; i++)
            {
                string f = strFields[i];
                if (f.IndexOf('|') >= 0) { error = "字段含列分隔符 `|`，本 CSV 方言无法表示（字段：" + f + "）"; return false; }
                if (f.IndexOf('\r') >= 0 || f.IndexOf('\n') >= 0) { error = "字段含换行符，本 CSV 方言无法表示（字段：" + f + "）"; return false; }
            }

            line = strFields[0] + "|" + strFields[1] + "|" + strFields[2] + "|" + strFields[3]
                + "|" + Fmt(row.Volume) + "|" + Fmt(row.Pitch) + "|" + strFields[4] + "|" + strFields[5] + "|" + Fmt(row.VfxScale);
            return true;
        }

        /// <summary>
        /// 把覆盖层套到 CSV 文本上（只更新已存在的 skill_id 行），返回新文本 + 差异清单 + 被跳过的 skill_id。
        /// 覆盖层是 additive：每字段按 Has* 独立决定是否覆盖，未覆盖字段保持原行不变；effect_text 永不在覆盖层内。
        /// </summary>
        public static string ApplyOverlays(
            string csvText,
            IReadOnlyList<PresentationOverlayEntry> entries,
            out List<PresentationCsvChange> changes,
            out List<string> skippedSkillIds,
            out string error)
        {
            changes = new List<PresentationCsvChange>();
            skippedSkillIds = new List<string>();
            error = null;

            if (string.IsNullOrEmpty(csvText)) { error = "CSV 文本为空"; return null; }

            var parseErrors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePresentationCsv(csvText, "skill_presentation.csv", parseErrors);
            if (parseErrors.Count > 0) { error = parseErrors[0]; return null; }

            string[] lines = csvText.Split('\n');

            // skill_id（口径归一）→ 行记录
            var rowByKey = new Dictionary<string, SkillPresentationRowV2>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                string key = SkillIdFormat.Normalize(r.SkillId);
                if (key.Length == 0) key = r.SkillId.Trim();
                if (key.Length > 0 && !rowByKey.ContainsKey(key)) rowByKey[key] = r;
            }

            // 逐条目：命中 → 生成新行；未命中 → 跳过
            var replaceByLine = new Dictionary<int, string>();
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    if (e == null || string.IsNullOrEmpty(e.SkillId) || e.IsEmpty) continue;
                    string key = SkillIdFormat.Normalize(e.SkillId);
                    if (key.Length == 0) key = e.SkillId.Trim();
                    SkillPresentationRowV2 baseline;
                    if (!rowByKey.TryGetValue(key, out baseline))
                    {
                        skippedSkillIds.Add(e.SkillId);
                        continue;
                    }

                    var effective = PresentationOverlay.Apply(baseline.SkillId, baseline, PresentationOverlay.Encode(new[] { e }));
                    string newLine;
                    string rowError;
                    if (!FormatRow(effective, out newLine, out rowError)) { error = rowError; return null; }

                    int lineIndex = baseline.Line - 1;
                    if (lineIndex < 0 || lineIndex >= lines.Length) { error = "行号越界：" + baseline.Line.ToString(CultureInfo.InvariantCulture); return null; }
                    string oldLine = lines[lineIndex];
                    if (!string.Equals(oldLine, newLine, StringComparison.Ordinal))
                    {
                        replaceByLine[lineIndex] = newLine;
                        changes.Add(new PresentationCsvChange { Line = baseline.Line, SkillId = baseline.SkillId, OldLine = oldLine, NewLine = newLine });
                    }
                }
            }

            if (replaceByLine.Count == 0) return csvText;

            var sb = new System.Text.StringBuilder(csvText.Length + 64);
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) sb.Append('\n');
                string repl;
                if (replaceByLine.TryGetValue(i, out repl)) sb.Append(repl);
                else sb.Append(lines[i]);
            }
            return sb.ToString();
        }

        /// <summary>回流幂等性：对同一文本套同一覆盖层两次，结果与一次一致。</summary>
        public static bool IsIdempotent(string csvText, IReadOnlyList<PresentationOverlayEntry> entries)
        {
            List<PresentationCsvChange> c1, c2;
            List<string> s1, s2;
            string e1, e2;
            string once = ApplyOverlays(csvText, entries, out c1, out s1, out e1);
            if (once == null) return false;
            string twice = ApplyOverlays(once, entries, out c2, out s2, out e2);
            return twice != null && string.Equals(once, twice, StringComparison.Ordinal);
        }

        private static string Fmt(float v)
        {
            return v.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }
}
