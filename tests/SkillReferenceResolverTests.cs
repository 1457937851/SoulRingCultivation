using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class SkillReferenceResolverTests
    {
        [Fact]
        public void EncodeSkills_PersistsOnlyReferenceAndProvenance_NeverSnapshotsStats()
        {
            var skills = new List<SkillRefRecord>
            {
                new SkillRefRecord
                {
                    WuhunId = "W01",
                    SkillId = "W01_active_1",
                    Name = "剑气斩",
                    Type = "active",
                    Slot = 2,
                    Order = 1,
                    RingYear = 800,
                    Element = "fire",
                    AffixCount = 3,
                    Prefix = "烈焰·"
                }
            };

            string encoded = SoulSaveCodec.EncodeSkills(skills);
            var fields = SoulSaveCodec.SplitEscaped(encoded, '|');
            Assert.Equal(10, fields.Count); // 仅 10 个引用字段，不含 School/EffectId/DmgScale/Cd/Spirit 快照
            Assert.DoesNotContain("强攻", encoded);
            Assert.DoesNotContain("1.8", encoded);
        }

        [Fact]
        public void Resolve_ReadsLiveParametersFromCatalog_WhenCatalogUpdates()
        {
            var skillRef = new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = "W01_active_1",
                Name = "剑气斩",
                Type = "active",
                Slot = 1,
                Order = 1,
                RingYear = 1000,
                Element = "fire",
                AffixCount = 1,
                Prefix = "烈焰·"
            };

            var catalogV1 = new SkillCatalog(new[]
            {
                new SkillDefData
                {
                    WuhunId = "W01", SkillId = "W01_active_1", Type = "active", CsvSlot = 1,
                    Name = "剑气斩", School = "强攻", EffectId = "aoe", EffectText = "扇形中伤",
                    DmgScale = 1.8f, Cd = 15f, Spirit = 20f
                }
            });
            var r1 = catalogV1.Resolve(skillRef);
            Assert.False(r1.IsFallback);
            Assert.Equal(1.8f, r1.DmgScale, 3);
            Assert.Equal(15f, r1.Cd, 3);
            Assert.Equal(20f, r1.Spirit, 3);
            Assert.Equal("烈焰·剑气斩", r1.DisplayName);

            // 模拟技能表数值热更新：同一 SkillRef 在新表下自动获得新数值
            var catalogV2 = new SkillCatalog(new[]
            {
                new SkillDefData
                {
                    WuhunId = "W01", SkillId = "W01_active_1", Type = "active", CsvSlot = 1,
                    Name = "剑气斩", School = "强攻", EffectId = "line", EffectText = "剑气穿透",
                    DmgScale = 2.6f, Cd = 10f, Spirit = 35f
                }
            });
            var r2 = catalogV2.Resolve(skillRef);
            Assert.False(r2.IsFallback);
            Assert.Equal(2.6f, r2.DmgScale, 3);
            Assert.Equal(10f, r2.Cd, 3);
            Assert.Equal(35f, r2.Spirit, 3);
            Assert.Equal("line", r2.EffectId);
            Assert.Equal("剑气穿透", r2.EffectText);
        }

        [Fact]
        public void Resolve_HandlesSkillRename_ViaSkillIdOrAliasMap()
        {
            var aliases = new SkillAliasMap();
            aliases.AddNameAlias("W01", "旧破甲刺", "穿甲破防刺");

            var catalog = new SkillCatalog(new[]
            {
                new SkillDefData
                {
                    WuhunId = "W01", SkillId = "W01_active_3", Type = "active", CsvSlot = 3,
                    Name = "穿甲破防刺", School = "敏攻", EffectId = "damage", EffectText = "刺击破甲",
                    DmgScale = 2.1f, Cd = 12f, Spirit = 18f
                }
            }, aliases);

            // 1) 通过别名映射（即使 SkillId 为空或不同）
            var byAliasRef = new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = "",
                Name = "旧破甲刺",
                Type = "active",
                Slot = 3,
                Order = 3,
                RingYear = 1200,
                Prefix = "冰霜·",
                Element = "frost"
            };
            var resAlias = catalog.Resolve(byAliasRef);
            Assert.False(resAlias.IsFallback);
            Assert.Equal("穿甲破防刺", resAlias.Name);
            Assert.Equal("冰霜·穿甲破防刺", resAlias.DisplayName);
            Assert.Equal(2.1f, resAlias.DmgScale, 3);
            Assert.Equal(12f, resAlias.Cd, 3);

            // 2) 通过稳定 SkillId（即使没有别名记录）
            var catalogNoAlias = new SkillCatalog(new[]
            {
                new SkillDefData
                {
                    WuhunId = "W01", SkillId = "W01_active_3", Type = "active", CsvSlot = 3,
                    Name = "新名称", School = "敏攻", EffectId = "damage", EffectText = "新描述",
                    DmgScale = 2.4f, Cd = 9f, Spirit = 15f
                }
            });
            var byIdRef = new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = "W01_active_3",
                Name = "更早之前的名字",
                Type = "active",
                Slot = 2,
                Order = 3
            };
            var resById = catalogNoAlias.Resolve(byIdRef);
            Assert.False(resById.IsFallback);
            Assert.Equal("新名称", resById.Name);
            Assert.Equal(2.4f, resById.DmgScale, 3);
            Assert.Equal(2, resById.Slot);
            Assert.Equal(3, resById.Order);
        }

        [Fact]
        public void Resolve_RetiredOrMissingSkill_ReturnsSafeFallback_WithoutLosingSlot()
        {
            var catalog = new SkillCatalog(new[]
            {
                new SkillDefData
                {
                    WuhunId = "W01", SkillId = "W01_active_1", Type = "active", CsvSlot = 1,
                    Name = "剑气斩", School = "强攻", EffectId = "aoe", DmgScale = 1.8f, Cd = 15f, Spirit = 20f
                }
            });

            var retired = new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = "W01_active_99",
                Name = "已下线秘技",
                Type = "active",
                Slot = 4,
                Order = 2,
                RingYear = 5000,
                Element = "lightning",
                AffixCount = 2,
                Prefix = "雷电·"
            };

            var resolved = catalog.Resolve(retired);
            Assert.True(resolved.IsFallback);
            Assert.Equal(1.0f, resolved.DmgScale, 3);
            Assert.Equal(15f, resolved.Cd, 3);
            Assert.Equal(20f, resolved.Spirit, 3);
            Assert.Equal("damage", resolved.EffectId);
            Assert.Equal("", resolved.School);
            Assert.Equal(4, resolved.Slot);
            Assert.Equal(2, resolved.Order);
            Assert.Equal(5000, resolved.RingYear);
            Assert.Equal("已下线秘技", resolved.Name);
            Assert.Equal("雷电·已下线秘技", resolved.DisplayName);

            // null 引用同样安全兜底不抛异常
            var nullResolved = catalog.Resolve(null);
            Assert.True(nullResolved.IsFallback);
            Assert.Equal(1.0f, nullResolved.DmgScale, 3);
        }

        [Fact]
        public void CreateFromV2Rows_ProducesLiveCatalogRows_WithPresentationWiring()
        {
            // 工单 12 后目录唯一构造入口：主动/被动表管数值，表现表管描述与动作编排。
            // 本用例钉住与旧 ParseSkillsCsvLines 等价的能力：带逗号的 effect_text 原样透传、
            // 带 damage payload 的主动行 EffectId=damage、被动行数值列统一为 0。
            var activeRows = new[]
            {
                new ActiveSkillRowV2
                {
                    WuhunId = "W01", SkillId = "W01_A01", Slot = 1,
                    School = "强攻", NameBase = "剑气斩", DisplayDesc = "扇形中伤",
                    DmgScale = 1.8f, Cd = 15f, SpiritCost = 20f,
                    Payloads = new List<SkillPayloadSpec> { new SkillPayloadSpec(SkillPayloadKind.Damage, SkillParamMap.Empty, "damage:1") }
                }
            };
            var passiveRows = new[]
            {
                new PassiveSkillRowV2
                {
                    WuhunId = "W01", SkillId = "W01_P01", Slot = 1,
                    NameBase = "剑术精通", DisplayDesc = "斩击伤害成长"
                }
            };
            var presentationRows = new[]
            {
                new SkillPresentationRowV2 { SkillId = "W01_A01", EffectText = "扇形,中伤", AnimSpec = "swing_longsword0", SoundKey = "none", Volume = 1f, Pitch = 1f, VfxScale = 1f },
                new SkillPresentationRowV2 { SkillId = "W01_P01", EffectText = "", AnimSpec = "", SoundKey = "none", Volume = 1f, Pitch = 1f, VfxScale = 1f }
            };

            var catalog = SkillCatalog.CreateFromV2Rows(activeRows, passiveRows, presentationRows);

            var activeRef = new SkillRefRecord { WuhunId = "W01", SkillId = "W01_A01", Name = "剑气斩", Type = "active", Slot = 1, Order = 1 };
            var ra = catalog.Resolve(activeRef);
            Assert.False(ra.IsFallback);
            Assert.Equal(1.8f, ra.DmgScale, 3);
            Assert.Equal(15f, ra.Cd, 3);
            Assert.Equal(20f, ra.Spirit, 3);
            Assert.Equal("damage", ra.EffectId);    // 带 damage payload 的主动行 → EffectId=damage
            Assert.Equal("扇形,中伤", ra.EffectText); // 表现表 effect_text 原样透传（含逗号）
            Assert.Equal("swing_longsword0", ra.AnimSpec);

            var passiveRef = new SkillRefRecord { WuhunId = "W01", SkillId = "W01_P01", Name = "剑术精通", Type = "passive", Slot = 1, Order = 2 };
            var rp = catalog.Resolve(passiveRef);
            Assert.False(rp.IsFallback);
            Assert.Equal("passive", rp.EffectId);
            Assert.Equal(0f, rp.DmgScale, 3);
            Assert.Equal(0f, rp.Cd, 3);
            Assert.Equal(0f, rp.Spirit, 3);
        }

        [Fact]
        public void EffectTextOfAndFallbackPool_ResolveRenamedSkillViaAliasMap()
        {
            var aliases = new SkillAliasMap();
            aliases.AddNameAlias("B01", "旧狼嚎", "狂野狼嚎");

            var catalog = new SkillCatalog(new[]
            {
                new SkillDefData
                {
                    WuhunId = "B01", SkillId = "B01_active_1", Type = "active", CsvSlot = 1,
                    Name = "狂野狼嚎", School = "强攻", EffectId = "aoe", EffectText = "群狼震慑",
                    DmgScale = 2.0f, Cd = 12f, Spirit = 18f
                }
            }, aliases);

            Assert.Equal("群狼震慑", catalog.EffectTextOf("B18", "旧狼嚎"));
            var resolved = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "B18",
                Name = "旧狼嚎",
                Type = "active",
                Slot = 1,
                Order = 1
            });
            Assert.False(resolved.IsFallback);
            Assert.Equal("狂野狼嚎", resolved.Name);
            Assert.Equal("群狼震慑", resolved.EffectText);
            Assert.Equal(2.0f, resolved.DmgScale, 3);
        }
    }
}
