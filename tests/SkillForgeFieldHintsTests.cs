using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 基础卡文案批（2026-12-21 · FINAL-copy-spec §2）：逐字段大白话提示单源 + 两条消费通路（共享控件行 / meta 行）。
    /// <para>面板渲染进不了 xUnit ⇒ 双保险：① 文案全在 Core 且 src 全树只出现一次；② 面板源码挂点字面锁。</para>
    /// </summary>
    public sealed class SkillForgeFieldHintsTests
    {
        [Fact]
        public void Hints_AllNonEmptyDistinct_AndExpectedCount()
        {
            // 基础卡文案批补漏（随机元素提示）：21 → 22（按新口径同步，不是放宽）
            Assert.Equal(22, SkillForgeFieldHints.All.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < SkillForgeFieldHints.All.Count; i++)
            {
                string text = SkillForgeFieldHints.All[i];
                Assert.False(string.IsNullOrEmpty(text), "第 " + (i + 1) + " 条提示为空");
                Assert.True(seen.Add(text), "重复的提示文案：" + text);
            }
        }

        [Fact]
        public void Hints_TextAppearsExactlyOnceInWholeSourceTree()
        {
            string[] files = SourceFiles();
            for (int i = 0; i < SkillForgeFieldHints.All.Count; i++)
            {
                string text = SkillForgeFieldHints.All[i];
                int hits = 0;
                string where = "";
                for (int f = 0; f < files.Length; f++)
                {
                    int n = CountOf(File.ReadAllText(files[f]), text);
                    if (n == 0) continue;
                    hits += n;
                    where += Path.GetFileName(files[f]) + "×" + n + " ";
                }
                Assert.Equal(1, hits);
                Assert.Contains("SkillForgeFieldHints.cs", where);
            }
        }

        [Fact]
        public void ControlTextOf_MapsIdentityPresentationFields()
        {
            Assert.Equal(SkillForgeFieldHints.VariantGroup, SkillForgeFieldHints.ControlTextOf("variant_group"));
            Assert.Equal(SkillForgeFieldHints.SharedFor, SkillForgeFieldHints.ControlTextOf("shared_for"));
            Assert.Equal(SkillForgeFieldHints.Weight, SkillForgeFieldHints.ControlTextOf("weight"));
            Assert.Equal(SkillForgeFieldHints.AcquireMode, SkillForgeFieldHints.ControlTextOf("acquire_mode"));
            Assert.Equal(SkillForgeFieldHints.MinRing, SkillForgeFieldHints.ControlTextOf("min_ring"));
            Assert.Equal(SkillForgeFieldHints.FixedRing, SkillForgeFieldHints.ControlTextOf("fixed_ring"));
            Assert.Equal(SkillForgeFieldHints.DisplayDesc, SkillForgeFieldHints.ControlTextOf("display_desc"));
            Assert.Equal(SkillForgeFieldHints.DescAuto, SkillForgeFieldHints.ControlTextOf("desc_auto"));
            Assert.Equal(SkillForgeFieldHints.Enabled, SkillForgeFieldHints.ControlTextOf("enabled"));
            Assert.Equal(SkillForgeFieldHints.School, SkillForgeFieldHints.ControlTextOf("school"));
            Assert.Equal(SkillForgeFieldHints.ScopeTag, SkillForgeFieldHints.ControlTextOf("scope_tag"));
            // 补漏（随机元素）：身份组顶层键，走共享控件行通路；meta 通路不挂（它不是 common 层键）
            Assert.Equal(SkillForgeFieldHints.RandomVariant, SkillForgeFieldHints.ControlTextOf("random_variant"));
            Assert.Null(SkillForgeFieldHints.MetaTextOf(ForgeFieldMetaTable.LayerCommon, "random_variant"));
            Assert.Equal(SkillForgeFieldHints.AnimSpec, SkillForgeFieldHints.ControlTextOf("anim_spec"));
            Assert.Equal(SkillForgeFieldHints.VfxScale, SkillForgeFieldHints.ControlTextOf("vfx_scale"));
            Assert.Equal(SkillForgeFieldHints.Pitch, SkillForgeFieldHints.ControlTextOf("pitch"));
            // min_year / weapon_filter / volume 的提示仍在 SkillForgeFieldWarnings（禁双份字面量）
            Assert.Null(SkillForgeFieldHints.ControlTextOf("min_year"));
            Assert.Null(SkillForgeFieldHints.ControlTextOf("weapon_filter"));
            Assert.Null(SkillForgeFieldHints.ControlTextOf("volume"));
            Assert.Null(SkillForgeFieldHints.ControlTextOf("wuhun_id"));
            Assert.Null(SkillForgeFieldHints.ControlTextOf(null));
        }

        // 补漏（2026-12-21 · 随机元素提示）：文案必须把机制说准（不在测试里放宽，逐词钉住）
        [Fact]
        public void RandomVariantHint_StatesMechanism()
        {
            string t = SkillForgeFieldHints.RandomVariant;
            Assert.False(string.IsNullOrEmpty(t));
            Assert.Contains("每次施放", t);                 // 施放期抽签（不是授予期）
            Assert.Contains("随机抽一种伤害类型", t);       // 抽的是伤害类型（元素）
            Assert.Contains("伤害块都变成它", t);           // 所有 damage/dot 载荷统一换成抽中的那种
            Assert.Contains("同武魂", t);                   // 桶键含武魂
            Assert.Contains("互斥组名", t);                 // 桶键含变体组名（新标签）
            // 第 1 轮打回修订：桶含自己 ⇒ 判据是「凑出来的伤害类型去重后不足 2 种」（不是「只有一条」）
            Assert.Contains("同组技能凑出来的伤害类型去重后不足 2 种", t);
            Assert.DoesNotContain("只有一条", t);
            Assert.Contains("勾了没用", t);
            Assert.DoesNotContain("变体组", t);             // 用新标签「互斥组名」
            Assert.Equal(t, SkillForgeFieldHints.ControlTextOf("random_variant"));
        }

        [Fact]
        public void MetaTextOf_KeysByLayerAndField_NoCrossLayerLeak()
        {
            const string common = ForgeFieldMetaTable.LayerCommon;
            Assert.Equal(SkillForgeFieldHints.Charges, SkillForgeFieldHints.MetaTextOf(common, "charges"));
            Assert.Equal(SkillForgeFieldHints.CooldownGroup, SkillForgeFieldHints.MetaTextOf(common, "cooldown_group"));
            Assert.Equal(SkillForgeFieldHints.OverAbsorbYear, SkillForgeFieldHints.MetaTextOf(common, "over_absorb_year"));
            Assert.Equal(SkillForgeFieldHints.BoostKind, SkillForgeFieldHints.MetaTextOf(common, "boost_kind"));
            Assert.Equal(SkillForgeFieldHints.BoostPoints, SkillForgeFieldHints.MetaTextOf(common, "boost_points"));
            // 冷却 / 魂力消耗共用一句
            Assert.Equal(SkillForgeFieldHints.CooldownCostPair, SkillForgeFieldHints.MetaTextOf(common, "cd"));
            Assert.Equal(SkillForgeFieldHints.CooldownCostPair, SkillForgeFieldHints.MetaTextOf(common, "cost_spirit"));

            // 跨层重名不串：charges 在 trigger 层（最多触发次数）不挂；type 跨四层一律不挂
            Assert.Null(SkillForgeFieldHints.MetaTextOf(ForgeFieldMetaTable.LayerTrigger, "charges"));
            Assert.Null(SkillForgeFieldHints.MetaTextOf(common, "type"));
            Assert.Null(SkillForgeFieldHints.MetaTextOf(ForgeFieldMetaTable.LayerEffectDamage, "type"));
            Assert.Null(SkillForgeFieldHints.MetaTextOf(ForgeFieldMetaTable.LayerEffectDot, "type"));
            Assert.Null(SkillForgeFieldHints.MetaTextOf(ForgeFieldMetaTable.LayerEffectCleanse, "type"));
            // 其余层 / 未登记字段 / 脏入参 ⇒ null（不误挂）
            Assert.Null(SkillForgeFieldHints.MetaTextOf(ForgeFieldMetaTable.LayerTarget, "radius"));
            Assert.Null(SkillForgeFieldHints.MetaTextOf(common, "gcd"));
            Assert.Null(SkillForgeFieldHints.MetaTextOf(null, "charges"));
            Assert.Null(SkillForgeFieldHints.MetaTextOf(common, null));
        }

        [Fact]
        public void Panel_HooksArePresent_SharedRowFallbackAndMetaRowHook()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            // 共享控件行：BuildFieldWarningRow 在 Warnings.TextOf 未命中时回落到 ControlTextOf
            string body = MethodBody(panel, "private static void BuildFieldWarningRow(");
            Assert.Contains("SkillForgeFieldWarnings.TextOf(field)", body);
            Assert.Contains("SkillForgeFieldHints.ControlTextOf(field)", body);
            // meta 行挂点：BuildMetaFieldRow 按「层 + 字段」查 MetaTextOf
            string metaBody = MethodBody(panel, "private static void BuildMetaFieldRow(");
            Assert.Contains("SkillForgeFieldHints.MetaTextOf(layer, meta.Field)", metaBody);
            // 根层区段 slot 行下方手挂 §2 提示
            string rootBody = MethodBody(panel, "private static void BuildRootYearBoostSection(");
            Assert.Contains("BuildHintRow(content, \"RootSlotHint\", SkillForgeFieldHints.Slot);", rootBody);
        }

        // ---------------- helpers ----------------

        private static string[] SourceFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            var list = new List<string>(Directory.GetFiles(root, "*.cs", SearchOption.TopDirectoryOnly));
            list.AddRange(Directory.GetFiles(Path.Combine(root, "Core"), "*.cs", SearchOption.TopDirectoryOnly));
            list.Sort(StringComparer.Ordinal);
            return list.ToArray();
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        private static string MethodBody(string text, string signature)
        {
            int start = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到方法签名：" + signature);
            int next = text.IndexOf("\n        private static", start + signature.Length, StringComparison.Ordinal);
            int alt = text.IndexOf("\n        public static", start + signature.Length, StringComparison.Ordinal);
            if (alt >= 0 && (next < 0 || alt < next)) next = alt;
            if (next < 0) next = text.Length;
            return text.Substring(start, next - start);
        }
    }
}
