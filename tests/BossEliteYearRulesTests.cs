using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 2026-12-20 尘拍板「让 boss 精英年份直接生成下一个地区极限年份」＋当日追加口径「JotunWarrior（极北）也直接取最大值」：
    ///   ① 世界 Boss（8 只，单源 MonsterAnchorRules.IsWorldBoss）掷中精英（概率 1% 不变）时，
    ///      年份不再在老家精英区间随机，而是直接取「目标地区精英区间上限」（emax，受 cfg 区间覆盖影响）；不打折、不随机、不受 skew 影响；
    ///   ② 进度顺序 Meadows→BlackForest→Swamp→Mountain→Plains→Mistlands→Ashlands→DeepNorth（单源
    ///      MonsterScalingRules.TryGetNextRegionBiome，与 HasNextRegion 同扫描）；
    ///   ③ 极北 Boss（JotunWarrior）无下一地区 → 取老家 DeepNorth 自己的精英上限 emax（默认 1500000，受 cfg 覆盖）；
    ///      ⇒ 全部 8 只世界 Boss 精英年份都是确定的「极限年」；
    ///   ④ 非 Boss 精英照旧（各生态精英区间按偏向随机）；非精英 Boss 照旧（普通区间）。
    /// 宿主层带 Unity 依赖，离线用源码锁钉接线位置（RollYear / TryBossEliteYear / ResolveHomeBiomeKey）。
    /// </summary>
    public sealed class BossEliteYearRulesTests
    {
        // ---------- 1. 「下一地区」键单源 ----------

        [Theory]
        [InlineData("Meadows", "BlackForest")]
        [InlineData("BlackForest", "Swamp")]
        [InlineData("Swamp", "Mountain")]
        [InlineData("Mountain", "Plains")]
        [InlineData("Plains", "Mistlands")]
        [InlineData("Mistlands", "Ashlands")]
        [InlineData("Ashlands", "DeepNorth")]
        public void TryGetNextRegionBiome_SevenRegionsWithNext(string biomeKey, string expectedNext)
        {
            string next;
            Assert.True(MonsterScalingRules.TryGetNextRegionBiome(biomeKey, out next));
            Assert.Equal(expectedNext, next);
            // 与既有 HasNextRegion 判据一致（同一份进度顺序扫描，不得各自漂移）
            Assert.True(MonsterScalingRules.HasNextRegion(biomeKey));
        }

        [Theory]
        [InlineData("DeepNorth")]
        [InlineData("Ocean")]
        [InlineData("None")]
        [InlineData("UnknownBiome")]
        [InlineData("")]
        [InlineData(null)]
        public void TryGetNextRegionBiome_NoNextRegion_ReturnsFalse(string biomeKey)
        {
            string next = "sentinel";
            Assert.False(MonsterScalingRules.TryGetNextRegionBiome(biomeKey, out next));
            Assert.Null(next);
            Assert.False(MonsterScalingRules.HasNextRegion(biomeKey));
        }

        // ---------- 2. 世界 Boss 名单（8 只）单源 ----------

        [Theory]
        [InlineData("Eikthyr")]
        [InlineData("gd_king")]
        [InlineData("Bonemass")]
        [InlineData("Dragon")]
        [InlineData("GoblinKing")]
        [InlineData("SeekerQueen")]
        [InlineData("Fader")]
        [InlineData("JotunWarrior")]
        public void IsWorldBoss_EightBosses(string prefab)
        {
            Assert.True(MonsterAnchorRules.IsWorldBoss(prefab));
        }

        [Theory]
        [InlineData("Aspect_Eikthyr")]
        [InlineData("Aspect_Fader")]
        [InlineData("Wolf")]
        [InlineData("Fenring")]
        [InlineData("Greydwarf")]
        [InlineData("Boar")]
        [InlineData("FrozenKing_p3")]
        [InlineData("eikthyr")]          // 大小写敏感（Ordinal）：写错大小写不命中
        [InlineData("Eikthyr ")]
        [InlineData("")]
        [InlineData(null)]
        public void IsWorldBoss_NonBoss_ReturnsFalse(string prefab)
        {
            Assert.False(MonsterAnchorRules.IsWorldBoss(prefab));
        }

        [Fact]
        public void WorldBossList_MatchesAnchorTable_BiomeLockEntries_ExactlyEight()
        {
            var bosses = new[]
            {
                "Eikthyr", "gd_king", "Bonemass", "Dragon", "GoblinKing", "SeekerQueen", "Fader", "JotunWarrior"
            };

            // 8 只世界 Boss 都必须在锚点表里是 BiomeLock（老家生态键只存锚点表一份，名单不复制老家键）
            int biomeLockBosses = 0;
            foreach (string prefab in bosses)
            {
                MonsterAnchor anchor;
                Assert.True(MonsterAnchorRules.TryGetAnchor(prefab, out anchor), "世界 Boss 未进锚点表：" + prefab);
                Assert.Equal(MonsterAnchorKind.BiomeLock, anchor.Kind);
                if (MonsterAnchorRules.IsWorldBoss(prefab)) biomeLockBosses++;
            }
            Assert.Equal(8, biomeLockBosses);

            // 锚点表里 BiomeLock 且属世界 Boss 的条目恰 8 条（名单与锚点表不得多出漏掉）
            int lockCount = 0;
            int lockBossCount = 0;
            foreach (var kv in MonsterAnchorRules.Anchors)
            {
                if (kv.Value.Kind != MonsterAnchorKind.BiomeLock) continue;
                lockCount++;
                if (MonsterAnchorRules.IsWorldBoss(kv.Key)) lockBossCount++;
            }
            Assert.Equal(8, lockBossCount);
            Assert.True(lockCount >= 17, "BiomeLock 条目数不得因本批减少（8 Boss + 7 Aspect + 狼群 + cultist = 17 起步）");
        }

        // ---------- 3. Boss 精英年份 = 下一地区精英上限 ----------

        [Theory]
        [InlineData("Eikthyr", "Meadows", 2500)]              // 下一地区黑森林精英 1500–2500 → 2500
        [InlineData("gd_king", "BlackForest", 8000)]          // 下一地区沼泽 5000–8000
        [InlineData("Bonemass", "Swamp", 25000)]              // 下一地区雪山 15000–25000
        [InlineData("Dragon", "Mountain", 45000)]             // 下一地区平原 25000–45000
        [InlineData("GoblinKing", "Plains", 150000)]          // 下一地区迷雾 90000–150000
        [InlineData("SeekerQueen", "Mistlands", 600000)]      // 下一地区灰烬 350000–600000
        [InlineData("Fader", "Ashlands", 1500000)]            // 下一地区极北 500000–1500000
        public void TryResolveBossEliteYear_BossWithNextRegion_ReturnsNextRegionEliteMax(
            string prefab, string homeBiome, int expectedYear)
        {
            int year;
            Assert.True(MonsterAnchorRules.TryResolveBossEliteYear(prefab, expectedYear, out year));
            Assert.Equal(expectedYear, year);

            // 交叉验证：期望值 == Core 默认区间表里「下一地区」的 emax（不硬写常量，防默认区间改了漂移）
            string next;
            Assert.True(MonsterScalingRules.TryGetNextRegionBiome(homeBiome, out next));
            int dmin, dmax, demin, demax;
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange(next, out dmin, out dmax, out demin, out demax));
            Assert.Equal(demax, expectedYear);
        }

        [Fact]
        public void TryResolveBossEliteYear_AllEightBosses_DeterministicEmax_FollowProgressOrderOrHome()
        {
            var bosses = new[]
            {
                "Eikthyr", "gd_king", "Bonemass", "Dragon", "GoblinKing", "SeekerQueen", "Fader", "JotunWarrior"
            };

            int withNext = 0;
            int resolved = 0;
            foreach (string prefab in bosses)
            {
                MonsterAnchor anchor;
                Assert.True(MonsterAnchorRules.TryGetAnchor(prefab, out anchor));

                // 目标地区：有下一地区 → 下一地区；无下一地区（极北 Boss）→ 老家自己（2026-12-20 追加口径）
                string next;
                string targetBiome = MonsterScalingRules.TryGetNextRegionBiome(anchor.HomeBiome, out next)
                    ? next
                    : anchor.HomeBiome;

                int dmin, dmax, demin, demax;
                Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange(targetBiome, out dmin, out dmax, out demin, out demax));

                int year;
                Assert.True(MonsterAnchorRules.TryResolveBossEliteYear(prefab, demax, out year), "Boss 精英年份必须可解析：" + prefab);
                Assert.Equal(demax, year);
                resolved++;

                int hmin, hmax, hemin, hemax;
                Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange(anchor.HomeBiome, out hmin, out hmax, out hemin, out hemax));
                if (MonsterScalingRules.TryGetNextRegionBiome(anchor.HomeBiome, out _))
                {
                    withNext++;
                    // 有下一地区：上限一定高于老家精英上限（不然「下一地区极限年份」名不副实）
                    Assert.True(year > hemax);
                }
                else
                {
                    // 无下一地区（仅极北 Boss JotunWarrior）：取老家自己精英上限（= hemax，默认 1500000）
                    Assert.Equal("JotunWarrior", prefab);
                    Assert.Equal("DeepNorth", anchor.HomeBiome);
                    Assert.Equal(hemax, year);
                    Assert.Equal(1500000, year);
                }
            }
            Assert.Equal(7, withNext);    // 8 只里恰 7 只有下一地区
            Assert.Equal(8, resolved);    // 全部 8 只 Boss 精英年份都有确定 emax（无一是 false/随机回退）
        }

        [Fact]
        public void TryResolveBossEliteYear_JotunWarrior_DeepNorthEmax_NoNextRegionNeeded()
        {
            // 2026-12-20 追加口径：无下一地区（DeepNorth）的精英上限同样可作目标值
            int dmin, dmax, demin, demax;
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("DeepNorth", out dmin, out dmax, out demin, out demax));
            Assert.Equal(1500000, demax);
            Assert.False(MonsterScalingRules.TryGetNextRegionBiome("DeepNorth", out _));

            int year;
            Assert.True(MonsterAnchorRules.TryResolveBossEliteYear("JotunWarrior", demax, out year));
            Assert.Equal(demax, year);

            // Core 新口径：只判 IsWorldBoss ∧ eliteMax > 0，不再要求老家有下一地区
            foreach (string boss in new[] { "Eikthyr", "gd_king", "Bonemass", "Dragon", "GoblinKing", "SeekerQueen", "Fader", "JotunWarrior" })
            {
                int y;
                Assert.True(MonsterAnchorRules.TryResolveBossEliteYear(boss, demax, out y));
                Assert.Equal(demax, y);
            }
        }

        [Fact]
        public void TryResolveBossEliteYear_UsesPassedEmax_NotHardcodedDefault()
        {
            // 「极限年份」按下一地区 emax（受 cfg 区间覆盖影响）：宿主 Range 传进来的就是权威值，不打折、不随机
            int year;
            Assert.True(MonsterAnchorRules.TryResolveBossEliteYear("Eikthyr", 7777, out year));
            Assert.Equal(7777, year);

            int year2;
            Assert.True(MonsterAnchorRules.TryResolveBossEliteYear("Fader", 2500000, out year2));
            Assert.Equal(2500000, year2);

            // 极北 Boss 同样吃传入的 emax（cfg 覆盖老家 DeepNorth 区间时随 cfg 走，不硬写 1500000）
            int year3;
            Assert.True(MonsterAnchorRules.TryResolveBossEliteYear("JotunWarrior", 3333333, out year3));
            Assert.Equal(3333333, year3);

            // 与 skew 无关：重复调用结果恒定（纯函数，无随机）
            for (int i = 0; i < 20; i++)
            {
                int y;
                Assert.True(MonsterAnchorRules.TryResolveBossEliteYear("Eikthyr", 7777, out y));
                Assert.Equal(7777, y);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(int.MinValue)]
        public void TryResolveBossEliteYear_InvalidEliteMax_FallsBackToLegacyBehavior(int badMax)
        {
            int year = -123;
            Assert.False(MonsterAnchorRules.TryResolveBossEliteYear("Eikthyr", badMax, out year));
            Assert.Equal(0, year);   // 回退信号：调用方照旧 RollWeighted(nemin, nemax)

            // 极北 Boss 同样：上限非法 → false 回退（不因「无下一地区」而特殊）
            int year2 = -123;
            Assert.False(MonsterAnchorRules.TryResolveBossEliteYear("JotunWarrior", badMax, out year2));
            Assert.Equal(0, year2);
        }

        [Theory]
        [InlineData("Woar")]
        [InlineData("Aspect_Eikthyr")]
        [InlineData("Greydwarf")]
        [InlineData("")]
        [InlineData(null)]
        public void TryResolveBossEliteYear_NonBoss_AlwaysFalse_KeepsEliteRangeRandom(string prefab)
        {
            // 非 Boss 的精英怪照旧在各自生态精英区间按偏向随机（绝不能套用 Boss 的「极限年」）
            int year = -123;
            Assert.False(MonsterAnchorRules.TryResolveBossEliteYear(prefab, 2500, out year));
            Assert.Equal(0, year);
        }

        // ---------- 4. 宿主接线源码锁 ----------

        [Fact]
        public void SourceLock_RollYear_EliteBranch_TakesBossEliteYearBeforeWeighted()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            string rollBody = SourceLockKit.ExtractMethodBody(monsterYear,
                "public static int RollYear(Heightmap.Biome biome, string prefabName, out bool elite)");

            // 精英概率 1% 口径不动：仍读 CfgEliteChance → Core 默认 DefaultEliteChance
            Assert.Contains("DouluoPlugin.CfgEliteChance", rollBody);
            Assert.Contains("MonsterScalingRules.DefaultEliteChance", rollBody);
            Assert.Contains("if (elite)", rollBody);

            // 精英分支：先试 Boss 下一地区上限，不适用才回退 RollWeighted(nemin, nemax)
            Assert.Contains("TryBossEliteYear(biome, prefabName, out int bossEliteYear)", rollBody);
            Assert.Contains("return RollWeighted(nemin, nemax);", rollBody);
            Assert.Contains("return RollWeighted(nmin, nmax);", rollBody);
            int idxElite = rollBody.IndexOf("if (elite)", StringComparison.Ordinal);
            int idxBoss = rollBody.IndexOf("TryBossEliteYear(biome, prefabName, out int bossEliteYear)", StringComparison.Ordinal);
            int idxEliteFallback = rollBody.IndexOf("return RollWeighted(nemin, nemax);", StringComparison.Ordinal);
            int idxNormal = rollBody.IndexOf("return RollWeighted(nmin, nmax);", StringComparison.Ordinal);
            Assert.True(idxElite >= 0 && idxBoss > idxElite, "Boss 精英年份判定必须在 if (elite) 分支内");
            Assert.True(idxEliteFallback > idxBoss, "RollWeighted(nemin, nemax) 必须作为 Boss 分支不适用时的回退（之后）");
            Assert.True(idxNormal > idxEliteFallback, "非精英 Boss/普通怪仍走普通区间 RollWeighted(nmin, nmax)");

            // 掷年与 ResolveYearRange 同源（既有锁不变：合并点必须在加权掷年之前）
            int idxResolve = rollBody.IndexOf("ResolveYearRange(biome, prefabName,", StringComparison.Ordinal);
            Assert.True(idxResolve >= 0 && idxBoss > idxResolve, "ResolveYearRange 必须先于 Boss 精英判定");
        }

        [Fact]
        public void SourceLock_TryBossEliteYear_UsesHomeKey_RangeEmax_AndCoreSingleSources()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            string body = SourceLockKit.ExtractMethodBody(monsterYear,
                "public static bool TryBossEliteYear(Heightmap.Biome biome, string prefabName, out int year)");

            // 世界 Boss 判据走 Core 单源，宿主不得自己抄一份名单
            Assert.Contains("MonsterAnchorRules.IsWorldBoss(prefabName)", body);
            // 老家键必须来自锚点解析（异生态召唤的 Boss 才算得对目标地区），不得直接拿 biome 参数当老家
            Assert.Contains("string homeKey = ResolveHomeBiomeKey(biome, prefabName);", body);
            Assert.DoesNotContain("TryGetNextRegionBiome(BiomeKey(biome)", body);
            // 目标地区：默认老家自己（极北 Boss 无下一地区 → 取老家上限），有下一地区才改取下一地区（Core 单源）
            Assert.Contains("string targetKey = homeKey;", body);
            Assert.Contains("MonsterScalingRules.TryGetNextRegionBiome(homeKey, out nextKey)", body);
            Assert.Contains("targetKey = nextKey;", body);
            // 目标地区键经宿主 TryBiomeFromKey 反查枚举
            Assert.Contains("TryBiomeFromKey(targetKey, out targetBiome)", body);
            // 极限年份读宿主 Range（受 cfg 覆盖影响），不得硬写常量
            Assert.Contains("Range(targetBiome, out targetEmin, out targetEmax)", body);
            Assert.Contains("MonsterAnchorRules.TryResolveBossEliteYear(prefabName, targetEmax, out year)", body);
            Assert.DoesNotContain("2500", body);
            Assert.DoesNotContain("1500000", body);
            Assert.DoesNotContain("RollWeighted", body);

            int idxBoss = body.IndexOf("MonsterAnchorRules.IsWorldBoss(prefabName)", StringComparison.Ordinal);
            int idxHome = body.IndexOf("ResolveHomeBiomeKey(biome, prefabName)", StringComparison.Ordinal);
            int idxDefault = body.IndexOf("string targetKey = homeKey;", StringComparison.Ordinal);
            int idxNext = body.IndexOf("TryGetNextRegionBiome(homeKey, out nextKey)", StringComparison.Ordinal);
            int idxOverride = body.IndexOf("targetKey = nextKey;", StringComparison.Ordinal);
            int idxBiome = body.IndexOf("TryBiomeFromKey(targetKey, out targetBiome)", StringComparison.Ordinal);
            int idxRange = body.IndexOf("Range(targetBiome, out targetEmin, out targetEmax)", StringComparison.Ordinal);
            int idxResolve = body.IndexOf("MonsterAnchorRules.TryResolveBossEliteYear(", StringComparison.Ordinal);
            Assert.True(idxBoss >= 0 && idxHome > idxBoss && idxDefault > idxHome && idxNext > idxDefault
                && idxOverride > idxNext && idxBiome > idxOverride && idxRange > idxBiome && idxResolve > idxRange,
                "判定链顺序必须为：IsWorldBoss → ResolveHomeBiomeKey → targetKey=homeKey → TryGetNextRegionBiome 覆盖 → TryBiomeFromKey(targetKey) → Range(targetBiome) → TryResolveBossEliteYear");
        }

        [Fact]
        public void SourceLock_HostDoesNotCopyBossListOrHomeBiomes()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            // 宿主不得再抄一份 Boss 名字表 / 老家生态键
            foreach (string name in new[] { "Eikthyr", "gd_king", "Bonemass", "Dragon", "GoblinKing", "SeekerQueen", "Fader", "JotunWarrior" })
            {
                Assert.DoesNotContain("\"" + name + "\"", monsterYear);
            }
            // 世界 Boss 名单只在 MonsterAnchorRules 一处字面量定义（本批新增的 HashSet）
            string anchor = ReadSource("src", "Core", "MonsterAnchorRules.cs");
            Assert.Contains("\"Eikthyr\", \"gd_king\", \"Bonemass\", \"Dragon\", \"GoblinKing\", \"SeekerQueen\", \"Fader\", \"JotunWarrior\"", anchor);
            string scaling = ReadSource("src", "Core", "MonsterScalingRules.cs");
            Assert.DoesNotContain("\"gd_king\"", scaling);
            Assert.DoesNotContain("\"JotunWarrior\"", scaling);
        }

        [Fact]
        public void SourceLock_ResolveHomeBiomeKey_MirrorsResolveYearRange()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            string resolveBody = SourceLockKit.ExtractMethodBody(monsterYear,
                "public static void ResolveYearRange(Heightmap.Biome biome, string prefabName,");
            string homeBody = SourceLockKit.ExtractMethodBody(monsterYear,
                "private static string ResolveHomeBiomeKey(Heightmap.Biome biome, string prefabName)");

            // 两处必须同口径：cfg 显式判定（IsExplicitOverride cfgSpec/defaultSpec）+ BiomeLock 老家 + TryBiomeFromKey 反查
            Assert.Contains("MonsterAnchorRules.IsExplicitOverride(cfgSpec, defaultSpec)", resolveBody);
            Assert.Contains("MonsterAnchorRules.IsExplicitOverride(cfgSpec, defaultSpec)", homeBody);
            Assert.Contains("MonsterAnchorKind.BiomeLock", resolveBody);
            Assert.Contains("MonsterAnchorKind.BiomeLock", homeBody);
            Assert.Contains("TryBiomeFromKey(anchor.HomeBiome, out home)", resolveBody);
            Assert.Contains("TryBiomeFromKey(anchor.HomeBiome, out home)", homeBody);
            Assert.Contains("MonsterScalingRules.TryGetDefaultBiomeRange(biomeKey, out defaultSpec)", homeBody);
            Assert.Contains("string biomeKey = BiomeKey(biome);", homeBody);
            // 老家键兜底 = 出生生态（cfg 显式 / 非 BiomeLock / 未知生态）
            Assert.Contains("return biomeKey;", homeBody);
        }

        [Fact]
        public void NegativeLock_EliteScaleAndBodyScaleUntouched()
        {
            // 本批只改「Boss 精英年份」：群系精英倍率单源（EliteScaleForBiome）与体型系数口径零改动
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "MonsterScalingRules.cs"));
            string scaleBody = SourceLockKit.ExtractMethodBody(core,
                "public static float EliteScaleForBiome(bool elite, string biomeKey, float configured)");
            Assert.Contains("HasNextRegion(biomeKey)", scaleBody);
            Assert.Contains("EliteScale(elite, configured)", scaleBody);
            Assert.Contains("public static bool HasNextRegion(string biomeKey)", core);
            Assert.Contains("public static bool TryGetNextRegionBiome(string biomeKey, out string nextBiomeKey)", core);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
