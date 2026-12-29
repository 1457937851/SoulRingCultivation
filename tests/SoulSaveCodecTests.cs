using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class SoulSaveCodecTests
    {
        [Fact]
        public void EncodeAndDecode_RoundtripsS1Fields_WithEscapedDelimitersAndInvariantCulture()
        {
            var prevCulture = Thread.CurrentThread.CurrentCulture;
            try
            {
                // 模拟逗号小数点区域（如法语/德语）以验证严格 InvariantCulture
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

                var data = new SoulSaveData
                {
                    SchemaVersion = 1,
                    Level = 42,
                    Exp = 1234.5f,
                    Spirit = 138.75f,
                    SoulId = "W01",
                    SoulCategory = "weapon",
                    ModelTier = 5,
                    Mastery = 67.25f,
                    RerollCount = 3,
                    CooldownsText = "1:5.5;4:12.0"
                };
                data.Rings.Add(new AbsorbedRingRecord
                {
                    Slot = 1,
                    Year = 423,
                    AffixIds = new List<string> { "stout", "a,b|c;d:e\\f" }
                });
                data.Rings.Add(new AbsorbedRingRecord
                {
                    Slot = 2,
                    Year = 1760,
                    AffixIds = new List<string> { "flame", "sharp" }
                });
                data.Skills.Add(new SkillRefRecord
                {
                    WuhunId = "W01",
                    SkillId = "W01_active_1",
                    Name = "剑;气|斩:测,试\\名",
                    Type = "active",
                    Slot = 1,
                    Order = 1,
                    RingYear = 423,
                    Element = "fire",
                    AffixCount = 2,
                    Prefix = "烈焰·"
                });
                data.Bones.Add(new BoneEntry
                {
                    Slot = "head",
                    Year = 30000,
                    Affix = "soul"
                });

                var dict = new Dictionary<string, string>
                {
                    { "vanilla_or_other_mod", "keep_me" },
                    { "dd_affix_hp", "30" },
                    { "dd_affix_dmg", "15" },
                    { "dd_phys", "0.1" },
                    { "dd_res_blunt", "5" },
                    { "dd_res_slash", "5" },
                    { "dd_res_pierce", "5" },
                    { "dd_res_chop", "5" },
                    { "dd_res_fire", "5" },
                    { "dd_res_frost", "5" },
                    { "dd_res_lightning", "5" },
                    { "dd_res_poison", "5" },
                    { "dd_ring_years", "423,1760" },
                    { "dd_soul_name", "迷雾行者" },
                    { "dd_model", "5" }
                };

                SoulSaveCodec.Encode(data, dict, persistCooldowns: true);

                // 1) 版本键与规范 S1 分键
                Assert.Equal("1", dict[SoulSaveCodec.KeySchemaVersion]);
                Assert.Equal("1234.5", dict[SoulSaveCodec.KeyExp]);
                Assert.Equal("138.75", dict[SoulSaveCodec.KeySpirit]);
                Assert.Equal("5", dict[SoulSaveCodec.KeyModelTier]);
                Assert.Equal("keep_me", dict["vanilla_or_other_mod"]);

                // 2) 全部 14 个旧冗余/过时键必须被彻底清除
                foreach (string legacyKey in SoulSaveCodec.LegacyRemovedKeys)
                {
                    Assert.False(dict.ContainsKey(legacyKey), $"Legacy key should be removed: {legacyKey}");
                }

                // 3) 往返解码保持精确一致
                var restored = SoulSaveCodec.Decode(dict, defaultSpirit: 50f, persistCooldowns: true);
                Assert.Equal(1, restored.SchemaVersion);
                Assert.Equal(42, restored.Level);
                Assert.Equal(1234.5f, restored.Exp, 3);
                Assert.Equal(138.75f, restored.Spirit, 3);
                Assert.Equal("W01", restored.SoulId);
                Assert.Equal("weapon", restored.SoulCategory);
                Assert.Equal(5, restored.ModelTier);
                Assert.Equal(67.25f, restored.Mastery, 3);
                Assert.Equal(3, restored.RerollCount);
                Assert.Equal("1:5.5;4:12.0", restored.CooldownsText);

                Assert.Equal(2, restored.RingsAbsorbed);
                Assert.Equal("423,1760", restored.RingYearsCsv);
                Assert.Equal(1, restored.Rings[0].Slot);
                Assert.Equal(423, restored.Rings[0].Year);
                Assert.Equal(new[] { "stout", "a,b|c;d:e\\f" }, restored.Rings[0].AffixIds);
                Assert.Equal(2, restored.Rings[1].Slot);
                Assert.Equal(1760, restored.Rings[1].Year);
                Assert.Equal(new[] { "flame", "sharp" }, restored.Rings[1].AffixIds);

                Assert.Single(restored.Skills);
                Assert.Equal("W01", restored.Skills[0].WuhunId);
                Assert.Equal("W01_active_1", restored.Skills[0].SkillId);
                Assert.Equal("剑;气|斩:测,试\\名", restored.Skills[0].Name);
                Assert.Equal("active", restored.Skills[0].Type);
                Assert.Equal(1, restored.Skills[0].Slot);
                Assert.Equal(1, restored.Skills[0].Order);
                Assert.Equal(423, restored.Skills[0].RingYear);
                Assert.Equal("fire", restored.Skills[0].Element);
                Assert.Equal(2, restored.Skills[0].AffixCount);
                Assert.Equal("烈焰·", restored.Skills[0].Prefix);

                Assert.Single(restored.Bones);
                Assert.Equal("head", restored.Bones[0].Slot);
                Assert.Equal(30000, restored.Bones[0].Year);
                Assert.Equal("soul", restored.Bones[0].Affix);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prevCulture;
            }
        }

        [Fact]
        public void RingItemData_WritesItemSchemaV1_AndReadsBackSafely_IndependentFromGearDdVer()
        {
            var customData = new Dictionary<string, string>();
            SoulSaveCodec.WriteRingItemData(customData, 12000, "flame,sharp");

            Assert.Equal("1", customData[SoulSaveCodec.KeyItemSchema]);
            Assert.Equal("12000", customData[SoulSaveCodec.KeyRingYear]);
            Assert.Equal("flame,sharp", customData[SoulSaveCodec.KeyRingAffix]);
            Assert.False(customData.ContainsKey("dd_ver"));

            Assert.True(SoulSaveCodec.TryReadRingItemData(customData, out var read));
            Assert.Equal(1, read.ItemSchemaVersion);
            Assert.False(read.IsFutureSchema);
            Assert.Equal(12000, read.Year);
            Assert.Equal("flame,sharp", read.AffixCsv);

            // 高版本物品扩展数据检测
            customData[SoulSaveCodec.KeyItemSchema] = "99";
            Assert.True(SoulSaveCodec.TryReadRingItemData(customData, out var future));
            Assert.True(future.IsFutureSchema);
            Assert.Equal(99, future.ItemSchemaVersion);
        }

        [Fact]
        public void BoneItemData_WritesItemSchemaV1_AndRoundtripsSlotYearAffixSource()
        {
            var customData = new Dictionary<string, string>();
            SoulSaveCodec.WriteBoneItemData(customData, "legR", 30000, "wind", "Deer");

            Assert.Equal("1", customData[SoulSaveCodec.KeyItemSchema]);
            Assert.Equal("legR", customData["dd_bone"]);
            Assert.Equal("30000", customData["dd_bone_year"]);
            Assert.Equal("wind", customData[BoneSpecial.AffixKey]);
            Assert.Equal("Deer", customData[BoneSpecial.SourceKey]);

            Assert.True(SoulSaveCodec.TryReadBoneItemData(customData, out var read));
            Assert.Equal(1, read.ItemSchemaVersion);
            Assert.False(read.IsFutureSchema);
            Assert.Equal("legR", read.Slot);
            Assert.Equal(30000, read.Year);
            Assert.Equal("wind", read.Affix);
            Assert.Equal("Deer", read.Source);

            // 兼容无 dd_item_schema 的旧物品扩展数据
            customData.Remove(SoulSaveCodec.KeyItemSchema);
            Assert.True(SoulSaveCodec.TryReadBoneItemData(customData, out var legacy));
            Assert.Equal(0, legacy.ItemSchemaVersion);
            Assert.False(legacy.IsFutureSchema);
            Assert.Equal(30000, legacy.Year);
        }

        [Fact]
        public void SoulBoneRules_HandlesEscapedSpecialCharacters_InSlotAndAffix()
        {
            var bones = new List<BoneEntry>
            {
                new BoneEntry { Slot = "head", Year = 50000, Affix = "fire:test;semi|pipe\\slash,comma" }
            };

            string encoded = SoulBoneRules.Save(bones);
            var decoded = SoulBoneRules.Parse(encoded);

            Assert.Single(decoded);
            Assert.Equal("head", decoded[0].Slot);
            Assert.Equal(50000, decoded[0].Year);
            Assert.Equal("fire:test;semi|pipe\\slash,comma", decoded[0].Affix);
        }
    }
}
