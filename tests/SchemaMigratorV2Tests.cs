using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 工单 11 切片 A：v1 → v2 存档迁移契约。
    ///
    /// 迁移的失败方式不是「报错」，而是**悄悄改坏玩家存档**，所以这里的断言刻意分三类：
    /// 1. 幂等：同一份存档迁两次，第二次必须一字不改；
    /// 2. 无损：解不出来的脏段原样保留，类型判不出来时绝不瞎猜；
    /// 3. 兜底可用：`SkillId` 缺失但 `WuhunId + Type + Slot` 齐全时，仍能重建出规范 id。
    /// </summary>
    public sealed class SchemaMigratorV2Tests
    {
        private static Dictionary<string, string> V1SaveWithLegacySkills(string skills)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SoulSaveCodec.KeySchemaVersion, "1" },
                { SoulSaveCodec.KeyLevel, "42" },
                { SoulSaveCodec.KeyExp, "1234.5" },
                { SoulSaveCodec.KeySpirit, "88" },
                { SoulSaveCodec.KeySoulId, "W01" },
                { SoulSaveCodec.KeySoulCategory, "weapon" },
                { SoulSaveCodec.KeyModelTier, "2" },
                { SoulSaveCodec.KeyMastery, "35" },
                { SoulSaveCodec.KeyRerolls, "1" },
                { SoulSaveCodec.KeyRings, "1|423|stout" },
                { SoulSaveCodec.KeySkills, skills },
                { SoulSaveCodec.KeyBones, "" },
                { SoulSaveCodec.KeyCooldowns, "" }
            };
        }

        [Fact]
        public void CurrentSchemaVersionIsThree_AndDefaultMigrationsContainV1ToV2AndV2ToV3()
        {
            Assert.Equal(3, SoulSaveCodec.CurrentSchemaVersion);
            Assert.Equal(SoulSaveCodec.CurrentSchemaVersion, SchemaMigrator.CurrentSchemaVersion);

            Assert.True(SchemaMigrator.DefaultMigrations.ContainsKey(1), "缺少 v1 -> v2 的迁移步骤");
            Assert.True(SchemaMigrator.DefaultMigrations.ContainsKey(2), "缺少 v2 -> v3 的迁移步骤");
            Assert.Equal(2, SchemaMigrator.DefaultMigrations.Count);
            Assert.NotNull(SchemaMigrator.DefaultMigrations[1]);
            Assert.NotNull(SchemaMigrator.DefaultMigrations[2]);

            // 新角色的默认存档版本必须是当前版本，不能还是 v1/v2（否则每次登录都会白跑一次迁移）
            Assert.Equal(3, new SoulSaveData().SchemaVersion);
        }

        [Fact]
        public void V1Save_LegacySkillIds_BecomeCanonicalIds_AndNothingElseChanges()
        {
            var dict = V1SaveWithLegacySkills(
                "W01|W01_active_1|剑气斩|active|1|1|423|fire|2|烈焰·;"
                + "W02|W02_passive_3|破甲|passive|3|3|0||1|");

            var res = SchemaMigrator.LoadAndMigrate(dict);

            Assert.Equal(SchemaLoadStatus.Migrated, res.Status);
            Assert.False(res.IsReadOnly);
            Assert.Equal(1, res.MigratedFromVersion);
            Assert.Equal(3, res.CurrentVersion);
            Assert.Equal("3", dict[SoulSaveCodec.KeySchemaVersion]);

            var skills = SoulSaveCodec.DecodeSkills(dict[SoulSaveCodec.KeySkills]);
            Assert.Equal(2, skills.Count);
            Assert.Equal("W01_A01", skills[0].SkillId);
            Assert.Equal("W02_P03", skills[1].SkillId);

            // 只改 SkillId：出处与展示字段一律原样保留
            Assert.Equal("W01", skills[0].WuhunId);
            Assert.Equal("剑气斩", skills[0].Name);
            Assert.Equal("active", skills[0].Type);
            Assert.Equal(1, skills[0].Slot);
            Assert.Equal(1, skills[0].Order);
            Assert.Equal(423, skills[0].RingYear);
            Assert.Equal("fire", skills[0].Element);
            Assert.Equal(2, skills[0].AffixCount);
            Assert.Equal("烈焰·", skills[0].Prefix);

            // 存档其余字段一字未改
            Assert.Equal("42", dict[SoulSaveCodec.KeyLevel]);
            Assert.Equal("88", dict[SoulSaveCodec.KeySpirit]);
            Assert.Equal("W01", dict[SoulSaveCodec.KeySoulId]);
            Assert.Equal("1|423|stout", dict[SoulSaveCodec.KeyRings]);
            Assert.Equal(42, res.Data.Level);
            Assert.Equal("W01_A01", res.Data.Skills[0].SkillId);
        }

        [Fact]
        public void MigrateV1ToV2_IsIdempotent_AlreadyCanonicalRowsAreUntouched()
        {
            var dict = V1SaveWithLegacySkills("W01|W01_active_1|剑气斩|active|1|1|0||1|");

            Assert.True(SchemaMigrator.MigrateV1ToV2(dict));
            string once = dict[SoulSaveCodec.KeySkills];
            Assert.Equal("W01|W01_A01|剑气斩|active|1|1|0||1|", once);

            Assert.True(SchemaMigrator.MigrateV1ToV2(dict));
            Assert.Equal(once, dict[SoulSaveCodec.KeySkills]);

            // 整条已经是规范口径：连重新编码都不做，字符串一字不动
            const string alreadyCanonical = "B18|B18_P03|霜爪裂风|passive|3|3|0||1|";
            var canonical = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SoulSaveCodec.KeySkills, alreadyCanonical }
            };
            Assert.True(SchemaMigrator.MigrateV1ToV2(canonical));
            Assert.Equal(alreadyCanonical, canonical[SoulSaveCodec.KeySkills]);
        }

        [Fact]
        public void MigrateV1ToV2_RebuildsMissingSkillIdFromWuhunTypeSlot()
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                // SkillId 整列丢失（旧测试存档/手改存档的典型形态）
                { SoulSaveCodec.KeySkills, "B18||霜牙撕咬|active|1|1|0||1|;W03||雷霆重击|Active|2|2|0||1|" }
            };

            Assert.True(SchemaMigrator.MigrateV1ToV2(dict));

            var skills = SoulSaveCodec.DecodeSkills(dict[SoulSaveCodec.KeySkills]);
            Assert.Equal(2, skills.Count);
            Assert.Equal("B18_A01", skills[0].SkillId);
            Assert.Equal("W03_A02", skills[1].SkillId);
            Assert.Equal("霜牙撕咬", skills[0].Name);
        }

        [Fact]
        public void MigrateV1ToV2_NeverGuessesType_AndKeepsUndecodableSegmentsVerbatim()
        {
            // 第 1 段：Type 为空 → 分不清主动/被动 → 不许猜，原样保留
            // 第 2 段：字段数不足 4，解不出来 → 原样保留（迁移绝不能变成删技能）
            // 第 3 段：正常旧口径 → 改写成规范 id
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SoulSaveCodec.KeySkills, "W01||无名| |1|1|0||1|;坏段;W02|W02_active_2|裂地斩|active|2|2|0||1|" }
            };

            Assert.True(SchemaMigrator.MigrateV1ToV2(dict));

            Assert.Equal(
                "W01||无名| |1|1|0||1|;坏段;W02|W02_A02|裂地斩|active|2|2|0||1|",
                dict[SoulSaveCodec.KeySkills]);
        }

        [Fact]
        public void MigrateV1ToV2_MissingOrEmptySkills_ReturnsTrueAndWritesNothing()
        {
            var missing = new Dictionary<string, string>(StringComparer.Ordinal);
            Assert.True(SchemaMigrator.MigrateV1ToV2(missing));
            Assert.False(missing.ContainsKey(SoulSaveCodec.KeySkills));

            var blank = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SoulSaveCodec.KeySkills, "" }
            };
            Assert.True(SchemaMigrator.MigrateV1ToV2(blank));
            Assert.Equal("", blank[SoulSaveCodec.KeySkills]);

            var spaceOnly = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SoulSaveCodec.KeySkills, "  " }
            };
            Assert.True(SchemaMigrator.MigrateV1ToV2(spaceOnly));

            Assert.False(SchemaMigrator.MigrateV1ToV2(null));
        }

        [Fact]
        public void V2Save_MigratesToV3_AndCanonicalSkillIdsAreNotRewritten()
        {
            const string v2Skills = "W01|W01_A01|剑气斩|active|1|1|0||1|";
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SoulSaveCodec.KeySchemaVersion, "2" },
                { SoulSaveCodec.KeyLevel, "7" },
                { SoulSaveCodec.KeySkills, v2Skills }
            };

            var res = SchemaMigrator.LoadAndMigrate(dict);

            Assert.Equal(SchemaLoadStatus.Migrated, res.Status);
            Assert.False(res.IsReadOnly);
            Assert.Equal(2, res.SavedVersion);
            Assert.Equal(3, res.CurrentVersion);
            Assert.Equal("3", dict[SoulSaveCodec.KeySchemaVersion]);
            Assert.Equal(v2Skills, dict[SoulSaveCodec.KeySkills]);
            Assert.Equal("W01_A01", res.Data.Skills[0].SkillId);
        }

        [Fact]
        public void V1SaveWithMixedIds_MigratesEveryRecordOnce_WithoutDuplicatingOrDropping()
        {
            // 新旧混存：迁移必须一次全量收敛，不能只改能匹配上的那部分（否则 NormalizeLearned 去重会错）
            var dict = V1SaveWithLegacySkills(
                "W01|W01_active_1|剑气斩|active|1|1|0||1|;"
                + "W01|W01_A02|万剑归宗|active|2|2|0||1|;"
                + "W01|W01_passive_5|剑意回魂|passive|5|5|0||1|;"
                + "W22|W22_active_9|魂肴盛宴|active|9|9|0||1|");

            var res = SchemaMigrator.LoadAndMigrate(dict);

            Assert.Equal(SchemaLoadStatus.Migrated, res.Status);
            var skills = SoulSaveCodec.DecodeSkills(dict[SoulSaveCodec.KeySkills]);
            Assert.Equal(4, skills.Count);
            Assert.Equal("W01_A01", skills[0].SkillId);
            Assert.Equal("W01_A02", skills[1].SkillId);
            Assert.Equal("W01_P05", skills[2].SkillId);
            Assert.Equal("W22_A09", skills[3].SkillId);
            Assert.All(skills, s => Assert.True(SkillIdFormat.IsCanonical(s.SkillId), "非规范 id：" + s.SkillId));
        }
    }
}
