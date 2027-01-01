using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 角色面板「可吸收魂环」行 v2 的拆解模型（2026-12-30 尘拍板；真源 .scratch/mp-shock-dynamic-cap/mockup-absorb-hint.md「v2 节」）：
    //   主数值 = 动态上限 D（当前状态下能吸收的上限，绿）；括号 = 加成来源拆解（基础 → 体质 → 血量/护盾，只列非零项，灰）。
    public sealed class AbsorbHintRulesTests
    {
        // ---------- 四态（样图状态 1..4） ----------

        [Fact]
        public void State1_NoBonus_SingleLineNoBreakdown()
        {
            AbsorbHintBreakdown bd = AbsorbHintRules.Build(423f, 423f, 423f);
            Assert.Equal(423, bd.MainYear);
            Assert.Equal(423, bd.BaseYear);
            Assert.Equal(0, bd.PhysiquePct);
            Assert.Equal(0, bd.PoolDeltaYears);
            Assert.Equal(AbsorbHintSegments.NoneOnly, bd.Segments);
            Assert.False(AbsorbHintRules.BreaksBeforeOpenParen(bd.Segments));
            Assert.False(AbsorbHintRules.BreaksBeforePhysique(bd.Segments));
        }

        [Fact]
        public void State2_PhysiqueOnly_634With50Pct_NoBreak()
        {
            // 槽 1 基础上限 423 × +50% = 634.5 ⇒ 主数值 634（向下取整）；池不吃满 ⇒ D = E ⇒ 无血量/护盾项
            AbsorbHintBreakdown bd = AbsorbHintRules.Build(423f, 634.5f, 634.5f);
            Assert.Equal(634, bd.MainYear);
            Assert.Equal(423, bd.BaseYear);
            Assert.Equal(50, bd.PhysiquePct);
            Assert.Equal(0, bd.PoolDeltaYears);
            Assert.Equal(AbsorbHintSegments.PhysiqueOnly, bd.Segments);
            // 状态 2 单行（1080p 233px ≤ 247px）——不折
            Assert.False(AbsorbHintRules.BreaksBeforeOpenParen(bd.Segments));
            Assert.False(AbsorbHintRules.BreaksBeforePhysique(bd.Segments));
        }

        [Fact]
        public void State3_PoolOnly_451With28Years_BreaksBeforeOpenParen()
        {
            AbsorbHintBreakdown bd = AbsorbHintRules.Build(423f, 423f, 451f);
            Assert.Equal(451, bd.MainYear);
            Assert.Equal(423, bd.BaseYear);
            Assert.Equal(0, bd.PhysiquePct);
            Assert.Equal(28, bd.PoolDeltaYears);       // D − E = 451 − 423
            Assert.Equal(AbsorbHintSegments.PoolOnly, bd.Segments);
            Assert.True(AbsorbHintRules.BreaksBeforeOpenParen(bd.Segments));   // 折在「（基础」前
            Assert.False(AbsorbHintRules.BreaksBeforePhysique(bd.Segments));
        }

        [Fact]
        public void State4_Both_PoolDeltaIsRelativeToEffectiveCap_BreaksBeforePhysique()
        {
            // 基础 423 · 体质 +50%（E=634.5 ⇒ 显示 634）· 血量/护盾 +66（= 700 − 634）
            AbsorbHintBreakdown bd = AbsorbHintRules.Build(423f, 634.5f, 700f);
            Assert.Equal(700, bd.MainYear);
            Assert.Equal(423, bd.BaseYear);
            Assert.Equal(50, bd.PhysiquePct);
            Assert.Equal(66, bd.PoolDeltaYears);       // 相对体质后的有效上限 E 算（不是相对 B）
            Assert.Equal(AbsorbHintSegments.PhysiqueAndPool, bd.Segments);
            Assert.True(AbsorbHintRules.BreaksBeforePhysique(bd.Segments));    // 折在「· 体质」前
            Assert.False(AbsorbHintRules.BreaksBeforeOpenParen(bd.Segments));
        }

        // ---------- 取整方向（向下，与 ShockYearFormatRules.CapYearToInt 同源） ----------

        [Theory]
        [InlineData(423f, 423f, 451.9f, 451, 28)]      // 主数值 451.9 ⇒ 451
        [InlineData(423f, 423f, 423.9f, 423, 0)]       // 血量差不足 1 年 ⇒ 不算血量/护盾项（不虚报）
        [InlineData(423f, 634.99f, 634.99f, 634, 0)]   // E=634.99 ⇒ 634
        [InlineData(423f, 486.45f, 486.45f, 486, 0)]   // cfg +15%：486.45 ⇒ 486、体质 15%
        [InlineData(1000f, 1000f, 1249f, 1249, 249)]
        public void FloorsEverywhere_NeverRoundsUp(float b, float e, float d, int main, int delta)
        {
            AbsorbHintBreakdown bd = AbsorbHintRules.Build(b, e, d);
            Assert.Equal(main, bd.MainYear);
            Assert.Equal(delta, bd.PoolDeltaYears);
        }

        [Fact]
        public void PhysiquePct_RoundsToNearestInteger_AndTinyBonusIsStillListedOnlyIfBeyondEpsilon()
        {
            Assert.Equal(15, AbsorbHintRules.Build(423f, 486.45f, 486.45f).PhysiquePct);   // 424*1.15 ⇒ 15%
            Assert.Equal(50, AbsorbHintRules.Build(423f, 634.5f, 634.5f).PhysiquePct);
            // 低于判据 ε（0.05）视为无体质加成 ⇒ 不出体质项
            AbsorbHintBreakdown tiny = AbsorbHintRules.Build(423f, 423.04f, 423.04f);
            Assert.Equal(AbsorbHintSegments.NoneOnly, tiny.Segments);
            Assert.Equal(0, tiny.PhysiquePct);
        }

        // ---------- 防御 ----------

        [Fact]
        public void Defensive_ZeroAndNonFinite_StayQuiet()
        {
            AbsorbHintBreakdown zero = AbsorbHintRules.Build(0f, 0f, 0f);
            Assert.Equal(0, zero.MainYear);
            Assert.Equal(0, zero.PoolDeltaYears);
            Assert.Equal(AbsorbHintSegments.NoneOnly, zero.Segments);

            AbsorbHintBreakdown nan = AbsorbHintRules.Build(float.NaN, float.NaN, float.NaN);
            Assert.Equal(0, nan.MainYear);
            Assert.Equal(AbsorbHintSegments.NoneOnly, nan.Segments);

            // 理论不可达（D ≥ E 恒成立）：delta 负值钳到 0，绝不显示负加成
            AbsorbHintBreakdown inverted = AbsorbHintRules.Build(423f, 800f, 500f);
            Assert.Equal(0, inverted.PoolDeltaYears);
            Assert.Equal(AbsorbHintSegments.PhysiqueOnly, inverted.Segments);
        }

        [Fact]
        public void PoolDelta_IsMeasuredFromDynamicCapFromRealChain()
        {
            // 走真实链路：DynamicAbsorbCap(E=634.5, pool=100, slot 1, B=423) 被 E 钳住 ⇒ 634.5 ⇒ 无血量/护盾项
            float effCap = 423f * 1.5f;
            Assert.Equal(542, SoulShockRules.SurvivableYear(100f, 1, 423f));
            float dynClamped = SoulShockRules.DynamicAbsorbCap(effCap, 100f, 1, 423f);
            AbsorbHintBreakdown a = AbsorbHintRules.Build(423f, effCap, dynClamped);
            Assert.Equal(634, a.MainYear);
            Assert.Equal(AbsorbHintSegments.PhysiqueOnly, a.Segments);
            Assert.Equal(0, a.PoolDeltaYears);

            // 池够大（pool=400 ⇒ SurvivableYear 超过 634.5）⇒ 出「血量/护盾 +N 年」，且 N 相对 E 算
            int surv = SoulShockRules.SurvivableYear(400f, 1, 423f);
            Assert.True(surv > 635);
            float dynBig = SoulShockRules.DynamicAbsorbCap(effCap, 400f, 1, 423f);
            AbsorbHintBreakdown b = AbsorbHintRules.Build(423f, effCap, dynBig);
            Assert.Equal(AbsorbHintSegments.PhysiqueAndPool, b.Segments);
            Assert.Equal(surv - 634, b.PoolDeltaYears);
            Assert.Equal(surv, b.MainYear);
        }

        // ---------- 括号内「基础」数字段（万简写） ----------

        [Theory]
        [InlineData(423, "423")]
        [InlineData(1500000, "150 万年")]
        [InlineData(12500, "1.3 万年")]
        [InlineData(0, "0")]
        public void BaseSegmentNumber_UsesRawNumberBelowTenThousand_WanAbove(int year, string expected)
        {
            Assert.Equal(expected, AbsorbHintRules.BaseSegmentNumber(year));
        }

        // ---------- 源码锁：本地化模板无标签/无「当前可扛」；视图走 Core 单源 + 字面色 ----------

        [Fact]
        public void SourceLock_LocalizationTemplates_PlainTextNoTags_AndNoSurvivablePhrase()
        {
            string loc = ReadSource("src", "Core", "Localization.cs");
            Assert.Contains("{ \"charsheet_absorb_cap_single\", new[] { \"可吸收魂环：上限 {0}\", \"Ring absorbable: cap {0}\" } }", loc);
            Assert.Contains("{ \"charsheet_absorb_cap_both\",   new[] { \"可吸收魂环：上限 {0}（{1}）\", \"Ring absorbable: cap {0} ({1})\" } }", loc);
            // v1 的「· 当前可扛」已按 v2 口径撤除（拆解进括号，不再单列）
            Assert.DoesNotContain("当前可扛", loc);
            Assert.DoesNotContain("survivable now", loc);
            // 两个键值都不得含富文本标签（<color> 只在视图层）
            int single = loc.IndexOf("charsheet_absorb_cap_single", System.StringComparison.Ordinal);
            int both = loc.IndexOf("charsheet_absorb_cap_both", System.StringComparison.Ordinal);
            Assert.True(single > 0 && both > 0);
            Assert.DoesNotContain("<color", loc.Substring(single, 120));
            Assert.DoesNotContain("<color", loc.Substring(both, 120));
        }

        [Fact]
        public void SourceLock_View_UsesCoreModelAndLiteralColors_NoHexTag()
        {
            string view = ReadSource("src", "CraftingTabAppearanceView.cs");
            string body = SourceLockKit.ExtractMethodBody(view, "private static string AbsorbHintText(SoulState soul, float maxHp, float shieldHp)");
            Assert.Contains("SoulShockRules.DynamicAbsorbCap(", body);
            Assert.Contains("AbsorbHintRules.Build(", body);
            Assert.Contains("charsheet_absorb_cap_single", body);
            Assert.Contains("AbsorbHintBothLine(", body);
            // 两个既有分支保持原样（未达等级 / 九环已满）
            Assert.Contains("charsheet_rings_full", body);
            Assert.Contains("charsheet_absorb_level_gate", body);
            // 颜色字面（不走 HexTag → 对 Legacy 常量预补偿会偏暗）
            Assert.Contains("private const string HintGreenLiteral = \"#B8EBB8\";", view);
            Assert.Contains("private const string HintGrayLiteral = \"#D8D8D8\";", view);
            string both = SourceLockKit.ExtractMethodBody(view, "private static string AbsorbHintBothLine(string mainToken, AbsorbHintBreakdown bd)");
            Assert.Contains("HintGrayLiteral", both);
            Assert.DoesNotContain("HexTag", both);
            // 折行由视图层插（模板不写死）：状态 3 折在「（」前、状态 4 折在「· 体质」前
            Assert.Contains("AbsorbHintRules.BreaksBeforeOpenParen(", both);
            Assert.Contains("AbsorbHintRules.BreaksBeforePhysique(", both);
            Assert.Contains("\"\\n· \"", both);
            Assert.Contains("charsheet_absorb_cap_both", both);
        }

        // ---- helpers ----

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path, System.Text.Encoding.UTF8).Replace("\r\n", "\n");
        }
    }
}
