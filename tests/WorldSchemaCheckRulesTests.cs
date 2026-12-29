using System;
using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    // B8（mp-world-store spec §9.5）：dd_schemacheck 重写判据 + 回显格式单源直测（世界档案权威态口径）。
    public sealed class WorldSchemaCheckRulesTests
    {
        [Fact]
        public void IsLiveOk_RequiresWorldExists_Purged_AndNoLegacyLeft()
        {
            Assert.True(WorldSchemaCheckRules.IsLiveOk(true, true, 0));
            Assert.False(WorldSchemaCheckRules.IsLiveOk(false, true, 0));
            Assert.False(WorldSchemaCheckRules.IsLiveOk(true, false, 0));
            Assert.False(WorldSchemaCheckRules.IsLiveOk(true, true, 1));
            Assert.False(WorldSchemaCheckRules.IsLiveOk(false, false, 3));
        }

        [Fact]
        public void CountLegacyRemovedKeys_CountsOnlyLegacyRemovedKeySet()
        {
            Assert.Equal(0, WorldSchemaCheckRules.CountLegacyRemovedKeys(null));
            var clean = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "vanilla_keep", "ok" },
                { SoulSaveCodec.KeyLevel, "10" },
                { LegacyCharacterPurgeRules.LegacyPurgedKey, "1" }
            };
            Assert.Equal(0, WorldSchemaCheckRules.CountLegacyRemovedKeys(clean));

            var dirty = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "vanilla_keep", "ok" },
                { SoulSaveCodec.LegacyRemovedKeys[0], "x" },
                { SoulSaveCodec.LegacyRemovedKeys[1], "y" }
            };
            Assert.Equal(2, WorldSchemaCheckRules.CountLegacyRemovedKeys(dirty));
        }

        [Fact]
        public void PurgeSelfCheck_True_AndLegacyPurgeRulesBehaviorHolds()
        {
            Assert.True(WorldSchemaCheckRules.PurgeSelfCheck());
        }

        [Fact]
        public void InitProfileSelfCheck_True_MissingFileCreatesFreshEmptyInitialProfile()
        {
            Assert.True(WorldSchemaCheckRules.InitProfileSelfCheck());

            // 行为直证（不只自检布尔）：缺失 ⇒ fresh 空档；初始档未觉醒 Lv1，D8 不播种
            WorldFileLoadDecision d = WorldProfileStoreRules.DecideFileLoad(WorldFileLoadKind.Missing);
            Assert.True(d.UseFreshEmpty);
            Assert.False(d.EnterReadOnly);
            Assert.False(d.BackupCorrupt);
            WorldProfileEntry e = WorldProfileDocument.CreateEmptyProfile("steam:1#1", "steam:1", true, "1", "tester", 1L);
            SoulSaveData data = SoulSaveCodec.Decode(e.Data, 50f, false);
            Assert.Equal(1, data.Level);
            Assert.Equal("", data.SoulId ?? "");
            Assert.Equal(0, data.RingsAbsorbed);
            Assert.Equal(WorldProfileFoodKeys.FixedKeys.Length, e.Food.Count);
            // [规格同步 · 2026-12-23 成长路线B2] InitProfileSelfCheck 补断言 growth 子对象预置 7 个固定空键。
            Assert.Equal(WorldProfileGrowthKeys.FixedKeys.Length, e.Growth.Count);
        }

        [Fact]
        public void CorruptReadOnlySelfCheck_True_FailClosedNeverFreshEmpty()
        {
            Assert.True(WorldSchemaCheckRules.CorruptReadOnlySelfCheck());
            WorldFileLoadDecision c = WorldProfileStoreRules.DecideFileLoad(true, false);
            Assert.True(c.EnterReadOnly);
            Assert.True(c.BackupCorrupt);
            Assert.True(c.KeepDocumentNull);
            Assert.False(c.UseFreshEmpty);
        }

        [Fact]
        public void Format_ExactWorldProfileEcho_OkAndFailCases()
        {
            string ok = WorldSchemaCheckRules.Format(true, true, 0, SoulSaveCodec.CurrentSchemaVersion, true, true, true);
            Assert.Equal(
                "dd: schemacheck live=OK(world=1,purged=1,legacy=0,ver=3) purge=OK initProfile=OK corruptReadOnly=OK(readonly=True,bak=True)",
                ok);
            Assert.Equal(3, SoulSaveCodec.CurrentSchemaVersion);   // P3-a：schema 保持 3 不升

            string noWorld = WorldSchemaCheckRules.Format(false, true, 0, 3, true, true, true);
            Assert.Contains("live=FAIL(world=0,purged=1,legacy=0,ver=3)", noWorld);

            string notPurged = WorldSchemaCheckRules.Format(true, false, 0, 3, true, true, true);
            Assert.Contains("live=FAIL(world=1,purged=0,legacy=0,ver=3)", notPurged);

            string legacyLeft = WorldSchemaCheckRules.Format(true, true, 2, 3, false, true, false);
            Assert.Contains("live=FAIL(world=1,purged=1,legacy=2,ver=3)", legacyLeft);
            Assert.Contains("purge=FAIL", legacyLeft);
            Assert.Contains("initProfile=OK", legacyLeft);
            Assert.Contains("corruptReadOnly=FAIL(readonly=True,bak=True)", legacyLeft);

            // 旧回显字段不再出现（旧回归断言由 B10 重写）
            Assert.DoesNotContain("legacyReset=", ok);
            Assert.DoesNotContain("v1Migrate=", ok);
            Assert.DoesNotContain("futureReadOnly=", ok);
            Assert.DoesNotContain("modal=", ok);
        }
    }
}
