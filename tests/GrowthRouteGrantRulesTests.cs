using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 可视化成长路线 · B1（2026-12-23）：授予决策纯函数真值表（spec §3.2 / §5.2）。
    public sealed class GrowthRouteGrantRulesTests
    {
        private static SkillGrantEntry E(string id, string name = null, int minYear = 0, int fixedRing = 0,
            int minRing = 1, float weight = 1f, string variant = "", string type = "active", int csvSlot = 1)
        {
            return new SkillGrantEntry
            {
                SkillId = id,
                WuhunId = "W01",
                Type = type,
                School = "强攻",
                Name = name ?? id,
                CsvSlot = csvSlot,
                MinRing = minRing,
                FixedRing = fixedRing,
                MinYear = minYear,
                Weight = weight,
                VariantGroup = variant
            };
        }

        private static GrowthRouteState Route(string wuhun, params string[] slotPairs)
        {
            var s = new GrowthRouteState { WuhunId = wuhun };
            for (int i = 0; i + 1 < slotPairs.Length; i += 2) s.Slots[int.Parse(slotPairs[i])] = slotPairs[i + 1];
            return s;
        }

        private static Func<SkillGrantEntry, bool> Learned(params string[] ids)
        {
            var set = new HashSet<string>(ids, StringComparer.Ordinal);
            return e => e != null && set.Contains(e.SkillId ?? "");
        }

        [Fact]
        public void Decide_NoRoute_WhenRouteWuhunEmpty()
        {
            var pool = new[] { E("W01_A01a") };
            var s = Route("");
            s.Slots[1] = "W01_A01a";
            GrowthRouteGrantDecision d = GrowthRouteGrantRules.Decide(s.WuhunId, s.Slots, "W01", 1, 5000, pool, null);
            Assert.Equal(GrowthRouteMiss.NoRoute, d.Miss);
            Assert.Null(d.Entry);
            Assert.False(d.IsHit);
        }

        [Fact]
        public void Decide_WrongWuhun_WhenRouteBelongsToOtherOrCurrentEmpty()
        {
            var pool = new[] { E("W02_A01a") };
            GrowthRouteGrantDecision d1 = GrowthRouteGrantRules.Decide("W01", Route("W01", "1", "W02_A01a").Slots, "W02", 1, 5000, pool, null);
            Assert.Equal(GrowthRouteMiss.WrongWuhun, d1.Miss);
            Assert.Null(d1.Entry);
            GrowthRouteGrantDecision d2 = GrowthRouteGrantRules.Decide("W01", Route("W01", "1", "W01_A01a").Slots, "", 1, 5000, pool, null);
            Assert.Equal(GrowthRouteMiss.WrongWuhun, d2.Miss);
            GrowthRouteGrantDecision d3 = GrowthRouteGrantRules.Decide("W01", Route("W01", "1", "W01_A01a").Slots, null, 1, 5000, pool, null);
            Assert.Equal(GrowthRouteMiss.WrongWuhun, d3.Miss);
        }

        [Fact]
        public void Decide_ReservedSlot_WhenRingOrderIsSeven()
        {
            var pool = new[] { E("W01_A01a") };
            string[] slots = new string[10];
            slots[7] = "W01_A01a";
            GrowthRouteGrantDecision d = GrowthRouteGrantRules.Decide("W01", slots, "W01", 7, 50000, pool, null);
            Assert.Equal(GrowthRouteMiss.ReservedSlot, d.Miss);
            Assert.Null(d.Entry);
            // 原始 0 环钳到 1 环，不会落 ReservedSlot
            GrowthRouteGrantDecision d0 = GrowthRouteGrantRules.Decide("W01", slots, "W01", 0, 423, pool, null);
            Assert.Equal(GrowthRouteMiss.EmptySlot, d0.Miss);
        }

        [Fact]
        public void Decide_EmptySlot_WhenSlotEmptyOrArrayNullOrShort()
        {
            var pool = new[] { E("W01_A01a") };
            Assert.Equal(GrowthRouteMiss.EmptySlot,
                GrowthRouteGrantRules.Decide("W01", Route("W01").Slots, "W01", 2, 423, pool, null).Miss);
            Assert.Equal(GrowthRouteMiss.EmptySlot,
                GrowthRouteGrantRules.Decide("W01", null, "W01", 2, 423, pool, null).Miss);
            Assert.Equal(GrowthRouteMiss.EmptySlot,
                GrowthRouteGrantRules.Decide("W01", new string[3], "W01", 2, 423, pool, null).Miss);
        }

        [Fact]
        public void Decide_SkillNotFound_WhenMissingFromPoolOrCaseDiffersOrPoolNull()
        {
            var pool = new[] { E("W01_A01a") };
            string[] slots = Route("W01", "1", "W01_A06a").Slots;
            Assert.Equal(GrowthRouteMiss.SkillNotFound,
                GrowthRouteGrantRules.Decide("W01", slots, "W01", 1, 423, pool, null).Miss);
            string[] lower = Route("W01", "1", "w01_a01a").Slots;
            Assert.Equal(GrowthRouteMiss.SkillNotFound,
                GrowthRouteGrantRules.Decide("W01", lower, "W01", 1, 423, pool, null).Miss);
            string[] hitSlot = Route("W01", "1", "W01_A01a").Slots;
            Assert.Equal(GrowthRouteMiss.SkillNotFound,
                GrowthRouteGrantRules.Decide("W01", hitSlot, "W01", 1, 423, null, null).Miss);
        }

        [Fact]
        public void Decide_AlreadyLearned_BlocksRepeatGrant()
        {
            var pool = new[] { E("W01_A01a", "剑气斩") };
            string[] slots = Route("W01", "1", "W01_A01a").Slots;
            GrowthRouteGrantDecision d = GrowthRouteGrantRules.Decide("W01", slots, "W01", 1, 423, pool, Learned("W01_A01a"));
            Assert.Equal(GrowthRouteMiss.AlreadyLearned, d.Miss);
            Assert.Null(d.Entry);
        }

        [Fact]
        public void Decide_MinYearUnmet_UsesPassedRingYear()
        {
            SkillGrantEntry high = E("W01_A09a", minYear: 4);   // 十万年档
            var pool = new[] { high };
            string[] slots = Route("W01", "1", "W01_A09a").Slots;
            GrowthRouteGrantDecision low = GrowthRouteGrantRules.Decide("W01", slots, "W01", 1, 5000, pool, null);
            Assert.Equal(GrowthRouteMiss.MinYearUnmet, low.Miss);
            GrowthRouteGrantDecision zeroYear = GrowthRouteGrantRules.Decide("W01", slots, "W01", 1, 0, pool, null);
            Assert.Equal(GrowthRouteMiss.MinYearUnmet, zeroYear.Miss);
            GrowthRouteGrantDecision ok = GrowthRouteGrantRules.Decide("W01", slots, "W01", 1, 100000, pool, null);
            Assert.Equal(GrowthRouteMiss.None, ok.Miss);
            Assert.Same(high, ok.Entry);
            Assert.True(ok.IsHit);
        }

        [Fact]
        public void Decide_Hit_ReturnsFirstOrdinalMatch()
        {
            var first = E("W01_A01a", "甲");
            var second = E("W01_A01a", "乙");
            var pool = new[] { E("W01_A02a"), first, second };
            string[] slots = Route("W01", "3", "W01_A01a").Slots;
            GrowthRouteGrantDecision d = GrowthRouteGrantRules.Decide("W01", slots, "W01", 3, 1760, pool, null);
            Assert.Equal(GrowthRouteMiss.None, d.Miss);
            Assert.Same(first, d.Entry);
            Assert.True(d.IsHit);
        }

        [Fact]
        public void Decide_RingOrderIsClampedTo1Through9()
        {
            var pool = new[] { E("W01_A01a"), E("W01_A09a") };
            string[] slots = Route("W01", "1", "W01_A01a", "9", "W01_A09a").Slots;
            GrowthRouteGrantDecision low = GrowthRouteGrantRules.Decide("W01", slots, "W01", -5, 423, pool, null);
            Assert.Equal("W01_A01a", low.Entry.SkillId);
            GrowthRouteGrantDecision high = GrowthRouteGrantRules.Decide("W01", slots, "W01", 99, 1500000, pool, null);
            Assert.Equal("W01_A09a", high.Entry.SkillId);
        }

        [Fact]
        public void Decide_RouteWinsOverFixedRing_SameSlot_AndEmptySlotFallsBackToFindFixed()
        {
            // 路线优先：同槽既排了 X，池里又有 fixed_ring=同环 的 Y ⇒ Decide 命中 X
            var x = E("W01_A01a", "路线技");
            var y = E("W01_A06a", "必定技", fixedRing: 2);
            var pool = new[] { x, y };
            string[] slots = Route("W01", "2", "W01_A01a").Slots;
            GrowthRouteGrantDecision routeHit = GrowthRouteGrantRules.Decide("W01", slots, "W01", 2, 764, pool, null);
            Assert.Equal(GrowthRouteMiss.None, routeHit.Miss);
            Assert.Equal("W01_A01a", routeHit.Entry.SkillId);

            // 同类槽路线为空 ⇒ 走老逻辑 FindFixed 仍命中 Y（空槽逐位等价老规则）
            string[] empty = Route("W01").Slots;
            GrowthRouteGrantDecision miss = GrowthRouteGrantRules.Decide("W01", empty, "W01", 2, 764, pool, null);
            Assert.Equal(GrowthRouteMiss.EmptySlot, miss.Miss);
            int dup;
            SkillGrantEntry fixedHit = SkillGrantRules.FindFixed(pool, 2, out dup, 764);
            Assert.Same(y, fixedHit);
            Assert.Equal(0, dup);
        }

        [Fact]
        public void Decide_IgnoresVariantGroupWeightAndMinRing_LockedCurrentRule()
        {
            // Q4/Q9 口径锁：路线是显式直授 ⇒ 不受 variant_group / weight / min_ring 影响
            var entry = E("W01_A05a", variant: "G1", weight: 0f, minRing: 9);
            var sibling = E("W01_A05b", variant: "G1");
            var pool = new[] { sibling, entry };
            string[] slots = Route("W01", "1", "W01_A05a").Slots;
            GrowthRouteGrantDecision d = GrowthRouteGrantRules.Decide("W01", slots, "W01", 1, 423, pool, null);
            Assert.Equal(GrowthRouteMiss.None, d.Miss);
            Assert.Same(entry, d.Entry);
        }

        [Theory]
        [InlineData(GrowthRouteMiss.None, false)]
        [InlineData(GrowthRouteMiss.NoRoute, false)]
        [InlineData(GrowthRouteMiss.EmptySlot, false)]
        [InlineData(GrowthRouteMiss.WrongWuhun, false)]
        [InlineData(GrowthRouteMiss.ReservedSlot, true)]
        [InlineData(GrowthRouteMiss.SkillNotFound, true)]
        [InlineData(GrowthRouteMiss.AlreadyLearned, true)]
        [InlineData(GrowthRouteMiss.MinYearUnmet, true)]
        public void IsAuditWarn_TruthTable(GrowthRouteMiss miss, bool expected)
        {
            Assert.Equal(expected, GrowthRouteGrantRules.IsAuditWarn(miss));
        }

        [Theory]
        [InlineData(GrowthRouteMiss.None)]
        [InlineData(GrowthRouteMiss.NoRoute)]
        [InlineData(GrowthRouteMiss.WrongWuhun)]
        [InlineData(GrowthRouteMiss.EmptySlot)]
        [InlineData(GrowthRouteMiss.ReservedSlot)]
        [InlineData(GrowthRouteMiss.SkillNotFound)]
        [InlineData(GrowthRouteMiss.AlreadyLearned)]
        [InlineData(GrowthRouteMiss.MinYearUnmet)]
        public void MissTextZh_NoneIsEmpty_OthersHaveChineseText(GrowthRouteMiss miss)
        {
            string text = GrowthRouteGrantRules.MissTextZh(miss);
            if (miss == GrowthRouteMiss.None) Assert.Equal("", text);
            else Assert.False(string.IsNullOrEmpty(text));
        }

        [Fact]
        public void FindEntryById_NullSafeAndOrdinal()
        {
            var pool = new[] { null, E("a"), E("A") };
            Assert.Null(GrowthRouteGrantRules.FindEntryById(null, "a"));
            Assert.Null(GrowthRouteGrantRules.FindEntryById(pool, null));
            Assert.Null(GrowthRouteGrantRules.FindEntryById(pool, "b"));
            Assert.Equal("a", GrowthRouteGrantRules.FindEntryById(pool, "a").SkillId);
            Assert.Equal("A", GrowthRouteGrantRules.FindEntryById(pool, "A").SkillId);
        }

        // ============================================================================================
        // B5 · M1（2026-12-23）：招牌名额豁免集 = fixedIds ∪ 路线非空槽 skillId
        // ============================================================================================

        [Fact]
        public void SignatureExemptIds_NoRouteOrNull_EqualsFixedIdsContent()
        {
            var fixedIds = new List<string> { "W01_A01a", "W01_A02a" };
            List<string> noRoute = GrowthRouteGrantRules.SignatureExemptIds(fixedIds, null);
            List<string> emptyRoute = GrowthRouteGrantRules.SignatureExemptIds(fixedIds, GrowthRouteRules.CreateEmptySlotArray());
            foreach (List<string> got in new[] { noRoute, emptyRoute })
            {
                Assert.Equal(2, got.Count);
                Assert.Contains("W01_A01a", got);
                Assert.Contains("W01_A02a", got);
            }
            Assert.Empty(GrowthRouteGrantRules.SignatureExemptIds(null, null));
        }

        [Fact]
        public void SignatureExemptIds_UnionsRouteSlots_SkipsEmptyAndSlot7_AndDoesNotMutateInput()
        {
            var fixedIds = new List<string> { "W01_A02a" };
            string[] slots = GrowthRouteRules.CreateEmptySlotArray();
            slots[1] = "W01_A01a";
            slots[7] = "W01_TB";          // 第 7 槽固定真身、不参与路线 ⇒ 不得入豁免集
            slots[9] = "W01_A09a";
            List<string> got = GrowthRouteGrantRules.SignatureExemptIds(fixedIds, slots);
            Assert.Equal(3, got.Count);
            Assert.Contains("W01_A02a", got);
            Assert.Contains("W01_A01a", got);
            Assert.Contains("W01_A09a", got);
            Assert.DoesNotContain("W01_TB", got);
            Assert.Single(fixedIds);      // 入参未被修改
        }

        [Fact]
        public void SignatureExemptIds_FeedsNeedsSignature_RouteActiveDoesNotConsumeSignature()
        {
            // 语义锁：唯一已学主动是「路线直授的非 fixed 主动」时，并入豁免集后招牌名额仍欠（NeedsSignature=true）；
            // 不并入（旧行为）则被当成普通主动 ⇒ 招牌名额被永久吃掉（NeedsSignature=false）——这就是 M1 的真 bug。
            string[] routeSlots = GrowthRouteRules.CreateEmptySlotArray();
            routeSlots[1] = "W01_A03a";
            var fixedIds = new List<string> { "W01_A02a" };
            var learnedActives = new[] { "W01_A03a" };

            Assert.False(SkillGrantRules.NeedsSignature(learnedActives, fixedIds));
            Assert.True(SkillGrantRules.NeedsSignature(learnedActives,
                GrowthRouteGrantRules.SignatureExemptIds(fixedIds, routeSlots)));

            // 路线上学到的之外又学了普通主动 ⇒ 招牌仍然算已兼现
            Assert.False(SkillGrantRules.NeedsSignature(new[] { "W01_A03a", "W01_A04a" },
                GrowthRouteGrantRules.SignatureExemptIds(fixedIds, routeSlots)));
        }
    }
}
