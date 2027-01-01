using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // bug 01（mp-fix-client-soul-respawn）：客机复活丢魂护栏的 Core 纯规则直测。
    // 缺陷锚：客机死亡复活后本地 SoulState 回空（SoulId/环/骨/技全空），旧 DeriveIntents 会把
    // 「非空基线 → 空白 after」派成 OpRemoveRing / OpRemoveBone / OpClearSkillsAll / OpTuneReset / OpSetMastery
    // 真删房主档案。护栏 IsBlankSoulReset 命中时一律不派生。
    public sealed class WorldMutationBlankSoulGuardTests
    {
        private static WorldMutationIntent FindIntent(List<WorldMutationIntent> list, int opCode)
        {
            for (int i = 0; i < list.Count; i++) if (list[i].OpCode == opCode) return list[i];
            return null;
        }

        [Fact]
        public void BlankSoul_NullSafe()
        {
            var x = new SoulSaveData { SoulId = "W01" };
            Assert.False(WorldMutationDiffRules.IsBlankSoulReset(null, x));
            Assert.False(WorldMutationDiffRules.IsBlankSoulReset(x, null));
            Assert.False(WorldMutationDiffRules.IsBlankSoulReset(null, null));
        }

        [Fact]
        public void BlankSoul_SoulIdNonEmpty_MirrorsIssue01()
        {
            var before = new SoulSaveData
            {
                Level = 10,
                Exp = 100f,
                SoulId = "W01",
                SoulCategory = "weapon",
                Mastery = 50f,
                TuneText = "W01_A01a:2,3",
                Rings = new List<AbsorbedRingRecord> { new AbsorbedRingRecord { Slot = 1, Year = 400 } },
                Bones = new List<BoneEntry> { new BoneEntry { Slot = "head", Year = 1000, Affix = "lifesteal" } },
                Skills = new List<SkillRefRecord>
                {
                    new SkillRefRecord { SkillId = "W01_A01a", WuhunId = "W01", Type = "active", Slot = 1, Order = 1 }
                }
            };
            var after = new SoulSaveData(); // Lv1 / 空 SoulId / 0 环 / 0 骨 / 0 技（复活回空态）
            Assert.True(WorldMutationDiffRules.IsBlankSoulReset(before, after));
            // 旧行为会产出 OpRemoveRing / OpRemoveBone / OpClearSkillsAll / OpTuneReset / OpSetMastery；护栏后零意图。
            Assert.Empty(WorldMutationDiffRules.DeriveIntents(before, after));
        }

        [Fact]
        public void BlankSoul_LegitRemovalsStillDerive()
        {
            var ringBefore = new SoulSaveData
            {
                SoulId = "W01", SoulCategory = "weapon",
                Rings = new List<AbsorbedRingRecord> { new AbsorbedRingRecord { Slot = 1, Year = 400 } }
            };
            var emptyRings = new SoulSaveData { SoulId = "W01", SoulCategory = "weapon" };
            Assert.False(WorldMutationDiffRules.IsBlankSoulReset(ringBefore, emptyRings));
            Assert.NotNull(FindIntent(WorldMutationDiffRules.DeriveIntents(ringBefore, emptyRings), WorldMutationOps.OpRemoveRing));

            var skillBefore = new SoulSaveData
            {
                SoulId = "W01", SoulCategory = "weapon",
                Skills = new List<SkillRefRecord>
                {
                    new SkillRefRecord { SkillId = "W01_A01a", WuhunId = "W01", Type = "active", Slot = 1, Order = 1 }
                }
            };
            Assert.False(WorldMutationDiffRules.IsBlankSoulReset(skillBefore, emptyRings));
            Assert.NotNull(FindIntent(WorldMutationDiffRules.DeriveIntents(skillBefore, emptyRings), WorldMutationOps.OpClearSkillsAll));

            var boneBefore = new SoulSaveData
            {
                SoulId = "W01", SoulCategory = "weapon",
                Bones = new List<BoneEntry> { new BoneEntry { Slot = "head", Year = 1000, Affix = "lifesteal" } }
            };
            Assert.False(WorldMutationDiffRules.IsBlankSoulReset(boneBefore, emptyRings));
            Assert.NotNull(FindIntent(WorldMutationDiffRules.DeriveIntents(boneBefore, emptyRings), WorldMutationOps.OpRemoveBone));
        }

        [Fact]
        public void BlankSoul_AwakenFromEmptyStillWorks()
        {
            var empty = new SoulSaveData();
            var awoken = new SoulSaveData { SoulId = "W01", SoulCategory = "weapon" };
            Assert.False(WorldMutationDiffRules.IsBlankSoulReset(empty, awoken));
            Assert.NotNull(FindIntent(WorldMutationDiffRules.DeriveIntents(empty, awoken), WorldMutationOps.OpAwaken));
        }

        [Fact]
        public void BlankSoul_BaselineRealBlankNoSoulId()
        {
            var empty1 = new SoulSaveData();
            var empty2 = new SoulSaveData();
            Assert.False(WorldMutationDiffRules.IsBlankSoulReset(empty1, empty2));
            Assert.Empty(WorldMutationDiffRules.DeriveIntents(empty1, empty2));
        }

        [Fact]
        public void BlankSoul_BeforeOnlyRings()
        {
            var before = new SoulSaveData
            {
                SoulId = "",
                Rings = new List<AbsorbedRingRecord> { new AbsorbedRingRecord { Slot = 1, Year = 400 } }
            };
            var after = new SoulSaveData();
            Assert.True(WorldMutationDiffRules.IsBlankSoulReset(before, after));
            Assert.Empty(WorldMutationDiffRules.DeriveIntents(before, after));
        }

        [Fact]
        public void WeakReport_Suppress_TruthTable()
        {
            Assert.True(WorldMutationDiffRules.ShouldSuppressWeakReport("", "W01"));
            Assert.False(WorldMutationDiffRules.ShouldSuppressWeakReport("W01", "W01"));
            Assert.False(WorldMutationDiffRules.ShouldSuppressWeakReport("W01", ""));
            Assert.False(WorldMutationDiffRules.ShouldSuppressWeakReport("", ""));
            Assert.True(WorldMutationDiffRules.ShouldSuppressWeakReport(null, "W01"));
        }

        [Fact]
        public void BlankSoul_ThreeArgOverload_AlsoGuarded()
        {
            var before = new SoulSaveData
            {
                Level = 10, Exp = 100f, SoulId = "W01", SoulCategory = "weapon", Mastery = 50f,
                Rings = new List<AbsorbedRingRecord> { new AbsorbedRingRecord { Slot = 1, Year = 400 } },
                Skills = new List<SkillRefRecord>
                {
                    new SkillRefRecord { SkillId = "W01_A01a", WuhunId = "W01", Type = "active", Slot = 1, Order = 1 }
                }
            };
            var after = new SoulSaveData();
            // 3 参重载（生产路径）同样受护：护栏优先于 OpAddExp（不把挂起实发额发出去）
            Assert.Empty(WorldMutationDiffRules.DeriveIntents(before, after, 0f));
            Assert.Empty(WorldMutationDiffRules.DeriveIntents(before, after, 100000f));
        }

        [Fact]
        public void BlankSoul_LegitExpGrantStillDerives()
        {
            var before = new SoulSaveData { Level = 1, Exp = 0f, SoulId = "W01", SoulCategory = "weapon" };
            int lv = 1;
            float ex = 100000f;
            SoulProgression.ApplyXp(99, 0, ref lv, ref ex, null);
            var after = new SoulSaveData { Level = lv, Exp = ex, SoulId = "W01", SoulCategory = "weapon" };
            Assert.False(WorldMutationDiffRules.IsBlankSoulReset(before, after));
            WorldMutationIntent add = FindIntent(WorldMutationDiffRules.DeriveIntents(before, after, 100000f), WorldMutationOps.OpAddExp);
            Assert.NotNull(add);
            Assert.Equal("100000", add.Param["xpAmount"]);
        }
    }
}
