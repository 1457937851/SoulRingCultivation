using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 怪物年份体系二期 issue 01「怪种锚点（温和钳制）」：Core 纯规则离线锁定。
    /// 规则本体在 src/Core/MonsterAnchorRules.cs（零 Unity 依赖），宿主合并点在
    /// src/MonsterYear.cs 的 RollYear/EnsureInfo（位置由 MonsterAnchorHostTests 的源码锁看住）。
    ///
    /// 档位边界单源纪律：本文件所有「档位」断言一律用 MonsterScalingRules.TierName 当 oracle，
    /// 不另写一份 100/1000/10000 边界常量。
    /// </summary>
    public sealed class MonsterAnchorRulesTests
    {
        // S19 区间重构后现值：普通 80000-300000、精英 350000-600000
        private const string AshlandsSpec = "80000-300000,350000-600000";
        private const string MeadowsSpec = "10-400,500-900";

        // ---------- 1. 表键卫生：必须是 prefab 内部名，不能是本地化 token ----------

        [Fact]
        public void AnchorTable_KeysArePrefabNames_NotLocalizationTokens()
        {
            Assert.NotEmpty(MonsterAnchorRules.Anchors);

            foreach (KeyValuePair<string, MonsterAnchor> kv in MonsterAnchorRules.Anchors)
            {
                string key = kv.Key;
                Assert.False(string.IsNullOrWhiteSpace(key), "锚点表出现空 prefab 键");
                Assert.DoesNotContain(" ", key);
                Assert.DoesNotContain("\t", key);
                // m_name 本地化 token 形如 $enemy_greydwarf：混进表里就永远不会命中 GetPrefabName
                Assert.False(key.StartsWith("$", StringComparison.Ordinal), "锚点键混入本地化 token：" + key);
                Assert.False(key.EndsWith(".prefab", StringComparison.Ordinal), "锚点键应是 prefab 名不是资产路径：" + key);
                Assert.DoesNotContain("Assets/", key);
            }

            // Ordinal 大小写敏感：GetPrefabName 返回的是 "Boar"，"boar" 必须查不到（否则键盘误配会静默命中）
            MonsterAnchor ignored;
            Assert.False(MonsterAnchorRules.TryGetAnchor("boar", out ignored));
            Assert.True(MonsterAnchorRules.TryGetAnchor("Boar", out ignored));
            Assert.False(MonsterAnchorRules.TryGetAnchor(null, out ignored));
            Assert.False(MonsterAnchorRules.TryGetAnchor("", out ignored));
            Assert.False(MonsterAnchorRules.TryGetAnchor("NoSuchPrefab_DoesNotExist", out ignored));
        }

        // ---------- 2. 弱怪必填条目（拍板①点名 + 草案表） ----------

        [Theory]
        [InlineData("Boar")]
        [InlineData("Deer")]
        [InlineData("Greyling")]
        [InlineData("Greydwarf")]
        [InlineData("Greydwarf_Elite")]
        [InlineData("Greydwarf_Shaman")]
        [InlineData("Hare")]
        [InlineData("Seal")]
        [InlineData("Neck")]
        [InlineData("Tick")]
        [InlineData("SeekerBrood")]
        [InlineData("Bat")]
        [InlineData("Surtling")]
        [InlineData("Blob")]
        [InlineData("BlobElite")]
        [InlineData("Leech")]
        [InlineData("Skeleton")]
        [InlineData("Skeleton_Poison")]
        [InlineData("Skeleton_Meadows")]
        [InlineData("Skeleton_Mountains")]
        [InlineData("Skeleton_Swamps")]
        [InlineData("Skeleton_NoArcher")]
        [InlineData("Deathsquito")]
        [InlineData("BlobLava")]
        [InlineData("Charred_Twitcher")]
        public void AnchorTable_RequiredWeakEntriesPresent(string prefab)
        {
            MonsterAnchor anchor;
            Assert.True(MonsterAnchorRules.TryGetAnchor(prefab, out anchor), "弱怪锚点缺失：" + prefab);
            Assert.Equal(MonsterAnchorKind.Cap, anchor.Kind);
            Assert.True(anchor.CapExclusive > 1, prefab + " 的 CapExclusive 非法：" + anchor.CapExclusive);
        }

        // ---------- 3. 特殊怪显式条目：8 Boss / Aspect ×7 / 事件怪 ----------

        [Theory]
        [InlineData("Eikthyr", "Meadows")]
        [InlineData("gd_king", "BlackForest")]
        [InlineData("Bonemass", "Swamp")]
        [InlineData("Dragon", "Mountain")]
        [InlineData("GoblinKing", "Plains")]
        [InlineData("SeekerQueen", "Mistlands")]
        [InlineData("Fader", "Ashlands")]
        [InlineData("JotunWarrior", "DeepNorth")]
        public void AnchorTable_AllEightBossesLocked(string prefab, string homeBiome)
        {
            MonsterAnchor anchor;
            Assert.True(MonsterAnchorRules.TryGetAnchor(prefab, out anchor), "Boss 锚点缺失：" + prefab);
            Assert.Equal(MonsterAnchorKind.BiomeLock, anchor.Kind);
            Assert.Equal(homeBiome, anchor.HomeBiome);
            // 老家生态键必须是 Core 现成生态键（否则宿主解析不出区间 → 静默回草地兜底）
            Assert.True(MonsterScalingRules.DefaultBiomeRanges.ContainsKey(homeBiome), "老家生态键不在 Core 九键里：" + homeBiome);
        }

        [Theory]
        [InlineData("Aspect_Eikthyr")]
        [InlineData("Aspect_Elder")]
        [InlineData("Aspect_Bonemass")]
        [InlineData("Aspect_Moder")]
        [InlineData("Aspect_Yagluth")]
        [InlineData("Aspect_SeekerQueen")]
        [InlineData("Aspect_Fader")]
        public void AnchorTable_SpecialCategoriesPresent_AspectSevenLockedToDeepNorth(string prefab)
        {
            MonsterAnchor anchor;
            Assert.True(MonsterAnchorRules.TryGetAnchor(prefab, out anchor), "Aspect 锚点缺失：" + prefab);
            Assert.Equal(MonsterAnchorKind.BiomeLock, anchor.Kind);
            Assert.Equal("DeepNorth", anchor.HomeBiome);
        }

        [Fact]
        public void AnchorTable_SpecialCategoriesPresent_EventWolfAndCultistLocked()
        {
            MonsterAnchor wolf, cultist;
            Assert.True(MonsterAnchorRules.TryGetAnchor("Wolf", out wolf), "事件怪狼群锚点缺失");
            Assert.Equal(MonsterAnchorKind.BiomeLock, wolf.Kind);
            Assert.Equal("Mountain", wolf.HomeBiome);
            Assert.True(MonsterAnchorRules.TryGetAnchor("Fenring", out cultist), "山间 cultist 头目锚点缺失");
            Assert.Equal(MonsterAnchorKind.BiomeLock, cultist.Kind);
            Assert.Equal("Mountain", cultist.HomeBiome);
        }

        [Theory]
        // 强怪：无条目 = 直通所在生态全区间（B 表文档化意图）
        [InlineData("Troll")]
        [InlineData("Bjorn")]
        [InlineData("StoneGolem")]
        [InlineData("Lox")]
        [InlineData("Gjall")]
        [InlineData("Morgen")]
        [InlineData("Barka")]
        [InlineData("Elaking")]
        [InlineData("Unbjorn")]
        [InlineData("Serpent")]
        [InlineData("BonemawSerpent")]
        [InlineData("Hatchling")]
        [InlineData("Wraith")]
        [InlineData("Abomination")]
        [InlineData("Asksvin")]
        [InlineData("Volture")]
        [InlineData("FallenValkyrie")]
        [InlineData("Ulv")]
        [InlineData("Charred_Melee")]
        [InlineData("Charred_Archer")]
        [InlineData("Charred_Mage")]
        // 地下城主力（刀锋骷髅以外）：沼泽主力直通
        [InlineData("Draugr")]
        [InlineData("Draugr_Elite")]
        [InlineData("Draugr_Ranged")]
        // 平原主力（Fuling 系真实 prefab 名是 Goblin 系）
        [InlineData("Goblin")]
        [InlineData("GoblinShaman")]
        [InlineData("GoblinBrute")]
        [InlineData("Seeker")]
        [InlineData("SeekerBrute")]
        // Hildir 迷你 Boss 其余条目：本波豁免（洞穴↔生态映射待波 B 端内核对）
        [InlineData("Fenring_Cultist_Hildir")]
        [InlineData("GoblinBrute_Hildir")]
        [InlineData("GoblinShaman_Hildir")]
        [InlineData("GoblinBruteBros")]
        [InlineData("Skeleton_Hildir")]
        // 生态专属骷髅变体：刻意不钳（极北骷髅本该吃极北百万年档）
        [InlineData("Skeleton_DeepNorth")]
        [InlineData("Skeleton_aspect")]
        // Hildir 洞穴 Boss 房余下的变体（名字已核实、生态映射待端内）
        [InlineData("GoblinShaman_Staff_Hildir")]
        // 驯养/召唤类不归本单（issue 02 域）
        [InlineData("Skeleton_Friendly")]
        [InlineData("Seal_Pup")]
        [InlineData("Boar_piggy")]
        [InlineData("Wolf_cub")]
        // 未证活跃生成 / 场景专属 / 遗留变体（豁免理由见 MonsterAnchorRules 表 D 段注释）
        [InlineData("BlobFrost")]
        [InlineData("BlobMork")]
        [InlineData("BlobMorkMini")]
        [InlineData("Ghost_old")]
        [InlineData("Ghost_Void")]
        // 友方 NPC：草案无条目（现状直通），留尘拍板
        [InlineData("Dverger")]
        public void AnchorTable_ExemptCategories_NotAnchored(string prefab)
        {
            MonsterAnchor anchor;
            Assert.False(MonsterAnchorRules.TryGetAnchor(prefab, out anchor),
                "该 prefab 本波应是「豁免/直通」：无锚点条目，实际却命中 " + anchor.Kind);
        }

        // ---------- 4. 档位边界一致性：MonsterScalingRules.TierName 当 oracle ----------
        [Fact]
        public void AnchorTable_EveryBiomeLockHomeBiomeIsCoreKey()
        {
            // 全部 BiomeLock（不只 8 Boss）的老家键必须是 Core 九键之一：
            // 表外键会在宿主 TryBiomeFromKey 解析失败 → 静默退回出生区间，锚定形同虚设。
            int lockEntries = 0;
            foreach (KeyValuePair<string, MonsterAnchor> kv in MonsterAnchorRules.Anchors)
            {
                if (kv.Value.Kind != MonsterAnchorKind.BiomeLock) continue;
                lockEntries++;
                Assert.False(string.IsNullOrEmpty(kv.Value.HomeBiome), kv.Key + " 的 HomeBiome 为空");
                Assert.True(MonsterScalingRules.DefaultBiomeRanges.ContainsKey(kv.Value.HomeBiome),
                    kv.Key + " 的老家生态键不在 Core 九键里：" + kv.Value.HomeBiome);
            }
            Assert.True(lockEntries >= 17, "BiomeLock 条目数不足（8 Boss + 7 Aspect + 狼群 + cultist = 17 起步）");
        }

        [Fact]
        public void CapOracle_TierNameConsistency()
        {
            var allowedTier = new HashSet<string>(StringComparer.Ordinal) { "十年", "百年", "千年" };
            int capEntries = 0;
            foreach (KeyValuePair<string, MonsterAnchor> kv in MonsterAnchorRules.Anchors)
            {
                MonsterAnchor a = kv.Value;
                if (a.Kind != MonsterAnchorKind.Cap) continue;
                capEntries++;

                int insideTier = a.CapExclusive - 1;
                Assert.True(a.CapExclusive >= 2, kv.Key + " 的 CapExclusive 过小");
                Assert.True(MonsterScalingRules.TierName(insideTier) != MonsterScalingRules.TierName(a.CapExclusive),
                    kv.Key + " 的 CapExclusive=" + a.CapExclusive + " 未跨档（不是档位边界，钳制语义含混）");
                Assert.Contains(MonsterScalingRules.TierName(insideTier), allowedTier);
            }
            Assert.Equal(35, capEntries);
        }

        // ---------- 5. ApplyCap：同生态不缩水 ----------

        [Fact]
        public void ApplyCap_WithinHomeBiome_Unchanged()
        {
            Assert.True(MonsterScalingRules.ParseRange(MeadowsSpec, out int min, out int max, out int emin, out int emax));

            MonsterAnchorRules.ApplyCap(min, max, emin, emax, MonsterAnchorRules.CapCentury,
                out int nmin, out int nmax, out int nemin, out int nemax);

            Assert.Equal(min, nmin);
            Assert.Equal(max, nmax);
            Assert.Equal(emin, nemin);
            Assert.Equal(emax, nemax);
        }

        // ---------- 6. Cap 生效条件（2026-12-02 第 2 次拍板）：仅青青草原钳制，黑森林往上完全直通 ----------

        [Fact]
        public void ApplyAnchor_NonMeadowsBiome_CapEntryPassesThroughEntireRange()
        {
            // 旧版（本用例前身 ApplyCap_CrossBiome_ClampsWholeRange）断言「灰烬之地出生的 Boar 被钳到 ≤999」；
            // 尘 2026-12-02 第 2 次拍板后反了：黑森林往上弱怪**完全直通**（含精英段），所以 Boar 在灰烬之地
            // 真的会抽到 30 万年。本用例直接锁这个反转（防将来有人把跨生态钳制顺手加回来）。
            MonsterAnchor boar;
            Assert.True(MonsterAnchorRules.TryGetAnchor("Boar", out boar));
            Assert.Equal(MonsterAnchorKind.Cap, boar.Kind);

            int checkedBiomes = 0;
            foreach (KeyValuePair<string, string> biome in MonsterScalingRules.DefaultBiomeRanges)
            {
                if (MonsterAnchorRules.IsCapActiveBiome(biome.Key)) continue;   // Meadows 另有专门用例验
                checkedBiomes++;
                Assert.True(MonsterScalingRules.ParseRange(biome.Value, out int min, out int max, out int emin, out int emax),
                    biome.Key + " 的默认区间解析失败");

                MonsterAnchorRules.ApplyAnchor(true, boar, false, biome.Key,
                    min, max, emin, emax,
                    min, max, emin, emax,
                    out int nmin, out int nmax, out int nemin, out int nemax);

                string label = "Boar@" + biome.Key;
                Assert.Equal(min, nmin);
                Assert.Equal(max, nmax);
                Assert.Equal(emin, nemin);
                Assert.Equal(emax, nemax);
                // 反证：若哪天又被钳，这两个断言会先报（当前八生态普通/精英上限均 > 999）
                Assert.True(nmax > 999, label + " 普通上限被钳到了 " + nmax);
                Assert.True(nemin > 999, label + " 精英下界被钳到了 " + nemin);
            }
            Assert.Equal(8, checkedBiomes);   // 九生态减 Meadows
        }

        [Fact]
        public void ApplyAnchor_NonMeadowsBiome_DoesNotClampEvenOtherwiseHugeSyntheticRange()
        {
            // 合成输入（不依赖生态现值）：即使区间整段高得离谱，非草原生态也不得钳制任何一值——
            // 包括精英下界（旧版 ApplyCap 会把 nemin 拉回 nmin+1 附近，这里必须原样保留）
            Assert.True(MonsterScalingRules.ParseRange("20000-300000,350000-600000", out int min, out int max, out int emin, out int emax));
            MonsterAnchor boar;
            Assert.True(MonsterAnchorRules.TryGetAnchor("Boar", out boar));

            MonsterAnchorRules.ApplyAnchor(true, boar, false, "Ashlands",
                min, max, emin, emax,
                min, max, emin, emax,
                out int nmin, out int nmax, out int nemin, out int nemax);

            Assert.Equal(20000, nmin);
            Assert.Equal(300000, nmax);
            Assert.Equal(350000, nemin);
            Assert.Equal(600000, nemax);
        }

        [Fact]
        public void ApplyAnchor_DeepNorth_CapEntryKeepsMillionYearRange()
        {
            // 终局生态最有价值的一端：极北的弱怪（含精英段 50万-150万）必须原样保留，
            // 否则「极北出百万年环」的整条链路会被弱怪锚点默默断掉。
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("DeepNorth", out int min, out int max, out int emin, out int emax));
            MonsterAnchor greyling;
            Assert.True(MonsterAnchorRules.TryGetAnchor("Greyling", out greyling));

            MonsterAnchorRules.ApplyAnchor(true, greyling, false, "DeepNorth",
                min, max, emin, emax,
                min, max, emin, emax,
                out int nmin, out int nmax, out int nemin, out int nemax);

            Assert.Equal(min, nmin);
            Assert.Equal(max, nmax);
            Assert.Equal(emin, nemin);
            Assert.Equal(emax, nemax);
            Assert.Equal(1500000, nemax);
            Assert.Equal("百万年", MonsterScalingRules.TierName(nemax));
        }

        [Fact]
        public void CapActiveBiome_OnlyMeadows()
        {
            // 生效生态单源：只有 Meadows 静默靠拢；其余八键（含 AshLands↔"Ashlands" 坑）全不得生效
            Assert.Equal("Meadows", MonsterAnchorRules.CapBiome);
            Assert.True(MonsterAnchorRules.IsCapActiveBiome("Meadows"));
            Assert.False(MonsterAnchorRules.IsCapActiveBiome("BlackForest"));
            Assert.False(MonsterAnchorRules.IsCapActiveBiome("Swamp"));
            Assert.False(MonsterAnchorRules.IsCapActiveBiome("Mountain"));
            Assert.False(MonsterAnchorRules.IsCapActiveBiome("Plains"));
            Assert.False(MonsterAnchorRules.IsCapActiveBiome("Mistlands"));
            Assert.False(MonsterAnchorRules.IsCapActiveBiome("Ashlands"));
            Assert.False(MonsterAnchorRules.IsCapActiveBiome("DeepNorth"));
            Assert.False(MonsterAnchorRules.IsCapActiveBiome("Meadows "));   // Ordinal 严格，不允许大小写/空格偏差
            Assert.False(MonsterAnchorRules.IsCapActiveBiome("meadows"));
            Assert.False(MonsterAnchorRules.IsCapActiveBiome(null));
            Assert.False(MonsterAnchorRules.IsCapActiveBiome(""));
            Assert.True(MonsterScalingRules.DefaultBiomeRanges.ContainsKey(MonsterAnchorRules.CapBiome));
        }

        [Fact]
        public void ApplyCap_LowerBoundIsClampedToo_NotOnlyTheTop()
        {
            // 纯函数仍能钳（机制保留）：草原区间若抬高、或将来政策改回多生态，ApplyCap 直接生效。
            // 合成输入（不依赖生态现值，防未来区间再变时用例失效）：min 本身已高于 cap
            MonsterAnchorRules.ApplyCap(20000, 300000, 350000, 600000, MonsterAnchorRules.CapCentury,
                out int nmin, out int nmax, out int nemin, out int nemax);

            // 下界必须一起被钳进档内（只压顶会得到 min>max 的非法区间）
            Assert.True(nmin <= 999 && nmax <= 999 && nemin <= 999 && nemax <= 999);
            Assert.True(nmin >= 1 && nmin < nmax);
            Assert.True(nemin >= nmin && nemin < nemax);
            // 钳底而不是塌成 1：min=20000 应落到 cap 顶部附近（998），保留「弱怪里偏强」的相对序
            Assert.Equal(999 - 1, nmin);
        }

        [Fact]
        public void ApplyCap_EliteSubRangeAlsoClamped()
        {
            // 纯函数层面的精英段钳制（机制保留）：精英整段在钳制上限之上时也必须整段落入档内。
            // 注意：**这不意味着迷雾之地的软泥会被钳**——生效生态已收窄到 Meadows（见 ApplyAnchor_NonMeadowsBiome_*）。
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("Mistlands", out int min, out int max, out int emin, out int emax));

            MonsterAnchorRules.ApplyCap(min, max, emin, emax, MonsterAnchorRules.CapCentury,
                out int nmin, out int nmax, out int nemin, out int nemax);

            Assert.True(nemin <= 999 && nemax <= 999, "精英子区间没被钳：" + nemin + "-" + nemax);
            Assert.True(nemin >= nmin && nemin < nemax);
            Assert.True(nmax <= 999);
        }

        // ---------- 8. 九生态 × 两档：只有 Meadows 钳制，其余完全直通 ----------

        [Fact]
        public void ApplyAnchor_Invariants_NineBiomesOnlyMeadowsClamps()
        {
            int[] caps = { MonsterAnchorRules.CapCentury, MonsterAnchorRules.CapMillennium };
            Assert.Equal(9, MonsterScalingRules.DefaultBiomeRanges.Count);

            int clamped = 0, passedThrough = 0;
            foreach (KeyValuePair<string, string> biome in MonsterScalingRules.DefaultBiomeRanges)
            {
                Assert.True(MonsterScalingRules.ParseRange(biome.Value, out int min, out int max, out int emin, out int emax),
                    biome.Key + " 的默认区间解析失败");
                foreach (int capExclusive in caps)
                {
                    // 走真实合并路径（防「表里的 Cap 条目被宿主路径绕过」这类断链）
                    MonsterAnchor capAnchor = MonsterAnchor.Cap(capExclusive);
                    MonsterAnchorRules.ApplyAnchor(true, capAnchor, false, biome.Key,
                        min, max, emin, emax,
                        min, max, emin, emax,
                        out int nmin, out int nmax, out int nemin, out int nemax);

                    string label = biome.Key + " cap=" + capExclusive;
                    if (MonsterAnchorRules.IsCapActiveBiome(biome.Key))
                    {
                        clamped++;
                        int cap = capExclusive - 1;
                        Assert.True(nmin >= 1, label + " 普通下界 < 1");
                        Assert.True(nmin < nmax, label + " 普通区间倒挂：" + nmin + ">=" + nmax);
                        Assert.True(nmax <= cap, label + " 普通上界越档：" + nmax + " > " + cap);
                        Assert.True(nemin >= nmin, label + " 精英下界低于普通下界");
                        Assert.True(nemin < nemax, label + " 精英区间倒挂：" + nemin + ">=" + nemax);
                        Assert.True(nemax <= cap, label + " 精英上界越档：" + nemax + " > " + cap);
                    }
                    else
                    {
                        passedThrough++;
                        Assert.Equal(min, nmin);
                        Assert.Equal(max, nmax);
                        Assert.Equal(emin, nemin);
                        Assert.Equal(emax, nemax);
                    }
                }
            }
            Assert.Equal(2, clamped);            // Meadows × 两档
            Assert.Equal(16, passedThrough);      // 其余八生态 × 两档
        }

        // ---------- 9. cfg 显式判定 ----------

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void IsExplicitOverride_NullOrEmpty_False(string cfgSpec)
        {
            Assert.False(MonsterAnchorRules.IsExplicitOverride(cfgSpec, AshlandsSpec));
            Assert.False(MonsterAnchorRules.IsExplicitOverride(cfgSpec, null));
        }

        [Fact]
        public void IsExplicitOverride_EqualDefault_False()
        {
            Assert.False(MonsterAnchorRules.IsExplicitOverride(AshlandsSpec, AshlandsSpec));
            Assert.False(MonsterAnchorRules.IsExplicitOverride(MeadowsSpec, MeadowsSpec));
        }

        [Fact]
        public void IsExplicitOverride_Different_True()
        {
            Assert.True(MonsterAnchorRules.IsExplicitOverride("100-5000,6000-9000", AshlandsSpec));
            // Ordinal 严格：只差一个空格也算服主手改过 → 显式（锚点让位）
            Assert.True(MonsterAnchorRules.IsExplicitOverride(AshlandsSpec + " ", AshlandsSpec));
            Assert.True(MonsterAnchorRules.IsExplicitOverride(" " + AshlandsSpec, AshlandsSpec));
            // 大小写/字符差异同样算显式
            Assert.True(MonsterAnchorRules.IsExplicitOverride("100-300000,350000-600000x", AshlandsSpec));
            // 默认串缺失但 cfg 有值：仍然是显式（服主写了就是显式，宁可让锚点让位）
            Assert.True(MonsterAnchorRules.IsExplicitOverride(AshlandsSpec, null));
        }

        // ---------- 10. 无锚点直通 ----------

        [Fact]
        public void ApplyAnchor_NoAnchor_PassesSpawnRangeThrough()
        {
            // Troll：强怪无条目，任何生态原样直通（这里用灰烬之地说明「直通」不是「钳制」）
            MonsterAnchor ignored;
            Assert.False(MonsterAnchorRules.TryGetAnchor("Troll", out ignored),
                "Troll 不该有锚点条目：强怪吃所在生态全区间");

            foreach (KeyValuePair<string, string> biome in MonsterScalingRules.DefaultBiomeRanges)
            {
                Assert.True(MonsterScalingRules.ParseRange(biome.Value, out int min, out int max, out int emin, out int emax));
                MonsterAnchorRules.ApplyAnchor(false, default, false, biome.Key,
                    min, max, emin, emax,
                    min, max, emin, emax,
                    out int nmin, out int nmax, out int nemin, out int nemax);

                Assert.Equal(min, nmin);
                Assert.Equal(max, nmax);
                Assert.Equal(emin, nemin);
                Assert.Equal(emax, nemax);
            }
        }

        // ---------- 11. cfg 显式压过两种锚点 ----------

        [Fact]
        public void ApplyAnchor_ExplicitCfg_BypassesAnchor()
        {
            // cfg 显式值：服主把灰烬之地改成 5000-6000 / 7000-8000
            Assert.True(MonsterScalingRules.ParseRange("5000-6000,7000-8000", out int min, out int max, out int emin, out int emax));

            // Cap 锚点（Boar 出生灰烬之地）在 cfgExplicit 下直通出生区间
            MonsterAnchor cap;
            Assert.True(MonsterAnchorRules.TryGetAnchor("Boar", out cap));
            MonsterAnchorRules.ApplyAnchor(true, cap, true, "Ashlands",
                min, max, emin, emax,
                min, max, emin, emax,
                out int nmin, out int nmax, out int nemin, out int nemax);
            Assert.Equal(min, nmin);
            Assert.Equal(max, nmax);
            Assert.Equal(emin, nemin);
            Assert.Equal(emax, nemax);
            Assert.True(nmax > 999, "cfg 显式压过 Cap 失败：仍被钳到 " + nmax);

            // BiomeLock 锚点（Eikthyr）在 cfgExplicit 下同样直通出生区间，不吃老家区间
            MonsterAnchor lockAnchor;
            Assert.True(MonsterAnchorRules.TryGetAnchor("Eikthyr", out lockAnchor));
            Assert.True(MonsterScalingRules.ParseRange(MeadowsSpec, out int hmin, out int hmax, out int hemin, out int hemax));
            MonsterAnchorRules.ApplyAnchor(true, lockAnchor, true, "Plains",
                min, max, emin, emax,
                hmin, hmax, hemin, hemax,
                out int lmin, out int lmax, out int lemin, out int lemax);
            Assert.Equal(min, lmin);
            Assert.Equal(max, lmax);
            Assert.Equal(emin, lemin);
            Assert.Equal(emax, lemax);
        }

        // ---------- 12. BiomeLock 吃老家区间 ----------

        [Fact]
        public void ApplyAnchor_BiomeLock_UsesHomeRange()
        {
            MonsterAnchor eikthyr;
            Assert.True(MonsterAnchorRules.TryGetAnchor("Eikthyr", out eikthyr));

            // 出生在平原（被召唤到异生态的典型场景）
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("Plains", out int min, out int max, out int emin, out int emax));
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("Meadows", out int hmin, out int hmax, out int hemin, out int hemax));

            MonsterAnchorRules.ApplyAnchor(true, eikthyr, false, "Plains",
                min, max, emin, emax,
                hmin, hmax, hemin, hemax,
                out int nmin, out int nmax, out int nemin, out int nemax);

            Assert.Equal(hmin, nmin);
            Assert.Equal(hmax, nmax);
            Assert.Equal(hemin, nemin);
            Assert.Equal(hemax, nemax);
            Assert.NotEqual(min, nmin);
        }

        // ---------- 13. Cap 锚点：**仅在草原钳制**（草原区间抬高时自动生效），其余生态直通 ----------

        [Fact]
        public void ApplyAnchor_CapClampsOnlyInMeadowsBiome()
        {
            MonsterAnchor boar;
            Assert.True(MonsterAnchorRules.TryGetAnchor("Boar", out boar));

            // ① Meadows + 抬高的合成区间（旧场景：草原区间将来抬高 / 服主把草原调高后非显式情况不存在，
            //    这里只用默认区间验证机制本身是否仍然活着——若被钳到 ≤999，证明 Cap 机制没有被改成死代码）
            Assert.True(MonsterScalingRules.ParseRange("5000-6000,7000-8000", out int min, out int max, out int emin, out int emax));
            MonsterAnchorRules.ApplyAnchor(true, boar, false, "Meadows",
                min, max, emin, emax,
                min, max, emin, emax,
                out int nmin, out int nmax, out int nemin, out int nemax);
            Assert.True(nmax <= 999, "草原内 Cap 未生效（钳制机制死了）：" + nmax);
            Assert.True(nemax <= 999, "草原内 Cap 未作用于精英段：" + nemax);

            // ② 当前默认草原区间（10-400,500-900）天然低于 1000 → 钳制无感（拍板保留的机制，现在不改变任何值）
            Assert.True(MonsterScalingRules.ParseRange(MeadowsSpec, out int dmin, out int dmax, out int demin, out int demax));
            MonsterAnchorRules.ApplyAnchor(true, boar, false, "Meadows",
                dmin, dmax, demin, demax,
                dmin, dmax, demin, demax,
                out int rmin, out int rmax, out int remin, out int remax);
            Assert.Equal(dmin, rmin);
            Assert.Equal(dmax, rmax);
            Assert.Equal(demin, remin);
            Assert.Equal(demax, remax);

            // ③ 灰烬之地（非草原）：完全直通，不再钳制
            Assert.True(MonsterScalingRules.ParseRange(AshlandsSpec, out int amin, out int amax, out int aemin, out int aemax));
            MonsterAnchorRules.ApplyAnchor(true, boar, false, "Ashlands",
                amin, amax, aemin, aemax,
                amin, amax, aemin, aemax,
                out int xmin, out int xmax, out int xemin, out int xemax);
            Assert.Equal(amin, xmin);
            Assert.Equal(amax, xmax);
            Assert.Equal(aemin, xemin);
            Assert.Equal(aemax, xemax);
            Assert.Equal("百年", MonsterScalingRules.TierName(999));
        }

        [Fact]
        public void ApplyAnchor_UninitializedAnchor_PassesThroughInsteadOfCrushingToYears1to2()
        {
            // 陷阱：default(MonsterAnchor) 恰好是 Kind=Cap + CapExclusive=0。
            // 若宿主误传未初始化锚点，ApplyCap 会算出 cap=1 把怪钳成 1-2 年（比不钳更糟糕）→ 必须直通。
            MonsterAnchor uninitialized = default;
            Assert.Equal(MonsterAnchorKind.Cap, uninitialized.Kind);
            Assert.Equal(0, uninitialized.CapExclusive);

            Assert.True(MonsterScalingRules.ParseRange(AshlandsSpec, out int min, out int max, out int emin, out int emax));
            MonsterAnchorRules.ApplyAnchor(true, uninitialized, false, "Ashlands",
                min, max, emin, emax,
                min, max, emin, emax,
                out int nmin, out int nmax, out int nemin, out int nemax);

            Assert.Equal(min, nmin);
            Assert.Equal(max, nmax);
            Assert.Equal(emin, nemin);
            Assert.Equal(emax, nemax);
            // 反向确认：直通后不是 1-2 年
            Assert.True(nmax > 2, "未初始化锚点把怪钳成了 " + nmin + "-" + nmax);
        }
    }
}
