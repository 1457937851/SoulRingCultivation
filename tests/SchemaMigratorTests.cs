using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class SchemaMigratorTests
    {
        [Fact]
        public void BranchA_NewCharacterWithNoDouluoKeys_InitializesCurrentSchemaAndPreservesOtherKeys()
        {
            var dict = new Dictionary<string, string>
            {
                { "other_mod_key", "abc" }
            };

            var res = SchemaMigrator.LoadAndMigrate(dict, defaultSpirit: 50f);

            Assert.Equal(SchemaLoadStatus.NewCharacterInitialized, res.Status);
            Assert.False(res.IsReadOnly);
            Assert.False(res.WasLegacyReset);
            Assert.Equal(SoulSaveCodec.CurrentSchemaVersion, res.CurrentVersion);
            Assert.Equal("3", dict[SoulSaveCodec.KeySchemaVersion]);
            Assert.Equal("1", dict[SoulSaveCodec.KeyLevel]);
            Assert.Equal("abc", dict["other_mod_key"]);
            Assert.Equal(1, res.Data.Level);
            Assert.Equal(50f, res.Data.Spirit, 3);
        }

        [Fact]
        public void BranchA_LegacyUnversionedSave_CleansAllOldDdKeysAndResetsToV1Unawakened()
        {
            var dict = new Dictionary<string, string>
            {
                { "other_mod_key", "keep" },
                { "dd_level", "68" },
                { "dd_exp", "9999" },
                { "dd_soul_id", "W01" },
                { "dd_soul_name", "迷雾行者" },
                { "dd_model", "5" },
                { "dd_rings", "3" },
                { "dd_ring_years", "423,764,1760" },
                { "dd_affix_hp", "45" },
                { "dd_affix_dmg", "25" },
                { "dd_phys", "0.15" },
                { "dd_res_fire", "15" },
                { "dd_skills", "W01|active|1|剑气斩|强攻||aoe|1.8|15|20" },
                { "dd_bones", "head:30000:soul" },
                { "dd_unknown_old_key", "legacy_junk" }
            };

            var res = SchemaMigrator.LoadAndMigrate(dict, defaultSpirit: 50f);

            Assert.Equal(SchemaLoadStatus.LegacyReset, res.Status);
            Assert.True(res.WasLegacyReset);
            Assert.False(res.IsReadOnly);
            Assert.False(string.IsNullOrEmpty(res.WarningMessage));

            // 所有旧键和未知旧 dd_* 键被彻底清理
            Assert.False(dict.ContainsKey("dd_unknown_old_key"));
            foreach (string k in SoulSaveCodec.LegacyRemovedKeys)
            {
                Assert.False(dict.ContainsKey(k), $"Should not retain legacy key {k}");
            }

            // 重置为 v1.0 未觉醒初始态（存档架构版本取当前版），并保留非 dd_* 键
            Assert.Equal("3", dict[SoulSaveCodec.KeySchemaVersion]);
            Assert.Equal("1", dict[SoulSaveCodec.KeyLevel]);
            Assert.Equal("", dict[SoulSaveCodec.KeySoulId]);
            Assert.Equal("", dict[SoulSaveCodec.KeyRings]);
            Assert.Equal("", dict[SoulSaveCodec.KeySkills]);
            Assert.Equal("keep", dict["other_mod_key"]);

            Assert.Equal(1, res.Data.Level);
            Assert.Equal("", res.Data.SoulId);
            Assert.Empty(res.Data.Rings);
            Assert.Empty(res.Data.Skills);
        }

        [Fact]
        public void BranchB_StepwiseMigration_RunsInMemoryAndCommitsOnSuccess()
        {
            var dict = new Dictionary<string, string>
            {
                { "dd_schema_version", "1" },
                { "dd_level", "25" },
                { "dd_exp", "100" },
                { "dd_spirit", "80" },
                { "dd_soul_id", "W01" },
                { "dd_soul_category", "weapon" },
                { "dd_model_tier", "2" },
                { "dd_mastery", "35" },
                { "dd_rerolls", "0" },
                { "dd_rings", "1|423|stout" },
                { "dd_skills", "" },
                { "dd_bones", "" },
                { "dd_cd", "" }
            };

            var stepsExecuted = new List<string>();
            var migrations = new Dictionary<int, Func<IDictionary<string, string>, bool>>
            {
                {
                    1, d =>
                    {
                        stepsExecuted.Add("1->2");
                        d["dd_level"] = "26";
                        return true;
                    }
                },
                {
                    2, d =>
                    {
                        stepsExecuted.Add("2->3");
                        d["dd_mastery"] = "50";
                        return true;
                    }
                }
            };

            var res = SchemaMigrator.LoadAndMigrate(
                dict,
                currentSchemaVersion: 3,
                migrations: migrations,
                validator: d => d.TryGetValue("dd_schema_version", out var v) && v == "3");

            Assert.Equal(SchemaLoadStatus.Migrated, res.Status);
            Assert.False(res.IsReadOnly);
            Assert.Equal(1, res.MigratedFromVersion);
            Assert.Equal(3, res.CurrentVersion);
            Assert.Equal(new[] { "1->2", "2->3" }, stepsExecuted);
            Assert.Equal("3", dict[SoulSaveCodec.KeySchemaVersion]);
            Assert.Equal("26", dict[SoulSaveCodec.KeyLevel]);
            Assert.Equal("50", dict[SoulSaveCodec.KeyMastery]);
            Assert.Equal(26, res.Data.Level);
            Assert.Equal(50f, res.Data.Mastery, 3);
        }

        [Fact]
        public void BranchB_MigrationOrValidationFailure_RollsBackWithoutMutatingOriginalDictionary()
        {
            var dict = new Dictionary<string, string>
            {
                { "dd_schema_version", "1" },
                { "dd_level", "25" },
                { "dd_soul_id", "W01" }
            };
            var snapshot = new Dictionary<string, string>(dict);

            var migrations = new Dictionary<int, Func<IDictionary<string, string>, bool>>
            {
                {
                    1, d =>
                    {
                        d["dd_level"] = "999"; // 破坏性写入副本，但在第2步失败
                        d["dd_injected"] = "bad";
                        return true;
                    }
                },
                {
                    2, d => false // 迁移失败
                }
            };

            var res = SchemaMigrator.LoadAndMigrate(
                dict,
                currentSchemaVersion: 3,
                migrations: migrations);

            Assert.Equal(SchemaLoadStatus.MigrationFailed, res.Status);
            Assert.True(res.IsReadOnly);
            Assert.Equal(snapshot, dict); // 原字典一字未改！

            // 校验失败也必须回滚
            var migrations2 = new Dictionary<int, Func<IDictionary<string, string>, bool>>
            {
                { 1, d => { d["dd_level"] = "77"; return true; } }
            };
            var resValFail = SchemaMigrator.LoadAndMigrate(
                dict,
                currentSchemaVersion: 2,
                migrations: migrations2,
                validator: d => false);

            Assert.Equal(SchemaLoadStatus.MigrationFailed, resValFail.Status);
            Assert.True(resValFail.IsReadOnly);
            Assert.Equal(snapshot, dict);
        }

        [Fact]
        public void BranchC_FutureSchemaVersion_EntersReadOnlyModeAndNeverMutatesDictionary()
        {
            var dict = new Dictionary<string, string>
            {
                { "dd_schema_version", "99" },
                { "dd_level", "88" },
                { "dd_soul_id", "W01" },
                { "dd_future_field", "keep_exact_value" },
                { "dd_soul_name", "future_legacy_or_custom" }
            };
            var snapshot = new Dictionary<string, string>(dict);

            var res = SchemaMigrator.LoadAndMigrate(dict, defaultSpirit: 50f);

            Assert.Equal(SchemaLoadStatus.FutureVersionReadOnly, res.Status);
            Assert.True(res.IsReadOnly);
            Assert.Equal(99, res.SavedVersion);
            Assert.Equal(SoulSaveCodec.CurrentSchemaVersion, res.CurrentVersion);
            Assert.Equal(snapshot, dict); // 严禁修改、删除或新增原字典任何键！
        }
    }
}
