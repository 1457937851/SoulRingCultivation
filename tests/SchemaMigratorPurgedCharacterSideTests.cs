using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // bug 01 相邻缺陷（M-A2，mp-fix-client-soul-respawn 改动 D-甲）：
    // 客机角色侧被 LegacyCharacterPurgeRules 清理后（无 dd_schema_version 但有 dd_legacy_purged/dd_food_quickbar/食物键），
    // SchemaMigrator 分支 A 不得误判为 v0.81.1 旧存档：不删键、不写回默认 S1 键、不报 LegacyReset。
    public sealed class SchemaMigratorPurgedCharacterSideTests
    {
        [Fact]
        public void PurgedCharacterSide_NoLegacyReset_NoMutation_KeepsQuickbar()
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "dd_legacy_purged", "1" },
                { "dd_food_quickbar", "{\"1\":\"CookedMeat\"}" },
                { "dd_active_foods", "CookedMeat|600|100" },
                { "dd_food_cd_world", "uid1" }
            };
            var snapshot = new Dictionary<string, string>(dict, StringComparer.Ordinal);

            var res = SchemaMigrator.LoadAndMigrate(dict, defaultSpirit: 80f);

            Assert.Equal(SchemaLoadStatus.NewCharacterInitialized, res.Status);
            Assert.False(res.WasLegacyReset);
            Assert.Equal("", res.WarningMessage ?? "");
            Assert.False(res.IsReadOnly);
            Assert.Equal(1, res.Data.Level);
            Assert.Equal("", res.Data.SoulId ?? "");
            Assert.Empty(res.Data.Rings);
            Assert.Empty(res.Data.Skills);
            Assert.Empty(res.Data.Bones);
            Assert.Equal(80f, res.Data.Spirit, 3);

            // 字典全键与调用前逐字一致：不删 dd_food_quickbar/dd_legacy_purged/食物键，不写回 dd_schema_version 等 S1 键
            Assert.Equal(snapshot.Count, dict.Count);
            foreach (KeyValuePair<string, string> kv in snapshot) Assert.Equal(kv.Value, dict[kv.Key]);
            Assert.DoesNotContain(SoulSaveCodec.KeySchemaVersion, dict.Keys);
            Assert.DoesNotContain(SoulSaveCodec.KeyLevel, dict.Keys);
        }

        [Fact]
        public void PurgedCharacterSide_EmptyPurgeMarkerOnly()
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "dd_legacy_purged", "1" }
            };
            var res = SchemaMigrator.LoadAndMigrate(dict, defaultSpirit: 50f);
            Assert.Equal(SchemaLoadStatus.NewCharacterInitialized, res.Status);
            Assert.False(res.WasLegacyReset);
            Assert.Single(dict);
            Assert.Equal("1", dict["dd_legacy_purged"]);
            Assert.Equal(1, res.Data.Level);
            Assert.Equal("", res.Data.SoulId ?? "");
        }

        [Fact]
        public void PurgedMarker_WithSchemaVersion_TakesNormalBranch()
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "dd_schema_version", "3" },
                { "dd_level", "10" },
                { "dd_soul_id", "W01" },
                { "dd_legacy_purged", "1" }
            };
            var res = SchemaMigrator.LoadAndMigrate(dict, defaultSpirit: 50f);
            Assert.Equal(SchemaLoadStatus.Current, res.Status);
            Assert.False(res.WasLegacyReset);
            Assert.Equal(10, res.Data.Level);
            Assert.Equal("W01", res.Data.SoulId);
        }
    }
}
