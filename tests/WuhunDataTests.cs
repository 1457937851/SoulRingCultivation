using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class WuhunDataTests
    {
        // 单测运行目录被重定向到 E:\tools\dotnet-home\test-bin，无法靠 cwd 找仓库；
        // 用 [CallerFilePath] 在编译期把本文件绝对路径烘进来，再回退一级拿到仓库根（仅离线门禁用）。
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        [Fact]
        public void Embedded_ContainsAllFiftySixUniqueWuhuns_WithCorrectTwoHandedFlags()
        {
            Assert.Equal(56, WuhunData.Embedded.Length);
            Assert.Equal(56, FourCsvValidator.ExpectedWuhunCount);

            var ids = new HashSet<string>();
            foreach (var def in WuhunData.Embedded)
            {
                Assert.True(ids.Add(def.Id), "Duplicate embedded id: " + def.Id);
            }

            Assert.Null(WuhunData.ById("W09"));
            Assert.True(WuhunData.ById("W19").TwoHanded);
            Assert.True(WuhunData.ById("W20").TwoHanded);
            Assert.True(WuhunData.ById("W21").TwoHanded);
            Assert.False(WuhunData.ById("W01").TwoHanded);
            Assert.False(WuhunData.ById("S01").TwoHanded);
            Assert.Null(WuhunData.ById("NON_EXISTENT"));
        }

        [Fact]
        public void Embedded_MatchesWuhunCsv_ForAllFiftySixRows()
        {
            // 工单 12 后此测试是 `wuhun.csv` ↔ `WuhunData.Embedded` 逐字段一致性的唯一守门人：
            // 旧 Gate c（check-data 的 Embedded 交叉核对段）已随旧五表退役，xUnit（Gate d）承接该覆盖。
            string csvPath = Path.Combine(RepoRoot(), "data", "wuhun.csv");
            Assert.True(File.Exists(csvPath), "找不到 data/wuhun.csv: " + csvPath);

            var fromCsv = WuhunData.ParseCsvLines(File.ReadAllLines(csvPath));
            Assert.Equal(56, fromCsv.Count);

            var embedded = new Dictionary<string, WuhunDef>(StringComparer.Ordinal);
            foreach (var def in WuhunData.Embedded) embedded[def.Id] = def;
            Assert.Equal(56, embedded.Count);

            // CSV 与内置表必须把 W22 放在同一位置（紧跟 W21 的器武魂末位），
            // 避免一边追加到尾部、一边插在中间造成两个觉醒池下标漂移
            Assert.Equal("W22", WuhunData.Embedded[19].Id);
            Assert.Equal("W22", fromCsv[19].Id);
            Assert.Equal("W21", fromCsv[18].Id);

            foreach (var csv in fromCsv)
            {
                WuhunDef emb;
                Assert.True(embedded.TryGetValue(csv.Id, out emb), "WuhunData.Embedded 缺失 ID: " + csv.Id);
                Assert.Equal(csv.Category, emb.Category);
                Assert.Equal(csv.Name, emb.Name);
                // Standards N1：alias 也纳入逐字 parity（W19/W20/W21 曾缺失 CSV 的「新增，」前缀）
                Assert.Equal(csv.Alias, emb.Alias);
                Assert.Equal(csv.TwoHanded, emb.TwoHanded);
                Assert.Equal(csv.BasePanelMult, emb.BasePanelMult, 3);
                Assert.Equal(csv.GrowthMult, emb.GrowthMult, 3);
                // M4-02 切片 A1：tint_rgb / form_kit 也纳入逐字段 parity（离线兜底表与 CSV 逐行一致）
                Assert.Equal(csv.TintRgb, emb.TintRgb);
                Assert.Equal(csv.FormKit, emb.FormKit);
                // M5-01 切片 1b（R13）：profile/tri_*/weakness_profile 纳入逐字段 parity
                Assert.Equal(csv.Profile, emb.Profile);
                Assert.Equal(csv.TriSpeed, emb.TriSpeed);
                Assert.Equal(csv.TriAtkSpd, emb.TriAtkSpd);
                Assert.Equal(csv.TriArmor, emb.TriArmor);
                Assert.Equal(csv.WeaknessProfile, emb.WeaknessProfile);
            }
        }

        [Fact]
        public void ProfileColumns_AllBeastBossRowsFilledAndValid_AllWeaponRowsEmpty()
        {
            int beastBoss = 0, weapon = 0;
            foreach (var def in WuhunData.Embedded)
            {
                if (def.Category == "weapon")
                {
                    weapon++;
                    Assert.Equal("", def.Profile);
                    Assert.Equal("", def.TriSpeed);
                    Assert.Equal("", def.TriAtkSpd);
                    Assert.Equal("", def.TriArmor);
                    Assert.Equal("", def.WeaknessProfile);
                    continue;
                }
                beastBoss++;
                Assert.False(string.IsNullOrEmpty(def.Profile), def.Id + " 的 profile 不应为空");
                Assert.True(BeastProfileRules.IsKnownProfile(def.Profile), def.Id + " 的 profile '" + def.Profile + "' 未收录");
                Assert.True(BeastProfileRules.IsKnownTri(def.TriSpeed), def.Id + " 的 tri_speed '" + def.TriSpeed + "' 非法");
                Assert.True(BeastProfileRules.IsKnownTri(def.TriAtkSpd), def.Id + " 的 tri_atkspd '" + def.TriAtkSpd + "' 非法");
                Assert.True(BeastProfileRules.IsKnownTri(def.TriArmor), def.Id + " 的 tri_armor '" + def.TriArmor + "' 非法");
                Assert.True(BeastProfileRules.IsKnownWeakness(def.WeaknessProfile), def.Id + " 的 weakness_profile '" + def.WeaknessProfile + "' 未收录");
            }
            Assert.Equal(20, weapon);
            Assert.Equal(36, beastBoss);
        }

        [Fact]
        public void TwoHandedSouls_CarryTableMultipliers_OthersStayNeutral()
        {
            var twoHandedIds = new[] { "W19", "W20", "W21" };
            foreach (string id in twoHandedIds)
            {
                var def = WuhunData.ById(id);
                Assert.NotNull(def);
                Assert.True(def.TwoHanded, id + " 应为双手武器");
                Assert.Equal(1.35f, def.BasePanelMult, 3);
                Assert.Equal(1.25f, def.GrowthMult, 3);
            }

            foreach (var def in WuhunData.Embedded)
            {
                if (Array.IndexOf(twoHandedIds, def.Id) >= 0) continue;
                Assert.False(def.TwoHanded, def.Id + " 不应是双手武器");
                Assert.Equal(1.00f, def.BasePanelMult, 3);
                Assert.Equal(1.00f, def.GrowthMult, 3);
            }
        }

        [Fact]
        public void ParseCsvLines_ReadsTwoHandedFromColumnFour_NotColumnFive()
        {
            var lines = new[]
            {
                "wuhun_id|wuhun_category|wuhun_name|alias|two_handed|base_panel_mult|growth_mult",
                "",
                "W01|weapon|剑||0|1.00|1.00",
                "W19|weapon|双手剑|新增，技能池复用单手剑|1|1.35|1.25",
                "S01|boss|赤血灵鹿|Eikthyr|0|1.00|1.00"
            };

            var parsed = WuhunData.ParseCsvLines(lines);

            Assert.Equal(3, parsed.Count);
            Assert.False(parsed[0].TwoHanded);
            Assert.True(parsed[1].TwoHanded);
            Assert.Equal("新增，技能池复用单手剑", parsed[1].Alias);
            Assert.Equal("boss", parsed[2].Category);
            Assert.Equal("Eikthyr", parsed[2].Alias);
        }

        [Fact]
        public void ParseCsvLines_ReadsPanelAndGrowthMultipliers_AndFallsBackToNeutral()
        {
            var lines = new[]
            {
                "wuhun_id|wuhun_category|wuhun_name|alias|two_handed|base_panel_mult|growth_mult",
                "W21|weapon|双手锤||1|1.35|1.25",
                "W20|weapon|双手斧||1|1.35",   // 缺 growth_mult → 退回 1.00
                "W19|weapon|双手剑||1|0|0",     // 非法 0 倍率 → 退回 1.00
                "W01|weapon|剑||0"              // 完全没有倍率列 → 全 1.00
            };

            var parsed = WuhunData.ParseCsvLines(lines);

            Assert.Equal(4, parsed.Count);
            Assert.Equal(1.35f, parsed[0].BasePanelMult, 3);
            Assert.Equal(1.25f, parsed[0].GrowthMult, 3);
            Assert.Equal(1.35f, parsed[1].BasePanelMult, 3);
            Assert.Equal(1.00f, parsed[1].GrowthMult, 3);
            Assert.Equal(1.00f, parsed[2].BasePanelMult, 3);
            Assert.Equal(1.00f, parsed[2].GrowthMult, 3);
            Assert.Equal(1.00f, parsed[3].BasePanelMult, 3);
            Assert.Equal(1.00f, parsed[3].GrowthMult, 3);
        }

        [Fact]
        public void ParseCsvLines_ReadsTintRgbAndFormKit_FromNewNineColumnLayout()
        {
            var lines = new[]
            {
                "wuhun_id|wuhun_category|wuhun_name|alias|two_handed|base_panel_mult|growth_mult|tint_rgb|form_kit",
                "W01|weapon|剑||0|1.00|1.00||",
                "B01|beast|疾风狼||0|1.00|1.00|#F28C73|canine",
                "S08|boss|冰霜巨人|Jotnar|0|1.00|1.00|#D9EBFF|boss_jotun",
                "B24|beast|厄妖|Elaking|0|1.00|1.00|#8CD9FF|brute_frost_elaking"
            };

            var parsed = WuhunData.ParseCsvLines(lines);

            Assert.Equal(4, parsed.Count);
            // 器武魂：新两列留空
            Assert.Equal("", parsed[0].TintRgb);
            Assert.Equal("", parsed[0].FormKit);
            // 兽武魂 / Boss 魂：金表值逐列就位
            Assert.Equal("#F28C73", parsed[1].TintRgb);
            Assert.Equal("canine", parsed[1].FormKit);
            Assert.Equal("#D9EBFF", parsed[2].TintRgb);
            Assert.Equal("boss_jotun", parsed[2].FormKit);
            Assert.Equal("#8CD9FF", parsed[3].TintRgb);
            Assert.Equal("brute_frost_elaking", parsed[3].FormKit);
        }

        [Fact]
        public void ParseCsvLines_ToleratesLegacySevenColumnRows_WithEmptyTintAndFormKit()
        {
            // M4-02 切片 A1 兼容契约：7 列旧输入不炸，tint_rgb/form_kit 按缺失列回落空串
            var lines = new[]
            {
                "wuhun_id|wuhun_category|wuhun_name|alias|two_handed|base_panel_mult|growth_mult",
                "B05|beast|霜龙||0|1.00|1.00",
                "W19|weapon|双手剑|技能池复用单手剑|1|1.35|1.25"
            };

            var parsed = WuhunData.ParseCsvLines(lines);

            Assert.Equal(2, parsed.Count);
            Assert.Equal("", parsed[0].TintRgb);
            Assert.Equal("", parsed[0].FormKit);
            Assert.Equal("", parsed[1].TintRgb);
            Assert.Equal("", parsed[1].FormKit);
            Assert.Equal(1.35f, parsed[1].BasePanelMult, 3);
        }

        [Fact]
        public void Embedded_TintRgbIsLosslessHexOfBeastFormRulesTintFor()
        {
            // M4-02 切片 A1 无损契约：Embedded（与 data/wuhun.csv 逐行 parity）的 tint_rgb 必须
            // 逐字等于 BeastFormRules.TintFor 的 24-bit RGB 十六进制形态；这是后续切片把染色接管线
            // 从代码表切到 CSV 前必须钉死的等价性守门人，防止两张表之间静默分叉。
            // Standards N2（防同源循环自证）：TintFor 读的就是 Embedded/CSV 的 tint_rgb 本身，
            // 只断言「TintFor == Embedded」恒真；因此叠加两块独立外部锚点——
            // ① 36 兽/Boss 全部落在 13 色金表内（金表 = 历史硬编码 switch 的视觉成品，独立于当前表数据）；
            // ② 代表 ID 逐字锁死确切色值（与 BeastFormRulesTests.TintFor_GoldenTable36Souls 同源金表）。
            var goldenPalette = new HashSet<string>(StringComparer.Ordinal)
            {
                "#F28C73", "#FF8C40", "#80FF80", "#CCB89E", "#8CD9FF",
                "#FF5952", "#8CD973", "#73F28C", "#99D9FF", "#FF9933",
                "#8CFFD9", "#73BFFF", "#D9EBFF"
            };
            var representative = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "B01", "#F28C73" }, { "B05", "#8CD9FF" }, { "B06", "#80FF80" },
                { "B07", "#CCB89E" }, { "B14", "#8CD9FF" },
                { "S01", "#FF5952" }, { "S08", "#D9EBFF" }
            };
            int beastLike = 0;
            int vessel = 0;
            foreach (var def in WuhunData.Embedded)
            {
                if (def.Category == "weapon")
                {
                    // truebody-glow 波：器武魂也有个性色（真身武器光膜色），form_kit 仍必须为空
                    vessel++;
                    Assert.False(string.IsNullOrEmpty(def.TintRgb), def.Id + " 器武魂 tint_rgb 不得为空（补色单锁）");
                    Assert.Equal(BeastFormRules.TintFor(def.Id).ToHexRgb(), def.TintRgb);
                    Assert.Equal("", def.FormKit);
                    continue;
                }
                beastLike++;
                Assert.Equal(BeastFormRules.TintFor(def.Id).ToHexRgb(), def.TintRgb);
                Assert.True(goldenPalette.Contains(def.TintRgb), def.Id + " 的配色 " + def.TintRgb + " 不在 13 色金表内");
                Assert.False(string.IsNullOrEmpty(def.FormKit), def.Id + " 的 form_kit 不应为空");
                string expectedRep;
                if (representative.TryGetValue(def.Id, out expectedRep))
                {
                    Assert.Equal(expectedRep, def.TintRgb);
                }
            }
            Assert.Equal(36, beastLike); // B01~B28 + S01~S08 全部覆盖
            Assert.Equal(20, vessel);     // W01-W08/W10-W13/W15-W18/W19-W22 器武魂全部有色
        }

        [Fact]
        public void ParseCsvLines_AcceptsPipeSeparatedWuhunTable_FromTicket08()
        {
            // 工单 08 把 data/wuhun.csv 切成 `|` 分隔（UTF-8 无 BOM + LF，与四表统一口径）。
            // 工单 12 删除了 `,` 逗号回落分支后，解析器严格按 `|` 解析，表头照旧跳过。
            var lines = new[]
            {
                "wuhun_id|wuhun_category|wuhun_name|alias|two_handed|base_panel_mult|growth_mult",
                "W01|weapon|剑||0|1.00|1.00",
                "W19|weapon|双手剑|技能池复用单手剑|1|1.35|1.25",
                "W22|weapon|灵肴鼎|酒杯|0|1.00|1.00",
                "B18|beast|芬里|Fenring|0|1.00|1.00",
                "W02|weapon|斧||0|1.00|1.00"
            };

            var parsed = WuhunData.ParseCsvLines(lines);

            Assert.Equal(5, parsed.Count);
            Assert.Equal("W01", parsed[0].Id);
            Assert.Equal("剑", parsed[0].Name);
            Assert.Equal("", parsed[0].Alias);
            Assert.False(parsed[0].TwoHanded);

            Assert.Equal("W19", parsed[1].Id);
            Assert.Equal("技能池复用单手剑", parsed[1].Alias);
            Assert.True(parsed[1].TwoHanded);
            Assert.Equal(1.35f, parsed[1].BasePanelMult, 3);
            Assert.Equal(1.25f, parsed[1].GrowthMult, 3);

            Assert.Equal("W22", parsed[2].Id);
            Assert.Equal("灵肴鼎", parsed[2].Name);
            Assert.Equal("酒杯", parsed[2].Alias);

            Assert.Equal("B18", parsed[3].Id);
            Assert.Equal("beast", parsed[3].Category);
            Assert.Equal("Fenring", parsed[3].Alias);

            Assert.Equal("W02", parsed[4].Id);
            Assert.Equal("斧", parsed[4].Name);
            Assert.Equal(1.00f, parsed[4].BasePanelMult, 3);

            // 工单 12：逗号行已不再支持（严格 `|` 解析），按列数不足整行跳过
            var legacyComma = WuhunData.ParseCsvLines(new[] { "W09,weapon,鞭,,0,1.00,1.00" });
            Assert.Empty(legacyComma);
        }

        [Theory]
        [InlineData(0.02f, "boss")]
        [InlineData(0.25f, "weapon")]
        [InlineData(0.80f, "beast")]
        public void Roll_RandomCategory_UsesExpectedProbabilityBuckets(float unitValue, string expectedCategory)
        {
            var def = WuhunData.Roll("random", () => unitValue, count => 0);

            Assert.NotNull(def);
            Assert.Equal(expectedCategory, def.Category);
        }

        [Fact]
        public void Roll_ExplicitAndUnknownCategories_SelectFromPoolDeterministically()
        {
            var boss = WuhunData.Roll("boss", () => 0.99f, count =>
            {
                Assert.Equal(8, count);
                return 0;
            });
            Assert.Equal("S01", boss.Id);

            var any = WuhunData.Roll("other", () => 0f, count =>
            {
                Assert.Equal(56, count);
                return 55;
            });
            Assert.Equal("S08", any.Id);
        }

        [Fact]
        public void W22_FoodSoul_IsWeaponCategory_AndReachableFromRandomAndWeaponPools()
        {
            // 第 56 武魂：食物系器武魂，原版酒杯（Tankard）外观，单手持（非双手）
            var def = WuhunData.ById("W22");
            Assert.NotNull(def);
            Assert.Equal("weapon", def.Category);
            Assert.Equal("灵肴鼎", def.Name);
            Assert.Equal("酒杯", def.Alias);
            Assert.False(def.TwoHanded);
            Assert.Equal(1.00f, def.BasePanelMult, 3);
            Assert.Equal(1.00f, def.GrowthMult, 3);

            // A) 随机觉醒池：r 落在 [0.06, 0.53) 的 weapon 桶里必须能抽到 W22
            var randomHits = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < 20; i++)
            {
                int cursor = i;
                var rolled = WuhunData.Roll("random", () => 0.25f, count => cursor % count);
                Assert.Equal("weapon", rolled.Category);
                randomHits.Add(rolled.Id);
            }
            Assert.Contains("W22", randomHits);
            Assert.Equal(20, randomHits.Count);

            // B) 定向「器武魂」觉醒池：20 个器武魂全覆盖（含 W22），绝不混入兽魂 / Boss 魂
            var weaponHits = new List<string>();
            for (int i = 0; i < 20; i++)
            {
                int cursor = i;
                var rolled = WuhunData.Roll("weapon", () => 0f, count =>
                {
                    Assert.Equal(20, count);
                    return cursor;
                });
                weaponHits.Add(rolled.Id);
            }
            Assert.Contains("W22", weaponHits);
            Assert.DoesNotContain("B01", weaponHits);
            Assert.DoesNotContain("S01", weaponHits);
            Assert.Equal(20, weaponHits.Count);
        }

        // ---------- M5-01 切片 3：随机池黑名单 6 + K11 B04 灵鹿 = 7 ----------

        [Fact]
        public void RandomPool_BlacklistedBeasts_NeverAppearFromBeastOrRandomBuckets()
        {
            // 黑名单 7 只保留在册（老存档可用），但绝不从随机觉醒/洗练/迁移的随机池抽出
            var blacklist = new[] { "B04", "B09", "B12", "B13", "B21", "B22", "B24" };
            foreach (string id in blacklist)
            {
                Assert.NotNull(WuhunData.ById(id)); // 行仍在
                Assert.True(WuhunData.IsRandomPoolExcluded(id));
            }
            Assert.False(WuhunData.IsRandomPoolExcluded("B01"));
            Assert.False(WuhunData.IsRandomPoolExcluded(null));

            var rng = new Random(20261125);

            // A) 定向 beast 池：种子随机大量抽取，黑名单 7 只零命中，其余 21 只全覆盖
            var beastHits = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < 8000; i++)
            {
                var def = WuhunData.Roll("beast", () => 0f, n => rng.Next(n));
                Assert.NotNull(def);
                Assert.Equal("beast", def.Category);
                Assert.False(WuhunData.IsRandomPoolExcluded(def.Id), def.Id + " 不应从 beast 池抽出");
                beastHits.Add(def.Id);
            }
            Assert.Equal(21, beastHits.Count);

            // B) random 桶落在兽武魂分支（r≥0.53）时同样零命中
            var randomBeastHits = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < 8000; i++)
            {
                var def = WuhunData.Roll("random", () => 0.8f, n => rng.Next(n));
                Assert.NotNull(def);
                Assert.Equal("beast", def.Category);
                Assert.False(WuhunData.IsRandomPoolExcluded(def.Id), def.Id + " 不应从 random 兽武魂桶抽出");
                randomBeastHits.Add(def.Id);
            }
            Assert.Equal(21, randomBeastHits.Count);
        }

        [Fact]
        public void Roll_OtherPath_IsUnfiltered_CanStillReachBlacklistedSoul()
        {
            // 「other」未知类别路径不做黑名单过滤：仍按全部 56 在册武魂均匀索引（黑名单不删 roster）。
            // 直接索引到黑名单兽 B09 在 All 中的下标（20 只器武魂之后第 9 只 beast → 20 + 8 = 28），
            // 验证该路径不被过滤（与 beast/random 桶的过滤形成对照）。
            WuhunDef def = WuhunData.Roll("other", () => 0f, count =>
            {
                Assert.Equal(56, count);
                return 28;
            });
            Assert.NotNull(def);
            Assert.Equal("B09", def.Id);
        }

        [Fact]
        public void Roll_SelfBuiltPool_FiltersBlacklist_AndEmptyPoolDoesNotCrash()
        {
            // 自建池过滤语义：Roll(pool, "beast") 跳过黑名单，只从非黑名单兽中取
            var pool = new List<WuhunDef>
            {
                WuhunData.ById("B09"),  // 黑名单
                WuhunData.ById("B10"),  // 非黑名单
                WuhunData.ById("B12"),  // 黑名单
                WuhunData.ById("B14"),  // 非黑名单
            };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < 200; i++)
            {
                var def = WuhunData.Roll(pool, "beast", () => 0f, n => (i * 7) % n);
                Assert.NotNull(def);
                Assert.False(WuhunData.IsRandomPoolExcluded(def.Id), def.Id + " 不应从自建 beast 池抽出");
                seen.Add(def.Id);
            }
            Assert.Equal(2, seen.Count);
            Assert.Contains("B10", seen);
            Assert.Contains("B14", seen);

            // 空池边界：自建池全部为黑名单兽时，过滤后池为空 → 走现有空池兜底（返回 source[0]），不崩溃、不死循环
            var onlyExcluded = new List<WuhunDef> { WuhunData.ById("B09"), WuhunData.ById("B12") };
            var fallback = WuhunData.Roll(onlyExcluded, "beast", () => 0f, n => 0);
            Assert.NotNull(fallback);         // 现有空池语义：不抛异常、不无限循环
            Assert.Equal("B09", fallback.Id); // 返回 source[0]（生产环境 beast 桶永远非空，此分支仅测试可达）
        }

        [Fact]
        public void ById_BlacklistedBeast_StillResolves_ForLegacySaves()
        {
            // 老存档已抽到黑名单兽的玩家不受影响：行仍在、ById 仍能解析出完整 profile
            var def = WuhunData.ById("B09");
            Assert.NotNull(def);
            Assert.Equal("beast", def.Category);
            Assert.Equal("灰矮人", def.Name);
            Assert.Equal("法伤", def.Profile);
            Assert.True(WuhunData.IsRandomPoolExcluded("B09"));
        }
    }
}
