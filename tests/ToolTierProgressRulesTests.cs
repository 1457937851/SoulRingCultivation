using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // S9b（B08/B09 第二阶段，2026-12-17 尘 07:2x 拍板）：工具档位随 Boss 进度成长 · 纯规则锁
    //
    // 依据：
    //   · .scratch/mp-bugs-2026-12-17/09-decisions-round7.md 第 1 条：斧/镐各查一列表（A′ 分表）；
    //     N=0 镐也能挖矿（tier0）；Boss 进度彻底取代觉醒随机档位；8 号 Boss 用 defeated_frozenking_p3。
    //   · .scratch/mp-bugs-2026-12-17/boss-tooltier-mapping.md 表 B/表 C（D14 实测）：
    //     斧 石0/燧石1/青铜2/铁3/黑金4/Berzerkr·Gold6；镐 鹿角0/青铜1/铁2/黑金3（原版无 tier≥4 镐）；
    //     树门槛 0/2/4；矿门槛 0/1/2/3/5/6。
    // ============================================================================================
    public sealed class ToolTierProgressRulesTests
    {
        // ---------- 1. 全表 9 档 × 斧/镐两列逐格断言 ----------

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 1)]
        [InlineData(2, 2)]
        [InlineData(3, 3)]
        [InlineData(4, 3)]
        [InlineData(5, 4)]
        [InlineData(6, 4)]
        [InlineData(7, 6)]
        [InlineData(8, 6)]
        public void AxeColumn_AllNineProgressRows_AreExact(int defeatedBosses, int expectedTier)
        {
            Assert.Equal(expectedTier, ToolTierProgressRules.TierForProgress(false, defeatedBosses));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 0)]
        [InlineData(2, 1)]
        [InlineData(3, 2)]
        [InlineData(4, 2)]
        [InlineData(5, 3)]
        [InlineData(6, 3)]
        [InlineData(7, 3)]
        [InlineData(8, 3)]
        public void PickaxeColumn_AllNineProgressRows_AreExact(int defeatedBosses, int expectedTier)
        {
            Assert.Equal(expectedTier, ToolTierProgressRules.TierForProgress(true, defeatedBosses));
        }

        // ---------- 2. N 计数（8 个指定键的 bool → N）----------

        [Fact]
        public void CountDefeated_AllFalse_IsZero()
        {
            Assert.Equal(0, ToolTierProgressRules.CountDefeatedWorldBosses(false, false, false, false, false, false, false, false));
        }

        [Fact]
        public void CountDefeated_OnlyFrozenKingP3_IsOne_StageOneKeystyleNotCountedSeparately()
        {
            // 8 号 Boss 只看阶段 3 键 defeated_frozenking_p3（监工技术裁定）；输入本身只有 8 个指定 bool，
            // 阶段 1 键（defeated_frozenking）/ JotunWarrior / Hive / TheHive 根本不在输入里。
            Assert.Equal(1, ToolTierProgressRules.CountDefeatedWorldBosses(false, false, false, false, false, false, false, true));
        }

        [Theory]
        [InlineData(true, false, false, false, false, false, false, false)]
        [InlineData(false, true, false, false, false, false, false, false)]
        [InlineData(false, false, true, false, false, false, false, false)]
        [InlineData(false, false, false, true, false, false, false, false)]
        [InlineData(false, false, false, false, true, false, false, false)]
        [InlineData(false, false, false, false, false, true, false, false)]
        [InlineData(false, false, false, false, false, false, true, false)]
        [InlineData(false, false, false, false, false, false, false, true)]
        public void CountDefeated_EachSingleBossKey_CountsOne(bool a, bool b, bool c, bool d, bool e, bool f, bool g, bool h)
        {
            Assert.Equal(1, ToolTierProgressRules.CountDefeatedWorldBosses(a, b, c, d, e, f, g, h));
        }

        [Fact]
        public void CountDefeated_AllTrue_IsEight()
        {
            Assert.Equal(8, ToolTierProgressRules.CountDefeatedWorldBosses(true, true, true, true, true, true, true, true));
        }

        [Fact]
        public void BossKeyList_HasExactlyEightKeys_InBossOrder_WithP3AndNoStageOneKey()
        {
            Assert.Equal(8, ToolTierProgressRules.BossGlobalKeys.Length);
            Assert.Equal(
                new[]
                {
                    "defeated_eikthyr", "defeated_gdking", "defeated_bonemass", "defeated_dragon",
                    "defeated_goblinking", "defeated_queen", "defeated_fader", "defeated_frozenking_p3"
                },
                ToolTierProgressRules.BossGlobalKeys);
            Assert.Contains("defeated_frozenking_p3", ToolTierProgressRules.BossGlobalKeys);
            // 精确元素里不得有阶段 1 键或其它候选键（"defeated_frozenking_p3" 含该前缀是正常子串）
            Assert.DoesNotContain("defeated_frozenking", ToolTierProgressRules.BossGlobalKeys);
            Assert.DoesNotContain("JotunWarrior", ToolTierProgressRules.BossGlobalKeys);
            Assert.DoesNotContain("Hive", ToolTierProgressRules.BossGlobalKeys);
            Assert.DoesNotContain("TheHive", ToolTierProgressRules.BossGlobalKeys);
        }

        [Fact]
        public void TierForProgress_OutOfRange_ClampsToEndpoints()
        {
            Assert.Equal(ToolTierProgressRules.TierForProgress(false, 0), ToolTierProgressRules.TierForProgress(false, -5));
            Assert.Equal(ToolTierProgressRules.TierForProgress(false, 8), ToolTierProgressRules.TierForProgress(false, 99));
            Assert.Equal(ToolTierProgressRules.TierForProgress(true, 0), ToolTierProgressRules.TierForProgress(true, -1));
            Assert.Equal(ToolTierProgressRules.TierForProgress(true, 8), ToolTierProgressRules.TierForProgress(true, 100));
        }

        // ---------- 3. 哪些武魂吃表 ----------

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(7)]
        public void W02Axe_And_W20Battleaxe_UseAxeColumn(int n)
        {
            int t02, t20, expected = ToolTierProgressRules.TierForProgress(false, n);
            Assert.True(ToolTierProgressRules.TryGetToolTier("W02", n, out t02));
            Assert.True(ToolTierProgressRules.TryGetToolTier("W20", n, out t20));
            Assert.Equal(expected, t02);
            Assert.Equal(expected, t20);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(7)]
        public void W15Pickaxe_UsesPickaxeColumn(int n)
        {
            int t;
            Assert.True(ToolTierProgressRules.TryGetToolTier("W15", n, out t));
            Assert.Equal(ToolTierProgressRules.TierForProgress(true, n), t);
        }

        [Theory]
        [InlineData("W16")]
        [InlineData("W17")]
        [InlineData("W01")]
        [InlineData("W03")]
        [InlineData("W10")]
        [InlineData("W18")]
        [InlineData("W21")]
        [InlineData("W22")]
        [InlineData("")]
        [InlineData(null)]
        public void OtherSouls_DoNotUseToolTierTable(string soulId)
        {
            int t;
            Assert.False(ToolTierProgressRules.TryGetToolTier(soulId, 8, out t));
            Assert.False(ToolTierProgressRules.IsToolTierSoul(soulId));
        }

        [Fact]
        public void W16Hammer_And_W17Cultivator_AreExplicitlyNotAxeOrPickaxe()
        {
            Assert.False(ToolTierProgressRules.IsAxeToolSoul("W16"));
            Assert.False(ToolTierProgressRules.IsPickaxeToolSoul("W16"));
            Assert.False(ToolTierProgressRules.IsAxeToolSoul("W17"));
            Assert.False(ToolTierProgressRules.IsPickaxeToolSoul("W17"));
        }

        // ---------- 4. 与 D14 树矿门槛实表的对照（产品边界锁定）----------

        [Fact]
        public void ProgressUnlocks_MatchD14TreeAndRockThresholds()
        {
            // N=0：斧 tier0 砍 tier0 树（山毛榉/冷杉/松树）；镐 tier0（尘拍板）挖石头/铜/锡（minToolTier 0）
            Assert.Equal(0, ToolTierProgressRules.TierForProgress(false, 0));
            Assert.Equal(0, ToolTierProgressRules.TierForProgress(true, 0));

            // 斧：白桦/橡树/沼泽树门槛 2（N=2 到达）；YggaShoot 门槛 4（N=5 到达）
            Assert.True(ToolTierProgressRules.TierForProgress(false, 1) < 2);
            Assert.True(ToolTierProgressRules.TierForProgress(false, 2) >= 2);
            Assert.True(ToolTierProgressRules.TierForProgress(false, 4) < 4);
            Assert.True(ToolTierProgressRules.TierForProgress(false, 5) >= 4);

            // 镐：铁矿门槛 1（N=2 到达）；黑曜石/银矿门槛 2（N=3 到达）；陨石/巨人遗骸门槛 3（N=5 到达）
            Assert.True(ToolTierProgressRules.TierForProgress(true, 1) < 1);
            Assert.True(ToolTierProgressRules.TierForProgress(true, 2) >= 1);
            Assert.True(ToolTierProgressRules.TierForProgress(true, 2) < 2);
            Assert.True(ToolTierProgressRules.TierForProgress(true, 3) >= 2);
            Assert.True(ToolTierProgressRules.TierForProgress(true, 4) < 3);
            Assert.True(ToolTierProgressRules.TierForProgress(true, 5) >= 3);
        }

        [Fact]
        public void PickaxeCeilingIsThree_GoldVeinAndTrollFrostDeadAreNeverMineable()
        {
            // 原版最高镐只有 tier3（黑金属镐，D14 表 B）⇒ 镐列封顶 3；
            // 金矿脉/灰烬堡垒墙（tier5）与 TrollFrost_Dead（tier6）镐永远挖不了——「贴原版」的自然结果，已报告尘。
            for (int n = 0; n <= ToolTierProgressRules.MaxBossCount; n++)
            {
                Assert.True(ToolTierProgressRules.TierForProgress(true, n) <= 3);
            }
            Assert.Equal(3, ToolTierProgressRules.TierForProgress(true, 8));
        }

        [Fact]
        public void AxeCeilingIsSix_BerzerkrGoldReachedAtFader()
        {
            // 原版斧最高 tier6（Berzerkr/Gold，D14 表 B；材料产自灰烬之地 ⇒ N=7 法德解锁）
            Assert.Equal(6, ToolTierProgressRules.TierForProgress(false, 7));
            Assert.Equal(6, ToolTierProgressRules.TierForProgress(false, 8));
            for (int n = 0; n <= ToolTierProgressRules.MaxBossCount; n++)
            {
                Assert.True(ToolTierProgressRules.TierForProgress(false, n) <= 6);
            }
        }
    }
}
