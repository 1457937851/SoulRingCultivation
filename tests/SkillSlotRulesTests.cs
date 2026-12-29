using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M4 工单 08 切片 1：第七魂技固化为武魂真身（slot7）的槽位/授槽/迁移纯规则。
    /// 覆盖：学习跳 7、第 7 环授槽、迁移挪位、满 9 退还、读档压紧豁免、边界（已有真身不重复授 / 环数&lt;7 不授）。
    /// </summary>
    // M8-17：MaxRings 参数化测试会短暂改写 SkillSlotRules.ConfiguredMaxSlots 静态注入点，
    // 本类与其余读 MaxSlots 的类同放 StaticRuntimeState collection 串行，杜绝跨类并行读到注入残留的假红窗口。
    [Collection("StaticRuntimeState")]
    public sealed class SkillSlotRulesTests
    {
        private static SkillRefRecord Skill(string skillId, string name, string type, int slot)
        {
            return new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = skillId,
                Name = name,
                Type = type,
                Slot = slot,
                Order = slot,
                RingYear = 0,
                Element = "",
                AffixCount = 1,
                Prefix = ""
            };
        }

        private static SkillRefRecord TrueBody(int slot = SkillSlotRules.TrueBodySlot)
        {
            var r = SkillSlotRules.NewTrueBodyRecord("W01");
            r.Slot = slot;
            r.Order = slot;
            return r;
        }

        private static Dictionary<string, string> V2Save(int ringCount, IReadOnlyList<SkillRefRecord> skills, string soulId = "W01")
        {
            var rings = new List<AbsorbedRingRecord>();
            for (int i = 0; i < ringCount; i++)
                rings.Add(new AbsorbedRingRecord { Slot = i + 1, Year = 1000 + i * 100 });
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SoulSaveCodec.KeySchemaVersion, "2" },
                { SoulSaveCodec.KeyLevel, "80" },
                { SoulSaveCodec.KeySoulId, soulId },
                { SoulSaveCodec.KeySoulCategory, "weapon" },
                { SoulSaveCodec.KeyRings, SoulSaveCodec.EncodeRings(rings) },
                { SoulSaveCodec.KeySkills, SoulSaveCodec.EncodeSkills(skills) }
            };
        }

        // ---------- 学习填空位跳过 7 ----------

        [Fact]
        public void FirstFreeNormalSlot_SkipsSlotSeven()
        {
            Assert.Equal(2, SkillSlotRules.FirstFreeNormalSlot(s => s == 1));
            Assert.Equal(1, SkillSlotRules.FirstFreeNormalSlot(s => false));

            // 1..6 已占 → 跳过 7，落在 8
            Assert.Equal(8, SkillSlotRules.FirstFreeNormalSlot(s => s >= 1 && s <= 6));
            // 1..6 + 8 已占 → 落在 9
            Assert.Equal(9, SkillSlotRules.FirstFreeNormalSlot(s => (s >= 1 && s <= 6) || s == 8));
            // 1..6 + 8 + 9 已占（7 保留）→ 无空位
            Assert.Equal(0, SkillSlotRules.FirstFreeNormalSlot(s => s >= 1 && s <= 9));
        }

        // ---------- 第 7 环授真身槽 + 边界 ----------

        [Fact]
        public void ShouldGrantTrueBody_OnlyOnSeventhRing_AndNotWhenAlreadyGranted()
        {
            Assert.True(SkillSlotRules.ShouldGrantTrueBody(7, false), "第 7 环且无真身 → 应授真身");
            Assert.False(SkillSlotRules.ShouldGrantTrueBody(6, false), "环数 < 7 → 不授");
            Assert.False(SkillSlotRules.ShouldGrantTrueBody(8, false), "第 8 环 → 不重复授");
            Assert.False(SkillSlotRules.ShouldGrantTrueBody(7, true), "slot7 已是真身 → 不重复授");
        }

        // ---------- 读档槽位压紧豁免 7 ----------

        [Fact]
        public void NormalizeSlotAssignments_CompactsNormalSkillsSkippingSeven_AndFixesTrueBodyToSeven()
        {
            // 真身已正确在 7：普通 1..6、8、9 不变
            var slots = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            var tbFlags = new[] { false, false, false, false, false, false, true, false, false };
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, SkillSlotRules.NormalizeSlotAssignments(slots, tbFlags));

            // 8 条全普通、第 7 位也普通 → 第 7 位普通技能被压到 8、原第 8 位压到 9
            var slots2 = new[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            var tbFlags2 = new[] { false, false, false, false, false, false, false, false };
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 8, 9 }, SkillSlotRules.NormalizeSlotAssignments(slots2, tbFlags2));

            // 真身错位在 8 → 归一后真身固定到 7，原第 7 位普通技能压到 8
            var slots3 = new[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            var tbFlags3 = new[] { false, false, false, false, false, false, false, true };
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 8, 7 }, SkillSlotRules.NormalizeSlotAssignments(slots3, tbFlags3));
        }

        // ---------- 迁移挪位 / 满 9 退还 / 边界 ----------

        [Fact]
        public void MigrateSlot7_SevenRings_MovesSlot7NormalToFirstFreeSlot_AndGrantsTrueBody()
        {
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 7; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i));

            var result = SkillSlotRules.MigrateSlot7(skills, 7, "W01");

            Assert.True(result.Changed);
            Assert.False(result.Refunded);
            Assert.Equal(8, result.Skills.Count);

            var tb = Assert.Single(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType);
            Assert.Equal(SkillSlotRules.TrueBodySlot, tb.Slot);
            Assert.Equal(SkillSlotRules.TrueBodySkillId, tb.SkillId);
            Assert.Equal("W01", tb.WuhunId);

            var moved = Assert.Single(result.Skills, s => s.Name == "技能7");
            Assert.Equal(8, moved.Slot);
            for (int i = 1; i <= 6; i++)
                Assert.Equal(i, Assert.Single(result.Skills, s => s.Name == "技能" + i).Slot);
        }

        [Fact]
        public void MigrateSlot7_FullNineNine_RefundsSlot7NormalSkill_AndGrantsTrueBody()
        {
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 9; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i));

            var result = SkillSlotRules.MigrateSlot7(skills, 9, "W01");

            Assert.True(result.Changed);
            Assert.True(result.Refunded);
            Assert.NotNull(result.RefundedSkill);
            Assert.Equal("技能7", result.RefundedSkill.Name);

            Assert.Equal(9, result.Skills.Count);
            Assert.Single(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType && s.Slot == SkillSlotRules.TrueBodySlot);
            Assert.DoesNotContain(result.Skills, s => s.Name == "技能7");
        }

        [Fact]
        public void MigrateSlot7_Slot7AlreadyTrueBody_IsNoOp()
        {
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 6; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i));
            skills.Add(TrueBody(7));

            var result = SkillSlotRules.MigrateSlot7(skills, 7, "W01");

            Assert.False(result.Changed);
            Assert.False(result.Refunded);
            Assert.Equal(7, result.Skills.Count);
            Assert.Single(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType);
        }

        [Fact]
        public void MigrateSlot7_RingsBelowSeven_DoesNotGrantTrueBody()
        {
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 5; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i));

            var result = SkillSlotRules.MigrateSlot7(skills, 5, "W01");

            Assert.False(result.Changed);
            Assert.Equal(5, result.Skills.Count);
            Assert.DoesNotContain(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType);
        }

        // ---------- 迁移步骤（SchemaMigrator.MigrateV2ToV3）与 LoadAndMigrate 通知契约 ----------

        [Fact]
        public void MigrateV2ToV3_FullNineNine_SetsNoticeKey_AndIsIdempotent()
        {
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 9; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i));
            var dict = V2Save(9, skills);

            Assert.True(SchemaMigrator.MigrateV2ToV3(dict));
            string once = dict[SoulSaveCodec.KeySkills];
            Assert.True(dict.ContainsKey(SoulSaveCodec.KeyMigrationNotice));
            Assert.Equal("技能7", dict[SoulSaveCodec.KeyMigrationNotice]);

            var after = SoulSaveCodec.DecodeSkills(once);
            Assert.Equal(9, after.Count);
            Assert.Single(after, s => s.Type == SkillSlotRules.TrueBodyType);
            Assert.DoesNotContain(after, s => s.Name == "技能7");

            // 幂等：第二次一字不改，且不再产生通知
            dict.Remove(SoulSaveCodec.KeyMigrationNotice);
            Assert.True(SchemaMigrator.MigrateV2ToV3(dict));
            Assert.Equal(once, dict[SoulSaveCodec.KeySkills]);
            Assert.False(dict.ContainsKey(SoulSaveCodec.KeyMigrationNotice));
        }

        [Fact]
        public void LoadAndMigrate_V2Save_FullNineNine_RefundsSlot7_SurfacesNotice_AndStripsNoticeKey()
        {
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 9; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i));
            var dict = V2Save(9, skills);

            var res = SchemaMigrator.LoadAndMigrate(dict);

            Assert.Equal(SchemaLoadStatus.Migrated, res.Status);
            Assert.False(res.IsReadOnly);
            Assert.Equal(2, res.MigratedFromVersion);
            Assert.Equal(3, res.CurrentVersion);
            Assert.Equal("3", dict[SoulSaveCodec.KeySchemaVersion]);
            Assert.Equal("技能7", res.MigrationNotice);
            Assert.False(dict.ContainsKey(SoulSaveCodec.KeyMigrationNotice));
            Assert.Equal(9, res.Data.Skills.Count);
            Assert.Single(res.Data.Skills, s => s.Type == SkillSlotRules.TrueBodyType);
        }

        [Fact]
        public void LoadAndMigrate_V2Save_SevenRings_MovesSlot7To8_AndGrantsTrueBody_WithNoNotice()
        {
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 7; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i));
            var dict = V2Save(7, skills);

            var res = SchemaMigrator.LoadAndMigrate(dict);

            Assert.Equal(SchemaLoadStatus.Migrated, res.Status);
            Assert.True(string.IsNullOrEmpty(res.MigrationNotice));
            Assert.Equal(8, res.Data.Skills.Count);
            Assert.Single(res.Data.Skills, s => s.Type == SkillSlotRules.TrueBodyType && s.Slot == SkillSlotRules.TrueBodySlot);
            Assert.Equal(8, Assert.Single(res.Data.Skills, s => s.Name == "技能7").Slot);
        }
    }
}
