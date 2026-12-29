using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B9: controlled op-table extension (food strong/weak, Mastery, Overlay, RemoveRing) +
    // diff derivation + id reconciliation rules (pure Core direct tests).
    public sealed class WorldStoreB9RulesTests
    {
        private static Dictionary<string, string> P(params string[] kv)
        {
            var d = new Dictionary<string, string>(System.StringComparer.Ordinal);
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        private static Dictionary<string, string> Food(params string[] kv)
        {
            var d = new Dictionary<string, string>(System.StringComparer.Ordinal);
            for (int i = 0; i < WorldProfileFoodKeys.FixedKeys.Length; i++) d[WorldProfileFoodKeys.FixedKeys[i]] = "";
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        private static WorldMutationResult ApplyFood(SoulSaveData data, Dictionary<string, string> food, int op, Dictionary<string, string> p)
        {
            return WorldMutationRules.Apply(data, food, op, p, new WorldMutationLimits());
        }

        [Fact]
        public void WeakOp_Classification_IncludesFoodCooldownsOnly()
        {
            Assert.True(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpSetFoodCooldowns));
            Assert.False(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpSetActiveFoods));
            Assert.False(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpSetMastery));
            Assert.False(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpSetPresentationOverlay));
            Assert.False(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpRemoveRing));
            Assert.True(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpSetSpirit));
            Assert.True(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpClearCooldowns));
        }

        [Fact]
        public void FoodOps_ActiveFoodsStrong_AppliesAndValidates()
        {
            SoulSaveData d = new SoulSaveData();
            Dictionary<string, string> food = Food();
            WorldMutationResult r = ApplyFood(d, food, WorldMutationOps.OpSetActiveFoods, P("activeFoods", "blood_sausage|1|10"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("blood_sausage|1|10", food[WorldProfileFoodKeys.KeyActiveFoods]);
            // clear
            Assert.True(ApplyFood(d, food, WorldMutationOps.OpSetActiveFoods, P("activeFoods", "")).Ok);
            Assert.Equal("", food[WorldProfileFoodKeys.KeyActiveFoods]);
            // missing param
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, food, WorldMutationOps.OpSetActiveFoods, P()).ErrorCode);
            // newline rejected
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                ApplyFood(d, food, WorldMutationOps.OpSetActiveFoods, P("activeFoods", "a\nb")).ErrorCode);
            // too long rejected
            string longText = new string('x', WorldFoodProfileRules.MaxActiveFoodsLength + 1);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                ApplyFood(d, food, WorldMutationOps.OpSetActiveFoods, P("activeFoods", longText)).ErrorCode);
            // null food rejected
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                WorldMutationRules.Apply(d, null, WorldMutationOps.OpSetActiveFoods, P("activeFoods", "x"), new WorldMutationLimits()).ErrorCode);
        }

        [Fact]
        public void FoodOps_CooldownsWeak_ReplacesCooldownKeysAndValidates()
        {
            SoulSaveData d = new SoulSaveData();
            Dictionary<string, string> food = Food(WorldProfileFoodKeys.KeyActiveFoods, "keepme");
            food[WorldProfileFoodKeys.KeyElixirCdPrefix + "old_recipe"] = "99";
            string json = WorldMutationWire.SerializeStringMap(new Dictionary<string, string>(System.StringComparer.Ordinal)
            {
                { WorldProfileFoodKeys.KeyElixirReadyAt, "123.5" },
                { WorldProfileFoodKeys.KeyMeadWindowEndsAt, "200" },
                { WorldProfileFoodKeys.KeyElixirCdPrefix + "fury_drink", "300" }
            });
            WorldMutationResult r = ApplyFood(d, food, WorldMutationOps.OpSetFoodCooldowns, P("foodCooldownsJson", json));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("123.5", food[WorldProfileFoodKeys.KeyElixirReadyAt]);
            Assert.Equal("200", food[WorldProfileFoodKeys.KeyMeadWindowEndsAt]);
            Assert.Equal("300", food[WorldProfileFoodKeys.KeyElixirCdPrefix + "fury_drink"]);
            Assert.False(food.ContainsKey(WorldProfileFoodKeys.KeyElixirCdPrefix + "old_recipe"));
            // active foods untouched by weak op
            Assert.Equal("keepme", food[WorldProfileFoodKeys.KeyActiveFoods]);
            // clear via empty map
            Assert.True(ApplyFood(d, food, WorldMutationOps.OpSetFoodCooldowns, P("foodCooldownsJson", "{}")).Ok);
            Assert.Equal("", food[WorldProfileFoodKeys.KeyElixirReadyAt]);
            Assert.False(food.ContainsKey(WorldProfileFoodKeys.KeyElixirCdPrefix + "fury_drink"));
            Assert.Equal("keepme", food[WorldProfileFoodKeys.KeyActiveFoods]);
        }

        [Fact]
        public void FoodOps_CooldownsWeak_DomainRejections()
        {
            SoulSaveData d = new SoulSaveData();
            string badKey = WorldMutationWire.SerializeStringMap(new Dictionary<string, string>(System.StringComparer.Ordinal)
            { { WorldProfileFoodKeys.KeyActiveFoods, "x" } });
            string neg = WorldMutationWire.SerializeStringMap(new Dictionary<string, string>(System.StringComparer.Ordinal)
            { { WorldProfileFoodKeys.KeyElixirReadyAt, "-1" } });
            string nan = WorldMutationWire.SerializeStringMap(new Dictionary<string, string>(System.StringComparer.Ordinal)
            { { WorldProfileFoodKeys.KeyElixirReadyAt, "NaN" } });
            string abc = WorldMutationWire.SerializeStringMap(new Dictionary<string, string>(System.StringComparer.Ordinal)
            { { WorldProfileFoodKeys.KeyElixirReadyAt, "abc" } });
            string notJson = "not-json";
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetFoodCooldowns, P("foodCooldownsJson", badKey)).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetFoodCooldowns, P("foodCooldownsJson", neg)).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetFoodCooldowns, P("foodCooldownsJson", nan)).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetFoodCooldowns, P("foodCooldownsJson", abc)).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetFoodCooldowns, P("foodCooldownsJson", notJson)).ErrorCode);
            // prefix entry count cap (16 allowed, 17 rejected)
            var many = new Dictionary<string, string>(System.StringComparer.Ordinal);
            for (int i = 0; i < WorldFoodProfileRules.MaxCooldownEntries; i++)
                many[WorldProfileFoodKeys.KeyElixirCdPrefix + "r" + i] = "10";
            Assert.True(ApplyFood(d, Food(), WorldMutationOps.OpSetFoodCooldowns,
                P("foodCooldownsJson", WorldMutationWire.SerializeStringMap(many))).Ok);
            many[WorldProfileFoodKeys.KeyElixirCdPrefix + "r16"] = "10";
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetFoodCooldowns,
                P("foodCooldownsJson", WorldMutationWire.SerializeStringMap(many))).ErrorCode);
        }

        [Fact]
        public void OpSetMastery_SetsAndValidatesDomain()
        {
            SoulSaveData d = new SoulSaveData { Mastery = 10f };
            Assert.True(ApplyFood(d, Food(), WorldMutationOps.OpSetMastery, P("mastery", "55.5")).Ok);
            Assert.Equal(55.5f, d.Mastery, 3);
            Assert.True(ApplyFood(d, Food(), WorldMutationOps.OpSetMastery, P("mastery", "0")).Ok);
            Assert.Equal(0f, d.Mastery);
            Assert.True(ApplyFood(d, Food(), WorldMutationOps.OpSetMastery, P("mastery", "100")).Ok);
            Assert.Equal(100f, d.Mastery);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetMastery, P("mastery", "-0.1")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetMastery, P("mastery", "100.1")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetMastery, P("mastery", "NaN")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetMastery, P("mastery", "abc")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetMastery, P()).ErrorCode);
            Assert.Equal(100f, d.Mastery);
        }

        [Fact]
        public void OpSetPresentationOverlay_SetsAndClears()
        {
            SoulSaveData d = new SoulSaveData();
            Assert.True(ApplyFood(d, Food(), WorldMutationOps.OpSetPresentationOverlay, P("overlay", "W01_A01a|a|b|1|1|||1|3")).Ok);
            Assert.Equal("W01_A01a|a|b|1|1|||1|3", d.PresentationOverlayText);
            Assert.True(ApplyFood(d, Food(), WorldMutationOps.OpSetPresentationOverlay, P("overlay", "")).Ok);
            Assert.Equal("", d.PresentationOverlayText);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpSetPresentationOverlay, P()).ErrorCode);
            string huge = new string('x', 16385);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                ApplyFood(d, Food(), WorldMutationOps.OpSetPresentationOverlay, P("overlay", huge)).ErrorCode);
        }

        [Fact]
        public void OpRemoveRing_RemovesSlotAndClampsLevelCap()
        {
            var d = new SoulSaveData { Level = 35, Exp = 12f, SoulId = "W01", SoulCategory = "weapon" };
            d.Rings.Add(new AbsorbedRingRecord { Slot = 1, Year = 100 });
            d.Rings.Add(new AbsorbedRingRecord { Slot = 2, Year = 200 });
            d.Rings.Add(new AbsorbedRingRecord { Slot = 3, Year = 300 });
            // 3 rings cap=40 (level 35 valid); removing one leaves 2 rings -> cap=30 -> clamp + exp zeroed
            WorldMutationResult r = ApplyFood(d, Food(), WorldMutationOps.OpRemoveRing, P("slot", "3"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal(2, d.Rings.Count);
            Assert.DoesNotContain(d.Rings, x => x.Slot == 3);
            Assert.Equal(SoulProgression.LevelCap(2, 99), d.Level);
            Assert.Equal(0f, d.Exp);
            // removing non-existent slot rejected and data intact
            int levelBefore = d.Level;
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpRemoveRing, P("slot", "3")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpRemoveRing, P("slot", "0")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpRemoveRing, P("slot", "99")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, ApplyFood(d, Food(), WorldMutationOps.OpRemoveRing, P()).ErrorCode);
            Assert.Equal(levelBefore, d.Level);
            // under cap untouched level/exp
            var d2 = new SoulSaveData { Level = 5, Exp = 7f, SoulId = "W01", SoulCategory = "weapon" };
            d2.Rings.Add(new AbsorbedRingRecord { Slot = 1, Year = 100 });
            d2.Rings.Add(new AbsorbedRingRecord { Slot = 2, Year = 200 });
            Assert.True(ApplyFood(d2, Food(), WorldMutationOps.OpRemoveRing, P("slot", "2")).Ok);
            Assert.Equal(5, d2.Level);
            Assert.Equal(7f, d2.Exp);
        }

        [Fact]
        public void FoodProfileRules_Extract_Project_FullVsPreserveCooldowns()
        {
            var custom = new Dictionary<string, string>(System.StringComparer.Ordinal)
            {
                { "dd_level", "10" },
                { WorldProfileFoodKeys.KeyActiveFoods, "mealA" },
                { WorldProfileFoodKeys.KeyElixirReadyAt, "111" },
                { WorldProfileFoodKeys.KeyElixirCdPrefix + "a", "222" },
                { "someVanillaKey", "keep" }
            };
            Dictionary<string, string> snap = WorldFoodProfileRules.ExtractFromCustomData(custom);
            Assert.Equal("mealA", snap[WorldProfileFoodKeys.KeyActiveFoods]);
            Assert.Equal("111", snap[WorldProfileFoodKeys.KeyElixirReadyAt]);
            Assert.Equal("222", snap[WorldProfileFoodKeys.KeyElixirCdPrefix + "a"]);
            Assert.False(snap.ContainsKey("dd_level"));
            Assert.False(snap.ContainsKey("someVanillaKey"));
            Assert.Equal(4, WorldProfileFoodKeys.FixedKeys.Length);
            // authoritative food (server): active=mealB, cooldown=999
            Dictionary<string, string> auth = Food(
                WorldProfileFoodKeys.KeyActiveFoods, "mealB",
                WorldProfileFoodKeys.KeyElixirReadyAt, "999");
            // strong ack / rollback: preserve local cooldowns, overwrite active foods only
            WorldFoodProfileRules.ApplyToCustomData(custom, auth, true);
            Assert.Equal("mealB", custom[WorldProfileFoodKeys.KeyActiveFoods]);
            Assert.Equal("111", custom[WorldProfileFoodKeys.KeyElixirReadyAt]);
            Assert.Equal("222", custom[WorldProfileFoodKeys.KeyElixirCdPrefix + "a"]);
            Assert.Equal("10", custom["dd_level"]);
            Assert.Equal("keep", custom["someVanillaKey"]);
            // ProfileSync / full apply: cooldowns replaced wholesale, non-food keys untouched
            WorldFoodProfileRules.ApplyToCustomData(custom, auth, false);
            Assert.Equal("999", custom[WorldProfileFoodKeys.KeyElixirReadyAt]);
            Assert.False(custom.ContainsKey(WorldProfileFoodKeys.KeyElixirCdPrefix + "a"));
            Assert.Equal("10", custom["dd_level"]);
            // comparisons
            Assert.True(WorldFoodProfileRules.MapsEqual(Food(WorldProfileFoodKeys.KeyActiveFoods, "x"),
                Food(WorldProfileFoodKeys.KeyActiveFoods, "x")));
            Assert.True(WorldFoodProfileRules.StrongEquals(Food(WorldProfileFoodKeys.KeyActiveFoods, "x"), Food(WorldProfileFoodKeys.KeyActiveFoods, "x")));
            Assert.True(WorldFoodProfileRules.CooldownEquals(Food(WorldProfileFoodKeys.KeyElixirReadyAt, "5"), Food(WorldProfileFoodKeys.KeyElixirReadyAt, "5")));
            Assert.False(WorldFoodProfileRules.CooldownEquals(Food(WorldProfileFoodKeys.KeyElixirReadyAt, "5"), Food(WorldProfileFoodKeys.KeyElixirReadyAt, "6")));
            Assert.False(WorldFoodProfileRules.StrongEquals(Food(WorldProfileFoodKeys.KeyActiveFoods, "x"), Food(WorldProfileFoodKeys.KeyActiveFoods, "y")));
        }

        private static WorldMutationIntent FindIntent(List<WorldMutationIntent> list, int opCode)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] != null && list[i].OpCode == opCode) return list[i];
            return null;
        }

        [Fact]
        public void Diff_Mastery_And_Overlay_ProduceSetIntents_SuppressedOnReset()
        {
            var before = new SoulSaveData { Level = 10, Exp = 0f, Mastery = 10f, PresentationOverlayText = "a" };
            var after = new SoulSaveData { Level = 10, Exp = 0f, Mastery = 88.5f, PresentationOverlayText = "b", SoulId = "W01", SoulCategory = "weapon" };
            // before has empty SoulId -> awaken reset op fires; mastery/overlay diff must be suppressed under resetOp
            var beforeAwoken = new SoulSaveData { Level = 10, Exp = 0f, Mastery = 10f, PresentationOverlayText = "a", SoulId = "W01", SoulCategory = "weapon" };
            List<WorldMutationIntent> list = WorldMutationDiffRules.DeriveIntents(beforeAwoken, after);
            WorldMutationIntent m = FindIntent(list, WorldMutationOps.OpSetMastery);
            Assert.NotNull(m);
            Assert.Equal("88.5", m.Param["mastery"]);
            WorldMutationIntent o = FindIntent(list, WorldMutationOps.OpSetPresentationOverlay);
            Assert.NotNull(o);
            Assert.Equal("b", o.Param["overlay"]);
            // reset (reroll) suppresses mastery/overlay diff intents
            var rerolled = new SoulSaveData { Level = 10, Exp = 0f, Mastery = 5f, PresentationOverlayText = "c", SoulId = "W01", SoulCategory = "weapon", RerollCount = 1 };
            List<WorldMutationIntent> resetList = WorldMutationDiffRules.DeriveIntents(beforeAwoken, rerolled);
            Assert.Null(FindIntent(resetList, WorldMutationOps.OpSetMastery));
            Assert.Null(FindIntent(resetList, WorldMutationOps.OpSetPresentationOverlay));
        }

        [Fact]
        public void Diff_RingRemoval_ProducesRemoveRing_NoAddExp()
        {
            var before = new SoulSaveData { Level = 30, Exp = 15f, SoulId = "W01", SoulCategory = "weapon" };
            before.Rings.Add(new AbsorbedRingRecord { Slot = 1, Year = 100 });
            before.Rings.Add(new AbsorbedRingRecord { Slot = 2, Year = 200 });
            before.Rings.Add(new AbsorbedRingRecord { Slot = 3, Year = 300 });
            var after = new SoulSaveData { Level = 20, Exp = 0f, SoulId = "W01", SoulCategory = "weapon" };
            after.Rings.Add(new AbsorbedRingRecord { Slot = 1, Year = 100 });
            after.Rings.Add(new AbsorbedRingRecord { Slot = 2, Year = 200 });
            List<WorldMutationIntent> list = WorldMutationDiffRules.DeriveIntents(before, after);
            WorldMutationIntent rm = FindIntent(list, WorldMutationOps.OpRemoveRing);
            Assert.NotNull(rm);
            Assert.Equal("3", rm.Param["slot"]);
            Assert.Null(FindIntent(list, WorldMutationOps.OpAbsorbRing));
            Assert.Null(FindIntent(list, WorldMutationOps.OpAddExp));
        }

        [Fact]
        public void Diff_Food_ActiveStrong_CooldownWeak_NoChangeEmpty()
        {
            Dictionary<string, string> before = Food(WorldProfileFoodKeys.KeyActiveFoods, "mealA");
            Dictionary<string, string> after = Food(WorldProfileFoodKeys.KeyActiveFoods, "mealB");
            List<WorldMutationIntent> strong = WorldMutationDiffRules.DeriveFoodIntents(before, after);
            WorldMutationIntent active = FindIntent(strong, WorldMutationOps.OpSetActiveFoods);
            Assert.NotNull(active);
            Assert.False(active.Weak);
            Assert.Equal("mealB", active.Param["activeFoods"]);
            Assert.Null(FindIntent(strong, WorldMutationOps.OpSetFoodCooldowns));
            // cooldown change only -> weak intent with json payload
            Dictionary<string, string> cdAfter = Food(WorldProfileFoodKeys.KeyActiveFoods, "mealA",
                WorldProfileFoodKeys.KeyElixirReadyAt, "555");
            List<WorldMutationIntent> weak = WorldMutationDiffRules.DeriveFoodIntents(before, cdAfter);
            WorldMutationIntent cooldown = FindIntent(weak, WorldMutationOps.OpSetFoodCooldowns);
            Assert.NotNull(cooldown);
            Assert.True(cooldown.Weak);
            Assert.Null(FindIntent(weak, WorldMutationOps.OpSetActiveFoods));
            Assert.Contains("555", cooldown.Param["foodCooldownsJson"]);
            // no change -> empty
            Assert.Empty(WorldMutationDiffRules.DeriveFoodIntents(before, before));
            Assert.Empty(WorldMutationDiffRules.DeriveFoodIntents(null, null));
        }

        private static SkillDefV3 Def(string id, string name)
        {
            return new SkillDefV3
            {
                SkillId = id,
                Name = name,
                WuhunId = "W01"
            };
        }

        [Fact]
        public void SubmitReconcile_ShouldAttempt_And_SixBranchMatrix()
        {
            Assert.False(SubmitReconcileRules.ShouldAttempt("", "b", true, "b"));
            Assert.False(SubmitReconcileRules.ShouldAttempt("a", "", true, ""));
            Assert.False(SubmitReconcileRules.ShouldAttempt("a", "a", true, "a"));
            Assert.False(SubmitReconcileRules.ShouldAttempt("a", "b", false, null));
            Assert.False(SubmitReconcileRules.ShouldAttempt("a", "b", true, "a"));
            Assert.True(SubmitReconcileRules.ShouldAttempt("a", "b", true, "b"));
            // 1) no reroll (A==B) -> Skip
            Assert.Equal(SubmitReconcileAction.Skip, SubmitReconcileRules.Decide("a", "a", true, "a", true, false, true));
            // 2) stale ack (pending def id mismatch) -> Skip
            Assert.Equal(SubmitReconcileAction.Skip, SubmitReconcileRules.Decide("a", "b", true, "other", true, false, true));
            // 3) A missing -> Skip
            Assert.Equal(SubmitReconcileAction.Skip, SubmitReconcileRules.Decide("a", "b", true, "b", false, false, true));
            // 4) content mismatch -> Skip
            Assert.Equal(SubmitReconcileAction.Skip, SubmitReconcileRules.Decide("a", "b", true, "b", true, false, false));
            // 5) local B exists -> DeleteOldOnly
            Assert.Equal(SubmitReconcileAction.DeleteOldOnly, SubmitReconcileRules.Decide("a", "b", true, "b", true, true, true));
            // 6) normal reroll -> RenameOldToAccepted
            Assert.Equal(SubmitReconcileAction.RenameOldToAccepted, SubmitReconcileRules.Decide("a", "b", true, "b", true, false, true));
        }

        [Fact]
        public void SubmitReconcile_ContentMatch_IgnoresOnlySkillId()
        {
            SkillDefV3 a = Def("dd_custom_wanjiangui_aaaaaaaa", "Sword");
            SkillDefV3 b = Def("dd_custom_wanjiangui_bbbbbbbb", "Sword");
            Assert.True(SubmitReconcileRules.ContentMatchesIgnoringSkillId(a, b));
            Assert.Equal(SubmitReconcileRules.ContentDigestIgnoringSkillId(a), SubmitReconcileRules.ContentDigestIgnoringSkillId(b));
            SkillDefV3 edited = Def("dd_custom_wanjiangui_bbbbbbbb", "Sword Edited");
            Assert.False(SubmitReconcileRules.ContentMatchesIgnoringSkillId(a, edited));
            Assert.NotEqual(SubmitReconcileRules.ContentDigestIgnoringSkillId(a), SubmitReconcileRules.ContentDigestIgnoringSkillId(edited));
            Assert.False(SubmitReconcileRules.ContentMatchesIgnoringSkillId(null, b));
            Assert.False(SubmitReconcileRules.ContentMatchesIgnoringSkillId(a, null));
            Assert.False(SubmitReconcileRules.ContentMatchesIgnoringSkillId(new SkillDefV3(), b));
            Assert.Equal("", SubmitReconcileRules.ContentDigestIgnoringSkillId(null));
            Assert.False(string.IsNullOrEmpty(SubmitReconcileRules.ActionZh));
        }
    }
}
