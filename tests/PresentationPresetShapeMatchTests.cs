using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 2026-12-22 尘拍板「全主动技能 vfx_preset 按实际形状统一重配」的离线回退锁：
    /// 读 `data/skill_presentation.csv` + `data/skill_baseline_v4.json`（原始 JSON，因为 v4 的 `payloads[].kind == "dash"`
    /// 在 Forge→v3 适配后会变成 delivery=dash_move，不能靠 v3 模型判 dash 例外），逐条验证
    /// 「表现行 vfx_preset 的形状 == v4 主动技能实际形状」：
    /// <code>
    ///   targeting ∈ {enemy_circle_self, enemy_circle_point, world_terrain} → nova
    ///   targeting == enemy_line                                            → line
    ///   targeting ∈ {enemy_cone, enemy_front_single}                       → cone
    ///   targeting == self：payloads 有 kind=="dash" → line；其余 → support
    /// </code>
    /// 行 key 解析与运行时同序：直查 skill_id → <see cref="SkillIdFormat.StripVariantSuffix"/> → 无行（跳过）。
    /// 唯一冲突行 `W05_A02`（W05_A02a self / W05_A02b enemy_front_single 共用同一表现行）取 `cone`：
    /// b 是 instant 真出闪；a 是 persistent_zone 自身开关域，`ShouldDrawCone(key, Self)=false` 自然不画。
    /// 被动 504 行不在重配集内（原值不动）。
    /// </summary>
    public sealed class PresentationPresetShapeMatchTests
    {
        private const int ExpectedActiveSkills = 578;
        private const int ExpectedTouchedRows = 511;
        private const int ExpectedNoRowSkills = 0;
        private const int ExpectedDashSelfSkills = 11;
        private const int ExpectedSharedSkills = 6;
        private const string ConflictRow = "W05_A02";
        private const string ConflictResolvedPreset = "cone";

        /// <summary>
        /// 【2026-12-24 器武魂音效批】6 条 `SHARED_*` 共享定义新增表现行后，预设取 **v4 def 自带值**（不套下面的形状重配规则）：
        /// WARCRY=seal / HASTE=support / BLINK=dash / CASTLE=shield / CLEANSE=heal / TAUNT=cone。逐条钉死（写串即红）。
        /// </summary>
        private static readonly Dictionary<string, string> SharedPresets = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "SHARED_WARCRY", "seal" },
            { "SHARED_HASTE", "support" },
            { "SHARED_BLINK", "dash" },
            { "SHARED_CASTLE", "shield" },
            { "SHARED_CLEANSE", "heal" },
            { "SHARED_TAUNT", "cone" }
        };

        private sealed class V4Skill
        {
            public string Id;
            public string Type;
            public string Targeting;
            public bool HasDashPayload;
            public string Preset;
        }

        [Fact]
        public void EveryActiveSkill_ResolvedRowPreset_MatchesV4ShapeRule()
        {
            Dictionary<string, string> rows = LoadPresentationPresets();
            List<V4Skill> skills = LoadV4Skills();
            Assert.Equal(1028, rows.Count);

            var expectedByRow = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var conflictedRows = new List<string>();
            var missing = new List<string>();
            int active = 0;
            int dashSelf = 0;
            int shared = 0;
            foreach (V4Skill s in skills)
            {
                if (!string.Equals(s.Type, "active", StringComparison.Ordinal)) continue;
                active++;
                string key = ResolveRowKey(s.Id, rows);
                if (key == null) { missing.Add(s.Id); continue; }
                string expected;
                if (s.Id.StartsWith("SHARED_", StringComparison.Ordinal))
                {
                    // 6 条共享哨兵预设取 v4 自带值；不参与形状重配公式。
                    shared++;
                    Assert.True(SharedPresets.TryGetValue(s.Id, out expected), "未登记的 SHARED 哨兵：" + s.Id);
                    Assert.Equal(expected, s.Preset);
                }
                else
                {
                    expected = ExpectedPreset(s);
                    if (expected == "line" && s.Targeting == "self" && s.HasDashPayload) dashSelf++;
                }
                List<string> list;
                if (!expectedByRow.TryGetValue(key, out list))
                {
                    list = new List<string>();
                    expectedByRow[key] = list;
                }
                if (!list.Contains(expected)) list.Add(expected);
            }

            Assert.Equal(ExpectedActiveSkills, active);
            // 器武魂音效批后 578 条 active 全部能命中表现行（旧无行数 31 → 0）
            Assert.Equal(ExpectedNoRowSkills, missing.Count == 0 ? 0 : 1);
            Assert.Empty(missing);
            Assert.Equal(ExpectedTouchedRows, expectedByRow.Count);
            Assert.Equal(ExpectedDashSelfSkills, dashSelf);
            Assert.Equal(ExpectedSharedSkills, shared);

            var errors = new List<string>();
            var distribution = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, List<string>> kv in expectedByRow)
            {
                string actual = rows[kv.Key];
                string expect;
                if (kv.Value.Count == 1)
                {
                    expect = kv.Value[0];
                }
                else
                {
                    // 多形状共用同一表现行 = 冲突；只允许登记过的 W05_A02，且必须就是约定的 cone。
                    conflictedRows.Add(kv.Key);
                    if (!string.Equals(kv.Key, ConflictRow, StringComparison.Ordinal)) continue;
                    expect = ConflictResolvedPreset;
                }
                if (!string.Equals(actual, expect, StringComparison.Ordinal))
                {
                    errors.Add(kv.Key + ": 实际=" + actual + " 期望=" + expect + "（技能期望集=" + string.Join("/", kv.Value) + "）");
                }
                if (!distribution.ContainsKey(actual)) distribution[actual] = 0;
                distribution[actual]++;
            }

            conflictedRows.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { ConflictRow }, conflictedRows.ToArray());
            Assert.True(errors.Count == 0, "vfx_preset 与 v4 实际形状不符：\n" + string.Join("\n", errors));
            Assert.Equal(282, distribution["support"]);
            Assert.Equal(164, distribution["nova"]);
            Assert.Equal(48, distribution["line"]);
            Assert.Equal(13, distribution["cone"]);
            // 6 条 SHARED_* 的非四形状值（v4 自带）：seal / dash / shield / heal 各 1（support/cone 已计入上面）
            Assert.Equal(1, distribution["seal"]);
            Assert.Equal(1, distribution["dash"]);
            Assert.Equal(1, distribution["shield"]);
            Assert.Equal(1, distribution["heal"]);
            int total = 0;
            foreach (int n in distribution.Values) total += n;
            Assert.Equal(ExpectedTouchedRows, total);
            Assert.Equal(8, distribution.Count);
        }

        [Fact]
        public void ConePresetRows_OnlyBelongToEnemyConeOrEnemyFrontSingleSkills()
        {
            Dictionary<string, string> rows = LoadPresentationPresets();
            List<V4Skill> skills = LoadV4Skills();

            // 只看被 v4 主动技能实际命中的表现行（511 行）；13 个孤儿旧主动行（如 W18_A06 盾冲，v4 无此槽）不在重配集内。
            var claimed = new HashSet<string>(StringComparer.Ordinal);
            foreach (V4Skill s in skills)
            {
                if (!string.Equals(s.Type, "active", StringComparison.Ordinal)) continue;
                string k = ResolveRowKey(s.Id, rows);
                if (k != null) claimed.Add(k);
            }
            Assert.Equal(ExpectedTouchedRows, claimed.Count);

            var coneRows = new HashSet<string>(StringComparer.Ordinal);
            foreach (string k in claimed)
            {
                if (string.Equals(rows[k], "cone", StringComparison.Ordinal)) coneRows.Add(k);
            }
            Assert.Equal(13, coneRows.Count);
            // 孤儿行 W18_A06 保留旧值 cone（不在重配集内，不参与本判据）——显式登记防误伤。
            Assert.Equal("cone", rows["W18_A06"]);
            // SHARED_TAUNT（enemy_circle_self）也取 cone（v4 自带预设，不套形状重配公式）。
            Assert.Contains("SHARED_TAUNT", coneRows);

            var offenders = new List<string>();
            var matched = new HashSet<string>(StringComparer.Ordinal);
            foreach (V4Skill s in skills)
            {
                if (!string.Equals(s.Type, "active", StringComparison.Ordinal)) continue;
                string key = ResolveRowKey(s.Id, rows);
                if (key == null || !coneRows.Contains(key)) continue;
                matched.Add(key);
                // 6 条共享哨兵用 v4 自带预设（SHARED_TAUNT=cone），不参与形状重配的 cone 归属判据。
                if (s.Id.StartsWith("SHARED_", StringComparison.Ordinal)) continue;
                // 已登记的唯一冲突行 W05_A02：W05_A02a(self) 与 W05_A02b(enemy_front_single) 共用该行；
                // 行值取 cone（服务 b）；a 是 persistent_zone 自身开关域，运行期 ShouldDrawCone(key, Self)=false 不画锥闪。
                if (string.Equals(key, ConflictRow, StringComparison.Ordinal)) continue;
                if (s.Targeting != "enemy_cone" && s.Targeting != "enemy_front_single")
                    offenders.Add(s.Id + "(" + s.Targeting + ")→" + key);
            }
            Assert.True(offenders.Count == 0, "cone 行被非正面技能占用：" + string.Join(" / ", offenders));
            // 每一条 cone 行都必须被至少一条 enemy_front_single 技能命中（现役 enemy_cone 0 条）。
            Assert.Equal(coneRows.Count, matched.Count);
        }

        [Fact]
        public void PassiveRows_AreDisjointFromRemappedActiveRows()
        {
            Dictionary<string, string> rows = LoadPresentationPresets();
            List<V4Skill> skills = LoadV4Skills();
            var activeRows = new HashSet<string>(StringComparer.Ordinal);
            var passiveRows = new HashSet<string>(StringComparer.Ordinal);
            foreach (V4Skill s in skills)
            {
                string key = ResolveRowKey(s.Id, rows);
                if (key == null) continue;
                if (string.Equals(s.Type, "active", StringComparison.Ordinal)) activeRows.Add(key);
                else passiveRows.Add(key);
            }
            Assert.Equal(504, passiveRows.Count);
            var overlap = new List<string>();
            foreach (string k in activeRows)
            {
                if (passiveRows.Contains(k)) overlap.Add(k);
            }
            Assert.Empty(overlap);
            // 被动行保持旧词表值（不在重配的 4 个形状词内即证明未被动过；被动原本就含 shield/heal/burst 等旧值）。
            int oldStyle = 0;
            foreach (string key in passiveRows)
            {
                string v = rows[key];
                if (v != "nova" && v != "line" && v != "cone" && v != "support") oldStyle++;
            }
            Assert.True(oldStyle > 0, "被动表现行的 vfx_preset 疑似被重配波及");
        }

        // ============================================================================================
        // 规则与数据读取
        // ============================================================================================

        private static string ExpectedPreset(V4Skill s)
        {
            switch (s.Targeting)
            {
                case "enemy_circle_self":
                case "enemy_circle_point":
                case "world_terrain":
                    return "nova";
                case "enemy_line":
                    return "line";
                case "enemy_cone":
                case "enemy_front_single":
                    return "cone";
                case "self":
                    return s.HasDashPayload ? "line" : "support";
            }
            Assert.Fail("未覆盖 targeting：" + s.Targeting + "（" + s.Id + "）");
            return "";
        }

        private static string ResolveRowKey(string skillId, Dictionary<string, string> rows)
        {
            if (rows.ContainsKey(skillId)) return skillId;
            string stripped = SkillIdFormat.StripVariantSuffix(skillId);
            if (stripped.Length > 0 && rows.ContainsKey(stripped)) return stripped;
            return null;
        }

        private static Dictionary<string, string> LoadPresentationPresets()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_presentation.csv");
            Assert.True(File.Exists(path), "缺少表现表：" + path);
            string[] lines = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n").Split('\n');
            string[] header = lines[0].Split('|');
            int idIdx = Array.IndexOf(header, "skill_id");
            int presetIdx = Array.IndexOf(header, "vfx_preset");
            Assert.True(idIdx >= 0 && presetIdx >= 0, "表现表表头缺列");
            var rows = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                string[] cols = lines[i].Split('|');
                Assert.Equal(9, cols.Length);
                Assert.True(rows.TryAdd(cols[idIdx], cols[presetIdx]), "表现表 skill_id 重复：" + cols[idIdx]);
            }
            return rows;
        }

        private static List<V4Skill> LoadV4Skills()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json");
            Assert.True(File.Exists(path), "缺少内置库：" + path);
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var list = new List<V4Skill>();
            foreach (JsonElement el in doc.RootElement.GetProperty("skills").EnumerateArray())
            {
                var s = new V4Skill
                {
                    Id = el.GetProperty("skill_id").GetString(),
                    Type = el.GetProperty("type").GetString(),
                    Targeting = el.TryGetProperty("targeting", out JsonElement tg) && tg.ValueKind == JsonValueKind.String ? tg.GetString() : "",
                    Preset = el.TryGetProperty("vfx_preset", out JsonElement vp) && vp.ValueKind == JsonValueKind.String ? vp.GetString() : "",
                };
                if (el.TryGetProperty("payloads", out JsonElement payloads) && payloads.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement p in payloads.EnumerateArray())
                    {
                        if (p.TryGetProperty("kind", out JsonElement k) && k.ValueKind == JsonValueKind.String
                            && string.Equals(k.GetString(), "dash", StringComparison.Ordinal))
                        {
                            s.HasDashPayload = true;
                            break;
                        }
                    }
                }
                list.Add(s);
            }
            // [2026-12-25 条件型被动扩充批] 1082 → 1562（+480 条 v4-only 条件被动；本类判据只遍历 active / 命中表现行的被动，故不受影响）
            Assert.Equal(1562, list.Count);
            return list;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
