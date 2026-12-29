using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 可视化成长路线 · B17（2026-12-23 尘拍板「注意字段用中文显示」）：
    //   选技层行内预览 / 悬浮框 / 底部固定详情栏的「本槽生效数值」行，其属性标签一律走
    //   GrowthRoutePreviewRules.StatLabel → SkillForgeFieldLabels.Stat(wire)。
    //   B17 前 Stat() 漏收两个键 ⇒ 行内直接甩英文 wire：
    //     · armor_break（apply_debuff 破甲；v4 13 条）   → 应为「破甲」（同词源 SkillForgeDescription.DebuffLabel / ForgeFieldMetaTable）
    //     · hit_slow_pct（passive_effects 对敌槽；v4 2 条）→ 应为「命中减速」（同词源 SkillForgeFieldLabels.ParamKey）
    //   本文件做两件事：
    //     ① 真值锁：两个新标签的字面量与同词源一致；
    //     ② 数据面锁：读 data/skill_baseline_v4.json 全库，收集所有会走 StatLabel 的键
    //        （payloads + empower.attack_payload 的 apply_buff/apply_debuff 的 stat/stat2 + passive_effects 键），
    //        断言 Stat(key) 非空且 ≠ key（无英文回退）。
    // ============================================================================================
    public sealed class GrowthRouteStatLabelsB17Tests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static SkillBaselineLoadResult LoadShippedV4()
        {
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.Equal(SkillBaselineLoadStatus.Loaded, loaded.Status);
            Assert.True(loaded.Defs != null && loaded.Defs.Count > 500, "内置库条数异常：" + (loaded.Defs == null ? -1 : loaded.Defs.Count));
            return loaded;
        }

        private static void CollectStatKeys(SkillDefV3 def, Dictionary<string, int> counts)
        {
            if (def == null) return;
            CollectPayloadStatKeys(def, CollectOnePayload, counts);
        }

        private static void CollectOnePayload(SkillDefV3 def, SkillDefPayloadV3 payload, Dictionary<string, int> counts)
        {
            if (payload == null || payload.Params == null) return;
            if (payload.Kind != SkillPayloadKind.ApplyBuff && payload.Kind != SkillPayloadKind.ApplyDebuff) return;
            for (int k = 0; k < StatParamKeys.Length; k++)
            {
                string raw;
                if (!payload.Params.TryGetValue(StatParamKeys[k], out raw)) continue;
                if (string.IsNullOrEmpty(raw) || raw.Trim().Length == 0) continue;
                string stat = raw.Trim();
                int n;
                counts.TryGetValue(stat, out n);
                counts[stat] = n + 1;
            }
        }

        private static readonly string[] StatParamKeys = { "stat", "stat2" };

        private static void CollectPayloadStatKeys(SkillDefV3 def, Action<SkillDefV3, SkillDefPayloadV3, Dictionary<string, int>> sink, Dictionary<string, int> counts)
        {
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++) sink(def, def.Payloads[i], counts);
            }
            if (def.Empower != null && def.Empower.AttackPayload != null) sink(def, def.Empower.AttackPayload, counts);
            if (def.PassiveEffects != null)
            {
                foreach (KeyValuePair<string, string> kv in def.PassiveEffects)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    string key = kv.Key.Trim();
                    int n;
                    counts.TryGetValue(key, out n);
                    counts[key] = n + 1;
                }
            }
        }

        private static Dictionary<string, int> CollectAllStatKeys(IEnumerable<SkillDefV3> defs)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (SkillDefV3 def in defs)
            {
                CollectPayloadStatKeys(def, CollectOnePayload, counts);
            }
            return counts;
        }

        // ---------------- 1. 两个新标签的真值（同词源逐字） ----------------

        [Fact]
        public void B17_ArmorBreak_Label_IsPoJia_And_HitSlow_Label_IsMingZhongJianSu()
        {
            // armor_break：同词源 SkillForgeDescription.DebuffLabel「破甲」/ ForgeFieldMetaTable「破甲」
            Assert.Equal("破甲", SkillForgeFieldLabels.Stat("armor_break"));
            // hit_slow_pct：同词源 SkillForgeFieldLabels.ParamKey「命中减速」
            Assert.Equal("命中减速", SkillForgeFieldLabels.Stat("hit_slow_pct"));
            Assert.Equal(SkillForgeFieldLabels.ParamKey("hit_slow_pct"), SkillForgeFieldLabels.Stat("hit_slow_pct"));
            // 大小写/空白容错（Stat 自身 Trim+ToLower 口径）
            Assert.Equal("破甲", SkillForgeFieldLabels.Stat(" ARMOR_BREAK "));
            // 既有的常量 case 仍走同一函数（hit_immune 由 BlinkOnHitRules.HitImmuneWireName 提供，不在字面量表里）
            Assert.Equal("受击免疫", SkillForgeFieldLabels.Stat(BlinkOnHitRules.HitImmuneWireName));
        }

        // ---------------- 2. 数据面锁：v4 全库凡走 StatLabel 的键都得有中文 ----------------

        [Fact]
        public void ShippedV4_EveryStatKeyReachingPreviewLabel_HasChineseLabel()
        {
            Dictionary<string, int> counts = CollectAllStatKeys(LoadShippedV4().Defs);

            // 规模锚：v4 全库当前 55 个不同 stat 键（改数据后若数字变，这条只守下界不锁死）
            Assert.True(counts.Count >= 50, "stat 键种类异常偏少：" + counts.Count);
            // 本单两键在库内确实出现（否则「补词」没有数据面意义）
            Assert.True(counts.ContainsKey("armor_break"), "v4 库内找不到 armor_break（数据面变了？）");
            Assert.True(counts.ContainsKey("hit_slow_pct"), "v4 库内找不到 hit_slow_pct（数据面变了？）");

            var missing = new List<string>();
            foreach (KeyValuePair<string, int> kv in counts)
            {
                string label = SkillForgeFieldLabels.Stat(kv.Key);
                if (string.IsNullOrEmpty(label) || string.Equals(label, kv.Key, StringComparison.Ordinal))
                {
                    missing.Add(kv.Key + " x" + kv.Value);
                    continue;
                }
                if (kv.Key.IndexOf('_') >= 0 && label.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    missing.Add(kv.Key + " -> 「" + label + "」含英文 wire");
                }
            }
            Assert.True(missing.Count == 0,
                "v4 全库以下的 stat 键在 SkillForgeFieldLabels.Stat 里没有中文（选技层预览会直接甩英文 wire）："
                + string.Join("、", missing));
        }

        // ---------------- 3. 真值走通：W01_A03a 破军势（apply_debuff armor_break）预览标签 = 破甲 ----------------

        [Fact]
        public void ShippedV4_W01A03a_ArmorBreakPreview_UsesChineseLabel_NotRawWire()
        {
            SkillBaselineLoadResult loaded = LoadShippedV4();
            SkillDefV3 def = null;
            foreach (SkillDefV3 d in loaded.Defs)
            {
                if (d != null && string.Equals(d.SkillId, "W01_A03a", StringComparison.Ordinal)) { def = d; break; }
            }
            Assert.NotNull(def);

            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 1760f, 423f);
            Assert.True(items.Count > 0, "W01_A03a 预览为空");
            bool sawPoJia = false;
            for (int i = 0; i < items.Count; i++)
            {
                Assert.NotEqual("armor_break", items[i].Label);
                Assert.DoesNotContain("armor_break", items[i].Label);
                if (items[i].Label == "破甲") sawPoJia = true;
            }
            Assert.True(sawPoJia, "W01_A03a 预览里没有「破甲」标签（实得：" + string.Join(" / ", items.ConvertAll(it => it.Label)) + "）");

            // 详情栏/悬浮框共用的详情正文同样走 StatLabel ⇒ 必须是「破甲」而不是 wire
            // （B24：B16/B21 的 BuildSlotEffectiveLine 已删，改测现役 BuildSlotDetailText）
            string line = GrowthRoutePreviewRules.BuildSlotDetailText(def, 423f, 423f);
            Assert.Contains("破甲 ", line);
            Assert.DoesNotContain("armor_break", line);
        }

        // ---------------- 4. 数据面锁（v3 形状的被动对敌槽）：hit_slow_pct 在被动预览里也是中文 ----------------

        [Theory]
        [InlineData("B16_P02a")]   // 蛛网减速强化（on_hit hit_slow_pct=10）
        [InlineData("B17_P02a")]   // 寒息滞敌（on_hit hit_slow_pct=8）
        public void ShippedV4_HitSlowPassive_Preview_LabelIsChinese(string skillId)
        {
            SkillBaselineLoadResult loaded = LoadShippedV4();
            SkillDefV3 def = null;
            foreach (SkillDefV3 d in loaded.Defs)
            {
                if (d != null && string.Equals(d.SkillId, skillId, StringComparison.Ordinal)) { def = d; break; }
            }
            Assert.NotNull(def);

            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 764f, 423f);
            bool saw = false;
            for (int i = 0; i < items.Count; i++)
            {
                Assert.NotEqual("hit_slow_pct", items[i].Label);
                if (items[i].Label == "命中减速") saw = true;
            }
            Assert.True(saw, skillId + " 的预览里没有「命中减速」标签");
        }
    }
}
