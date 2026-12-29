using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // D-38 + D-39 文案批锁族（C1 部分，L1–L10/L13；L11 属 C2、L12 不进 xUnit）。
    //
    //   背景：工坊 lint/提示文案直接露 wire 裸键名（54 条 / 47 键）⇒ 出口统一替换为「中文标签（wire）」。
    //   四类口径：
    //     ① 替换器行为（幂等 / zh 门 / 黑名单 / 只翻有标签的多词键与点号路径 / 词边界）；
    //     ② 标签映射现状（**运行期 ParamKey** 逐键判 47 键 ⇒ 38 有标签 / 9 缺口，禁照抄摸底脚本）；
    //     ③ 接线安全（替换早于测高；描述出口只改显示副本，绝不回写 def）；
    //     ④ 与 D-40 通知的幂等兼容（逐字不变）。
    //
    //   仅 L2 写 L.UseEnglish ⇒ 本类挂 [Collection("StaticRuntimeState")]（FACT 锁①口径），用完还原。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class D38D39TextLabelLockTests
    {
        /// <summary>剥掉全部「（…）」括注组（用于判定「裸键」残留）。</summary>
        private static readonly Regex ParenGroups = new Regex("（[^（）]*）");

        // ---------------- L1 幂等 ----------------

        [Fact]
        public void Localize_IsIdempotent()
        {
            string[] samples =
            {
                "既没写 passive_effects 也没配 passive_link：两条通道都进不去",
                "给 max_duration 一个时限，或加 drain_per_sec 持续消耗",
                "把 finisher_window.cost 提到 ≥3",
                "既没写 被动效果（passive_effects）也没配 被动联动（passive_link）",   // 已是标注形态
            };
            for (int i = 0; i < samples.Length; i++)
            {
                string once = SkillForgeFieldLabels.LocalizeWireKeys(samples[i]);
                string twice = SkillForgeFieldLabels.LocalizeWireKeys(once);
                Assert.Equal(once, twice);
            }

            // 二次不得出现重复括注：同一键的「（wire）」只应出现一次
            string twiceSample = SkillForgeFieldLabels.LocalizeWireKeys(
                SkillForgeFieldLabels.LocalizeWireKeys("passive_effects 与 max_duration"));
            Assert.Equal(1, CountOf(twiceSample, "（passive_effects）"));
            Assert.Equal(1, CountOf(twiceSample, "（max_duration）"));
        }

        // ---------------- L2 zh 门（英文面零改动） ----------------

        [Fact]
        public void Localize_SkipsWhenEnglish()
        {
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = true;
                const string raw = "既没写 passive_effects 也没配 passive_link";
                Assert.Equal(raw, SkillForgeFieldLabels.LocalizeWireKeys(raw));
                Assert.Equal("hp_pct", SkillForgeFieldLabels.LocalizeWireKeys("hp_pct"));
            }
            finally
            {
                L.UseEnglish = orig;
            }
        }

        // ---------------- L3 黑名单 ----------------

        [Theory]
        [InlineData("m_ranged")]
        [InlineData("w06_poison")]
        [InlineData("dd_custom_skill_2")]
        [InlineData("skill_id")]
        [InlineData("W03_A05a")]
        public void Localize_Blacklist_Untouched(string token)
        {
            Assert.Equal(token, SkillForgeFieldLabels.LocalizeWireKeys(token));
            // 嵌在句子里同样不改
            string sentence = "示例（" + token + "）与 " + token + " 两处都保持原样";
            Assert.Equal(sentence, SkillForgeFieldLabels.LocalizeWireKeys(sentence));
        }

        // ---------------- L4 只翻「有标签的多词键」 ----------------

        [Fact]
        public void Localize_OnlyLabeledKeys()
        {
            // 有标签 ⇒ 「标签（wire）」
            Assert.Equal("被动效果（passive_effects）", SkillForgeFieldLabels.LocalizeWireKeys("passive_effects"));
            Assert.Equal("最长维持（max_duration）", SkillForgeFieldLabels.LocalizeWireKeys("max_duration"));
            Assert.Equal("攻击载荷（attack_payload）", SkillForgeFieldLabels.LocalizeWireKeys("attack_payload"));

            // 无标签 ⇒ 原样（夹具：two_handed 是有意无标签的流派值；zz_no_label_key 是真未知键）
            Assert.Equal("two_handed", SkillForgeFieldLabels.LocalizeWireKeys("two_handed"));
            Assert.Equal("zz_no_label_key", SkillForgeFieldLabels.LocalizeWireKeys("zz_no_label_key"));

            // 单字键一律不替换（Q-2 裁：同名跨域会串义）
            Assert.Equal("ratio", SkillForgeFieldLabels.LocalizeWireKeys("ratio"));
            Assert.Equal("enabled", SkillForgeFieldLabels.LocalizeWireKeys("enabled"));
            Assert.Equal("empower", SkillForgeFieldLabels.LocalizeWireKeys("empower"));
            Assert.Equal("duration", SkillForgeFieldLabels.LocalizeWireKeys("duration"));
        }

        // ---------------- L4b 点号路径整串（§3.2-2a） ----------------

        [Fact]
        public void Localize_DottedPath_UsesWholePathLabel()
        {
            // Field() 有点号整串标签 ⇒ 整串替换（不是只换 head 留「.cost」残尾）
            Assert.Equal("预算代价（finisher_window.cost）", SkillForgeFieldLabels.LocalizeWireKeys("finisher_window.cost"));
            // 点号整串无标签 ⇒ 首段单字（empower）原样，尾段按普通多词键处理
            Assert.Equal("empower.攻击载荷（attack_payload）", SkillForgeFieldLabels.LocalizeWireKeys("empower.attack_payload"));
        }

        // ---------------- L5 词边界（不得误伤子串） ----------------

        [Theory]
        [InlineData("damage_pct_extra")]
        [InlineData("hp_pct2")]
        [InlineData("passive_effects_x")]
        public void Localize_WordBoundary(string token)
        {
            Assert.Equal(token, SkillForgeFieldLabels.LocalizeWireKeys(token));
            Assert.Equal("前缀" + token + "后缀", SkillForgeFieldLabels.LocalizeWireKeys("前缀" + token + "后缀"));
        }

        // ---------------- L6 54 条中文文案扫描：残留裸键闭集 ----------------

        [Fact]
        public void Localize_AllLocalizationZhTexts_HaveNoBareKeysExceptAllowlist()
        {
            // 允许残留（替换后仍以裸键出现的**闭集**）：黑名单 2 + two_handed（枚举值，有意不补标签）
            var allow = new HashSet<string>(StringComparer.Ordinal) { "m_ranged", "w06_poison", "two_handed" };

            var entry = new Regex("\\{\\s*\"([^\"]+)\",\\s*new\\[\\]\\s*\\{\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            var token = new Regex("\\b[a-z][a-z0-9]*(?:_[a-z0-9]+)+\\b");

            int entries = 0;
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var residual = new List<string>();
            foreach (string line in ReadSource("src/Core/Localization.cs").Split('\n'))
            {
                Match m = entry.Match(line);
                if (!m.Success) continue;
                string zh = m.Groups[2].Value;
                MatchCollection hit = token.Matches(zh);
                if (hit.Count == 0) continue;
                entries++;
                for (int i = 0; i < hit.Count; i++) keys.Add(hit[i].Value);

                string localized = SkillForgeFieldLabels.LocalizeWireKeys(zh);
                // 残留裸键 = 出现在**括注之外**的键（「标签（wire）」里的 wire 属正常产出；点号路径 a.b 里的 b 同理）
                string bare = ParenGroups.Replace(localized, "");
                for (int i = 0; i < hit.Count; i++)
                {
                    string k = hit[i].Value;
                    if (allow.Contains(k)) continue;
                    if (!bare.Contains(k)) continue;
                    residual.Add(m.Groups[1].Value + ":" + k);
                }
            }

            // [规格同步 · 2026-12-25 off_cd_ratio 已废弃标] forge_toggle_note 补提 off_cd_ratio（已废弃）文案 ⇒ 带键文案条数 54→55。
            Assert.Equal(55, entries);   // 扫描口径自锁：文案增删/键名改动时提示回审
            Assert.Equal(47, keys.Count);
            Assert.True(residual.Count == 0, "仍有裸键未替换：" + string.Join(", ", residual));
        }

        // ---------------- L7 标签覆盖：运行期 ParamKey 逐键判 47 键 ----------------

        [Fact]
        public void LabelAudit_ThirtyEightHaveLabels_NineGaps()
        {
            // 🔴 一律走**运行期 ParamKey**（B-1）：禁照抄摸底脚本（脚本 raw 37/10，不解析函数间接）
            string[] gaps = { "m_ranged", "two_handed", "w06_poison" };
            var gapSet = new HashSet<string>(gaps, StringComparer.Ordinal);
            Assert.Equal(3, gapSet.Count);

            List<string> keys = WireKeysFromLocalization();
            Assert.Equal(47, keys.Count);

            // 实测订正（施工轮）：47 键横跨两域——ParamKey 单表只覆盖 21，另 17 在 Field（字段/块名）。
            // ⇒ 运行期口径 = WireLabel（ParamKey → Field 回落）；两表单查都会漏域。
            var actualGaps = new List<string>();
            int labeled = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                string label = SkillForgeFieldLabels.WireLabel(keys[i]);
                if (string.Equals(label, keys[i], StringComparison.Ordinal)) actualGaps.Add(keys[i]);
                else labeled++;
            }

            // 实测定稿（施工轮，2026-12-14）：运行期**六源链**（ParamKey → Field → PayloadKind → EnumValue 域序
            // → meta 枚举 → meta 字段）能把 47 键里的 **44** 个解析成中文，残留恰 3 个 = 黑名单 2 + Q-5 豁免 1。
            // 与 spec §2 的 38/9 差异：那份统计来自**源码字面扫描**（只认 switch 字面量/常量），漏了
            // PayloadKind / meta 表 / EnumValue 函数族三类间接；以本锁的运行期口径为准（更宽且不臆造）。
            Assert.Equal(44, labeled);
            Assert.Equal(3, actualGaps.Count);
            for (int i = 0; i < actualGaps.Count; i++)
            {
                Assert.True(gapSet.Contains(actualGaps[i]), "新增/变动的缺口键：" + actualGaps[i]);
            }
            foreach (string g in gapSet) Assert.Contains(g, actualGaps);
        }

        // ---------------- L8 缺口处置显式化 ----------------

        [Fact]
        public void GapKeys_Disposition_IsExplicit()
        {
            // 5 个 fallthrough：裸键标签必须与 Field 的点号标签逐字一致（防两处漂移）
            string[][] pairs =
            {
                new[] { "immune_at", "control_dr.immune_at" },
                new[] { "max_duration", "toggle.max_duration" },
                new[] { "min_on", "toggle.min_on" },
                new[] { "off_cd_ratio", "toggle.off_cd_ratio" },
                new[] { "skill_types", "weapon_filter.skill_types" },
            };
            for (int i = 0; i < pairs.Length; i++)
            {
                string bare = SkillForgeFieldLabels.WireLabel(pairs[i][0]);
                Assert.NotEqual(pairs[i][0], bare);
                Assert.Equal(SkillForgeFieldLabels.Field(pairs[i][1]), bare);
            }

            // attack_payload 补了新标签（Q-3 命名「攻击载荷」）
            Assert.Equal("攻击载荷", SkillForgeFieldLabels.WireLabel("attack_payload"));

            // two_handed 有意无标签（:563 是流派标签枚举值列举，补标签会把值改标签）
            Assert.Equal("two_handed", SkillForgeFieldLabels.WireLabel("two_handed"));

            // 黑名单两键无标签
            Assert.Equal("m_ranged", SkillForgeFieldLabels.WireLabel("m_ranged"));
            Assert.Equal("w06_poison", SkillForgeFieldLabels.WireLabel("w06_poison"));

            // 六源链新增解析的键（逐字冻结，防标签漂移/丢源）
            Assert.StartsWith("发射投射物", SkillForgeFieldLabels.WireLabel("launch_projectile")); // S5a 恢复后为活标签「发射投射物」
            Assert.Equal("增益", SkillForgeFieldLabels.WireLabel("apply_buff"));
            Assert.Equal("引导扣什么", SkillForgeFieldLabels.WireLabel("drain_resource"));
            Assert.Equal("仅弓", SkillForgeFieldLabels.WireLabel("bow_only"));
            Assert.Equal("仅近战", SkillForgeFieldLabels.WireLabel("melee_only"));
            Assert.Equal("真身链接", SkillForgeFieldLabels.WireLabel("true_body_link"));
            Assert.Equal("命中后", SkillForgeFieldLabels.WireLabel("on_hit"));
            Assert.Equal("血量低于阈值", SkillForgeFieldLabels.WireLabel("hp_below"));
        }

        // ---------------- L9 接线顺序：替换早于测高 ----------------

        [Fact]
        public void Outlets_LocalizeBeforeHeight()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");

            Assert.Contains("SkillForgeFieldLabels.LocalizeWireKeys", panel);   // 私有封装单源

            AssertBefore(panel, "private static void BuildHintRow", "LocalizeForDisplay(", "ApplyHintRowHeight(");
            AssertBefore(panel, "private static void BuildWarnHintRow", "LocalizeForDisplay(", "ApplyHintRowHeight(");
            AssertBefore(panel, "private static void SetLintText", "LocalizeForDisplay(", "s_lintText.text =");
        }

        // ---------------- L10 描述出口只改显示副本 ----------------

        [Fact]
        public void DisplayDesc_NeverWritesBack()
        {
            string desc = ReadSource("src/Core/SkillForgeDescription.cs");
            Assert.DoesNotContain("LocalizeWireKeys(", SliceOf(desc, "public static bool RefreshIfAuto"));
            Assert.DoesNotContain("LocalizeWireKeys(", SliceOf(desc, "public static string Resolve"));
            Assert.DoesNotContain("LocalizeWireKeys(", SliceOf(desc, "public static string Generate"));
        }

        // ---------------- L13 D-40 通知逐字不变（幂等承接口） ----------------

        [Fact]
        public void D40_NoticeUnchanged()
        {
            string notice = SkillForgeEditing.SweptConditionKeysNotice(new[] { "hp_pct" });
            Assert.Equal("已清空 1 个不再生效的条件键：生命比例（hp_pct）（可撤销）", notice);
            Assert.Equal(notice, SkillForgeFieldLabels.LocalizeWireKeys(notice));
        }

        // ---------------- 工具 ----------------

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static void AssertBefore(string source, string methodMarker, string first, string second)
        {
            int m = source.IndexOf(methodMarker, StringComparison.Ordinal);
            Assert.True(m >= 0, "找不到方法：" + methodMarker);
            int a = source.IndexOf(first, m, StringComparison.Ordinal);
            int b = source.IndexOf(second, m, StringComparison.Ordinal);
            Assert.True(a > m, methodMarker + " 缺 " + first);
            Assert.True(b > m, methodMarker + " 缺 " + second);
            Assert.True(a < b, methodMarker + "：" + first + " 必须早于 " + second);
        }

        /// <summary>取某个公共方法体（从 marker 到下一个「public static」或文件尾）。</summary>
        private static string SliceOf(string source, string marker)
        {
            int start = source.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到：" + marker);
            int next = source.IndexOf("public static ", start + marker.Length, StringComparison.Ordinal);
            if (next < 0) next = source.Length;
            return source.Substring(start, next - start);
        }

        private static List<string> WireKeysFromLocalization()
        {
            var entry = new Regex("\\{\\s*\"([^\"]+)\",\\s*new\\[\\]\\s*\\{\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            var token = new Regex("\\b[a-z][a-z0-9]*(?:_[a-z0-9]+)+\\b");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (string line in ReadSource("src/Core/Localization.cs").Split('\n'))
            {
                Match m = entry.Match(line);
                if (!m.Success) continue;
                MatchCollection hit = token.Matches(m.Groups[2].Value);
                for (int i = 0; i < hit.Count; i++) keys.Add(hit[i].Value);
            }
            var list = new List<string>(keys);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
