using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 超限强吸（越级吸收魂环）溢出年份 → 魂力上限：纯规则层离线锁定。
    /// 口径（已拍板，勿改）：单环比例 = max(0, 年份 / 槽上限 - 1)；每环加成 = 换算率 × min(比例, 比例封顶)；
    /// 全部环合计再钳合计封顶。默认 90 / 1.0 / 270 取自 SoulProgression.DefaultOverflow*（cfg 三键同源，不另写数字）。
    /// 第 9 槽上限 = 1500000 = 世界最高可掉年份 ⇒ 该槽溢出恒 0，这是预期（不为它写特例，只验证“确实超上限时照常折算”）。
    /// </summary>
    public sealed class SoulOverflowSpiritTests
    {
        private const float Rate = SoulProgression.DefaultOverflowSpiritRate;
        private const float RatioCap = SoulProgression.DefaultOverflowRatioCap;
        private const float TotalCap = SoulProgression.DefaultOverflowSpiritTotalCap;

        // ---------- OverflowRatio：单环溢出比例 ----------

        [Theory]
        [InlineData(1250, 1000f, 0.25f)]
        [InlineData(1550, 1000f, 0.55f)]
        [InlineData(2000, 1000f, 1.0f)]
        [InlineData(5000, 1000f, 4.0f)]
        [InlineData(1000, 1000f, 0f)]                    // 恰好压线：不算溢出
        [InlineData(999, 1000f, 0f)]                     // 未越限
        [InlineData(0, 1000f, 0f)]                       // 年份 0
        [InlineData(0, 0.001f, 0f)]                      // 年份 0 + 极小上限
        [InlineData(-500, 1000f, 0f)]                    // 负年份（坏数据）
        [InlineData(1000, 0f, 0f)]                       // 上限 0（与 RequiresShock 同款防御）
        [InlineData(1000, -1000f, 0f)]                   // 负上限
        [InlineData(2000, float.NaN, 0f)]                // NaN 上限
        [InlineData(2000, float.PositiveInfinity, 0f)]   // +Infinity 上限
        [InlineData(2000, float.NegativeInfinity, 0f)]   // -Infinity 上限
        [InlineData(1, 1f, 0f)]                          // 1/1 压线
        public void OverflowRatio_CountsOnlyYearsAboveSlotCap(int year, float cap, float expected)
        {
            Assert.Equal(expected, SoulProgression.OverflowRatio(year, cap), 4);
        }

        // ---------- OverflowSpiritFlat：默认参数换算 ----------

        [Theory]
        [InlineData(1250, 22.5f)]   // 90 × 0.25
        [InlineData(1550, 49.5f)]   // 90 × 0.55
        [InlineData(2000, 90f)]     // 90 × 1.00（比例正好封顶）
        [InlineData(5000, 90f)]     // 比例 4.0 被 1.0 封顶
        [InlineData(1000, 0f)]    // 压线无溢出
        [InlineData(-500, 0f)]    // 负年份
        public void OverflowSpiritFlat_SingleRing_ScalesByRatioAndRatioCap(int year, float expected)
        {
            float actual = SoulProgression.OverflowSpiritFlat(
                new List<AbsorbedRingRecord> { Ring(1, year) }, FlatCap, Rate, RatioCap, TotalCap);
            Assert.Equal(expected, actual, 3);
        }

        [Fact]
        public void OverflowSpiritFlat_MultipleRings_AccumulateThenClampToTotalCap()
        {
            // 3 环满额 90 × 3 = 270 恰好压合计封顶
            Assert.Equal(270f, Flat(Ring(1, 2000), Ring(2, 4000), Ring(3, 3000)), 3);
            // 第 4 环再满额也不能超 270（合计封顶生效）
            Assert.Equal(270f, Flat(Ring(1, 2000), Ring(2, 4000), Ring(3, 3000), Ring(4, 9000)), 3);
            // 非满额累加：25% + 55% + 100% → 22.5 + 49.5 + 90 = 162
            Assert.Equal(162f, Flat(Ring(1, 1250), Ring(2, 1550), Ring(3, 2000)), 3);
        }

        [Fact]
        public void OverflowSpiritFlat_UsesCapOfEachRingsOwnSlot()
        {
            var caps = new Dictionary<int, float> { { 1, 1000f }, { 5, 10000f } };
            var rings = new List<AbsorbedRingRecord> { Ring(1, 2000), Ring(5, 12500) };

            // 环 1：2000/1000 → 比例 1.0 → 90；环 5：12500/10000 → 比例 0.25 → 22.5
            float actual = SoulProgression.OverflowSpiritFlat(rings, slot => caps[slot], Rate, RatioCap, TotalCap);
            Assert.Equal(112.5f, actual, 3);
        }

        [Fact]
        public void OverflowSpiritFlat_CustomParams_RespectBothCaps()
        {
            // 合计封顶先于累加：单环满额 100 也被 50 钳住
            Assert.Equal(50f, SoulProgression.OverflowSpiritFlat(
                new List<AbsorbedRingRecord> { Ring(1, 2000) }, FlatCap, 100f, 1f, 50f), 3);
            // 比例封顶 0.5：4 倍溢出也只算一半（90 × 0.5 = 45）
            Assert.Equal(45f, SoulProgression.OverflowSpiritFlat(
                new List<AbsorbedRingRecord> { Ring(1, 5000) }, FlatCap, Rate, 0.5f, 180f), 3);
        }

        [Fact]
        public void OverflowSpiritFlat_InvalidInputs_ReturnZero()
        {
            var rings = new List<AbsorbedRingRecord> { Ring(1, 2000) };

            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(null, FlatCap, Rate, RatioCap, TotalCap));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, null, Rate, RatioCap, TotalCap));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, FlatCap, 0f, RatioCap, TotalCap));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, FlatCap, -60f, RatioCap, TotalCap));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, FlatCap, Rate, 0f, TotalCap));       // 比例封顶 0 = 关闭
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, FlatCap, Rate, -1f, TotalCap));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, FlatCap, Rate, RatioCap, 0f));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, FlatCap, Rate, RatioCap, -180f));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, FlatCap, float.NaN, RatioCap, TotalCap));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, FlatCap, float.PositiveInfinity, RatioCap, TotalCap));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, FlatCap, Rate, float.NaN, TotalCap));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(rings, FlatCap, Rate, RatioCap, float.PositiveInfinity));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(new List<AbsorbedRingRecord>(), FlatCap, Rate, RatioCap, TotalCap));
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(new List<AbsorbedRingRecord> { null }, FlatCap, Rate, RatioCap, TotalCap));
        }

        [Fact]
        public void OverflowSpiritFlat_NinthSlot_DefaultCapEqualsTopDroppableYear()
        {
            Func<int, float> capOf = slot => SoulProgression.CapForSlot(slot);

            // 第 9 槽上限 = 150 万 = 世界最高可掉年份 ⇒ 该槽溢出恒 0（预期，不是 bug）
            Assert.Equal(0f, SoulProgression.OverflowSpiritFlat(
                new List<AbsorbedRingRecord> { Ring(9, 1500000) }, capOf, Rate, RatioCap, TotalCap));
            // 确实超过上限时照常折算（证明没有为第 9 槽写特例）：200 万 / 150 万 → 0.333 → 30
            Assert.Equal(30f, SoulProgression.OverflowSpiritFlat(
                new List<AbsorbedRingRecord> { Ring(9, 2000000) }, capOf, Rate, RatioCap, TotalCap), 1);
        }

        [Fact]
        public void OverflowSpiritFlat_AffixTableDoesNotAffectResult()
        {
            float bare = Flat(Ring(1, 1250));
            float withAffixes = SoulProgression.OverflowSpiritFlat(
                new List<AbsorbedRingRecord> { Ring(1, 1250, "AFFIX_HP", "AFFIX_DMG", "AFFIX_BODY") },
                FlatCap, Rate, RatioCap, TotalCap);

            Assert.Equal(22.5f, bare, 3);
            Assert.Equal(bare, withAffixes);
        }

        [Fact]
        public void Defaults_MatchApprovedTier()
        {
            // 第 2 轮定档（尘拍板）：90 / 1.0 / 270。数字变了必须连 cfg 默认值与登记册一起改。
            Assert.Equal(90f, SoulProgression.DefaultOverflowSpiritRate);
            Assert.Equal(1.0f, SoulProgression.DefaultOverflowRatioCap);
            Assert.Equal(270f, SoulProgression.DefaultOverflowSpiritTotalCap);
        }

        // ---------- helpers ----------

        private static AbsorbedRingRecord Ring(int slot, int year, params string[] affixIds)
        {
            var ring = new AbsorbedRingRecord { Slot = slot, Year = year };
            if (affixIds != null)
            {
                for (int i = 0; i < affixIds.Length; i++) ring.AffixIds.Add(affixIds[i]);
            }
            return ring;
        }

        private static float FlatCap(int slot)
        {
            return 1000f;
        }

        private static float Flat(params AbsorbedRingRecord[] rings)
        {
            return SoulProgression.OverflowSpiritFlat(
                new List<AbsorbedRingRecord>(rings), FlatCap, Rate, RatioCap, TotalCap);
        }
    }

    /// <summary>
    /// 面板行为锁：溢出行只在 &gt;0 时出现，且紧跟「可吸魂环年限上限」行（该行就是本加成的派生基准）。
    /// 只看 Value/Label 形态与顺序，不断言中英文文案（避免与 StaticRuntimeState 集合耦联）。
    /// </summary>
    public sealed class SoulOverflowSpiritPanelTests
    {
        [Fact]
        public void Panel_HasNoOverflowRowWhenBonusIsZeroOrNegative()
        {
            var zero = CharStatsViewModel.Build(new CharStatsInput { Level = 10 });
            var negative = CharStatsViewModel.Build(new CharStatsInput { Level = 10, RingOverflowSpiritFlat = -22.5f });

            Assert.DoesNotContain(zero.OtherDetails, d => d.Value == "+22.5");
            Assert.Equal(zero.OtherDetails.Count, negative.OtherDetails.Count);
        }

        [Fact]
        public void Panel_ShowsOverflowRowRightAfterRingCapRowWhenPositive()
        {
            var vm = CharStatsViewModel.Build(new CharStatsInput { Level = 10, RingOverflowSpiritFlat = 22.5f });

            int idx = -1;
            for (int i = 0; i < vm.OtherDetails.Count; i++)
            {
                if (vm.OtherDetails[i].Value == "+22.5") { idx = i; break; }
            }
            Assert.True(idx > 0, "溢出年份行缺失或位置非法：" + idx);
            Assert.False(string.IsNullOrWhiteSpace(vm.OtherDetails[idx].Label));
            Assert.False(string.IsNullOrWhiteSpace(vm.OtherDetails[idx].Note));
            // 上一行 = 「可吸魂环年限上限」（中文「≤N年」/ 英文 "≤N yr" 都以 ≤ 开头）
            Assert.StartsWith("≤", vm.OtherDetails[idx - 1].Value);
        }
    }

    /// <summary>
    /// 超限强吸溢出波 · 宿主接线源码锁：派生点必须挂在 RefreshAffixBonus（唯一重算点，否则漏 dd_trimrings
    /// 与洗练回滚）、SpiritMax 四项齐全、按槽上限单源带 cfg 空判、三键是字面量中文键 + 默认值取 Core 常量、
    /// dd_state 与面板只在 &gt;0 时追加/单列一行。
    /// </summary>
    public sealed class SoulOverflowSpiritSourceLockTests
    {
        [Fact]
        public void SourceLock_OverflowRecomputedInsideRefreshAffixBonus()
        {
            string soul = StripComments(ReadSource("src", "DouluoDalu.cs"));
            string body = SourceLockKit.ExtractMethodBody(soul, "public void RefreshAffixBonus()");

            Assert.Contains("RingOverflowSpiritFlat = SoulProgression.OverflowSpiritFlat(", body);
            Assert.Contains("Rings,", body);
            Assert.Contains("AbsorbCapWithBonusForSlot,", body);
            Assert.Contains("DouluoPlugin.CfgOverflowSpiritRate != null", body);
            Assert.Contains("DouluoPlugin.CfgOverflowRatioCap != null", body);
            Assert.Contains("DouluoPlugin.CfgOverflowSpiritTotalCap != null", body);

            // 全文件只此一处重算（禁止另开独立方法逐点调用）
            Assert.Equal(1, CountOccurrences(soul, "RingOverflowSpiritFlat = SoulProgression.OverflowSpiritFlat("));
        }

        [Fact]
        public void SourceLock_SpiritMaxAddsOverflowOnTopOfBoneAndBuff()
        {
            string soul = StripComments(ReadSource("src", "DouluoDalu.cs"));
            string body = SourceLockKit.ExtractMethodBody(soul, "public float SpiritMax");

            Assert.Contains("+ BoneSpiritFlat + DdBuffs.Get(this, StatusStat.SpiritMaxFlat)", body);
            Assert.Contains("+ RingOverflowSpiritFlat;", body);
        }

        [Fact]
        public void SourceLock_AbsorbCapWithBonusForSlotIsSingleSourceWithNullGuard()
        {
            string soul = StripComments(ReadSource("src", "DouluoDalu.cs"));
            string body = SourceLockKit.ExtractMethodBody(soul, "public float AbsorbCapWithBonusForSlot(int slot)");

            Assert.Contains("DouluoPlugin.CapForSlot(slot)", body);
            Assert.Contains("DouluoPlugin.CfgPhysiqueBonus != null ? DouluoPlugin.CfgPhysiqueBonus.Value : 0f", body);
            Assert.Contains("return cap * (1f + bonus + PhysiqueBonus);", body);

            // 老属性只做委托（逐位行为不变），不再自己重写公式
            Assert.Contains("get { return AbsorbCapWithBonusForSlot(AbsorbSlot); }", soul);
            Assert.DoesNotContain("AbsorbCap * (1f + DouluoPlugin.CfgPhysiqueBonus.Value + PhysiqueBonus)", soul);
        }

        [Fact]
        public void SourceLock_ThreeCfgKeysAreLiteralsWithCoreDefaults()
        {
            string plugin = StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.Contains("CfgOverflowSpiritRate = BindRule(\"魂环\", \"溢出年份魂力换算\", SoulProgression.DefaultOverflowSpiritRate", plugin);
            Assert.Contains("CfgOverflowRatioCap = BindRule(\"魂环\", \"溢出比例封顶\", SoulProgression.DefaultOverflowRatioCap", plugin);
            Assert.Contains("CfgOverflowSpiritTotalCap = BindRule(\"魂环\", \"溢出魂力合计封顶\", SoulProgression.DefaultOverflowSpiritTotalCap", plugin);

            // 双向闭合由 ConfigLocalizationRulesTests 全表覆盖，这里只钉新增三条在位（节名/键名逐字一致）
            string loc = StripComments(ReadSource("src", "Core", "ConfigLocalizationRules.cs"));
            Assert.Contains("new ConfigLocalizationMapping(\"Rings\", \"OverflowSpiritRate\", \"魂环\", \"溢出年份魂力换算\")", loc);
            Assert.Contains("new ConfigLocalizationMapping(\"Rings\", \"OverflowRatioCap\", \"魂环\", \"溢出比例封顶\")", loc);
            Assert.Contains("new ConfigLocalizationMapping(\"Rings\", \"OverflowSpiritTotalCap\", \"魂环\", \"溢出魂力合计封顶\")", loc);
        }

        [Fact]
        public void SourceLock_DdStateAppendsOverflowOnlyWhenPositive()
        {
            string cc = StripComments(ReadSource("src", "ConsoleCommands.cs"));

            Assert.Contains("s.RingOverflowSpiritFlat > 0f", cc);
            Assert.Contains("\" 溢出+\"", cc);
            // 读数插在魂力 x/y 之后（{14} 是新增参数位），不新增行
            Assert.Contains("魂力 {8:0}/{9:0}{14}", cc);
        }

        [Fact]
        public void SourceLock_PanelRowOnlyWhenPositive_AndWiredFromSoulState()
        {
            string vm = StripComments(ReadSource("src", "Core", "CharStatsViewModel.cs"));
            Assert.Contains("public float RingOverflowSpiritFlat;", vm);
            Assert.Contains("float ringOverflowSpirit = Math.Max(0f, CleanFinite(src.RingOverflowSpiritFlat));", vm);
            Assert.Contains("if (ringOverflowSpirit > 0f)", vm);
            Assert.Contains("\"+\" + Num(ringOverflowSpirit, \"0.#\")", vm);

            string view = StripComments(ReadSource("src", "CraftingTabStatsView.cs"));
            Assert.Contains("RingOverflowSpiritFlat = soul.RingOverflowSpiritFlat,", view);
        }

        // ---------- helpers ----------

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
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
