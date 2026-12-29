using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 可视化成长路线 · B1（2026-12-23）：工坊 fixed_ring 保存联动纯规则（spec §5.1 / Q14）。
    public sealed class GrowthRouteForgeRulesTests
    {
        private static GrowthRouteState Route(string wuhun, params string[] slotPairs)
        {
            var s = new GrowthRouteState { WuhunId = wuhun };
            for (int i = 0; i + 1 < slotPairs.Length; i += 2) s.Slots[int.Parse(slotPairs[i])] = slotPairs[i + 1];
            return s;
        }

        private static Func<string, string> Names()
        {
            return id =>
            {
                if (id == "W01_A06a") return "格挡反击";
                if (id == "W01_A01a") return "剑气斩";
                return "";
            };
        }

        // ---------------- 文案逐字锁 ----------------

        [Fact]
        public void HintTexts_Verbatim()
        {
            Assert.Equal("路线上已有 剑气斩，保存会替换掉",
                GrowthRouteForgeRules.FixedRingRouteConflictHint("剑气斩"));
            Assert.Equal("路线上已有 ，保存会替换掉",
                GrowthRouteForgeRules.FixedRingRouteConflictHint(null));
            Assert.Equal("第 3 魂技已获得（格挡反击），路线不可改（不影响该定义）",
                GrowthRouteForgeRules.SlotAcquiredHintZh(3, "格挡反击"));
            Assert.Equal("原必定技：格挡反击（被路线覆盖）",
                GrowthRouteForgeRules.CoveredFixedHintZh("格挡反击"));
        }

        // ---------------- 不联动分支 ----------------

        [Theory]
        [InlineData(0)]
        [InlineData(7)]
        [InlineData(-1)]
        [InlineData(10)]
        public void Evaluate_NoLinkage_WhenFixedRingInvalidOrTrueBodySlot(int fixedRing)
        {
            GrowthRouteForgeDecision d = GrowthRouteForgeRules.Evaluate(
                fixedRing, "W01", "W01_A01a", "剑法", "W01",
                Route("W01", "1", "W01_A06a"), "", "", Names());
            Assert.Equal(GrowthRouteForgeEffect.None, d.Effect);
            Assert.Equal("", d.HintZh);
            Assert.False(d.Warn);
            Assert.False(d.ShouldSetRouteSlot);
        }

        [Fact]
        public void Evaluate_NoLinkage_WhenNotAwakenedOrWrongWuhun()
        {
            GrowthRouteState route = Route("W01", "3", "W01_A06a");
            GrowthRouteForgeDecision drows = GrowthRouteForgeRules.Evaluate(
                3, "W01", "W01_A01a", "剑法", "", route, "", "", Names());
            Assert.Equal(GrowthRouteForgeEffect.None, drows.Effect);
            Assert.Equal("", drows.HintZh);

            GrowthRouteForgeDecision dwrong = GrowthRouteForgeRules.Evaluate(
                3, "W01", "W01_A01a", "剑法", "W02", route, "", "", Names());
            Assert.Equal(GrowthRouteForgeEffect.None, dwrong.Effect);
            Assert.Equal("", dwrong.HintZh);
        }

        [Fact]
        public void Evaluate_NoLinkage_WhenRouteSlotEmpty_OrRouteBelongsToOtherWuhun()
        {
            GrowthRouteForgeDecision empty = GrowthRouteForgeRules.Evaluate(
                3, "W01", "W01_A01a", "剑法", "W01", Route("W01"), "", "", Names());
            Assert.Equal(GrowthRouteForgeEffect.None, empty.Effect);
            Assert.Equal("", empty.HintZh);
            Assert.False(empty.ShouldSetRouteSlot);

            GrowthRouteForgeDecision otherRoute = GrowthRouteForgeRules.Evaluate(
                3, "W01", "W01_A01a", "剑法", "W01", Route("W02", "3", "W01_A06a"), "", "", Names());
            Assert.Equal(GrowthRouteForgeEffect.None, otherRoute.Effect);
            Assert.False(otherRoute.ShouldSetRouteSlot);

            GrowthRouteForgeDecision nullRoute = GrowthRouteForgeRules.Evaluate(
                3, "W01", "W01_A01a", "剑法", "W01", null, "", "", Names());
            Assert.Equal(GrowthRouteForgeEffect.None, nullRoute.Effect);
        }

        // ---------------- 替换已安排 / 同技能 / 已获得 ----------------

        [Fact]
        public void Evaluate_ReplaceExistingRouteSlot_HintAndShouldSet()
        {
            GrowthRouteForgeDecision d = GrowthRouteForgeRules.Evaluate(
                3, "W01", "W01_A01a", "剑气新", "W01",
                Route("W01", "3", "W01_A06a", "5", "W01_A05a"), "", "", Names());
            Assert.Equal(GrowthRouteForgeEffect.ReplaceSlot, d.Effect);
            Assert.Equal(3, d.Slot);
            Assert.Equal("W01_A06a", d.ExistingSkillId);
            Assert.Equal("格挡反击", d.ExistingSkillName);
            Assert.Equal("W01_A01a", d.NewSkillId);
            Assert.Equal("路线上已有 格挡反击，保存会替换掉", d.HintZh);
            Assert.True(d.Warn);
            Assert.True(d.ShouldSetRouteSlot);
        }

        [Fact]
        public void Evaluate_SameSkillAlreadyInSlot_NoHintNoChange()
        {
            GrowthRouteForgeDecision d = GrowthRouteForgeRules.Evaluate(
                3, "W01", "W01_A06a", "格挡反击", "W01",
                Route("W01", "3", "W01_A06a"), "", "", Names());
            Assert.Equal(GrowthRouteForgeEffect.SameSkill, d.Effect);
            Assert.Equal("", d.HintZh);
            Assert.False(d.Warn);
            Assert.False(d.ShouldSetRouteSlot);
        }

        [Fact]
        public void Evaluate_SlotAcquired_DoesNotTouchRoute_UsesAcquiredHint()
        {
            GrowthRouteForgeDecision d = GrowthRouteForgeRules.Evaluate(
                3, "W01", "W01_A01a", "剑法", "W01",
                Route("W01", "3", "W01_A06a"), "W01_A06a", "格挡反击", Names());
            Assert.Equal(GrowthRouteForgeEffect.SlotAcquired, d.Effect);
            Assert.Equal(3, d.Slot);
            Assert.Equal("第 3 魂技已获得（格挡反击），路线不可改（不影响该定义）", d.HintZh);
            Assert.True(d.Warn);
            Assert.False(d.ShouldSetRouteSlot);
        }

        [Fact]
        public void Evaluate_SlotAcquired_FallsBackToIdWhenNameEmpty()
        {
            GrowthRouteForgeDecision d = GrowthRouteForgeRules.Evaluate(
                1, "W01", "W01_A01a", "剑法", "W01", Route("W01"), "W01_A01b", "", Names());
            Assert.Equal(GrowthRouteForgeEffect.SlotAcquired, d.Effect);
            Assert.Equal("第 1 魂技已获得（W01_A01b），路线不可改（不影响该定义）", d.HintZh);
        }

        [Fact]
        public void Evaluate_NameResolverNull_FallsBackToSkillId()
        {
            GrowthRouteForgeDecision d = GrowthRouteForgeRules.Evaluate(
                3, "W01", "W01_A01a", "剑法", "W01",
                Route("W01", "3", "W01_A06a"), "", "", null);
            Assert.Equal(GrowthRouteForgeEffect.ReplaceSlot, d.Effect);
            Assert.Equal("W01_A06a", d.ExistingSkillName);
            Assert.Equal("路线上已有 W01_A06a，保存会替换掉", d.HintZh);
        }

        // ---------------- 保存后写槽的纯规则 ----------------

        [Fact]
        public void ApplyDecisionToRoute_WritesSlot_WhenReplaceSlot()
        {
            GrowthRouteState route = Route("W01", "3", "W01_A06a", "5", "W01_A05a");
            GrowthRouteForgeDecision d = GrowthRouteForgeRules.Evaluate(
                3, "W01", "W01_A01a", "剑法", "W01", route, "", "", Names());
            Assert.True(GrowthRouteForgeRules.ApplyDecisionToRoute(route, d));
            Assert.Equal("W01_A01a", route.Slots[3]);
            Assert.Equal("W01_A05a", route.Slots[5]);
            // 幂等：再应用一次无改动
            Assert.False(GrowthRouteForgeRules.ApplyDecisionToRoute(route, d));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void ApplyDecisionToRoute_OnlyWritesForReplaceSlot(int effect)
        {
            GrowthRouteState route = Route("W01", "3", "W01_A06a");
            var d = new GrowthRouteForgeDecision
            {
                Effect = (GrowthRouteForgeEffect)effect,
                Slot = 3,
                NewSkillId = "W01_A01a",
                ShouldSetRouteSlot = effect == (int)GrowthRouteForgeEffect.ReplaceSlot
            };
            bool changed = GrowthRouteForgeRules.ApplyDecisionToRoute(route, d);
            Assert.Equal(effect == (int)GrowthRouteForgeEffect.ReplaceSlot, changed);
            Assert.Equal(changed ? "W01_A01a" : "W01_A06a", route.Slots[3]);
        }

        [Fact]
        public void ApplyDecisionToRoute_RefusesReservedSlot_AndNullSafe()
        {
            GrowthRouteState route = Route("W01");
            var d = new GrowthRouteForgeDecision
            {
                Effect = GrowthRouteForgeEffect.ReplaceSlot,
                Slot = 7,
                NewSkillId = "W01_A01a",
                ShouldSetRouteSlot = true
            };
            Assert.False(GrowthRouteForgeRules.ApplyDecisionToRoute(route, d));
            Assert.Equal("", route.Slots[7]);
            Assert.False(GrowthRouteForgeRules.ApplyDecisionToRoute(null, d));
            Assert.False(GrowthRouteForgeRules.ApplyDecisionToRoute(route, null));
        }
    }
}
