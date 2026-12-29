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
    /// 2026-12-24 器武魂音效批：真实数据下「v4 内置库有主动定义但 active/passive CSV 无行」的基 ID 闭集（19 条）。
    /// 口径与 GateTool `DeriveV4OnlyActiveBaseIds` / dev/gen_skill_docs.py `v4_only_active_base_ids` 一致：
    /// 从 `data/skill_baseline_v4.json` 的 active 定义剥末尾连续小写变体字母，减去真实 active/passive CSV 主键。
    /// 生产侧注入点 = <see cref="FourCsvValidatorOptions.ExtraPresentationSkillIds"/>（缺省 null 时仍是旧 1:1 口径）。
    /// </summary>
    internal static class RealPresentationExtraIds
    {
        public static string[] Derive([CallerFilePath] string testFile = "")
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile) ?? ".", ".."));
            var owned = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in new[] { "active_skill_defs.csv", "passive_skill_defs.csv" })
            {
                string text = File.ReadAllText(Path.Combine(repoRoot, "data", file), Encoding.UTF8)
                    .Replace("\r\n", "\n").Replace('\r', '\n');
                foreach (string line in text.Split('\n'))
                {
                    if (line.Length == 0) continue;
                    int bar = line.IndexOf('|');
                    if (bar <= 0) continue;
                    string id = line.Substring(0, bar).Trim();
                    if (id.Length == 0 || string.Equals(id, "skill_id", StringComparison.Ordinal)) continue;
                    owned.Add(id);
                }
            }

            string v4Path = Path.Combine(repoRoot, "data", "skill_baseline_v4.json");
            Assert.True(File.Exists(v4Path), "找不到随包内置库：" + v4Path);
            SkillBaselineLoadResult r = SkillBaselineFile.Load(v4Path);
            Assert.True(r.Ok, "随包内置库必须可整份载入：" + r.Error);

            var extra = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillDefV3 def in r.Defs)
            {
                if (def.Kind != SkillDefKind.Active) continue;
                // 口径与表现表查询同源：候选键末位 = 剥变体后缀基 id；SHARED_* 无后缀时单元素就是自己。
                IReadOnlyList<string> keys = SkillIdFormat.PresentationKeyCandidates(def.SkillId);
                if (keys.Count == 0) continue;
                string baseId = keys[keys.Count - 1];
                if (baseId.Length == 0 || owned.Contains(baseId)) continue;
                extra.Add(baseId);
            }
            var list = new List<string>(extra);
            list.Sort(StringComparer.Ordinal);
            return list.ToArray();
        }
    }
}
