using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 工单 11 切片 B2：四表活目录、20 定制技复合伤害 / scope_tag、v1→v2 迁移到原语计划端到端回归门禁。
    /// </summary>
    public sealed class M2SliceB2Tests
    {
        [Fact]
        public void DamageCalculator_CompositeSecondaryType_SplitsTotalBasePreservingElementBonus()
        {
            var input = new SkillDamageInput
            {
                PlayerLevel = 10,
                RingsAbsorbed = 3,
                DmgScale = 3.6f,
                YearMultiplier = 1.0f,
                MasteryPct = 0f,
                ArchetypeMultiplier = 1.0f,
                WuhunDmgMultiplier = 1.0f,
                SkillCoeff = 1.0f,
                PrimaryDamageType = "lightning",
                SecondaryDamageType = "blunt",
                SecondaryRatio = 0.4f,
                Element = "fire",
                ElementBonusPct = 20f
            };

            // SkillPower(10, 3) = 54; totalBase = 54 * 3.6 = 194.4
            // Primary (lightning, 60%) = 116.64; Secondary (blunt, 40%) = 77.76; Fire affix (+20% of 194.4) = 38.88
            var result = SkillDamageCalculator.Calculate(input);
            Assert.Equal("lightning", result.PrimaryDamageType);
            Assert.Equal("blunt", result.SecondaryDamageType);
            Assert.Equal(116.64f, result.PrimaryDamage, 2);
            Assert.Equal(77.76f, result.SecondaryDamage, 2);
            Assert.Equal(38.88f, result.ElementBonusDamage, 2);
            Assert.Equal("fire", result.ElementType);
            Assert.Equal(233.28f, result.TotalDamage, 2);
        }

        [Fact]
        public void ScopeTagRules_CompositeDamage_CollectsPrimaryTypeOnly()
        {
            var actErrors = new List<string>();
            var actives = SkillCsvV2Parser.ParseActiveCsv(ReadDataText("active_skill_defs.csv"), "active_skill_defs.csv", actErrors);
            Assert.Empty(actErrors);

            ActiveSkillRowV2 w03a02 = null;
            foreach (var row in actives)
            {
                if (row.SkillId == "W03_A02") { w03a02 = row; break; }
            }
            Assert.NotNull(w03a02);
            Assert.True(SkillPrimitivePlan.TryCompile(w03a02, out var plan, out string err), err);

            IReadOnlyList<string> tags = SkillScopeTagRules.CollectTags(plan, "", "lightning", WuhunArchetype.OffenseMelee);
            Assert.Contains("lightning", tags);
            // R3a2：`secondary_type` 机制已删 ⇒ 副类型不再进 scope tag（CSV 里的 blunt 零消费）
            Assert.DoesNotContain("blunt", tags);
        }

        [Fact]
        public void SkillCatalog_CreateFromV2Rows_ExposesAll1009DefinitionsAcross56Wuhuns()
        {
            var actErrors = new List<string>();
            var pasErrors = new List<string>();
            var presErrors = new List<string>();

            var actives = SkillCsvV2Parser.ParseActiveCsv(ReadDataText("active_skill_defs.csv"), "active_skill_defs.csv", actErrors);
            var passives = SkillCsvV2Parser.ParsePassiveCsv(ReadDataText("passive_skill_defs.csv"), "passive_skill_defs.csv", pasErrors);
            var presentations = SkillCsvV2Parser.ParsePresentationCsv(ReadDataText("skill_presentation.csv"), "skill_presentation.csv", presErrors);

            Assert.Empty(actErrors);
            Assert.Empty(pasErrors);
            Assert.Empty(presErrors);

            var catalog = SkillCatalog.CreateFromV2Rows(actives, passives, presentations);
            Assert.Equal(56, catalog.WuhunCount);
            Assert.Equal(1009, catalog.Definitions.Count);

            int activeCount = 0;
            int passiveCount = 0;
            foreach (var def in catalog.Definitions)
            {
                if (def.Type == SkillIdFormat.TypeActive) activeCount++;
                else if (def.Type == SkillIdFormat.TypePassive) passiveCount++;
                Assert.False(string.IsNullOrEmpty(def.DisplayDesc), def.SkillId + " missing DisplayDesc");
                Assert.False(string.IsNullOrEmpty(def.EffectText), def.SkillId + " missing EffectText");
                Assert.False(string.IsNullOrEmpty(def.AnimSpec), def.SkillId + " missing AnimSpec");
            }
            Assert.Equal(505, activeCount);
            Assert.Equal(504, passiveCount);
        }

        [Fact]
        public void EndToEnd_V1SaveMigration_ResolvesAgainstV2Catalog_AndCompilesAllSkills()
        {
            var actErrors = new List<string>();
            var pasErrors = new List<string>();
            var presErrors = new List<string>();

            var actives = SkillCsvV2Parser.ParseActiveCsv(ReadDataText("active_skill_defs.csv"), "active_skill_defs.csv", actErrors);
            var passives = SkillCsvV2Parser.ParsePassiveCsv(ReadDataText("passive_skill_defs.csv"), "passive_skill_defs.csv", pasErrors);
            var presentations = SkillCsvV2Parser.ParsePresentationCsv(ReadDataText("skill_presentation.csv"), "skill_presentation.csv", presErrors);

            Assert.Empty(actErrors);
            Assert.Empty(pasErrors);
            Assert.Empty(presErrors);

            var catalog = SkillCatalog.CreateFromV2Rows(actives, passives, presentations);
            var plansById = new Dictionary<string, SkillPrimitivePlan>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in actives)
            {
                Assert.True(SkillPrimitivePlan.TryCompile(row, out var plan, out string err), row.SkillId + ": " + err);
                plansById[row.SkillId] = plan;
            }
            Assert.Equal(505, plansById.Count);

            var v1Save = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SoulSaveCodec.KeySchemaVersion, "1" },
                { SoulSaveCodec.KeyLevel, "55" },
                { SoulSaveCodec.KeySoulId, "W01" },
                { SoulSaveCodec.KeySoulCategory, "weapon" },
                {
                    SoulSaveCodec.KeySkills,
                    "W01|W01_active_1|剑气斩|active|1|1|1000|fire|1|烈焰·;"
                    + "W01|W01_active_2|万剑归宗|active|2|2|2000||1|;"
                    + "W02|W02_active_9|斧刃风暴|active|9|3|5000||1|;"
                    + "W03|W03_active_2|雷霆重击|active|2|4|10000||1|;"
                    + "B18|B18_active_1|撕咬|active|1|5|1200||1|;"
                    + "W01|W01_passive_2|剑意凝神|passive|2|6|1500||1|"
                }
            };

            var migrated = SchemaMigrator.LoadAndMigrate(v1Save);
            Assert.Equal(SchemaLoadStatus.Migrated, migrated.Status);
            Assert.Equal(3, migrated.CurrentVersion);
            Assert.Equal(6, migrated.Data.Skills.Count);

            for (int i = 0; i < migrated.Data.Skills.Count; i++)
            {
                var rec = migrated.Data.Skills[i];
                Assert.True(SkillIdFormat.IsCanonical(rec.SkillId), "未规范化：" + rec.SkillId);

                var resolved = catalog.Resolve(rec);
                Assert.False(resolved.IsFallback, rec.SkillId + " 落入 Fallback");
                Assert.Equal(rec.SkillId, resolved.SkillId);

                if (rec.Type == "active")
                {
                    Assert.True(plansById.ContainsKey(resolved.SkillId), "缺少 V2 原语计划：" + resolved.SkillId);
                }
            }
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
