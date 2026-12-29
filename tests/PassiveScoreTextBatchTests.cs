using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动平衡重设计批 3b（commit②）的 **H8 退役文案 + score 列接入** 锁：
    /// ① 工坊 `effects.stat` / `effects.value` 两行 score 不再是「免费（Q5 拍板…）」/「同上」，而是现场拼的费率文案；
    /// ② 文案里的数字与计价同源（<see cref="PassiveEffectRates.Text(string)"/> ⇒ 现读生效费率 + α，禁硬编码）；
    /// ③ 词表里 8 处「Q7 拍板登记分母（被动免费，备将来）」全部改成「已启用被动专用费率」；
    /// ④ `PayloadCost` 的「被动免费容器 H8」注释退役（源码锁）。
    ///
    /// <para>集合口径：本类改 <see cref="PassiveEffectRates.RateOverrideResolver"/> / <c>AlphaResolver</c>
    /// 这两个进程级静态注入点 ⇒ 与其它静态账本测试串行。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class PassiveScoreTextBatchTests
    {
        private static readonly string[] PassiveOnlyWithOldDenominatorNote =
        {
            "cooldown_pct", "crit_damage_pct", "elem_res_pct", "fire_res_pct",
            "frost_res_pct", "lightning_res_pct", "poison_res_pct", "armor_pct"
        };

        // ============================================================================================
        // ① 两行 score：不再是免费/同上，而是费率文案
        // ============================================================================================

        [Fact]
        public void Meta_EffectsStatRow_ScoreIsLiveRateText_NotFree()
        {
            ForgeFieldMeta stat = PassiveRow("effects.stat");
            Assert.Equal(PassiveEffectRates.StatColumnScoreText(), stat.ScoreRule);
            Assert.Contains("PassiveEffectRates", stat.ScoreRule);
            Assert.Contains("分", stat.ScoreRule);
            Assert.DoesNotContain("免费", stat.ScoreRule);
            Assert.DoesNotContain("Q5", stat.ScoreRule);
        }

        [Fact]
        public void Meta_EffectsValueRow_ScoreIsRateText_NotSameAsAbove()
        {
            ForgeFieldMeta value = PassiveRow("effects.value");
            Assert.Equal(PassiveEffectRates.ValueColumnScoreText(), value.ScoreRule);
            Assert.DoesNotContain("同上", value.ScoreRule);
            Assert.DoesNotContain("免费", value.ScoreRule);
            // 数值行的文案必须解释清楚「耗分 = 数值 × 所属属性费率」，否则玩家读不出怎么算钱
            Assert.Contains("费率", value.ScoreRule);
        }

        [Fact]
        public void ScoreText_NumbersComeFromTheTable_AndFollowCfgOverrides()
        {
            // 默认真率：damage_pct 1.0 ⇒ 文案里必须有 Text("damage_pct") 的原文（同源而非巧合）
            Assert.Contains(PassiveEffectRates.Text("damage_pct"), PassiveEffectRates.StatColumnScoreText());
            Assert.Contains(PassiveEffectRates.Text("damage_pct"), PassiveEffectRates.ValueColumnScoreText());

            WithResolvers(wire => wire == "damage_pct" ? 3f : (float?)null, null, () =>
            {
                Assert.Contains("−3 分", PassiveEffectRates.StatColumnScoreText());
                Assert.Contains("−3 分", PassiveEffectRates.ValueColumnScoreText());
                Assert.DoesNotContain("−1 分", PassiveEffectRates.StatColumnScoreText());
            });

            // α 同样进文案（否则「改 α 后面板还写旧数」就是第二套口径）
            WithResolvers(null, () => 2f, () =>
            {
                Assert.Contains("−2 分", PassiveEffectRates.StatColumnScoreText());
            });
        }

        // ============================================================================================
        // ② 词表 8 处「被动免费，备将来」全部退役
        // ============================================================================================

        [Fact]
        public void Vocabulary_NoPassiveFreeNotationLeft()
        {
            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                Assert.DoesNotContain("被动免费", all[i].Notes);
                Assert.DoesNotContain("备将来", all[i].Notes);
            }

            for (int i = 0; i < PassiveOnlyWithOldDenominatorNote.Length; i++)
            {
                ForgeStatEntry entry = Entry(PassiveOnlyWithOldDenominatorNote[i]);
                Assert.True(entry.PassiveExpose, entry.Wire + " 必须仍是仅被动暴露");
                Assert.False(entry.ActiveExpose, entry.Wire + " 不应暴露进主动下拉");
                Assert.Contains("已启用被动专用费率", entry.Notes);
            }
        }

        [Fact]
        public void Vocabulary_HitSlowNote_IsPricedNotPending()
        {
            ForgeStatEntry slow = Entry("hit_slow_pct");
            Assert.Contains("已按 PassiveEffectRates", slow.Notes);
            Assert.DoesNotContain("计价待积分引擎片", slow.Notes);
        }

        // ============================================================================================
        // ③ 源码锁：PayloadCost 的 H8「被动免费容器」注释退役
        // ============================================================================================

        [Fact]
        public void IntegralRules_H8FreeContainerComment_IsRetired()
        {
            string code = ReadSource("src", "Core", "SkillForgeIntegralRules.cs");
            Assert.DoesNotContain("被动免费容器 H8", code);
            // 换成的说法必须指出真正的计费入口（否则读者又会以为被动不花钱）
            Assert.Contains("PassiveEffectRates.Cost", code);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static ForgeFieldMeta PassiveRow(string field)
        {
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Layer == ForgeFieldMetaTable.LayerPassive && all[i].Field == field) return all[i];
            }
            Assert.Fail("passive 层缺字段：" + field);
            return null;
        }

        private static ForgeStatEntry Entry(string wire)
        {
            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Wire, wire, StringComparison.Ordinal)) return all[i];
            }
            Assert.Fail("词表缺键：" + wire);
            return null;
        }

        private static void WithResolvers(Func<string, float?> rate, Func<float> alpha, Action action)
        {
            Func<string, float?> oldRate = PassiveEffectRates.RateOverrideResolver;
            Func<float> oldAlpha = PassiveEffectRates.AlphaResolver;
            PassiveEffectRates.RateOverrideResolver = rate;
            PassiveEffectRates.AlphaResolver = alpha;
            try
            {
                action();
            }
            finally
            {
                PassiveEffectRates.RateOverrideResolver = oldRate;
                PassiveEffectRates.AlphaResolver = oldAlpha;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
