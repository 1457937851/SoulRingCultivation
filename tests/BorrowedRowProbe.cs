using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 「借行 / 真身行」真值源适配层（S 系落库波 2026-12-07）。
    ///
    /// <para><b>为什么需要</b>：S 系 72 条主动技以 <c>Sxx_A0ya</c> 形态进内置库后，CSV 旧行（<c>Sxx_A0y</c>）整批
    /// 运行时退役（<see cref="SkillBaselineRetirementRules.RetiredWuhunIds"/>）⇒ 各机制档的 <c>BorrowSkillId</c>
    /// 与真身槽绑定已改指内置库 id，而既有断言（<c>Contains("damage:")</c> / <c>DoesNotContain("stagger=")</c> 等）
    /// 读的是 <c>active_skill_defs.csv</c> 的行文本。本类把「CSV 行」与「内置库定义」压成**同一个断言面**：</para>
    /// <list type="bullet">
    /// <item>id 在 CSV 里 → 返回 CSV 行原文（零改写；<c>W10_A03</c> 豁免行仍走这条）；</item>
    /// <item>id 在内置库 → 按 CSV 同列序渲染一行等价文本（17 列，<c>payloads</c> 用 <c>kind:k=v,k=v;…</c> 同 CSV 语法）。</item>
    /// </list>
    /// <para><b>只服务测试断言，不参与运行时</b>：运行时计划表的真值源就是内置库（<c>SkillCustomPlanRegistry</c>）。
    /// 渲染保持 CSV 的键名写法（<c>k=v</c>），因此「必须不声明某参数」这类否定断言仍然可证伪 —— 若换成 JSON 文本，
    /// <c>DoesNotContain("stagger=")</c> 会在 JSON 的 <c>"stagger":"2"</c> 上**假绿**。</para>
    /// </summary>
    internal static class BorrowedRowProbe
    {
        private static readonly string[] ColumnOrder =
        {
            "skill_id", "wuhun_id", "slot", "school", "name_base", "display_desc", "template_ref", "cd",
            "spirit_cost", "spirit_drain_per_sec", "dmg_scale", "targeting", "target_params", "delivery",
            "delivery_params", "payloads", "special_handler"
        };

        private static Dictionary<string, string> s_csvRows;
        private static Dictionary<string, SkillDefV3> s_libDefs;

        /// <summary>取一行「CSV 风格」文本：CSV 原文优先，其次内置库渲染；两边都没有直接红（拼写漂移必须当场暴露）。</summary>
        public static string Text(string skillId)
        {
            Assert.False(string.IsNullOrEmpty(skillId), "借行 id 不得为空");
            EnsureLoaded();

            string csv;
            if (s_csvRows.TryGetValue(skillId.Trim(), out csv)) return csv;

            SkillDefV3 def;
            if (s_libDefs.TryGetValue(skillId.Trim(), out def)) return Render(def);

            Assert.Fail("借行 " + skillId + " 既不在 active_skill_defs.csv 也不在内置技能库（拼写漂移或漏落库）");
            return null;
        }

        /// <summary>同上，按 <c>|</c> 拆成列数组（列序与 <c>active_skill_defs.csv</c> 一致）。</summary>
        public static string[] Columns(string skillId)
        {
            return Text(skillId).Split('|');
        }

        /// <summary>该 id 是否是 empower 技（`delivery=empower`；payloads 为空，攻击载荷在 empower.attack_payload 里）。</summary>
        public static bool IsEmpower(string skillId)
        {
            SkillDefV3 def = Definition(skillId);
            return def != null && def.Delivery == SkillDelivery.Empower;
        }

        /// <summary>该 id 是否声明了 `damage` 效果块（机制借用的最低要求）。</summary>
        public static bool HasDamagePayload(string skillId)
        {
            SkillDefV3 def = Definition(skillId);
            if (def == null || def.Payloads == null) return false;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p != null && p.Kind == SkillPayloadKind.Damage) return true;
            }
            return false;
        }

        /// <summary>取内置库定义（不在库里返回 null；用于需要结构化判据的锁）。</summary>
        public static SkillDefV3 Definition(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return null;
            EnsureLoaded();
            SkillDefV3 def;
            return s_libDefs.TryGetValue(skillId.Trim(), out def) ? def : null;
        }

        /// <summary>该 id 是否在内置库（= 走「已落库」的新真值源，而非 CSV 旧行）。</summary>
        public static bool IsLibraryId(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            EnsureLoaded();
            return s_libDefs.ContainsKey(skillId.Trim());
        }

        private static string Render(SkillDefV3 def)
        {
            var sb = new StringBuilder();
            sb.Append(def.SkillId).Append('|');
            sb.Append(def.WuhunId).Append('|');
            sb.Append(def.Slot).Append('|');
            sb.Append(def.School).Append('|');
            sb.Append(def.Name).Append('|');
            sb.Append(def.DisplayDesc).Append('|');
            sb.Append(def.TemplateRef).Append('|');
            sb.Append(Fmt(def.Cd)).Append('|');
            sb.Append(Fmt(def.CostSpirit)).Append('|');
            sb.Append('0').Append('|');
            sb.Append(Fmt(def.DmgScale)).Append('|');
            sb.Append(Snake(def.Targeting.ToString())).Append('|');
            sb.Append(JoinParams(def.TargetParams)).Append('|');
            sb.Append(Snake(def.Delivery.ToString())).Append('|');
            sb.Append(JoinParams(def.DeliveryParams)).Append('|');
            sb.Append(RenderPayloads(def.Payloads)).Append('|');
            string handler = def.SpecialHandler.ToString();
            sb.Append(handler == "None" ? "" : Snake(handler));
            return sb.ToString();
        }

        private static string RenderPayloads(List<SkillDefPayloadV3> payloads)
        {
            if (payloads == null || payloads.Count == 0) return "";
            var parts = new List<string>(payloads.Count);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null) continue;
                // payload 内 params 用 `,`（与 CSV 的 `damage:scale=1,type=poison` 同形）；
                // 定义级 target_params/delivery_params 用 `;`（与 CSV 的 `radius=5;range=10` 同形）。
                parts.Add(Snake(p.Kind.ToString()) + ":" + JoinParams(p.Params, ","));
            }
            return string.Join(";", parts.ToArray());
        }

        private static string JoinParams(Dictionary<string, string> d)
        {
            return JoinParams(d, ";");
        }

        private static string JoinParams(Dictionary<string, string> d, string sep)
        {
            if (d == null || d.Count == 0) return "";
            var keys = new List<string>(d.Keys);
            keys.Sort(StringComparer.Ordinal);
            var parts = new List<string>(keys.Count);
            for (int i = 0; i < keys.Count; i++) parts.Add(keys[i] + "=" + d[keys[i]]);
            return string.Join(sep, parts.ToArray());
        }

        private static string Fmt(float v)
        {
            if (Math.Abs(v - (float)Math.Round(v)) < 0.0001f) return ((int)Math.Round(v)).ToString();
            return v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>枚举名 → CSV 写法（<c>ApplyDebuff</c> → <c>apply_debuff</c>，与四表词表同形）。</summary>
        private static string Snake(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsUpper(c))
                {
                    if (i > 0) sb.Append('_');
                    sb.Append(char.ToLowerInvariant(c));
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        // xUnit 默认并行跑不同 collection ⇒ 静态懒加载必须上锁（否则一边刚 new 空表、另一个线程就读到空字典，
        // 表现为「id 明明在库里却报找不到」的随机红）。
        private static readonly object s_gate = new object();

        private static void EnsureLoaded()
        {
            if (s_csvRows != null && s_libDefs != null) return;
            lock (s_gate)
            {
                if (s_csvRows != null && s_libDefs != null) return;
                LoadCore();
            }
        }

        private static void LoadCore()
        {
            var csvRows = new Dictionary<string, string>(StringComparer.Ordinal);
            var libDefs = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);

            string csvPath = Path.Combine(RepoRoot(), "data", "active_skill_defs.csv");
            string[] lines = File.ReadAllLines(csvPath, new UTF8Encoding(false));
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                int bar = line.IndexOf('|');
                if (bar <= 0) continue;
                csvRows[line.Substring(0, bar)] = line;
            }

            string libPath = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(libPath);
            Assert.True(loaded.Ok, "内置库载入失败：" + loaded.Status + " / " + loaded.Error);
            for (int i = 0; i < loaded.Defs.Count; i++)
            {
                SkillDefV3 def = loaded.Defs[i];
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                libDefs[def.SkillId] = def;
            }

            s_libDefs = libDefs;   // 先发库、后发 CSV：读方先查 CSV，缺了再查库，两表都非 null 才算就绪
            s_csvRows = csvRows;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        /// <summary>列名 → 列序号（供按列取值的断言用；列序单源 = 上面的 <see cref="ColumnOrder"/>）。</summary>
        public static int ColumnIndex(string column)
        {
            for (int i = 0; i < ColumnOrder.Length; i++)
            {
                if (string.Equals(ColumnOrder[i], column, StringComparison.Ordinal)) return i;
            }
            Assert.Fail("未知列名：" + column);
            return -1;
        }
    }
}
