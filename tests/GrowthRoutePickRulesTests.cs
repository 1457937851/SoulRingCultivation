using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 可视化成长路线 · B1（2026-12-23）：选技池灰原因 / 折叠 / 排序 / 变体兄弟提示（spec §5.4 / §6.4 / Q9 补充）。
    public sealed class GrowthRoutePickRulesTests
    {
        private static SkillGrantEntry E(string id, string name = null, int minYear = 0, string variant = "",
            string owner = "", int csvSlot = 1)
        {
            return new SkillGrantEntry
            {
                SkillId = id,
                WuhunId = "W01",
                Type = "active",
                School = "强攻",
                Name = name ?? id,
                CsvSlot = csvSlot,
                MinRing = 1,
                FixedRing = 0,
                MinYear = minYear,
                Weight = 1f,
                VariantGroup = variant ?? "",
                OwnerId = owner ?? ""
            };
        }

        private static GrowthRouteState Route(string wuhun, params string[] slotPairs)
        {
            var s = new GrowthRouteState { WuhunId = wuhun };
            for (int i = 0; i + 1 < slotPairs.Length; i += 2) s.Slots[int.Parse(slotPairs[i])] = slotPairs[i + 1];
            return s;
        }

        private static GrowthRouteLearnedRef Learned(string id, string name, int slot)
        {
            return new GrowthRouteLearnedRef { SkillId = id, Name = name, Slot = slot };
        }

        private static SkillDefV3 Def(SkillDefAcquireMode mode = SkillDefAcquireMode.Random, string owner = "")
        {
            return new SkillDefV3 { AcquireMode = mode, OwnerId = owner ?? "" };
        }

        // ---------------- 1. 灰原因各支 ----------------

        [Fact]
        public void Evaluate_Selectable_NoneAndEmptyText()
        {
            GrowthRoutePickStatus s = GrowthRoutePickRules.Evaluate(
                E("W01_A01a", "剑气斩"), 2, Route("W01"), null, 764, 802, Def());
            Assert.Equal(GrowthRoutePickReason.None, s.Reason);
            Assert.False(s.IsBlocked);
            Assert.Equal("", s.TextZh);
            Assert.Equal("", s.TextEn);
            Assert.Equal(1, s.SlotTier);
            Assert.Equal(764, s.SlotCapRaw);
        }

        [Fact]
        public void Evaluate_AlreadyLearned_ById_ShowsLearnedSlot()
        {
            var learned = new List<GrowthRouteLearnedRef> { Learned("W01_A01a", "剑气斩", 1) };
            GrowthRoutePickStatus s = GrowthRoutePickRules.Evaluate(
                E("W01_A01a", "剑气斩"), 2, Route("W01"), learned, 764, 802, Def());
            Assert.Equal(GrowthRoutePickReason.AlreadyLearned, s.Reason);
            Assert.True(s.IsBlocked);
            Assert.Equal(1, s.OtherSlot);
            Assert.Equal("已学会 · 第1魂技", s.TextZh);
            Assert.Equal("Already learned · Skill slot 1", s.TextEn);
        }

        [Fact]
        public void Evaluate_AlreadyLearned_ByNameFallback_AndUnknownSlotText()
        {
            var learned = new List<GrowthRouteLearnedRef> { Learned("", "剑气斩", 3) };
            GrowthRoutePickStatus s = GrowthRoutePickRules.Evaluate(
                E("W01_A01a", "剑气斩"), 2, Route("W01"), learned, 764, 802, Def());
            Assert.Equal(GrowthRoutePickReason.AlreadyLearned, s.Reason);
            Assert.Equal(3, s.OtherSlot);
            Assert.Equal("已学会 · 第3魂技", s.TextZh);

            var noSlot = new List<GrowthRouteLearnedRef> { Learned("W01_A01a", "剑气斩", 0) };
            GrowthRoutePickStatus s0 = GrowthRoutePickRules.Evaluate(
                E("W01_A01a", "剑气斩"), 2, Route("W01"), noSlot, 764, 802, Def());
            Assert.Equal(GrowthRoutePickReason.AlreadyLearned, s0.Reason);
            Assert.Equal("已学会", s0.TextZh);
            Assert.Equal("Already learned", s0.TextEn);
        }

        [Fact]
        public void Evaluate_AlreadyInRoute_OtherSlot_AndSameSlotNotBlocked()
        {
            GrowthRouteState route = Route("W01", "3", "W01_A06a", "5", "W01_A01b");
            GrowthRoutePickStatus s = GrowthRoutePickRules.Evaluate(
                E("W01_A06a", "格挡反击"), 4, route, null, 5000, 5250, Def());
            Assert.Equal(GrowthRoutePickReason.AlreadyInRoute, s.Reason);
            Assert.Equal(3, s.OtherSlot);
            Assert.Equal("已在路线中 · 第3魂技", s.TextZh);
            Assert.Equal("Already in route · Skill slot 3", s.TextEn);

            // 同槽当前选中不算已在路线
            GrowthRoutePickStatus same = GrowthRoutePickRules.Evaluate(
                E("W01_A01b", "剑气连"), 5, route, null, 12000, 12600, Def());
            Assert.Equal(GrowthRoutePickReason.None, same.Reason);
        }

        [Fact]
        public void Evaluate_MinYearUnmet_UsesRawTierAndNames()
        {
            // 第 2 槽原始上限 764 年 = 百年档（tier 1）；技能最低年份 万年（tier 3）
            GrowthRoutePickStatus s = GrowthRoutePickRules.Evaluate(
                E("W01_A09a", "星陨剑", minYear: 3), 2, Route("W01"), null, 764, 802, Def());
            Assert.Equal(GrowthRoutePickReason.MinYearUnmet, s.Reason);
            Assert.Equal(3, s.MinYear);
            Assert.Equal(1, s.SlotTier);
            Assert.Equal("最低年份 万年 未达到（本槽上限 764 年＝百年档）", s.TextZh);
            Assert.Contains("Ten-thousand-year", s.TextEn == null ? "" : s.TextEn);
        }

        [Fact]
        public void Evaluate_MinYearMet_OrZero_IsSelectable()
        {
            // 第 5 槽 12000 年 = 万年档（tier 3）
            Assert.Equal(GrowthRoutePickReason.None, GrowthRoutePickRules.Evaluate(
                E("W01_A09a", minYear: 3), 5, Route("W01"), null, 12000, 12600, Def()).Reason);
            Assert.Equal(GrowthRoutePickReason.None, GrowthRoutePickRules.Evaluate(
                E("W01_A01a", minYear: 0), 1, Route("W01"), null, 423, 444, Def()).Reason);
        }

        [Fact]
        public void Evaluate_MinYear_JudgedByRawCapOnly_Q10()
        {
            // 原始上限 764（百年档）但体质后 1575000；MinYear=4 仍然未达 ⇒ 证明用原始 SlotCap 判
            GrowthRoutePickStatus s = GrowthRoutePickRules.Evaluate(
                E("W01_A09a", minYear: 4), 2, Route("W01"), null, 764, 1575000, Def());
            Assert.Equal(GrowthRoutePickReason.MinYearUnmet, s.Reason);
        }

        [Theory]
        [InlineData(7)]
        [InlineData(0)]
        [InlineData(10)]
        public void Evaluate_ReservedSlot_ForSlot7OrOutOfRange(int slot)
        {
            GrowthRoutePickStatus s = GrowthRoutePickRules.Evaluate(
                E("W01_A01a"), slot, Route("W01"), null, 423, 444, Def());
            Assert.Equal(GrowthRoutePickReason.ReservedSlot, s.Reason);
            Assert.Equal("第 7 魂技固定为武魂真身", s.TextZh);
            Assert.False(string.IsNullOrEmpty(s.TextEn));
        }

        [Fact]
        public void Evaluate_DefinitionMissing_WhenEntryNull()
        {
            GrowthRoutePickStatus s = GrowthRoutePickRules.Evaluate(
                null, 2, Route("W01"), null, 764, 802, Def());
            Assert.Equal(GrowthRoutePickReason.DefinitionMissing, s.Reason);
            Assert.Equal("定义已不存在", s.TextZh);
            Assert.False(string.IsNullOrEmpty(s.TextEn));
        }

        [Fact]
        public void Evaluate_ManualOnly_ForManualAcquireMode()
        {
            GrowthRoutePickRulesTestsOutcome(GrowthRoutePickReason.ManualOnly, "仅服主直授，不进路线可选",
                GrowthRoutePickRules.Evaluate(E("W01_A01a"), 2, Route("W01"), null, 764, 802, Def(SkillDefAcquireMode.Manual)));
            GrowthRoutePickRulesTestsOutcome(GrowthRoutePickReason.None, "",
                GrowthRoutePickRules.Evaluate(E("W01_A01a"), 2, Route("W01"), null, 764, 802, Def(SkillDefAcquireMode.Random)));
            GrowthRoutePickRulesTestsOutcome(GrowthRoutePickReason.None, "",
                GrowthRoutePickRules.Evaluate(E("W01_A01a"), 2, Route("W01"), null, 764, 802, Def(SkillDefAcquireMode.Fixed)));
            GrowthRoutePickRulesTestsOutcome(GrowthRoutePickReason.None, "",
                GrowthRoutePickRules.Evaluate(E("W01_A01a"), 2, Route("W01"), null, 764, 802, null));
        }

        private static void GrowthRoutePickRulesTestsOutcome(GrowthRoutePickReason expected, string textZh, GrowthRoutePickStatus actual)
        {
            Assert.Equal(expected, actual.Reason);
            if (textZh.Length > 0) Assert.Equal(textZh, actual.TextZh);
        }

        [Fact]
        public void Evaluate_OwnerRestricted_OnlyWhenViewerKnownAndDiffers()
        {
            // 池已过滤（viewer=null）⇒ 不判 owner
            GrowthRoutePickStatus pooled = GrowthRoutePickRules.Evaluate(
                E("dd_custom_1", owner: "100"), 2, Route("W01"), null, 764, 802, Def(owner: "100"));
            Assert.Equal(GrowthRoutePickReason.None, pooled.Reason);

            // 看图者就是作者 ⇒ 可选
            GrowthRoutePickStatus own = GrowthRoutePickRules.Evaluate(
                E("dd_custom_1", owner: "100"), 2, Route("W01"), null, 764, 802, Def(owner: "100"), "100");
            Assert.Equal(GrowthRoutePickReason.None, own.Reason);

            // 看图者不是作者 ⇒ OwnerRestricted
            GrowthRoutePickStatus other = GrowthRoutePickRules.Evaluate(
                E("dd_custom_1", owner: "100"), 2, Route("W01"), null, 764, 802, Def(owner: "100"), "200");
            Assert.Equal(GrowthRoutePickReason.OwnerRestricted, other.Reason);
            Assert.Equal("他人作品，无法获得", other.TextZh);
            Assert.False(string.IsNullOrEmpty(other.TextEn));
        }

        // ---------------- 2. 「只看可选」过滤 / 折叠 / 排序 ----------------

        [Fact]
        public void IsRowVisible_OnlyPickableFilter()
        {
            GrowthRoutePickStatus blocked = new GrowthRoutePickStatus { Reason = GrowthRoutePickReason.AlreadyLearned };
            GrowthRoutePickStatus ok = new GrowthRoutePickStatus { Reason = GrowthRoutePickReason.None };
            Assert.False(GrowthRoutePickRules.IsRowVisible(blocked, true));
            Assert.True(GrowthRoutePickRules.IsRowVisible(blocked, false));
            Assert.True(GrowthRoutePickRules.IsRowVisible(ok, true));
            Assert.True(GrowthRoutePickRules.IsRowVisible(ok, false));
            Assert.False(GrowthRoutePickRules.IsRowVisible(null, true));
            Assert.True(GrowthRoutePickRules.IsRowVisible(null, false));
        }

        [Theory]
        [InlineData(1, 2, true)]
        [InlineData(2, 2, true)]
        [InlineData(3, 2, false)]
        [InlineData(9, 2, false)]
        [InlineData(0, 2, true)]   // 0 钳到 1
        public void DefaultExpanded_ExpandsAtOrBelowTargetTier(int tierSlot, int targetSlot, bool expected)
        {
            Assert.Equal(expected, GrowthRoutePickRules.DefaultExpanded(tierSlot, targetSlot));
        }

        [Theory]
        [InlineData(2, 2, true)]
        [InlineData(1, 2, false)]
        [InlineData(3, 2, false)]
        public void IsCurrentTier_TruthTable(int tierSlot, int targetSlot, bool expected)
        {
            Assert.Equal(expected, GrowthRoutePickRules.IsCurrentTier(tierSlot, targetSlot));
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(1, 1)]
        [InlineData(6, 6)]
        [InlineData(9, 9)]
        [InlineData(12, 9)]
        public void TierSlotOf_UsesCsvSlotClamped(int csvSlot, int expected)
        {
            Assert.Equal(expected, GrowthRoutePickRules.TierSlotOf(E("x", csvSlot: csvSlot)));
            Assert.Equal(1, GrowthRoutePickRules.TierSlotOf(null));
        }

        [Fact]
        public void SortByTierStable_GroupsByTierKeepingPoolOrder()
        {
            var pool = new List<SkillGrantEntry>
            {
                E("t3", csvSlot: 3), null, E("t1a", csvSlot: 1), E("t2", csvSlot: 2),
                E("t1b", csvSlot: 1), E("t9", csvSlot: 9)
            };
            List<SkillGrantEntry> sorted = GrowthRoutePickRules.SortByTierStable(pool);
            Assert.Equal(new[] { "t1a", "t1b", "t2", "t3", "t9" }, sorted.ConvertAll(e => e.SkillId));
            Assert.Empty(GrowthRoutePickRules.SortByTierStable(null));
        }

        // ---------------- 3. Q9 补充：变体兄弟提示「已有变体存在」 ----------------

        [Fact]
        public void VariantHint_NoVariantGroup_NoHint()
        {
            var entry = E("W01_A01a", variant: "");
            var pool = new[] { entry, E("W01_A01b", variant: "") };
            GrowthRouteVariantHint h = GrowthRoutePickRules.VariantSiblingHint(
                entry, 1, Route("W01", "2", "W01_A01b"), pool);
            Assert.False(h.HasSibling);
            Assert.Equal("", h.HintZh);
            Assert.Equal(0, h.OtherSlot);
        }

        [Fact]
        public void VariantHint_RouteOtherSlotSameGroup_ReturnsVerbatimHint()
        {
            var a = E("W01_A01a", "剑气斩", variant: "W01_A01");
            var b = E("W01_A01b", "剑气连", variant: "W01_A01");
            var other = E("W01_A02a", "万剑归宗", variant: "W01_A02");
            var pool = new[] { a, b, other };
            // a 在槽 1，兄弟 b 在槽 5
            GrowthRouteVariantHint h = GrowthRoutePickRules.VariantSiblingHint(
                a, 1, Route("W01", "1", "W01_A01a", "5", "W01_A01b"), pool);
            Assert.True(h.HasSibling);
            Assert.Equal("W01_A01", h.VariantGroup);
            Assert.Equal(5, h.OtherSlot);
            Assert.Equal("W01_A01b", h.OtherSkillId);
            Assert.Equal("已有变体存在", h.HintZh);
            Assert.Equal(GrowthRoutePickRules.VariantSiblingHintZh, h.HintZh);
            Assert.Contains("已有变体存在", h.DetailZh);
            Assert.Contains("第5魂技", h.DetailZh);

            // 不同组不提示
            GrowthRouteVariantHint none = GrowthRoutePickRules.VariantSiblingHint(
                a, 1, Route("W01", "1", "W01_A01a", "3", "W01_A02a"), pool);
            Assert.False(none.HasSibling);
        }

        [Fact]
        public void VariantHint_SameSkillInOtherSlot_NotTreatedAsSibling()
        {
            var a = E("W01_A01a", variant: "G1");
            var pool = new[] { a };
            GrowthRouteVariantHint h = GrowthRoutePickRules.VariantSiblingHint(
                a, 1, Route("W01", "1", "W01_A01a", "2", "W01_A01a"), pool);
            Assert.False(h.HasSibling);
        }

        [Fact]
        public void VariantHint_LearnedSameGroup_WhenEntryUnlearned()
        {
            var a = E("W01_A01a", "剑气斩", variant: "W01_A01");
            var b = E("W01_A01b", "剑气连", variant: "W01_A01");
            var pool = new[] { a, b };
            var learned = new List<GrowthRouteLearnedRef> { Learned("W01_A01b", "剑气连", 2) };
            GrowthRouteVariantHint h = GrowthRoutePickRules.VariantSiblingHint(a, 1, Route("W01"), pool, learned);
            Assert.True(h.HasSibling);
            Assert.Equal(0, h.OtherSlot);
            Assert.Equal("已有变体存在", h.HintZh);
            Assert.Contains("已学会", h.DetailZh);
        }

        [Fact]
        public void VariantHint_EntryItselfLearned_DoesNotSelfHint()
        {
            var a = E("W01_A01a", "剑气斩", variant: "W01_A01");
            var pool = new[] { a };
            var learned = new List<GrowthRouteLearnedRef> { Learned("W01_A01a", "剑气斩", 1) };
            GrowthRouteVariantHint h = GrowthRoutePickRules.VariantSiblingHint(a, 1, Route("W01"), pool, learned);
            Assert.False(h.HasSibling);
        }

        [Fact]
        public void VariantHint_OtherSlotSkillNotInPool_NoHint()
        {
            var a = E("W01_A01a", variant: "G1");
            var pool = new[] { a };
            GrowthRouteVariantHint h = GrowthRoutePickRules.VariantSiblingHint(
                a, 1, Route("W01", "1", "W01_A01a", "4", "UNKNOWN_ID"), pool);
            Assert.False(h.HasSibling);
        }
    }
}
